using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using Xunit;

namespace GymTrack.UnitTests;

internal static class TrainingData
{
    public static readonly Guid Bench = Guid.NewGuid();
    public static readonly Guid Row = Guid.NewGuid();
    public static readonly Guid Thruster = Guid.NewGuid();
    public static readonly Guid Bike = Guid.NewGuid();

    public static readonly IReadOnlyDictionary<Guid, IReadOnlyCollection<int>> Secondary = new Dictionary<Guid, IReadOnlyCollection<int>>
    {
        [Bench] = [MuscleGroupIds.Triceps, MuscleGroupIds.Shoulders],
        [Row] = [MuscleGroupIds.Biceps],
        [Thruster] = [MuscleGroupIds.Quadriceps, MuscleGroupIds.Shoulders, MuscleGroupIds.Glutes],
        [Bike] = [MuscleGroupIds.Quadriceps]
    };

    public static List<SetRecord> Sets(
        Guid exercise, int muscle, DateTime at, int count, decimal? weight = 60, int? reps = 10,
        int? rir = null, decimal? rpe = null, SetType type = SetType.Working, ExerciseType exerciseType = ExerciseType.WeightReps,
        Guid? session = null, int? duration = null)
    {
        var sessionId = session ?? Guid.NewGuid();
        var sessionExerciseId = Guid.NewGuid();
        return Enumerable.Range(1, count)
            .Select(i => new SetRecord(sessionId, DateOnly.FromDateTime(at), at, sessionExerciseId, exercise, exerciseType, false, muscle,
                Guid.NewGuid(), i, type, weight, reps, duration, null, rpe, rir))
            .ToList();
    }
}

public class MuscleRecoveryCalculatorTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Typical_session_starts_low_and_recovers_over_time()
    {
        var sets = TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 6);

        var now = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now);
        Assert.Equal(20, now[MuscleGroupIds.Chest].Percent);           // 100 × (1 − 6 ÷ (1,25 × 6))
        Assert.Equal(RecoveryLevel.Low, now[MuscleGroupIds.Chest].Level);
        Assert.Equal(60, now[MuscleGroupIds.Triceps].Percent);         // secundário: 6 × 0,5 = 3
        Assert.Equal(RecoveryLevel.Intermediate, now[MuscleGroupIds.Triceps].Level);
        Assert.Equal(100, now[MuscleGroupIds.Back].Percent);
        Assert.Equal(50, now[MuscleGroupIds.Chest].HoursToHigh);       // 36 × ln(6 ÷ 1,5) = 49,9 h
        Assert.Equal(17, now[MuscleGroupIds.Triceps].HoursToHigh);     // 24 × ln(3 ÷ 1,5) = 16,6 h
        Assert.False(now[MuscleGroupIds.Chest].IsPersonalCapacity);
        Assert.True(now[MuscleGroupIds.Chest].LastWasDirect);
        Assert.False(now[MuscleGroupIds.Triceps].LastWasDirect);
        Assert.True(now.HasRecentTraining);
        Assert.False(now.UsesEffort);

        var nextDay = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now.AddHours(24));
        Assert.Equal(59, nextDay[MuscleGroupIds.Chest].Percent);
        Assert.Equal(RecoveryLevel.Intermediate, nextDay[MuscleGroupIds.Chest].Level);

        var later = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now.AddHours(50));
        Assert.Equal(80, later[MuscleGroupIds.Chest].Percent);
        Assert.Equal(RecoveryLevel.High, later[MuscleGroupIds.Chest].Level);
        Assert.Null(later[MuscleGroupIds.Chest].HoursToHigh);
    }

    [Fact]
    public void Effort_from_rir_or_rpe_changes_the_estimate()
    {
        var failure = MuscleRecoveryCalculator.Estimate(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 6, rir: 0), TrainingData.Secondary, Now);
        Assert.Equal(4, failure[MuscleGroupIds.Chest].Percent);        // 6 × 1,2 = 7,2
        Assert.True(failure.UsesEffort);

        var easy = MuscleRecoveryCalculator.Estimate(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 6, rpe: 7), TrainingData.Secondary, Now);
        Assert.Equal(28, easy[MuscleGroupIds.Chest].Percent);          // RPE 7 = RIR 3: 6 × 0,9 = 5,4

        Assert.Equal(1m, MuscleRecoveryCalculator.EffortFactor(null));
        Assert.Equal(0.6m, MuscleRecoveryCalculator.EffortFactor(9));
        Assert.Equal(1.2m, MuscleRecoveryCalculator.EffortFactor(0));
        Assert.Equal(0m, EffortCalculator.RepsInReserve(SetType.Failure, null, null));
        Assert.Null(EffortCalculator.RepsInReserve(SetType.Working, null, null));
        Assert.Equal(1.5m, EffortCalculator.RepsInReserve(SetType.Working, 8.5m, null));
        Assert.Equal(2m, EffortCalculator.RepsInReserve(SetType.Working, 7m, 2));
    }

    [Fact]
    public void Set_size_is_relative_to_the_usual_sets_of_the_exercise()
    {
        var heavy = TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now.AddDays(-9), 3, weight: 100);
        var light = TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 3, weight: 50);
        var stimuli = MuscleRecoveryCalculator.Stimuli([.. heavy, .. light], TrainingData.Secondary)
            .Where(s => s.MuscleGroupId == MuscleGroupIds.Chest).ToList();

        // mediana de 500, 500, 500, 1000, 1000 e 1000 = 750: 1000/750 e 500/750 ficam nos limites 1,25 e 0,75
        Assert.All(stimuli.Where(s => s.At == Now), s => Assert.Equal(0.75m, s.Magnitude));
        Assert.All(stimuli.Where(s => s.At < Now), s => Assert.Equal(1.25m, s.Magnitude));
        Assert.Equal(1m, MuscleRecoveryCalculator.MagnitudeFactor(500, null));
    }

    [Fact]
    public void Capacity_comes_from_the_usual_sessions_of_the_group()
    {
        var sets = new List<SetRecord>();
        foreach (var days in new[] { 20, 15, 12 })
            sets.AddRange(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now.AddDays(-days), 10));
        sets.AddRange(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 10));

        var report = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now);
        var chest = report[MuscleGroupIds.Chest];
        Assert.True(chest.IsPersonalCapacity);
        Assert.Equal(10m, chest.Capacity);
        Assert.Equal(20, chest.Percent);                                // sessões de 12+ dias atrás já não pesam
        Assert.False(report[MuscleGroupIds.Triceps].IsPersonalCapacity); // triceps só como secundário
        Assert.Equal(MuscleRecoveryCalculator.DefaultCapacity, report[MuscleGroupIds.Triceps].Capacity);
    }

    [Fact]
    public void Warmups_and_cardio_are_ignored_and_full_body_counts_only_the_secondary_groups()
    {
        List<SetRecord> sets =
        [
            .. TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now, 4, type: SetType.Warmup),
            .. TrainingData.Sets(TrainingData.Bike, MuscleGroupIds.Cardio, Now, 1, weight: null, reps: null, exerciseType: ExerciseType.Cardio, duration: 1800),
            .. TrainingData.Sets(TrainingData.Thruster, MuscleGroupIds.FullBody, Now, 4)
        ];
        var report = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now);

        Assert.Equal(100, report[MuscleGroupIds.Chest].Percent);
        Assert.Equal(2m, report[MuscleGroupIds.Quadriceps].WeeklySets);   // 4 × 0,5, só do thruster
        Assert.Equal(0, report[MuscleGroupIds.Quadriceps].WeeklyDirectSets);
        Assert.Equal(4, report[MuscleGroupIds.Quadriceps].WeeklyIndirectSets);
        Assert.Equal(12, report.Muscles.Count);
        Assert.DoesNotContain(report.Muscles, m => m.MuscleGroupId is MuscleGroupIds.FullBody or MuscleGroupIds.Cardio);
    }

    [Fact]
    public void Weekly_distribution_compares_with_fully_covered_previous_weeks()
    {
        var shortHistory = MuscleRecoveryCalculator.Estimate(TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddDays(-2), 8), TrainingData.Secondary, Now);
        Assert.Equal(8m, shortHistory[MuscleGroupIds.Back].WeeklySets);
        Assert.Null(shortHistory[MuscleGroupIds.Back].BaselineWeeklySets);

        var sets = new List<SetRecord>();
        foreach (var days in new[] { 34, 27, 20, 13 })
            sets.AddRange(TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddDays(-days), 10));
        sets.AddRange(TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddDays(-2), 14));
        var report = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now);
        Assert.Equal(14m, report[MuscleGroupIds.Back].WeeklySets);
        Assert.Equal(10m, report[MuscleGroupIds.Back].BaselineWeeklySets);
        Assert.Equal(7m, report[MuscleGroupIds.Biceps].WeeklySets);
        Assert.Equal(5m, report[MuscleGroupIds.Biceps].BaselineWeeklySets);
    }

    [Fact]
    public void Recommendations_list_recent_and_recovered_groups_and_rank_workouts()
    {
        List<SetRecord> sets =
        [
            .. TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Now.AddHours(-2), 6),
            .. TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddDays(-5), 6)
        ];
        var report = MuscleRecoveryCalculator.Estimate(sets, TrainingData.Secondary, Now);

        var recent = MuscleRecoveryCalculator.RecentlyTrained(report).Select(m => m.MuscleGroupId).ToList();
        Assert.Contains(MuscleGroupIds.Chest, recent);
        Assert.Contains(MuscleGroupIds.Triceps, recent);
        Assert.DoesNotContain(MuscleGroupIds.Back, recent);

        var recovered = MuscleRecoveryCalculator.MostRecovered(report).Select(m => m.MuscleGroupId).ToList();
        Assert.Equal([MuscleGroupIds.Back, MuscleGroupIds.Biceps], recovered.OrderBy(g => g).ToList());

        var push = MuscleRecoveryCalculator.Readiness(report, [new WorkoutTarget(MuscleGroupIds.Chest, 6), new WorkoutTarget(MuscleGroupIds.Triceps, 3)])!;
        var pull = MuscleRecoveryCalculator.Readiness(report, [new WorkoutTarget(MuscleGroupIds.Back, 6), new WorkoutTarget(MuscleGroupIds.Biceps, 3)])!;
        Assert.True(pull.Percent > push.Percent);
        Assert.Equal(RecoveryLevel.High, pull.Level);
        Assert.Equal([MuscleGroupIds.Chest], push.LowMuscles);
        Assert.Equal([MuscleGroupIds.Chest, MuscleGroupIds.Triceps], push.MainMuscles);
        Assert.Null(MuscleRecoveryCalculator.Readiness(report, [new WorkoutTarget(MuscleGroupIds.Cardio, 1)]));
    }

    [Fact]
    public void Recently_trained_groups_are_not_repeated_among_the_most_recovered()
    {
        var report = MuscleRecoveryCalculator.Estimate(
            TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddHours(-60), 1), TrainingData.Secondary, Now);

        Assert.Equal(RecoveryLevel.High, report[MuscleGroupIds.Back].Level);
        Assert.Contains(report[MuscleGroupIds.Back], MuscleRecoveryCalculator.RecentlyTrained(report));
        Assert.DoesNotContain(report[MuscleGroupIds.Back], MuscleRecoveryCalculator.MostRecovered(report));

        var later = MuscleRecoveryCalculator.Estimate(
            TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, Now.AddHours(-80), 1), TrainingData.Secondary, Now);
        Assert.Empty(MuscleRecoveryCalculator.RecentlyTrained(later));
        Assert.Contains(later[MuscleGroupIds.Back], MuscleRecoveryCalculator.MostRecovered(later));
    }
}

