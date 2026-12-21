using GymTrack.Application.Models;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>Textos da alimentação e da hidratação (iguais no celular e no computador).</summary>
public static class NutritionText
{
    public static string MealName(MealType meal) => meal switch
    {
        MealType.Breakfast => "Café da manhã",
        MealType.MorningSnack => "Lanche da manhã",
        MealType.Lunch => "Almoço",
        MealType.AfternoonSnack => "Lanche da tarde",
        MealType.PreWorkout => "Pré-treino",
        MealType.PostWorkout => "Pós-treino",
        MealType.Dinner => "Jantar",
        MealType.Supper => "Ceia",
        _ => "Refeição"
    };

    /// <summary>As refeições na ordem do dia.</summary>
    public static IReadOnlyList<MealType> Meals { get; } = Enum.GetValues<MealType>();

    /// <summary>Refeição sugerida pela hora do dia (só uma sugestão: quem registra escolhe).</summary>
    public static MealType SuggestedMeal(TimeOnly time) => time.Hour switch
    {
        < 4 => MealType.Supper,
        < 10 => MealType.Breakfast,
        < 12 => MealType.MorningSnack,
        < 15 => MealType.Lunch,
        < 19 => MealType.AfternoonSnack,
        < 22 => MealType.Dinner,
        _ => MealType.Supper
    };

    public static string UnitSymbol(FoodUnit unit) => unit switch
    {
        FoodUnit.Gram => "g",
        FoodUnit.Milliliter => "ml",
        FoodUnit.Unit => "un.",
        _ => ""
    };

    public static string UnitName(FoodUnit unit) => unit switch
    {
        FoodUnit.Gram => "Gramas (g)",
        FoodUnit.Milliliter => "Mililitros (ml)",
        FoodUnit.Unit => "Unidades (un.)",
        _ => unit.ToString()
    };

    public static IReadOnlyList<FoodUnit> Units { get; } = Enum.GetValues<FoodUnit>();

    public static string CategoryName(FoodCategory category) => category switch
    {
        FoodCategory.Cereals => "Cereais e derivados",
        FoodCategory.Vegetables => "Verduras, hortaliças e derivados",
        FoodCategory.Fruits => "Frutas e derivados",
        FoodCategory.FatsAndOils => "Gorduras e óleos",
        FoodCategory.Seafood => "Pescados e frutos do mar",
        FoodCategory.Meats => "Carnes e derivados",
        FoodCategory.Dairy => "Leite e derivados",
        FoodCategory.Beverages => "Bebidas",
        FoodCategory.Eggs => "Ovos e derivados",
        FoodCategory.Sugary => "Produtos açucarados",
        FoodCategory.Miscellaneous => "Miscelâneas",
        FoodCategory.Industrialized => "Outros industrializados",
        FoodCategory.PreparedFoods => "Alimentos preparados",
        FoodCategory.Legumes => "Leguminosas e derivados",
        FoodCategory.NutsAndSeeds => "Nozes e sementes",
        FoodCategory.Supplements => "Suplementos",
        _ => "Outros"
    };

    /// <summary>Categorias em ordem alfabética, com "Outros" no fim.</summary>
    public static IReadOnlyList<FoodCategory> Categories { get; } = Enum.GetValues<FoodCategory>()
        .OrderBy(c => c == FoodCategory.Other).ThenBy(CategoryName, StringComparer.Create(Labels.Culture, ignoreCase: true))
        .ToList();

    public static string NutrientName(Nutrient nutrient) => nutrient switch
    {
        Nutrient.Energy => "Calorias",
        Nutrient.Protein => "Proteínas",
        Nutrient.Carbohydrate => "Carboidratos",
        Nutrient.Fat => "Gorduras",
        Nutrient.Fiber => "Fibras",
        _ => nutrient.ToString()
    };

    /// <summary>Unidade de exibição do nutriente.</summary>
    public static string NutrientUnit(Nutrient nutrient) => nutrient == Nutrient.Energy ? "kcal" : "g";

    /// <summary>Quantidade com a unidade do alimento: "37,5 g", "200 ml", "1,5 un.".</summary>
    public static string Amount(decimal quantity, FoodUnit unit) => $"{Labels.Number(quantity)} {UnitSymbol(unit)}";

    public static string Kcal(decimal kcal) => ActivityText.Kcal(kcal);

    /// <summary>Gramas com até uma casa ("12,3 g"); abaixo de 0,1 g mostra "&lt; 0,1 g" para não parecer zero.</summary>
    public static string Grams(decimal grams) =>
        grams is > 0 and < 0.05m ? "< 0,1 g" : $"{grams.ToString("0.#", Labels.Culture)} g";

    /// <summary>Valor de um nutriente; nulo = "não informado".</summary>
    public static string Value(Nutrient nutrient, decimal? value) =>
        value is not { } v ? "não informado" : nutrient == Nutrient.Energy ? Kcal(v) : Grams(v);

