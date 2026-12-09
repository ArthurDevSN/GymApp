using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

public class PersonalRecordCalculatorTests
{
    private static readonly Guid Exercise = Guid.NewGuid();

    private static IEnumerable<SetRecord> Session(Guid id, int day, ExerciseType type, params (SetType Type, decimal? Kg, int? Reps)[] sets) =>
        sets.Select((s, i) => new SetRecord(id, new DateOnly(2026, 1, day), new DateTime(2026, 1, day, 18, 0, 0, DateTimeKind.Utc),
            Guid.Empty, Exercise, type, false, 1, Guid.NewGuid(), i + 1, s.Type, s.Kg, s.Reps, null, null));

    [Fact]
    public void First_session_establishes_baseline_without_celebrating()
    {
        var s1 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8)).ToList();

        Assert.Empty(PersonalRecordCalculator.NewRecordsInSession(records, s1));
        var current = PersonalRecordCalculator.CurrentRecords(records);
        Assert.Contains(current, r => r.Type == RecordType.MaxWeight && r.Value == 40 && r.PreviousValue is null);
    }

    [Fact]
    public void Heavier_set_is_a_max_weight_record()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Working, 42.5m, 8))).ToList();

        var news = PersonalRecordCalculator.NewRecordsInSession(records, s2);

        var maxWeight = Assert.Single(news, r => r.Type == RecordType.MaxWeight);
        Assert.Equal(42.5m, maxWeight.Value);
        Assert.Equal(40m, maxWeight.PreviousValue);
        Assert.Contains(news, r => r.Type == RecordType.MaxEstimatedOneRepMax);
        Assert.Contains(news, r => r.Type == RecordType.MaxSessionVolume);
    }

    [Fact]
    public void More_reps_at_a_known_weight_is_a_rep_record()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Working, 40, 10))).ToList();

        var record = Assert.Single(PersonalRecordCalculator.NewRecordsInSession(records, s2), r => r.Type == RecordType.MaxRepsAtWeight);
        Assert.Equal(10m, record.Value);
        Assert.Equal(40m, record.WeightKg);
        Assert.Equal(8m, record.PreviousValue);
    }

    [Fact]
    public void Ties_are_not_records()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Working, 40, 8))).ToList();

        Assert.Empty(PersonalRecordCalculator.NewRecordsInSession(records, s2));
    }

    [Fact]
    public void Warmup_sets_are_ignored_for_records()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Warmup, 20, 30), (SetType.Working, 40, 8))).ToList();

        Assert.DoesNotContain(PersonalRecordCalculator.NewRecordsInSession(records, s2), r => r.Type == RecordType.MaxRepsAtWeight);
    }

    [Fact]
    public void Bodyweight_exercises_track_reps_only()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var records = Session(s1, 1, ExerciseType.Bodyweight, (SetType.Working, null, 10))
            .Concat(Session(s2, 2, ExerciseType.Bodyweight, (SetType.Working, null, 12))).ToList();

        var news = PersonalRecordCalculator.NewRecordsInSession(records, s2);
        Assert.Single(news);
        Assert.Equal(RecordType.MaxReps, news[0].Type);
    }

    [Fact]
    public void Current_records_reflect_history_after_a_correction()
    {
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var history = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Working, 100, 8))).ToList();
        Assert.Equal(100m, PersonalRecordCalculator.CurrentRecords(history).Single(r => r.Type == RecordType.MaxWeight).Value);

        // Correção: o 100 kg era erro de digitação (42,5 kg).
        var corrected = Session(s1, 1, ExerciseType.WeightReps, (SetType.Working, 40, 8))
            .Concat(Session(s2, 3, ExerciseType.WeightReps, (SetType.Working, 42.5m, 8))).ToList();
        Assert.Equal(42.5m, PersonalRecordCalculator.CurrentRecords(corrected).Single(r => r.Type == RecordType.MaxWeight).Value);
    }
}
