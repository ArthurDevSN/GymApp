using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

public sealed record CyclePhaseInput(CyclePhaseKind Kind, int Weeks, Guid? ProgramId, string? Notes);

public sealed record CycleInput(string Name, DateOnly StartDate, string? Notes, IReadOnlyList<CyclePhaseInput> Phases);

/// <summary>Ciclo com as datas, a situação e a posição de hoje.</summary>
public sealed record CycleSummary(
    Guid Id,
    string Name,
    DateOnly StartDate,
    DateOnly PlannedEnd,
    DateOnly EffectiveEnd,
    DateOnly? EndedOn,
    int TotalWeeks,
    CycleStatus Status,
    CyclePosition? Today,
    IReadOnlyList<PhaseWindow> Phases,
    string? Notes,
    bool IsSample);

/// <summary>Fase com o programa associado (nome atual e situação) e os treinos feitos nela.</summary>
public sealed record CyclePhaseDetail(
    PhaseWindow Window,
    Guid? ProgramId,
    string? ProgramName,
    ProgramStatus? ProgramStatus,
    string? Notes,
    int Workouts,
    bool IsCurrent);

/// <summary>Semana do calendário: treinos finalizados nela, se é a semana de hoje e se ficou depois do encerramento.</summary>
public sealed record CycleWeekDetail(CycleWeek Week, int Workouts, bool IsCurrent, bool IsAfterEnd);

public sealed record CycleDetail(CycleSummary Summary, IReadOnlyList<CyclePhaseDetail> Phases, IReadOnlyList<CycleWeekDetail> Weeks, int Workouts);

