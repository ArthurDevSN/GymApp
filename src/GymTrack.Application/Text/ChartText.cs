using GymTrack.Domain.Analytics;

namespace GymTrack.Application.Text;

/// <summary>O que cada ponto de um gráfico representa: um dia, uma semana (pelo dia em que começa) ou um mês.</summary>
public enum ChartPeriod
{
    Day,
    Week,
    Month
}

/// <summary>Um ponto de gráfico: o dia (ou o início da semana ou do mês) e o valor já na unidade mostrada na tela.</summary>
public readonly record struct ChartPoint(DateOnly Date, double Value);

/// <summary>
/// Descrição em texto dos gráficos e do calendário de treinos, lida pelos leitores de tela no lugar do desenho: o que o
/// gráfico mostra, de quando a quando, o maior, o menor e o último valor. Só os valores registrados entram; linhas de
/// tendência (estimativas) ficam de fora, e a legenda da tela continua explicando o desenho.
/// </summary>
public static class ChartText
{
    public static string Describe(string title, IEnumerable<ChartPoint> values, ChartPeriod period, Func<double, string> format)
    {
        var points = values.OrderBy(p => p.Date).ToList();
        if (points.Count == 0) return $"{title}: sem dados no período.";
        var withYear = points[0].Date.Year != points[^1].Date.Year;
        string When(ChartPoint p) => Period(p.Date, period, withYear);
        if (points.Count == 1) return $"{title}: {format(points[0].Value)}, {When(points[0])}.";

        // O primeiro maior e o primeiro menor (em empate, o mais antigo).
        var max = points[0];
        var min = points[0];
        foreach (var point in points)
        {
            if (point.Value > max.Value) max = point;
            if (point.Value < min.Value) min = point;
        }
        var last = points[^1];
        return $"{title}: {Count(points.Count, period)}, de {When(points[0])} a {When(last)}. " +
               $"Maior: {format(max.Value)}, {When(max)}. Menor: {format(min.Value)}, {When(min)}. " +
               $"Último: {format(last.Value)}, {When(last)}.";
    }

    /// <summary>Calendário de treinos (um quadrado por dia, mais escuro com mais séries), contado em texto.</summary>
    public static string Heatmap(IReadOnlyList<HeatmapCell> cells)
    {
        if (cells.Count == 0) return "Calendário de treinos: sem dias no período.";
        var withYear = cells[0].Date.Year != cells[^1].Date.Year;
        var head = $"Calendário de treinos de {Day(cells[0].Date, withYear)} a {Day(cells[^1].Date, withYear)}";
        var trained = cells.Where(c => c.Value > 0).ToList();
        if (trained.Count == 0) return $"{head}: nenhum dia com séries registradas.";
        var best = trained[0];
        foreach (var cell in trained)
            if (cell.Value > best.Value) best = cell;
        return $"{head}: treino em {trained.Count} de {Labels.Count(cells.Count, "dia", "dias")}. " +
               $"Dia com mais séries: {Day(best.Date, withYear)}, {Labels.Count(best.Value, "série", "séries")}. " +
               $"Último treino: {Day(trained[^1].Date, withYear)}.";
    }

    public static string Period(DateOnly date, ChartPeriod period, bool withYear = false) => period switch
    {
        ChartPeriod.Week => $"semana de {Day(date, withYear)}",
        ChartPeriod.Month => date.ToString("MMMM 'de' yyyy", Labels.Culture),
        _ => Day(date, withYear)
    };

    private static string Day(DateOnly date, bool withYear) =>
        date.ToString(withYear ? "d 'de' MMMM 'de' yyyy" : "d 'de' MMMM", Labels.Culture);

    private static string Count(int count, ChartPeriod period) => period switch
    {
        ChartPeriod.Week => Labels.Count(count, "semana", "semanas"),
        ChartPeriod.Month => Labels.Count(count, "mês", "meses"),
        _ => Labels.Count(count, "dia", "dias")
    };
}