public class PlateauDetectionCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static List<SetRecord> Weekly(Guid exercise, params (decimal? Weight, int Reps)[] sessions) =>
        Weekly(exercise, ExerciseType.WeightReps, null, sessions);

    private static List<SetRecord> Weekly(Guid exercise, ExerciseType type, int[]? rir, params (decimal? Weight, int Reps)[] sessions)
    {
        var sets = new List<SetRecord>();
        for (var i = 0; i < sessions.Length; i++)
        {
            var date = Today.AddDays(-7 * (sessions.Length - 1 - i));
            var at = date.ToDateTime(new TimeOnly(18, 0), DateTimeKind.Utc);
            sets.AddRange(TrainingData.Sets(exercise, MuscleGroupIds.Chest, at, 3, sessions[i].Weight, sessions[i].Reps,
                rir: rir?[i], exerciseType: type));
        }
        return sets;
    }

    [Fact]
    public void Never_classifies_from_few_sessions_or_a_short_or_old_period()
    {
        var one = PlateauDetectionCalculator.Analyze(TrainingData.Bench, Weekly(TrainingData.Bench, (100, 8)), Today);
        Assert.Equal(TrendStatus.InsufficientData, one.Status);
        Assert.Equal(1, one.Sessions);

        var three = PlateauDetectionCalculator.Analyze(TrainingData.Bench, Weekly(TrainingData.Bench, (100, 8), (100, 8), (100, 8)), Today);
        Assert.Equal(TrendStatus.InsufficientData, three.Status);

        var dense = new List<SetRecord>();
        for (var d = 0; d < 6; d++)
            dense.AddRange(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, Today.AddDays(-2 * d).ToDateTime(new TimeOnly(18, 0), DateTimeKind.Utc), 3, 100, 8));
        Assert.Equal(TrendStatus.InsufficientData, PlateauDetectionCalculator.Analyze(TrainingData.Bench, dense, Today).Status);

        var old = Weekly(TrainingData.Bench, (100, 8), (100, 8), (100, 8), (100, 8), (100, 8));
        Assert.Equal(TrendStatus.InsufficientData, PlateauDetectionCalculator.Analyze(TrainingData.Bench, old, Today.AddDays(25)).Status);
    }

    [Fact]
    public void Rising_estimated_one_rep_max_is_progress()
    {
        var a = PlateauDetectionCalculator.Analyze(TrainingData.Bench,
            Weekly(TrainingData.Bench, (80, 8), (82.5m, 8), (85, 8), (87.5m, 8), (90, 8), (92.5m, 8)), Today);
        Assert.Equal(TrendStatus.Progressing, a.Status);
        Assert.Equal(TrendMetric.EstimatedOneRepMax, a.PrimaryMetric);
        Assert.Equal(6, a.Sessions);
        Assert.Equal(3, a.EarlierSessions);
        Assert.Equal(3, a.RecentSessions);
        Assert.Equal(35, a.SpanDays);
        Assert.Equal(1m, a.SessionsPerWeek);
        Assert.True(a.PrimaryImprovementPercent > 8);
    }

    [Fact]
    public void Same_performance_for_weeks_is_a_possible_plateau_with_its_indicators()
    {
        var a = PlateauDetectionCalculator.Analyze(TrainingData.Bench,
            Weekly(TrainingData.Bench, (100, 8), (100, 8), (100, 8), (100, 8), (100, 8), (100, 8)), Today);
        Assert.Equal(TrendStatus.Plateau, a.Status);
        var primary = Assert.Single(a.Indicators, i => i.IsPrimary);
        Assert.Equal(TrendMetric.EstimatedOneRepMax, primary.Metric);
        Assert.Equal(TrendDirection.Flat, primary.Direction);
        var reps = Assert.Single(a.Indicators, i => i.Metric == TrendMetric.RepsAtWeight);
        Assert.Equal(100m, reps.AtWeightKg);
        Assert.Equal(8m, reps.Recent);
        Assert.Contains(a.Indicators, i => i.Metric == TrendMetric.BestWeight && i.Direction == TrendDirection.Flat);
        Assert.Contains(a.Indicators, i => i.Metric == TrendMetric.Volume && i.Direction == TrendDirection.Flat);
        Assert.DoesNotContain(a.Indicators, i => i.Metric == TrendMetric.RepsInReserve);
    }

    [Fact]
    public void Persistent_drop_is_declining_and_effort_is_reported()
    {
        var a = PlateauDetectionCalculator.Analyze(TrainingData.Bench,
            Weekly(TrainingData.Bench, ExerciseType.WeightReps, [3, 3, 3, 1, 1, 1], (100, 8), (100, 8), (100, 8), (95, 8), (95, 7), (95, 7)), Today);
        Assert.Equal(TrendStatus.Declining, a.Status);
        var effort = Assert.Single(a.Indicators, i => i.Metric == TrendMetric.RepsInReserve);
        Assert.Equal(3m, effort.Earlier);
        Assert.Equal(1m, effort.Recent);
        Assert.Equal(TrendDirection.Down, effort.Direction);
    }

    [Fact]
    public void More_reps_at_the_same_weight_is_progress_even_without_one_rep_max()
    {
        var a = PlateauDetectionCalculator.Analyze(TrainingData.Bench,
            Weekly(TrainingData.Bench, (40, 15), (40, 15), (40, 15), (40, 16), (40, 17), (40, 18)), Today);
        Assert.Equal(TrendMetric.BestWeight, a.PrimaryMetric);   // acima de 12 repetições não há 1RM estimado
        Assert.Equal(TrendStatus.Progressing, a.Status);
        Assert.Contains(a.Indicators, i => i.Metric == TrendMetric.RepsAtWeight && i.Direction == TrendDirection.Up);
    }

    [Fact]
    public void Assisted_exercises_improve_with_less_assistance_and_cardio_is_not_analyzed()
    {
        var assisted = PlateauDetectionCalculator.Analyze(TrainingData.Row,
            Weekly(TrainingData.Row, ExerciseType.AssistedBodyweight, null, (30, 8), (30, 8), (30, 8), (25, 8), (25, 8), (20, 8)), Today);
        Assert.Equal(TrendMetric.BestWeight, assisted.PrimaryMetric);
        Assert.Equal(TrendStatus.Progressing, assisted.Status);

        var cardio = new List<SetRecord>();
        for (var w = 0; w < 5; w++)
            cardio.AddRange(TrainingData.Sets(TrainingData.Bike, MuscleGroupIds.Cardio, Today.AddDays(-7 * w).ToDateTime(new TimeOnly(7, 0), DateTimeKind.Utc), 1,
                null, null, exerciseType: ExerciseType.Cardio, duration: 1800));
        Assert.Equal(TrendStatus.NotApplicable, PlateauDetectionCalculator.Analyze(TrainingData.Bike, cardio, Today).Status);
    }
}

