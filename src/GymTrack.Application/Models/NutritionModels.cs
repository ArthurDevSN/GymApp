using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Models;

// ---------- Alimentos ----------

/// <summary>Alimento na lista ou no editor; os valores são da quantidade de referência.</summary>
public sealed record FoodItem(
    Guid Id,
    string Name,
    FoodCategory Category,
    string? Description,
    FoodUnit Unit,
    decimal ReferenceAmount,
    NutrientValues Nutrients,
    bool IsCustom,
    bool IsFavorite,
    bool IsArchived)
{
    public static FoodItem From(Food food) => new(
        food.Id, food.Name, food.Category, food.Description, food.Unit, food.ReferenceAmount, food.Nutrients,
        food.IsCustom, food.IsFavorite, food.IsArchived);
}

/// <summary>Alimento personalizado digitado (valores da quantidade de referência; nulo = não informado).</summary>
public sealed record FoodInput(
    string Name,
    FoodCategory Category,
    string? Description,
    FoodUnit Unit,
    decimal ReferenceAmount,
    decimal EnergyKcal,
    decimal? ProteinG,
    decimal? CarbsG,
    decimal? FatG,
    decimal? FiberG);

/// <summary>O que a exclusão de um alimento fez.</summary>
public enum FoodRemoval
{
    /// <summary>Personalizado nunca usado: apagado de vez.</summary>
    Deleted = 1,

    /// <summary>Usado no diário ou numa refeição favorita (ou da biblioteca): só arquivado.</summary>
    Archived = 2
}

// ---------- Diário alimentar ----------

/// <summary>Registro digitado no diário: alimento, quantidade (na unidade do alimento), dia e refeição.</summary>
public sealed record FoodEntryInput(DateOnly Date, MealType Meal, Guid FoodId, decimal Quantity);

/// <summary>Correção de um registro: dia, refeição e quantidade (os valores copiados do alimento continuam os mesmos).</summary>
public sealed record FoodEntryUpdate(DateOnly Date, MealType Meal, decimal Quantity);

/// <summary>Registro do diário com os nutrientes da quantidade consumida (sem arredondar).</summary>
public sealed record FoodEntryItem(
    Guid Id,
    Guid FoodId,
    DateOnly Date,
    MealType Meal,
    string FoodName,
    decimal Quantity,
    FoodUnit Unit,
    decimal ReferenceAmount,
    NutrientValues ReferenceNutrients,
    NutrientValues Nutrients)
{
    public static FoodEntryItem From(FoodEntry e) => new(
        e.Id, e.FoodId, e.Date, e.Meal, e.FoodName, e.Quantity, e.Unit, e.ReferenceAmount, e.ReferenceNutrients, e.Nutrients);
}

/// <summary>Uma refeição do dia com os registros e o total.</summary>
public sealed record MealGroup(MealType Meal, IReadOnlyList<FoodEntryItem> Entries, NutritionTotals Totals)
{
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>Um dia do diário: as oito refeições na ordem do dia, o total e as metas do perfil.</summary>
public sealed record FoodDay(DateOnly Date, IReadOnlyList<MealGroup> Meals, NutritionTotals Totals, DailyGoals Goals)
{
    public bool HasEntries => Totals.Entries > 0;

    public GoalProgress Progress(Nutrient nutrient) => new(Totals[nutrient].Amount, Goals.For(nutrient));

    public MealGroup Meal(MealType meal) => Meals.First(m => m.Meal == meal);
}

/// <summary>Refeição já registrada num dia, para reutilizar.</summary>
public sealed record PastMeal(DateOnly Date, MealType Meal, int Entries, decimal EnergyKcal, IReadOnlyList<string> FoodNames);

/// <summary>Item de uma refeição favorita com os valores atuais do alimento.</summary>
public sealed record FavoriteMealItemView(Guid FoodId, string FoodName, decimal Quantity, FoodUnit Unit, NutrientValues Nutrients, bool FoodArchived);

/// <summary>Refeição favorita com os itens e o total pelos valores atuais dos alimentos.</summary>
public sealed record FavoriteMealView(Guid Id, string Name, MealType Meal, IReadOnlyList<FavoriteMealItemView> Items, NutritionTotals Totals);

/// <summary>Total de um dia com registros (dias sem registro ficam de fora: não são zero).</summary>
public sealed record NutritionHistoryDay(DateOnly Date, NutritionTotals Totals);

/// <summary>Histórico do diário num período, com as médias dos dias registrados.</summary>
public sealed record NutritionHistory(DateOnly From, DateOnly To, IReadOnlyList<NutritionHistoryDay> Days, DailyGoals Goals)
{
    public int DaysWithEntries => Days.Count;

