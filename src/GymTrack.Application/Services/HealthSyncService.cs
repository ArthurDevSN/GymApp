using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Integração do perfil ativo com a plataforma de saúde do aparelho (<see cref="IHealthDataProvider"/>): ligar,
/// escolher categorias, atualizar, importar o histórico e desligar.
/// </summary>
/// <remarks>
/// <para>Regras da importação:</para>
/// <list type="bullet">
/// <item>Totais diários entram como fonte da plataforma, um por dia e métrica (a plataforma já deduplica os apps de
/// origem); nunca são somados aos digitados nem aos de arquivo (<see cref="ActivitySourcePolicy"/>).</item>
/// <item>Sessões de exercício e medições corporais entram uma vez por registro de origem (<c>ExternalId</c>).</item>
/// <item>A atualização relê os últimos <see cref="RefreshDays"/> dias e espelha o que mudou ou foi apagado na origem
/// nesse período; depois de uma ausência, recupera também os dias desde a última leitura (sem apagar nada neles).</item>
/// <item>O histórico só acrescenta e atualiza: uma leitura vazia por falta de acesso nunca apaga dados antigos.</item>
/// <item>Categoria com a permissão retirada não é lida nem apagada: os dados já importados ficam.</item>
/// <item>Leituras são feitas fora das transações; cada bloco de dias é gravado numa transação própria.</item>
/// <item>A sincronização grava sempre no perfil em que começou, mesmo que outro perfil seja aberto no meio dela.</item>
/// </list>
/// </remarks>
public sealed class HealthSyncService(IUnitOfWorkFactory uowFactory, IClock clock, IAppInstallation installation, IHealthDataProvider provider)
{
    /// <summary>Intervalo mínimo entre atualizações automáticas (ao abrir ou voltar ao app).</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(15);

    /// <summary>Dias relidos (e espelhados) a cada atualização, incluindo hoje.</summary>
    public const int RefreshDays = 30;

    /// <summary>Tamanho de cada bloco de leitura e gravação.</summary>
    public const int ChunkDays = 30;

    /// <summary>Limite da recuperação automática depois de muito tempo sem abrir o app.</summary>
    public const int MaxCatchUpDays = 365;

    public const int RecentImportCount = 10;

    private const string WeightKey = "weight:";
    private const string BodyFatKey = "bodyfat:";
    private const string LeanMassKey = "lean:";

    private const HealthDataCategory DailyCategories =
        HealthDataCategory.Steps | HealthDataCategory.Distance | HealthDataCategory.ActiveEnergy | HealthDataCategory.HeartRate;

    private const HealthDataCategory BodyCategories = HealthDataCategory.Weight | HealthDataCategory.BodyComposition;

    // Uma sincronização por vez (o serviço é único no app): abrir o app e tocar em "Atualizar" ao mesmo tempo não
    // duplicam leituras.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IHealthDataProvider Provider => provider;

    public async Task<HealthIntegrationStatus> GetStatusAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var platform = provider.GetStatus();
        var connection = await uow.HealthConnections.GetAsync(provider.Source, ct);
        var otherName = await OtherProfileOnDeviceAsync(uow, ct);
        var state = !platform.IsAvailable ? HealthLinkState.Unavailable
            : otherName is not null ? HealthLinkState.OtherProfile
            : connection is null ? HealthLinkState.NotConnected
            : connection.DeviceInstallationId == installation.InstallationId ? HealthLinkState.Connected
            : HealthLinkState.ConnectedElsewhere;
        var granted = platform.IsAvailable ? await provider.GetGrantedAsync(ct) : HealthDataCategory.None;
        var history = platform.IsAvailable && provider.SupportsHistoryAccess && await provider.HasHistoryAccessAsync(ct);
        var imports = await uow.ImportBatches.ListRecentAsync(RecentImportCount, null, ct);
        var counts = new ImportedDataCounts(
            await uow.DailyHealthValues.CountSourceDaysAsync(provider.Source, ct),
            await uow.ActivitySessions.CountSourceAsync(provider.Source, ct),
            await uow.BodyMeasurements.CountSourceAsync(provider.Source, ct),
            await uow.DailyHealthValues.CountSourceDaysAsync(DataSource.FileImport, ct));

