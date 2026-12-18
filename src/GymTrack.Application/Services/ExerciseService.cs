using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>Biblioteca de exercícios: pesquisa, filtros, favoritos, exercícios personalizados e imagens.</summary>
public sealed class ExerciseService(IUnitOfWorkFactory uowFactory, IClock clock, IMediaStorage mediaStorage)
{
    public async Task<IReadOnlyList<Exercise>> SearchAsync(ExerciseFilter filter, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Exercises.SearchAsync(filter, ct);
    }

    public async Task<Exercise?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Exercises.GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<Exercise>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Exercises.GetManyAsync(ids, ct);
    }

    public async Task<IReadOnlyList<MuscleGroup>> GetMuscleGroupsAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Exercises.GetMuscleGroupsAsync(ct);
    }

    public async Task<Guid> CreateCustomAsync(ExerciseInput input, CancellationToken ct = default)
    {
        Validate(input);
        await using var uow = await uowFactory.CreateAsync();
        if (await uow.Exercises.NameExistsAsync(input.Name.Trim(), null, ct))
            throw new ValidationException(["Já existe um exercício com este nome."]);

        var now = clock.UtcNow;
        var exercise = new Exercise { IsCustom = true, OwnerProfileId = uow.ProfileId, CreatedAt = now };
        ApplyDefinition(exercise, input, now);
        ApplyPersonal(uow, exercise, input, now);
        exercise.Media.Add(new ExerciseMedia
        {
            ExerciseId = exercise.Id,
            Source = MediaSource.Placeholder,
            Path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId),
            IsPrimary = true,
            CreatedAt = now
        });
        uow.Exercises.Add(exercise);
        await uow.SaveChangesAsync(ct);
        return exercise.Id;
    }

    /// <summary>
    /// Personalizados: todos os campos. Biblioteca padrão: apenas observações e descanso padrão, na camada
    /// pessoal do perfil (os demais dados são mantidos pela biblioteca e podem ser atualizados com o app).
    /// </summary>
    public async Task UpdateAsync(Guid id, ExerciseInput input, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        if (exercise.IsCustom)
        {
            Validate(input);
            if (await uow.Exercises.NameExistsAsync(input.Name.Trim(), id, ct))
                throw new ValidationException(["Já existe um exercício com este nome."]);
        }
        else
        {
            new Validator()
                .MaxLength(input.Notes, "Observações", 2000)
                .Range(input.DefaultRestSeconds, "Descanso padrão", 0, 1800)
                .ThrowIfInvalid();
        }

        var previousGroup = exercise.PrimaryMuscleGroupId;
        var now = clock.UtcNow;
        if (exercise.IsCustom) ApplyDefinition(exercise, input, now);
        ApplyPersonal(uow, exercise, input, now);

        // Mantém o placeholder coerente com o grupo muscular.
        if (previousGroup != exercise.PrimaryMuscleGroupId)
            foreach (var media in exercise.Media.Where(m => m.Source == MediaSource.Placeholder))
                media.Path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId);

        await uow.SaveChangesAsync(ct);
    }

    public async Task<bool> ToggleFavoriteAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var state = PersonalState(uow, exercise, clock.UtcNow);
        state.IsFavorite = !state.IsFavorite;
        await uow.SaveChangesAsync(ct);
        return state.IsFavorite;
    }

    /// <summary>
    /// Exclui definitivamente se for personalizado e nunca utilizado; caso contrário, arquiva (exclusão lógica).
    /// Um exercício da biblioteca só é ocultado para o perfil ativo: os outros perfis continuam vendo.
    /// </summary>
    /// <returns>true se excluído definitivamente, false se arquivado.</returns>
    public async Task<bool> DeleteOrArchiveAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        if (exercise.IsCustom && !await uow.Exercises.IsReferencedAsync(id, ct))
        {
            uow.Exercises.Remove(exercise);
            await uow.SaveChangesAsync(ct);
            return true;
        }
        PersonalState(uow, exercise, clock.UtcNow).IsArchived = true;
        await uow.SaveChangesAsync(ct);
        return false;
    }

    public async Task RestoreAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        PersonalState(uow, exercise, clock.UtcNow).IsArchived = false;
        await uow.SaveChangesAsync(ct);
    }

    public async Task<Guid> DuplicateAsCustomAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var source = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var baseName = $"{source.Name} (personalizado)";
        var name = baseName;
        for (var i = 2; await uow.Exercises.NameExistsAsync(name, null, ct); i++)
            name = $"{baseName} {i}";

        var now = clock.UtcNow;
        var copy = new Exercise
        {
            Name = name,
            NameEn = source.NameEn,
            PrimaryMuscleGroupId = source.PrimaryMuscleGroupId,
            Equipment = source.Equipment,
            Type = source.Type,
            IsUnilateral = source.IsUnilateral,
            Description = source.Description,
            Instructions = source.Instructions,
            IsCustom = true,
            OwnerProfileId = uow.ProfileId,
            CreatedAt = now,
            UpdatedAt = now
        };
        if (source.Notes is not null || source.DefaultRestSeconds is not null)
        {
            var state = PersonalState(uow, copy, now);
            state.Notes = source.Notes;
            state.DefaultRestSeconds = source.DefaultRestSeconds;
        }
        copy.SecondaryMuscles = source.SecondaryMuscles
            .Select(s => new ExerciseSecondaryMuscle { ExerciseId = copy.Id, MuscleGroupId = s.MuscleGroupId }).ToList();
        if (source.PrimaryMedia is { } media)
            copy.Media.Add(new ExerciseMedia
            {
                ExerciseId = copy.Id,
                MediaType = media.MediaType,
                Source = media.Source,
                Path = media.Path,
                License = media.License,
                Attribution = media.Attribution,
                SourceUrl = media.SourceUrl,
                IsPrimary = true,
                CreatedAt = now
            });
        uow.Exercises.Add(copy);
        await uow.SaveChangesAsync(ct);
        return copy.Id;
    }

    /// <summary>
    /// Define uma imagem importada da galeria, só para o perfil ativo (os outros perfis continuam vendo a imagem
    /// padrão). O arquivo anterior não é apagado, pois pode estar referenciado por snapshots de sessões antigas.
    /// </summary>
    public async Task SetImageAsync(Guid id, Stream content, string extension, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var relativePath = await mediaStorage.SaveUserImageAsync(content, extension, ct);
        var now = clock.UtcNow;
        var newMedia = new ExerciseMedia
        {
            ExerciseId = exercise.Id,
            MediaType = MediaType.Image,
            Source = MediaSource.UserImported,
            Path = relativePath,
            OwnerProfileId = uow.ProfileId,
            CreatedAt = now
        };
        uow.Exercises.AddMedia(newMedia);
        PersonalState(uow, exercise, now).PreferredMediaId = newMedia.Id;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Volta a usar a imagem padrão (da biblioteca ou o placeholder) no perfil ativo.</summary>
    public async Task ResetImageAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var now = clock.UtcNow;
        if (exercise.PersonalState is { PreferredMediaId: not null } state)
        {
            state.PreferredMediaId = null;
            state.UpdatedAt = now;
        }

        // Personalizado cuja imagem padrão também é importada (ex.: cópia de um exercício com foto): a imagem
        // padrão dele passa a ser a da biblioteca ou o placeholder. A biblioteca já tem a sua, mantida pelo seeder.
        if (exercise.IsCustom && exercise.PrimaryMedia is null or { Source: MediaSource.UserImported })
        {
            foreach (var media in exercise.Media) media.IsPrimary = false;
            var fallback = exercise.Media.Where(m => m.Source != MediaSource.UserImported)
                .OrderBy(m => m.Source == MediaSource.Bundled ? 0 : 1).ThenByDescending(m => m.CreatedAt).FirstOrDefault();
            if (fallback is null)
            {
                fallback = new ExerciseMedia
                {
                    ExerciseId = exercise.Id,
                    Source = MediaSource.Placeholder,
                    Path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId),
                    OwnerProfileId = uow.ProfileId,
                    CreatedAt = now
                };
                uow.Exercises.AddMedia(fallback);
            }
            fallback.IsPrimary = true;
            exercise.UpdatedAt = now;
        }
        await uow.SaveChangesAsync(ct);
    }

    internal static void Validate(ExerciseInput input) =>
        new Validator()
            .Required(input.Name, "Nome", 100)
            .MaxLength(input.NameEn, "Nome em inglês", 100)
            .Must(MuscleGroup.Defaults.Any(g => g.Id == input.PrimaryMuscleGroupId), "Selecione o grupo muscular principal.")
            .Must(Enum.IsDefined(input.Equipment), "Equipamento inválido.")
            .Must(Enum.IsDefined(input.Type), "Tipo de exercício inválido.")
            .MaxLength(input.Description, "Descrição", 2000)
            .MaxLength(input.Instructions, "Instruções", 4000)
            .MaxLength(input.Notes, "Observações", 2000)
            .Range(input.DefaultRestSeconds, "Descanso padrão", 0, 1800)
            .ThrowIfInvalid();

    /// <summary>Dados do exercício personalizado (a biblioteca só é alterada pelo seeder).</summary>
    private static void ApplyDefinition(Exercise exercise, ExerciseInput input, DateTime now)
    {
        exercise.Name = input.Name.Trim();
        exercise.NameEn = input.NameEn.NullIfBlank();
        exercise.PrimaryMuscleGroupId = input.PrimaryMuscleGroupId;
        exercise.Equipment = input.Equipment;
        exercise.Type = input.Type;
        exercise.IsUnilateral = input.IsUnilateral;
        exercise.Description = input.Description.NullIfBlank();
        exercise.Instructions = input.Instructions.NullIfBlank();

        var secondary = input.SecondaryMuscleGroupIds.Distinct().Where(g => g != input.PrimaryMuscleGroupId).ToHashSet();
        exercise.SecondaryMuscles.RemoveAll(s => !secondary.Contains(s.MuscleGroupId));
        foreach (var g in secondary.Where(g => exercise.SecondaryMuscles.All(s => s.MuscleGroupId != g)))
            exercise.SecondaryMuscles.Add(new ExerciseSecondaryMuscle { ExerciseId = exercise.Id, MuscleGroupId = g });
        exercise.UpdatedAt = now;
    }

    /// <summary>Observações e descanso padrão ficam na camada pessoal do perfil.</summary>
    private static void ApplyPersonal(IUnitOfWork uow, Exercise exercise, ExerciseInput input, DateTime now)
    {
        var notes = input.Notes.NullIfBlank();
        if (exercise.PersonalState is null && notes is null && input.DefaultRestSeconds is null) return;
        var state = PersonalState(uow, exercise, now);
        state.Notes = notes;
        state.DefaultRestSeconds = input.DefaultRestSeconds;
    }

    /// <summary>Camada pessoal do exercício no perfil ativo (criada na primeira alteração).</summary>
    private static ProfileExerciseState PersonalState(IUnitOfWork uow, Exercise exercise, DateTime now)
    {
        var state = exercise.GetOrCreatePersonalState(now, out var created);
        if (created) uow.Exercises.AddState(state);
        state.UpdatedAt = now;
        return state;
    }
}
