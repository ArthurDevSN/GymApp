using GymTrack.Application.Models;

namespace GymTrack.Application.Text;

/// <summary>Linha de informação (rótulo e valor) mostrada nos resumos.</summary>
public sealed record SummaryLine(string Label, string Value);

/// <summary>Textos do resumo individual do perfil, iguais no celular e no computador.</summary>
public static class OverviewText
{
    public static IReadOnlyList<SummaryLine> Personal(ProfileOverview o) =>
    [
        new("Idade", o.AgeYears is { } age ? Labels.Count(age, "ano", "anos") : "Não informada"),
        new("Sexo biológico", Labels.Sex(o.BiologicalSex)),
        new("Altura", o.HeightCm is { } h ? $"{Labels.Number(h)} cm" : "Não informada"),
        new("Objetivo", Labels.BodyGoalName(o.Goal)),
        new("Experiência", Labels.Experience(o.ExperienceLevel)),
        new("Unidade de peso", Labels.UnitName(o.WeightUnit)),
        new("Perfil criado em", Labels.Date(DateOnly.FromDateTime(o.CreatedAt.ToLocalTime())))
    ];

    /// <summary>Só as metas definidas (vazio = nenhuma meta).</summary>
    public static IReadOnlyList<SummaryLine> Goals(DailyGoals g)
    {
        var lines = new List<SummaryLine>();
        void Add(string label, int? value, string unit)
        {
            if (value is { } v) lines.Add(new(label, $"{Labels.Integer(v)} {unit}"));
        }
        Add("Passos", g.Steps, "passos");
        Add("Calorias", g.CaloriesKcal, "kcal");
        Add("Proteína", g.ProteinG, "g");
        Add("Carboidratos", g.CarbsG, "g");
        Add("Gorduras", g.FatG, "g");
        Add("Fibras", g.FiberG, "g");
        Add("Água", g.WaterMl, "ml");
        return lines;
    }

    /// <summary>Peso e gordura corporal (vazio sem registros).</summary>
    public static IReadOnlyList<SummaryLine> Body(ProfileOverview o)
    {
        var unit = o.WeightUnit;
        var lines = new List<SummaryLine>();
        if (o.LatestWeight is { WeightKg: { } latest } last)
            lines.Add(new("Peso atual", $"{Labels.Weight(latest, unit)} em {Labels.Date(last.Date)}"));
        if (o.FirstWeight is { WeightKg: { } first } initial && o.WeightChangeKg is { } change)
        {
            lines.Add(new("Peso inicial", $"{Labels.Weight(first, unit)} em {Labels.Date(initial.Date)}"));
            lines.Add(new("Variação total", Labels.SignedWeight(change, unit)));
        }
        if (o.LatestBodyFat is { BodyFatPercent: { } fat } fatEntry)
            lines.Add(new("Gordura corporal", $"{Labels.Percent(fat)} em {Labels.Date(fatEntry.Date)}"));
        if (o.BodyEntries > 0)
            lines.Add(new("Registros de peso", Labels.Integer(o.BodyEntries)));
        if (o.MeasurementDays > 0)
            lines.Add(new("Dias com medidas", Labels.Integer(o.MeasurementDays)));
        if (o.ProgressPhotos > 0)
            lines.Add(new("Fotos de evolução", Labels.Integer(o.ProgressPhotos)));
        return lines;
    }

    /// <summary>
    /// O que a exclusão do perfil apaga, para a confirmação. <paramref name="device"/> é a palavra do app
    /// ("aparelho" ou "computador").
    /// </summary>
    public static string DeleteSummary(ProfileDataCounts counts, string device)
    {
        var parts = new List<string>
        {
            Labels.Count(counts.Programs, "programa", "programas"),
            Labels.Count(counts.Sessions, "treino", "treinos"),
            Labels.Count(counts.CustomExercises, "exercício personalizado", "exercícios personalizados"),
            Labels.Count(counts.BodyMeasurements, "registro de peso", "registros de peso")
        };
        if (counts.MeasurementDays > 0) parts.Add(Labels.Count(counts.MeasurementDays, "dia de medidas", "dias de medidas"));
        if (counts.ProgressPhotos > 0) parts.Add(Labels.Count(counts.ProgressPhotos, "foto de evolução", "fotos de evolução"));
        if (counts.ActivityDays > 0) parts.Add(Labels.Count(counts.ActivityDays, "dia de atividade", "dias de atividade"));
        if (counts.ActivitySessions > 0) parts.Add(Labels.Count(counts.ActivitySessions, "atividade física", "atividades físicas"));
        if (counts.FoodDays > 0) parts.Add(Labels.Count(counts.FoodDays, "dia de alimentação", "dias de alimentação"));
        if (counts.CustomFoods > 0) parts.Add(Labels.Count(counts.CustomFoods, "alimento personalizado", "alimentos personalizados"));
        if (counts.WaterDays > 0) parts.Add(Labels.Count(counts.WaterDays, "dia de hidratação", "dias de hidratação"));
        var list = string.Join(", ", parts[..^1]) + " e " + parts[^1];
        return $"Serão apagados para sempre {list}, além de recordes, fotos e preferências deste perfil. " +
               $"Nenhuma cópia fica guardada no {device}.";
    }

    public static IReadOnlyList<SummaryLine> Training(ProfileOverview o)
    {
        var lines = new List<SummaryLine> { new("Treinos concluídos", Labels.Integer(o.CompletedSessions)) };
        if (o.FirstSessionDate is { } firstDay && o.LastSessionDate is { } lastDay)
        {
            lines.Add(new("Primeiro treino", Labels.Date(firstDay)));
            lines.Add(new("Último treino", Labels.Date(lastDay)));
            lines.Add(new("Tempo total de treino", Labels.LongDuration(o.TotalDurationSeconds)));
            if (o.TotalVolumeKg > 0) lines.Add(new("Volume total", Labels.Volume(o.TotalVolumeKg, o.WeightUnit)));
        }
        lines.Add(new("Programa ativo", o.ActiveProgramName ?? "Nenhum"));
        lines.Add(new("Programas", Labels.Integer(o.Programs)));
        lines.Add(new("Exercícios personalizados", Labels.Integer(o.CustomExercises)));
        return lines;
    }
}
