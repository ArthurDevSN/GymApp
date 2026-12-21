using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Text;

/// <summary>Textos da evolução corporal (peso, composição, medidas e fotos), iguais no celular e no computador.</summary>
public static class BodyText
{
    public const string CalculatedTag = "calculada";

    /// <summary>Explicação curta da tendência, mostrada junto do gráfico.</summary>
    public const string TrendExplanation =
        "A tendência é uma média que considera o tempo entre as pesagens e suaviza a oscilação de um dia para o outro (água, sal, horário).";

    public const string CompositionExplanation =
        "Valores marcados como calculados vêm do peso e da gordura do mesmo registro: são estimativas, não medições.";

    /// <summary>Peso atual, inicial, variação total, média de 7 dias, variação semanal e tendência.</summary>
    public static IReadOnlyList<SummaryLine> Trend(WeightAnalysis a, WeightUnit unit)
    {
        if (a.Current is not { } current) return [];
        var lines = new List<SummaryLine> { new("Peso atual", $"{Labels.Weight(current, unit)} em {Labels.Date(a.CurrentDate!.Value)}") };
        if (a.Initial is { } initial && a.TotalChange is { } total)
        {
            lines.Add(new("Peso inicial", $"{Labels.Weight(initial, unit)} em {Labels.Date(a.InitialDate!.Value)}"));
            lines.Add(new("Variação total", Labels.SignedWeight(total, unit)));
        }
        lines.Add(new("Média dos últimos 7 dias", a.MovingAverage7 is { } average ? Labels.Weight(average, unit) : "sem pesagens"));
        lines.Add(new("Em relação à semana anterior", a.WeeklyChange is { } week ? Labels.SignedWeight(week, unit) : "sem dados das duas semanas"));
        if (a.Trend is { } trend) lines.Add(new("Tendência", Labels.Weight(trend, unit)));
        return lines;
    }

    /// <summary>Variação da tendência em 30, 90, 180 e 365 dias.</summary>
    public static IReadOnlyList<SummaryLine> Windows(WeightAnalysis a, WeightUnit unit) =>
        a.Windows.Select(w => new SummaryLine(
            WindowName(w.Days),
            w.Change is { } change ? Labels.SignedWeight(change, unit) : "histórico mais curto")).ToList();

    private static string WindowName(int days) => days switch
    {
        365 => "Em 1 ano",
        180 => "Em 6 meses",
        _ => $"Em {days} dias"
    };

    /// <summary>O período escolhido comparado com o anterior de mesma duração.</summary>
    public static IReadOnlyList<SummaryLine> Comparison(PeriodComparison c, WeightUnit unit)
    {
        string Average(PeriodStats s) => s.Average is { } avg
            ? $"{Labels.Weight(avg, unit)} ({Labels.Count(s.Days, "dia", "dias")} com pesagem)"
            : "sem pesagens";
        var lines = new List<SummaryLine>
        {
            new("Média no período", Average(c.Current)),
            new($"Média de {Labels.Date(c.Previous.From)} a {Labels.Date(c.Previous.To)}", Average(c.Previous))
        };
        if (c.AverageDifference is { } difference) lines.Add(new("Diferença entre as médias", Labels.SignedWeight(difference, unit)));
        return lines;
    }

    /// <summary>Composição do registro: gordura, massa de gordura, massa magra e massa muscular (calculadas marcadas).</summary>
    public static IReadOnlyList<SummaryLine> Composition(BodyEntry entry, WeightUnit unit)
    {
        var c = entry.Composition;
        var lines = new List<SummaryLine>();
        if (c.BodyFatPercent is { } fat) lines.Add(new("Gordura corporal", Tagged(Labels.Percent(fat.Value), fat)));
        if (c.FatMassKg is { } fatMass) lines.Add(new("Massa de gordura", Tagged(Labels.Weight(fatMass.Value, unit), fatMass)));
        if (c.LeanMassKg is { } lean) lines.Add(new("Massa magra", Tagged(Labels.Weight(lean.Value, unit), lean)));
        if (c.MuscleMassKg is { } muscle) lines.Add(new("Massa muscular", Labels.Weight(muscle.Value, unit)));
        return lines;
    }

