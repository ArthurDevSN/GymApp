using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>Fase 7: períodos dos relatórios, comparação justa com o período anterior, textos e CSV.</summary>
public class ReportPeriodsTests
{
    private static readonly DateOnly Today = new(2026, 12, 5); // sábado

    [Fact]
    public void Week_follows_the_first_day_of_the_week_and_the_current_one_is_partial()
    {
        var monday = ReportPeriods.For(ReportPeriod.Week, Today, Today, DayOfWeek.Monday);
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6), Today), (monday.Start, monday.End, monday.Through));
        Assert.True(monday.IsPartial);
        Assert.Equal((6, 7), (monday.ElapsedDays, monday.TotalDays));

        var sunday = ReportPeriods.For(ReportPeriod.Week, Today, Today, DayOfWeek.Sunday);
        Assert.Equal((new DateOnly(2026, 11, 29), new DateOnly(2026, 12, 5)), (sunday.Start, sunday.End));
        Assert.False(sunday.IsPartial); // hoje é o último dia da semana

        var previous = ReportPeriods.Previous(monday);
        Assert.Equal((new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29), new DateOnly(2026, 11, 28)), (previous.Start, previous.End, previous.Through));
    }

    [Fact]
    public void Partial_month_is_compared_with_the_same_number_of_days_and_strength_with_the_whole_previous_month()
    {
        var december = ReportPeriods.For(ReportPeriod.Month, Today, Today, DayOfWeek.Monday);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), Today), (december.Start, december.End, december.Through));

        var previous = ReportPeriods.Previous(december);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 5)), (previous.Start, previous.Through));
        Assert.True(previous.IsPartial);
        var full = ReportPeriods.PreviousFull(december);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), (full.Start, full.Through));

        // Mês terminado: comparado com o anterior inteiro, mesmo que ele seja mais curto.
        var march = ReportPeriods.For(ReportPeriod.Month, new DateOnly(2026, 3, 15), Today, DayOfWeek.Monday);
        Assert.Equal(new DateOnly(2026, 3, 31), march.Through);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (ReportPeriods.Previous(march).Start, ReportPeriods.Previous(march).Through));

        // 30 dias de março contra um fevereiro de 28: o trecho anterior para no fim de fevereiro.
        var lateMarch = new DateOnly(2026, 3, 30);
        var partialMarch = ReportPeriods.For(ReportPeriod.Month, lateMarch, lateMarch, DayOfWeek.Monday);
        Assert.Equal(new DateOnly(2026, 2, 28), ReportPeriods.Previous(partialMarch).Through);
        Assert.False(ReportPeriods.Previous(partialMarch).IsPartial);
    }

    [Fact]
    public void Year_navigation_and_limits()
    {
        var year = ReportPeriods.For(ReportPeriod.Year, Today, Today, DayOfWeek.Monday);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), Today), (year.Start, year.End, year.Through));
        Assert.Equal(new DateOnly(2025, 12, 5), ReportPeriods.Previous(year).Through); // os mesmos 339 dias

        Assert.False(ReportPeriods.CanGoForward(year, Today));
        var last = ReportPeriods.Shift(year, -1, Today, DayOfWeek.Monday);
        Assert.Equal((2025, false), (last.Start.Year, last.IsPartial));
        Assert.True(ReportPeriods.CanGoForward(last, Today));
        Assert.Equal(year, ReportPeriods.Shift(last, 1, Today, DayOfWeek.Monday));
        Assert.Equal(year, ReportPeriods.Shift(year, 1, Today, DayOfWeek.Monday)); // não passa do período de hoje

        // Um dia futuro vira hoje; antes do limite, o primeiro período possível.
        Assert.Equal(Today, ReportPeriods.For(ReportPeriod.Week, Today.AddDays(30), Today, DayOfWeek.Monday).Through);
        var first = ReportPeriods.For(ReportPeriod.Year, new DateOnly(1990, 6, 1), Today, DayOfWeek.Monday);
        Assert.Equal(ReportPeriods.Earliest, first.Start);
        Assert.False(ReportPeriods.CanGoBack(first));
    }

    [Fact]
    public void Buckets_split_the_period_for_the_charts()
    {
        var week = ReportPeriods.For(ReportPeriod.Week, Today, Today, DayOfWeek.Monday);
        Assert.Equal(7, ReportPeriods.Buckets(week, DayOfWeek.Monday).Count);

        // Dezembro de 2026 começa numa terça: a primeira semana é recortada ao mês.
        var month = ReportPeriods.For(ReportPeriod.Month, Today, Today, DayOfWeek.Monday);
        Assert.Equal(
            [(1, 6), (7, 13), (14, 20), (21, 27), (28, 31)],
            ReportPeriods.Buckets(month, DayOfWeek.Monday).Select(b => (b.Start.Day, b.End.Day)));

        var year = ReportPeriods.For(ReportPeriod.Year, Today, Today, DayOfWeek.Monday);
        var months = ReportPeriods.Buckets(year, DayOfWeek.Monday);
        Assert.Equal(12, months.Count);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (months[1].Start, months[1].End));
    }

    [Fact]
    public void Consistency_counts_weeks_with_training_and_sessions_per_week()
    {
        // Novembro de 2026 começa num domingo: com semanas de segunda, ele toca 6 semanas.
        var november = ReportPeriods.For(ReportPeriod.Month, new DateOnly(2026, 11, 10), Today, DayOfWeek.Monday);
        var trained = new[] { new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 1) };
        Assert.Equal((2, 6), ReportPeriods.WeeksWithTraining(november, trained, DayOfWeek.Monday));
        Assert.Equal((2, 5), ReportPeriods.WeeksWithTraining(november, trained, DayOfWeek.Sunday));

        Assert.Equal(2.1m, ReportPeriods.SessionsPerWeek(9, november)); // 9 treinos ÷ (30 dias ÷ 7)
        Assert.Equal(0m, ReportPeriods.SessionsPerWeek(0, november));
    }
}

