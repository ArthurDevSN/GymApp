using System.Globalization;

namespace GymTrack.Domain.Services;

/// <summary>Etapa do aquecimento: percentual da carga de trabalho e repetições.</summary>
public sealed record WarmupStep(int Percent, int Reps);

/// <summary>
/// Esquema pessoal de aquecimento, guardado como texto "40:8;60:5;80:3" (percentual:repetições, em ordem crescente).
/// </summary>
public static class WarmupScheme
{
    public const string Default = "40:8;60:5;80:3";
    public const int MaxSteps = 8;
    public const int MinPercent = 10;
    public const int MaxPercent = 95;
    public const int MaxReps = 30;
    public const int MaxTextLength = 100;

    public static IReadOnlyList<WarmupStep> DefaultSteps { get; } = Parse(Default)!;

    /// <summary>Etapas do texto, ou nulo se o texto for inválido (vazio, fora das faixas ou fora de ordem).</summary>
    public static IReadOnlyList<WarmupStep>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength) return null;
        var steps = new List<WarmupStep>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(':', StringSplitOptions.TrimEntries);
            if (pieces.Length != 2
                || !int.TryParse(pieces[0], NumberStyles.None, CultureInfo.InvariantCulture, out var percent)
                || !int.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out var reps))
                return null;
            steps.Add(new WarmupStep(percent, reps));
        }
        return IsValid(steps) ? steps : null;
    }

    /// <summary>Etapas gravadas, ou as padrão quando não há esquema pessoal (ou ele é inválido).</summary>
    public static IReadOnlyList<WarmupStep> ParseOrDefault(string? text) => Parse(text) ?? DefaultSteps;

    public static bool IsValid(IReadOnlyList<WarmupStep> steps) =>
        steps.Count is >= 1 and <= MaxSteps
        && steps.All(s => s.Percent is >= MinPercent and <= MaxPercent && s.Reps is >= 1 and <= MaxReps)
        && steps.Zip(steps.Skip(1)).All(p => p.Second.Percent > p.First.Percent);

    public static string Format(IEnumerable<WarmupStep> steps) =>
        string.Join(';', steps.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Percent}:{s.Reps}")));
}

/// <summary>Série de aquecimento calculada.</summary>
public sealed record WarmupSetPlan(int Percent, decimal Weight, int Reps);

/// <summary>
/// Aquecimento a partir da carga de trabalho: cada etapa usa o percentual da carga, arredondado para uma carga possível
/// (<paramref name="round"/>: anilhas na barra ou o incremento de carga) e nunca abaixo do mínimo (a barra vazia).
/// Etapas sem carga, que chegariam à carga de trabalho ou que repetiriam a carga da anterior ficam de fora.
/// </summary>
public static class WarmupCalculator
{
    public static IReadOnlyList<WarmupSetPlan> Calculate(
        decimal workingWeight,
        IReadOnlyList<WarmupStep> steps,
        decimal minimumWeight,
        Func<decimal, decimal> round)
    {
        var result = new List<WarmupSetPlan>();
        if (workingWeight <= 0) return result;
        foreach (var step in steps.OrderBy(s => s.Percent))
        {
            var weight = Math.Max(minimumWeight, round(workingWeight * step.Percent / 100m));
            if (weight <= 0 || weight >= workingWeight) continue;
            if (result.Count > 0 && weight <= result[^1].Weight) continue;
            result.Add(new WarmupSetPlan(step.Percent, weight, step.Reps));
        }
        return result;
    }

    /// <summary>Arredonda para o múltiplo mais próximo do incremento (metade arredonda para cima).</summary>
    public static decimal RoundToIncrement(decimal value, decimal increment) =>
        increment <= 0 ? value : Math.Round(value / increment, MidpointRounding.AwayFromZero) * increment;
}

/// <summary>Carga montada: total, carga de cada lado e as anilhas de um lado (da mais pesada para a mais leve).</summary>
public sealed record PlateLoad(decimal Total, decimal PerSide, IReadOnlyList<decimal> PlatesPerSide)
{
    public bool IsBarOnly => PlatesPerSide.Count == 0;
}

/// <summary>
/// Resultado da calculadora de anilhas. <paramref name="Exact"/>: a carga desejada montada exatamente (nulo se não der);
/// <paramref name="Below"/> e <paramref name="Above"/>: as cargas possíveis mais próximas abaixo e acima.
/// </summary>
public sealed record PlateResult(decimal Target, decimal BarWeight, PlateLoad? Exact, PlateLoad? Below, PlateLoad? Above)
{
    public bool IsBelowBar => Target < BarWeight;

    /// <summary>A carga a montar: a exata ou, sem ela, a mais próxima (abaixo, em caso de empate).</summary>
    public PlateLoad? Best => Exact ?? (Below, Above) switch
    {
        ({ } b, { } a) => Target - b.Total <= a.Total - Target ? b : a,
        ({ } b, null) => b,
        (null, var a) => a
    };
}

/// <summary>
/// Anilhas de cada lado da barra. Considera quantas anilhas de cada peso forem necessárias (sem limite de pares) e,
/// entre as combinações com o menor número de anilhas, a que usa as mais pesadas primeiro. Sem combinação exata,
/// indica as cargas possíveis mais próximas. Os valores não têm unidade: use todos em kg ou todos em lb.
/// </summary>
public static class PlateCalculator
{
    private const decimal Scale = 100m; // cálculo em centésimos

