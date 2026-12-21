using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Quais métricas se aplicam a cada tipo de exercício (evita exibir métricas incompatíveis).</summary>
public static class ExerciseMetrics
{
    public static bool UsesWeight(ExerciseType t) =>
        t is ExerciseType.WeightReps or ExerciseType.WeightedBodyweight or ExerciseType.AssistedBodyweight;

    public static bool UsesReps(ExerciseType t) =>
        t is ExerciseType.WeightReps or ExerciseType.Bodyweight or ExerciseType.WeightedBodyweight or ExerciseType.AssistedBodyweight;

    public static bool UsesDuration(ExerciseType t) => t is ExerciseType.Duration or ExerciseType.Cardio;

    public static bool UsesDistance(ExerciseType t) => t is ExerciseType.Cardio;

    /// <summary>Volume (carga × repetições) só faz sentido com carga externa.</summary>
    public static bool HasVolume(ExerciseType t) => t is ExerciseType.WeightReps or ExerciseType.WeightedBodyweight;

    public static bool HasOneRepMax(ExerciseType t) => t is ExerciseType.WeightReps;

    /// <summary>Assistência: quanto menor a carga, melhor o desempenho.</summary>
    public static bool LowerWeightIsBetter(ExerciseType t) => t is ExerciseType.AssistedBodyweight;

    public static IReadOnlyList<RecordType> RecordTypesFor(ExerciseType t) => t switch
    {
        ExerciseType.WeightReps => [RecordType.MaxWeight, RecordType.MaxEstimatedOneRepMax, RecordType.MaxSessionVolume, RecordType.MaxRepsAtWeight],
        ExerciseType.WeightedBodyweight => [RecordType.MaxWeight, RecordType.MaxSessionVolume, RecordType.MaxRepsAtWeight],
        ExerciseType.Bodyweight or ExerciseType.AssistedBodyweight => [RecordType.MaxReps],
        ExerciseType.Duration => [RecordType.MaxDuration],
        ExerciseType.Cardio => [RecordType.MaxDuration, RecordType.MaxDistance],
        _ => []
    };
}

public static class VolumeCalculator
{
    /// <summary>
    /// Volume de uma série: carga × repetições, somente para séries concluídas de exercícios com carga externa.
    /// Peso corporal: considera apenas a carga adicional. Unilateral: carga e repetições por lado, contabilizando os dois lados (×2).
    /// </summary>
    public static decimal SetVolume(ExerciseType type, bool unilateral, bool completed, decimal? weightKg, int? reps)
    {
        if (!completed || !ExerciseMetrics.HasVolume(type)) return 0;
        if (weightKg is not { } w || w <= 0 || reps is not { } r || r <= 0) return 0;
        var volume = w * r;
        return unilateral ? volume * 2 : volume;
    }

    public static decimal SetVolume(ExerciseType type, bool unilateral, WorkoutSessionSet set) =>
        SetVolume(type, unilateral, set.IsCompleted, set.WeightKg, set.Reps);
}

/// <summary>
/// Esforço de uma série em repetições em reserva (RIR). Usa o RIR registrado; sem ele, deduz do RPE (RIR = 10 − RPE,
/// a escala de RPE baseada em repetições em reserva); uma série marcada como "até a falha" vale RIR 0. Sem nada disso, é desconhecido.
/// </summary>
public static class EffortCalculator
{
    public static decimal? RepsInReserve(SetType type, decimal? rpe, int? rir) =>
        rir is { } r ? Math.Max(0, r)
        : rpe is { } p ? Math.Max(0, 10 - p)
        : type == SetType.Failure ? 0
        : null;
}

public static class OneRepMaxCalculator
{
    /// <summary>Acima disso a estimativa perde confiabilidade e não é calculada.</summary>
    public const int MaxRepsForEstimate = 12;

    /// <summary>Fórmula de Epley: 1RM = carga × (1 + repetições / 30).</summary>
    public static decimal? Estimate(decimal? weightKg, int? reps)
    {
        if (weightKg is not { } w || w <= 0 || reps is not { } r || r <= 0 || r > MaxRepsForEstimate) return null;
        if (r == 1) return w;
        return Math.Round(w * (1 + r / 30m), 2);
    }
}

public static class UnitConverter
{
    public const decimal KgPerLb = 0.45359237m;

    public static decimal ToDisplay(decimal kg, WeightUnit unit) =>
        unit == WeightUnit.Lb ? Math.Round(kg / KgPerLb, 1) : Math.Round(kg, 2);

    public static decimal ToKg(decimal value, WeightUnit unit) =>
        unit == WeightUnit.Lb ? Math.Round(value * KgPerLb, 4) : value;

    public static string Symbol(WeightUnit unit) => unit == WeightUnit.Lb ? "lb" : "kg";
}