public class ReportTextTests
{
    private static readonly DateOnly Today = new(2026, 12, 5);

    private static PeriodReport Empty(ReportPeriod period = ReportPeriod.Month, DailyGoals? goals = null)
    {
        var range = ReportPeriods.For(period, Today, Today, DayOfWeek.Monday);
        var previous = ReportPeriods.Previous(range);
        var buckets = ReportPeriods.Buckets(range, DayOfWeek.Monday);
        goals ??= new DailyGoals();
        var steps = ActivityStatistics.Summarize([], DailyMetric.Steps, range.Start, range.Through, goals.Steps);
        var other = ActivityStatistics.Summarize([], DailyMetric.Distance, range.Start, range.Through);
        return new PeriodReport(range, previous, ReportPeriods.PreviousFull(range), buckets, true, false, "Ana", WeightUnit.Kg,
            new DateTime(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc),
            ReportService.Training(range, previous, buckets, DayOfWeek.Monday, [], []),
            new RecordsReport([], 0), [],
            new ActivityReport(steps, steps, other, other, other, other, goals.Steps),
            new NutritionReport(new NutritionHistory(range.Start, range.Through, [], goals), new NutritionHistory(previous.Start, previous.Through, [], goals)),
            new WaterReport(WaterTotals.Empty, WaterTotals.Empty, goals.WaterMl),
            new BodyReport(0, null, null, null, null, null, null, []));
    }

    [Fact]
    public void Period_texts_say_what_is_compared()
    {
        var report = Empty();
        var doc = ReportText.Document(report);
        Assert.Equal("Relatório mensal: Dezembro de 2026", doc.Title);
        Assert.Equal("01/12/2026 a 31/12/2026", doc.Dates);
        Assert.Equal("Parcial: até 05/12/2026 (5 de 31 dias)", doc.Partial);
        Assert.Equal("Comparado com 01/11/2026 a 05/11/2026, os primeiros 5 dias do período anterior.", doc.Comparison);
        Assert.Equal("gymtrack-relatorio-2026-12", ReportText.FileName(report.Range));

        var week = Empty(ReportPeriod.Week);
        Assert.Equal("Relatório semanal: 30/11 a 06/12/2026", ReportText.Document(week).Title);
        Assert.Equal("gymtrack-relatorio-semana-2026-11-30", ReportText.FileName(week.Range));
        Assert.Equal("Relatório anual: 2026", ReportText.Document(Empty(ReportPeriod.Year)).Title);

        var november = ReportPeriods.For(ReportPeriod.Month, new DateOnly(2026, 11, 10), Today, DayOfWeek.Monday);
        Assert.Equal("Comparado com outubro de 2026.", ReportText.Comparison(Empty() with { Range = november, Previous = ReportPeriods.Previous(november) }));
    }

    [Fact]
    public void Nothing_recorded_shows_empty_sections_never_zeros()
    {
        var doc = ReportText.Document(Empty());
        Assert.False(Empty().HasData);
        Assert.All(doc.Sections, s => Assert.True(s.IsEmpty, s.Title));
        Assert.All(doc.Sections, s => Assert.False(string.IsNullOrWhiteSpace(s.Empty)));
        Assert.Contains(doc.Sections, s => s.Kind == ReportSectionKind.Goals && s.Empty!.Contains("Configurações › Metas diárias"));

        var csv = ReportCsv.Build(Empty());
        var lines = csv.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("Seção;Indicador;Valor;Anterior;Unidade;Texto", lines[0]);
        Assert.Contains("Período;Início;01/12/2026;01/11/2026;data;", lines);
        Assert.Contains(lines, l => l.StartsWith("Treinos;Sem registro;;;;", StringComparison.Ordinal));
        Assert.DoesNotContain(lines.Skip(6), l => l.Split(';')[2] == "0"); // nenhum zero inventado
    }

    [Fact]
    public void Goals_appear_only_when_defined_and_without_data_say_so()
    {
        var goals = new DailyGoals(Steps: 8000, ProteinG: 150, WaterMl: 2000);
        var goalsSection = ReportText.Document(Empty(goals: goals)).Sections.Single(s => s.Kind == ReportSectionKind.Goals);
        Assert.Equal(["Passos (meta de 8.000)", "Proteínas (meta de 150 g)", "Água (meta de 2 L)"], goalsSection.Lines.Select(l => l.Label));
        Assert.All(goalsSection.Lines, l => Assert.Equal("Sem registros no período", l.Value));
        Assert.All(goalsSection.Lines, l => Assert.Null(l.Number));
    }

    [Fact]
    public void Lines_describe_values_and_comparisons_for_screen_readers()
    {
        var line = new ReportLine("Treinos", "4", "Anterior: 3 (+1)", 4, 3, "treinos");
        Assert.Equal("Treinos: 4. Anterior: 3 (+1)", line.Description);
        Assert.Equal("Volume: 1.200 kg", new ReportLine("Volume", "1.200 kg").Description);

        var chart = new ReportChart("Treinos por dia", "treinos",
            [new ReportBar("Seg", "Seg, 30/11", 1, "1 treino"), new ReportBar("Ter", "Ter, 01/12", null, "ainda não chegou")]);
        Assert.Equal(1, chart.Max);
        Assert.Equal("Treinos por dia: Seg, 30/11, 1 treino; Ter, 01/12, ainda não chegou", chart.Description);
    }
}
