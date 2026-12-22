using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>
/// Período de um relatório: a semana, o mês ou o ano inteiro (<see cref="Start"/> a <see cref="End"/>) e o último dia
/// com dados (<see cref="Through"/>). No período atual, <see cref="Through"/> é hoje e o relatório é parcial.
/// </summary>
public sealed record ReportRange(ReportPeriod Period, DateOnly Start, DateOnly End, DateOnly Through)
{
    public bool IsPartial => Through < End;

    /// <summary>Dias de <see cref="Start"/> a <see cref="Through"/>, inclusive.</summary>
    public int ElapsedDays => Through.DayNumber - Start.DayNumber + 1;

    public int TotalDays => End.DayNumber - Start.DayNumber + 1;

    /// <summary>O dia está no trecho com dados do período.</summary>
    public bool Contains(DateOnly date) => date >= Start && date <= Through;
}

/// <summary>Parte de um período usada nos gráficos (dia da semana, semana do mês ou mês do ano), recortada ao período.</summary>
public sealed record ReportBucket(DateOnly Start, DateOnly End);

/// <summary>Regras dos períodos dos relatórios semanal, mensal e anual (veja docs/inicio-relatorios-lembretes.md).</summary>
public static class ReportPeriods
{
    /// <summary>Não há relatório antes disso (limite da navegação para trás).</summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>
    /// O período que contém <paramref name="day"/>. A semana começa no primeiro dia da semana do perfil. Um dia futuro
    /// vira hoje: não há relatório de um período que ainda não começou.
    /// </summary>
    public static ReportRange For(ReportPeriod period, DateOnly day, DateOnly today, DayOfWeek firstDayOfWeek)
    {
        if (day > today) day = today;
        if (day < Earliest) day = Earliest;
        var (start, end) = period switch
        {
            ReportPeriod.Week => (FrequencyCalculator.StartOfWeek(day, firstDayOfWeek), FrequencyCalculator.StartOfWeek(day, firstDayOfWeek).AddDays(6)),
            ReportPeriod.Month => (new DateOnly(day.Year, day.Month, 1), new DateOnly(day.Year, day.Month, 1).AddMonths(1).AddDays(-1)),
            ReportPeriod.Year => (new DateOnly(day.Year, 1, 1), new DateOnly(day.Year, 12, 31)),
            _ => throw new ArgumentOutOfRangeException(nameof(period))
        };
        return new ReportRange(period, start, end, end < today ? end : today);
    }

    /// <summary>
    /// O trecho do período anterior usado na comparação: o período anterior inteiro quando o atual já terminou; enquanto
    /// o atual não termina, só os primeiros dias do anterior, em mesmo número dos dias já passados no atual (5 dias de
    /// dezembro comparados com 1º a 5 de novembro), para que totais como treinos e volume se comparem de forma justa.
    /// </summary>
    public static ReportRange Previous(ReportRange range)
    {
        var start = PreviousStart(range);
        var end = range.Start.AddDays(-1);
        var through = range.IsPartial ? Min(end, start.AddDays(range.ElapsedDays - 1)) : end;
        return new ReportRange(range.Period, start, end, through);
    }

    /// <summary>O período anterior inteiro (usado na evolução de força, que compara a melhor marca de cada período).</summary>
    public static ReportRange PreviousFull(ReportRange range)
    {
        var end = range.Start.AddDays(-1);
        return new ReportRange(range.Period, PreviousStart(range), end, end);
    }

    /// <summary>O período seguinte ou o anterior (<paramref name="step"/> = 1 ou −1), sem passar do período de hoje.</summary>
    public static ReportRange Shift(ReportRange range, int step, DateOnly today, DayOfWeek firstDayOfWeek) =>
        For(range.Period, step < 0 ? range.Start.AddDays(-1) : range.End.AddDays(1), today, firstDayOfWeek);

    public static bool CanGoBack(ReportRange range) => range.Start > Earliest;

    public static bool CanGoForward(ReportRange range, DateOnly today) => range.End < today;

    /// <summary>Partes do período para os gráficos: os dias da semana, as semanas do mês (recortadas ao mês) ou os meses do ano.</summary>
    public static IReadOnlyList<ReportBucket> Buckets(ReportRange range, DayOfWeek firstDayOfWeek)
    {
        var buckets = new List<ReportBucket>();
        switch (range.Period)
        {
            case ReportPeriod.Week:
                for (var d = range.Start; d <= range.End; d = d.AddDays(1)) buckets.Add(new ReportBucket(d, d));
                break;
            case ReportPeriod.Month:
                for (var d = range.Start; d <= range.End;)
                {
                    var weekEnd = Min(FrequencyCalculator.StartOfWeek(d, firstDayOfWeek).AddDays(6), range.End);
                    buckets.Add(new ReportBucket(d, weekEnd));
                    d = weekEnd.AddDays(1);
                }
                break;
            case ReportPeriod.Year:
                for (var month = 1; month <= 12; month++)
                {
                    var start = new DateOnly(range.Start.Year, month, 1);
                    buckets.Add(new ReportBucket(start, start.AddMonths(1).AddDays(-1)));
                }
                break;
        }
        return buckets;
    }

    /// <summary>
    /// Semanas (do primeiro dia da semana do perfil) que tocam o trecho com dados do período e quantas delas tiveram
    /// algum treino. Uma semana conta pelo dia em que começa ou pelos dias dela que caem no período.
    /// </summary>
    public static (int WithTraining, int Weeks) WeeksWithTraining(ReportRange range, IEnumerable<DateOnly> trainingDays, DayOfWeek firstDayOfWeek)
    {
        var weeks = new HashSet<DateOnly>();
        for (var d = range.Start; d <= range.Through; d = d.AddDays(1)) weeks.Add(FrequencyCalculator.StartOfWeek(d, firstDayOfWeek));
        var trained = trainingDays.Where(range.Contains).Select(d => FrequencyCalculator.StartOfWeek(d, firstDayOfWeek)).ToHashSet();
        return (weeks.Count(trained.Contains), weeks.Count);
    }

    /// <summary>Média de treinos por semana no trecho com dados (dias ÷ 7), com uma casa decimal.</summary>
    public static decimal SessionsPerWeek(int sessions, ReportRange range) =>
        Math.Round(sessions / (range.ElapsedDays / 7m), 1, MidpointRounding.AwayFromZero);

    private static DateOnly PreviousStart(ReportRange range) => range.Period switch
    {
        ReportPeriod.Week => range.Start.AddDays(-7),
        ReportPeriod.Month => range.Start.AddMonths(-1),
        ReportPeriod.Year => range.Start.AddYears(-1),
        _ => throw new ArgumentOutOfRangeException(nameof(range))
    };

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
