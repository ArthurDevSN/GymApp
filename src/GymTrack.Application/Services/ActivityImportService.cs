using System.Globalization;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Importação de atividade diária por arquivo CSV (uma linha por dia) e registro das importações. Os valores entram
/// como fonte "arquivo", um por dia e métrica: importar de novo atualiza em vez de duplicar, e nada é somado aos
/// valores digitados ou vindos da plataforma de saúde.
/// </summary>
public sealed class ActivityImportService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxRows = 20_000;
    public const int MaxIssues = 10;
    public const int RecentImportCount = 20;

    /// <summary>Cabeçalhos aceitos (sem acentos, minúsculas, pontuação como espaço) de cada coluna.</summary>
    private static readonly Dictionary<string, Column> Aliases = BuildAliases();

    private enum Column { Date, Steps, DistanceKm, DistanceMeters, ActiveEnergy, RestingHeartRate, AverageHeartRate }

    public async Task<ImportResult> ImportCsvAsync(Stream stream, string fileName, CancellationToken ct = default)
    {
        await Background.Switch();
        var text = await ReadTextAsync(stream, ct);
        var parsed = Parse(text, clock.Today);
        var origin = Truncate(Path.GetFileName(fileName), ImportBatch.OriginMaxLength);
        var startedAt = clock.UtcNow;

        await using var uow = await uowFactory.CreateAsync();
        return await uow.InTransactionAsync(async c =>
        {
            int added = 0, updated = 0;
            if (parsed.Values.Count > 0)
            {
                var from = parsed.Values.Min(v => v.Date);
                var to = parsed.Values.Max(v => v.Date);
                var existing = (await uow.DailyHealthValues.ListTrackedAsync(DataSource.FileImport, from, to, c))
                    .ToDictionary(v => (v.Date, v.Metric));
                var now = clock.UtcNow;
                foreach (var (date, metric, value) in parsed.Values)
                {
                    if (existing.TryGetValue((date, metric), out var row))
                    {
                        if (row.Value == value && row.Origin == origin) continue;
                        row.Value = value;
                        row.Origin = origin;
                        row.IsSample = false;
                        row.UpdatedAt = now;
                        updated++;
                    }
                    else
                    {
                        uow.DailyHealthValues.Add(new DailyHealthValue
                        {
                            Date = date, Metric = metric, Source = DataSource.FileImport, Value = value, Origin = origin,
                            CreatedAt = now, UpdatedAt = now
                        });
                        added++;
                    }
                }
            }

            var status = parsed.Values.Count == 0 ? ImportStatus.Failed : parsed.Skipped > 0 ? ImportStatus.Partial : ImportStatus.Succeeded;
            DateOnly? first = parsed.Values.Count > 0 ? parsed.Values.Min(v => v.Date) : null;
            DateOnly? last = parsed.Values.Count > 0 ? parsed.Values.Max(v => v.Date) : null;
            var issues = parsed.Issues.ToList();
            if (parsed.Values.Count == 0) issues.Insert(0, "Nenhum valor válido no arquivo.");
            await uow.ImportBatches.PruneAsync(ImportBatch.KeepPerProfile - 1, c);
            uow.ImportBatches.Add(new ImportBatch
            {
                Source = DataSource.FileImport,
                Kind = ImportKind.File,
                Status = status,
                StartedAt = startedAt,
                FinishedAt = clock.UtcNow,
                FromDate = first,
                ToDate = last,
                Added = added,
                Updated = updated,
                Skipped = parsed.Skipped,
                Origin = origin,
                Message = Truncate(issues.Count > 0 ? string.Join(" ", issues) : null, ImportBatch.MessageMaxLength)
            });
            await uow.SaveChangesAsync(c);
            return new ImportResult(status, added, updated, 0, parsed.Skipped, first, last, issues);
        }, ct);
    }

    /// <summary>Importações mais recentes do perfil (arquivos e plataformas de saúde).</summary>
    public async Task<IReadOnlyList<ImportLogItem>> ListImportsAsync(int take = RecentImportCount, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.ImportBatches.ListRecentAsync(take, null, ct)).Select(ToLogItem).ToList();
    }

    /// <summary>Dias com atividade importada de arquivos.</summary>
    public async Task<int> CountFileDaysAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.DailyHealthValues.CountSourceDaysAsync(DataSource.FileImport, ct);
    }

    /// <summary>Apaga a atividade diária importada de arquivos (os valores digitados e os da plataforma ficam).</summary>
    public async Task<int> DeleteFileImportsAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.DailyHealthValues.DeleteSourceAsync(DataSource.FileImport, ct);
    }

    internal static ImportLogItem ToLogItem(ImportBatch b) =>
        new(b.Id, b.Source, b.Kind, b.Status, b.StartedAt, b.FromDate, b.ToDate, b.Added, b.Updated, b.Removed, b.Skipped, b.Origin, b.Message);

    // ---------- Leitura do arquivo ----------

    internal sealed record ParsedFile(IReadOnlyList<(DateOnly Date, DailyMetric Metric, decimal Value)> Values, int Skipped, IReadOnlyList<string> Issues);

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxFileBytes)
                throw new ValidationException([$"O arquivo passa de {MaxFileBytes / (1024 * 1024)} MB. Divida-o em arquivos menores."]);
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        // UTF-8 (com ou sem BOM); se não for UTF-8 válido, Latin-1 (CSV salvo pelo Excel no Windows).
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>Lê o CSV: separador e formato numérico detectados pelo cabeçalho; um valor por dia e métrica.</summary>
    internal static ParsedFile Parse(string text, DateOnly today)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var headerIndex = lines.FindIndex(l => !string.IsNullOrWhiteSpace(l));
        if (headerIndex < 0) throw new ValidationException(["O arquivo está vazio."]);
        var separator = DetectSeparator(lines[headerIndex]);
        var header = SplitLine(lines[headerIndex], separator);
        var columns = new Dictionary<int, Column>();
        for (var i = 0; i < header.Count; i++)
            if (Aliases.TryGetValue(Normalize(header[i]), out var column) && !columns.ContainsValue(column))
                columns[i] = column;
        var dateColumn = columns.FirstOrDefault(c => c.Value == Column.Date);
        if (!columns.ContainsValue(Column.Date) || columns.Count < 2)
            throw new ValidationException([
                "O arquivo não tem as colunas esperadas: Data e ao menos uma entre Passos, Distância (km), Energia ativa (kcal), " +
                "FC de repouso (bpm) e FC média (bpm)."
            ]);

        var issues = new List<string>();
        var extraIssues = 0;
        var skipped = 0;
        void Issue(string message)
        {
            if (issues.Count < MaxIssues) issues.Add(message);
            else extraIssues++;
        }

        var values = new Dictionary<(DateOnly, DailyMetric), (decimal Value, int Line)>();
        var rows = 0;
        for (var index = headerIndex + 1; index < lines.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(lines[index])) continue;
            var lineNumber = index + 1;
            if (++rows > MaxRows)
                throw new ValidationException([$"O arquivo tem mais de {Labels.Integer(MaxRows)} linhas. Divida-o em arquivos menores."]);
            var cells = SplitLine(lines[index], separator);
            var dateText = dateColumn.Key < cells.Count ? cells[dateColumn.Key].Trim() : "";
            if (!TryParseDate(dateText, out var date))
            {
                skipped++;
                Issue($"Linha {lineNumber}: data inválida (“{Shorten(dateText)}”).");
                continue;
            }
            if (date > today)
            {
                skipped++;
                Issue($"Linha {lineNumber}: a data {Labels.Date(date)} está no futuro.");
                continue;
            }

            foreach (var (position, column) in columns)
            {
                if (column == Column.Date || position >= cells.Count) continue;
                var cell = cells[position].Trim();
                if (cell.Length == 0) continue;
                var metric = MetricOf(column);
                if (!TryParseNumber(cell, separator, metric == DailyMetric.Steps, out var number))
                {
                    skipped++;
                    Issue($"Linha {lineNumber}: “{Shorten(cell)}” não é um número válido em {ActivityText.MetricName(metric)}.");
                    continue;
                }
                var value = DailyMetricRules.Round(metric, column == Column.DistanceKm ? number * 1000m : number);
                if (!DailyMetricRules.IsValid(metric, value))
                {
                    skipped++;
                    Issue($"Linha {lineNumber}: {ActivityService.RangeMessage(metric)}");
                    continue;
                }
                if (values.TryGetValue((date, metric), out var previous))
                {
                    skipped++;
                    Issue($"Linha {lineNumber}: o dia {Labels.Date(date)} já apareceu na linha {previous.Line}; vale a linha mais recente do arquivo. " +
                          "O arquivo deve ter uma linha por dia.");
                }
                values[(date, metric)] = (value, lineNumber);
            }
        }
        if (extraIssues > 0) issues.Add($"… e mais {Labels.Count(extraIssues, "aviso", "avisos")}.");
        return new ParsedFile(values.Select(kv => (kv.Key.Item1, kv.Key.Item2, kv.Value.Value)).OrderBy(v => v.Item1).ThenBy(v => v.Item2).ToList(), skipped, issues);
    }

    private static DailyMetric MetricOf(Column column) => column switch
    {
        Column.Steps => DailyMetric.Steps,
        Column.DistanceKm or Column.DistanceMeters => DailyMetric.Distance,
        Column.ActiveEnergy => DailyMetric.ActiveEnergy,
        Column.RestingHeartRate => DailyMetric.RestingHeartRate,
        Column.AverageHeartRate => DailyMetric.AverageHeartRate,
        _ => throw new ArgumentOutOfRangeException(nameof(column))
    };

    private static char DetectSeparator(string header)
    {
        var counts = new[] { ';', ',', '\t' }.Select(c => (Char: c, Count: header.Count(h => h == c))).ToList();
        var best = counts.OrderByDescending(c => c.Count).ThenBy(c => c.Char == ';' ? 0 : 1).First();
        return best.Count == 0 ? ';' : best.Char;
    }

    /// <summary>Divide uma linha respeitando aspas (com aspas duplicadas como escape).</summary>
    internal static List<string> SplitLine(string line, char separator)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else current.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == separator) { cells.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        cells.Add(current.ToString());
        return cells;
    }

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "dd-MM-yyyy", "yyyy/MM/dd"];

    internal static bool TryParseDate(string text, out DateOnly date)
    {
        // "2026-12-01 00:00:00" ou "2026-12-01T00:00:00Z": vale a parte da data.
        var datePart = text.Split(' ', 'T')[0];
        return DateOnly.TryParseExact(datePart, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
               && date.Year >= 1900;
    }

    /// <summary>
    /// Número no formato do arquivo: com ";" (Excel em português), vírgula decimal e ponto de milhar; com ",",
    /// ponto decimal. Passos aceitam separador de milhar dos dois tipos ("8.532" ou "8,532").
    /// </summary>
    internal static bool TryParseNumber(string text, char separator, bool integer, out decimal value)
    {
        var cleaned = text.Replace(" ", "").Replace("\u00A0", "");
        if (integer && System.Text.RegularExpressions.Regex.IsMatch(cleaned, @"^\d{1,3}([.,]\d{3})+$"))
            cleaned = cleaned.Replace(".", "").Replace(",", "");
        var culture = separator == ',' || (separator == '\t' && !cleaned.Contains(','))
            ? CultureInfo.InvariantCulture
            : Labels.Culture;
        return decimal.TryParse(cleaned, NumberStyles.Number, culture, out value) && value >= 0;
    }

    internal static string Normalize(string header)
    {
        var decomposed = header.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static Dictionary<string, Column> BuildAliases()
    {
        var map = new Dictionary<string, Column>();
        void Add(Column column, params string[] names)
        {
            foreach (var name in names) map[Normalize(name)] = column;
        }
        Add(Column.Date, "Data", "Date", "Dia", "Day");
        Add(Column.Steps, "Passos", "Steps", "Passos no dia", "Step count");
        Add(Column.DistanceKm, "Distância (km)", "Distancia km", "Distance (km)", "Distance km", "km");
        Add(Column.DistanceMeters, "Distância (m)", "Distancia m", "Distance (m)", "Distance m", "Metros", "Distance meters");
        Add(Column.ActiveEnergy, "Energia ativa (kcal)", "Energia ativa", "Calorias ativas", "Calorias ativas (kcal)", "Kcal ativas",
            "Active energy", "Active energy (kcal)", "Active calories", "Active kcal");
        Add(Column.RestingHeartRate, "FC de repouso (bpm)", "FC de repouso", "FC repouso", "Frequência cardíaca de repouso",
            "Resting heart rate", "Resting HR");
        Add(Column.AverageHeartRate, "FC média (bpm)", "FC média", "FC media", "Frequência cardíaca média", "Average heart rate",
            "Avg heart rate", "Avg HR");
        return map;
    }

    private static string Shorten(string text) => text.Length <= 20 ? text : text[..20] + "…";

    internal static string? Truncate(string? text, int max) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text : text[..(max - 1)] + "…";
}
