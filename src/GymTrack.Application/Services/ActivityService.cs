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
/// Atividade diária do perfil (passos, distância, energia ativa, frequência cardíaca) e atividades físicas fora da
/// musculação. Vale uma fonte por dia e métrica (<see cref="ActivitySourcePolicy"/>); os valores digitados ficam
/// numa fonte própria e nunca alteram os importados.
/// </summary>
public sealed class ActivityService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>Dias da tela de atividade (séries e médias de 30 dias).</summary>
    public const int OverviewDays = 30;
    public const int RecentDayCount = 14;
    public const int RecentSessionCount = 10;
    public const int MaxSessionMinutes = 24 * 60;
    public const decimal MaxSessionKm = 1000;

    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public async Task<ActivityOverview> GetOverviewAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        var from = today.AddDays(-(OverviewDays - 1));
        var values = await uow.DailyHealthValues.ListAsync(from, today, ct);
        var resolved = ActivitySourcePolicy.Resolve(values);
        var goal = (await uow.Settings.GetAsync(ct)).DailyStepGoal;
        var days = ToDays(resolved, values);
        var sessions = await uow.ActivitySessions.ListRecentAsync(RecentSessionCount, ct);

        return new ActivityOverview(
            from,
            today,
            days.FirstOrDefault(d => d.Date == today),
            goal,
            Series(resolved, DailyMetric.Steps),
            Series(resolved, DailyMetric.ActiveEnergy),
            ActivityStatistics.Summarize(resolved, DailyMetric.Steps, today.AddDays(-6), today, goal),
            ActivityStatistics.Summarize(resolved, DailyMetric.Steps, from, today, goal),
            ActivityStatistics.Summarize(resolved, DailyMetric.Distance, from, today),
            ActivityStatistics.Summarize(resolved, DailyMetric.ActiveEnergy, from, today),
            ActivityStatistics.Summarize(resolved, DailyMetric.RestingHeartRate, from, today),
            days.OrderByDescending(d => d.Date).Take(RecentDayCount).ToList(),
            await WithOverlapsAsync(uow, sessions, ct),
            await uow.DailyHealthValues.CountDaysAsync(ct),
            await uow.ActivitySessions.CountAsync(ct));
    }

    /// <summary>Dias com algum valor entre as datas (inclusivas), do mais recente para o mais antigo.</summary>
    public async Task<IReadOnlyList<ActivityDay>> ListDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var values = await uow.DailyHealthValues.ListAsync(from, to, ct);
        return ToDays(ActivitySourcePolicy.Resolve(values), values).OrderByDescending(d => d.Date).ToList();
    }

    /// <summary>Um dia: o valor de cada fonte, qual vale, e as atividades físicas do dia.</summary>
    public async Task<ActivityDayDetail> GetDayAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var values = await uow.DailyHealthValues.ListAsync(date, date, ct);
        var used = ActivitySourcePolicy.Resolve(values).ToDictionary(v => v.Metric, v => v.Source);
        var items = values
            .OrderBy(v => v.Metric).ThenBy(v => ActivitySourcePolicy.Rank(v.Source))
            .Select(v => new ActivitySourceValue(v.Metric, v.Source, v.Value, v.Origin, used.GetValueOrDefault(v.Metric) == v.Source, v.IsSample))
            .ToList();
        var sessions = await uow.ActivitySessions.ListAsync(date, date, ct);
        return new ActivityDayDetail(date, items, await WithOverlapsAsync(uow, sessions, ct));
    }

    /// <summary>
    /// Grava os valores digitados de um dia. Métrica sem valor apaga o digitado (volta a valer o das outras fontes);
    /// os valores importados não são alterados.
    /// </summary>
    public async Task SaveDayAsync(ActivityDayInput input, CancellationToken ct = default)
    {
        var values = Validate(input, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var now = clock.UtcNow;
        var existing = (await uow.DailyHealthValues.ListTrackedAsync(DataSource.Manual, input.Date, input.Date, ct))
            .ToDictionary(v => v.Metric);
        foreach (var (metric, value) in values)
        {
            existing.TryGetValue(metric, out var row);
            if (value is not { } v)
            {
                if (row is not null) uow.DailyHealthValues.Remove(row);
                continue;
            }
            if (row is null)
            {
                uow.DailyHealthValues.Add(new DailyHealthValue
                {
                    Date = input.Date, Metric = metric, Source = DataSource.Manual, Value = v, CreatedAt = now, UpdatedAt = now
                });
            }
            else if (row.Value != v || row.IsSample)
            {
                row.Value = v;
                row.IsSample = false; // corrigido por quem usa o app: deixa de ser exemplo
                row.UpdatedAt = now;
            }
        }
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Valida os valores digitados e devolve cada métrica já na unidade gravada (metros, kcal, bpm).</summary>
    internal static IReadOnlyList<(DailyMetric Metric, decimal? Value)> Validate(ActivityDayInput input, DateOnly today)
    {
        var validator = new Validator()
            .Must(input.Date.Year >= 1900, "Informe uma data válida.")
            .Must(input.Date <= today, "A data não pode estar no futuro.");
        decimal? meters = input.DistanceKm is { } km ? Math.Round(km * 1000m, 0, MidpointRounding.AwayFromZero) : null;
        (DailyMetric Metric, decimal? Value)[] values =
        [
            (DailyMetric.Steps, input.Steps),
            (DailyMetric.Distance, meters),
            (DailyMetric.ActiveEnergy, input.ActiveEnergyKcal is { } kcal ? DailyMetricRules.Round(DailyMetric.ActiveEnergy, kcal) : null),
            (DailyMetric.RestingHeartRate, input.RestingHeartRate),
            (DailyMetric.AverageHeartRate, input.AverageHeartRate)
        ];
        foreach (var (metric, value) in values)
            if (value is { } v && !DailyMetricRules.IsValid(metric, v))
                validator.Must(false, RangeMessage(metric));
        validator.ThrowIfInvalid();
        return values;
    }

    internal static string RangeMessage(DailyMetric metric)
    {
        var (min, max) = DailyMetricRules.Range(metric);
        return metric switch
        {
            DailyMetric.Steps => $"Os passos devem ficar entre {Labels.Integer((int)min)} e {Labels.Integer((int)max)}.",
            DailyMetric.Distance => $"A distância deve ficar entre 0 e {Labels.Integer((int)(max / 1000))} km.",
            DailyMetric.ActiveEnergy => $"A energia ativa deve ficar entre 0 e {Labels.Integer((int)max)} kcal.",
            DailyMetric.RestingHeartRate => $"A frequência cardíaca de repouso deve ficar entre {min:0} e {max:0} bpm.",
            DailyMetric.AverageHeartRate => $"A frequência cardíaca média deve ficar entre {min:0} e {max:0} bpm.",
            _ => "Valor fora da faixa aceita."
        };
    }

    // ---------- Atividades físicas ----------

    public async Task<ActivitySessionItem?> GetSessionAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var session = await uow.ActivitySessions.GetAsync(id, ct);
        return session is null ? null : (await WithOverlapsAsync(uow, [session], ct))[0];
    }

    /// <summary>Atividades com início entre as datas (inclusivas), da mais recente para a mais antiga.</summary>
    public async Task<IReadOnlyList<ActivitySessionItem>> ListSessionsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await WithOverlapsAsync(uow, await uow.ActivitySessions.ListAsync(from, to, ct), ct);
    }

    /// <summary>Registra (sem <paramref name="id"/>) ou corrige uma atividade digitada. Devolve o id.</summary>
    public async Task<Guid> SaveSessionAsync(Guid? id, ActivitySessionInput input, CancellationToken ct = default)
    {
        var (start, end) = Validate(input, clock);
        await using var uow = await uowFactory.CreateAsync();
        var now = clock.UtcNow;
        ActivitySession entity;
        if (id is { } existing)
        {
            entity = await uow.ActivitySessions.GetAsync(existing, ct) ?? throw new NotFoundException("Atividade não encontrada.");
            if (entity.Source != DataSource.Manual)
                throw new DomainException(ImportedSessionMessage(entity.Source));
        }
        else
        {
            entity = new ActivitySession { Source = DataSource.Manual, CreatedAt = now };
            uow.ActivitySessions.Add(entity);
        }

        entity.Kind = input.Kind;
        entity.Date = input.Date;
        entity.StartedAt = start;
        entity.EndedAt = end;
        entity.Title = input.Title.NullIfBlank();
        entity.DistanceMeters = input.DistanceKm is { } km ? Math.Round(km * 1000m, 0, MidpointRounding.AwayFromZero) : null;
        entity.ActiveEnergyKcal = input.ActiveEnergyKcal is { } kcal ? Math.Round(kcal, 0, MidpointRounding.AwayFromZero) : null;
        entity.Steps = input.Steps;
        entity.AverageHeartRate = input.AverageHeartRate;
        entity.Notes = input.Notes.NullIfBlank();
        entity.IsSample = false;
        entity.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        return entity.Id;
    }

    /// <summary>Exclui uma atividade digitada. As importadas são espelho da origem e saem por lá.</summary>
    public async Task DeleteSessionAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var entity = await uow.ActivitySessions.GetAsync(id, ct) ?? throw new NotFoundException("Atividade não encontrada.");
        if (entity.Source is DataSource.HealthConnect or DataSource.HealthKit)
            throw new DomainException(ImportedSessionMessage(entity.Source));
        uow.ActivitySessions.Remove(entity);
        await uow.SaveChangesAsync(ct);
    }

    internal static string ImportedSessionMessage(DataSource source) =>
        $"Esta atividade veio do {Labels.Source(source)} e acompanha o que está lá. Para corrigi-la ou apagá-la, use o app de origem: " +
        "a próxima atualização traz a mudança.";

    internal static (DateTime Start, DateTime End) Validate(ActivitySessionInput input, IClock clock)
    {
        var validator = new Validator()
            .Must(Enum.IsDefined(input.Kind), "Escolha o tipo de atividade.")
            .Must(input.Date.Year >= 1900, "Informe uma data válida.")
            .Must(input.DurationMinutes is >= 1 and <= MaxSessionMinutes, $"A duração deve ficar entre 1 e {Labels.Integer(MaxSessionMinutes)} minutos.")
            .Must(input.DistanceKm is null || input.DistanceKm is >= 0 and <= MaxSessionKm, $"A distância deve ficar entre 0 e {Labels.Integer((int)MaxSessionKm)} km.")
            .Must(input.ActiveEnergyKcal is null || input.ActiveEnergyKcal is >= 0 and <= 20_000, "A energia ativa deve ficar entre 0 e 20.000 kcal.")
            .Must(input.Steps is null || input.Steps is >= 0 and <= 200_000, "Os passos devem ficar entre 0 e 200.000.")
            .Must(input.AverageHeartRate is null || input.AverageHeartRate is >= 20 and <= 250, "A frequência cardíaca média deve ficar entre 20 e 250 bpm.")
            .MaxLength(input.Title, "O título", ActivitySession.TitleMaxLength)
            .MaxLength(input.Notes, "Observações", ActivitySession.NotesMaxLength);
        var start = clock.ToUtc(input.Date.ToDateTime(input.StartTime));
        validator.Must(start <= clock.UtcNow + FutureTolerance, "O início não pode estar no futuro.");
        validator.ThrowIfInvalid();
        return (start, start.AddMinutes(input.DurationMinutes));
    }

    // ---------- Apoio ----------

    private static List<ActivityDay> ToDays(IReadOnlyList<ResolvedDailyValue> resolved, IReadOnlyList<DailyHealthValue> values)
    {
        var samples = values.GroupBy(v => v.Date).ToDictionary(g => g.Key, g => g.All(v => v.IsSample));
        return resolved.GroupBy(v => v.Date)
            .Select(g => new ActivityDay(g.Key,
                g.Select(v => new ActivityValue(v.Metric, v.Value, v.Source, v.Origin, v.SourceCount)).ToList(),
                samples.GetValueOrDefault(g.Key)))
            .ToList();
    }

    private static IReadOnlyList<ActivityPoint> Series(IReadOnlyList<ResolvedDailyValue> resolved, DailyMetric metric) =>
        resolved.Where(v => v.Metric == metric).Select(v => new ActivityPoint(v.Date, v.Value)).ToList();

    /// <summary>Sinaliza as atividades que coincidem com um treino concluído do GymTrack (o mesmo esforço visto por dois apps).</summary>
    private static async Task<IReadOnlyList<ActivitySessionItem>> WithOverlapsAsync(IUnitOfWork uow, IReadOnlyList<ActivitySession> sessions, CancellationToken ct)
    {
        if (sessions.Count == 0) return [];
        var from = sessions.Min(s => s.Date).AddDays(-1);
        var to = sessions.Max(s => s.Date).AddDays(1);
        var workouts = await uow.Sessions.ListCompletedAsync(new SessionFilter(from, to), ct);
        return sessions.Select(s =>
        {
            var overlap = workouts.FirstOrDefault(w => w.EndedAt is { } end && w.StartedAt < s.EndedAt && end > s.StartedAt);
            return new ActivitySessionItem(s.Id, s.Date, s.StartedAt, s.EndedAt, s.Kind, s.Title, s.DistanceMeters, s.ActiveEnergyKcal,
                s.Steps, s.AverageHeartRate, s.Notes, s.Source, s.Origin, s.IsSample, overlap?.Name);
        }).ToList();
    }
}
