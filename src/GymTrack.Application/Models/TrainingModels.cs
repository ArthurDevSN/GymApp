using GymTrack.Domain.Analytics;

namespace GymTrack.Application.Models;

/// <summary>Ficha do programa ativo com a recuperação estimada dos grupos que ela trabalha.</summary>
public sealed record WorkoutSuggestion(Guid TemplateId, string Name, WorkoutReadiness Readiness, bool IsNextInRotation);

/// <summary>Tela "Recuperação muscular": estimativa por grupo e sugestões derivadas dela. Nada é gravado.</summary>
public sealed record MuscleRecoveryOverview(
    MuscleRecoveryReport Report,
    IReadOnlyList<MuscleRecovery> RecentlyTrained,
    IReadOnlyList<MuscleRecovery> MostRecovered,
    IReadOnlyList<WorkoutSuggestion> Workouts,
    string? ProgramName,
    bool HasHistory);

/// <summary>Tendência de um exercício treinado nas últimas 8 semanas.</summary>
public sealed record ExerciseTrend(Guid ExerciseId, string Name, PlateauAnalysis Analysis);

/// <summary>Análise do treinamento: sugestão de deload e tendência dos exercícios recentes.</summary>
public sealed record TrainingAnalysis(DeloadAssessment Deload, IReadOnlyList<ExerciseTrend> Exercises);