public class DeloadRecommendationCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 3, 10); // terça-feira
    private static readonly DateTime Now = Today.ToDateTime(new TimeOnly(20, 0), DateTimeKind.Utc);

    /// <summary>Segunda, quarta e sexta de cada semana desde <paramref name="from"/>, com as séries definidas por data.</summary>
    private static List<SetRecord> Program(DateOnly from, Func<DateOnly, int> setsOn, Func<DateOnly, int?>? rirOn = null, Func<DateOnly, bool>? skip = null)
    {
        var sets = new List<SetRecord>();
        for (var d = from; d < Today; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday) || skip?.Invoke(d) == true) continue;
            var at = d.ToDateTime(new TimeOnly(18, 0), DateTimeKind.Utc);
            var count = setsOn(d);
            var rir = rirOn?.Invoke(d);
            sets.AddRange(TrainingData.Sets(TrainingData.Bench, MuscleGroupIds.Chest, at, count / 2, rir: rir));
            sets.AddRange(TrainingData.Sets(TrainingData.Row, MuscleGroupIds.Back, at, count - count / 2, rir: rir, session: sets[^1].SessionId));
        }
        return sets;
    }

    private static PlateauAnalysis Plateau(TrendStatus status) =>
        new(Guid.NewGuid(), ExerciseType.WeightReps, status, TrendMetric.EstimatedOneRepMax, 6, 35, 3, 3, Today.AddDays(-35), Today, 1, []);

    [Fact]
    public void Short_history_is_never_enough_for_a_suggestion()
    {
        var sets = Program(Today.AddDays(-12), _ => 20);
        var a = DeloadRecommendationCalculator.Evaluate(sets, [Plateau(TrendStatus.Declining), Plateau(TrendStatus.Declining)],
            TrainingData.Secondary, Now, Today, DayOfWeek.Monday);
        Assert.False(a.HasEnoughHistory);
        Assert.Equal(DeloadLevel.NotIndicated, a.Level);
    }

    [Fact]
    public void Long_streak_and_more_volume_than_usual_suggest_considering_a_lighter_week()
    {
        var sets = Program(Today.AddDays(-90), d => d >= Today.AddDays(-20) ? 26 : 20);
        var a = DeloadRecommendationCalculator.Evaluate(sets, [], TrainingData.Secondary, Now, Today, DayOfWeek.Monday);

        Assert.True(a.HasEnoughHistory);
        Assert.True(a[DeloadSignalKind.LongStreak].Triggered);
        Assert.True(a[DeloadSignalKind.LongStreak].Value >= 8);
        Assert.True(a[DeloadSignalKind.HighVolume].Triggered);
        Assert.False(a[DeloadSignalKind.PerformanceDrop].Evaluated);
        Assert.False(a[DeloadSignalKind.RisingEffort].Evaluated);
        Assert.True(a[DeloadSignalKind.LowRecovery].Evaluated);
        Assert.False(a[DeloadSignalKind.LowRecovery].Triggered);
        Assert.Equal(DeloadLevel.Consider, a.Level);
    }

    [Fact]
    public void Light_week_resets_the_streak()
    {
        var lightWeek = FrequencyCalculator.StartOfWeek(Today.AddDays(-21), DayOfWeek.Monday);
        var sets = Program(Today.AddDays(-90), _ => 20, skip: d => d >= lightWeek && d < lightWeek.AddDays(7));
        var a = DeloadRecommendationCalculator.Evaluate(sets, [], TrainingData.Secondary, Now, Today, DayOfWeek.Monday);
        Assert.False(a[DeloadSignalKind.LongStreak].Triggered);
        Assert.Equal(2m, a[DeloadSignalKind.LongStreak].Value);
        Assert.Equal(DeloadLevel.NotIndicated, a.Level);
    }

    [Fact]
    public void Performance_drop_with_rising_effort_suggests_a_deload()
    {
        var sets = Program(Today.AddDays(-60), _ => 20, d => d >= Today.AddDays(-13) ? 0 : 3);
        var a = DeloadRecommendationCalculator.Evaluate(sets,
            [Plateau(TrendStatus.Declining), Plateau(TrendStatus.Declining), Plateau(TrendStatus.Progressing)],
            TrainingData.Secondary, Now, Today, DayOfWeek.Monday);

        Assert.True(a[DeloadSignalKind.PerformanceDrop].Triggered);
        Assert.Equal(2m, a[DeloadSignalKind.PerformanceDrop].Value);
        Assert.True(a[DeloadSignalKind.RisingEffort].Triggered);
        Assert.Equal(0m, a[DeloadSignalKind.RisingEffort].Value);
        Assert.Equal(3m, a[DeloadSignalKind.RisingEffort].Reference);
        Assert.Equal(DeloadLevel.Suggested, a.Level);
    }

    [Fact]
    public void Only_performance_drop_is_a_reason_to_consider()
    {
        var sets = Program(Today.AddDays(-35), _ => 20);
        var a = DeloadRecommendationCalculator.Evaluate(sets,
            [Plateau(TrendStatus.Plateau), Plateau(TrendStatus.Declining), Plateau(TrendStatus.Progressing)],
            TrainingData.Secondary, Now, Today, DayOfWeek.Monday);
        Assert.True(a[DeloadSignalKind.PerformanceDrop].Triggered);
        Assert.Equal(1, a.TriggeredCount);
        Assert.Equal(DeloadLevel.Consider, a.Level);
    }
}

