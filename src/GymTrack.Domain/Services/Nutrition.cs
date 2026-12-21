using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>
/// Quantidades de nutrientes: energia em kcal e os demais em gramas. Nulo = não informado (diferente de zero):
/// um alimento sem fibras informadas não conta como zero fibra.
/// </summary>
public readonly record struct NutrientValues(decimal EnergyKcal, decimal? ProteinG, decimal? CarbsG, decimal? FatG, decimal? FiberG)
{
    public decimal? this[Nutrient nutrient] => nutrient switch
    {
        Nutrient.Energy => EnergyKcal,
        Nutrient.Protein => ProteinG,
        Nutrient.Carbohydrate => CarbsG,
        Nutrient.Fat => FatG,
        Nutrient.Fiber => FiberG,
        _ => throw new ArgumentOutOfRangeException(nameof(nutrient))
    };
}

/// <summary>Total de um nutriente: soma dos valores informados e quantos registros não informaram o nutriente.</summary>
public readonly record struct NutrientTotal(decimal Amount, int Missing)
{
    public bool IsComplete => Missing == 0;
}

/// <summary>Soma dos nutrientes de vários registros, sem arredondamento (arredonde só para exibir).</summary>
public sealed record NutritionTotals(int Entries, NutrientTotal Energy, NutrientTotal Protein, NutrientTotal Carbs, NutrientTotal Fat, NutrientTotal Fiber)
{
    public static readonly NutritionTotals Empty = new(0, default, default, default, default, default);

    /// <summary>Há registros, mas nenhum informou o nutriente: o total é desconhecido, não zero (vazio não é zero).</summary>
    public bool IsUnknown(Nutrient nutrient) => Entries > 0 && this[nutrient].Missing >= Entries;

    public NutrientTotal this[Nutrient nutrient] => nutrient switch
    {
        Nutrient.Energy => Energy,
        Nutrient.Protein => Protein,
        Nutrient.Carbohydrate => Carbs,
        Nutrient.Fat => Fat,
        Nutrient.Fiber => Fiber,
        _ => throw new ArgumentOutOfRangeException(nameof(nutrient))
    };
}

public static class NutritionCalculator
{
    /// <summary>Os nutrientes acompanhados, na ordem de exibição.</summary>
    public static IReadOnlyList<Nutrient> Nutrients { get; } = Enum.GetValues<Nutrient>();

    /// <summary>
    /// Nutrientes de uma quantidade a partir dos valores da quantidade de referência: valor × quantidade ÷ referência,
    /// em decimal e sem arredondar (ex.: 1 fatia de 25 g de um alimento com 3 g de proteína em 100 g = 0,75 g).
    /// </summary>
    public static NutrientValues ForQuantity(NutrientValues perReference, decimal referenceAmount, decimal quantity)
    {
        if (referenceAmount <= 0) throw new ArgumentOutOfRangeException(nameof(referenceAmount), "A quantidade de referência deve ser positiva.");
        if (quantity < 0) throw new ArgumentOutOfRangeException(nameof(quantity), "A quantidade não pode ser negativa.");
        return new NutrientValues(
            Scale(perReference.EnergyKcal, quantity, referenceAmount),
            perReference.ProteinG is { } p ? Scale(p, quantity, referenceAmount) : null,
            perReference.CarbsG is { } c ? Scale(c, quantity, referenceAmount) : null,
            perReference.FatG is { } f ? Scale(f, quantity, referenceAmount) : null,
            perReference.FiberG is { } fi ? Scale(fi, quantity, referenceAmount) : null);
    }

    // Multiplica antes de dividir: menos perda que dividir primeiro (o decimal guarda 28 dígitos).
    private static decimal Scale(decimal value, decimal quantity, decimal reference) => value * quantity / reference;

    /// <summary>
    /// Soma sem arredondar cada parcela: o total arredondado para exibir pode diferir da soma das parcelas
    /// arredondadas, mas não acumula erro (o número mostrado é o total real arredondado uma vez).
    /// </summary>
    public static NutritionTotals Sum(IEnumerable<NutrientValues> items)
    {
        var count = 0;
        decimal energy = 0, protein = 0, carbs = 0, fat = 0, fiber = 0;
        int noProtein = 0, noCarbs = 0, noFat = 0, noFiber = 0;
        foreach (var item in items)
        {
            count++;
            energy += item.EnergyKcal;
            Add(item.ProteinG, ref protein, ref noProtein);
            Add(item.CarbsG, ref carbs, ref noCarbs);
            Add(item.FatG, ref fat, ref noFat);
            Add(item.FiberG, ref fiber, ref noFiber);
        }
        return count == 0
            ? NutritionTotals.Empty
            : new NutritionTotals(count, new(energy, 0), new(protein, noProtein), new(carbs, noCarbs), new(fat, noFat), new(fiber, noFiber));

        static void Add(decimal? value, ref decimal sum, ref int missing)
        {
            if (value is { } v) sum += v;
            else missing++;
        }
    }

