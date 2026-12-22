using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>Rótulo de um exercício num grupo: código (A1), letra e tipo do grupo e a posição.</summary>
public sealed record GroupLabel(string Code, string Letter, ExerciseGroupKind Kind, int Position, int Size)
{
    public bool IsFirst => Position == 1;
    public bool IsLast => Position == Size;
    public string KindName => GroupText.KindName(Kind);

    /// <summary>"Bi-set A".</summary>
    public string Title => $"{KindName} {Letter}";
}

/// <summary>Textos dos grupos de exercícios (superset, bi-set, tri-set, série gigante, circuito).</summary>
public static class GroupText
{
    public const string Explanation =
        "Exercícios agrupados são feitos em sequência: uma série de cada, sem descanso entre eles, e o descanso só no fim " +
        "da rodada. O tipo do grupo vem da quantidade de exercícios e dos grupos musculares.";

    public static string KindName(ExerciseGroupKind kind) => kind switch
    {
        ExerciseGroupKind.BiSet => "Bi-set",
        ExerciseGroupKind.Superset => "Superset",
        ExerciseGroupKind.TriSet => "Tri-set",
        ExerciseGroupKind.GiantSet => "Série gigante",
        _ => "Circuito"
    };

    /// <summary>Rótulo de cada exercício da lista ordenada (nulo para os soltos).</summary>
    public static GroupLabel?[] Describe(IReadOnlyList<int?> groups, IReadOnlyList<int> primaryMuscleGroupIds)
    {
        var result = new GroupLabel?[groups.Count];
        foreach (var block in ExerciseGrouping.Blocks(groups).Where(b => b.IsGroup))
        {
            var kind = ExerciseGrouping.Kind(Enumerable.Range(block.Start, block.Count).Select(i => primaryMuscleGroupIds[i]).ToList());
            for (var i = block.Start; i < block.Start + block.Count; i++)
                result[i] = new GroupLabel(ExerciseGrouping.Code(block, i), block.Letter!, kind, i - block.Start + 1, block.Count);
        }
        return result;
    }

    /// <summary>"A1 (Bi-set)", para o CSV e o histórico.</summary>
    public static string Full(GroupLabel label) => $"{label.Code} ({label.KindName})";

    /// <summary>Aviso entre os exercícios do grupo: "Sem descanso: siga para A2".</summary>
    public static string NoRest(string nextCode) => $"Sem descanso: siga para {nextCode}";

    public static string RoundRest(int seconds) => $"Descanso da rodada: {Labels.Duration(seconds)}";
}

/// <summary>Textos da substituição de exercício durante o treino.</summary>
public static class SubstitutionText
{
    public const string Explanation =
        "A troca vale só para este treino: a ficha não muda. O histórico guarda o exercício que você fez e qual ele substituiu.";

    /// <summary>"No lugar de Supino reto".</summary>
    public static string InPlaceOf(string originalName) => $"No lugar de {originalName}";

    /// <summary>Motivos da sugestão em uma linha ("Mesmo equipamento · mesmo tipo · usado 2 vezes no lugar deste").</summary>
    public static string Reasons(SubstituteReasons reasons, int timesUsedForTarget)
    {
        var parts = new List<string> { "Mesmo grupo muscular" };
        if (reasons.HasFlag(SubstituteReasons.SharedSecondaryMuscles)) parts.Add("músculos secundários em comum");
        if (reasons.HasFlag(SubstituteReasons.SameEquipment)) parts.Add("mesmo equipamento");
        if (reasons.HasFlag(SubstituteReasons.SameType)) parts.Add("mesmo tipo de registro");
        if (reasons.HasFlag(SubstituteReasons.SameSide)) parts.Add("mesma lateralidade");
        if (reasons.HasFlag(SubstituteReasons.Favorite)) parts.Add("favorito");
        if (reasons.HasFlag(SubstituteReasons.UsedForTargetBefore))
            parts.Add($"usado {Labels.Count(timesUsedForTarget, "vez", "vezes")} no lugar deste");
        else if (reasons.HasFlag(SubstituteReasons.PerformedBefore)) parts.Add("já feito por você");
        return string.Join(" · ", parts);
    }

    public static string Confirm(string current, string replacement) =>
        $"Trocar {current} por {replacement} só neste treino? A ficha não é alterada.";

    /// <summary>Troca com séries já feitas: "As 2 séries concluídas ficam no exercício atual; a série que falta passa para o novo exercício."</summary>
    public static string PartialNote(int completed, int pending)
    {
        var done = completed == 1 ? "A série concluída fica" : $"As {completed} séries concluídas ficam";
        var left = pending == 1 ? "a série que falta passa" : $"as {pending} séries que faltam passam";
        return $"{done} no exercício atual; {left} para o novo exercício.";
    }

