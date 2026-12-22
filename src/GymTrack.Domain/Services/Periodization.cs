using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Services;

/// <summary>Situação de um ciclo numa data.</summary>
public enum CycleStatus
{
    /// <summary>Começa depois da data.</summary>
    Planned = 1,

    /// <summary>A data está dentro do ciclo.</summary>
    Active = 2,

    /// <summary>O plano chegou ao fim.</summary>
    Completed = 3,

    /// <summary>A pessoa encerrou o ciclo antes do fim planejado.</summary>
    EndedEarly = 4
}

/// <summary>Fase com as datas calculadas.</summary>
public sealed record PhaseWindow(int Index, CyclePhaseKind Kind, int Weeks, int FirstWeek, DateOnly Start, DateOnly End, Guid? ProgramId);

/// <summary>Semana do ciclo (para o calendário), com a fase em que cai.</summary>
public sealed record CycleWeek(int Number, DateOnly Start, DateOnly End, int PhaseIndex, CyclePhaseKind Kind, int WeekInPhase);

/// <summary>Onde uma data cai no ciclo.</summary>
public sealed record CyclePosition(int Week, int TotalWeeks, int PhaseIndex, CyclePhaseKind Kind, int WeekInPhase, int PhaseWeeks);

/// <summary>
/// Calendário de um ciclo de treinamento: as fases vêm uma depois da outra a partir do início (semanas de 7 dias, sem
/// sobreposição); o ciclo termina no fim da última fase ou no encerramento antecipado. Nada é gravado além do plano.
/// </summary>
public static class CyclePlanner
{
    public const int MaxPhases = 12;
    public const int MaxTotalWeeks = 104;

    public static IReadOnlyList<PhaseWindow> Schedule(DateOnly start, IEnumerable<TrainingCyclePhase> phases)
    {
        var result = new List<PhaseWindow>();
        var week = 1;
        var day = start;
        foreach (var (phase, index) in phases.OrderBy(p => p.SortOrder).Select((p, i) => (p, i)))
        {
            var weeks = Math.Max(1, phase.Weeks);
            var end = day.AddDays(weeks * 7 - 1);
            result.Add(new PhaseWindow(index, phase.Kind, weeks, week, day, end, phase.ProgramId));
            week += weeks;
            day = end.AddDays(1);
        }
        return result;
    }

    public static IReadOnlyList<CycleWeek> Weeks(TrainingCycle cycle)
    {
        var weeks = new List<CycleWeek>();
        foreach (var phase in Schedule(cycle.StartDate, cycle.Phases))
            for (var w = 0; w < phase.Weeks; w++)
            {
                var start = phase.Start.AddDays(w * 7);
                weeks.Add(new CycleWeek(phase.FirstWeek + w, start, start.AddDays(6), phase.Index, phase.Kind, w + 1));
            }
        return weeks;
    }

    /// <summary>Semana e fase em que a data cai, ou nulo fora do ciclo (antes do início, depois do fim ou do encerramento).</summary>
    public static CyclePosition? PositionOn(TrainingCycle cycle, DateOnly date)
    {
        if (date < cycle.StartDate || date > cycle.EffectiveEnd) return null;
        var total = cycle.TotalWeeks;
        foreach (var phase in Schedule(cycle.StartDate, cycle.Phases))
            if (date >= phase.Start && date <= phase.End)
            {
                var weekInPhase = (date.DayNumber - phase.Start.DayNumber) / 7 + 1;
                return new CyclePosition(phase.FirstWeek + weekInPhase - 1, total, phase.Index, phase.Kind, weekInPhase, phase.Weeks);
            }
        return null;
    }

    /// <summary>
    /// Situação na data: encerrado (a partir do dia do encerramento), planejado (antes do início), concluído (depois do
    /// fim planejado) ou ativo.
    /// </summary>
    public static CycleStatus StatusOn(TrainingCycle cycle, DateOnly date)
    {
        if (cycle.EndedOn is { } ended && date >= ended)
            return ended < cycle.PlannedEnd ? CycleStatus.EndedEarly : CycleStatus.Completed;
        if (date < cycle.StartDate) return CycleStatus.Planned;
        return date > cycle.PlannedEnd ? CycleStatus.Completed : CycleStatus.Active;
    }

    /// <summary>Se dois períodos (com início e fim inclusivos) têm algum dia em comum.</summary>
    public static bool Overlaps(DateOnly aStart, DateOnly aEnd, DateOnly bStart, DateOnly bEnd) =>
        aStart <= bEnd && bStart <= aEnd;
}
