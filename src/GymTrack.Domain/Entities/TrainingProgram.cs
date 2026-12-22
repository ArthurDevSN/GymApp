using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>Programa de treinamento (ex.: "Hipertrofia — Dezembro de 2026").</summary>
public sealed class TrainingProgram : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public TrainingGoal Goal { get; set; } = TrainingGoal.Hypertrophy;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? Notes { get; set; }
    public ProgramStatus Status { get; set; } = ProgramStatus.Inactive;

    /// <summary>Marca dados de demonstração, removíveis em Configurações.</summary>
    public bool IsSample { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public List<WorkoutTemplate> Templates { get; set; } = [];

    public bool IsActive => Status == ProgramStatus.Active;
    public bool IsArchived => Status == ProgramStatus.Archived;

    public void Activate(DateTime utcNow)
    {
        if (IsArchived)
            throw new DomainException("Desarquive o programa antes de ativá-lo.");
        Status = ProgramStatus.Active;
        UpdatedAt = utcNow;
    }

    public void Deactivate(DateTime utcNow)
    {
        if (Status == ProgramStatus.Active)
            Status = ProgramStatus.Inactive;
        UpdatedAt = utcNow;
    }

    public void Archive(DateTime utcNow)
    {
        Status = ProgramStatus.Archived;
        ArchivedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public void Unarchive(DateTime utcNow)
    {
        if (IsArchived)
        {
            Status = ProgramStatus.Inactive;
            ArchivedAt = null;
        }
        UpdatedAt = utcNow;
    }
}

/// <summary>Ficha de treino (ex.: "Treino A — Peito e tríceps"). A estrutura fica nas versões.</summary>
public sealed class WorkoutTemplate : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid ProgramId { get; set; }
    public TrainingProgram? Program { get; set; }
    public string Name { get; set; } = "";
    public string? Notes { get; set; }
    public int SortOrder { get; set; }
    public WeekDays ScheduledDays { get; set; }

    /// <summary>Identifica a "mesma ficha" entre programas duplicados (para comparar sessões entre programas).</summary>
    public Guid LineageId { get; set; }

    /// <summary>Exclusão lógica da ficha (as sessões e versões continuam preservadas).</summary>
    public bool IsArchived { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<WorkoutTemplateVersion> Versions { get; set; } = [];

    public WorkoutTemplateVersion? CurrentVersion => Versions.Count == 0 ? null : Versions.MaxBy(v => v.VersionNumber);
}

/// <summary>Versão imutável (após utilizada) da estrutura de uma ficha.</summary>
public sealed class WorkoutTemplateVersion : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid TemplateId { get; set; }
    public WorkoutTemplate? Template { get; set; }
    public int VersionNumber { get; set; }
    public string? ChangeNote { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<WorkoutTemplateExercise> Exercises { get; set; } = [];

    public IEnumerable<WorkoutTemplateExercise> OrderedExercises => Exercises.OrderBy(e => e.SortOrder);

    /// <summary>
    /// Duração estimada: tempo médio por série + descanso + transição entre exercícios. Num grupo (superset, bi-set…)
    /// o descanso vem uma vez por rodada, e as rodadas são as do exercício do grupo com mais séries.
    /// </summary>
    public int EstimateDurationMinutes()
    {
        const int secondsPerRepSet = 45;
        const int transitionSeconds = 60;
        var ordered = OrderedExercises.ToList();
        var groups = Services.ExerciseGrouping.Normalize(ordered.Select(e => e.GroupNumber).ToList());
        double total = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            var sets = Math.Max(0, e.PlannedSets) + Math.Max(0, e.WarmupSets);
            var setSeconds = e.DurationSeconds is > 0 ? e.DurationSeconds.Value : secondsPerRepSet;
            total += sets * setSeconds + transitionSeconds;
            if (groups[i] is null) total += sets * Math.Max(0, e.RestSeconds);
        }
        foreach (var block in Services.ExerciseGrouping.Blocks(groups).Where(b => b.IsGroup))
        {
            var members = ordered.Skip(block.Start).Take(block.Count).ToList();
            var rounds = members.Max(m => Math.Max(0, m.PlannedSets) + Math.Max(0, m.WarmupSets));
            total += rounds * Math.Max(0, members[^1].RestSeconds);
        }
        return (int)Math.Ceiling(total / 60d);
    }
}

/// <summary>Exercício planejado dentro de uma versão de ficha.</summary>
public sealed class WorkoutTemplateExercise : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid TemplateVersionId { get; set; }
    public Guid ExerciseId { get; set; }
    public Exercise? Exercise { get; set; }
    public int SortOrder { get; set; }
    public int PlannedSets { get; set; } = 3;
    public int WarmupSets { get; set; }
    public int? RepsMin { get; set; }
    public int? RepsMax { get; set; }
    public int? DurationSeconds { get; set; }
    public decimal? SuggestedWeightKg { get; set; }
    public int RestSeconds { get; set; } = 90;
    public string? Notes { get; set; }

    /// <summary>
    /// Grupo (superset, bi-set…) do exercício: os exercícios vizinhos com o mesmo número são feitos em sequência.
    /// Nulo = exercício solto. Números normalizados por <see cref="Services.ExerciseGrouping"/>.
    /// </summary>
    public int? GroupNumber { get; set; }

    public int? TargetReps => RepsMax ?? RepsMin;
}
