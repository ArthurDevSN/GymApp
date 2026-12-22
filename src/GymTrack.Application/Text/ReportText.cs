using System.Globalization;
using GymTrack.Application.Models;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>
/// Textos dos relatórios. <see cref="Document"/> monta o conteúdo uma vez só para a tela, o PDF e o CSV: o que um mostra,
/// os outros também mostram. Vazio não é zero: o que não foi registrado aparece como "sem registro", nunca como 0.
/// </summary>
public static class ReportText
{
    private static CultureInfo Culture => Labels.Culture;

    private static readonly string[] MonthShort = ["Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez"];

    public const string ScreenTitle = "Relatórios";

    public const string NoData =
        "Nada registrado neste período. O relatório junta os treinos, a atividade, a alimentação, a água e o corpo do perfil em uso.";

    public const string Footer =
        "Gerado pelo GymTrack no próprio aparelho, sem internet. 1RM e tendência do peso são estimativas calculadas, não medidas.";

    public const string Intro = "Resumo da semana, do mês ou do ano, comparado com o período anterior. Exporte em PDF ou CSV para guardar ou compartilhar.";

    public static IReadOnlyList<ReportPeriod> Periods { get; } = [ReportPeriod.Week, ReportPeriod.Month, ReportPeriod.Year];

    public static string PeriodName(ReportPeriod period) => period switch
    {
        ReportPeriod.Week => "Semana",
        ReportPeriod.Month => "Mês",
        ReportPeriod.Year => "Ano",
        _ => "Período"
    };

    public static string Kind(ReportPeriod period) => period switch
    {
        ReportPeriod.Week => "Relatório semanal",
        ReportPeriod.Month => "Relatório mensal",
        _ => "Relatório anual"
    };

    /// <summary>"Semana de 30/11 a 06/12/2026", "Dezembro de 2026" ou "2026".</summary>
    public static string Title(ReportRange range) => range.Period switch
    {
        ReportPeriod.Week => $"Semana de {DayMonth(range.Start)} a {Labels.Date(range.End)}",
        ReportPeriod.Month => Labels.MonthYear(range.Start),
        _ => range.Start.Year.ToString(Culture)
    };

    public static string DocumentTitle(ReportRange range) => range.Period == ReportPeriod.Week
        ? $"{Kind(range.Period)}: {DayMonth(range.Start)} a {Labels.Date(range.End)}"
        : $"{Kind(range.Period)}: {Title(range)}";

    public static string Dates(ReportRange range) => $"{Labels.Date(range.Start)} a {Labels.Date(range.End)}";

    public static string? Partial(ReportRange range) =>
        range.IsPartial ? $"Parcial: até {Labels.Date(range.Through)} ({range.ElapsedDays} de {Labels.Count(range.TotalDays, "dia", "dias")})" : null;

    public static string Comparison(PeriodReport report)
    {
        var p = report.Previous;
        if (p.IsPartial)
            return p.ElapsedDays == 1
                ? $"Comparado com {Labels.Date(p.Start)}, o primeiro dia do período anterior."
                : $"Comparado com {Labels.Date(p.Start)} a {Labels.Date(p.Through)}, os primeiros {p.ElapsedDays} dias do período anterior.";
        return $"Comparado com {PreviousName(p)}.";
    }

    /// <summary>"a semana de 23/11 a 29/11/2026", "novembro de 2026" ou "2025".</summary>
    public static string PreviousName(ReportRange range) => range.Period switch
    {
        ReportPeriod.Week => $"a semana de {DayMonth(range.Start)} a {Labels.Date(range.End)}",
        ReportPeriod.Month => range.Start.ToString("MMMM 'de' yyyy", Culture),
        _ => range.Start.Year.ToString(Culture)
    };

    /// <summary>"a semana de 23/11 a 29/11/2026 inteira", "novembro de 2026 inteiro" ou "o ano de 2025 inteiro".</summary>
    public static string WholePrevious(ReportRange range) => range.Period switch
    {
        ReportPeriod.Week => $"{PreviousName(range)} inteira",
        ReportPeriod.Month => $"{PreviousName(range)} inteiro",
        _ => $"o ano de {PreviousName(range)} inteiro"
    };

