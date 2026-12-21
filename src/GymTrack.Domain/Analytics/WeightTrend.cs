namespace GymTrack.Domain.Analytics;

/// <summary>Um dia da série de peso, com a média móvel de 7 dias e a tendência suavizada.</summary>
public sealed record WeightTrendPoint(DateOnly Date, decimal Weight, decimal MovingAverage, decimal Trend);

/// <summary>Variação da tendência numa janela de dias (nula quando o histórico não cobre a janela).</summary>
public sealed record WindowChange(int Days, decimal? Change);

/// <summary>Resumo de uma métrica corporal num período (série diária: último valor de cada dia).</summary>
public sealed record PeriodStats(DateOnly From, DateOnly To, int Days, decimal? Average, decimal? Min, decimal? Max, decimal? First, decimal? Last)
{
    /// <summary>Último dia menos o primeiro; só existe com dois dias ou mais.</summary>
    public decimal? Change => Days >= 2 && First is { } first && Last is { } last ? last - first : null;
}

/// <summary>Período escolhido comparado com o período anterior de mesma duração.</summary>
public sealed record PeriodComparison(PeriodStats Current, PeriodStats Previous)
{
    /// <summary>Média do período atual menos a média do anterior (nula se algum dos dois não tem registros).</summary>
    public decimal? AverageDifference => Current.Average is { } current && Previous.Average is { } previous ? current - previous : null;
}

/// <summary>Análise de todo o histórico de peso de um perfil, na data de referência.</summary>
public sealed record WeightAnalysis(
    decimal? Current,
    DateOnly? CurrentDate,
    decimal? Initial,
    DateOnly? InitialDate,
    decimal? TotalChange,
    decimal? MovingAverage7,
    decimal? WeeklyChange,
    decimal? Trend,
    IReadOnlyList<WindowChange> Windows,
    IReadOnlyList<WeightTrendPoint> Points)
{
    public static readonly WeightAnalysis Empty = new(null, null, null, null, null, null, null, null,
        WeightTrend.WindowDays.Select(d => new WindowChange(d, null)).ToList(), []);
}

/// <summary>
/// Regras puras da evolução do peso: média móvel de 7 dias, tendência suavizada, variações por janela e comparação
/// de períodos. Trabalha sobre a série diária (<see cref="BodyMetrics.DailyLast"/>), em kg.
/// </summary>
/// <remarks>
/// <para><b>Tendência</b>: média móvel exponencial que considera o tempo entre as pesagens. Com fator diário
/// α = <see cref="DailySmoothing"/>, a cada pesagem feita <c>g</c> dias depois da anterior a tendência anda
/// <c>1 − (1 − α)^g</c> da distância até o novo peso. Pesagens diárias movem a tendência 10% ao dia; uma pesagem
/// semanal move cerca de 52%. A primeira pesagem é o ponto de partida. A tendência atenua a oscilação diária
/// (água, sal, horário) sem esconder mudanças que se sustentam.</para>
/// <para><b>Média móvel de 7 dias</b>: média das pesagens dos 7 dias corridos que terminam no dia (dias sem pesagem não
/// entram). <b>Variação semanal</b>: média dos últimos 7 dias menos a média dos 7 dias anteriores.</para>
/// <para><b>Janelas</b> (30, 90, 180 e 365 dias): tendência de hoje menos a tendência do dia que abre a janela; sem
/// pesagem até esse dia, a variação não existe (o histórico não cobre a janela).</para>
/// </remarks>
public static class WeightTrend
{
    public const decimal DailySmoothing = 0.1m;
    public const int MovingAverageDays = 7;
    public static readonly IReadOnlyList<int> WindowDays = [30, 90, 180, 365];

