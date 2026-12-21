using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Domain.Analytics;

/// <summary>Série concluída de uma sessão finalizada, em formato plano para análises.</summary>
public sealed record SetRecord(
    Guid SessionId,
    DateOnly SessionDate,
    DateTime StartedAt,
    Guid SessionExerciseId,
    Guid ExerciseId,
    ExerciseType ExerciseType,
    bool IsUnilateral,
    int MuscleGroupId,
    Guid SetId,
    int SetNumber,
    SetType SetType,
    decimal? WeightKg,
    int? Reps,
    int? DurationSeconds,
    decimal? DistanceMeters,
    decimal? Rpe = null,
    int? Rir = null)
{
    public decimal Volume => VolumeCalculator.SetVolume(ExerciseType, IsUnilateral, true, WeightKg, Reps);

    /// <summary>Repetições em reserva registradas ou deduzidas (RIR; senão 10 − RPE; série até a falha = 0). Nulo se não informado.</summary>
    public decimal? RepsInReserve => EffortCalculator.RepsInReserve(SetType, Rpe, Rir);

    public decimal? EstimatedOneRepMax =>
        SetType == SetType.Warmup || !ExerciseMetrics.HasOneRepMax(ExerciseType) ? null : OneRepMaxCalculator.Estimate(WeightKg, Reps);
}

public sealed record RecordEvent(
    Guid ExerciseId,
    RecordType Type,
    decimal Value,
    decimal? WeightKg,
    int? Reps,
    decimal? PreviousValue,
    Guid SessionId,
    Guid? SetId,
    DateOnly SessionDate,
    DateTime AchievedAt)
{
    public bool IsImprovement => PreviousValue.HasValue;
}

/// <summary>
/// Calcula recordes pessoais a partir do histórico em ordem cronológica.
/// Séries de aquecimento não contam para recordes (exceto no volume da sessão, que segue a regra de volume).
/// Empates não geram novo recorde.
/// </summary>
public static class PersonalRecordCalculator
{
    public static IReadOnlyList<RecordEvent> Timeline(IEnumerable<SetRecord> records)
    {
        var events = new List<RecordEvent>();
        foreach (var byExercise in records.GroupBy(r => r.ExerciseId))
        {
            var bests = new Dictionary<(RecordType, decimal), decimal>();
            var sessions = byExercise
                .GroupBy(r => r.SessionId)
                .OrderBy(g => g.First().StartedAt)
                .ThenBy(g => g.Key);

            foreach (var session in sessions)
            {
                var first = session.First();
                var type = first.ExerciseType;
                var applicable = ExerciseMetrics.RecordTypesFor(type);
                var prSets = session.Where(s => s.SetType != SetType.Warmup).OrderBy(s => s.SetNumber).ToList();

                void Consider(RecordType recordType, decimal key, decimal value, decimal? weight, int? reps, Guid? setId)
                {
                    if (value <= 0) return;
                    var hasPrevious = bests.TryGetValue((recordType, key), out var previous);
                    if (hasPrevious && value <= previous) return;
                    bests[(recordType, key)] = value;
                    events.Add(new RecordEvent(byExercise.Key, recordType, value, weight, reps,
                        hasPrevious ? previous : null, session.Key, setId, first.SessionDate, first.StartedAt));
                }

                if (applicable.Contains(RecordType.MaxWeight))
                {
                    var best = prSets.Where(s => s.WeightKg > 0 && s.Reps > 0)
                        .OrderByDescending(s => s.WeightKg).ThenByDescending(s => s.Reps).FirstOrDefault();
                    if (best is not null) Consider(RecordType.MaxWeight, 0, best.WeightKg!.Value, best.WeightKg, best.Reps, best.SetId);
                }

                if (applicable.Contains(RecordType.MaxEstimatedOneRepMax))
                {
                    var best = prSets.Where(s => s.EstimatedOneRepMax is not null)
                        .OrderByDescending(s => s.EstimatedOneRepMax).FirstOrDefault();
                    if (best is not null) Consider(RecordType.MaxEstimatedOneRepMax, 0, best.EstimatedOneRepMax!.Value, best.WeightKg, best.Reps, best.SetId);
                }

                if (applicable.Contains(RecordType.MaxSessionVolume))
                    Consider(RecordType.MaxSessionVolume, 0, session.Sum(s => s.Volume), null, null, null);

                if (applicable.Contains(RecordType.MaxRepsAtWeight))
                {
                    foreach (var atWeight in prSets.Where(s => s.WeightKg > 0 && s.Reps > 0).GroupBy(s => Math.Round(s.WeightKg!.Value, 2)))
                    {
                        var best = atWeight.OrderByDescending(s => s.Reps).First();
                        Consider(RecordType.MaxRepsAtWeight, atWeight.Key, best.Reps!.Value, atWeight.Key, best.Reps, best.SetId);
                    }
                }

                if (applicable.Contains(RecordType.MaxReps))
                {
                    var best = prSets.Where(s => s.Reps > 0).OrderByDescending(s => s.Reps).FirstOrDefault();
                    if (best is not null) Consider(RecordType.MaxReps, 0, best.Reps!.Value, best.WeightKg, best.Reps, best.SetId);
                }

                if (applicable.Contains(RecordType.MaxDuration))
                {
                    var best = prSets.Where(s => s.DurationSeconds > 0).OrderByDescending(s => s.DurationSeconds).FirstOrDefault();
                    if (best is not null) Consider(RecordType.MaxDuration, 0, best.DurationSeconds!.Value, null, null, best.SetId);
                }

                if (applicable.Contains(RecordType.MaxDistance))
                {
                    var best = prSets.Where(s => s.DistanceMeters > 0).OrderByDescending(s => s.DistanceMeters).FirstOrDefault();
                    if (best is not null) Consider(RecordType.MaxDistance, 0, best.DistanceMeters!.Value, null, null, best.SetId);
                }
            }
        }
        return events;
    }

