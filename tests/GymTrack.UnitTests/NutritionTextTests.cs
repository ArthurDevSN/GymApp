using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>
/// GymTrack 2.0, fase 4: textos do diário, da água e do balanço energético. Valor não informado aparece como traço (vazio
/// não é zero), metas só quando definidas e toda estimativa identificada como tal.
/// </summary>
public class NutritionTextTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private static FoodEntry Entry(decimal kcal, decimal? protein, decimal? carbs, decimal? fat, decimal? fiber, decimal quantity = 100)
    {
        var food = new Food
        {
            Name = "Alimento de teste", Unit = FoodUnit.Gram, ReferenceAmount = 100,
            EnergyKcal = kcal, ProteinG = protein, CarbsG = carbs, FatG = fat, FiberG = fiber
        };
        var entry = new FoodEntry { Date = Today, Meal = MealType.Lunch, Quantity = quantity };
        entry.CopyFrom(food);
        return entry;
    }

    [Fact]
    public void Nutrient_that_no_entry_informed_shows_a_dash_not_zero()
    {
        var totals = NutritionCalculator.Sum([Entry(130, null, 28, 0.3m, null)]);

        Assert.True(totals.IsUnknown(Nutrient.Fiber));
        Assert.True(totals.IsUnknown(Nutrient.Protein));
        Assert.False(totals.IsUnknown(Nutrient.Carbohydrate));
        Assert.False(NutritionTotals.Empty.IsUnknown(Nutrient.Fiber)); // sem registros: nada consumido ainda, não "desconhecido"

        Assert.Equal("— · 1 item sem valor", NutritionText.Total(Nutrient.Fiber, totals));
        Assert.Equal("— de 25 g", NutritionText.Progress(Nutrient.Fiber, new GoalProgress(0, 25), totals));
        Assert.Equal("—", NutritionText.Progress(Nutrient.Fiber, new GoalProgress(0, null), totals));
        // Sem consumo conhecido não dá para dizer quanto falta: só o aviso.
        Assert.Equal("1 item sem valor", NutritionText.ProgressDetail(Nutrient.Fiber, new GoalProgress(0, 25), totals));
        Assert.Equal("P — · C 28 g · G 0,3 g", NutritionText.MacroTotals(totals));
    }

    [Fact]
    public void Partial_totals_count_only_informed_values_and_say_how_many_are_missing()
    {
        var totals = NutritionCalculator.Sum([Entry(100, 10, 10, 2, 3), Entry(200, 5, 30, 4, null, 50)]);

        Assert.False(totals.IsUnknown(Nutrient.Fiber));
        Assert.Equal("3 g · 1 item sem valor", NutritionText.Total(Nutrient.Fiber, totals));
        Assert.Equal("3 de 25 g", NutritionText.Progress(Nutrient.Fiber, new GoalProgress(totals.Fiber.Amount, 25), totals));
        Assert.Equal("Faltam 22 g · 1 item sem valor",
            NutritionText.ProgressDetail(Nutrient.Fiber, new GoalProgress(totals.Fiber.Amount, 25), totals));
        Assert.Equal("12,5 g", NutritionText.Total(Nutrient.Protein, totals));
        Assert.Equal("", NutritionText.ProgressDetail(Nutrient.Protein, new GoalProgress(12.5m, null), totals));

        var partialMacros = NutritionCalculator.Sum([Entry(100, 10, 10, 2, 3), Entry(200, null, 30, 4, 1)]);
        Assert.Equal("P 10 g · C 40 g · G 6 g (só dos itens com o valor informado)", NutritionText.MacroTotals(partialMacros));
        Assert.Equal("", NutritionText.MacroTotals(NutritionTotals.Empty));
    }

    [Fact]
    public void Goal_texts_cover_no_goal_below_reached_and_above()
    {
        var totals = NutritionCalculator.Sum([Entry(1250, 50, 150, 40, 20)]);
        var below = new GoalProgress(1250, 2000);

        Assert.Equal("1.250 de 2.000 kcal", NutritionText.Progress(Nutrient.Energy, below, totals));
        Assert.Equal("1.250 kcal", NutritionText.Progress(Nutrient.Energy, new GoalProgress(1250, null), totals));
        Assert.Equal("Faltam 750 kcal", NutritionText.Remaining(Nutrient.Energy, below));
        Assert.Equal("Meta atingida", NutritionText.Remaining(Nutrient.Energy, new GoalProgress(2000, 2000)));
        Assert.Equal("300 kcal acima da meta", NutritionText.Remaining(Nutrient.Energy, new GoalProgress(2300, 2000)));
        Assert.Equal("Sem meta definida", NutritionText.Remaining(Nutrient.Energy, new GoalProgress(2300, null)));

        Assert.Equal("Meta: 2.000 kcal · Faltam 750 kcal", NutritionText.GoalLine(Nutrient.Energy, below));
        Assert.Equal("Sem meta de calorias definida", NutritionText.GoalLine(Nutrient.Energy, new GoalProgress(1250, null)));
        Assert.Equal("Sem meta de proteínas definida", NutritionText.GoalLine(Nutrient.Protein, new GoalProgress(50, null)));
        Assert.Equal("Faltam 70 g", NutritionText.ProgressDetail(Nutrient.Protein, new GoalProgress(50, 120), totals));
    }

    [Fact]
    public void Small_amounts_never_look_like_zero_and_missing_values_say_so()
    {
        Assert.Equal("< 0,1 g", NutritionText.Grams(0.03m));
        Assert.Equal("0 g", NutritionText.Grams(0));
        Assert.Equal("12,3 g", NutritionText.Grams(12.34m));
        Assert.Equal("não informado", NutritionText.Value(Nutrient.Fiber, null));
        Assert.Equal("49 kcal", NutritionText.Value(Nutrient.Energy, 48.75m));
        Assert.Equal("37,5 g", NutritionText.Amount(37.5m, FoodUnit.Gram));
        Assert.Equal("1,5 un.", NutritionText.Amount(1.5m, FoodUnit.Unit));
        Assert.Equal("P 2,5 g · C 28 g · G —", NutritionText.Macros(new NutrientValues(130, 2.5m, 28, null, null)));
    }

    [Fact]
    public void Day_titles_are_relative_to_today()
    {
        Assert.Equal("Hoje", NutritionText.DayTitle(Today, Today));
        Assert.Equal("Ontem", NutritionText.DayTitle(Today.AddDays(-1), Today));
        Assert.Equal(Labels.DateLong(Today.AddDays(-2)), NutritionText.DayTitle(Today.AddDays(-2), Today));

        Assert.Equal("Almoço · hoje", NutritionText.MealOnDay(MealType.Lunch, Today, Today));
        Assert.Equal("Jantar · ontem", NutritionText.MealOnDay(MealType.Dinner, Today.AddDays(-1), Today));
        Assert.Equal($"Ceia · {Labels.DateShort(Today.AddDays(-3))}", NutritionText.MealOnDay(MealType.Supper, Today.AddDays(-3), Today));
    }

    [Fact]
    public void History_average_uses_only_days_that_informed_the_nutrient()
    {
        var withFiber = NutritionCalculator.Sum([Entry(100, 10, 10, 2, 3)]);
        var withoutFiber = NutritionCalculator.Sum([Entry(300, 10, 10, 2, null)]);
        var history = new NutritionHistory(Today.AddDays(-29), Today,
            [new(Today.AddDays(-1), withFiber), new(Today, withoutFiber)], new DailyGoals(CaloriesKcal: 110));

        Assert.Equal(3m, history.Average(Nutrient.Fiber)); // o dia sem fibras informadas não vira zero na média
        Assert.Equal(200m, history.Average(Nutrient.Energy));
        Assert.Equal(1, history.DaysNearGoal(Nutrient.Energy)); // 100 kcal está a até 10% de 110; 300 não
        Assert.Null(history.DaysNearGoal(Nutrient.Protein)); // sem meta de proteínas

        var unknownOnly = history with { Days = [new(Today, withoutFiber)] };
        Assert.Null(unknownOnly.Average(Nutrient.Fiber));
        Assert.Null((history with { Days = [] }).Average(Nutrient.Energy));
    }

    [Fact]
    public void Water_texts_switch_to_liters_and_compare_with_the_goal()
    {
        Assert.Equal("800 ml", NutritionText.Water(800));
        Assert.Equal("1,25 L", NutritionText.Water(1250));
        Assert.Equal("2 L", NutritionText.Water(2000));

        var day = new HydrationDay(Today, [], 1250, 2000);
        Assert.Equal("1,25 L de 2 L", NutritionText.WaterProgress(day));
        Assert.Equal("Faltam 750 ml", NutritionText.WaterRemaining(day));
        Assert.Equal("Meta: 2 L · Faltam 750 ml", NutritionText.WaterGoalLine(day));
        Assert.Equal("Meta atingida", NutritionText.WaterRemaining(day with { TotalMl = 2300 }));

        var noGoal = day with { GoalMl = null };
        Assert.Equal("1,25 L", NutritionText.WaterProgress(noGoal));
        Assert.Equal("Sem meta definida", NutritionText.WaterRemaining(noGoal));
        Assert.Equal("Sem meta de água definida", NutritionText.WaterGoalLine(noGoal));
    }
}

