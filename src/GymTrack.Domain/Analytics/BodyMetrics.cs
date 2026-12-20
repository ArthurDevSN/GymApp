namespace GymTrack.Domain.Analytics;

/// <summary>Medição corporal em formato plano para análises (peso e gordura podem vir em linhas separadas).</summary>
public sealed record BodyReading(DateOnly Date, DateTime MeasuredAt, decimal? WeightKg, decimal? BodyFatPercent);

/// <summary>Valor de uma métrica corporal num dia.</summary>
public sealed record DailyValue(DateOnly Date, decimal Value);

/// <summary>Resumo de uma métrica no período: variação do primeiro ao último dia, menor e maior valor.</summary>
public sealed record MetricSummary(decimal? Change, decimal? Min, decimal? Max, int Days)
{
    public static readonly MetricSummary Empty = new(null, null, null, 0);
}

/// <summary>Regras puras das métricas corporais (peso e gordura).</summary>
public static class BodyMetrics
{
    /// <summary>
    /// Série diária de uma métrica: em cada dia vale a última medição do dia (por <see cref="BodyReading.MeasuredAt"/>;
    /// empate fica com a última da lista). Dias sem a métrica não entram.
    /// </summary>
    public static IReadOnlyList<DailyValue> DailyLast(IEnumerable<BodyReading> readings, Func<BodyReading, decimal?> metric) =>
        readings
            .Where(r => metric(r) is not null)
            .GroupBy(r => r.Date)
            .OrderBy(g => g.Key)
            .Select(g => new DailyValue(g.Key, metric(g.OrderBy(r => r.MeasuredAt).Last())!.Value))
            .ToList();

    /// <summary>
    /// Resumo da série diária. A variação compara o último dia com o primeiro e só existe com dois dias ou mais
    /// (um único registro não indica mudança).
    /// </summary>
    public static MetricSummary Summarize(IReadOnlyList<DailyValue> series)
    {
        if (series.Count == 0) return MetricSummary.Empty;
        var ordered = series.OrderBy(v => v.Date).ToList();
        decimal? change = ordered.Count >= 2 ? ordered[^1].Value - ordered[0].Value : null;
        return new MetricSummary(change, ordered.Min(v => v.Value), ordered.Max(v => v.Value), ordered.Count);
    }
}
