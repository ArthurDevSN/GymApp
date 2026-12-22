using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>
/// Medidas corporais (perímetros em cm) do perfil ativo: registrar ou corrigir um dia, excluir, histórico de cada local
/// e comparação entre duas datas. Cada local tem histórico próprio: um dia pode ter só algumas medidas.
/// </summary>
public sealed class BodyCircumferenceService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public static IReadOnlyList<CircumferenceSite> Sites { get; } = Enum.GetValues<CircumferenceSite>();

    public async Task<CircumferenceOverview> GetOverviewAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var rows = Preferred(await uow.BodyCircumferences.ListAsync(ct));
        var sites = SiteSummaries(rows);
        var days = rows.GroupBy(r => r.MeasuredOn)
            .OrderByDescending(g => g.Key)
            .Select(ToDay)
            .ToList();
        return new CircumferenceOverview(sites, days);
    }

    /// <summary>Medidas de um dia (nulo se o dia não tem medidas).</summary>
    public async Task<CircumferenceDay?> GetDayAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var rows = Preferred(await uow.BodyCircumferences.ListDayAsync(date, ct));
        return rows.Count == 0 ? null : ToDay(rows.GroupBy(r => r.MeasuredOn).Single());
    }

    /// <summary>Histórico de um local, do mais recente para o mais antigo, com a variação em relação à medida anterior.</summary>
    public async Task<IReadOnlyList<CircumferencePoint>> GetSiteHistoryAsync(CircumferenceSite site, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var history = Preferred(await uow.BodyCircumferences.ListAsync(ct)).Where(r => r.Site == site).OrderBy(r => r.MeasuredOn).ToList();
        var points = new List<CircumferencePoint>(history.Count);
        for (var i = 0; i < history.Count; i++)
        {
            var r = history[i];
            points.Add(new CircumferencePoint(r.MeasuredOn, r.ValueCm, i > 0 ? r.ValueCm - history[i - 1].ValueCm : null, r.Source, r.IsSample));
        }
        points.Reverse();
        return points;
    }

    /// <summary>
    /// Grava as medidas digitadas de um dia: cria, corrige e apaga (campo vazio) as medidas daquele dia. Com
    /// <paramref name="originalDate"/> diferente de <paramref name="date"/>, as medidas mudam de dia (o novo dia não
    /// pode ter medidas digitadas). Medidas importadas não são alteradas aqui.
    /// </summary>
    public async Task SaveDayAsync(DateOnly date, IReadOnlyList<CircumferenceInput> values, DateOnly? originalDate = null, CancellationToken ct = default)
    {
        Validate(date, values, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var now = clock.UtcNow;
        await uow.InTransactionAsync(async c =>
        {
            var target = (await uow.BodyCircumferences.ListDayAsync(date, c)).Where(r => r.Source == DataSource.Manual).ToList();
            List<BodyCircumference> current = target;
            if (originalDate is { } original && original != date)
            {
                if (target.Count > 0)
                    throw new DomainException($"Já existem medidas em {Labels.Date(date)}. Abra esse dia para alterá-las.");
                current = (await uow.BodyCircumferences.ListDayAsync(original, c)).Where(r => r.Source == DataSource.Manual).ToList();
            }

            foreach (var input in values)
            {
                var existing = current.FirstOrDefault(r => r.Site == input.Site);
                if (input.ValueCm is not { } cm)
                {
                    if (existing is not null) uow.BodyCircumferences.Remove(existing);
                    continue;
                }
                if (existing is null)
                {
                    existing = new BodyCircumference { Site = input.Site, Source = DataSource.Manual, CreatedAt = now };
                    uow.BodyCircumferences.Add(existing);
                }
                existing.MeasuredOn = date;
                existing.ValueCm = Math.Round(cm, 1);
                existing.UpdatedAt = now;
            }
            // Locais que não vieram na lista e ficariam no dia antigo acompanham a mudança de data.
            foreach (var left in current.Where(r => values.All(v => v.Site != r.Site)))
            {
                left.MeasuredOn = date;
                left.UpdatedAt = now;
            }
            await uow.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    /// <summary>Apaga todas as medidas do dia (digitadas e importadas).</summary>
    public async Task DeleteDayAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var rows = await uow.BodyCircumferences.ListDayAsync(date, ct);
        if (rows.Count == 0) throw new NotFoundException("Medidas não encontradas.");
        foreach (var row in rows) uow.BodyCircumferences.Remove(row);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Cada local nas duas datas (a mais antiga primeiro) e a diferença entre elas.</summary>
    public async Task<CircumferenceComparison> CompareAsync(DateOnly first, DateOnly second, CancellationToken ct = default)
    {
        if (second < first) (first, second) = (second, first);
        await using var uow = await uowFactory.CreateAsync();
        var a = Preferred(await uow.BodyCircumferences.ListDayAsync(first, ct));
        var b = Preferred(await uow.BodyCircumferences.ListDayAsync(second, ct));
        var lines = Sites
            .Select(site => new CircumferenceComparisonLine(site, a.FirstOrDefault(r => r.Site == site)?.ValueCm, b.FirstOrDefault(r => r.Site == site)?.ValueCm))
            .Where(l => l.FirstCm is not null || l.SecondCm is not null)
            .ToList();
        return new CircumferenceComparison(first, second, lines);
    }

    internal static void Validate(DateOnly date, IReadOnlyList<CircumferenceInput> values, DateOnly today)
    {
        var validator = new Validator()
            .Must(date.Year >= 1900 && date <= today, "Informe uma data válida, que não esteja no futuro.")
            .Must(values.Select(v => v.Site).Distinct().Count() == values.Count, "Cada medida pode aparecer uma vez por dia.")
            .Must(values.All(v => Enum.IsDefined(v.Site)), "Medida desconhecida.")
            .Must(values.Any(v => v.ValueCm is not null), "Informe pelo menos uma medida.");
        foreach (var v in values.Where(v => v.ValueCm is { } cm && (cm < BodyCircumference.MinCm || cm > BodyCircumference.MaxCm)))
            validator.Must(false, $"{Labels.Site(v.Site)}: informe um valor entre {Labels.Number(BodyCircumference.MinCm)} e {Labels.Number(BodyCircumference.MaxCm)} cm.");
        validator.ThrowIfInvalid();
    }

    /// <summary>Um valor por dia e local: o digitado prevalece sobre o importado (nunca são somados).</summary>
    /// <summary>Situação de cada local: última medida e variações em relação à anterior e à primeira (todas as medidas, uma por local e dia).</summary>
    internal static IReadOnlyList<CircumferenceSiteSummary> SiteSummaries(IReadOnlyList<BodyCircumference> preferred) =>
        Sites.Select(site =>
        {
            var history = preferred.Where(r => r.Site == site).OrderBy(r => r.MeasuredOn).ToList();
            if (history.Count == 0) return new CircumferenceSiteSummary(site, null, null, null, null, null, 0);
            var last = history[^1];
            return new CircumferenceSiteSummary(
                site,
                last.ValueCm,
                last.MeasuredOn,
                history.Count >= 2 ? last.ValueCm - history[^2].ValueCm : null,
                history.Count >= 2 ? last.ValueCm - history[0].ValueCm : null,
                history[0].MeasuredOn,
                history.Count);
        }).ToList();

    /// <summary>Uma medida por local e dia (a digitada prevalece sobre a importada, sem somar).</summary>
    internal static List<BodyCircumference> Preferred(IEnumerable<BodyCircumference> rows) =>
        rows.GroupBy(r => (r.MeasuredOn, r.Site))
            .Select(g => g.OrderBy(r => r.Source == DataSource.Manual ? 0 : 1).ThenByDescending(r => r.UpdatedAt).First())
            .ToList();

    private static CircumferenceDay ToDay(IGrouping<DateOnly, BodyCircumference> day) => new(
        day.Key,
        day.ToDictionary(r => r.Site, r => r.ValueCm),
        day.All(r => r.IsSample),
        day.Any(r => r.Source != DataSource.Manual));
}

/// <summary>
/// Fotos de evolução do perfil ativo: importar, corrigir data/ângulo/observações, excluir, linha do tempo e comparação.
/// Os arquivos ficam na mídia do usuário (no aparelho), entram no backup e são apagados com o perfil.
/// </summary>
public sealed class ProgressPhotoService(IUnitOfWorkFactory uowFactory, IMediaStorage mediaStorage, IClock clock)
{
    /// <summary>Distância máxima entre a foto e a pesagem usada como "peso no dia".</summary>
    public const int WeightLookbackDays = 7;

    /// <summary>Fotos do perfil (de um ângulo ou de todos), da mais recente para a mais antiga.</summary>
    public async Task<IReadOnlyList<ProgressPhotoItem>> ListAsync(PhotoCategory? category = null, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var photos = await uow.ProgressPhotos.ListAsync(category, ct);
        var weights = await DailyWeightsAsync(uow, ct);
        return photos.Select(p => ToItem(p, weights)).ToList();
    }

    public async Task<ProgressPhotoItem?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        if (await uow.ProgressPhotos.GetAsync(id, ct) is not { } photo) return null;
        return ToItem(photo, await DailyWeightsAsync(uow, ct));
    }

    /// <summary>Importa uma foto. Se a gravação falhar, o arquivo copiado é apagado.</summary>
    public async Task<Guid> AddAsync(Stream content, string extension, ProgressPhotoInput input, CancellationToken ct = default)
    {
        Validate(input, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        if (uow.ProfileId is null) throw new DomainException("Entre em um perfil para guardar fotos.");
        var path = await mediaStorage.SaveUserImageAsync(content, extension, ct);
        try
        {
            var now = clock.UtcNow;
            var photo = new ProgressPhoto { FilePath = path, CreatedAt = now };
            Apply(photo, input, now);
            uow.ProgressPhotos.Add(photo);
            await uow.SaveChangesAsync(ct);
            return photo.Id;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    public async Task UpdateAsync(Guid id, ProgressPhotoInput input, CancellationToken ct = default)
    {
        Validate(input, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var photo = await uow.ProgressPhotos.GetAsync(id, ct) ?? throw new NotFoundException("Foto não encontrada.");
        Apply(photo, input, clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Apaga a foto e o arquivo (se nada mais o usar).</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var photo = await uow.ProgressPhotos.GetAsync(id, ct) ?? throw new NotFoundException("Foto não encontrada.");
        uow.ProgressPhotos.Remove(photo);
        await uow.SaveChangesAsync(ct);
        await MediaCleanup.DeleteUnusedAsync(uow, mediaStorage, [photo.FilePath], ct);
    }

    /// <summary>Duas fotos do perfil lado a lado, a mais antiga primeiro.</summary>
    public async Task<PhotoComparison> CompareAsync(Guid first, Guid second, CancellationToken ct = default)
    {
        if (first == second) throw new DomainException("Escolha duas fotos diferentes para comparar.");
        await using var uow = await uowFactory.CreateAsync();
        var a = await uow.ProgressPhotos.GetAsync(first, ct) ?? throw new NotFoundException("Foto não encontrada.");
        var b = await uow.ProgressPhotos.GetAsync(second, ct) ?? throw new NotFoundException("Foto não encontrada.");
        var weights = await DailyWeightsAsync(uow, ct);
        var aFirst = a.TakenOn != b.TakenOn ? a.TakenOn < b.TakenOn : a.CreatedAt <= b.CreatedAt;
        var (before, after) = aFirst ? (a, b) : (b, a);
        return new PhotoComparison(ToItem(before, weights), ToItem(after, weights));
    }

    /// <summary>Sugestão para comparar: a primeira e a última foto do ângulo com mais fotos (nula com menos de duas).</summary>
    public static (Guid Before, Guid After)? SuggestComparison(IReadOnlyList<ProgressPhotoItem> photos)
    {
        var best = photos.GroupBy(p => p.Category)
            .Where(g => g.Count() >= 2)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .FirstOrDefault();
        if (best is null) return null;
        var ordered = best.OrderBy(p => p.TakenOn).ToList();
        return (ordered[0].Id, ordered[^1].Id);
    }

    internal static void Validate(ProgressPhotoInput input, DateOnly today) =>
        new Validator()
            .Must(input.TakenOn.Year >= 1900 && input.TakenOn <= today, "Informe uma data válida, que não esteja no futuro.")
            .Must(Enum.IsDefined(input.Category), "Escolha o ângulo da foto.")
            .MaxLength(input.Notes, "Observações", ProgressPhoto.NotesMaxLength)
            .ThrowIfInvalid();

    private static void Apply(ProgressPhoto photo, ProgressPhotoInput input, DateTime now)
    {
        photo.TakenOn = input.TakenOn;
        photo.Category = input.Category;
        photo.Notes = input.Notes.NullIfBlank();
        photo.UpdatedAt = now;
    }

    private static async Task<IReadOnlyList<DailyValue>> DailyWeightsAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var all = await uow.BodyMeasurements.ListAsync(null, null, ct);
        return BodyMetrics.DailyLast(all.Select(m => new BodyReading(m.MeasuredOn, m.MeasuredAt, m.WeightKg, m.BodyFatPercent)), r => r.WeightKg);
    }

    private static ProgressPhotoItem ToItem(ProgressPhoto p, IReadOnlyList<DailyValue> weights)
    {
        var weight = weights.LastOrDefault(w => w.Date <= p.TakenOn && w.Date >= p.TakenOn.AddDays(-WeightLookbackDays));
        return new ProgressPhotoItem(p.Id, p.TakenOn, p.Category, p.FilePath, p.Notes, weight?.Value, weight?.Date);
    }

    private void TryDelete(string relativePath)
    {
        try
        {
            var full = mediaStorage.GetFullPath(relativePath);
            if (File.Exists(full)) File.Delete(full);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Apaga arquivos da mídia do usuário que nenhum perfil ou registro usa mais.</summary>
internal static class MediaCleanup
{
    public static async Task DeleteUnusedAsync(IUnitOfWork uow, IMediaStorage storage, IEnumerable<string?> paths, CancellationToken ct)
    {
        foreach (var path in paths.OfType<string>().Where(MediaPaths.IsUserMedia).Distinct())
        {
            if (await uow.Profiles.IsMediaReferencedAsync(path, ct)) continue;
            try
            {
                var full = storage.GetFullPath(path);
                if (File.Exists(full)) File.Delete(full);
            }
            catch (IOException)
            {
                // Arquivo em uso: fica para trás sem prejuízo (não é referenciado por nenhum registro).
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