/// <summary>Textos do balanço energético: estimativas identificadas, sinal do saldo e o motivo quando falta dado.</summary>
public class EnergyTextTests
{
    private static readonly DateOnly Day = new(2026, 12, 21);
    private static readonly BasalMetabolicRate Basal = new(1700, EnergyDataGap.None);
    private static readonly ActiveEnergy Typed = new(ActiveEnergyMethod.Recorded, 300, DataSource.Manual);

    [Fact]
    public void Balance_has_a_sign_and_says_what_it_means()
    {
        Assert.Equal("+250 kcal", EnergyText.Balance(250));
        Assert.Equal("−300 kcal", EnergyText.Balance(-300.4m));
        Assert.Equal("0 kcal", EnergyText.Balance(0.4m));
        Assert.Equal("Consumo acima do gasto estimado", EnergyText.BalanceMeaning(250));
        Assert.Equal("Consumo abaixo do gasto estimado", EnergyText.BalanceMeaning(-300));
        Assert.Equal("Consumo igual ao gasto estimado", EnergyText.BalanceMeaning(0.4m));
    }

    [Fact]
    public void Day_texts_mark_estimates_and_explain_what_is_missing()
    {
        var full = new EnergyDay(Day, null, Basal, Typed, 1700);
        Assert.Equal("2.000 kcal (estimado)", EnergyText.Total(full));
        Assert.Equal("Gasto estimado: 2.000 kcal", EnergyText.DayTotal(full));
        Assert.Equal("1.700 kcal (estimado)", EnergyText.Basal(Basal));
        Assert.Equal("Consumido 1.700 kcal · saldo −300 kcal", EnergyText.DaySummary(full));
        Assert.Equal("Digitada por você", EnergyText.ActiveMethod(Typed));

        var noFood = full with { ConsumedKcal = null, Active = ActiveEnergy.NoData };
        Assert.Equal("Registre as refeições do dia para ver o saldo.", EnergyText.NoBalance(noFood));
        Assert.Equal("Sem refeições registradas · sem atividade registrada", EnergyText.DaySummary(noFood));
        Assert.Equal("—", EnergyText.Active(ActiveEnergy.NoData));
        Assert.Equal("Nenhuma atividade registrada no dia", EnergyText.ActiveMethod(ActiveEnergy.NoData));

        var noBasal = full with { Basal = new BasalMetabolicRate(null, EnergyDataGap.Height) };
        Assert.Null(noBasal.BalanceKcal);
        Assert.Equal("Não estimado", EnergyText.Total(noBasal));
        Assert.Equal("Gasto não estimado", EnergyText.DayTotal(noBasal));
        Assert.Equal("Sem o metabolismo basal não há gasto total para comparar.", EnergyText.NoBalance(noBasal));
        Assert.Equal("Consumido 1.700 kcal", EnergyText.DaySummary(noBasal));
    }

