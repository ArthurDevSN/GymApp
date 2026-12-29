using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Services;

/// <summary>Fichas de treino e seu versionamento.</summary>
public sealed class TemplateService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    public async Task<WorkoutTemplate?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Templates.GetAsync(id, ct);
    }

    public async Task<WorkoutTemplateVersion?> GetVersionAsync(Guid versionId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Templates.GetVersionAsync(versionId, ct);
    }

    public async Task<Guid> CreateAsync(Guid programId, TemplateInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(programId, ct) ?? throw new NotFoundException("Programa não encontrado.");
        if (program.IsArchived)
            throw new DomainException("Desarquive o programa para editar suas fichas.");

        var now = clock.UtcNow;
        var template = new WorkoutTemplate
        {
            ProgramId = program.Id,
            Name = input.Name.Trim(),
            Notes = input.Notes.NullIfBlank(),
            ScheduledDays = input.ScheduledDays,
            SortOrder = program.Templates.Count == 0 ? 0 : program.Templates.Max(t => t.SortOrder) + 1,
            CreatedAt = now,
            UpdatedAt = now
        };
        template.LineageId = template.Id;
        template.Versions.Add(new WorkoutTemplateVersion { TemplateId = template.Id, VersionNumber = 1, CreatedAt = now });
        uow.Templates.Add(template);
        await uow.SaveChangesAsync(ct);
        return template.Id;
    }

    /// <summary>Nome, observações e dias não são estruturais: as sessões guardam o nome no snapshot.</summary>
    public async Task UpdateDetailsAsync(Guid templateId, TemplateInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        var template = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        template.Name = input.Name.Trim();
        template.Notes = input.Notes.NullIfBlank();
        template.ScheduledDays = input.ScheduledDays;
        template.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Salva a lista de exercícios planejados. Se a versão atual já foi usada por alguma sessão (ou já está na conta de
    /// sincronização) e houve alteração estrutural (inclusive nos grupos), cria uma nova versão e preserva a anterior; caso contrário, atualiza a versão
    /// atual. Os grupos são normalizados e todos os exercícios de um grupo ficam com o descanso da rodada (o do último).
    /// </summary>
    public async Task<SaveTemplateResult> SaveExercisesAsync(Guid templateId, IReadOnlyList<PlannedExerciseSpec> items, CancellationToken ct = default)
    {
        items = ExerciseGrouping.NormalizePlan(items);
        ValidateItems(items);
        await using var uow = await uowFactory.CreateAsync();
        var template = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        if (template.Program?.IsArchived == true)
            throw new DomainException("Desarquive o programa para editar suas fichas.");

        var distinctIds = items.Select(i => i.ExerciseId).Distinct().ToList();
        var exercises = await uow.Exercises.GetManyAsync(distinctIds, ct);
        if (exercises.Count != distinctIds.Count)
            throw new ValidationException(["Um ou mais exercícios selecionados não existem mais."]);

        var current = template.CurrentVersion ?? throw new DomainException("Ficha sem versão.");
        var hasChanges = TemplateVersioningPolicy.HasStructuralChanges(current.Exercises, items);
        // Usada por um treino daqui ou já sincronizada (outro aparelho pode ter treinado com ela): cria versão nova.
        var used = hasChanges && (await uow.Templates.IsVersionUsedAsync(current.Id, ct)
                                  || await uow.Templates.IsVersionSyncedAsync(current.Id, ct));
        var decision = TemplateVersioningPolicy.Decide(hasChanges, used);
        var now = clock.UtcNow;

        switch (decision)
        {
            case VersioningDecision.NoChanges:
                return new SaveTemplateResult(decision, current.VersionNumber);

            case VersioningDecision.UpdateInPlace:
                foreach (var old in current.Exercises.ToList())
                    uow.Templates.RemoveExercise(old);
                foreach (var item in Build(items, current.Id))
                    uow.Templates.AddExercise(item);
                template.UpdatedAt = now;
                await uow.SaveChangesAsync(ct);
                return new SaveTemplateResult(decision, current.VersionNumber);

            default:
                var version = new WorkoutTemplateVersion
                {
                    TemplateId = template.Id,
                    VersionNumber = current.VersionNumber + 1,
                    CreatedAt = now,
                    ChangeNote = "Alteração estrutural após uso em treinos"
                };
                version.Exercises.AddRange(Build(items, version.Id));
                uow.Templates.AddVersion(version);
                template.UpdatedAt = now;
                await uow.SaveChangesAsync(ct);
                return new SaveTemplateResult(decision, version.VersionNumber);
        }
    }

    public async Task ReorderAsync(Guid programId, IReadOnlyList<Guid> orderedTemplateIds, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var program = await uow.Programs.GetAsync(programId, ct) ?? throw new NotFoundException("Programa não encontrado.");
        var now = clock.UtcNow;
        for (var i = 0; i < orderedTemplateIds.Count; i++)
        {
            var template = program.Templates.FirstOrDefault(t => t.Id == orderedTemplateIds[i]);
            if (template is null || template.SortOrder == i) continue;
            template.SortOrder = i;
            template.UpdatedAt = now;
        }
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Exclui a ficha se nunca foi usada; senão, arquiva (exclusão lógica, histórico preservado).</summary>
    /// <returns>true se excluída definitivamente.</returns>
    public async Task<bool> DeleteOrArchiveAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var template = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        if (!await uow.Templates.IsTemplateUsedAsync(templateId, ct))
        {
            uow.Templates.Remove(template);
            await uow.SaveChangesAsync(ct);
            return true;
        }
        template.IsArchived = true;
        template.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return false;
    }

    public async Task RestoreAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var template = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        template.IsArchived = false;
        template.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
    }

    public async Task<Guid> DuplicateAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var source = await uow.Templates.GetAsync(templateId, ct) ?? throw new NotFoundException("Ficha não encontrada.");
        var program = await uow.Programs.GetAsync(source.ProgramId, ct) ?? throw new NotFoundException("Programa não encontrado.");
        var now = clock.UtcNow;
        var copy = new WorkoutTemplate
        {
            ProgramId = source.ProgramId,
            Name = (source.Name + " (cópia)") is { Length: > 100 } n ? n[..100] : source.Name + " (cópia)",
            Notes = source.Notes,
            ScheduledDays = source.ScheduledDays,
            SortOrder = program.Templates.Max(t => t.SortOrder) + 1,
            CreatedAt = now,
            UpdatedAt = now
        };
        copy.LineageId = copy.Id;
        var version = new WorkoutTemplateVersion { TemplateId = copy.Id, VersionNumber = 1, CreatedAt = now };
        foreach (var e in source.CurrentVersion?.OrderedExercises ?? [])
            version.Exercises.Add(CloneExercise(e, version.Id));
        copy.Versions.Add(version);
        uow.Templates.Add(copy);
        await uow.SaveChangesAsync(ct);
        return copy.Id;
    }

    internal static WorkoutTemplateExercise CloneExercise(WorkoutTemplateExercise e, Guid versionId) => new()
    {
        TemplateVersionId = versionId,
        ExerciseId = e.ExerciseId,
        SortOrder = e.SortOrder,
        PlannedSets = e.PlannedSets,
        WarmupSets = e.WarmupSets,
        RepsMin = e.RepsMin,
        RepsMax = e.RepsMax,
        DurationSeconds = e.DurationSeconds,
        SuggestedWeightKg = e.SuggestedWeightKg,
        RestSeconds = e.RestSeconds,
        Notes = e.Notes,
        GroupNumber = e.GroupNumber
    };

    private static IEnumerable<WorkoutTemplateExercise> Build(IReadOnlyList<PlannedExerciseSpec> items, Guid versionId) =>
        items.Select((item, index) => new WorkoutTemplateExercise
        {
            TemplateVersionId = versionId,
            ExerciseId = item.ExerciseId,
            SortOrder = index,
            PlannedSets = item.PlannedSets,
            WarmupSets = item.WarmupSets,
            RepsMin = item.RepsMin,
            RepsMax = item.RepsMax,
            DurationSeconds = item.DurationSeconds,
            SuggestedWeightKg = item.SuggestedWeightKg,
            RestSeconds = item.RestSeconds,
            Notes = item.Notes.NullIfBlank(),
            GroupNumber = item.GroupNumber
        });

    internal static void Validate(TemplateInput input) =>
        new Validator()
            .Required(input.Name, "Nome da ficha", 100)
            .MaxLength(input.Notes, "Observações", 2000)
            .ThrowIfInvalid();

    internal static void ValidateItems(IReadOnlyList<PlannedExerciseSpec> items)
    {
        var v = new Validator().Must(items.Count <= 40, "Uma ficha pode ter no máximo 40 exercícios.");
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var n = $"Exercício {i + 1}:";
            v.Range(item.PlannedSets, $"{n} séries", 1, 20)
             .Range(item.WarmupSets, $"{n} séries de aquecimento", 0, 10)
             .Range(item.RepsMin, $"{n} repetições mínimas", 1, 100)
             .Range(item.RepsMax, $"{n} repetições máximas", 1, 100)
             .Must(item.RepsMin is null || item.RepsMax is null || item.RepsMin <= item.RepsMax,
                 $"{n} repetições mínimas não podem ser maiores que as máximas.")
             .Range(item.DurationSeconds, $"{n} duração (s)", 1, 86400)
             .Range(item.SuggestedWeightKg, $"{n} carga sugerida", 0, 2000)
             .Range(item.RestSeconds, $"{n} descanso (s)", 0, 1800)
             .MaxLength(item.Notes, $"{n} observações", 500);
        }
        v.ThrowIfInvalid();
    }
}