    /// <summary>Melhor marca atual por exercício/tipo (e por carga, no caso de repetições por carga).</summary>
    public static IReadOnlyList<RecordEvent> CurrentRecords(IEnumerable<SetRecord> records) =>
        Timeline(records)
            .GroupBy(e => (e.ExerciseId, e.Type, Key: e.Type == RecordType.MaxRepsAtWeight ? e.WeightKg : null))
            .Select(g => g.Last())
            .ToList();

    /// <summary>Recordes superados na sessão informada (não considera a primeira marca de um exercício/carga).</summary>
    public static IReadOnlyList<RecordEvent> NewRecordsInSession(IEnumerable<SetRecord> records, Guid sessionId) =>
        Timeline(records).Where(e => e.SessionId == sessionId && e.IsImprovement).ToList();
}

public sealed record SessionPoint(
    Guid SessionId,
    DateOnly Date,
    decimal? BestWeight,
    decimal? BestEstimatedOneRepMax,
    int TotalReps,
    int? BestReps,
    decimal Volume,
    int? BestDuration,
    int TotalDuration,
    decimal? TotalDistance,
    int Sets);

public sealed record PeriodValue(DateOnly PeriodStart, decimal Value);

public sealed record HeatmapCell(DateOnly Date, int Value, int Level);

public static class ProgressCalculator
{
    public static IReadOnlyList<SessionPoint> PerSession(IEnumerable<SetRecord> records) =>
        records.GroupBy(r => r.SessionId)
            .Select(g =>
            {
                var first = g.First();
                var lowerIsBetter = ExerciseMetrics.LowerWeightIsBetter(first.ExerciseType);
                var work = g.Where(s => s.SetType != SetType.Warmup).ToList();
                var weighted = work.Where(s => s.WeightKg > 0 && (s.Reps ?? 0) > 0).Select(s => s.WeightKg!.Value).ToList();
                var e1rm = work.Select(s => s.EstimatedOneRepMax).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                var reps = g.Where(s => s.Reps > 0).Select(s => s.Reps!.Value).ToList();
                var durations = g.Where(s => s.DurationSeconds > 0).Select(s => s.DurationSeconds!.Value).ToList();
                var distances = g.Where(s => s.DistanceMeters > 0).Select(s => s.DistanceMeters!.Value).ToList();
                return new SessionPoint(
                    g.Key,
                    first.SessionDate,
                    weighted.Count == 0 ? null : lowerIsBetter ? weighted.Min() : weighted.Max(),
                    e1rm.Count == 0 ? null : e1rm.Max(),
                    reps.Sum(),
                    reps.Count == 0 ? null : reps.Max(),
                    g.Sum(s => s.Volume),
                    durations.Count == 0 ? null : durations.Max(),
                    durations.Sum(),
                    distances.Count == 0 ? null : distances.Sum(),
                    g.Count());
            })
            .OrderBy(p => p.Date)
            .ToList();