    public static string Generated(DateTime utc) =>
        $"Gerado em {Labels.Date(DateOnly.FromDateTime(utc.ToLocalTime()))} às {Labels.Time(utc)}";

    /// <summary>Nome do arquivo sem extensão: "gymtrack-relatorio-2026-12", "-semana-2026-11-30" ou "-2026".</summary>
    public static string FileName(ReportRange range) => range.Period switch
    {
        ReportPeriod.Week => $"gymtrack-relatorio-semana-{range.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
        ReportPeriod.Month => $"gymtrack-relatorio-{range.Start.ToString("yyyy-MM", CultureInfo.InvariantCulture)}",
        _ => $"gymtrack-relatorio-{range.Start.Year.ToString(CultureInfo.InvariantCulture)}"
    };

    public static string SectionTitle(ReportSectionKind kind) => kind switch
    {
        ReportSectionKind.Training => "Treinos",
        ReportSectionKind.MuscleGroups => "Séries por grupo muscular",
        ReportSectionKind.Records => "Recordes",
        ReportSectionKind.Strength => "Evolução de força",
        ReportSectionKind.Activity => "Atividade",
        ReportSectionKind.Nutrition => "Alimentação",
        ReportSectionKind.Water => "Água",
        ReportSectionKind.Body => "Corpo e medidas",
        ReportSectionKind.Goals => "Metas diárias",
        _ => "Seção"
    };

    /// <summary>O relatório pronto para exibir. <paramref name="allRecords"/>: todos os recordes (PDF e CSV), não só os principais.</summary>
    public static ReportDocument Document(PeriodReport report, bool allRecords = false)
    {
        var sections = new List<ReportSection> { Training(report) };
        if (MuscleGroups(report) is { } groups) sections.Add(groups);
        sections.Add(Records(report, allRecords));
        sections.Add(Strength(report));
        sections.Add(Activity(report));
        sections.Add(Nutrition(report));
        sections.Add(Water(report));
        sections.Add(Body(report));
        sections.Add(Goals(report));
        return new ReportDocument(DocumentTitle(report.Range), Dates(report.Range), Partial(report.Range), Comparison(report),
            report.ProfileName, Generated(report.GeneratedAt), sections);
    }

    // ---------- Seções ----------

