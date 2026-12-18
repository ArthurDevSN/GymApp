using System.Text.Json;
using System.Text.Json.Serialization;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Seed;

public sealed class ExerciseLibraryFile
{
    public int Version { get; set; }
    public List<ExerciseLibraryItem> Exercises { get; set; } = [];
}

public sealed class ExerciseLibraryItem
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameEn { get; set; }
    public string Primary { get; set; } = "";
    public List<string> Secondary { get; set; } = [];
    public string Equipment { get; set; } = "";
    public string Type { get; set; } = "WeightReps";
    public bool Unilateral { get; set; }
    public string? Description { get; set; }
    public List<string> Instructions { get; set; } = [];
}

/// <summary>
/// Manifesto das imagens empacotadas com o app (com licença e atribuição reais).
/// Exercícios sem entrada usam placeholders identificados até que imagens válidas sejam adicionadas.
/// </summary>
public sealed class MediaManifestFile
{
    public int Version { get; set; }
    public List<MediaManifestItem> Items { get; set; } = [];
}

public sealed class MediaManifestItem
{
    public string ExerciseKey { get; set; } = "";
    public string File { get; set; } = "";

    /// <summary>GIF opcional da mesma ilustração (quadros de início e fim do movimento), mesma licença e autoria.</summary>
    public string? Animation { get; set; }

    public string MediaType { get; set; } = "Image";
    public string? License { get; set; }
    public string? Attribution { get; set; }
    public string? SourceUrl { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(ExerciseLibraryFile))]
[JsonSerializable(typeof(MediaManifestFile))]
internal sealed partial class SeedJsonContext : JsonSerializerContext;

/// <summary>
/// Cria/atualiza a biblioteca padrão de exercícios (idempotente, versionada por <see cref="DeviceSettings.LibraryVersion"/>).
/// Roda num contexto sem perfil: enxerga e altera só as linhas compartilhadas (exercícios e mídias da biblioteca),
/// nunca a camada pessoal, os personalizados ou as imagens importadas pelos perfis.
/// </summary>
public sealed class ExerciseLibrarySeeder(IClock clock)
{
    public static ExerciseLibraryFile LoadLibrary() => Load("GymTrack.Infrastructure.Seed.exercise-library.json", SeedJsonContext.Default.ExerciseLibraryFile);

    public static MediaManifestFile LoadMediaManifest() => Load("GymTrack.Infrastructure.Seed.media-manifest.json", SeedJsonContext.Default.MediaManifestFile);

