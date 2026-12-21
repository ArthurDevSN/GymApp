using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>GymTrack 2.0, fase 4: metabolismo basal, energia ativa sem contar nada duas vezes e balanço energético.</summary>
public class EnergyRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly DateTime Morning = new(2026, 12, 1, 7, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Evening = new(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);

    private static ResolvedDailyValue Daily(DailyMetric metric, decimal value, DataSource source = DataSource.HealthConnect) =>
        new(Day, metric, value, source, source == DataSource.HealthConnect ? "Samsung Health" : null, 1);

    private static EnergyActivity Activity(DateTime start, int minutes, ActivityKind kind, decimal? kcal = null, int? steps = null,
        DataSource source = DataSource.HealthConnect) =>
        new(Guid.NewGuid(), start, start.AddMinutes(minutes), kind, kcal, steps, source);

    private static EnergyWorkout Workout(DateTime start, int minutes, int pausedSeconds = 0) =>
        new(Guid.NewGuid(), start, start.AddMinutes(minutes), pausedSeconds);

    private static ActiveEnergy Estimate(ResolvedDailyValue? steps = null, EnergyActivity[]? activities = null, EnergyWorkout[]? workouts = null,
        decimal? weight = 80) =>
        ActiveEnergyCalculator.Calculate(null, steps, activities ?? [], workouts ?? [], weight);

    [Fact]
    public void Basal_metabolic_rate_follows_mifflin_st_jeor()
    {
        var male = BasalMetabolicRateCalculator.Estimate(80, 180, 30, BiologicalSex.Male);
        Assert.Equal(1780m, male.Kcal); // 800 + 1125 − 150 + 5
        var female = BasalMetabolicRateCalculator.Estimate(60, 165, 25, BiologicalSex.Female);
        Assert.Equal(1345.25m, female.Kcal); // 600 + 1031,25 − 125 − 161
        Assert.Equal(EnergyDataGap.None, female.Gaps);
    }

    [Fact]
    public void Basal_metabolic_rate_names_what_is_missing_instead_of_guessing()
    {
        var nothing = BasalMetabolicRateCalculator.Estimate(null, null, null, BiologicalSex.NotInformed);
        Assert.Null(nothing.Kcal);
        Assert.Equal(EnergyDataGap.Weight | EnergyDataGap.Height | EnergyDataGap.BirthDate | EnergyDataGap.Sex, nothing.Gaps);
        var teenager = BasalMetabolicRateCalculator.Estimate(60, 170, 16, BiologicalSex.Male);
        Assert.Equal(((decimal?)null, EnergyDataGap.Age), (teenager.Kcal, teenager.Gaps));
        Assert.Equal(EnergyDataGap.Sex, BasalMetabolicRateCalculator.Estimate(70, 170, 40, BiologicalSex.NotInformed).Gaps);
    }

    [Fact]
    public void Recorded_active_energy_is_used_alone()
    {
        var active = ActiveEnergyCalculator.Calculate(
            Daily(DailyMetric.ActiveEnergy, 450),
            Daily(DailyMetric.Steps, 9000),
            [Activity(Morning, 30, ActivityKind.Walking, 120, 3000)],
            [Workout(Evening, 60)],
            80);

        // Já inclui as caminhadas e os treinos medidos: nada é somado por cima.
        Assert.Equal((ActiveEnergyMethod.Recorded, 450m, DataSource.HealthConnect), (active.Method, active.Kcal, active.RecordedSource));
        Assert.Equal("Samsung Health", active.RecordedOrigin);
    }

    [Fact]
    public void Local_estimate_uses_compendium_met_for_workouts_and_cadence_for_steps()
    {
        var workout = Estimate(workouts: [Workout(Evening, 60)]);
        Assert.Equal(200m, workout.Kcal); // (3,5 − 1) × 80 kg × 1 h
        Assert.Equal(ActiveEnergyMethod.Estimated, workout.Method);

        var paused = Estimate(workouts: [Workout(Evening, 60, pausedSeconds: 900)]);
        Assert.Equal(150m, paused.Kcal); // 45 min ativos

        var steps = Estimate(Daily(DailyMetric.Steps, 6000));
        Assert.Equal(160m, steps.Kcal); // 6.000 × 80 × (3 − 1) ÷ (100 × 60)
        Assert.Equal(6000, steps.StepsCounted);

        Assert.Equal(ActiveEnergy.NoData, Estimate());
    }

    [Fact]
    public void Workout_registered_in_gymtrack_and_imported_from_a_watch_counts_once()
    {
        var gym = Workout(Evening, 60);
        var watchWithoutEnergy = Activity(Evening.AddMinutes(5), 50, ActivityKind.StrengthTraining);
        var once = Estimate(workouts: [gym], activities: [watchWithoutEnergy]);
        Assert.Equal(200m, once.Kcal); // o treino do GymTrack vale; o do relógio fica de fora
        Assert.Equal(1, once.ItemsOverlapped);

        // Com energia medida pelo relógio, ela vale nos minutos que ele cobre; o treino completa só o restante.
        var watchWithEnergy = Activity(Evening.AddMinutes(5), 50, ActivityKind.StrengthTraining, kcal: 250);
        var measured = Estimate(workouts: [gym], activities: [watchWithEnergy]);
        Assert.Equal(250m + 200m / 6, measured.Kcal);
        Assert.Equal(0, measured.ItemsOverlapped);
    }

    [Fact]
    public void The_same_activity_from_two_providers_is_not_duplicated()
    {
        var fromPlatform = Activity(Morning, 30, ActivityKind.Running, kcal: 300, source: DataSource.HealthConnect);
        var fromFile = Activity(Morning, 30, ActivityKind.Running, kcal: 280, source: DataSource.FileImport);
        var typed = Activity(Morning.AddMinutes(10), 10, ActivityKind.Running, source: DataSource.Manual);

        var active = Estimate(activities: [fromFile, fromPlatform, typed]);

        Assert.Equal(300m, active.Kcal); // plataforma antes do arquivo; o trecho digitado sem energia já está coberto
        Assert.Equal(2, active.ItemsOverlapped);
    }

    [Fact]
    public void Steps_of_counted_walks_leave_the_step_count()
    {
        var steps = Daily(DailyMetric.Steps, 10000);

        var withSteps = Estimate(steps, [Activity(Morning, 30, ActivityKind.Walking, kcal: 120, steps: 3000)]);
        Assert.Equal(120m + StepEnergy.NetKcal(7000, 80), withSteps.Kcal);
        Assert.Equal((7000, 3000), (withSteps.StepsCounted, withSteps.StepsExcluded));

        // Sem contagem própria: 100 passos por minuto de caminhada saem da conta (o mesmo ritmo da estimativa dos passos).
        var withoutSteps = Estimate(steps, [Activity(Morning, 30, ActivityKind.Walking)]);
        Assert.Equal(ActivityMet.NetKcal(3.8m, 80, 0.5m) + StepEnergy.NetKcal(7000, 80), withoutSteps.Kcal);
        Assert.Equal(7000, withoutSteps.StepsCounted);

        // A mesma caminhada vinda de duas fontes desconta os passos uma vez só.
        var duplicated = Estimate(steps,
        [
            Activity(Morning, 30, ActivityKind.Walking, kcal: 120, steps: 3000),
            Activity(Morning, 30, ActivityKind.Walking, kcal: 110, steps: 2900, source: DataSource.FileImport)
        ]);
        Assert.Equal(withSteps.Kcal, duplicated.Kcal);

        // Mais passos nas atividades do que no dia: nunca fica negativo.
        Assert.Equal(0, Estimate(Daily(DailyMetric.Steps, 1000), [Activity(Morning, 60, ActivityKind.Walking, kcal: 200, steps: 6000)]).StepsCounted);
    }

    [Fact]
    public void Kinds_without_a_compendium_item_are_not_invented()
    {
        var dance = Activity(Morning, 60, ActivityKind.Dancing);
        var active = Estimate(Daily(DailyMetric.Steps, 5000), [dance]);

        Assert.Equal(1, active.ItemsWithoutEstimate);
        Assert.Equal(0m, active.ActivitiesKcal);
        Assert.Equal(5000, active.StepsCounted); // sem gasto da atividade, os passos dela continuam valendo
        Assert.Null(ActivityMet.For(ActivityKind.Sports));
        Assert.Null(ActivityMet.For(ActivityKind.Other));
        Assert.Equal(new MetReference("02054", 3.5m), ActivityMet.For(ActivityKind.StrengthTraining));
    }

    [Fact]
    public void Without_weight_only_recorded_energy_counts()
    {
        var active = Estimate(Daily(DailyMetric.Steps, 8000),
            [Activity(Morning, 30, ActivityKind.Cycling, kcal: 210), Activity(Evening, 30, ActivityKind.Running)], weight: null);

        Assert.True(active.MissingWeight);
        Assert.Equal(210m, active.Kcal);
        Assert.Equal(0, active.StepsCounted);
    }

    [Fact]
    public void Energy_balance_is_consumed_minus_basal_plus_active()
    {
        var input = new EnergyDayInput(Day, new DailyValue(Day, 80), 180, 30, BiologicalSex.Male,
            Daily(DailyMetric.ActiveEnergy, 360), null, [], [], ConsumedKcal: 2000);
        var day = EnergyBalanceCalculator.Calculate(input);

        Assert.Equal(1780m, day.Basal.Kcal);
        Assert.Equal(2140m, day.TotalKcal);
        Assert.Equal(-140m, day.BalanceKcal); // déficit

        Assert.Null(EnergyBalanceCalculator.Calculate(input with { ConsumedKcal = null }).BalanceKcal); // sem registro não é zero
        var noHeight = EnergyBalanceCalculator.Calculate(input with { HeightCm = null });
        Assert.Equal(((decimal?)null, (decimal?)null, EnergyDataGap.Height), (noHeight.TotalKcal, noHeight.BalanceKcal, noHeight.Basal.Gaps));
        Assert.Equal(360m, noHeight.Active.Kcal); // a energia ativa continua disponível
    }

    [Fact]
    public void Weight_of_the_day_is_the_last_before_or_the_first_after()
    {
        var weights = new[] { new DailyValue(Day.AddDays(-10), 82), new DailyValue(Day.AddDays(-2), 81), new DailyValue(Day.AddDays(5), 79) };
        Assert.Equal(81m, EnergyBalanceCalculator.WeightOn(weights, Day)!.Value);
        Assert.Equal(82m, EnergyBalanceCalculator.WeightOn(weights, Day.AddDays(-20))!.Value);
        Assert.Equal(79m, EnergyBalanceCalculator.WeightOn(weights, Day.AddDays(30))!.Value);
        Assert.Null(EnergyBalanceCalculator.WeightOn([], Day));
    }

    [Fact]
    public void Average_expenditure_uses_only_days_that_could_be_estimated()
    {
        var basal = new BasalMetabolicRate(1800, EnergyDataGap.None);
        var days = new[]
        {
            new EnergyDay(Day, null, basal, new ActiveEnergy(ActiveEnergyMethod.Recorded, 400), null),
            new EnergyDay(Day.AddDays(1), null, basal, new ActiveEnergy(ActiveEnergyMethod.Estimated, 200), null),
            new EnergyDay(Day.AddDays(2), null, basal, ActiveEnergy.NoData, null),
            new EnergyDay(Day.AddDays(3), null, new BasalMetabolicRate(null, EnergyDataGap.Weight), new ActiveEnergy(ActiveEnergyMethod.Recorded, 500), null)
        };
        Assert.Equal((2100m, 2), EnergyBalanceCalculator.AverageTotal(days));
        Assert.Equal(((decimal?)null, 0), EnergyBalanceCalculator.AverageTotal([]));
    }
}
