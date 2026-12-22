using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Sessão de treino efetivamente realizada. Guarda um snapshot independente da ficha
/// (nomes, ordem, séries planejadas, imagem), de modo que alterações futuras não afetam o histórico.
/// </summary>
public sealed class WorkoutSession : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid? ProgramId { get; set; }
    public Guid? TemplateId { get; set; }
    public Guid? TemplateVersionId { get; set; }
    public Guid? TemplateLineageId { get; set; }

    // Snapshot
    public string? ProgramName { get; set; }
    public string Name { get; set; } = "";
    public int? TemplateVersionNumber { get; set; }

    public DateOnly SessionDate { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime? PausedAt { get; set; }
    public int PausedSeconds { get; set; }
    public int? DurationSeconds { get; set; }
    public SessionStatus Status { get; set; } = SessionStatus.InProgress;
    public string? Notes { get; set; }
    public decimal TotalVolumeKg { get; set; }
    public int TotalSets { get; set; }
    public int TotalReps { get; set; }
    public bool IsSample { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<WorkoutSessionExercise> Exercises { get; set; } = [];

    public bool IsActive => Status is SessionStatus.InProgress or SessionStatus.Paused;

    public IEnumerable<WorkoutSessionExercise> OrderedExercises => Exercises.OrderBy(e => e.SortOrder);

    public TimeSpan GetElapsed(DateTime utcNow)
    {
        var end = EndedAt ?? PausedAt ?? utcNow;
        var elapsed = end - StartedAt - TimeSpan.FromSeconds(PausedSeconds);
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    public void Pause(DateTime utcNow)
    {
        EnsureActive();
        if (Status == SessionStatus.Paused) return;
        Status = SessionStatus.Paused;
        PausedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public void Resume(DateTime utcNow)
    {
        EnsureActive();
        if (Status != SessionStatus.Paused) return;
        if (PausedAt is { } pausedAt && utcNow > pausedAt)
            PausedSeconds += (int)Math.Round((utcNow - pausedAt).TotalSeconds);
        PausedAt = null;
        Status = SessionStatus.InProgress;
        UpdatedAt = utcNow;
    }

    public void Complete(DateTime endedAtUtc)
    {
        EnsureActive();
        if (Status == SessionStatus.Paused && PausedAt is { } pausedAt && endedAtUtc > pausedAt)
            PausedSeconds += (int)Math.Round((endedAtUtc - pausedAt).TotalSeconds);
        PausedAt = null;
        if (endedAtUtc < StartedAt) endedAtUtc = StartedAt;
        EndedAt = endedAtUtc;
        DurationSeconds = (int)Math.Round(GetElapsed(endedAtUtc).TotalSeconds);
        Status = SessionStatus.Completed;
        UpdatedAt = endedAtUtc;
        RecalculateTotals();
    }

    /// <summary>Recalcula volume, séries e repetições a partir das séries concluídas.</summary>
    public void RecalculateTotals()
    {
        decimal volume = 0;
        int sets = 0, reps = 0;
        foreach (var exercise in Exercises)
        {
            foreach (var set in exercise.Sets.Where(s => s.IsCompleted))
            {
                sets++;
                if (ExerciseMetrics.UsesReps(exercise.ExerciseType))
                    reps += set.Reps ?? 0;
                volume += VolumeCalculator.SetVolume(exercise.ExerciseType, exercise.IsUnilateral, set);
            }
        }
        TotalVolumeKg = volume;
        TotalSets = sets;
        TotalReps = reps;
    }

    private void EnsureActive()
    {
        if (!IsActive)
            throw new DomainException("Esta sessão já foi finalizada.");
    }
}

public sealed class WorkoutSessionExercise : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid SessionId { get; set; }
    public Guid ExerciseId { get; set; }
    public Guid? TemplateExerciseId { get; set; }
    public int SortOrder { get; set; }

    // Snapshot do exercício
    public string ExerciseName { get; set; } = "";
    public string? ExerciseNameEn { get; set; }
    public int MuscleGroupId { get; set; }
    public EquipmentType Equipment { get; set; }
    public ExerciseType ExerciseType { get; set; }
    public bool IsUnilateral { get; set; }
    public string? ImagePath { get; set; }

    // Snapshot do planejamento
    public int PlannedSets { get; set; }
    public int WarmupSets { get; set; }
    public int? RepsMin { get; set; }
    public int? RepsMax { get; set; }
    public int? PlannedDurationSeconds { get; set; }
    public decimal? SuggestedWeightKg { get; set; }
    public int RestSeconds { get; set; }
    public string? PlannedNotes { get; set; }

    public string? Notes { get; set; }

    /// <summary>Grupo (superset, bi-set…) do exercício nesta sessão; copiado da ficha ao iniciar. Nulo = solto.</summary>
    public int? GroupNumber { get; set; }

    /// <summary>
    /// Exercício planejado que este substituiu só nesta sessão (a ficha não muda). Sem chave estrangeira: com
    /// <see cref="ReplacedExerciseName"/>, é um registro do histórico, como o restante do snapshot.
    /// </summary>
    public Guid? ReplacedExerciseId { get; set; }

    /// <summary>Nome do exercício substituído no momento da troca.</summary>
    public string? ReplacedExerciseName { get; set; }

    public List<WorkoutSessionSet> Sets { get; set; } = [];

    public bool IsSubstitute => ReplacedExerciseId is not null;

    /// <summary>Carga planejada na ficha para este exercício; não vale para um substituto (era a carga do outro exercício).</summary>
    public decimal? PlannedWeightKg => IsSubstitute ? null : SuggestedWeightKg;

    public IEnumerable<WorkoutSessionSet> OrderedSets => Sets.OrderBy(s => s.SetNumber);

    public decimal Volume => Sets.Sum(s => VolumeCalculator.SetVolume(ExerciseType, IsUnilateral, s));
}

public sealed class WorkoutSessionSet : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid SessionExerciseId { get; set; }
    public int SetNumber { get; set; }
    public SetType SetType { get; set; } = SetType.Working;
    public int? TargetReps { get; set; }
    public decimal? TargetWeightKg { get; set; }
    public int? Reps { get; set; }
    public decimal? WeightKg { get; set; }
    public int? DurationSeconds { get; set; }
    public decimal? DistanceMeters { get; set; }
    public decimal? Rpe { get; set; }
    public int? Rir { get; set; }
    public bool IsCompleted { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Notes { get; set; }
}
