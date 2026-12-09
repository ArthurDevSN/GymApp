using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

public class ValidationTests
{
    [Fact]
    public void Program_name_is_required()
    {
        var ex = Assert.Throws<ValidationException>(() => ProgramService.Validate(new ProgramInput(" ", null, TrainingGoal.Hypertrophy, null, null, null)));
        Assert.Contains("Nome é obrigatório.", ex.Errors);
    }

    [Fact]
    public void Program_end_date_cannot_precede_start()
    {
        var input = new ProgramInput("Cutting — Janeiro de 2027", null, TrainingGoal.Cutting, new DateOnly(2027, 1, 31), new DateOnly(2027, 1, 1), null);
        Assert.Throws<ValidationException>(() => ProgramService.Validate(input));
    }

    [Fact]
    public void Valid_program_passes() =>
        ProgramService.Validate(new ProgramInput("Hipertrofia — Dezembro de 2026", "ABCDE", TrainingGoal.Hypertrophy, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), null));

    [Fact]
    public void Template_items_are_validated()
    {
        var bad = new PlannedExerciseSpec(Guid.NewGuid(), 0, 0, 12, 8, null, -5, 5000, null);
        var ex = Assert.Throws<ValidationException>(() => TemplateService.ValidateItems([bad]));
        Assert.True(ex.Errors.Count >= 4);
    }

    [Fact]
    public void Set_values_are_validated()
    {
        var ex = Assert.Throws<ValidationException>(() =>
            SessionService.ValidateSet(new SetUpdate(Guid.NewGuid(), -1, -10, null, null, 11, 20, SetType.Working, null)));
        Assert.True(ex.Errors.Count >= 4);
    }

    [Fact]
    public void Rpe_must_use_half_steps() =>
        Assert.Throws<ValidationException>(() => SessionService.ValidateSet(new SetUpdate(Guid.NewGuid(), 8, 40, null, null, 8.3m, null, SetType.Working, null)));

    [Fact]
    public void Decimal_loads_are_accepted() =>
        SessionService.ValidateSet(new SetUpdate(Guid.NewGuid(), 8, 22.5m, null, null, 8.5m, 1, SetType.DropSet, null));

    [Fact]
    public void Exercise_requires_valid_muscle_group() =>
        Assert.Throws<ValidationException>(() => ExerciseService.Validate(
            new ExerciseInput("Meu exercício", null, 999, [], EquipmentType.Dumbbell, ExerciseType.WeightReps, false, null, null, null, null)));
}

public class FormattingTests
{
    [Fact]
    public void Weight_uses_brazilian_decimal_comma() => Assert.Equal("22,5 kg", Labels.Weight(22.5m, WeightUnit.Kg));

    [Fact]
    public void Weight_in_pounds() => Assert.Equal("220,5 lb", Labels.Weight(100m, WeightUnit.Lb));

    [Theory]
    [InlineData(45, "45s")]
    [InlineData(90, "1:30")]
    [InlineData(3900, "1h05")]
    public void Durations(int seconds, string expected) => Assert.Equal(expected, Labels.Duration(seconds));

    [Fact]
    public void Set_summary_for_assisted_shows_assistance() =>
        Assert.Equal("−20 kg × 8", Labels.SetSummary(ExerciseType.AssistedBodyweight, 20, 8, null, null, WeightUnit.Kg));

    [Fact]
    public void Reps_range() => Assert.Equal("8–12", Labels.RepsRange(8, 12));

    [Theory]
    [InlineData(0, "0 séries")]
    [InlineData(1, "1 série")]
    [InlineData(2, "2 séries")]
    public void Counts_use_singular_only_for_one(int value, string expected) =>
        Assert.Equal(expected, Labels.Count(value, "série", "séries"));

    [Theory]
    [InlineData(-1, "-1 série")]
    [InlineData(3, "+3 séries")]
    [InlineData(0, "0 séries")]
    public void Signed_counts_show_direction(int value, string expected) =>
        Assert.Equal(expected, Labels.SignedCount(value, "série", "séries"));

    [Fact]
    public void Csv_escapes_separators_and_quotes()
    {
        Assert.Equal("simples", CsvExportService.Escape("simples"));
        Assert.Equal("\"a;b\"", CsvExportService.Escape("a;b"));
        Assert.Equal("\"diz \"\"oi\"\"\"", CsvExportService.Escape("diz \"oi\""));
    }

    [Fact]
    public void Csv_has_one_row_per_set()
    {
        var session = new WorkoutSession
        {
            Name = "Treino A — Peito; tríceps",
            SessionDate = new DateOnly(2026, 12, 5),
            StartedAt = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc),
            Status = SessionStatus.Completed
        };
        var exercise = new WorkoutSessionExercise { ExerciseName = "Supino reto com barra", MuscleGroupId = MuscleGroupIds.Chest, ExerciseType = ExerciseType.WeightReps };
        exercise.Sets.Add(new WorkoutSessionSet { SetNumber = 1, Reps = 10, WeightKg = 42.5m, IsCompleted = true });
        exercise.Sets.Add(new WorkoutSessionSet { SetNumber = 2, Reps = 8, WeightKg = 42.5m, IsCompleted = false });
        session.Exercises.Add(exercise);

        var lines = CsvExportService.Build([session]).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Contains("\"Treino A — Peito; tríceps\"", lines[1]);
        Assert.Contains(";42,5;", lines[1]);
        Assert.Contains(";Sim;425;", lines[1]);
        Assert.Contains(";Não;0;", lines[2]);
    }

    [Fact]
    public void Volume_formatting_groups_thousands() =>
        Assert.Equal("12.345 kg", Labels.Volume(12345m, WeightUnit.Kg));

    [Fact]
    public void Lb_display_of_volume() => Assert.Equal(UnitConverter.ToDisplay(1000m, WeightUnit.Lb).ToString("#,0", Labels.Culture) + " lb", Labels.Volume(1000m, WeightUnit.Lb));
}

public class ComparisonTests
{
    [Fact]
    public void Compares_sets_pairwise_and_flags_trends()
    {
        var exerciseId = Guid.NewGuid();
        WorkoutSession Make(DateTime start, params (decimal Kg, int Reps)[] sets)
        {
            var s = new WorkoutSession { Name = "Treino A", StartedAt = start, SessionDate = DateOnly.FromDateTime(start), Status = SessionStatus.Completed };
            var e = new WorkoutSessionExercise { ExerciseId = exerciseId, ExerciseName = "Supino reto", ExerciseType = ExerciseType.WeightReps };
            e.Sets.AddRange(sets.Select((x, i) => new WorkoutSessionSet { SetNumber = i + 1, WeightKg = x.Kg, Reps = x.Reps, IsCompleted = true }));
            s.Exercises.Add(e);
            return s;
        }

        // Exemplo da especificação: último 30×12, 35×10, 40×8; atual 35×12, 40×10, 45×8.
        var older = Make(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc), (30, 12), (35, 10), (40, 8));
        var newer = Make(new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc), (35, 12), (40, 10), (45, 8));

        var result = HistoryService.Compare(older, newer);

        var exercise = Assert.Single(result.Exercises);
        Assert.All(exercise.Sets, p => Assert.Equal(Trend.Up, p.Trend));
        Assert.Equal(Trend.Up, exercise.VolumeTrend);
        Assert.Equal(1030m, exercise.OlderVolume);
        Assert.Equal(1180m, exercise.NewerVolume);
    }
}