    private static ReportSection Training(PeriodReport report)
    {
        var t = report.Training;
        var (c, p) = (t.Current, t.Previous);
        var unit = report.Unit;
        var title = SectionTitle(ReportSectionKind.Training);
        if (c.Sessions == 0 && p.Sessions == 0)
            return new ReportSection(ReportSectionKind.Training, title, null, [], "Nenhum treino finalizado neste período nem no anterior.");

        var lines = new List<ReportLine>
        {
            new("Treinos", Labels.Integer(c.Sessions), CountComparison(c.Sessions, p.Sessions), c.Sessions, p.Sessions, "treinos")
        };
        if (report.Range.Period == ReportPeriod.Week)
        {
            lines.Add(new("Dias com treino", $"{c.TrainingDays} de {Labels.Count(report.Range.ElapsedDays, "dia", "dias")}",
                CountComparison(c.TrainingDays, p.TrainingDays), c.TrainingDays, p.TrainingDays, "dias"));
        }
        else
        {
            lines.Add(new("Dias com treino", Labels.Integer(c.TrainingDays), CountComparison(c.TrainingDays, p.TrainingDays), c.TrainingDays, p.TrainingDays, "dias"));
            if (t.WeeksWithTraining is { } weeks && t.Weeks is { } total)
                lines.Add(new("Semanas com treino (consistência)", $"{weeks} de {Labels.Count(total, "semana", "semanas")}", null, weeks, null, "semanas"));
            if (t.SessionsPerWeek is { } perWeek)
                lines.Add(new("Média por semana", $"{Labels.Number(perWeek)} {(perWeek == 1 ? "treino" : "treinos")}",
                    t.PreviousSessionsPerWeek is { } before ? Previous(Labels.Number(before), Delta(perWeek - before, Labels.Number)) : null,
                    perWeek, t.PreviousSessionsPerWeek, "treinos por semana"));
        }
        lines.Add(new("Séries concluídas", Labels.Integer(c.Sets), CountComparison(c.Sets, p.Sets), c.Sets, p.Sets, "séries"));
        lines.Add(new("Volume", Labels.Volume(c.VolumeKg, unit),
            Previous(Labels.Volume(p.VolumeKg, unit), PercentDelta(c.VolumeKg, p.VolumeKg) ?? Delta(c.VolumeKg - p.VolumeKg, v => Labels.Volume(v, unit))),
            Round(c.VolumeKg), Round(p.VolumeKg), "kg"));
        lines.Add(new("Tempo de treino", Labels.LongDuration(c.DurationSeconds),
            Previous(Labels.LongDuration(p.DurationSeconds), DurationDelta(c.DurationSeconds - p.DurationSeconds)),
            Minutes(c.DurationSeconds), Minutes(p.DurationSeconds), "min"));
        if (c.AverageDurationSeconds is { } average)
            lines.Add(new("Duração média do treino", Labels.LongDuration(average),
                p.AverageDurationSeconds is { } before ? Previous(Labels.LongDuration(before), DurationDelta(average - before)) : null,
                Minutes(average), p.AverageDurationSeconds is { } b ? Minutes(b) : null, "min"));

        var chart = new ReportChart(report.Range.Period switch
            {
                ReportPeriod.Week => "Treinos por dia",
                ReportPeriod.Month => "Treinos por semana",
                _ => "Treinos por mês"
            }, "treinos",
            t.PerBucket.Select(b => new ReportBar(BucketLabel(report.Range.Period, b.Bucket), BucketLongLabel(report.Range.Period, b.Bucket),
                b.Sessions, b.Sessions is { } n ? Labels.Count(n, "treino", "treinos") : "ainda não chegou")).ToList());
        return new ReportSection(ReportSectionKind.Training, title, null, lines, null, chart);
    }

    private static ReportSection? MuscleGroups(PeriodReport report)
    {
        var groups = report.Training.MuscleGroups;
        if (groups.Count == 0) return null;
        return new ReportSection(ReportSectionKind.MuscleGroups, SectionTitle(ReportSectionKind.MuscleGroups),
            "Séries concluídas no período, sem as de aquecimento.",
            groups.Select(g => new ReportLine(MuscleGroup.NameOf(g.MuscleGroupId), Labels.Count(g.Sets, "série", "séries"), null, g.Sets, null, "séries")).ToList(),
            null);
    }

    private static ReportSection Records(PeriodReport report, bool all)
    {
        var r = report.Records;
        var title = SectionTitle(ReportSectionKind.Records);
        if (r.Count == 0 && r.PreviousCount == 0)
            return new ReportSection(ReportSectionKind.Records, title, null, [], "Nenhum recorde superado neste período. A primeira marca de um exercício não conta como recorde.");

        var lines = new List<ReportLine>
        {
            new("Recordes superados", Labels.Integer(r.Count), CountComparison(r.Count, r.PreviousCount), r.Count, r.PreviousCount, "recordes")
        };
        foreach (var record in all ? r.All : r.Highlights)
        {
            var value = Labels.RecordValue(record.Type, record.Value, report.Unit);
            var before = record.PreviousValue is { } p ? $"Antes: {Labels.RecordValue(record.Type, p, report.Unit)} · em {Labels.Date(record.Date)}" : null;
            lines.Add(new($"{record.ExerciseName} · {Labels.Record(record.Type, record.WeightKg, report.Unit)}", value, before,
                record.Value, record.PreviousValue, RecordUnit(record.Type)));
        }
        var note = !all && r.Count > RecordsReport.ShownCount
            ? $"Os {RecordsReport.ShownCount} principais de {r.Count}. O PDF e o CSV trazem todos."
            : null;
        return new ReportSection(ReportSectionKind.Records, title, note, lines, null);
    }