    public static IReadOnlyList<PeriodValue> WeeklyVolume(IEnumerable<SetRecord> records, DateOnly from, DateOnly to, DayOfWeek firstDay)
    {
        var byWeek = records.GroupBy(r => FrequencyCalculator.StartOfWeek(r.SessionDate, firstDay))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Volume));
        return FrequencyCalculator.Weeks(from, to, firstDay)
            .Select(w => new PeriodValue(w, byWeek.GetValueOrDefault(w)))
            .ToList();
    }

    public static IReadOnlyList<PeriodValue> MonthlyVolume(IEnumerable<SetRecord> records, DateOnly from, DateOnly to)
    {
        var byMonth = records.GroupBy(r => new DateOnly(r.SessionDate.Year, r.SessionDate.Month, 1))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Volume));
        return FrequencyCalculator.Months(from, to)
            .Select(m => new PeriodValue(m, byMonth.GetValueOrDefault(m)))
            .ToList();
    }
}

/// <summary>Frequência de treino. Dias de descanso nunca são tratados como falhas: a sequência é medida em semanas.</summary>
public static class FrequencyCalculator
{
    public static DateOnly StartOfWeek(DateOnly date, DayOfWeek firstDay)
    {
        var diff = ((int)date.DayOfWeek - (int)firstDay + 7) % 7;
        return date.AddDays(-diff);
    }

    public static IEnumerable<DateOnly> Weeks(DateOnly from, DateOnly to, DayOfWeek firstDay)
    {
        for (var w = StartOfWeek(from, firstDay); w <= to; w = w.AddDays(7))
            yield return w;
    }

    public static IEnumerable<DateOnly> Months(DateOnly from, DateOnly to)
    {
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
            yield return m;
    }

    /// <summary>Semanas consecutivas com pelo menos um treino. A semana atual, se ainda sem treino, não quebra a sequência.</summary>
    public static int CurrentWeeklyStreak(IEnumerable<DateOnly> sessionDates, DateOnly today, DayOfWeek firstDay)
    {
        var weeks = sessionDates.Select(d => StartOfWeek(d, firstDay)).ToHashSet();
        var cursor = StartOfWeek(today, firstDay);
        if (!weeks.Contains(cursor)) cursor = cursor.AddDays(-7);
        var streak = 0;
        while (weeks.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-7);
        }
        return streak;
    }

    public static int BestWeeklyStreak(IEnumerable<DateOnly> sessionDates, DayOfWeek firstDay)
    {
        var weeks = sessionDates.Select(d => StartOfWeek(d, firstDay)).Distinct().OrderBy(d => d).ToList();
        int best = 0, run = 0;
        DateOnly? previous = null;
        foreach (var w in weeks)
        {
            run = previous is { } p && p.AddDays(7) == w ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = w;
        }
        return best;
    }

    public static IReadOnlyList<PeriodValue> SessionsPerWeek(IEnumerable<DateOnly> sessionDates, DateOnly from, DateOnly to, DayOfWeek firstDay)
    {
        var counts = sessionDates.Where(d => d >= from && d <= to)
            .GroupBy(d => StartOfWeek(d, firstDay)).ToDictionary(g => g.Key, g => (decimal)g.Count());
        return Weeks(from, to, firstDay).Select(w => new PeriodValue(w, counts.GetValueOrDefault(w))).ToList();
    }

    public static IReadOnlyList<PeriodValue> SessionsPerMonth(IEnumerable<DateOnly> sessionDates, DateOnly from, DateOnly to)
    {
        var counts = sessionDates.Where(d => d >= from && d <= to)
            .GroupBy(d => new DateOnly(d.Year, d.Month, 1)).ToDictionary(g => g.Key, g => (decimal)g.Count());
        return Months(from, to).Select(m => new PeriodValue(m, counts.GetValueOrDefault(m))).ToList();
    }

    /// <summary>Heatmap estilo GitHub: nível 0 (sem treino) a 4, por quartis dos dias treinados.</summary>
    public static IReadOnlyList<HeatmapCell> BuildHeatmap(IReadOnlyDictionary<DateOnly, int> valuePerDay, DateOnly from, DateOnly to)
    {
        var nonZero = valuePerDay.Where(kv => kv.Key >= from && kv.Key <= to && kv.Value > 0)
            .Select(kv => kv.Value).OrderBy(v => v).ToList();
        int Quantile(double q) => nonZero.Count == 0 ? 0 : nonZero[(int)Math.Clamp(Math.Ceiling(q * nonZero.Count) - 1, 0, nonZero.Count - 1)];
        var q1 = Quantile(0.25);
        var q2 = Quantile(0.5);
        var q3 = Quantile(0.75);

        var cells = new List<HeatmapCell>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var v = valuePerDay.GetValueOrDefault(d);
            var level = v <= 0 ? 0 : v <= q1 ? 1 : v <= q2 ? 2 : v <= q3 ? 3 : 4;
            cells.Add(new HeatmapCell(d, v, level));
        }
        return cells;
    }
}