public class SmartProgressionTests
{
    private static PerformedSet Set(decimal weight, int reps, int? rir = null, decimal? rpe = null) =>
        new(SetType.Working, weight, reps, Rpe: rpe, Rir: rir);

    private static LoadSuggestion Suggest(int? min, int? max, ExerciseType type = ExerciseType.WeightReps,
        TrendStatus trend = TrendStatus.InsufficientData, params PerformedSet[][] sessions) =>
        LoadSuggestionCalculator.Suggest(new ProgressionInput(type, min, max, null, sessions, 2.5m, trend));

    [Fact]
    public void Without_effort_previous_session_or_trend_the_original_rule_is_kept()
    {
        PerformedSet[] top = [Set(40, 12), Set(40, 12)];
        PerformedSet[] partial = [Set(40, 12), Set(40, 10)];
        foreach (var last in new[] { top, partial })
        {
            var legacy = LoadSuggestionCalculator.Suggest(ExerciseType.WeightReps, 8, 12, null, last, 2.5m);
            Assert.Equal(legacy, Suggest(8, 12, sessions: [last]));
        }
        Assert.Equal("Mantenha a carga até completar 12 repetições em todas as séries.", Suggest(8, 12, sessions: [partial]).Reason);
        Assert.Equal("Todas as séries atingiram o topo da faixa: aumente a carga.", Suggest(8, 12, sessions: [top]).Reason);
        Assert.Null(Suggest(8, 12, sessions: [top]).Note);
    }

