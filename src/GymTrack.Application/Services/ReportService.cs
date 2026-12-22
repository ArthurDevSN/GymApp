using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>
/// Relatórios semanal, mensal e anual do perfil ativo, montados na hora a partir do histórico (nada é gravado). Cada
/// seção segue a regra da tela de origem: treinos finalizados, uma fonte por dia na atividade, médias só dos dias
/// registrados na alimentação e na água, último peso de cada dia e a medida digitada antes da importada.
/// </summary>
public sealed class ReportService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    /// <summary>O relatório do período de <paramref name="period"/> que contém <paramref name="day"/> (hoje, se omitido; um dia futuro vira hoje).</summary>
    public async Task<PeriodReport> BuildAsync(ReportPeriod period, DateOnly? day = null, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        var today = clock.Today;
        var firstDay = settings.FirstDayOfWeek;
        var range = ReportPeriods.For(period, day ?? today, today, firstDay);
        var previous = ReportPeriods.Previous(range);
        var previousFull = ReportPeriods.PreviousFull(range);
        var buckets = ReportPeriods.Buckets(range, firstDay);
        var goals = DailyGoals.From(settings);
        var profile = uow.ProfileId is { } id ? await uow.Profiles.GetAsync(id, ct) : null;

        // Treino: sessões finalizadas do trecho anterior até o fim do período.
        var sessions = await uow.Sessions.GetSessionDaysAsync(previous.Start, range.Through, ct);
        var periodSets = await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(null, range.Start, range.Through), ct);
        var training = Training(range, previous, buckets, firstDay, sessions, periodSets);

        // Recordes e força: todo o histórico dos exercícios treinados no período (um recorde depende das marcas anteriores).
        var trained = periodSets.Select(r => r.ExerciseId).Distinct().ToList();
        var history = trained.Count == 0
            ? []
            : await uow.Sessions.GetSetRecordsAsync(new SetRecordFilter(trained, null, range.Through), ct);
        var exercises = trained.Count == 0
            ? new Dictionary<Guid, Exercise>()
            : (await uow.Exercises.GetManyAsync(trained, ct)).ToDictionary(e => e.Id);

        // Atividade, alimentação, água e corpo.
        var resolved = ActivitySourcePolicy.Resolve(await uow.DailyHealthValues.ListAsync(previous.Start, range.Through, ct));
        var food = await uow.FoodEntries.ListAsync(previous.Start, range.Through, ct);
        var water = HydrationRules.DailyTotals(await uow.WaterEntries.ListAsync(previous.Start, range.Through, ct));
        var measurements = await uow.BodyMeasurements.ListAsync(null, range.Through, ct);
        var circumferences = BodyCircumferenceService.Preferred(await uow.BodyCircumferences.ListAsync(ct))
            .Where(c => c.MeasuredOn <= range.Through).ToList();

        return new PeriodReport(
            range,
            previous,
            previousFull,
            buckets,
            ReportPeriods.CanGoBack(range),
            ReportPeriods.CanGoForward(range, today),
            profile?.Name ?? "",
            settings.WeightUnit,
            clock.UtcNow,
            training,
            Records(range, previous, history, exercises),
            Strength(range, previousFull, history, exercises),
            new ActivityReport(
                ActivityStatistics.Summarize(resolved, DailyMetric.Steps, range.Start, range.Through, goals.Steps),
                ActivityStatistics.Summarize(resolved, DailyMetric.Steps, previous.Start, previous.Through, goals.Steps),
                ActivityStatistics.Summarize(resolved, DailyMetric.Distance, range.Start, range.Through),
                ActivityStatistics.Summarize(resolved, DailyMetric.Distance, previous.Start, previous.Through),
                ActivityStatistics.Summarize(resolved, DailyMetric.ActiveEnergy, range.Start, range.Through),
                ActivityStatistics.Summarize(resolved, DailyMetric.ActiveEnergy, previous.Start, previous.Through),
                goals.Steps),
            new NutritionReport(
                NutritionService.History(range.Start, range.Through, food, goals),
                NutritionService.History(previous.Start, previous.Through, food, goals)),
            new WaterReport(Water(water, range, goals.WaterMl), Water(water, previous, goals.WaterMl), goals.WaterMl),
            Body(range, measurements, circumferences));
    }

    // ---------- Regras de cada seção (internas para os testes) ----------

    internal static TrainingReport Training(ReportRange range, ReportRange previous, IReadOnlyList<ReportBucket> buckets,
        DayOfWeek firstDay, IReadOnlyList<SessionDay> sessions, IReadOnlyList<SetRecord> periodSets)
    {
        var current = sessions.Where(s => range.Contains(s.Date)).ToList();
        var before = sessions.Where(s => previous.Contains(s.Date)).ToList();
        var weekly = range.Period == ReportPeriod.Week;
        (int WithTraining, int Weeks)? weeks = weekly ? null : ReportPeriods.WeeksWithTraining(range, current.Select(s => s.Date), firstDay);

        return new TrainingReport(
            Totals(current),
            Totals(before),
            weeks?.WithTraining,
            weeks?.Weeks,
            weekly ? null : ReportPeriods.SessionsPerWeek(current.Count, range),
            weekly ? null : ReportPeriods.SessionsPerWeek(before.Count, previous),
            buckets.Select(b =>
            {
                if (b.Start > range.Through) return new BucketTraining(b, null, null);
                var inBucket = current.Where(s => s.Date >= b.Start && s.Date <= b.End).ToList();
                return new BucketTraining(b, inBucket.Count, inBucket.Sum(s => s.Volume));
            }).ToList(),
            periodSets.Where(s => s.SetType != SetType.Warmup)
                .GroupBy(s => s.MuscleGroupId)
                .Select(g => new MuscleGroupSets(g.Key, g.Count()))
                .OrderByDescending(g => g.Sets).ThenBy(g => g.MuscleGroupId)
                .ToList());
    }

    internal static TrainingTotals Totals(IReadOnlyCollection<SessionDay> sessions) =>
        sessions.Count == 0
            ? TrainingTotals.Empty
            : new TrainingTotals(sessions.Count, sessions.Select(s => s.Date).Distinct().Count(), sessions.Sum(s => s.Sets),
                sessions.Sum(s => s.Volume), sessions.Sum(s => s.DurationSeconds));

    /// <summary>
    /// Recordes superados no período, um por exercício e tipo (o último do período, que é a melhor marca nele), em ordem
    /// de importância (carga, 1RM estimado, repetições, duração e distância, volume, repetições por carga) e de data.
    /// </summary>
    internal static RecordsReport Records(ReportRange range, ReportRange previous, IReadOnlyList<SetRecord> history,
        IReadOnlyDictionary<Guid, Exercise> exercises)
    {
        var timeline = PersonalRecordCalculator.Timeline(history);
        var all = timeline
            .Where(e => e.IsImprovement && range.Contains(e.SessionDate) && exercises.ContainsKey(e.ExerciseId))
            .GroupBy(e => (e.ExerciseId, e.Type, Key: e.Type == RecordType.MaxRepsAtWeight ? e.WeightKg : null))
            .Select(g => g.Last())
            .OrderBy(e => Priority(e.Type)).ThenByDescending(e => e.SessionDate).ThenBy(e => exercises[e.ExerciseId].Name, StringComparer.CurrentCulture)
            .Select(e => new ReportRecord(e.ExerciseId, exercises[e.ExerciseId].Name, exercises[e.ExerciseId].Type, e.Type, e.Value,
                e.WeightKg, e.Reps, e.PreviousValue, e.SessionDate))
            .ToList();
        // No trecho anterior só contam os exercícios treinados também neste período (o histórico carregado é o deles).
        var previousCount = timeline
            .Where(e => e.IsImprovement && previous.Contains(e.SessionDate))
            .Select(e => (e.ExerciseId, e.Type, Key: e.Type == RecordType.MaxRepsAtWeight ? e.WeightKg : null))
            .Distinct()
            .Count();
        return new RecordsReport(all, previousCount);
    }

    private static int Priority(RecordType type) => type switch
    {
        RecordType.MaxWeight => 0,
        RecordType.MaxEstimatedOneRepMax => 1,
        RecordType.MaxReps or RecordType.MaxDuration or RecordType.MaxDistance => 2,
        RecordType.MaxSessionVolume => 3,
        _ => 4
    };

    /// <summary>
    /// Melhor 1RM estimado dos exercícios mais treinados do período (mais séries válidas), comparado com o melhor do
    /// período anterior inteiro. Só exercícios com 1RM estimado (carga e repetições).
    /// </summary>
    internal static IReadOnlyList<StrengthChange> Strength(ReportRange range, ReportRange previousFull, IReadOnlyList<SetRecord> history,
        IReadOnlyDictionary<Guid, Exercise> exercises) =>
        history
            .Where(s => s.EstimatedOneRepMax is not null && exercises.ContainsKey(s.ExerciseId))
            .GroupBy(s => s.ExerciseId)
            .Select(g =>
            {
                var current = g.Where(s => range.Contains(s.SessionDate)).ToList();
                var before = g.Where(s => previousFull.Contains(s.SessionDate)).ToList();
                return current.Count == 0
                    ? null
                    : new StrengthChange(g.Key, exercises[g.Key].Name, current.Count, current.Max(s => s.EstimatedOneRepMax!.Value),
                        before.Count == 0 ? null : before.Max(s => s.EstimatedOneRepMax!.Value));
            })
            .OfType<StrengthChange>()
            .OrderByDescending(s => s.Sets).ThenBy(s => s.ExerciseName, StringComparer.CurrentCulture)
            .Take(StrengthChange.MaxExercises)
            .ToList();

    internal static WaterTotals Water(IReadOnlyList<(DateOnly Date, int TotalMl)> days, ReportRange range, int? goalMl)
    {
        var inRange = days.Where(d => range.Contains(d.Date)).ToList();
        if (inRange.Count == 0) return goalMl is null ? WaterTotals.Empty : WaterTotals.Empty with { DaysGoalReached = 0 };
        return new WaterTotals(inRange.Count, Math.Round((decimal)inRange.Average(d => d.TotalMl), 0, MidpointRounding.AwayFromZero),
            goalMl is { } goal ? inRange.Count(d => d.TotalMl >= goal) : null);
    }

    internal static BodyReport Body(ReportRange range, IReadOnlyList<BodyMeasurement> measurements, IReadOnlyList<BodyCircumference> circumferences)
    {
        var readings = measurements.Select(BodyMeasurementService.Reading).ToList();
        var weights = BodyMetrics.DailyLast(readings, r => r.WeightKg);
        var fat = BodyMetrics.DailyLast(readings, r => r.BodyFatPercent);
        var weightsInRange = weights.Where(w => range.Contains(w.Date)).ToList();
        var fatInRange = fat.Where(f => range.Contains(f.Date)).ToList();

        var points = WeightTrend.Points(weights);
        var hasEarlier = weights.Any(w => w.Date < range.Start);
        decimal? trendAtStart = hasEarlier
            ? WeightTrend.TrendOn(points, range.Start.AddDays(-1))
            : weightsInRange.Count >= 2 ? WeightTrend.TrendOn(points, weightsInRange[0].Date) : null;
        decimal? trendAtEnd = weightsInRange.Count > 0 ? WeightTrend.TrendOn(points, range.Through) : null;

        var measured = circumferences
            .GroupBy(c => c.Site)
            .Select(g =>
            {
                var ordered = g.OrderBy(c => c.MeasuredOn).ToList();
                var inRange = ordered.Where(c => range.Contains(c.MeasuredOn)).ToList();
                if (inRange.Count == 0) return null;
                var reference = ordered.LastOrDefault(c => c.MeasuredOn < range.Start) ?? (inRange.Count >= 2 ? inRange[0] : null);
                return new MeasurementChange(g.Key, new DatedValue(inRange[^1].MeasuredOn, inRange[^1].ValueCm),
                    reference is null ? null : new DatedValue(reference.MeasuredOn, reference.ValueCm));
            })
            .OfType<MeasurementChange>()
            .OrderBy(m => m.Site)
            .ToList();

        return new BodyReport(
            weightsInRange.Count,
            weightsInRange.Count == 0 ? null : new DatedValue(weightsInRange[0].Date, weightsInRange[0].Value),
            weightsInRange.Count == 0 ? null : new DatedValue(weightsInRange[^1].Date, weightsInRange[^1].Value),
            trendAtEnd is null ? null : trendAtStart,
            trendAtEnd,
            fatInRange.Count == 0 ? null : new DatedValue(fatInRange[0].Date, fatInRange[0].Value),
            fatInRange.Count == 0 ? null : new DatedValue(fatInRange[^1].Date, fatInRange[^1].Value),
            measured);
    }
}