    [Fact]
    public void Basal_gaps_name_each_missing_item()
    {
        Assert.Null(EnergyText.BasalGaps(EnergyDataGap.None));
        Assert.Equal(
            "Para estimar o metabolismo basal, registre o peso em Evolução › Corpo e informe no perfil a altura e o sexo biológico.",
            EnergyText.BasalGaps(EnergyDataGap.Weight | EnergyDataGap.Height | EnergyDataGap.Sex));
        Assert.Equal(
            "A equação de Mifflin–St Jeor foi feita para adultos: o metabolismo basal só é estimado a partir de 18 anos.",
            EnergyText.BasalGaps(EnergyDataGap.Age));
    }

    [Fact]
    public void Recorded_active_energy_is_explained_as_already_including_workouts()
    {
        Assert.Equal(["A energia ativa registrada no dia já inclui caminhadas e treinos medidos: nada mais é somado a ela."],
            EnergyText.ActiveDetails(Typed));
        Assert.Empty(EnergyText.ActiveDetails(ActiveEnergy.NoData));

        var estimated = new ActiveEnergy(ActiveEnergyMethod.Estimated, 420, ActivitiesKcal: 200, WorkoutsKcal: 150, StepsKcal: 70,
            StepsCounted: 2625, StepsExcluded: 4000, ItemsOverlapped: 1, ItemsWithoutEstimate: 2);
        Assert.Equal(
        [
            "Atividades físicas: 200 kcal",
            "Treinos de musculação: 150 kcal",
            "Passos fora das atividades: 2.625 passos (70 kcal)",
            "4.000 passos já contados nas atividades não entram de novo.",
            "1 registro sobreposto a outro não foi somado (o mesmo período conta uma vez).",
            "2 atividades sem energia registrada ficaram de fora: não há valor de referência para esse tipo."
        ], EnergyText.ActiveDetails(estimated));
        Assert.Equal("Estimada pelo GymTrack", EnergyText.ActiveMethod(estimated));
    }

    [Fact]
    public void Average_is_a_reference_only_for_days_that_could_be_estimated()
    {
        Assert.Equal("Média de 12 dias com gasto estimado: 2.150 kcal por dia", EnergyText.Average(2150.4m, 12));
        Assert.Equal("Sem dias com gasto estimado no período.", EnergyText.Average(null, 0));
        Assert.Equal("Sua meta de calorias: 2.200 kcal por dia", EnergyText.CalorieGoal(2200));
        Assert.Equal("Sem meta de calorias definida.", EnergyText.CalorieGoal(null));
    }
}