    /// <summary>Série com média móvel e tendência de cada dia com pesagem, em ordem cronológica.</summary>
    public static IReadOnlyList<WeightTrendPoint> Points(IReadOnlyList<DailyValue> daily)
    {
        var ordered = Ordered(daily);
        var points = new List<WeightTrendPoint>(ordered.Count);
        decimal trend = 0;
        var windowStart = 0;
        decimal windowSum = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var day = ordered[i];
            if (i == 0)
                trend = day.Value;
            else
            {
                var gap = day.Date.DayNumber - ordered[i - 1].Date.DayNumber;
                trend += StepFactor(gap) * (day.Value - trend);
            }

            windowSum += day.Value;
            while (ordered[windowStart].Date.DayNumber <= day.Date.DayNumber - MovingAverageDays)
                windowSum -= ordered[windowStart++].Value;
            points.Add(new WeightTrendPoint(day.Date, day.Value, windowSum / (i - windowStart + 1), trend));
        }
        return points;
    }

    /// <summary>Fração da distância até a nova pesagem que a tendência percorre depois de <paramref name="gapDays"/> dias.</summary>
    public static decimal StepFactor(int gapDays) =>
        gapDays <= 0 ? DailySmoothing : (decimal)(1 - Math.Pow(1 - (double)DailySmoothing, gapDays));

    /// <summary>Análise completa do histórico (atual, inicial, variações, média de 7 dias, tendência e janelas).</summary>
    public static WeightAnalysis Analyze(IReadOnlyList<DailyValue> daily, DateOnly today)
    {
        var points = Points(daily.Where(d => d.Date <= today).ToList());
        if (points.Count == 0) return WeightAnalysis.Empty;

        var first = points[0];
        var last = points[^1];
        var currentWeek = Average(points, today.AddDays(-(MovingAverageDays - 1)), today);
        var previousWeek = Average(points, today.AddDays(-(2 * MovingAverageDays - 1)), today.AddDays(-MovingAverageDays));
        var windows = WindowDays
            .Select(days => new WindowChange(days, TrendOn(points, today.AddDays(-days)) is { } start ? last.Trend - start : null))
            .ToList();

        return new WeightAnalysis(
            last.Weight,
            last.Date,
            first.Weight,
            first.Date,
            points.Count >= 2 ? last.Weight - first.Weight : null,
            currentWeek,
            currentWeek is { } c && previousWeek is { } p ? c - p : null,
            last.Trend,
            windows,
            points);
    }

    /// <summary>Tendência no dia (a da última pesagem até ele); nula antes da primeira pesagem.</summary>
    public static decimal? TrendOn(IReadOnlyList<WeightTrendPoint> points, DateOnly date)
    {
        decimal? trend = null;
        foreach (var point in points)
        {
            if (point.Date > date) break;
            trend = point.Trend;
        }
        return trend;
    }

    /// <summary>Resumo dos dias entre as datas (inclusivas).</summary>
    public static PeriodStats Stats(IReadOnlyList<DailyValue> daily, DateOnly from, DateOnly to)
    {
        var inRange = Ordered(daily).Where(d => d.Date >= from && d.Date <= to).ToList();
        if (inRange.Count == 0) return new PeriodStats(from, to, 0, null, null, null, null, null);
        return new PeriodStats(from, to, inRange.Count, inRange.Average(d => d.Value), inRange.Min(d => d.Value),
            inRange.Max(d => d.Value), inRange[0].Value, inRange[^1].Value);
    }

    /// <summary>O período informado comparado com o período anterior de mesma duração (termina na véspera de <paramref name="from"/>).</summary>
    public static PeriodComparison CompareWithPrevious(IReadOnlyList<DailyValue> daily, DateOnly from, DateOnly to)
    {
        if (to < from) (from, to) = (to, from);
        var length = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        return new PeriodComparison(Stats(daily, from, to), Stats(daily, previousTo.AddDays(-(length - 1)), previousTo));
    }

    private static decimal? Average(IReadOnlyList<WeightTrendPoint> points, DateOnly from, DateOnly to)
    {
        var values = points.Where(p => p.Date >= from && p.Date <= to).Select(p => p.Weight).ToList();
        return values.Count == 0 ? null : values.Average();
    }

    private static List<DailyValue> Ordered(IReadOnlyList<DailyValue> daily) =>
        daily.GroupBy(d => d.Date).Select(g => g.Last()).OrderBy(d => d.Date).ToList();
}

/// <summary>Valor de composição corporal com a indicação de que foi calculado a partir de outros valores.</summary>
public sealed record CompositionValue(decimal Value, bool IsCalculated);

/// <summary>Composição corporal de um registro: o que foi informado e o que dá para calcular a partir dele.</summary>
public sealed record BodyCompositionResult(
    CompositionValue? BodyFatPercent,
    CompositionValue? FatMassKg,
    CompositionValue? LeanMassKg,
    CompositionValue? MuscleMassKg)
{
    public bool HasAny => BodyFatPercent is not null || FatMassKg is not null || LeanMassKg is not null || MuscleMassKg is not null;
}

/// <summary>
/// Composição corporal. Só calcula o que é aritmética sobre valores do mesmo registro e marca o resultado como calculado:
/// massa de gordura = peso × gordura ÷ 100; massa magra = peso − massa de gordura; gordura = massa de gordura ÷ peso × 100.
/// A massa muscular nunca é estimada (depende do aparelho ou método de medição).
/// </summary>
public static class BodyComposition
{
    public static BodyCompositionResult Resolve(decimal? weightKg, decimal? bodyFatPercent, decimal? fatMassKg, decimal? leanMassKg, decimal? muscleMassKg)
    {
        var weight = weightKg is > 0 ? weightKg : null;
        CompositionValue? fat = Known(bodyFatPercent);
        CompositionValue? fatMass = Known(fatMassKg);
        CompositionValue? lean = Known(leanMassKg);

        if (fatMass is null && weight is { } w1 && fat is { IsCalculated: false } f1)
            fatMass = new CompositionValue(w1 * f1.Value / 100, true);
        if (fatMass is null && weight is { } w2 && lean is { IsCalculated: false } l1 && l1.Value <= w2)
            fatMass = new CompositionValue(w2 - l1.Value, true);
        if (lean is null && weight is { } w3 && fatMass is { } fm && fm.Value <= w3)
            lean = new CompositionValue(w3 - fm.Value, true);
        if (fat is null && weight is { } w4 && fatMass is { } fm2)
            fat = new CompositionValue(fm2.Value / w4 * 100, true);

        return new BodyCompositionResult(fat, fatMass, lean, Known(muscleMassKg));
    }

    private static CompositionValue? Known(decimal? value) => value is > 0 ? new CompositionValue(value.Value, false) : null;
}