    /// <summary>De onde vem a composição mostrada (data, origem) e o aviso sobre valores calculados, se houver.</summary>
    /// <summary>Aviso da tela de um registro corporal importado (não editável aqui).</summary>
    public static string ImportedEntryNotice(DataSource source, string? origin) =>
        source is DataSource.HealthConnect or DataSource.HealthKit
            ? $"Registro importado ({ActivityText.SourceLabel(source, origin)}). Ele acompanha o que está lá: para corrigi-lo ou apagá-lo, " +
              "use o app de origem; a próxima atualização traz a mudança."
            : $"Registro importado ({ActivityText.SourceLabel(source, origin)}). Ele não pode ser editado aqui, mas pode ser excluído.";

    public static string CompositionCaption(BodyEntry entry)
    {
        var c = entry.Composition;
        var calculated = new[] { c.BodyFatPercent, c.FatMassKg, c.LeanMassKg }.Any(v => v is { IsCalculated: true });
        var origin = entry.Origin ?? Labels.Source(entry.Source);
        return $"Registro de {Labels.Date(entry.Date)} · {origin}." + (calculated ? " " + CompositionExplanation : "");
    }

    private static string Tagged(string value, CompositionValue v) => v.IsCalculated ? $"{value} · {CalculatedTag}" : value;

    // ---------- Medidas ----------

    /// <summary>Situação de um local: "05/12/2026 · -1,5 cm desde a anterior · -3 cm desde 01/10/2026".</summary>
    public static string SiteDetails(CircumferenceSiteSummary s)
    {
        if (s.LatestDate is not { } date) return "Ainda não medido";
        var parts = new List<string> { Labels.Date(date) };
        if (s.ChangeFromPrevious is { } previous) parts.Add($"{Labels.SignedCentimeters(previous)} desde a anterior");
        if (s.ChangeFromFirst is { } first && s.Count > 2) parts.Add($"{Labels.SignedCentimeters(first)} desde {Labels.Date(s.FirstDate!.Value)}");
        return string.Join(" · ", parts);
    }

    /// <summary>Resumo de um dia de medidas: "Cintura 84 cm · Quadril 100 cm · +2".</summary>
    public static string DayDetails(CircumferenceDay day, int shown = 3)
    {
        var values = day.Values.OrderBy(v => v.Key).ToList();
        var text = string.Join(" · ", values.Take(shown).Select(v => $"{Labels.Site(v.Key)} {Labels.Centimeters(v.Value)}"));
        return values.Count > shown ? $"{text} · +{values.Count - shown}" : text;
    }

    /// <summary>Linhas da comparação entre duas datas: "84 cm → 82,5 cm (-1,5 cm)".</summary>
    public static IReadOnlyList<SummaryLine> Comparison(CircumferenceComparison c) =>
        c.Lines.Select(l => new SummaryLine(Labels.Site(l.Site), l switch
        {
            { FirstCm: { } a, SecondCm: { } b } => $"{Labels.Centimeters(a)} → {Labels.Centimeters(b)} ({Labels.SignedCentimeters(b - a)})",
            { FirstCm: { } a } => $"{Labels.Centimeters(a)} → não medido",
            { SecondCm: { } b } => $"não medido → {Labels.Centimeters(b)}",
            _ => "—"
        })).ToList();

    // ---------- Fotos ----------

    public static string PhotoTitle(ProgressPhotoItem p) => $"{Labels.Date(p.TakenOn)} · {Labels.PhotoCategoryName(p.Category)}";

    /// <summary>Peso registrado perto da foto: "81,5 kg (pesagem de 03/12/2026)".</summary>
    public static string PhotoWeight(ProgressPhotoItem p, WeightUnit unit) => p.WeightKg is { } kg
        ? p.WeightDate == p.TakenOn ? Labels.Weight(kg, unit) : $"{Labels.Weight(kg, unit)} (pesagem de {Labels.Date(p.WeightDate!.Value)})"
        : "sem pesagem até 7 dias antes";

    public static IReadOnlyList<SummaryLine> PhotoComparison(PhotoComparison c, WeightUnit unit)
    {
        var lines = new List<SummaryLine>
        {
            new("Intervalo", c.DaysBetween == 0 ? "mesmo dia" : Labels.DaysSpan(c.DaysBetween)),
            new("Peso na primeira", PhotoWeight(c.Before, unit)),
            new("Peso na segunda", PhotoWeight(c.After, unit))
        };
        if (c.WeightChangeKg is { } change) lines.Add(new("Variação de peso", Labels.SignedWeight(change, unit)));
        if (c.Before.Category != c.After.Category)
            lines.Add(new("Atenção", "ângulos diferentes"));
        return lines;
    }
}
