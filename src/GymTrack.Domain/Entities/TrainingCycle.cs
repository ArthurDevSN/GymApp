using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Ciclo de treinamento (periodização): fases em sequência a partir da data de início, sem sobreposição. As datas de
/// cada fase são derivadas da soma das semanas (veja <see cref="Services.CyclePlanner"/>); só o encerramento antecipado
/// é gravado.
/// </summary>
public sealed class TrainingCycle : Entity, IProfileOwned
{
    public const int NameMaxLength = 100;
    public const int NotesMaxLength = 2000;

    public Guid ProfileId { get; set; }
    public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }

    /// <summary>Dia em que a pessoa encerrou o ciclo antes do fim planejado (nulo = segue o plano).</summary>
    public DateOnly? EndedOn { get; set; }

    public string? Notes { get; set; }
    public bool IsSample { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<TrainingCyclePhase> Phases { get; set; } = [];

    public IEnumerable<TrainingCyclePhase> OrderedPhases => Phases.OrderBy(p => p.SortOrder);

    public int TotalWeeks => Phases.Sum(p => p.Weeks);

    /// <summary>Último dia planejado (início + semanas das fases).</summary>
    public DateOnly PlannedEnd => StartDate.AddDays(Math.Max(1, TotalWeeks) * 7 - 1);

    /// <summary>Último dia do ciclo: o encerramento antecipado, se houver, ou o fim planejado.</summary>
    public DateOnly EffectiveEnd => EndedOn is { } ended && ended < PlannedEnd ? ended : PlannedEnd;
}

/// <summary>Fase de um ciclo: tipo, duração em semanas, programa associado (opcional) e observações.</summary>
public sealed class TrainingCyclePhase : Entity, IProfileOwned
{
    public const int NotesMaxLength = 500;
    public const int MaxWeeks = 26;

    public Guid ProfileId { get; set; }
    public Guid CycleId { get; set; }
    public int SortOrder { get; set; }
    public CyclePhaseKind Kind { get; set; } = CyclePhaseKind.Hypertrophy;
    public int Weeks { get; set; } = 4;

    /// <summary>Programa sugerido para a fase. Associar não ativa o programa: a pessoa ativa quando quiser.</summary>
    public Guid? ProgramId { get; set; }

    public string? Notes { get; set; }
}