        return new HealthIntegrationStatus(
            provider.Source,
            provider.Name,
            state,
            platform.UnavailableReason,
            otherName,
            provider.SupportedCategories,
            connection?.Categories ?? HealthDataCategory.None,
            granted,
            provider.SupportsHistoryAccess,
            history,
            connection?.ConnectedAt,
            connection?.LastSyncAt,
            connection?.LastSuccessAt,
            connection?.HistoryFrom,
            imports.Select(ActivityImportService.ToLogItem).ToList(),
            counts);
    }

    /// <summary>
    /// Liga o perfil ativo à plataforma deste aparelho, ou troca as categorias de uma ligação existente. As
    /// permissões são pedidas antes, pela tela (<see cref="IHealthDataProvider.RequestAccessAsync"/>); ficam
    /// ligadas só as categorias escolhidas que o sistema concedeu. Devolve essas categorias.
    /// </summary>
    public async Task<HealthDataCategory> ConnectAsync(HealthDataCategory categories, CancellationToken ct = default)
    {
        var platform = provider.GetStatus();
        if (!platform.IsAvailable)
            throw new DomainException(platform.UnavailableReason ?? $"O {provider.Name} não está disponível neste aparelho.");
        categories &= provider.SupportedCategories;
        if (categories == HealthDataCategory.None)
            throw new ValidationException(["Escolha ao menos uma categoria de dados."]);
        var enabled = categories & await provider.GetGrantedAsync(ct);
        if (enabled == HealthDataCategory.None)
            throw new DomainException($"Nenhuma das permissões escolhidas foi concedida no {provider.Name}. " +
                                      "Você pode concedê-las em “Gerenciar permissões” e ligar de novo.");

        await using var uow = await uowFactory.CreateAsync();
        if (await OtherProfileOnDeviceAsync(uow, ct) is { } other)
            throw new DomainException($"O {provider.Name} deste aparelho já está ligado ao perfil “{other}”. Desligue a integração " +
                                      "naquele perfil antes de ligar este: os dados de saúde do aparelho são de uma pessoa só.");
        var now = clock.UtcNow;
        var connection = await uow.HealthConnections.GetAsync(provider.Source, ct);
        if (connection is null)
        {
            connection = new HealthConnection { Provider = provider.Source, CreatedAt = now };
            uow.HealthConnections.Add(connection);
        }
        if (connection.DeviceInstallationId != installation.InstallationId)
        {
            // Ligação nova neste aparelho (ou vinda do backup de outro): a sincronização recomeça daqui.
            connection.DeviceInstallationId = installation.InstallationId;
            connection.ConnectedAt = now;
            connection.LastSyncAt = null;
            connection.LastSuccessAt = null;
        }
        connection.Categories = enabled;
        connection.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        return enabled;
    }

    /// <summary>
    /// Desliga a integração do perfil ativo. As permissões continuam no sistema até serem retiradas lá. Com
    /// <paramref name="deleteImported"/>, apaga também tudo o que veio da plataforma. Devolve quantos registros saíram.
    /// </summary>
    public async Task<int> DisconnectAsync(bool deleteImported, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateAsync();
            return await uow.InTransactionAsync(async c =>
            {
                if (await uow.HealthConnections.GetAsync(provider.Source, c) is { } connection)
                {
                    uow.HealthConnections.Remove(connection);
                    await uow.SaveChangesAsync(c);
                }
                return deleteImported ? await DeleteSourceAsync(uow, provider.Source, c) : 0;
            }, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Apaga os dados do perfil vindos da plataforma (ligada ou não). Devolve quantos registros saíram.</summary>
    public async Task<int> DeleteImportedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateAsync();
            return await uow.InTransactionAsync(c => DeleteSourceAsync(uow, provider.Source, c), ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<int> DeleteSourceAsync(IUnitOfWork uow, DataSource source, CancellationToken ct) =>
        await uow.DailyHealthValues.DeleteSourceAsync(source, ct)
        + await uow.ActivitySessions.DeleteSourceAsync(source, ct)
        + await uow.BodyMeasurements.DeleteSourceAsync(source, ct);

    /// <summary>
    /// Atualiza os últimos dias. Sem <paramref name="force"/> (ao abrir ou voltar ao app), respeita o
    /// <see cref="MinimumInterval"/> e não espera outra sincronização em andamento. Devolve nulo quando não há o que
    /// fazer (perfil não ligado neste aparelho, plataforma indisponível, intervalo mínimo).
    /// </summary>
    public async Task<ImportResult?> RefreshAsync(bool force, CancellationToken ct = default)
    {
        if (!provider.GetStatus().IsAvailable) return null;
        if (!await _gate.WaitAsync(force ? Timeout.Infinite : 0, ct)) return null;
        try
        {
            if (await GetDeviceConnectionAsync(ct) is not (var profileId, var connection)) return null;
            var now = clock.UtcNow;
            if (!force && connection.LastSyncAt is { } last && last <= now && now - last < MinimumInterval) return null;

            var today = clock.Today;
            var mirrorFrom = today.AddDays(-(RefreshDays - 1));
            var from = mirrorFrom;
            if (connection.LastSuccessAt is { } success)
            {
                // Recupera os dias desde a última leitura completa (o app pode ter ficado semanas fechado).
                var resume = DateOnly.FromDateTime(clock.ToLocal(success)).AddDays(-1);
                var limit = today.AddDays(-(MaxCatchUpDays - 1));
                if (resume < from) from = resume < limit ? limit : resume;
            }
            return await SyncAsync(profileId, connection, from, today, mirrorFrom, ImportKind.Refresh, null, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Importa o histórico desde <paramref name="from"/> até antes do período da atualização, em blocos, do mais
    /// recente para o mais antigo. Exige a permissão de histórico quando a plataforma a tem.
    /// </summary>
    public async Task<ImportResult> ImportHistoryAsync(DateOnly from, IProgress<HealthImportProgress>? progress = null, CancellationToken ct = default)
    {
        var platform = provider.GetStatus();
        if (!platform.IsAvailable)
            throw new DomainException(platform.UnavailableReason ?? $"O {provider.Name} não está disponível neste aparelho.");
        if (!provider.SupportsHistoryAccess)
            throw new DomainException($"Neste aparelho, o {provider.Name} só permite ler os dados a partir de 30 dias antes da primeira permissão, " +
                                      "e esse período já entra pelas atualizações.");
        await _gate.WaitAsync(ct);
        try
        {
            var (profileId, connection) = await GetDeviceConnectionAsync(ct)
                                          ?? throw new DomainException($"Ligue a integração com o {provider.Name} antes de importar o histórico.");
            if (!await provider.HasHistoryAccessAsync(ct))
                throw new DomainException($"Permita o acesso ao histórico no {provider.Name} para importar dados de mais de 30 dias.");
            var to = clock.Today.AddDays(-RefreshDays);
            if (from > to)
                throw new ValidationException(["Escolha um início anterior aos últimos 30 dias: esse período já entra pelas atualizações."]);
            return await SyncAsync(profileId, connection, from, to, null, ImportKind.History, progress, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---------- Sincronização ----------

    /// <summary>Ligação do perfil ativo com a plataforma deste aparelho, e o perfil em que a sincronização vai gravar.</summary>
    private async Task<(Guid ProfileId, HealthConnection Connection)?> GetDeviceConnectionAsync(CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateAsync();
        if (uow.ProfileId is not { } profileId) return null;
        var connection = await uow.HealthConnections.GetAsync(provider.Source, ct);
        return connection is not null && connection.DeviceInstallationId == installation.InstallationId ? (profileId, connection) : null;
    }

    private async Task<string?> OtherProfileOnDeviceAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var linked = await uow.HealthConnections.FindProfileOnDeviceAsync(provider.Source, installation.InstallationId, ct);
        if (linked is not { } other || other == uow.ProfileId) return null;
        return (await uow.Profiles.GetAsync(other, ct))?.Name ?? "outro perfil";
    }

    private sealed class Totals
    {
        public int Added, Updated, Removed, Skipped;
    }

    /// <summary>
    /// Lê e grava o período em blocos (do mais recente para o mais antigo) e registra a importação, tudo no perfil
    /// <paramref name="profileId"/> (o ativo quando a sincronização começou).
    /// </summary>
    private async Task<ImportResult> SyncAsync(Guid profileId, HealthConnection connection, DateOnly from, DateOnly to, DateOnly? mirrorFrom,
        ImportKind kind, IProgress<HealthImportProgress>? progress, CancellationToken ct)
    {
        var startedAt = clock.UtcNow;
        var issues = new List<string>();
        var totals = new Totals();
        var granted = HealthDataCategory.None;
        try
        {
            granted = await provider.GetGrantedAsync(ct);
        }
        catch (HealthDataException e)
        {
            issues.Add(e.Message);
        }
        var categories = connection.Categories & granted & provider.SupportedCategories;
        var revoked = connection.Categories & ~granted;
        if (revoked != HealthDataCategory.None && issues.Count == 0)
            issues.Add($"Sem permissão no {provider.Name} para {ActivityText.CategoryList(revoked)}: os dados já importados continuam no GymTrack.");

        var anyRead = false;
        var anyFailed = false;
        var stopped = false;
        DateOnly? contiguousFrom = null; // início do trecho lido sem falhas a partir do bloco mais recente
        var chunks = Chunks(from, to);
        for (var i = 0; i < chunks.Count && categories != HealthDataCategory.None; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (chunkFrom, chunkTo) = chunks[i];
            var read = await ReadChunkAsync(chunkFrom, chunkTo, categories, ct);
            foreach (var issue in read.Issues)
                if (!issues.Contains(issue)) issues.Add(issue);
            categories &= ~read.Denied; // sem permissão: não insiste nos próximos blocos
            if (read.HasData)
            {
                anyRead = true;
                await MergeAsync(profileId, read, chunkFrom, chunkTo, mirrorFrom, totals, ct);
            }
            if (read.Failed) anyFailed = true;
            else if (!anyFailed) contiguousFrom = chunkFrom;
            progress?.Report(new HealthImportProgress(chunkFrom, chunkTo, i + 1, chunks.Count));
            if (read.MustStop)
            {
                stopped = i < chunks.Count - 1;
                break;
            }
        }

        // Tudo o que havia permissão para ler foi lido: a próxima atualização recomeça daqui (mesmo com categorias revogadas,
        // que não serão lidas de novo até a permissão voltar).
        var readComplete = anyRead && !anyFailed && !stopped;
        var status = !anyRead ? ImportStatus.Failed : readComplete ? ImportStatus.Succeeded : ImportStatus.Partial;
        if (status == ImportStatus.Succeeded && revoked != HealthDataCategory.None) status = ImportStatus.Partial;
        var finishedAt = clock.UtcNow;

        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        await uow.InTransactionAsync(async c =>
        {
            if (await uow.HealthConnections.GetAsync(provider.Source, c) is { } tracked
                && tracked.DeviceInstallationId == installation.InstallationId)
            {
                tracked.LastSyncAt = finishedAt;
                if (kind == ImportKind.Refresh && readComplete) tracked.LastSuccessAt = startedAt;
                if (kind == ImportKind.History && contiguousFrom is { } done)
                {
                    tracked.HistoryFrom = tracked.HistoryFrom is { } previous && previous < done ? previous : done;
                    tracked.HistoryImportedAt = finishedAt;
                }
                tracked.UpdatedAt = finishedAt;
            }
            await uow.ImportBatches.PruneAsync(ImportBatch.KeepPerProfile - 1, c);
            uow.ImportBatches.Add(new ImportBatch
            {
                Source = provider.Source,
                Kind = kind,
                Status = status,
                StartedAt = startedAt,
                FinishedAt = finishedAt,
                FromDate = from,
                ToDate = to,
                Added = totals.Added,
                Updated = totals.Updated,
                Removed = totals.Removed,
                Skipped = totals.Skipped,
                Origin = provider.Name,
                Message = ActivityImportService.Truncate(issues.Count > 0 ? string.Join(" ", issues) : null, ImportBatch.MessageMaxLength)
            });
            await uow.SaveChangesAsync(c);
            return true;
        }, ct);

        return new ImportResult(status, totals.Added, totals.Updated, totals.Removed, totals.Skipped, from, to, issues);
    }

    /// <summary>Blocos de <see cref="ChunkDays"/> dias, do mais recente para o mais antigo.</summary>
    internal static IReadOnlyList<(DateOnly From, DateOnly To)> Chunks(DateOnly from, DateOnly to)
    {
        var chunks = new List<(DateOnly, DateOnly)>();
        for (var end = to; end >= from; end = end.AddDays(-ChunkDays))
        {
            var start = end.AddDays(-(ChunkDays - 1));
            chunks.Add((start < from ? from : start, end));
        }
        return chunks;
    }

    private sealed class ChunkRead
    {
        public IReadOnlyList<HealthDailyTotal>? Daily;
        public HealthDataCategory DailyCategories;
        public IReadOnlyList<HealthExerciseRecord>? Exercises;
        public IReadOnlyList<HealthBodyRecord>? Body;
        public HealthDataCategory BodyCategories;
        public HealthDataCategory Denied;
        public bool Failed;
        public bool MustStop;
        public readonly List<string> Issues = [];

        public bool HasData => Daily is not null || Exercises is not null || Body is not null;
    }

    /// <summary>Lê as três partes do bloco; a falha de uma não impede as outras.</summary>
    private async Task<ChunkRead> ReadChunkAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct)
    {
        var read = new ChunkRead();
        async Task<T?> Try<T>(HealthDataCategory part, Func<Task<T>> action) where T : class
        {
            if (read.MustStop) return null;
            try
            {
                return await action();
            }
            catch (HealthDataException e)
            {
                read.Failed = true;
                read.Issues.Add(e.Error switch
                {
                    HealthReadError.PermissionDenied => $"Sem permissão no {provider.Name} para {ActivityText.CategoryList(part)}.",
                    HealthReadError.RateLimited => $"O {provider.Name} limitou as leituras por agora: tente de novo mais tarde; o que já foi lido ficou guardado.",
                    _ => e.Message
                });
                if (e.Error == HealthReadError.PermissionDenied) read.Denied |= part;
                if (e.Error is HealthReadError.RateLimited or HealthReadError.Unavailable) read.MustStop = true;
                return null;
            }
        }

        var daily = categories & DailyCategories;
        if (daily != HealthDataCategory.None)
        {
            read.Daily = await Try(daily, () => provider.ReadDailyTotalsAsync(from, to, daily, ct));
            read.DailyCategories = daily;
        }
        if ((categories & HealthDataCategory.Exercise) != 0)
            read.Exercises = await Try(HealthDataCategory.Exercise, () => provider.ReadExercisesAsync(from, to, categories, ct));
        var body = categories & BodyCategories;
        if (body != HealthDataCategory.None)
        {
            read.Body = await Try(body, () => provider.ReadBodyAsync(from, to, body, ct));
            read.BodyCategories = body;
        }
        return read;
    }

    /// <summary>Grava o bloco numa transação: inclui, atualiza e (no período espelhado) remove o que saiu da origem.</summary>
    private async Task MergeAsync(Guid profileId, ChunkRead read, DateOnly from, DateOnly to, DateOnly? mirrorFrom, Totals totals,
        CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateForProfileAsync(profileId);
        var counts = await uow.InTransactionAsync(async c =>
        {
            var chunk = new Totals();
            var now = clock.UtcNow;
            if (read.Daily is not null) await MergeDailyAsync(uow, read.Daily, read.DailyCategories, from, to, mirrorFrom, now, chunk, c);
            if (read.Exercises is not null) await MergeExercisesAsync(uow, read.Exercises, from, to, mirrorFrom, now, chunk, c);
            if (read.Body is not null) await MergeBodyAsync(uow, read.Body, read.BodyCategories, from, to, mirrorFrom, now, chunk, c);
            await uow.SaveChangesAsync(c);
            return chunk;
        }, ct);
        totals.Added += counts.Added;
        totals.Updated += counts.Updated;
        totals.Removed += counts.Removed;
        totals.Skipped += counts.Skipped;
    }

    private async Task MergeDailyAsync(IUnitOfWork uow, IReadOnlyList<HealthDailyTotal> incoming, HealthDataCategory categories,
        DateOnly from, DateOnly to, DateOnly? mirrorFrom, DateTime now, Totals totals, CancellationToken ct)
    {
        var metrics = DailyMetricRules.In(categories).ToHashSet();
        var existing = await uow.DailyHealthValues.ListTrackedAsync(provider.Source, from, to, ct);
        var index = existing.ToDictionary(v => (v.Date, v.Metric));
        var seen = new HashSet<(DateOnly, DailyMetric)>();
        foreach (var total in incoming)
        {
            if (total.Date < from || total.Date > to || !metrics.Contains(total.Metric)) continue;
            var value = DailyMetricRules.Round(total.Metric, total.Value);
            if (!DailyMetricRules.IsValid(total.Metric, value))
            {
                totals.Skipped++;
                continue;
            }
            if (!seen.Add((total.Date, total.Metric))) continue;
            var origin = ActivityImportService.Truncate(total.Origin, DailyHealthValue.OriginMaxLength);
            if (index.TryGetValue((total.Date, total.Metric), out var row))
            {
                if (row.Value == value && row.Origin == origin) continue;
                row.Value = value;
                row.Origin = origin;
                row.UpdatedAt = now;
                totals.Updated++;
            }
            else
            {
                uow.DailyHealthValues.Add(new DailyHealthValue
                {
                    Date = total.Date, Metric = total.Metric, Source = provider.Source, Value = value, Origin = origin,
                    CreatedAt = now, UpdatedAt = now
                });
                totals.Added++;
            }
        }
        if (mirrorFrom is not { } mirror) return;
        foreach (var row in existing.Where(r => r.Date >= mirror && metrics.Contains(r.Metric) && !seen.Contains((r.Date, r.Metric))))
        {
            uow.DailyHealthValues.Remove(row);
            totals.Removed++;
        }
    }

    private async Task MergeExercisesAsync(IUnitOfWork uow, IReadOnlyList<HealthExerciseRecord> incoming,
        DateOnly from, DateOnly to, DateOnly? mirrorFrom, DateTime now, Totals totals, CancellationToken ct)
    {
        var existing = await uow.ActivitySessions.ListTrackedAsync(provider.Source, from, to, ct);
        var index = existing.Where(s => s.ExternalId is not null).ToDictionary(s => s.ExternalId!);
        var seen = new HashSet<string>();
        foreach (var record in incoming)
        {
            if (record.Date < from || record.Date > to) continue;
            if (string.IsNullOrWhiteSpace(record.ExternalId) || record.ExternalId.Length > ActivitySession.ExternalIdMaxLength
                || record.EndUtc < record.StartUtc || !Enum.IsDefined(record.Kind))
            {
                totals.Skipped++;
                continue;
            }
            if (!seen.Add(record.ExternalId)) continue;
            var distance = Bounded(record.DistanceMeters, 0, 1_000_000);
            var energy = Bounded(record.ActiveEnergyKcal, 0, 20_000);
            var title = ActivityImportService.Truncate(record.Title, ActivitySession.TitleMaxLength);
            var notes = ActivityImportService.Truncate(record.Notes, ActivitySession.NotesMaxLength);
            var origin = ActivityImportService.Truncate(record.Origin, ActivitySession.OriginMaxLength);
            if (index.TryGetValue(record.ExternalId, out var row))
            {
                if (row.StartedAt == record.StartUtc && row.EndedAt == record.EndUtc && row.Date == record.Date && row.Kind == record.Kind
                    && row.Title == title && row.Notes == notes && row.DistanceMeters == distance && row.ActiveEnergyKcal == energy
                    && row.Origin == origin)
                    continue;
                Apply(row);
                totals.Updated++;
            }
            else
            {
                var session = new ActivitySession { Source = provider.Source, ExternalId = record.ExternalId, CreatedAt = now };
                Apply(session);
                uow.ActivitySessions.Add(session);
                totals.Added++;
            }

            void Apply(ActivitySession s)
            {
                s.StartedAt = record.StartUtc;
                s.EndedAt = record.EndUtc;
                s.Date = record.Date;
                s.Kind = record.Kind;
                s.Title = title;
                s.Notes = notes;
                s.DistanceMeters = distance;
                s.ActiveEnergyKcal = energy;
                s.Origin = origin;
                s.UpdatedAt = now;
            }
        }
        if (mirrorFrom is not { } mirror) return;
        foreach (var row in existing.Where(s => s.Date >= mirror && s.ExternalId is not null && !seen.Contains(s.ExternalId)))
        {
            uow.ActivitySessions.Remove(row);
            totals.Removed++;
        }
    }

    private async Task MergeBodyAsync(IUnitOfWork uow, IReadOnlyList<HealthBodyRecord> incoming, HealthDataCategory categories,
        DateOnly from, DateOnly to, DateOnly? mirrorFrom, DateTime now, Totals totals, CancellationToken ct)
    {
        var existing = await uow.BodyMeasurements.ListTrackedAsync(provider.Source, from, to, ct);
        var index = existing.Where(m => m.ExternalId is not null).ToDictionary(m => m.ExternalId!);
        var seen = new HashSet<string>();
        var (minWeight, maxWeight) = BodyMeasurementService.WeightLimits(WeightUnit.Kg);
        var (minMass, maxMass) = BodyMeasurementService.MassLimits(WeightUnit.Kg);
        foreach (var record in incoming)
        {
            if (record.Date < from || record.Date > to || (categories & CategoryOf(record.Metric)) == 0) continue;
            var key = KeyPrefix(record.Metric) + record.ExternalId;
            var value = record.Metric == HealthBodyMetric.BodyFat ? Math.Round(record.Value, 1) : Math.Round(record.Value, 4);
            var valid = record.Metric switch
            {
                HealthBodyMetric.Weight => value >= minWeight && value <= maxWeight,
                HealthBodyMetric.BodyFat => value >= BodyMeasurementService.MinBodyFat && value <= BodyMeasurementService.MaxBodyFat,
                _ => value >= minMass && value <= maxMass
            };
            if (string.IsNullOrWhiteSpace(record.ExternalId) || key.Length > BodyMeasurement.ExternalIdMaxLength || !valid)
            {
                totals.Skipped++;
                continue;
            }
            if (!seen.Add(key)) continue;
            var origin = ActivityImportService.Truncate(record.Origin, BodyMeasurement.OriginMaxLength);
            if (index.TryGetValue(key, out var row))
            {
                if (row.MeasuredAt == record.MeasuredAtUtc && row.MeasuredOn == record.Date && Read(row, record.Metric) == value && row.Origin == origin)
                    continue;
                row.MeasuredAt = record.MeasuredAtUtc;
                row.MeasuredOn = record.Date;
                Write(row, record.Metric, value);
                row.Origin = origin;
                row.UpdatedAt = now;
                totals.Updated++;
            }
            else
            {
                var measurement = new BodyMeasurement
                {
                    MeasuredAt = record.MeasuredAtUtc, MeasuredOn = record.Date, Source = provider.Source, ExternalId = key,
                    Origin = origin, CreatedAt = now, UpdatedAt = now
                };
                Write(measurement, record.Metric, value);
                uow.BodyMeasurements.Add(measurement);
                totals.Added++;
            }
        }
        if (mirrorFrom is not { } mirror) return;
        foreach (var row in existing.Where(m => m.MeasuredOn >= mirror && m.ExternalId is { } id && !seen.Contains(id)
                                                && MetricOfKey(id) is { } metric && (categories & CategoryOf(metric)) != 0))
        {
            uow.BodyMeasurements.Remove(row);
            totals.Removed++;
        }
    }

    private static HealthDataCategory CategoryOf(HealthBodyMetric metric) =>
        metric == HealthBodyMetric.Weight ? HealthDataCategory.Weight : HealthDataCategory.BodyComposition;

    private static string KeyPrefix(HealthBodyMetric metric) => metric switch
    {
        HealthBodyMetric.Weight => WeightKey,
        HealthBodyMetric.BodyFat => BodyFatKey,
        _ => LeanMassKey
    };

    private static HealthBodyMetric? MetricOfKey(string key) =>
        key.StartsWith(WeightKey, StringComparison.Ordinal) ? HealthBodyMetric.Weight
        : key.StartsWith(BodyFatKey, StringComparison.Ordinal) ? HealthBodyMetric.BodyFat
        : key.StartsWith(LeanMassKey, StringComparison.Ordinal) ? HealthBodyMetric.LeanMass
        : null;

    private static decimal? Read(BodyMeasurement m, HealthBodyMetric metric) => metric switch
    {
        HealthBodyMetric.Weight => m.WeightKg,
        HealthBodyMetric.BodyFat => m.BodyFatPercent,
        _ => m.LeanMassKg
    };

    private static void Write(BodyMeasurement m, HealthBodyMetric metric, decimal value)
    {
        switch (metric)
        {
            case HealthBodyMetric.Weight: m.WeightKg = value; break;
            case HealthBodyMetric.BodyFat: m.BodyFatPercent = value; break;
            default: m.LeanMassKg = value; break;
        }
    }

    private static decimal? Bounded(decimal? value, decimal min, decimal max) =>
        value is { } v && v >= min && v <= max ? Math.Round(v, 0, MidpointRounding.AwayFromZero) : null;
}
