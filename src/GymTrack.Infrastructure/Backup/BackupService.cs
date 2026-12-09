using System.Collections;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using GymTrack.Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Backup;

internal sealed class BackupManifest
{
    public string Format { get; set; } = "";
    public int FormatVersion { get; set; }
    public string AppVersion { get; set; } = "";
    public string SchemaVersion { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public string DataSha256 { get; set; } = "";
    public Dictionary<string, int> Counts { get; set; } = [];
}

/// <summary>Conteúdo do backup: uma lista por tabela (entidades sem propriedades de navegação).</summary>
internal sealed class BackupData
{
    public List<Exercise> Exercises { get; set; } = [];
    public List<ExerciseSecondaryMuscle> ExerciseSecondaryMuscles { get; set; } = [];
    public List<ExerciseMedia> ExerciseMedia { get; set; } = [];
    public List<TrainingProgram> Programs { get; set; } = [];
    public List<WorkoutTemplate> Templates { get; set; } = [];
    public List<WorkoutTemplateVersion> TemplateVersions { get; set; } = [];
    public List<WorkoutTemplateExercise> TemplateExercises { get; set; } = [];
    public List<WorkoutSession> Sessions { get; set; } = [];
    public List<WorkoutSessionExercise> SessionExercises { get; set; } = [];
    public List<WorkoutSessionSet> SessionSets { get; set; } = [];
    public List<PersonalRecord> PersonalRecords { get; set; } = [];
    public UserSettings? Settings { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BackupData))]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;