/// <summary>
/// Periodização simples: ciclos com fases em sequência (adaptação, hipertrofia, força, intensificação, recuperação,
/// deload), cada uma com duração em semanas, programa associado e observações. Datas, situação e calendário são
/// calculados (<see cref="CyclePlanner"/>). Associar um programa não o ativa: a troca de programa é sempre da pessoa.
/// </summary>
public sealed class CycleService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public const int MinYear = 2000;

    public async Task<IReadOnlyList<CycleSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var today = clock.Today;
        return (await uow.TrainingCycles.ListAsync(ct)).Select(c => Summarize(c, today)).ToList();
    }

    /// <summary>Ciclo em andamento hoje, se houver (no máximo um, porque os ciclos não se sobrepõem).</summary>
    public async Task<CycleSummary?> GetCurrentAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).FirstOrDefault(c => c.Status == CycleStatus.Active);

    public async Task<TrainingCycle?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.TrainingCycles.GetAsync(id, ct);
    }

    public async Task<CycleDetail> GetDetailAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var cycle = await uow.TrainingCycles.GetAsync(id, ct) ?? throw new NotFoundException("Ciclo não encontrado.");
        var today = clock.Today;
        var summary = Summarize(cycle, today);
        var programs = (await uow.Programs.ListAsync(null, ct)).ToDictionary(p => p.Id);
        var days = await uow.Sessions.GetSessionDaysAsync(cycle.StartDate, cycle.EffectiveEnd, ct);
        int Count(DateOnly from, DateOnly to) => days.Count(d => d.Date >= from && d.Date <= to && d.Date <= cycle.EffectiveEnd);

        var ordered = cycle.OrderedPhases.ToList();
        var phases = summary.Phases.Select((w, i) =>
        {
            var program = w.ProgramId is { } pid ? programs.GetValueOrDefault(pid) : null;
            return new CyclePhaseDetail(w, program?.Id, program?.Name, program?.Status, ordered[i].Notes, Count(w.Start, w.End),
                summary.Today?.PhaseIndex == i);
        }).ToList();
        var weeks = CyclePlanner.Weeks(cycle).Select(w => new CycleWeekDetail(w, Count(w.Start, w.End),
            today >= w.Start && today <= w.End && summary.Status == CycleStatus.Active,
            cycle.EffectiveEnd < w.Start)).ToList();
        return new CycleDetail(summary, phases, weeks, days.Count);
    }

    public async Task<Guid> CreateAsync(CycleInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        return await uow.InTransactionAsync(async c =>
        {
            await EnsureProgramsAsync(uow, input, c);
            var now = clock.UtcNow;
            var cycle = new TrainingCycle { CreatedAt = now };
            Apply(cycle, input, now);
            cycle.Phases.AddRange(BuildPhases(cycle.Id, input));
            await EnsureNoOverlapAsync(uow, cycle, c);
            uow.TrainingCycles.Add(cycle);
            await uow.SaveChangesAsync(c);
            return cycle.Id;
        }, ct);
    }

    /// <summary>Altera nome, início, observações e fases (as fases são regravadas na ordem informada).</summary>
    public async Task UpdateAsync(Guid id, CycleInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var cycle = await uow.TrainingCycles.GetAsync(id, c) ?? throw new NotFoundException("Ciclo não encontrado.");
            if (cycle.EndedOn is { } ended && ended < input.StartDate)
                throw new DomainException("O início não pode ficar depois do dia em que o ciclo foi encerrado. Retome o ciclo antes de mudar o início.");
            await EnsureProgramsAsync(uow, input, c);
            foreach (var phase in cycle.Phases.ToList())
            {
                uow.TrainingCycles.RemovePhase(phase);
                cycle.Phases.Remove(phase);
            }
            Apply(cycle, input, clock.UtcNow);
            // Linhas novas de um ciclo rastreado entram pelo repositório (o EF as liga a cycle.Phases).
            foreach (var phase in BuildPhases(cycle.Id, input))
                uow.TrainingCycles.AddPhase(phase);
            await EnsureNoOverlapAsync(uow, cycle, c);
            await uow.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    /// <summary>Encerra o ciclo hoje, antes do fim planejado. As semanas seguintes ficam livres para outro ciclo.</summary>
    public async Task EndAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var cycle = await uow.TrainingCycles.GetAsync(id, ct) ?? throw new NotFoundException("Ciclo não encontrado.");
        var today = clock.Today;
        if (CyclePlanner.StatusOn(cycle, today) != CycleStatus.Active)
            throw new DomainException("Só um ciclo em andamento pode ser encerrado.");
        cycle.EndedOn = today;
        cycle.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Desfaz o encerramento: o ciclo volta a seguir o plano, se as semanas dele não estiverem em outro ciclo.</summary>
    public async Task ResumeAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var cycle = await uow.TrainingCycles.GetAsync(id, ct) ?? throw new NotFoundException("Ciclo não encontrado.");
        if (cycle.EndedOn is null) return;
        cycle.EndedOn = null;
        await EnsureNoOverlapAsync(uow, cycle, ct);
        cycle.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Exclusão definitiva do ciclo e das fases (confirmação na interface). Programas e treinos não mudam.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var cycle = await uow.TrainingCycles.GetAsync(id, ct) ?? throw new NotFoundException("Ciclo não encontrado.");
        uow.TrainingCycles.Remove(cycle);
        await uow.SaveChangesAsync(ct);
    }

    internal static CycleSummary Summarize(TrainingCycle cycle, DateOnly today) => new(
        cycle.Id, cycle.Name, cycle.StartDate, cycle.PlannedEnd, cycle.EffectiveEnd, cycle.EndedOn, cycle.TotalWeeks,
        CyclePlanner.StatusOn(cycle, today), CyclePlanner.PositionOn(cycle, today), CyclePlanner.Schedule(cycle.StartDate, cycle.Phases),
        cycle.Notes, cycle.IsSample);

    internal static void Validate(CycleInput input)
    {
        var v = new Validator()
            .Required(input.Name, "Nome", TrainingCycle.NameMaxLength)
            .MaxLength(input.Notes, "Observações", TrainingCycle.NotesMaxLength)
            .Must(input.StartDate.Year >= MinYear, $"Escolha um início a partir de {MinYear}.")
            .Must(input.Phases.Count is >= 1 and <= CyclePlanner.MaxPhases, $"Use de 1 a {CyclePlanner.MaxPhases} fases.");
        foreach (var (phase, n) in input.Phases.Select((p, i) => (p, i + 1)))
            v.Must(Enum.IsDefined(phase.Kind), $"Fase {n}: tipo inválido.")
                .Range(phase.Weeks, $"Fase {n}: semanas", 1, TrainingCyclePhase.MaxWeeks)
                .MaxLength(phase.Notes, $"Fase {n}: observações", TrainingCyclePhase.NotesMaxLength);
        v.Must(input.Phases.Sum(p => p.Weeks) <= CyclePlanner.MaxTotalWeeks, $"O ciclo pode ter no máximo {CyclePlanner.MaxTotalWeeks} semanas.")
            .ThrowIfInvalid();
    }

    private static void Apply(TrainingCycle cycle, CycleInput input, DateTime now)
    {
        cycle.Name = input.Name.Trim();
        cycle.StartDate = input.StartDate;
        cycle.Notes = input.Notes.NullIfBlank();
        cycle.UpdatedAt = now;
    }

    private static List<TrainingCyclePhase> BuildPhases(Guid cycleId, CycleInput input) =>
        input.Phases.Select((phase, i) => new TrainingCyclePhase
        {
            CycleId = cycleId,
            SortOrder = i,
            Kind = phase.Kind,
            Weeks = phase.Weeks,
            ProgramId = phase.ProgramId,
            Notes = phase.Notes.NullIfBlank()
        }).ToList();

    private static async Task EnsureProgramsAsync(IUnitOfWork uow, CycleInput input, CancellationToken ct)
    {
        foreach (var id in input.Phases.Select(p => p.ProgramId).OfType<Guid>().Distinct())
            if (await uow.Programs.GetAsync(id, ct) is null)
                throw new NotFoundException("Programa não encontrado.");
    }

    private static async Task EnsureNoOverlapAsync(IUnitOfWork uow, TrainingCycle cycle, CancellationToken ct)
    {
        var others = (await uow.TrainingCycles.ListAsync(ct)).Where(o => o.Id != cycle.Id);
        if (others.FirstOrDefault(o => CyclePlanner.Overlaps(cycle.StartDate, cycle.EffectiveEnd, o.StartDate, o.EffectiveEnd)) is { } other)
            throw new DomainException($"As datas coincidem com o ciclo \"{other.Name}\" ({Text.Labels.Date(other.StartDate)} a {Text.Labels.Date(other.EffectiveEnd)}). Os ciclos não podem se sobrepor.");
    }
}
