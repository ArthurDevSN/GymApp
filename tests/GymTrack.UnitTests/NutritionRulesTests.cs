using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>
/// GymTrack 2.0, fase 4: nutrientes pela quantidade consumida, somas sem arredondamento acumulado, metas e água.
/// Os alimentos destes testes são fictícios (só números para conferir as contas).
/// </summary>
public class NutritionRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static Food Food(decimal reference, decimal kcal, decimal? protein, decimal? carbs, decimal? fat, decimal? fiber,
        FoodUnit unit = FoodUnit.Gram) =>
        new()
        {
            Name = "Alimento de teste", Unit = unit, ReferenceAmount = reference,
            EnergyKcal = kcal, ProteinG = protein, CarbsG = carbs, FatG = fat, FiberG = fiber
        };

    private static FoodEntry Entry(Food food, decimal quantity, MealType meal = MealType.Lunch)
    {
        var entry = new FoodEntry { Date = Day, Meal = meal, Quantity = quantity };
        entry.CopyFrom(food);
        return entry;
    }

    [Fact]
    public void Fractional_quantities_scale_every_nutrient_from_the_reference_amount()
    {
        var per100g = Food(100, 130, 2.5m, 28.1m, 0.2m, 1.6m);
        var n = Entry(per100g, 37.5m).Nutrients;
        Assert.Equal(48.75m, n.EnergyKcal);
        Assert.Equal(0.9375m, n.ProteinG);
        Assert.Equal(10.5375m, n.CarbsG);
        Assert.Equal(0.075m, n.FatG);
        Assert.Equal(0.6m, n.FiberG);

        // Unidade: referência de 1 unidade, consumo de uma e meia.
        var perUnit = Food(1, 78, 6.3m, 0.6m, 5.3m, null, FoodUnit.Unit);
        var half = Entry(perUnit, 1.5m).Nutrients;
        Assert.Equal((117m, 9.45m, 0.9m, 7.95m), (half.EnergyKcal, half.ProteinG!.Value, half.CarbsG!.Value, half.FatG!.Value));
        Assert.Null(half.FiberG); // não informado continua não informado, não vira zero

        // Porção de rótulo: valores para 30 g, consumo de 45 g.
        var label = Food(30, 120, 3, 21, 2.4m, 1.5m);
        Assert.Equal(180m, Entry(label, 45).Nutrients.EnergyKcal);
        Assert.Throws<ArgumentOutOfRangeException>(() => NutritionCalculator.ForQuantity(label.Nutrients, 0, 10));
    }

    [Fact]
    public void Totals_add_raw_values_so_rounding_happens_once()
    {
        var food = Food(100, 30, 4.5m, 0, 0, 0);
        var entries = Enumerable.Range(0, 3).Select(_ => Entry(food, 10)).ToList(); // 0,45 g de proteína cada

        var totals = NutritionCalculator.Sum(entries);

        Assert.Equal(1.35m, totals.Protein.Amount); // somar 0,5 + 0,5 + 0,5 (já arredondados) daria 1,5
        Assert.Equal(1.4m, Math.Round(totals.Protein.Amount, 1, MidpointRounding.AwayFromZero));
        Assert.Equal(9m, totals.Energy.Amount);
        Assert.Equal(3, totals.Entries);

        // Muitos registros fracionados: o total é exato.
        var many = Enumerable.Range(0, 1000).Select(_ => Entry(Food(300, 100, null, null, null, null), 1)).ToList();
        Assert.Equal(333.33m, Math.Round(NutritionCalculator.Sum(many).Energy.Amount, 2));
    }

    [Fact]
    public void Nutrients_not_informed_are_counted_apart_and_never_as_zero()
    {
        var complete = Entry(Food(100, 100, 10, 10, 2, 3), 100);
        var noFiber = Entry(Food(100, 200, 5, 30, 4, null), 50);
        var totals = NutritionCalculator.Sum([complete, noFiber]);

        Assert.Equal(new NutrientTotal(3, 1), totals.Fiber); // 3 g dos informados; 1 registro sem fibras
        Assert.False(totals.Fiber.IsComplete);
        Assert.Equal(new NutrientTotal(12.5m, 0), totals.Protein);
        Assert.Equal(200m, totals[Nutrient.Energy].Amount);
        Assert.Null(NutritionCalculator.MacroEnergyKcal(NutritionCalculator.Sum([Entry(Food(100, 100, null, 10, 2, 0), 100)])));
        Assert.Equal((40m, 40m, 18m), NutritionCalculator.MacroEnergyKcal(NutritionCalculator.Sum([complete])));
        Assert.Same(NutritionTotals.Empty, NutritionCalculator.Sum(Array.Empty<FoodEntry>()));
    }

    [Fact]
    public void Meal_totals_add_up_to_the_day_total()
    {
        var rice = Food(100, 128, 2.5m, 28.1m, 0.2m, 1.6m);
        var beans = Food(100, 76, 4.8m, 13.6m, 0.5m, 8.5m);
        var entries = new[]
        {
            Entry(rice, 150, MealType.Lunch), Entry(beans, 86, MealType.Lunch),
            Entry(rice, 120, MealType.Dinner), Entry(beans, 60, MealType.Dinner),
            Entry(rice, 33, MealType.Supper)
        };

        var byMeal = entries.GroupBy(e => e.Meal).ToDictionary(g => g.Key, g => NutritionCalculator.Sum(g));
        var day = NutritionCalculator.Sum(entries);

        Assert.Equal(day.Energy.Amount, byMeal.Values.Sum(t => t.Energy.Amount));
        Assert.Equal(day.Fiber.Amount, byMeal.Values.Sum(t => t.Fiber.Amount));
        Assert.Equal(192m + 65.36m, byMeal[MealType.Lunch].Energy.Amount);
        Assert.Equal(5, day.Entries);
    }

    [Fact]
    public void Entry_keeps_the_food_snapshot_when_the_food_changes_later()
    {
        var food = Food(100, 100, 10, 10, 2, 3);
        var entry = Entry(food, 200);
        food.Name = "Outro nome";
        food.EnergyKcal = 999;
        food.ReferenceAmount = 50;

        Assert.Equal("Alimento de teste", entry.FoodName);
        Assert.Equal(200m, entry.Nutrients.EnergyKcal);
        Assert.Equal(food.Id, entry.FoodId);
    }

    [Fact]
    public void Goal_progress_compares_consumption_with_the_goal_without_inventing_one()
    {
        var under = new GoalProgress(1800, 2000);
        Assert.Equal((0.9m, 200m, false), (under.Fraction!.Value, under.Remaining!.Value, under.Reached));
        var over = new GoalProgress(2300, 2000);
        Assert.Equal((-300m, true), (over.Remaining!.Value, over.Reached));
        var none = new GoalProgress(1500, null);
        Assert.Equal(((decimal?)null, (decimal?)null, false), (none.Fraction, none.Remaining, none.Reached));
    }

    [Fact]
    public void Food_rules_catch_typing_mistakes_against_the_mass()
    {
        Assert.True(FoodRules.FitsMass(FoodUnit.Gram, 100, new NutrientValues(884, 0, 0, 100, 0)));   // óleo
        Assert.False(FoodRules.FitsMass(FoodUnit.Gram, 100, new NutrientValues(960, 0, 0, 100, 0)));  // mais de 9,5 kcal/g
        Assert.False(FoodRules.FitsMass(FoodUnit.Gram, 100, new NutrientValues(400, 300, 0, 0, 0)));  // 300 g de proteína em 100 g
        Assert.True(FoodRules.FitsMass(FoodUnit.Gram, 30, new NutrientValues(110, 24, 3, 1.5m, null)));
        Assert.True(FoodRules.FitsMass(FoodUnit.Milliliter, 100, new NutrientValues(300, 0, 115, 0, 0))); // mel: mais denso que a água
        Assert.True(FoodRules.FitsMass(FoodUnit.Unit, 1, new NutrientValues(5000, 400, 300, 200, 20)));
        Assert.False(FoodRules.IsValidAmount(0));
        Assert.True(FoodRules.IsValidAmount(FoodRules.MaxAmount));
        Assert.False(FoodRules.IsValidNutrient(-1));
        Assert.True(FoodRules.IsValidNutrient(null));
    }

    [Fact]
    public void Hydration_totals_only_days_with_entries()
    {
        var entries = new[]
        {
            new WaterEntry { Date = Day, AmountMl = 300 },
            new WaterEntry { Date = Day, AmountMl = 500 },
            new WaterEntry { Date = Day.AddDays(2), AmountMl = 200 }
        };
        Assert.Equal([(Day, 800), (Day.AddDays(2), 200)], HydrationRules.DailyTotals(entries));
        Assert.Equal(1000, HydrationRules.Total(entries));
        Assert.Equal([200, 300, 500], HydrationRules.QuickAmountsMl);
        Assert.False(HydrationRules.IsValidAmount(5));
        Assert.True(HydrationRules.IsValidAmount(5000));
        Assert.False(HydrationRules.IsValidAmount(5001));
    }
}
