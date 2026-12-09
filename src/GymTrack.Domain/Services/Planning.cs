using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Série executada (entrada para cálculos de sugestão e recordes).</summary>
public sealed record PerformedSet(SetType SetType, decimal? WeightKg, int? Reps, int? DurationSeconds = null, decimal? DistanceMeters = null, bool IsCompleted = true);

public sealed record LoadSuggestion(decimal? WeightKg, int? TargetReps, bool IsIncrease, string Reason);

/// <summary>Sugestão de carga por dupla progressão (faixa de repetições).</summary>
public static class LoadSuggestionCalculator
{
    public static LoadSuggestion Suggest(
        ExerciseType type,
        int? repsMin,
        int? repsMax,
        decimal? plannedWeightKg,
        IReadOnlyList<PerformedSet> lastSets,
        decimal incrementKg)
    {
        var target = repsMax ?? repsMin;
        if (!ExerciseMetrics.UsesWeight(type))
            return new LoadSuggestion(null, target, false, "Exercício sem carga externa.");

        var working = lastSets
            .Where(s => s.IsCompleted && s.SetType != SetType.Warmup && s.WeightKg is not null && s.Reps is > 0)
            .ToList();

        if (working.Count == 0)
            return new LoadSuggestion(plannedWeightKg, target, false,
                plannedWeightKg is null ? "Sem histórico: escolha uma carga confortável." : "Carga planejada na ficha.");

        var lowerIsBetter = ExerciseMetrics.LowerWeightIsBetter(type);
        var reference = lowerIsBetter ? working.Min(s => s.WeightKg!.Value) : working.Max(s => s.WeightKg!.Value);

        if (target is { } top && working.All(s => s.Reps >= top))
        {
            var next = lowerIsBetter ? Math.Max(0, reference - incrementKg) : reference + incrementKg;
            var reason = lowerIsBetter
                ? "Todas as séries atingiram o topo da faixa: reduza a assistência."
                : "Todas as séries atingiram o topo da faixa: aumente a carga.";
            return new LoadSuggestion(next, repsMin ?? top, true, reason);
        }

        return new LoadSuggestion(reference, target, false,
            target is null ? "Mantenha a carga do último treino." : $"Mantenha a carga até completar {target} repetições em todas as séries.");
    }
}

/// <summary>Especificação de um exercício planejado (entrada do editor de fichas).</summary>
public sealed record PlannedExerciseSpec(
    Guid ExerciseId,
    int PlannedSets,
    int WarmupSets,
    int? RepsMin,
    int? RepsMax,
    int? DurationSeconds,
    decimal? SuggestedWeightKg,
    int RestSeconds,
    string? Notes);

public enum VersioningDecision
{
    NoChanges,
    UpdateInPlace,
    CreateNewVersion
}

/// <summary>
/// Regras de versionamento de fichas: alterações estruturais em uma versão já utilizada por alguma sessão
/// geram uma nova versão; versões nunca utilizadas podem ser editadas no lugar.
/// </summary>
public static class TemplateVersioningPolicy
{
    public static bool HasStructuralChanges(IReadOnlyList<WorkoutTemplateExercise> current, IReadOnlyList<PlannedExerciseSpec> proposed)
    {
        var ordered = current.OrderBy(e => e.SortOrder).ToList();
        if (ordered.Count != proposed.Count) return true;
        for (var i = 0; i < ordered.Count; i++)
        {
            var c = ordered[i];
            var p = proposed[i];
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
