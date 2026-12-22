using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Série executada (entrada para cálculos de sugestão e recordes). RPE e RIR são opcionais.</summary>
public sealed record PerformedSet(
    SetType SetType,
    decimal? WeightKg,
    int? Reps,
    int? DurationSeconds = null,
    decimal? DistanceMeters = null,
    bool IsCompleted = true,
    decimal? Rpe = null,
    int? Rir = null)
{
    public decimal? RepsInReserve => EffortCalculator.RepsInReserve(SetType, Rpe, Rir);
}

/// <summary>
/// Sugestão de carga. <see cref="Note"/> traz um aviso informativo da tendência das últimas semanas (platô ou queda);
/// <see cref="IsDecrease"/> marca a sugestão de reduzir a carga (ou aumentar a assistência).
/// </summary>
public sealed record LoadSuggestion(decimal? WeightKg, int? TargetReps, bool IsIncrease, string Reason, string? Note = null, bool IsDecrease = false);

/// <summary>Entrada da dupla progressão: sessões anteriores do exercício (a mais recente primeiro) e a tendência dele.</summary>
public sealed record ProgressionInput(
    ExerciseType Type,
    int? RepsMin,
    int? RepsMax,
    decimal? PlannedWeightKg,
    IReadOnlyList<IReadOnlyList<PerformedSet>> RecentSessions,
    decimal IncrementKg,
    Analytics.TrendStatus Trend = Analytics.TrendStatus.InsufficientData);

/// <summary>
/// Sugestão de carga por dupla progressão (faixa de repetições). Regras, na ordem:
/// 1. Todas as séries de trabalho da última sessão no topo da faixa: aumenta um incremento (no assistido, reduz a assistência).
/// 2. Todas abaixo do mínimo da faixa na última sessão e na anterior, com a mesma carga ou mais: reduz um incremento
///    (no assistido, aumenta a assistência) para voltar à faixa. Chegar a 0 kg só vale com peso corporal + carga adicional.
/// 3. Senão, mantém a carga da última sessão.
/// RPE/RIR registrados só mudam o texto (folga no topo da faixa; séries longe da falha). A tendência do exercício
/// (platô ou queda, de <see cref="Analytics.PlateauDetectionCalculator"/>) vira um aviso, sem mudar a carga.
/// Sem RPE/RIR, sem sessão anterior e sem tendência, o resultado é o mesmo da regra original (só a última sessão).
/// </summary>
public static class LoadSuggestionCalculator
{
    /// <summary>RIR a partir do qual uma série é considerada "com folga".</summary>
    public const decimal ComfortableRepsInReserve = 2m;
    /// <summary>RIR a partir do qual as séries estão "longe da falha".</summary>
    public const decimal FarFromFailureRepsInReserve = 3m;

    public static LoadSuggestion Suggest(
        ExerciseType type,
        int? repsMin,
        int? repsMax,
        decimal? plannedWeightKg,
        IReadOnlyList<PerformedSet> lastSets,
        decimal incrementKg) =>
        Suggest(new ProgressionInput(type, repsMin, repsMax, plannedWeightKg, [lastSets], incrementKg));