    /// <summary>
    /// Média de um nutriente nos dias registrados em que algum item o informou (só os valores informados). Sem nenhum dia
    /// assim, nula: um dia sem o valor informado não conta como zero.
    /// </summary>
    public decimal? Average(Nutrient nutrient)
    {
        var known = Days.Where(d => !d.Totals.IsUnknown(nutrient)).ToList();
        return known.Count == 0 ? null : known.Sum(d => d.Totals[nutrient].Amount) / known.Count;
    }

    /// <summary>Dias com o consumo do nutriente dentro de 10% da meta (sem meta, nulo).</summary>
    public int? DaysNearGoal(Nutrient nutrient) =>
        Goals.For(nutrient) is { } goal && goal > 0
            ? Days.Count(d => Math.Abs(d.Totals[nutrient].Amount - goal) <= goal * 0.1m)
            : null;
}

// ---------- Hidratação ----------

public sealed record WaterEntryItem(Guid Id, DateOnly Date, DateTime LoggedAt, int AmountMl, bool IsSample)
{
    public static WaterEntryItem From(WaterEntry e) => new(e.Id, e.Date, e.LoggedAt, e.AmountMl, e.IsSample);
}

/// <summary>Água de um dia: registros, total e meta.</summary>
public sealed record HydrationDay(DateOnly Date, IReadOnlyList<WaterEntryItem> Entries, int TotalMl, int? GoalMl)
{
    public GoalProgress Progress => new(TotalMl, GoalMl);
}

/// <summary>Tela de hidratação: o dia escolhido e o histórico do período (só dias com registro).</summary>
public sealed record HydrationOverview(HydrationDay Day, IReadOnlyList<DailyValue> History, int? GoalMl, DateOnly From, DateOnly To)
{
    public decimal? AverageMl => History.Count == 0 ? null : History.Average(d => d.Value);

    public int? DaysGoalReached => GoalMl is { } goal ? History.Count(d => d.Value >= goal) : null;
}

// ---------- Energia ----------

/// <summary>
/// Balanço energético: o dia escolhido, os dias do período (do mais antigo ao mais recente) e a média do gasto total
/// estimado nos dias em que ele pôde ser estimado. A média é só referência: a meta de calorias é sempre de quem usa o app.
/// </summary>
public sealed record EnergyOverview(
    EnergyDay Day,
    IReadOnlyList<EnergyDay> Days,
    decimal? AverageTotalKcal,
    int AverageDays,
    int? CalorieGoalKcal,
    DateOnly From,
    DateOnly To);

/// <summary>Evolução › Nutrição: hoje (consumo, água e balanço) e os últimos dias.</summary>
public sealed record NutritionOverview(
    FoodDay Today,
    HydrationDay TodayWater,
    EnergyDay TodayEnergy,
    NutritionHistory History,
    IReadOnlyList<DailyValue> Water,
    IReadOnlyList<EnergyDay> EnergyDays,
    int TotalFoodDays,
    int CustomFoods)
{
    public bool HasData => TotalFoodDays > 0 || Water.Count > 0 || TodayWater.Entries.Count > 0;
}

public static class DailyGoalsExtensions
{
    /// <summary>Meta do perfil para um nutriente (nula = sem meta).</summary>
    public static int? For(this DailyGoals goals, Nutrient nutrient) => nutrient switch
    {
        Nutrient.Energy => goals.CaloriesKcal,
        Nutrient.Protein => goals.ProteinG,
        Nutrient.Carbohydrate => goals.CarbsG,
        Nutrient.Fat => goals.FatG,
        Nutrient.Fiber => goals.FiberG,
        _ => null
    };
}