    /// <summary>Maior carga aceita (em qualquer unidade), para manter o cálculo pequeno.</summary>
    public const decimal MaxTarget = 5000m;

    public static PlateResult Calculate(decimal target, decimal barWeight, IReadOnlyCollection<decimal> plates)
    {
        if (target is < 0 or > MaxTarget) throw new ArgumentOutOfRangeException(nameof(target));
        if (barWeight is < 0 or > MaxTarget) throw new ArgumentOutOfRangeException(nameof(barWeight));
        var sizes = plates.Where(p => p > 0).Select(ToUnits).Where(p => p > 0).Distinct().OrderByDescending(p => p).ToArray();
        var barOnly = new PlateLoad(barWeight, 0, []);
        if (target <= barWeight || sizes.Length == 0)
        {
            if (target == barWeight) return new PlateResult(target, barWeight, barOnly, null, null);
            return target < barWeight
                ? new PlateResult(target, barWeight, null, null, barOnly)
                : new PlateResult(target, barWeight, null, barOnly, null);
        }

        var step = sizes.Aggregate(Gcd);
        var perSide = ToUnits((target - barWeight) / 2m);
        var low = perSide / step;
        var exact = perSide % step == 0;
        var high = exact ? low : low + 1;
        var limit = high + sizes[0] / step;
        var units = sizes.Select(s => s / step).ToArray();

        // Menor número de anilhas para cada quantidade (em múltiplos do passo).
        var count = new int[limit + 1];
        Array.Fill(count, int.MaxValue);
        count[0] = 0;
        for (var amount = 1; amount <= limit; amount++)
            foreach (var u in units)
                if (u <= amount && count[amount - u] != int.MaxValue && count[amount - u] + 1 < count[amount])
                    count[amount] = count[amount - u] + 1;

        PlateLoad Load(int amount)
        {
            var list = new List<decimal>();
            var rest = amount;
            while (rest > 0)
            {
                var index = Array.FindIndex(units, u => u <= rest && count[rest - u] == count[rest] - 1);
                list.Add(sizes[index] / Scale);
                rest -= units[index];
            }
            var side = amount * step / Scale;
            return new PlateLoad(barWeight + 2 * side, side, list);
        }

        PlateLoad? exactLoad = exact && count[low] != int.MaxValue ? Load(low) : null;
        PlateLoad? below = null, above = null;
        if (exactLoad is null)
        {
            for (var a = exact ? low - 1 : low; a >= 0; a--)
                if (count[a] != int.MaxValue) { below = Load(a); break; }
            for (var a = exact ? low + 1 : high; a <= limit; a++)
                if (count[a] != int.MaxValue) { above = Load(a); break; }
        }
        return new PlateResult(target, barWeight, exactLoad, below, above);
    }

    /// <summary>A carga possível mais próxima de <paramref name="target"/> (a barra, no mínimo).</summary>
    public static decimal Nearest(decimal target, decimal barWeight, IReadOnlyCollection<decimal> plates) =>
        Calculate(target, barWeight, plates).Best?.Total ?? barWeight;

    private static int ToUnits(decimal value) => (int)Math.Round(value * Scale, MidpointRounding.AwayFromZero);

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
}

/// <summary>
/// Anilhas disponíveis, guardadas como texto "25;20;15;10;5;2.5;1.25" (em kg, ponto decimal). Sem configuração
/// pessoal, valem as listas padrão da unidade de carga do perfil.
/// </summary>
public static class PlateInventory
{
    public static IReadOnlyList<decimal> DefaultKg { get; } = [25m, 20m, 15m, 10m, 5m, 2.5m, 1.25m];
    public static IReadOnlyList<decimal> DefaultLb { get; } = [45m, 35m, 25m, 10m, 5m, 2.5m];
    public const decimal DefaultBarKg = 20m;
    public const decimal DefaultBarLb = 45m;
    public const int MaxSizes = 15;
    public const decimal MinPlateKg = 0.1m;
    public const decimal MaxPlateKg = 100m;
    public const decimal MaxBarKg = 100m;
    public const int MaxTextLength = 200;

    /// <summary>Pesos do texto (sem repetidos, do maior para o menor), ou nulo se o texto for inválido.</summary>
    public static IReadOnlyList<decimal>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength) return null;
        var plates = new List<decimal>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!decimal.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var kg)) return null;
            plates.Add(kg);
        }
        return IsValid(plates) ? plates.Distinct().OrderByDescending(p => p).ToList() : null;
    }

    public static bool IsValid(IReadOnlyCollection<decimal> platesKg) =>
        platesKg.Count is >= 1 and <= MaxSizes && platesKg.All(p => p is >= MinPlateKg and <= MaxPlateKg);

    public static bool IsValidBar(decimal barKg) => barKg is >= 0 and <= MaxBarKg;

    public static string Format(IEnumerable<decimal> platesKg) =>
        string.Join(';', platesKg.Distinct().OrderByDescending(p => p).Select(p => p.ToString("0.######", CultureInfo.InvariantCulture)));
}
