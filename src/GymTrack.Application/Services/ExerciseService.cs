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
        var exercise = new Exercise { IsCustom = true, CreatedAt = now };
        Apply(exercise, input, fullEdit: true, now);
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
    /// Personalizados: todos os campos. Biblioteca padrão: apenas observações e descanso padrão
    /// (os demais dados são mantidos pela biblioteca e podem ser atualizados com o app).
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
        Apply(exercise, input, exercise.IsCustom, clock.UtcNow);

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
        exercise.IsFavorite = !exercise.IsFavorite;
        exercise.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return exercise.IsFavorite;
    }

    /// <summary>Exclui definitivamente se for personalizado e nunca utilizado; caso contrário, arquiva (exclusão lógica).</summary>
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
        exercise.IsArchived = true;
        exercise.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return false;
    }

    public async Task RestoreAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        exercise.IsArchived = false;
        exercise.UpdatedAt = clock.UtcNow;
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
            Notes = source.Notes,
            DefaultRestSeconds = source.DefaultRestSeconds,
            IsCustom = true,
            CreatedAt = now,
            UpdatedAt = now
        };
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
    /// Define uma imagem importada da galeria. O arquivo anterior não é apagado, pois pode estar
    /// referenciado por snapshots de sessões antigas.
    /// </summary>
    public async Task SetImageAsync(Guid id, Stream content, string extension, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var relativePath = await mediaStorage.SaveUserImageAsync(content, extension, ct);
        var now = clock.UtcNow;
        foreach (var media in exercise.Media) media.IsPrimary = false;
        var newMedia = new ExerciseMedia
        {
            ExerciseId = exercise.Id,
            MediaType = MediaType.Image,
            Source = MediaSource.UserImported,
            Path = relativePath,
            IsPrimary = true,
            CreatedAt = now
        };
        uow.Exercises.AddMedia(newMedia);
        exercise.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Volta a usar a imagem da biblioteca/placeholder.</summary>
    public async Task ResetImageAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var exercise = await uow.Exercises.GetAsync(id, ct) ?? throw new NotFoundException("Exercício não encontrado.");
        var now = clock.UtcNow;
        foreach (var media in exercise.Media) media.IsPrimary = false;
        // Prefere a imagem da biblioteca ao placeholder (exercícios antigos guardam os dois registros).
        var fallback = exercise.Media.Where(m => m.Source != MediaSource.UserImported)
            .OrderBy(m => m.Source == MediaSource.Bundled ? 0 : 1).ThenByDescending(m => m.CreatedAt).FirstOrDefault();
        if (fallback is null)
        {
            fallback = new ExerciseMedia
            {
                ExerciseId = exercise.Id,
                Source = MediaSource.Placeholder,
                Path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId),
                CreatedAt = now
            };
            uow.Exercises.AddMedia(fallback);
        }
        fallback.IsPrimary = true;
        exercise.UpdatedAt = now;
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

    private static void Apply(Exercise exercise, ExerciseInput input, bool fullEdit, DateTime now)
    {
        if (fullEdit)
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
        }
        exercise.Notes = input.Notes.NullIfBlank();
        exercise.DefaultRestSeconds = input.DefaultRestSeconds;
        exercise.UpdatedAt = now;
    }
}
