using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Exercício a ser substituído (o planejado na ficha, mesmo quando já foi trocado uma vez nesta sessão).</summary>
public sealed record SubstituteTarget(
    Guid ExerciseId,
    int PrimaryMuscleGroupId,
    IReadOnlyCollection<int> SecondaryMuscleGroupIds,
    EquipmentType Equipment,
    ExerciseType Type,
    bool IsUnilateral);

/// <summary>
/// Exercício candidato, com o histórico do perfil: <paramref name="SessionsPerformed"/> (treinos finalizados em que
/// apareceu) e <paramref name="TimesUsedForTarget"/> (vezes em que já foi usado no lugar do exercício planejado).
/// </summary>
public sealed record SubstituteCandidate(
    Guid ExerciseId,
    string Name,
    int PrimaryMuscleGroupId,
    IReadOnlyCollection<int> SecondaryMuscleGroupIds,
    EquipmentType Equipment,
    ExerciseType Type,
    bool IsUnilateral,
    bool IsFavorite,
    int SessionsPerformed,
    int TimesUsedForTarget);

/// <summary>O que aproxima o candidato do exercício planejado (combinação de valores).</summary>
[Flags]
public enum SubstituteReasons
{
    None = 0,
    SameMuscle = 1,
    SharedSecondaryMuscles = 2,
    SameEquipment = 4,
    SameType = 8,
    SameSide = 16,
    Favorite = 32,
    PerformedBefore = 64,
    UsedForTargetBefore = 128
}

public sealed record SubstituteSuggestion(Guid ExerciseId, string Name, int Score, SubstituteReasons Reasons, int TimesUsedForTarget);

/// <summary>
/// Sugestões para substituir um exercício durante o treino. Só entram exercícios do mesmo grupo muscular principal
/// (a pessoa ainda pode escolher qualquer um na busca). Pontos: músculos secundários em comum (2 cada, até 3),
/// mesmo equipamento (4), mesmo tipo de registro (3; tipo diferente com repetições, 1; duração no lugar de
/// repetições ou o contrário, −5), mesma lateralidade (2), favorito (2), já feito pelo perfil (1; 5 treinos ou mais,
/// 2) e já usado no lugar deste exercício (4 + 1 por vez, até 8). Empate: mais usado no lugar dele, mais feito, nome.
/// Ficam de fora o próprio exercício e os excluídos (arquivados e os que já estão no treino).
/// </summary>
public static class SubstitutionRanker
{
    public const int MaxSuggestions = 10;

    public static IReadOnlyList<SubstituteSuggestion> Rank(
        SubstituteTarget target,
        IEnumerable<SubstituteCandidate> candidates,
        IReadOnlyCollection<Guid> excluded,
        int max = MaxSuggestions)
    {
        var secondary = target.SecondaryMuscleGroupIds.ToHashSet();
        return candidates
            .Where(c => c.ExerciseId != target.ExerciseId && !excluded.Contains(c.ExerciseId)
                        && c.PrimaryMuscleGroupId == target.PrimaryMuscleGroupId)
            .Select(c => Score(target, secondary, c))
            .OrderByDescending(s => s.Score)
            .ThenByDescending(s => s.TimesUsedForTarget)
            .ThenByDescending(s => s.Candidate.SessionsPerformed)
            .ThenBy(s => s.Candidate.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(Math.Max(0, max))
            .Select(s => new SubstituteSuggestion(s.Candidate.ExerciseId, s.Candidate.Name, s.Score, s.Reasons, s.TimesUsedForTarget))
            .ToList();
    }

    private static (SubstituteCandidate Candidate, int Score, SubstituteReasons Reasons, int TimesUsedForTarget) Score(
        SubstituteTarget target, HashSet<int> targetSecondary, SubstituteCandidate c)
    {
        var score = 0;
        var reasons = SubstituteReasons.SameMuscle;

        var shared = c.SecondaryMuscleGroupIds.Count(targetSecondary.Contains);
        if (shared > 0)
        {
            score += 2 * Math.Min(shared, 3);
            reasons |= SubstituteReasons.SharedSecondaryMuscles;
        }
        if (c.Equipment == target.Equipment)
        {
            score += 4;
            reasons |= SubstituteReasons.SameEquipment;
        }
        if (c.Type == target.Type)
        {
            score += 3;
            reasons |= SubstituteReasons.SameType;
        }
        else if (ExerciseMetrics.UsesDuration(c.Type) != ExerciseMetrics.UsesDuration(target.Type))
            score -= 5;
        else if (ExerciseMetrics.UsesReps(c.Type) && ExerciseMetrics.UsesReps(target.Type))
            score += 1;
        if (c.IsUnilateral == target.IsUnilateral)
        {
            score += 2;
            reasons |= SubstituteReasons.SameSide;
        }
        if (c.IsFavorite)
        {
            score += 2;
            reasons |= SubstituteReasons.Favorite;
        }
        if (c.SessionsPerformed > 0)
        {
            score += c.SessionsPerformed >= 5 ? 2 : 1;
            reasons |= SubstituteReasons.PerformedBefore;
        }
        if (c.TimesUsedForTarget > 0)
        {
            score += Math.Min(8, 4 + c.TimesUsedForTarget);
            reasons |= SubstituteReasons.UsedForTargetBefore;
        }
        return (c, score, reasons, c.TimesUsedForTarget);
    }
}