    public static NutritionTotals Sum(IEnumerable<FoodEntry> entries) => Sum(entries.Select(e => e.Nutrients));

    /// <summary>
    /// Energia de cada macronutriente pelos fatores gerais de Atwater (4 kcal/g de proteína e de carboidrato, 9 kcal/g
    /// de gordura): uma aproximação para mostrar a distribuição, diferente da energia informada no rótulo.
    /// </summary>
    public static (decimal Protein, decimal Carbs, decimal Fat)? MacroEnergyKcal(NutritionTotals totals) =>
        totals.Entries == 0 || !totals.Protein.IsComplete || !totals.Carbs.IsComplete || !totals.Fat.IsComplete
            ? null
            : (totals.Protein.Amount * 4, totals.Carbs.Amount * 4, totals.Fat.Amount * 9);
}

/// <summary>Consumo comparado com a meta do dia (sem meta, só o consumo; a meta é sempre definida por quem usa o app).</summary>
public sealed record GoalProgress(decimal Consumed, decimal? Goal)
{
    /// <summary>Fração da meta (1 = meta atingida; pode passar de 1).</summary>
    public decimal? Fraction => Goal is > 0 ? Consumed / Goal.Value : null;

    /// <summary>Quanto falta para a meta (negativo = acima da meta).</summary>
    public decimal? Remaining => Goal is { } goal ? goal - Consumed : null;

    public bool Reached => Goal is { } goal && Consumed >= goal;
}

/// <summary>Faixas aceitas para alimentos e registros do diário (valores fora delas são recusados).</summary>
public static class FoodRules
{
    /// <summary>Quantidade de referência e quantidade consumida: até 5 kg, 5 L ou 5.000 unidades.</summary>
    public const decimal MaxAmount = 5000;

    /// <summary>Energia na quantidade de referência.</summary>
    public const decimal MaxEnergyKcal = 20_000;

    /// <summary>Cada nutriente na quantidade de referência, em gramas.</summary>
    public const decimal MaxNutrientG = 5000;

    /// <summary>
    /// Energia máxima por grama ou mililitro: gordura pura tem cerca de 9 kcal/g; a folga cobre arredondamentos de rótulo.
    /// </summary>
    public const decimal MaxEnergyPerGram = 9.5m;

    /// <summary>Folga para a soma de proteínas, carboidratos e gorduras passar da massa por arredondamento de rótulo.</summary>
    public const decimal MassTolerance = 1.05m;

    /// <summary>Registros por refeição de um dia (o suficiente para qualquer refeição real).</summary>
    public const int MaxEntriesPerMeal = 50;

    public static bool IsValidAmount(decimal amount) => amount > 0 && amount <= MaxAmount;

    public static bool IsValidEnergy(decimal kcal) => kcal is >= 0 and <= MaxEnergyKcal;

    public static bool IsValidNutrient(decimal? grams) => grams is null or (>= 0 and <= MaxNutrientG);

    /// <summary>
    /// Coerência com a massa (só em gramas e mililitros): energia até 9,5 kcal por grama ou mililitro e, em gramas,
    /// proteínas + carboidratos + gorduras até a própria quantidade (com 5% de folga). Pega erros de digitação
    /// como 300 g de proteína em 100 g.
    /// </summary>
    public static bool FitsMass(FoodUnit unit, decimal referenceAmount, NutrientValues values)
    {
        if (unit == FoodUnit.Unit || referenceAmount <= 0) return true;
        if (values.EnergyKcal > referenceAmount * MaxEnergyPerGram) return false;
        if (unit != FoodUnit.Gram) return true;
        var macros = (values.ProteinG ?? 0) + (values.CarbsG ?? 0) + (values.FatG ?? 0);
        return macros <= referenceAmount * MassTolerance && (values.FiberG ?? 0) <= referenceAmount * MassTolerance;
    }
}

/// <summary>Regras da hidratação: faixas de um registro, atalhos e total do dia.</summary>
public static class HydrationRules
{
    public const int MinEntryMl = 10;
    public const int MaxEntryMl = 5000;

    /// <summary>Atalhos de registro rápido (copo, copo grande, garrafa pequena).</summary>
    public static IReadOnlyList<int> QuickAmountsMl { get; } = [200, 300, 500];

    public static bool IsValidAmount(int ml) => ml is >= MinEntryMl and <= MaxEntryMl;

    public static int Total(IEnumerable<WaterEntry> entries) => entries.Sum(e => e.AmountMl);

    /// <summary>Total por dia, só dos dias com registro (dia sem registro não é zero).</summary>
    public static IReadOnlyList<(DateOnly Date, int TotalMl)> DailyTotals(IEnumerable<WaterEntry> entries) =>
        entries.GroupBy(e => e.Date).OrderBy(g => g.Key).Select(g => (g.Key, g.Sum(e => e.AmountMl))).ToList();
}
