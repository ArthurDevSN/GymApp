using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

public class FrequencyCalculatorTests
{
    [Fact]
    public void Start_of_week_respects_first_day()
    {
        var friday = new DateOnly(2026, 12, 4);
        Assert.Equal(new DateOnly(2026, 11, 30), FrequencyCalculator.StartOfWeek(friday, DayOfWeek.Monday));
        Assert.Equal(new DateOnly(2026, 11, 29), FrequencyCalculator.StartOfWeek(friday, DayOfWeek.Sunday));
    }

    [Fact]
    public void Rest_days_and_an_unfinished_current_week_do_not_break_the_streak()
    {
        // Treinos em 3 semanas seguidas; hoje é segunda-feira de uma nova semana sem treino ainda.
        DateOnly[] dates = [new(2026, 11, 10), new(2026, 11, 13), new(2026, 11, 18), new(2026, 11, 25)];
        Assert.Equal(3, FrequencyCalculator.CurrentWeeklyStreak(dates, new DateOnly(2026, 11, 30), DayOfWeek.Monday));
    }

    [Fact]
    public void A_week_without_training_ends_the_streak()
    {
        DateOnly[] dates = [new(2026, 11, 3), new(2026, 11, 25)];
        Assert.Equal(1, FrequencyCalculator.CurrentWeeklyStreak(dates, new DateOnly(2026, 11, 26), DayOfWeek.Monday));
        Assert.Equal(1, FrequencyCalculator.BestWeeklyStreak(dates, DayOfWeek.Monday));
    }

    [Fact]
    public void Heatmap_marks_rest_days_as_level_zero()
    {
        var from = new DateOnly(2026, 11, 1);
        var values = new Dictionary<DateOnly, int> { [from] = 10, [from.AddDays(2)] = 30 };
        var cells = FrequencyCalculator.BuildHeatmap(values, from, from.AddDays(6));
        Assert.Equal(7, cells.Count);
        Assert.Equal(0, cells[1].Level);
        Assert.True(cells[2].Level > cells[0].Level);
    }

    [Fact]
    public void Sessions_per_week_includes_empty_weeks()
    {
        DateOnly[] dates = [new(2026, 11, 2), new(2026, 11, 4), new(2026, 11, 18)];
        var weeks = FrequencyCalculator.SessionsPerWeek(dates, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 22), DayOfWeek.Monday);
        Assert.Equal([2m, 0m, 1m], weeks.Select(w => w.Value));
    }
}

public class WorkoutSessionTests
{
    private static readonly DateTime Start = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Duration_excludes_paused_time()
    {
        var session = new WorkoutSession { StartedAt = Start, Status = SessionStatus.InProgress };
        session.Pause(Start.AddMinutes(20));
        session.Resume(Start.AddMinutes(30));
        session.Complete(Start.AddMinutes(70));

        Assert.Equal(SessionStatus.Completed, session.Status);
        Assert.Equal(60 * 60, session.DurationSeconds);
    }

    [Fact]
    public void Finishing_while_paused_does_not_count_the_pause()
    {
        var session = new WorkoutSession { StartedAt = Start, Status = SessionStatus.InProgress };
        session.Pause(Start.AddMinutes(45));
        session.Complete(Start.AddMinutes(90));
        Assert.Equal(45 * 60, session.DurationSeconds);
    }

    [Fact]
    public void Completed_session_cannot_be_paused()
    {
        var session = new WorkoutSession { StartedAt = Start, Status = SessionStatus.InProgress };
        session.Complete(Start.AddMinutes(10));
        Assert.Throws<DomainException>(() => session.Pause(Start.AddMinutes(11)));
    }

    [Fact]
    public void New_sets_are_prefilled_with_last_performance_per_set()
    {
        var item = new WorkoutSessionExercise { ExerciseType = ExerciseType.WeightReps, PlannedSets = 3, WarmupSets = 1, RepsMin = 8, RepsMax = 12, SuggestedWeightKg = 30 };
        var last = new LastPerformance(Guid.NewGuid(), new DateOnly(2026, 12, 1), "Treino A",
        [
            new(1, SetType.Warmup, 20, 12, null, null, true),
            new(2, SetType.Working, 30, 12, null, null, true),
            new(3, SetType.Working, 35, 10, null, null, true),
            new(4, SetType.Working, 40, 8, null, null, true)
        ]);

        var sets = SessionService.BuildSets(item, last).ToList();

        Assert.Equal(4, sets.Count);
        Assert.Equal(SetType.Warmup, sets[0].SetType);
        Assert.Equal([30m, 35m, 40m], sets.Skip(1).Select(s => s.WeightKg!.Value));
        Assert.Equal([12, 10, 8], sets.Skip(1).Select(s => s.Reps!.Value));
        Assert.All(sets, s => Assert.False(s.IsCompleted));
    }

    [Fact]
    public void Without_history_sets_use_the_plan()
    {
        var item = new WorkoutSessionExercise { ExerciseType = ExerciseType.WeightReps, PlannedSets = 2, RepsMin = 8, RepsMax = 10, SuggestedWeightKg = 50 };
        var sets = SessionService.BuildSets(item, null).ToList();
        Assert.All(sets, s => { Assert.Equal(50m, s.WeightKg); Assert.Equal(10, s.Reps); });
    }

    [Fact]
    public void Duration_exercises_get_no_weight_or_reps()
    {
        var item = new WorkoutSessionExercise { ExerciseType = ExerciseType.Duration, PlannedSets = 3, PlannedDurationSeconds = 60 };
        var sets = SessionService.BuildSets(item, null).ToList();
        Assert.All(sets, s => { Assert.Null(s.WeightKg); Assert.Null(s.Reps); Assert.Equal(60, s.DurationSeconds); });
    }
}
