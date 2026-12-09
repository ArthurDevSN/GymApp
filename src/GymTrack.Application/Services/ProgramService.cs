using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>Programas de treinamento: criação, edição, duplicação, ativação (apenas um ativo) e arquivamento.</summary>
public sealed class ProgramService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public async Task<IReadOnlyList<ProgramSummary>> ListAsync(ProgramStatus? status, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var programs = await uow.Programs.ListAsync(status, ct);
        var stats = await uow.Programs.GetSessionStatsAsync(ct);
        return programs
            .Select(p =>
            {
                var s = stats.GetValueOrDefault(p.Id);
                return new ProgramSummary(p.Id, p.Name, p.Description, p.Goal, p.Status, p.StartDate, p.EndDate,
                    p.Templates.Count(t => !t.IsArchived), s.Count, s.Last, p.IsSample);
            })
            .OrderBy(p => p.Status)
            .ThenByDescending(p => p.LastSessionDate ?? p.StartDate ?? DateOnly.MinValue)
            .ThenBy(p => p.Name)
            .ToList();
    }

    public async Task<TrainingProgram?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Programs.GetAsync(id, ct);
    }

    public async Task<TrainingProgram?> GetActiveAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Programs.GetActiveAsync(ct);
    }

    public async Task<Guid> CreateAsync(ProgramInput input, bool activate, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var now = clock.UtcNow;
        var program = new TrainingProgram { CreatedAt = now, UpdatedAt = now, Status = ProgramStatus.Inactive };
        Apply(program, input, now);
        uow.Programs.Add(program);
        await uow.InTransactionAsync(async c =>
        {
            await uow.SaveChangesAsync(c);
            if (activate) await ActivateInternalAsync(uow, program, c);
            return true;
        }, ct);
        return program.Id;
    }

    public async Task UpdateAsync(Guid id, ProgramInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        Apply(program, input, clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Ativa o programa e desativa o anterior, em uma única transação.</summary>
    public async Task ActivateAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        await uow.InTransactionAsync(async c =>
        {
            var program = await uow.Programs.GetAsync(id, c) ?? throw new NotFoundException("Programa não encontrado.");
            await ActivateInternalAsync(uow, program, c);
            return true;
        }, ct);
    }

    public async Task DeactivateAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        program.Deactivate(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Arquiva o programa. Fichas, versões e sessões permanecem integralmente disponíveis no histórico.</summary>
    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        program.Archive(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    public async Task UnarchiveAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        program.Unarchive(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Duplica o programa com as versões atuais das fichas (as cópias mantêm a mesma linhagem para comparação).</summary>
    public async Task<Guid> DuplicateAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var source = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        var existingNames = (await uow.Programs.ListAsync(null, ct)).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = $"{source.Name} (cópia)";
        for (var i = 2; existingNames.Contains(name); i++) name = $"{source.Name} (cópia {i})";
        if (name.Length > 100) name = name[..100];

        var now = clock.UtcNow;
        var copy = new TrainingProgram
        {
            Name = name,
            Description = source.Description,
            Goal = source.Goal,
            Notes = source.Notes,
            Status = ProgramStatus.Inactive,
            CreatedAt = now,
            UpdatedAt = now
        };
        foreach (var template in source.Templates.Where(t => !t.IsArchived).OrderBy(t => t.SortOrder))
        {
            var newTemplate = new WorkoutTemplate
            {
                ProgramId = copy.Id,
                Name = template.Name,
                Notes = template.Notes,
                SortOrder = template.SortOrder,
                ScheduledDays = template.ScheduledDays,
                LineageId = template.LineageId,
                CreatedAt = now,
                UpdatedAt = now
            };
            var version = new WorkoutTemplateVersion
            {
                TemplateId = newTemplate.Id,
                VersionNumber = 1,
                CreatedAt = now,
                ChangeNote = $"Copiada do programa \"{source.Name}\""
            };
            foreach (var e in template.CurrentVersion?.OrderedExercises ?? [])
                version.Exercises.Add(TemplateService.CloneExercise(e, version.Id));
            newTemplate.Versions.Add(version);
            copy.Templates.Add(newTemplate);
        }
        uow.Programs.Add(copy);
        await uow.SaveChangesAsync(ct);
        return copy.Id;
    }

    /// <summary>
    /// Exclusão definitiva (exige confirmação explícita na interface). As sessões realizadas NÃO são apagadas:
    /// permanecem no histórico graças aos snapshots, apenas desvinculadas do programa.
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(id, ct) ?? throw new NotFoundException("Programa não encontrado.");
        uow.Programs.Remove(program);
        await uow.SaveChangesAsync(ct);
    }

    private async Task ActivateInternalAsync(IUnitOfWork uow, TrainingProgram program, CancellationToken ct)
    {
        if (program.IsActive) return;
        var now = clock.UtcNow;
        var current = await uow.Programs.GetActiveAsync(ct);
        if (current is not null && current.Id != program.Id)
        {
            current.Deactivate(now);
            await uow.SaveChangesAsync(ct); // libera o índice único de programa ativo antes de ativar o novo
        }
        program.Activate(now);
        await uow.SaveChangesAsync(ct);
    }

    internal static void Validate(ProgramInput input) =>
        new Validator()
            .Required(input.Name, "Nome", 100)
            .MaxLength(input.Description, "Descrição", 1000)
            .MaxLength(input.Notes, "Observações", 2000)
            .Must(Enum.IsDefined(input.Goal), "Objetivo inválido.")
            .Must(input.StartDate is null || input.EndDate is null || input.EndDate >= input.StartDate,
                "A data de encerramento deve ser igual ou posterior à data de início.")
            .ThrowIfInvalid();

    private static void Apply(TrainingProgram program, ProgramInput input, DateTime now)
    {
        program.Name = input.Name.Trim();
        program.Description = input.Description.NullIfBlank();
        program.Goal = input.Goal;
        program.StartDate = input.StartDate;
        program.EndDate = input.EndDate;
        program.Notes = input.Notes.NullIfBlank();
        program.UpdatedAt = now;
    }
}