    private static ReportSection Strength(PeriodReport report)
    {
        var title = SectionTitle(ReportSectionKind.Strength);
        var note = $"Melhor 1RM estimado de cada exercício (fórmula de Epley, séries de até {OneRepMaxCalculator.MaxRepsForEstimate} repetições, " +
                   $"sem aquecimento), comparado com {WholePrevious(report.PreviousFull)}. É estimativa, não teste de carga máxima.";
        if (report.Strength.Count == 0)
            return new ReportSection(ReportSectionKind.Strength, title, null, [], "Sem séries com carga e repetições neste período para estimar a força.");

        var unit = report.Unit;
        var lines = report.Strength.Select(s => new ReportLine(
            s.ExerciseName,
            Labels.Weight(s.Best, unit),
            s.PreviousBest is { } before
                ? Previous(Labels.Weight(before, unit), s.Change == 0 ? "igual" : $"{Labels.SignedWeight(s.Change!.Value, unit)}{(s.ChangePercent is { } pct ? $", {Signed(pct)}%" : "")}")
                : "Sem esse exercício no período anterior",
            Math.Round(s.Best, 2), s.PreviousBest is { } b ? Math.Round(b, 2) : null, "kg")).ToList();
        return new ReportSection(ReportSectionKind.Strength, title, note, lines, null);
    }

    private static ReportSection Activity(PeriodReport report)
    {
        var a = report.Activity;
        var title = SectionTitle(ReportSectionKind.Activity);
        var days = report.Range.ElapsedDays;
        var lines = new List<ReportLine>();
        if (a.Steps.DaysWithData > 0 || a.PreviousSteps.DaysWithData > 0)
        {
            lines.Add(new("Passos por dia (média)", a.Steps.Average is { } avg ? ActivityText.Steps(avg) : "Sem registro",
                AverageComparison(a.Steps.Average, a.PreviousSteps.Average, v => Labels.Integer((int)v)), a.Steps.Average, a.PreviousSteps.Average, "passos por dia"));
            if (a.Steps.DaysWithData > 0)
            {
                lines.Add(new("Passos no total", ActivityText.Steps(a.Steps.Total), null, a.Steps.Total, null, "passos"));
                lines.Add(new("Dias com passos registrados", $"{a.Steps.DaysWithData} de {Labels.Count(days, "dia", "dias")}",
                    null, a.Steps.DaysWithData, a.PreviousSteps.DaysWithData, "dias"));
                if (a.Steps.Best is { } best)
                    lines.Add(new("Dia com mais passos", $"{ActivityText.Steps(best.Value)} em {Labels.Date(best.Date)}", null, best.Value, null, "passos"));
            }
        }
        if (a.Distance.DaysWithData > 0 || a.PreviousDistance.DaysWithData > 0)
            lines.Add(new("Distância", a.Distance.DaysWithData > 0 ? ActivityText.Kilometers(a.Distance.Total) : "Sem registro",
                a.PreviousDistance.DaysWithData > 0
                    ? Previous(ActivityText.Kilometers(a.PreviousDistance.Total), a.Distance.DaysWithData > 0 ? PercentDelta(a.Distance.Total, a.PreviousDistance.Total) : null)
                    : "Anterior: sem registro",
                a.Distance.DaysWithData > 0 ? Math.Round(a.Distance.Total / 1000m, 2) : null,
                a.PreviousDistance.DaysWithData > 0 ? Math.Round(a.PreviousDistance.Total / 1000m, 2) : null, "km"));
        if (a.ActiveEnergy.DaysWithData > 0 || a.PreviousActiveEnergy.DaysWithData > 0)
        {
            lines.Add(new("Calorias ativas por dia (média)", a.ActiveEnergy.Average is { } avg ? ActivityText.Kcal(avg) : "Sem registro",
                AverageComparison(a.ActiveEnergy.Average, a.PreviousActiveEnergy.Average, v => ActivityText.Kcal(v)),
                a.ActiveEnergy.Average, a.PreviousActiveEnergy.Average, "kcal por dia"));
            if (a.ActiveEnergy.DaysWithData > 0)
                lines.Add(new("Calorias ativas no total", ActivityText.Kcal(a.ActiveEnergy.Total), null, Math.Round(a.ActiveEnergy.Total), null, "kcal"));
        }
        return lines.Count == 0
            ? new ReportSection(ReportSectionKind.Activity, title, null, [], "Sem passos, distância ou calorias ativas neste período nem no anterior.")
            : new ReportSection(ReportSectionKind.Activity, title,
                "Médias dos dias com registro. Cada dia usa uma fonte só (o digitado vale mais que o importado).", lines, null);
    }

