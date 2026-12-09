using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

public class LoadSuggestionTests
{
    [Fact]
    public void Without_history_uses_planned_weight()
    {
        var s = LoadSuggestionCalculator.Suggest(ExerciseType.WeightReps, 8, 12, 40m, [], 2.5m);
        Assert.Equal(40m, s.WeightKg);
        Assert.False(s.IsIncrease);
    }

    [Fact]
    public void Increases_when_all_working_sets_hit_top_of_range()
    {
        PerformedSet[] last = [new(SetType.Warmup, 20, 10), new(SetType.Working, 40, 12), new(SetType.Working, 40, 12), new(SetType.Working, 40, 12)];
        var s = LoadSuggestionCalculator.Suggest(ExerciseType.WeightReps, 8, 12, 35m, last, 2.5m);
        Assert.Equal(42.5m, s.WeightKg);
        Assert.True(s.IsIncrease);
        Assert.Equal(8, s.TargetReps);
    }

    [Fact]
    public void Keeps_weight_until_all_sets_reach_the_top()
    {
        PerformedSet[] last = [new(SetType.Working, 40, 12), new(SetType.Working, 40, 10)];
        var s = LoadSuggestionCalculator.Suggest(ExerciseType.WeightReps, 8, 12, null, last, 2.5m);
        Assert.Equal(40m, s.WeightKg);
        Assert.False(s.IsIncrease);
    }

    [Fact]
    public void Assisted_exercises_reduce_assistance()
    {
        PerformedSet[] last = [new(SetType.Working, 30, 10), new(SetType.Working, 30, 10)];
        var s = LoadSuggestionCalculator.Suggest(ExerciseType.AssistedBodyweight, 6, 10, null, last, 5m);
        Assert.Equal(25m, s.WeightKg);
    }

    [Fact]
    public void Bodyweight_exercises_have_no_load_suggestion() =>
        Assert.Null(LoadSuggestionCalculator.Suggest(ExerciseType.Bodyweight, 10, 15, null, [], 2.5m).WeightKg);
}

public class TemplateVersioningPolicyTests
{
    private static readonly Guid Bench = Guid.NewGuid();
    private static readonly Guid Fly = Guid.NewGuid();

    private static List<WorkoutTemplateExercise> Current() =>
    [
        new() { ExerciseId = Bench, SortOrder = 0, PlannedSets = 4, RepsMin = 8, RepsMax = 10, RestSeconds = 120, SuggestedWeightKg = 40 },
        new() { ExerciseId = Fly, SortOrder = 1, PlannedSets = 3, RepsMin = 12, RepsMax = 12, RestSeconds = 60 }
    ];

    private static List<PlannedExerciseSpec> Same() =>
    [
        new(Bench, 4, 0, 8, 10, null, 40, 120, null),
        new(Fly, 3, 0, 12, 12, null, null, 60, "  ")
    ];

    [Fact]
    public void Identical_structure_has_no_changes() =>
        Assert.False(TemplateVersioningPolicy.HasStructuralChanges(Current(), Same()));

    [Fact]
    public void Reordering_is_structural()
    {
        var proposed = Same();
        proposed.Reverse();
        Assert.True(TemplateVersioningPolicy.HasStructuralChanges(Current(), proposed));
    }

    [Fact]
    public void Changing_sets_is_structural()
    {
        var proposed = Same();
        proposed[0] = proposed[0] with { PlannedSets = 5 };
        Assert.True(TemplateVersioningPolicy.HasStructuralChanges(Current(), proposed));
    }

    [Theory]
    [InlineData(false, false, VersioningDecision.NoChanges)]
    [InlineData(false, true, VersioningDecision.NoChanges)]
    [InlineData(true, false, VersioningDecision.UpdateInPlace)]
    [InlineData(true, true, VersioningDecision.CreateNewVersion)]
    public void Used_versions_are_never_edited_in_place(bool changed, bool used, VersioningDecision expected) =>
        Assert.Equal(expected, TemplateVersioningPolicy.Decide(changed, used));
}

public class NextTemplateSuggesterTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    [Fact]
    public void Rotates_after_last_performed()
    {
        var templates = new List<(Guid, WeekDays)> { (A, WeekDays.None), (B, WeekDays.None), (C, WeekDays.None) };
        Assert.Equal(B, NextTemplateSuggester.Suggest(templates, A, [], DayOfWeek.Monday));
        Assert.Equal(A, NextTemplateSuggester.Suggest(templates, C, [], DayOfWeek.Monday));
        Assert.Equal(A, NextTemplateSuggester.Suggest(templates, null, [], DayOfWeek.Monday));
    }

    [Fact]
    public void Prefers_template_scheduled_for_today()
    {
        var templates = new List<(Guid, WeekDays)> { (A, WeekDays.Monday), (B, WeekDays.Wednesday), (C, WeekDays.Friday) };
        Assert.Equal(B, NextTemplateSuggester.Suggest(templates, A, [], DayOfWeek.Wednesday));
        Assert.Equal(C, NextTemplateSuggester.Suggest(templates, B, [B], DayOfWeek.Wednesday));
    }
}

public class PerformanceComparerTests
{
    [Fact]
    public void More_weight_with_same_reps_is_better() =>
        Assert.True(PerformanceComparer.Compare(ExerciseType.WeightReps, new(SetType.Working, 40, 8), new(SetType.Working, 45, 8)) > 0);

    [Fact]
    public void Much_fewer_reps_with_slightly_more_weight_is_worse() =>
        Assert.True(PerformanceComparer.Compare(ExerciseType.WeightReps, new(SetType.Working, 40, 12), new(SetType.Working, 42.5m, 5)) < 0);

    [Fact]
    public void Less_assistance_is_better() =>
        Assert.True(PerformanceComparer.Compare(ExerciseType.AssistedBodyweight, new(SetType.Working, 30, 8), new(SetType.Working, 25, 8)) > 0);

    [Fact]
    public void Same_performance_is_equal() =>
        Assert.Equal(0, PerformanceComparer.Compare(ExerciseType.WeightReps, new(SetType.Working, 40, 8), new(SetType.Working, 40, 8)));

    [Fact]
    public void Duration_compares_time() =>
        Assert.True(PerformanceComparer.Compare(ExerciseType.Duration, new(SetType.Working, null, null, 60), new(SetType.Working, null, null, 75)) > 0);
}