    /// <summary>Todas as séries do exercício já foram feitas: não há o que trocar.</summary>
    public static string AllDone(string current) =>
        $"Todas as séries de {current} já foram concluídas. Para fazer outro exercício, adicione-o ao treino.";
}

/// <summary>Textos das calculadoras de aquecimento e de anilhas.</summary>
public static class LoadingText
{
    public const string PlateLimit =
        "A calculadora considera quantas anilhas de cada peso forem necessárias. Confira se há pares suficientes na academia.";

    public const string WarmupExplanation =
        "Cada etapa usa um percentual da carga de trabalho, arredondado para uma carga que dá para montar. Etapas que " +
        "repetiriam a carga anterior ou chegariam à carga de trabalho ficam de fora.";

    public static string PerSide(decimal perSide, WeightUnit unit) => $"{Labels.Number(perSide)} {UnitConverter.Symbol(unit)} de cada lado";

    public static string Plates(IReadOnlyList<decimal> plates, WeightUnit unit) => plates.Count == 0
        ? "Só a barra"
        : string.Join(" + ", plates.GroupBy(p => p).Select(g => g.Count() == 1 ? Labels.Number(g.Key) : $"{g.Count()} × {Labels.Number(g.Key)}"))
          + $" {UnitConverter.Symbol(unit)}";

    public static string Amount(decimal value, WeightUnit unit) => $"{Labels.Number(value)} {UnitConverter.Symbol(unit)}";

    public static string Rest(int? seconds) => seconds is { } s
        ? $"Descanso entre as séries de aquecimento: {Labels.Duration(s)}"
        : "Descanso entre as séries de aquecimento: o mesmo do exercício";
}

/// <summary>Textos da periodização (ciclos de treinamento).</summary>
public static class CycleText
{
    public const string Explanation =
        "Um ciclo organiza o treino em fases seguidas, cada uma com algumas semanas. Associar um programa a uma fase não o " +
        "ativa sozinho: quando a fase começar, ative o programa se quiser.";

    public static string PhaseName(CyclePhaseKind kind) => kind switch
    {
        CyclePhaseKind.Adaptation => "Adaptação",
        CyclePhaseKind.Hypertrophy => "Hipertrofia",
        CyclePhaseKind.Strength => "Força",
        CyclePhaseKind.Intensification => "Intensificação",
        CyclePhaseKind.Recovery => "Recuperação",
        _ => "Deload"
    };

    /// <summary>Descrição curta e informativa de cada fase (orientação geral, não uma prescrição).</summary>
    public static string PhaseDescription(CyclePhaseKind kind) => kind switch
    {
        CyclePhaseKind.Adaptation => "Cargas moderadas para aprender ou retomar os movimentos.",
        CyclePhaseKind.Hypertrophy => "Volume moderado a alto, em geral de 6 a 12 repetições.",
        CyclePhaseKind.Strength => "Cargas altas e menos repetições, com descansos mais longos.",
        CyclePhaseKind.Intensification => "Intensidade maior e volume menor, perto das cargas máximas.",
        CyclePhaseKind.Recovery => "Treinos mais leves entre blocos mais intensos.",
        _ => "Redução planejada de volume ou carga, em geral por uma semana."
    };

    public static string Status(CycleStatus status) => status switch
    {
        CycleStatus.Planned => "Planejado",
        CycleStatus.Active => "Em andamento",
        CycleStatus.Completed => "Concluído",
        _ => "Encerrado antes do fim"
    };

    public static string Weeks(int weeks) => Labels.Count(weeks, "semana", "semanas");

    public static string Period(DateOnly start, DateOnly end) => $"{Labels.Date(start)} a {Labels.Date(end)}";

    /// <summary>"Semana 3 de 12 · Hipertrofia (semana 1 de 4)".</summary>
    public static string Position(CyclePosition position) =>
        $"Semana {position.Week} de {position.TotalWeeks} · {PhaseName(position.Kind)} (semana {position.WeekInPhase} de {position.PhaseWeeks})";

    public static string Summary(CycleSummary cycle) => cycle.Status switch
    {
        CycleStatus.Active when cycle.Today is { } today => Position(today),
        CycleStatus.Planned => $"Começa em {Labels.Date(cycle.StartDate)} · {Weeks(cycle.TotalWeeks)}",
        CycleStatus.EndedEarly => $"Encerrado em {Labels.Date(cycle.EffectiveEnd)} · planejado até {Labels.Date(cycle.PlannedEnd)}",
        _ => $"Concluído em {Labels.Date(cycle.EffectiveEnd)} · {Weeks(cycle.TotalWeeks)}"
    };

    public static string Workouts(int count) => count == 0 ? "Nenhum treino" : Labels.Count(count, "treino", "treinos");
}