    public static LoadSuggestion Suggest(ProgressionInput input)
    {
        var type = input.Type;
        var repsMin = input.RepsMin;
        var target = input.RepsMax ?? repsMin;
        if (!ExerciseMetrics.UsesWeight(type))
            return new LoadSuggestion(null, target, false, "Exercício sem carga externa.");

        var working = Working(input.RecentSessions.Count > 0 ? input.RecentSessions[0] : []);
        if (working.Count == 0)
            return new LoadSuggestion(input.PlannedWeightKg, target, false,
                input.PlannedWeightKg is null ? "Sem histórico: escolha uma carga confortável." : "Carga planejada na ficha.");

        var lowerIsBetter = ExerciseMetrics.LowerWeightIsBetter(type);
        var reference = Reference(working, lowerIsBetter);
        var note = TrendNote(input.Trend);

        if (target is { } top && working.All(s => s.Reps >= top))
        {
            var next = lowerIsBetter ? Math.Max(0, reference - input.IncrementKg) : reference + input.IncrementKg;
            var slack = working[^1].RepsInReserve is { } rir && rir >= ComfortableRepsInReserve ? $" com folga (RIR {FormatRir(rir)})" : "";
            var reason = lowerIsBetter
                ? $"Todas as séries atingiram o topo da faixa{slack}: reduza a assistência."
                : $"Todas as séries atingiram o topo da faixa{slack}: aumente a carga.";
            return new LoadSuggestion(next, repsMin ?? top, true, reason, note);
        }

        if (repsMin is { } bottom && working.All(s => s.Reps < bottom) && input.RecentSessions.Count > 1)
        {
            var previous = Working(input.RecentSessions[1]);
            var sameOrHarder = previous.Count > 0 && (lowerIsBetter ? Reference(previous, true) <= reference : Reference(previous, false) >= reference);
            var next = lowerIsBetter ? reference + input.IncrementKg : Math.Max(0, reference - input.IncrementKg);
            // Sem carga (0 kg) só faz sentido com peso corporal + carga adicional; nos demais, mantém a carga.
            var reachable = next != reference && (next > 0 || lowerIsBetter || type == ExerciseType.WeightedBodyweight);
            if (sameOrHarder && reachable && previous.All(s => s.Reps < bottom))
            {
                var reason = lowerIsBetter
                    ? "As repetições ficaram abaixo da faixa nas duas últimas sessões: aumente a assistência para voltar à faixa."
                    : "As repetições ficaram abaixo da faixa nas duas últimas sessões: reduza a carga para voltar à faixa.";
                return new LoadSuggestion(next, bottom, false, reason, note, IsDecrease: true);
            }
        }

        var effort = working.Select(s => s.RepsInReserve).ToList();
        var keep = effort.All(v => v is { } rir && rir >= FarFromFailureRepsInReserve)
            ? $"As séries ficaram longe da falha (RIR {FarFromFailureRepsInReserve:0} ou mais): tente mais repetições com a mesma carga."
            : target is null ? "Mantenha a carga do último treino." : $"Mantenha a carga até completar {target} repetições em todas as séries.";
        return new LoadSuggestion(reference, target, false, keep, note);
    }

    private static List<PerformedSet> Working(IReadOnlyList<PerformedSet> sets) =>
        sets.Where(s => s.IsCompleted && s.SetType != SetType.Warmup && s.WeightKg is not null && s.Reps is > 0).ToList();

    private static decimal Reference(IReadOnlyList<PerformedSet> working, bool lowerIsBetter) =>
        lowerIsBetter ? working.Min(s => s.WeightKg!.Value) : working.Max(s => s.WeightKg!.Value);

    private static string? TrendNote(Analytics.TrendStatus trend) => trend switch
    {
        Analytics.TrendStatus.Plateau => "Possível estagnação nas últimas semanas: veja a análise na evolução do exercício.",
        Analytics.TrendStatus.Declining => "Desempenho em queda nas últimas semanas: confira a recuperação muscular.",
        _ => null
    };

    private static string FormatRir(decimal rir) => rir == Math.Truncate(rir) ? rir.ToString("0") : rir.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
}

/// <summary>
/// Especificação de um exercício planejado (entrada do editor de fichas). <paramref name="GroupNumber"/>: grupo
/// (superset, bi-set…) com os vizinhos de mesmo número; nulo = solto.
/// </summary>
public sealed record PlannedExerciseSpec(
    Guid ExerciseId,
    int PlannedSets,
    int WarmupSets,
    int? RepsMin,
    int? RepsMax,
    int? DurationSeconds,
    decimal? SuggestedWeightKg,
    int RestSeconds,
    string? Notes,
    int? GroupNumber = null);

public enum VersioningDecision
{
    NoChanges,
    UpdateInPlace,
    CreateNewVersion
}