    /// <summary>
    /// Total de um nutriente, avisando quantos itens não informaram o valor ("45,2 g · 2 itens sem valor"). Se nenhum
    /// informou, traço no lugar do total ("— · 3 itens sem valor"): vazio não é zero.
    /// </summary>
    public static string Total(Nutrient nutrient, NutritionTotals totals)
    {
        var total = totals[nutrient];
        var amount = totals.IsUnknown(nutrient) ? "—" : Value(nutrient, total.Amount);
        return amount + (total.Missing > 0 ? $" · {MissingCount(total.Missing)}" : "");
    }

    public static string MissingCount(int missing) => Labels.Count(missing, "item sem valor", "itens sem valor");

    /// <summary>"por 100 g", "por 1 un.".</summary>
    public static string PerReference(decimal referenceAmount, FoodUnit unit) => $"por {Amount(referenceAmount, unit)}";

    /// <summary>"P 3,8 g · C 42 g · G 0,3 g" (traço quando o valor não foi informado).</summary>
    public static string Macros(NutrientValues values) =>
        $"P {Short(values.ProteinG)} · C {Short(values.CarbsG)} · G {Short(values.FatG)}";

    private static string Short(decimal? grams) => grams is { } g ? Grams(g) : "—";

    /// <summary>Linha de um alimento na lista: "130 kcal por 100 g · P 2,5 g · C 28 g · G 0,2 g".</summary>
    public static string FoodSummary(FoodItem food) =>
        $"{Kcal(food.Nutrients.EnergyKcal)} {PerReference(food.ReferenceAmount, food.Unit)} · {Macros(food.Nutrients)}";

    /// <summary>Linha de um registro do diário: "150 g · 195 kcal".</summary>
    public static string EntrySummary(FoodEntryItem entry) =>
        $"{Amount(entry.Quantity, entry.Unit)} · {Kcal(entry.Nutrients.EnergyKcal)}";

    public static string MealSummary(MealGroup meal) =>
        meal.IsEmpty ? "Nada registrado" : $"{Labels.Count(meal.Entries.Count, "alimento", "alimentos")} · {Kcal(meal.Totals.Energy.Amount)}";

    /// <summary>
    /// Consumo e meta: "1.250 de 2.000 kcal"; sem meta, só o consumo. Se nenhum registro do dia informou o nutriente,
    /// traço no lugar do consumo ("— de 25 g"): vazio não é zero.
    /// </summary>
    public static string Progress(Nutrient nutrient, GoalProgress progress, NutritionTotals totals)
    {
        var unknown = totals.IsUnknown(nutrient);
        return progress.Goal is { } goal
            ? $"{(unknown ? "—" : Plain(nutrient, progress.Consumed))} de {Value(nutrient, goal)}"
            : unknown ? "—" : Value(nutrient, progress.Consumed);
    }

    /// <summary>"Faltam 750 kcal", "Meta atingida" ou "120 kcal acima da meta"; sem meta, "Sem meta definida".</summary>
    public static string Remaining(Nutrient nutrient, GoalProgress progress) => progress.Remaining switch
    {
        null => "Sem meta definida",
        0m => "Meta atingida",
        > 0m and var left => $"Faltam {Value(nutrient, left)}",
        var over => $"{Value(nutrient, -over.Value)} acima da meta"
    };

    // Número sem unidade, com o mesmo arredondamento da exibição com unidade.
    private static string Plain(Nutrient nutrient, decimal value) =>
        nutrient == Nutrient.Energy ? Labels.Integer((int)Math.Round(value)) : value.ToString("0.#", Labels.Culture);