    private static ReportSection Nutrition(PeriodReport report)
    {
        var (c, p) = (report.Nutrition.Current, report.Nutrition.Previous);
        var title = SectionTitle(ReportSectionKind.Nutrition);
        if (c.DaysWithEntries == 0 && p.DaysWithEntries == 0)
            return new ReportSection(ReportSectionKind.Nutrition, title, null, [], "Nenhum alimento registrado neste período nem no anterior.");

        var lines = new List<ReportLine>
        {
            new("Dias registrados", $"{c.DaysWithEntries} de {Labels.Count(report.Range.ElapsedDays, "dia", "dias")}",
                CountComparison(c.DaysWithEntries, p.DaysWithEntries), c.DaysWithEntries, p.DaysWithEntries, "dias")
        };
        foreach (var nutrient in NutritionCalculator.Nutrients)
        {
            var (now, before) = (c.Average(nutrient), p.Average(nutrient));
            // Com registros no período, o nutriente aparece mesmo sem valor informado ("Não informado"): vazio não é zero.
            if (now is null && before is null && c.DaysWithEntries == 0) continue;
            var label = nutrient == Nutrient.Energy ? "Calorias por dia (média)" : $"{NutritionText.NutrientName(nutrient)} por dia (média)";
            lines.Add(new(label, now is { } v ? NutritionText.Value(nutrient, v) : c.DaysWithEntries > 0 ? "Não informado" : "Sem registro",
                AverageComparison(now, before, x => NutritionText.Value(nutrient, x)),
                now is { } n ? Math.Round(n, 1) : null, before is { } b ? Math.Round(b, 1) : null, NutritionText.NutrientUnit(nutrient) + " por dia"));
        }
        return new ReportSection(ReportSectionKind.Nutrition, title,
            "Médias só dos dias registrados: um dia sem registro, ou um valor não informado, não conta como zero.", lines, null);
    }

    private static ReportSection Water(PeriodReport report)
    {
        var (c, p) = (report.Water.Current, report.Water.Previous);
        var title = SectionTitle(ReportSectionKind.Water);
        if (c.Days == 0 && p.Days == 0)
            return new ReportSection(ReportSectionKind.Water, title, null, [], "Nenhum registro de água neste período nem no anterior.");
        return new ReportSection(ReportSectionKind.Water, title, "Média só dos dias registrados.",
        [
            new("Dias registrados", $"{c.Days} de {Labels.Count(report.Range.ElapsedDays, "dia", "dias")}", CountComparison(c.Days, p.Days), c.Days, p.Days, "dias"),
            new("Água por dia (média)", c.AverageMl is { } avg ? NutritionText.Water(avg) : "Sem registro",
                AverageComparison(c.AverageMl, p.AverageMl, NutritionText.Water), c.AverageMl, p.AverageMl, "ml por dia")
        ], null);
    }