/// <summary>
/// Backup completo em .zip: manifest.json (formato, versão, integridade), data.json (todas as tabelas)
/// e media/ (imagens importadas pelo usuário). A restauração valida tudo antes de tocar no banco e
/// substitui os dados em uma única transação.
/// </summary>
public sealed class BackupService(
    IDbContextFactory<GymTrackDbContext> factory,
    StorageOptions options,
    IMediaStorage mediaStorage,
    IClock clock,
    ExerciseLibrarySeeder seeder,
    PersonalRecordService personalRecords,
    SettingsService settings) : IBackupService
{
    public const string FormatName = "GymTrack.Backup";
    public const int CurrentFormatVersion = 1;
    private const string ManifestEntry = "manifest.json";
    private const string DataEntry = "data.json";
    private const string MediaPrefix = "media/";
    private const int KeepSafetyBackups = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        TypeInfoResolver = BackupJsonContext.Default.WithAddedModifier(StripNavigationProperties),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<string> CreateBackupAsync(string outputDirectory, CancellationToken ct = default)
    {
        await Background.Switch(); // serialização, compressão e E/S fora da thread de interface
        Directory.CreateDirectory(outputDirectory);
        await using var db = await factory.CreateDbContextAsync(ct);

        var data = new BackupData
        {
            Exercises = await db.Exercises.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ExerciseSecondaryMuscles = await db.ExerciseSecondaryMuscles.AsNoTracking().OrderBy(x => x.ExerciseId).ThenBy(x => x.MuscleGroupId).ToListAsync(ct),
            ExerciseMedia = await db.ExerciseMedia.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Programs = await db.Programs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Templates = await db.Templates.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TemplateVersions = await db.TemplateVersions.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TemplateExercises = await db.TemplateExercises.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Sessions = await db.Sessions.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            SessionExercises = await db.SessionExercises.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            SessionSets = await db.SessionSets.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            PersonalRecords = await db.PersonalRecords.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Settings = await db.Settings.AsNoTracking().FirstOrDefaultAsync(ct)
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions.GetTypeInfo(typeof(BackupData)));
        var mediaFiles = mediaStorage.ListUserFiles();
        var manifest = new BackupManifest
        {
            Format = FormatName,
            FormatVersion = CurrentFormatVersion,
            AppVersion = options.AppVersion,
            SchemaVersion = (await db.Database.GetAppliedMigrationsAsync(ct)).LastOrDefault() ?? "",
            CreatedAtUtc = clock.UtcNow,
            DataSha256 = Convert.ToHexString(SHA256.HashData(json)),
            Counts = Counts(data, mediaFiles.Count)
        };

        var path = UniquePath(outputDirectory, $"gymtrack-backup-{clock.LocalNow:yyyyMMdd-HHmmss}");
        try
        {
            await using (var stream = File.Create(path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                await WriteEntryAsync(zip, ManifestEntry, JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions.GetTypeInfo(typeof(BackupManifest))), ct);
                await WriteEntryAsync(zip, DataEntry, json, ct);
                foreach (var relative in mediaFiles)
                    zip.CreateEntryFromFile(mediaStorage.GetFullPath(relative), MediaPrefix + relative, CompressionLevel.NoCompression);
            }
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            throw;
        }

        var current = await db.Settings.FirstOrDefaultAsync(ct);
        if (current is not null)
        {
            current.LastBackupAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
            settings.Invalidate();
        }
        return path;
    }

    public async Task<BackupInfo> InspectAsync(string filePath, CancellationToken ct = default)
    {
        await Background.Switch();
        var (manifest, data, mediaEntries) = await ReadAndValidateAsync(filePath, ct);
        return new BackupInfo(manifest.FormatVersion, manifest.AppVersion, manifest.SchemaVersion, manifest.CreatedAtUtc,
            data.Programs.Count, data.Templates.Count, data.Sessions.Count, data.SessionSets.Count, data.Exercises.Count, mediaEntries.Count);
    }

    public async Task RestoreAsync(string filePath, CancellationToken ct = default)
    {
        await Background.Switch();
        // 1) Validação completa antes de qualquer alteração.
        var (_, data, mediaEntries) = await ReadAndValidateAsync(filePath, ct);

        // 2) Cópia de segurança automática dos dados atuais.
        var safetyFolder = Path.Combine(options.BackupsPath, "pre-restore");
        await CreateBackupAsync(safetyFolder, ct);
        foreach (var old in new DirectoryInfo(safetyFolder).GetFiles("*.zip").OrderByDescending(f => f.CreationTimeUtc).Skip(KeepSafetyBackups))
            old.Delete();

        // 3) Extrai as mídias para uma pasta temporária.
        var staging = Path.Combine(options.MediaRootPath, $".restore-{Guid.NewGuid():N}");
        try
        {
            ExtractMedia(filePath, mediaEntries, staging);

            // 4) Substitui os dados em uma única transação: qualquer falha desfaz tudo.
            await using (var db = await factory.CreateDbContextAsync(ct))
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.PersonalRecords.ExecuteDeleteAsync(ct);
                await db.SessionSets.ExecuteDeleteAsync(ct);
                await db.SessionExercises.ExecuteDeleteAsync(ct);
                await db.Sessions.ExecuteDeleteAsync(ct);
                await db.TemplateExercises.ExecuteDeleteAsync(ct);
                await db.TemplateVersions.ExecuteDeleteAsync(ct);
                await db.Templates.ExecuteDeleteAsync(ct);
                await db.Programs.ExecuteDeleteAsync(ct);
                await db.ExerciseMedia.ExecuteDeleteAsync(ct);
                await db.ExerciseSecondaryMuscles.ExecuteDeleteAsync(ct);
                await db.Exercises.ExecuteDeleteAsync(ct);
                await db.Settings.ExecuteDeleteAsync(ct);

                db.Exercises.AddRange(data.Exercises);
                db.ExerciseSecondaryMuscles.AddRange(data.ExerciseSecondaryMuscles);
                db.ExerciseMedia.AddRange(data.ExerciseMedia);
                db.Programs.AddRange(data.Programs);
                db.Templates.AddRange(data.Templates);
                db.TemplateVersions.AddRange(data.TemplateVersions);
                db.TemplateExercises.AddRange(data.TemplateExercises);
                db.Sessions.AddRange(data.Sessions);
                db.SessionExercises.AddRange(data.SessionExercises);
                db.SessionSets.AddRange(data.SessionSets);
                db.PersonalRecords.AddRange(data.PersonalRecords);
                if (data.Settings is not null) db.Settings.Add(data.Settings);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }

            // 5) Troca a pasta de mídias do usuário pela do backup.
            SwapUserMedia(staging);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }

        // 6) Atualiza a biblioteca (backups antigos) e recalcula dados derivados.
        await using (var db = await factory.CreateDbContextAsync(ct))
            await seeder.SeedAsync(db, ct);
        await personalRecords.RebuildAllAsync(ct);
        settings.Invalidate();
    }

    private async Task<(BackupManifest Manifest, BackupData Data, IReadOnlyList<string> MediaEntries)> ReadAndValidateAsync(string filePath, CancellationToken ct)
    {
        if (!File.Exists(filePath))
            throw new BackupValidationException("Arquivo de backup não encontrado.");
        try
        {
            using var zip = ZipFile.OpenRead(filePath);
            var manifestEntry = zip.GetEntry(ManifestEntry) ?? throw new BackupValidationException("O arquivo não é um backup do GymTrack (manifesto ausente).");
            var manifest = await ReadJsonAsync<BackupManifest>(manifestEntry, ct)
                           ?? throw new BackupValidationException("Manifesto do backup inválido.");
            if (manifest.Format != FormatName)
                throw new BackupValidationException("O arquivo não é um backup do GymTrack.");
            if (manifest.FormatVersion < 1)
                throw new BackupValidationException("Versão de backup inválida.");
            if (manifest.FormatVersion > CurrentFormatVersion)
                throw new BackupValidationException($"Este backup foi criado por uma versão mais nova do GymTrack (formato {manifest.FormatVersion}). Atualize o aplicativo para restaurá-lo.");

            var dataEntry = zip.GetEntry(DataEntry) ?? throw new BackupValidationException("O backup está incompleto (dados ausentes).");
            byte[] bytes;
            await using (var stream = await dataEntry.OpenAsync(ct))
            using (var memory = new MemoryStream())
            {
                await stream.CopyToAsync(memory, ct);
                bytes = memory.ToArray();
            }
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), manifest.DataSha256, StringComparison.OrdinalIgnoreCase))
                throw new BackupValidationException("O backup está corrompido (falha na verificação de integridade).");

            var data = (BackupData?)JsonSerializer.Deserialize(bytes, JsonOptions.GetTypeInfo(typeof(BackupData)))
                       ?? throw new BackupValidationException("Os dados do backup são inválidos.");
            ValidateIntegrity(data);

            var mediaEntries = zip.Entries
                .Where(e => e.FullName.StartsWith(MediaPrefix + MediaPaths.UserFolder + "/", StringComparison.Ordinal) && e.Length > 0)
                .Select(e => e.FullName)
                .ToList();
            return (manifest, data, mediaEntries);
        }
        catch (BackupValidationException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or NotSupportedException)
        {
            throw new BackupValidationException("Não foi possível ler o arquivo de backup. Verifique se o arquivo está completo e é um backup do GymTrack.", ex);
        }
    }

    /// <summary>Garante que todas as referências do backup são consistentes antes da restauração.</summary>
    internal static void ValidateIntegrity(BackupData d)
    {
        static HashSet<Guid> Ids<T>(IEnumerable<T> items, Func<T, Guid> id, string name)
        {
            var set = new HashSet<Guid>();
            foreach (var item in items)
                if (!set.Add(id(item)))
                    throw new BackupValidationException($"Backup inválido: identificador duplicado em {name}.");
            return set;
        }

        void Require(bool condition, string what)
        {
            if (!condition) throw new BackupValidationException($"Backup inválido: {what}.");
        }

        var groups = MuscleGroup.Defaults.Select(g => g.Id).ToHashSet();
        var exercises = Ids(d.Exercises, x => x.Id, "exercícios");
        var programs = Ids(d.Programs, x => x.Id, "programas");
        var templates = Ids(d.Templates, x => x.Id, "fichas");
        var versions = Ids(d.TemplateVersions, x => x.Id, "versões de fichas");
        Ids(d.TemplateExercises, x => x.Id, "exercícios das fichas");
        var sessions = Ids(d.Sessions, x => x.Id, "sessões");
        var sessionExercises = Ids(d.SessionExercises, x => x.Id, "exercícios das sessões");
        Ids(d.SessionSets, x => x.Id, "séries");
        Ids(d.ExerciseMedia, x => x.Id, "mídias");
        Ids(d.PersonalRecords, x => x.Id, "recordes");

        Require(d.Exercises.All(e => !string.IsNullOrWhiteSpace(e.Name) && groups.Contains(e.PrimaryMuscleGroupId)), "exercício sem nome ou grupo muscular");
        Require(d.ExerciseSecondaryMuscles.All(s => exercises.Contains(s.ExerciseId) && groups.Contains(s.MuscleGroupId)), "grupo muscular secundário inconsistente");
        Require(d.ExerciseMedia.All(m => exercises.Contains(m.ExerciseId) && !string.IsNullOrWhiteSpace(m.Path)), "mídia sem exercício");
        Require(d.Programs.Count(p => p.Status == ProgramStatus.Active) <= 1, "mais de um programa ativo");
        Require(d.Templates.All(t => programs.Contains(t.ProgramId)), "ficha sem programa");
        Require(d.TemplateVersions.All(v => templates.Contains(v.TemplateId)), "versão sem ficha");
        Require(d.TemplateExercises.All(e => versions.Contains(e.TemplateVersionId) && exercises.Contains(e.ExerciseId)), "exercício de ficha inconsistente");
        Require(d.Sessions.All(s => (s.ProgramId is null || programs.Contains(s.ProgramId.Value))
                                    && (s.TemplateId is null || templates.Contains(s.TemplateId.Value))
                                    && (s.TemplateVersionId is null || versions.Contains(s.TemplateVersionId.Value))), "sessão com origem inexistente");
        Require(d.SessionExercises.All(e => sessions.Contains(e.SessionId) && exercises.Contains(e.ExerciseId)), "exercício de sessão inconsistente");
        Require(d.SessionSets.All(s => sessionExercises.Contains(s.SessionExerciseId)), "série sem exercício");
        Require(d.PersonalRecords.All(p => exercises.Contains(p.ExerciseId) && sessions.Contains(p.SessionId)), "recorde inconsistente");
    }

    private void ExtractMedia(string filePath, IReadOnlyList<string> entries, string staging)
    {
        Directory.CreateDirectory(staging);
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(filePath);
        foreach (var name in entries)
        {
            var relative = name[MediaPrefix.Length..];
            var target = Path.GetFullPath(Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.Ordinal))
                throw new BackupValidationException("Backup inválido: caminho de mídia não permitido.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            zip.GetEntry(name)!.ExtractToFile(target, overwrite: true);
        }
    }

    private void SwapUserMedia(string staging)
    {
        var current = Path.Combine(options.MediaRootPath, MediaPaths.UserFolder);
        var incoming = Path.Combine(staging, MediaPaths.UserFolder);
        var old = Path.Combine(options.MediaRootPath, $".user-old-{Guid.NewGuid():N}");
        if (Directory.Exists(current)) Directory.Move(current, old);
        try
        {
            if (Directory.Exists(incoming)) Directory.Move(incoming, current);
            else Directory.CreateDirectory(current);
        }
        catch
        {
            if (Directory.Exists(old) && !Directory.Exists(current)) Directory.Move(old, current);
            throw;
        }
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, byte[] content, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await stream.WriteAsync(content, ct);
    }

    private static async Task<T?> ReadJsonAsync<T>(ZipArchiveEntry entry, CancellationToken ct) where T : class
    {
        await using var stream = await entry.OpenAsync(ct);
        return (T?)await JsonSerializer.DeserializeAsync(stream, JsonOptions.GetTypeInfo(typeof(T)), ct);
    }

    private static Dictionary<string, int> Counts(BackupData d, int media) => new()
    {
        ["exercises"] = d.Exercises.Count,
        ["programs"] = d.Programs.Count,
        ["templates"] = d.Templates.Count,
        ["templateVersions"] = d.TemplateVersions.Count,
        ["sessions"] = d.Sessions.Count,
        ["sets"] = d.SessionSets.Count,
        ["personalRecords"] = d.PersonalRecords.Count,
        ["media"] = media
    };

    private static string UniquePath(string folder, string baseName)
    {
        var path = Path.Combine(folder, baseName + ".zip");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{baseName}-{i}.zip");
        return path;
    }

    /// <summary>Remove navegações e propriedades calculadas das entidades: cada tabela é serializada de forma plana.</summary>
    private static void StripNavigationProperties(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object || typeInfo.Type.Namespace != typeof(Exercise).Namespace) return;
        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
        {
            var property = typeInfo.Properties[i];
            if (property.Set is null || IsEntityType(property.PropertyType))
                typeInfo.Properties.RemoveAt(i);
        }
    }

    private static bool IsEntityType(Type type)
    {
        var entityNamespace = typeof(Exercise).Namespace;
        if (type.IsClass && type != typeof(string) && type.Namespace == entityNamespace) return true;
        return type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type)
               && type.GetGenericArguments() is [var element] && element.Namespace == entityNamespace;
    }
}
