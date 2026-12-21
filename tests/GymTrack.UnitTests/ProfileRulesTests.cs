using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

public sealed class ProfileRulesTests
{
    [Theory]
    [InlineData("1990-06-15", "2026-06-14", 35)] // véspera do aniversário
    [InlineData("1990-06-15", "2026-06-15", 36)] // no dia do aniversário
    [InlineData("2000-02-29", "2026-02-28", 26)] // nascido em 29/02: o aniversário cai em 28/02 nos anos comuns
    [InlineData("2026-01-01", "2025-12-31", 0)]  // data futura não gera idade negativa
    public void Age_is_counted_in_completed_years(string birth, string on, int expected) =>
        Assert.Equal(expected, Profile.YearsBetween(DateOnly.Parse(birth), DateOnly.Parse(on)));

    [Fact]
    public void Age_needs_a_birth_date()
    {
        Assert.Null(new Profile().AgeOn(new DateOnly(2026, 12, 20)));
        Assert.Equal(26, new Profile { BirthDate = new DateOnly(2000, 1, 1) }.AgeOn(new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Goal_limits_accept_empty_goals_and_name_the_invalid_ones()
    {
        var settings = new ProfileSettings();
        Assert.Empty(settings.InvalidGoals()); // sem metas = válido

        settings.DailyStepGoal = 499;
        settings.DailyCalorieGoalKcal = 8000;
        settings.DailyProteinGoalG = 9;
        settings.DailyFiberGoalG = 151;
        Assert.Equal(
            ["Passos: informe um valor entre 500 e 100.000 passos.", "Proteína: informe um valor entre 10 e 500 g.", "Fibras: informe um valor entre 5 e 150 g."],
            settings.InvalidGoals());
    }

    [Fact]
    public void Goals_are_not_copied_with_the_preferences()
    {
        var source = new ProfileSettings { WeightUnit = WeightUnit.Lb, DailyStepGoal = 9000, DailyWaterGoalMl = 2000 };
        var copy = new ProfileSettings();
        copy.CopyPreferencesFrom(source);
        Assert.Equal(WeightUnit.Lb, copy.WeightUnit);
        Assert.True(DailyGoals.From(copy).IsEmpty);
    }

    [Fact]
    public void Goals_round_trip_between_the_record_and_the_settings()
    {
        var goals = new DailyGoals(8000, 2000, 120, 230, 60, 25, 2500);
        var settings = new ProfileSettings();
        goals.ApplyTo(settings);
        Assert.Equal(goals, DailyGoals.From(settings));
        Assert.False(goals.IsEmpty);
    }

    [Fact]
    public void Labels_name_goals_experience_and_units()
    {
        Assert.Equal("Emagrecimento", Labels.BodyGoalName(BodyGoal.LoseFat));
        Assert.Equal("Hipertrofia", Labels.BodyGoalName(BodyGoal.GainMuscle));
        Assert.Equal("Ganho de peso", Labels.BodyGoalName(BodyGoal.GainWeight));
        Assert.Equal("Manutenção", Labels.BodyGoalName(BodyGoal.Maintain));
        Assert.Equal("Condicionamento físico", Labels.BodyGoalName(BodyGoal.Performance));
        Assert.Equal("Saúde e bem-estar", Labels.BodyGoalName(BodyGoal.Health)); // opção antiga continua válida
        Assert.Equal(Enum.GetValues<BodyGoal>().Length, Labels.BodyGoalChoices.Distinct().Count());

        Assert.Equal("Iniciante", Labels.Experience(ExperienceLevel.Beginner));
        Assert.Equal("Intermediário", Labels.Experience(ExperienceLevel.Intermediate));
        Assert.Equal("Avançado", Labels.Experience(ExperienceLevel.Advanced));
        Assert.Equal("Não informado", Labels.Experience(ExperienceLevel.NotInformed));
        Assert.Equal(Enum.GetValues<ExperienceLevel>().Length, Labels.ExperienceChoices.Count);

        Assert.Equal("Libras (lb)", Labels.UnitName(WeightUnit.Lb));
        Assert.Equal("8.000", Labels.Integer(8000));
    }
}