    private static ReportSection Body(PeriodReport report)
    {
        var b = report.Body;
        var unit = report.Unit;
        var title = SectionTitle(ReportSectionKind.Body);
        if (!b.HasData)
            return new ReportSection(ReportSectionKind.Body, title, null, [], "Sem pesagens, percentual de gordura ou medidas neste período.");

        var lines = new List<ReportLine>();
        if (b.LastWeight is { } last)
        {
            lines.Add(new("Peso (última pesagem)", $"{Labels.Weight(last.Value, unit)} em {Labels.Date(last.Date)}",
                b.FirstWeight is { } first && first.Date != last.Date ? $"Primeira do período: {Labels.Weight(first.Value, unit)} em {Labels.Date(first.Date)}" : null,
                last.Value, b.FirstWeight is { } f && f.Date != last.Date ? f.Value : null, "kg"));
            lines.Add(new("Pesagens", Labels.Integer(b.Weighings), null, b.Weighings, null, "pesagens"));
            if (b.TrendChange is { } change)
                lines.Add(new("Variação da tendência do peso", Labels.SignedWeight(Math.Round(change, 2), unit),
                    "Estimativa que suaviza as oscilações de um dia para o outro", Math.Round(change, 2), null, "kg"));
        }
        if (b.LastBodyFat is { } fat)
            lines.Add(new("Gordura corporal (informada)", $"{Labels.Percent(fat.Value)} em {Labels.Date(fat.Date)}",
                b.FirstBodyFat is { } firstFat && firstFat.Date != fat.Date
                    ? $"Primeira do período: {Labels.Percent(firstFat.Value)} ({Labels.SignedPoints(fat.Value - firstFat.Value)})"
                    : null,
                fat.Value, b.FirstBodyFat is { } ff && ff.Date != fat.Date ? ff.Value : null, "%"));
        foreach (var m in b.Measurements)
            lines.Add(new(Labels.Site(m.Site), $"{Labels.Centimeters(m.Last.Value)} em {Labels.Date(m.Last.Date)}",
                m.Reference is { } r ? $"Antes: {Labels.Centimeters(r.Value)} em {Labels.Date(r.Date)} ({Labels.SignedCentimeters(m.Change!.Value)})" : null,
                m.Last.Value, m.Reference?.Value, "cm"));
        return new ReportSection(ReportSectionKind.Body, title, null, lines, null);
    }

    private static ReportSection Goals(PeriodReport report)
    {
        var lines = new List<ReportLine>();
        var steps = report.Activity.Steps;
        if (report.Activity.StepGoal is { } stepGoal)
            lines.Add(GoalLine($"Passos (meta de {Labels.Integer(stepGoal)})", steps.DaysGoalReached, steps.DaysWithData, "Atingida",
                report.Activity.PreviousSteps.DaysGoalReached, report.Activity.PreviousSteps.DaysWithData));

        var (c, p) = (report.Nutrition.Current, report.Nutrition.Previous);
        foreach (var nutrient in NutritionCalculator.Nutrients)
        {
            if (c.Goals.For(nutrient) is not { } goal) continue;
            var name = nutrient == Nutrient.Energy ? "Calorias" : NutritionText.NutrientName(nutrient);
            lines.Add(GoalLine($"{name} (meta de {NutritionText.Value(nutrient, goal)})", c.DaysNearGoal(nutrient), c.DaysWithEntries, "Perto da meta",
                p.DaysNearGoal(nutrient), p.DaysWithEntries));
        }
        if (report.Water.GoalMl is { } waterGoal)
            lines.Add(GoalLine($"Água (meta de {NutritionText.Water(waterGoal)})", report.Water.Current.DaysGoalReached, report.Water.Current.Days, "Atingida",
                report.Water.Previous.DaysGoalReached, report.Water.Previous.Days));

        return lines.Count == 0
            ? new ReportSection(ReportSectionKind.Goals, SectionTitle(ReportSectionKind.Goals), null, [],
                "Nenhuma meta diária definida. As metas são suas: defina em Configurações › Metas diárias.")
            : new ReportSection(ReportSectionKind.Goals, SectionTitle(ReportSectionKind.Goals),
                "Passos e água contam ao atingir a meta; calorias e nutrientes, quando o dia ficou até 10% acima ou abaixo dela. " +
                "Só os dias com registro entram na conta.", lines, null);
    }

