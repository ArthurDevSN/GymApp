using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

public class VolumeCalculatorTests
{
    [Fact]
    public void Volume_is_weight_times_reps_for_completed_sets_with_external_load()
    {
        Assert.Equal(400m, VolumeCalculator.SetVolume(ExerciseType.WeightReps, false, true, 40m, 10));
    }

    [Fact]
    public void Incomplete_sets_do_not_count()
    {
        Assert.Equal(0m, VolumeCalculator.SetVolume(ExerciseType.WeightReps, false, false, 40m, 10));
    }

    [Theory]
    [InlineData(ExerciseType.Bodyweight)]
    [InlineData(ExerciseType.AssistedBodyweight)]
    [InlineData(ExerciseType.Duration)]
    [InlineData(ExerciseType.Cardio)]
    public void Exercises_without_external_load_have_no_volume(ExerciseType type)
    {
        Assert.Equal(0m, VolumeCalculator.SetVolume(type, false, true, 20m, 10));
    }

    [Fact]
    public void Weighted_bodyweight_counts_only_the_added_load()
    {
        Assert.Equal(200m, VolumeCalculator.SetVolume(ExerciseType.WeightedBodyweight, false, true, 20m, 10));
    }

    [Fact]
    public void Unilateral_volume_counts_both_sides()
    {
        // 14 kg por halter, 12 repetições por braço → 14 × 12 × 2
        Assert.Equal(336m, VolumeCalculator.SetVolume(ExerciseType.WeightReps, true, true, 14m, 12));
    }

    [Fact]
    public void Decimal_loads_are_supported()
    {
        Assert.Equal(337.5m, VolumeCalculator.SetVolume(ExerciseType.WeightReps, false, true, 22.5m, 15));
    }

    [Fact]
    public void Session_totals_follow_the_spec_example()
    {
        // Exemplo da especificação: 12×30, 10×35, 8×40 concluídas e 8×40 não concluída.
        var exercise = new WorkoutSessionExercise { ExerciseType = ExerciseType.WeightReps };
        exercise.Sets.AddRange(
        [
            new WorkoutSessionSet { SetNumber = 1, Reps = 12, WeightKg = 30, IsCompleted = true },
            new WorkoutSessionSet { SetNumber = 2, Reps = 10, WeightKg = 35, IsCompleted = true },
            new WorkoutSessionSet { SetNumber = 3, Reps = 8, WeightKg = 40, IsCompleted = true },
            new WorkoutSessionSet { SetNumber = 4, Reps = 8, WeightKg = 40, IsCompleted = false }
        ]);
        var session = new WorkoutSession();
        session.Exercises.Add(exercise);

        session.RecalculateTotals();

        Assert.Equal(360m + 350m + 320m, session.TotalVolumeKg);
        Assert.Equal(3, session.TotalSets);
        Assert.Equal(30, session.TotalReps);
    }
}

public class OneRepMaxCalculatorTests
{
    [Fact]
    public void Single_rep_is_the_weight_itself() => Assert.Equal(100m, OneRepMaxCalculator.Estimate(100m, 1));

    [Fact]
    public void Uses_epley_formula() => Assert.Equal(133.33m, OneRepMaxCalculator.Estimate(100m, 10));

    [Theory]
    [InlineData(13)]
    [InlineData(0)]
    public void Does_not_estimate_outside_reliable_range(int reps) => Assert.Null(OneRepMaxCalculator.Estimate(100m, reps));

    [Fact]
    public void Does_not_estimate_without_weight() => Assert.Null(OneRepMaxCalculator.Estimate(null, 5));
}

public class UnitConverterTests
{
    [Fact]
    public void Converts_kg_to_lb_for_display() => Assert.Equal(220.5m, UnitConverter.ToDisplay(100m, WeightUnit.Lb));

    [Fact]
    public void Converts_lb_input_to_kg() => Assert.Equal(45.3592m, UnitConverter.ToKg(100m, WeightUnit.Lb));

    [Fact]
    public void Kg_round_trip_is_identity() => Assert.Equal(42.5m, UnitConverter.ToDisplay(UnitConverter.ToKg(42.5m, WeightUnit.Kg), WeightUnit.Kg));
}

public class ExerciseMetricsTests
{
    [Fact]
    public void One_rep_max_only_for_external_load()
    {
        Assert.True(ExerciseMetrics.HasOneRepMax(ExerciseType.WeightReps));
        Assert.False(ExerciseMetrics.HasOneRepMax(ExerciseType.Bodyweight));
        Assert.False(ExerciseMetrics.HasOneRepMax(ExerciseType.Duration));
    }

    [Fact]
    public void Duration_exercises_have_no_weight_or_reps_metrics()
    {
        Assert.False(ExerciseMetrics.UsesWeight(ExerciseType.Duration));
        Assert.False(ExerciseMetrics.UsesReps(ExerciseType.Duration));
        Assert.DoesNotContain(RecordType.MaxWeight, ExerciseMetrics.RecordTypesFor(ExerciseType.Duration));
    }

    [Fact]
    public void Assisted_lower_weight_is_better() => Assert.True(ExerciseMetrics.LowerWeightIsBetter(ExerciseType.AssistedBodyweight));
}