    /// <summary>Arquivos empacotados que o app deve copiar para a pasta de mídia (placeholders + manifesto, com as animações).</summary>
    public static IReadOnlyList<string> BundledMediaFiles() =>
        MediaPaths.AllPlaceholders
            .Concat(LoadMediaManifest().Items.SelectMany(i => new[] { i.File, i.Animation }))
            .OfType<string>()
            .Where(f => f.Length > 0)
            .Distinct()
            .ToList();

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Animations = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in LoadMediaManifest().Items.Where(i => !string.IsNullOrWhiteSpace(i.Animation)))
            map.TryAdd(item.File, item.Animation!);
        return map;
    });

    /// <summary>
    /// GIF animado de uma imagem empacotada (mesma ilustração, alternando o início e o fim do movimento), ou null.
    /// Recebe o caminho da imagem estática — inclusive o gravado no snapshot de uma sessão.
    /// </summary>
    public static string? AnimationFor(string? imagePath) =>
        string.IsNullOrWhiteSpace(imagePath) ? null : Animations.Value.GetValueOrDefault(imagePath.Replace('\\', '/'));

    public async Task SeedAsync(GymTrackDbContext db, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var settings = await db.Settings.FirstOrDefaultAsync(s => s.Id == DeviceSettings.SingletonId, ct);
        if (settings is null)
        {
            settings = new DeviceSettings { UpdatedAt = now };
            db.Settings.Add(settings);
        }

        var library = LoadLibrary();
        var manifest = LoadMediaManifest();
        var libraryVersion = library.Version * 1000 + manifest.Version;
        if (settings.LibraryVersion >= libraryVersion)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        var existing = await db.Exercises
            .Include(e => e.SecondaryMuscles)
            .Include(e => e.Media)
            .Where(e => e.SeedKey != null)
            .AsSplitQuery()
            .ToDictionaryAsync(e => e.SeedKey!, ct);
        var media = manifest.Items.ToDictionary(i => i.ExerciseKey, StringComparer.OrdinalIgnoreCase);

        foreach (var item in library.Exercises)
        {
            var groupId = MuscleGroup.IdOfCode(item.Primary) ?? throw new InvalidOperationException($"Grupo muscular inválido em '{item.Key}'.");
            if (!existing.TryGetValue(item.Key, out var exercise))
            {
                exercise = new Exercise { SeedKey = item.Key, IsCustom = false, CreatedAt = now };
                db.Exercises.Add(exercise);
            }

            exercise.Name = item.Name;
            exercise.NameEn = item.NameEn;
            exercise.PrimaryMuscleGroupId = groupId;
            exercise.Equipment = Enum.Parse<EquipmentType>(item.Equipment);
            exercise.Type = Enum.Parse<ExerciseType>(item.Type);
            exercise.IsUnilateral = item.Unilateral;
            exercise.Description = item.Description;
            exercise.Instructions = item.Instructions.Count == 0
                ? null
                : string.Join("\n", item.Instructions.Select((step, i) => $"{i + 1}. {step}"));
            exercise.UpdatedAt = now;

            var secondary = item.Secondary.Select(MuscleGroup.IdOfCode).Where(id => id.HasValue && id != groupId).Select(id => id!.Value).ToHashSet();
            exercise.SecondaryMuscles.RemoveAll(s => !secondary.Contains(s.MuscleGroupId));
            foreach (var id in secondary.Where(id => exercise.SecondaryMuscles.All(s => s.MuscleGroupId != id)))
                exercise.SecondaryMuscles.Add(new ExerciseSecondaryMuscle { ExerciseId = exercise.Id, MuscleGroupId = id });

            SyncMedia(db, exercise, media.GetValueOrDefault(item.Key), now);
        }

        settings.LibraryVersion = libraryVersion;
        settings.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Imagem padrão da biblioteca. As imagens importadas pelos perfis têm dono e não aparecem aqui (filtro do banco):
    /// a escolha de cada perfil fica em <see cref="ProfileExerciseState.PreferredMediaId"/>.
    /// </summary>
    private static void SyncMedia(GymTrackDbContext db, Exercise exercise, MediaManifestItem? bundled, DateTime now)
    {
        ExerciseMedia target;
        if (bundled is not null)
        {
            target = exercise.Media.FirstOrDefault(m => m.Source == MediaSource.Bundled && m.Path == bundled.File)
                     ?? AddMedia(db, exercise, MediaSource.Bundled, bundled.File, now);
            target.MediaType = Enum.TryParse<MediaType>(bundled.MediaType, out var type) ? type : MediaType.Image;
            target.License = bundled.License;
            target.Attribution = bundled.Attribution;
            target.SourceUrl = bundled.SourceUrl;
        }
        else
        {
            var path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId);
            target = exercise.Media.FirstOrDefault(m => m.Source == MediaSource.Placeholder)
                     ?? AddMedia(db, exercise, MediaSource.Placeholder, path, now);
            target.Path = path;
        }

        foreach (var m in exercise.Media.Where(m => m.OwnerProfileId is null)) m.IsPrimary = false;
        target.IsPrimary = true;
    }

    private static ExerciseMedia AddMedia(GymTrackDbContext db, Exercise exercise, MediaSource source, string path, DateTime now)
    {
        var media = new ExerciseMedia { ExerciseId = exercise.Id, Source = source, Path = path, CreatedAt = now };
        exercise.Media.Add(media);
        // Inclusão explícita: num exercício que já está no banco, o EF trataria a mídia nova (Id já preenchido)
        // como registro existente e tentaria um UPDATE (falha ao atualizar a biblioteca de uma instalação antiga).
        db.Add(media);
        return media;
    }

    private static T Load<T>(string resource, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        using var stream = typeof(ExerciseLibrarySeeder).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Recurso não encontrado: {resource}");
        return JsonSerializer.Deserialize(stream, typeInfo) ?? throw new InvalidOperationException($"Recurso inválido: {resource}");
    }
}