    /// <summary>Meta de um indicador: em quantos dias com registro ela foi atingida (ou ficou perto), e no trecho anterior.</summary>
    private static ReportLine GoalLine(string label, int? reached, int days, string verb, int? previousReached, int previousDays)
    {
        int? before = previousDays > 0 ? previousReached ?? 0 : null;
        var comparison = before is { } b ? $"Anterior: {b} de {Labels.Count(previousDays, "dia", "dias")}" : "Anterior: sem registro";
        return days == 0
            ? new(label, "Sem registros no período", comparison, null, before, "dias")
            : new(label, $"{verb} em {reached ?? 0} de {Labels.Count(days, "dia", "dias")} com registro", comparison, reached ?? 0, before, "dias");
    }

    // ---------- Formatação ----------

    private static string DayMonth(DateOnly date) => date.ToString("dd/MM", Culture);

    /// <summary>Rótulo curto de uma parte do período no gráfico: "Seg", "30/11" ou "Jan".</summary>
    public static string BucketLabel(ReportPeriod period, ReportBucket bucket) => period switch
    {
        ReportPeriod.Week => Labels.WeekDayShort[(int)bucket.Start.DayOfWeek],
        ReportPeriod.Month => DayMonth(bucket.Start),
        _ => MonthShort[bucket.Start.Month - 1]
    };

    /// <summary>Rótulo completo (CSV e leitores de tela): "Seg, 30/11", "30/11 a 06/12" ou "Janeiro de 2026".</summary>
    public static string BucketLongLabel(ReportPeriod period, ReportBucket bucket) => period switch
    {
        ReportPeriod.Week => $"{Labels.WeekDayShort[(int)bucket.Start.DayOfWeek]}, {DayMonth(bucket.Start)}",
        ReportPeriod.Month => bucket.Start == bucket.End ? DayMonth(bucket.Start) : $"{DayMonth(bucket.Start)} a {DayMonth(bucket.End)}",
        _ => Labels.MonthYear(bucket.Start)
    };

    private static string Previous(string text, string? delta) => delta is null ? $"Anterior: {text}" : $"Anterior: {text} ({delta})";

    private static string CountComparison(int current, int previous) =>
        Previous(Labels.Integer(previous), Delta(current - previous, v => Labels.Integer((int)v)));

    private static string AverageComparison(decimal? current, decimal? previous, Func<decimal, string> format) =>
        previous is not { } before
            ? "Anterior: sem registro"
            : Previous(format(before), current is { } now ? PercentDelta(now, before) ?? Delta(now - before, format) : null);

    private static string Delta(decimal difference, Func<decimal, string> format) =>
        difference == 0 ? "igual" : (difference > 0 ? "+" : "-") + format(Math.Abs(difference));

    private static string? PercentDelta(decimal current, decimal previous)
    {
        if (previous <= 0) return null;
        var percent = Math.Round((current - previous) / previous * 100, 0, MidpointRounding.AwayFromZero);
        return percent == 0 ? (current == previous ? "igual" : "menos de 1%") : $"{Signed(percent)}%";
    }

    private static string DurationDelta(int seconds) =>
        Math.Abs(seconds) < 60 ? "igual" : (seconds > 0 ? "+" : "-") + Labels.LongDuration(Math.Abs(seconds));

    private static string Signed(decimal value) => value.ToString("+0.#;-0.#;0", Culture);

    private static decimal Minutes(int seconds) => Math.Round(seconds / 60m, 1);

    private static decimal Round(decimal value) => Math.Round(value, 2);

    private static string RecordUnit(RecordType type) => type switch
    {
        RecordType.MaxWeight or RecordType.MaxEstimatedOneRepMax or RecordType.MaxSessionVolume => "kg",
        RecordType.MaxRepsAtWeight or RecordType.MaxReps => "repetições",
        RecordType.MaxDuration => "s",
        RecordType.MaxDistance => "m",
        _ => ""
    };
}