    /// <summary>
    /// Linha de apoio de um nutriente no dia: quanto falta (só com meta) e quantos registros não informaram o valor.
    /// Se nenhum registro informou o nutriente, só o aviso: sem consumo conhecido, não dá para dizer quanto falta.
    /// Vazia quando não há meta nem itens sem valor.
    /// </summary>
    public static string ProgressDetail(Nutrient nutrient, GoalProgress progress, NutritionTotals totals)
    {
        var parts = new List<string>();
        if (progress.Goal is not null && !totals.IsUnknown(nutrient)) parts.Add(Remaining(nutrient, progress));
        var missing = totals[nutrient].Missing;
        if (missing > 0) parts.Add(MissingCount(missing));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Proteínas, carboidratos e gorduras somados ("P 45 g · C 120 g · G 30 g"); se algum registro não informou um deles,
    /// avisa que a soma é só dos informados. Sem registros, vazio.
    /// </summary>
    public static string MacroTotals(NutritionTotals totals)
    {
        if (totals.Entries == 0) return "";
        var text = $"P {MacroTotal(totals.Protein, totals.Entries)} · C {MacroTotal(totals.Carbs, totals.Entries)} · "
                   + $"G {MacroTotal(totals.Fat, totals.Entries)}";
        // Soma parcial: alguns registros informaram o nutriente e outros não.
        var partial = Partial(totals.Protein) || Partial(totals.Carbs) || Partial(totals.Fat);
        return partial ? text + " (só dos itens com o valor informado)" : text;

        bool Partial(NutrientTotal total) => total.Missing > 0 && total.Missing < totals.Entries;
    }

    // Nenhum registro informou o nutriente: traço, não zero.
    private static string MacroTotal(NutrientTotal total, int entries) => total.Missing >= entries ? "—" : Grams(total.Amount);

    /// <summary>Meta e quanto falta: "Meta: 2.000 kcal · Faltam 750 kcal"; sem meta, "Sem meta de calorias definida".</summary>
    public static string GoalLine(Nutrient nutrient, GoalProgress progress) =>
        progress.Goal is { } goal
            ? $"Meta: {Value(nutrient, goal)} · {Remaining(nutrient, progress)}"
            : $"Sem meta de {NutrientName(nutrient).ToLower(Labels.Culture)} definida";

    /// <summary>"Meta: 2 L · Faltam 800 ml"; sem meta, "Sem meta de água definida".</summary>
    public static string WaterGoalLine(HydrationDay day) =>
        day.GoalMl is { } goal ? $"Meta: {Water(goal)} · {WaterRemaining(day)}" : "Sem meta de água definida";

    public const string MacroShareNote =
        "Distribuição aproximada pelos fatores de Atwater (4 kcal por grama de proteínas e de carboidratos, 9 kcal por grama de "
        + "gorduras): pode diferir das calorias informadas nos alimentos.";

    /// <summary>"Hoje", "Ontem" ou a data por extenso.</summary>
    public static string DayTitle(DateOnly date, DateOnly today) =>
        date == today ? "Hoje" : date == today.AddDays(-1) ? "Ontem" : Labels.DateLong(date);

    /// <summary>Refeição e dia de destino: "Almoço · hoje", "Jantar · ontem", "Ceia · 18 dez".</summary>
    public static string MealOnDay(MealType meal, DateOnly date, DateOnly today) =>
        $"{MealName(meal)} · {(date == today ? "hoje" : date == today.AddDays(-1) ? "ontem" : Labels.DateShort(date))}";

    /// <summary>Distribuição das calorias entre os macronutrientes (fatores de Atwater), quando todos foram informados.</summary>
    public static string? MacroShare(NutritionTotals totals)
    {
        if (NutritionCalculator.MacroEnergyKcal(totals) is not { } kcal) return null;
        var sum = kcal.Protein + kcal.Carbs + kcal.Fat;
        if (sum <= 0) return null;
        return $"Proteínas {Share(kcal.Protein, sum)} · Carboidratos {Share(kcal.Carbs, sum)} · Gorduras {Share(kcal.Fat, sum)}";

        static string Share(decimal part, decimal total) => $"{Math.Round(part / total * 100):0}%";
    }

    public static string MassMismatch(FoodUnit unit, decimal referenceAmount) =>
        unit == FoodUnit.Gram
            ? $"Os valores passam do possível para {Amount(referenceAmount, unit)}: proteínas, carboidratos e gorduras somam mais do que a "
              + "própria quantidade, ou as calorias passam de 9,5 kcal por grama. Confira se todos os valores são da mesma porção."
            : $"As calorias passam de 9,5 kcal por ml em {Amount(referenceAmount, unit)}. Confira se os valores são da mesma porção.";

    public static string PastMealTitle(PastMeal meal) => $"{MealName(meal.Meal)} · {Labels.DateShort(meal.Date)}";

    public static string PastMealDetails(PastMeal meal) =>
        $"{Labels.Count(meal.Entries, "alimento", "alimentos")} · {Kcal(meal.EnergyKcal)} · {string.Join(", ", meal.FoodNames)}";

    public static string FavoriteMealDetails(FavoriteMealView meal) =>
        $"{Labels.Count(meal.Items.Count, "alimento", "alimentos")} · {Kcal(meal.Totals.Energy.Amount)} · "
        + string.Join(", ", meal.Items.Select(i => i.FoodName));

    /// <summary>Aviso de que os totais são calculados (não medidos).</summary>
    public const string CalculationNote =
        "Os totais são calculados a partir das quantidades registradas e dos valores informados em cada alimento, sem arredondar "
        + "as parcelas. Itens sem um nutriente informado não entram no total daquele nutriente.";

    public const string LibraryNote =
        "Cadastre os alimentos que você consome com os valores do rótulo ou de uma tabela de composição. O GymTrack não inventa "
        + "valores nutricionais e funciona sem internet.";

    // ---------- Água ----------

    public static string Ml(int ml) => $"{Labels.Integer(ml)} ml";

    /// <summary>Volume em litros ("1,25 L").</summary>
    public static string Liters(decimal ml) => $"{(ml / 1000m).ToString("0.##", Labels.Culture)} L";

    /// <summary>Total do dia: abaixo de 1 L em ml, depois em litros.</summary>
    public static string Water(decimal ml) => ml < 1000 ? Ml((int)Math.Round(ml)) : Liters(ml);

    public static string WaterProgress(HydrationDay day) =>
        day.GoalMl is { } goal ? $"{Water(day.TotalMl)} de {Water(goal)}" : Water(day.TotalMl);

    public static string WaterRemaining(HydrationDay day) => day.Progress.Remaining switch
    {
        null => "Sem meta definida",
        <= 0m => "Meta atingida",
        var left => $"Faltam {Water(left.Value)}"
    };
}