    [Fact]
    public void Comfortable_top_of_range_mentions_the_reps_in_reserve()
    {
        var s = Suggest(8, 12, sessions: [[Set(40, 12, rir: 3), Set(40, 12, rir: 3)]]);
        Assert.Equal(42.5m, s.WeightKg);
        Assert.True(s.IsIncrease);
        Assert.Equal("Todas as séries atingiram o topo da faixa com folga (RIR 3): aumente a carga.", s.Reason);

        var hard = Suggest(8, 12, sessions: [[Set(40, 12), Set(40, 12, rpe: 9.5m)]]);
        Assert.Equal("Todas as séries atingiram o topo da faixa: aumente a carga.", hard.Reason);
    }

    [Fact]
    public void Two_sessions_below_the_range_suggest_less_load()
    {
        PerformedSet[] below = [Set(100, 6), Set(100, 5), Set(100, 5)];
        var s = Suggest(8, 12, sessions: [below, below]);
        Assert.Equal(97.5m, s.WeightKg);
        Assert.True(s.IsDecrease);
        Assert.False(s.IsIncrease);
        Assert.Equal(8, s.TargetReps);

        var once = Suggest(8, 12, sessions: [below, [Set(100, 9), Set(100, 8)]]);
        Assert.Equal(100m, once.WeightKg);
        Assert.False(once.IsDecrease);

        var alreadyLighter = Suggest(8, 12, sessions: [below, [Set(95, 6), Set(95, 5)]]);
        Assert.Equal(100m, alreadyLighter.WeightKg);

        var assisted = Suggest(6, 10, ExerciseType.AssistedBodyweight, sessions: [[Set(20, 4), Set(20, 3)], [Set(20, 4), Set(20, 4)]]);
        Assert.Equal(22.5m, assisted.WeightKg);
        Assert.Contains("aumente a assistência", assisted.Reason);

        // Com carga muito leve, reduzir chegaria a 0 kg: só o peso corporal + carga adicional pode ficar sem carga.
        PerformedSet[] light = [Set(2, 6), Set(2, 5)];
        var dumbbell = Suggest(8, 12, sessions: [light, light]);
        Assert.Equal(2m, dumbbell.WeightKg);
        Assert.False(dumbbell.IsDecrease);
        var weighted = Suggest(8, 12, ExerciseType.WeightedBodyweight, sessions: [light, light]);
        Assert.Equal(0m, weighted.WeightKg);
        Assert.True(weighted.IsDecrease);
    }

    [Fact]
    public void Sets_far_from_failure_and_trends_only_change_the_texts()
    {
        var far = Suggest(8, 12, sessions: [[Set(40, 10, rir: 4), Set(40, 10, rir: 3)]]);
        Assert.Equal(40m, far.WeightKg);
        Assert.Equal("As séries ficaram longe da falha (RIR 3 ou mais): tente mais repetições com a mesma carga.", far.Reason);

        var plateau = Suggest(8, 12, trend: TrendStatus.Plateau, sessions: [[Set(40, 10), Set(40, 9)]]);
        Assert.Equal(40m, plateau.WeightKg);
        Assert.NotNull(plateau.Note);
        Assert.Contains("estagnação", plateau.Note);
        Assert.Contains("queda", Suggest(8, 12, trend: TrendStatus.Declining, sessions: [[Set(40, 10)]]).Note);
        Assert.Null(Suggest(8, 12, trend: TrendStatus.Progressing, sessions: [[Set(40, 10)]]).Note);
    }
}
