using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Faixa aceita e arredondamento de cada métrica diária (valores fora da faixa são recusados ou ignorados).</summary>
public static class DailyMetricRules
{
    public static (decimal Min, decimal Max) Range(DailyMetric metric) => metric switch
    {
        DailyMetric.Steps => (0, 200_000),
        DailyMetric.Distance => (0, 500_000),          // metros
        DailyMetric.ActiveEnergy => (0, 20_000),       // kcal
        DailyMetric.RestingHeartRate => (20, 250),     // bpm
        DailyMetric.AverageHeartRate => (20, 250),     // bpm
        _ => throw new ArgumentOutOfRangeException(nameof(metric))
    };

    /// <summary>Passos, metros, kcal e bpm são guardados inteiros.</summary>
    public static decimal Round(DailyMetric metric, decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    public static bool IsValid(DailyMetric metric, decimal value)
    {
        var (min, max) = Range(metric);
        return value >= min && value <= max;
    }

    /// <summary>Categoria de dados (e de permissão) de cada métrica.</summary>
    public static HealthDataCategory Category(DailyMetric metric) => metric switch
    {
        DailyMetric.Steps => HealthDataCategory.Steps,
        DailyMetric.Distance => HealthDataCategory.Distance,
        DailyMetric.ActiveEnergy => HealthDataCategory.ActiveEnergy,
        DailyMetric.RestingHeartRate or DailyMetric.AverageHeartRate => HealthDataCategory.HeartRate,
        _ => HealthDataCategory.None
    };

    public static IReadOnlyList<DailyMetric> All { get; } = Enum.GetValues<DailyMetric>();

    /// <summary>Métricas diárias cobertas pelas categorias.</summary>
    public static IEnumerable<DailyMetric> In(HealthDataCategory categories) => All.Where(m => (categories & Category(m)) != 0);
}

/// <summary>Valor diário escolhido entre as fontes, com quantas fontes tinham valor para o mesmo dia e métrica.</summary>
public sealed record ResolvedDailyValue(DateOnly Date, DailyMetric Metric, decimal Value, DataSource Source, string? Origin, int SourceCount);

/// <summary>
/// Política de fontes da atividade diária: para cada dia e métrica vale uma única fonte, a de maior prioridade;
/// as fontes nunca são somadas (o mesmo passo contado pelo relógio e pelo celular já chega deduplicado pela
/// plataforma de saúde, e somar fontes diferentes contaria o mesmo dia duas vezes).
/// Prioridade: digitado no GymTrack › plataforma de saúde do aparelho › Samsung Health › arquivo importado.
/// O valor digitado vence porque é uma correção explícita; apagá-lo volta a mostrar o da plataforma.
/// </summary>
public static class ActivitySourcePolicy
{
    public static int Rank(DataSource source) => source switch
    {
        DataSource.Manual => 0,
        DataSource.HealthConnect or DataSource.HealthKit => 1,
        DataSource.SamsungHealth => 2,
        DataSource.FileImport => 3,
        _ => 9
    };

    /// <summary>Um valor por dia e métrica, em ordem de data e métrica.</summary>
    public static IReadOnlyList<ResolvedDailyValue> Resolve(IEnumerable<DailyHealthValue> values) =>
        values.GroupBy(v => (v.Date, v.Metric))
            .Select(g =>
            {
                var best = g.OrderBy(v => Rank(v.Source)).ThenByDescending(v => v.UpdatedAt).First();
                return new ResolvedDailyValue(g.Key.Date, g.Key.Metric, best.Value, best.Source, best.Origin, g.Count());
            })
            .OrderBy(v => v.Date).ThenBy(v => v.Metric)
            .ToList();
}

/// <summary>Resumo de uma métrica num período: só os dias com valor entram na média (dia sem dado não é zero).</summary>
public sealed record DailyMetricSummary(
    DailyMetric Metric,
    int DaysWithData,
    decimal? Average,
    decimal Total,
    ResolvedDailyValue? Best,
    int? DaysGoalReached);

public static class ActivityStatistics
{
    /// <summary>
    /// Resumo da métrica entre <paramref name="from"/> e <paramref name="to"/> (inclusivos). Com
    /// <paramref name="goal"/>, conta os dias que chegaram à meta (passos: total do dia maior ou igual à meta).
    /// </summary>
    public static DailyMetricSummary Summarize(IEnumerable<ResolvedDailyValue> values, DailyMetric metric, DateOnly from, DateOnly to, decimal? goal = null)
    {
        var days = values.Where(v => v.Metric == metric && v.Date >= from && v.Date <= to).ToList();
        if (days.Count == 0) return new DailyMetricSummary(metric, 0, null, 0, null, goal is null ? null : 0);
        var total = days.Sum(v => v.Value);
        return new DailyMetricSummary(
            metric,
            days.Count,
            Math.Round(total / days.Count, 0, MidpointRounding.AwayFromZero),
            total,
            days.OrderByDescending(v => v.Value).ThenByDescending(v => v.Date).First(),
            goal is { } g ? days.Count(v => v.Value >= g) : null);
    }
}