/// <summary>
/// Regras de versionamento de fichas: alterações estruturais em uma versão já utilizada por alguma sessão
/// geram uma nova versão; versões nunca utilizadas podem ser editadas no lugar. Os grupos (superset, bi-set…)
/// fazem parte da estrutura e são comparados já normalizados.
/// </summary>
public static class TemplateVersioningPolicy
{
    public static bool HasStructuralChanges(IReadOnlyList<WorkoutTemplateExercise> current, IReadOnlyList<PlannedExerciseSpec> proposed)
    {
        var ordered = current.OrderBy(e => e.SortOrder).ToList();
        if (ordered.Count != proposed.Count) return true;
        var currentGroups = ExerciseGrouping.Normalize(ordered.Select(e => e.GroupNumber).ToList());
        var proposedGroups = ExerciseGrouping.Normalize(proposed.Select(p => p.GroupNumber).ToList());
        for (var i = 0; i < ordered.Count; i++)
        {
            var c = ordered[i];
            var p = proposed[i];
            if (currentGroups[i] != proposedGroups[i]) return true;
            if (c.ExerciseId != p.ExerciseId
                || c.PlannedSets != p.PlannedSets
                || c.WarmupSets != p.WarmupSets
                || c.RepsMin != p.RepsMin
                || c.RepsMax != p.RepsMax
                || c.DurationSeconds != p.DurationSeconds
                || c.SuggestedWeightKg != p.SuggestedWeightKg
                || c.RestSeconds != p.RestSeconds
                || !string.Equals(Normalize(c.Notes), Normalize(p.Notes), StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static VersioningDecision Decide(bool hasChanges, bool currentVersionUsed) =>
        !hasChanges ? VersioningDecision.NoChanges
        : currentVersionUsed ? VersioningDecision.CreateNewVersion
        : VersioningDecision.UpdateInPlace;

    private static string? Normalize(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Sugere a próxima ficha: primeiro as agendadas para hoje (ainda não feitas); senão, a seguinte à última realizada (rodízio).</summary>
public static class NextTemplateSuggester
{
    public static Guid? Suggest(
        IReadOnlyList<(Guid Id, WeekDays Days)> orderedTemplates,
        Guid? lastPerformedTemplateId,
        IReadOnlyCollection<Guid> performedToday,
        DayOfWeek today)
    {
        if (orderedTemplates.Count == 0) return null;

        var scheduled = orderedTemplates.Where(t => t.Days.Includes(today) && !performedToday.Contains(t.Id)).ToList();
        if (scheduled.Count > 0) return scheduled[0].Id;

        var index = lastPerformedTemplateId is { } last ? orderedTemplates.ToList().FindIndex(t => t.Id == last) : -1;
        return index < 0 ? orderedTemplates[0].Id : orderedTemplates[(index + 1) % orderedTemplates.Count].Id;
    }
}

/// <summary>Compara o desempenho de duas séries do mesmo exercício (positivo = a segunda é melhor).</summary>
public static class PerformanceComparer
{
    public static int Compare(ExerciseType type, PerformedSet older, PerformedSet newer)
    {
        if (ExerciseMetrics.UsesDuration(type))
        {
            var byDuration = (newer.DurationSeconds ?? 0).CompareTo(older.DurationSeconds ?? 0);
            if (byDuration != 0 || !ExerciseMetrics.UsesDistance(type)) return Math.Sign(byDuration);
            return Math.Sign((newer.DistanceMeters ?? 0).CompareTo(older.DistanceMeters ?? 0));
        }

        if (ExerciseMetrics.HasOneRepMax(type)
            && OneRepMaxCalculator.Estimate(older.WeightKg, older.Reps) is { } a
            && OneRepMaxCalculator.Estimate(newer.WeightKg, newer.Reps) is { } b)
        {
            return Math.Abs(b - a) < 0.01m ? 0 : Math.Sign(b - a);
        }

        if (ExerciseMetrics.UsesWeight(type))
        {
            var byWeight = (newer.WeightKg ?? 0).CompareTo(older.WeightKg ?? 0);
            if (ExerciseMetrics.LowerWeightIsBetter(type)) byWeight = -byWeight;
            if (byWeight != 0) return Math.Sign(byWeight);
        }

        return Math.Sign((newer.Reps ?? 0).CompareTo(older.Reps ?? 0));
    }
}
