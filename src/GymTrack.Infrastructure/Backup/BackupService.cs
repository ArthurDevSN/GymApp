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
using GymTrack.Application.Sync;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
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

    /// <summary>Última migração do banco que gerou o backup.</summary>
    public string SchemaVersion { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
    public string DataSha256 { get; set; } = "";
    public Dictionary<string, int> Counts { get; set; } = [];

    /// <summary>Perfis do backup (formato 2 em diante), para a tela de restauração.</summary>
    public List<BackupProfileInfo> Profiles { get; set; } = [];
}

internal sealed class BackupProfileInfo
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsSample { get; set; }
}

/// <summary>Conteúdo do backup: uma lista por tabela (entidades sem propriedades de navegação).</summary>
internal sealed class BackupData
{
    public List<Profile> Profiles { get; set; } = [];
    public List<ProfileSettings> ProfileSettings { get; set; } = [];
    public List<ProfileExerciseState> ProfileExerciseStates { get; set; } = [];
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

    /// <summary>Peso e gordura corporal (formato 3 em diante; vazio nos backups anteriores). Composição e observações desde o 5.</summary>
    public List<BodyMeasurement> BodyMeasurements { get; set; } = [];

    /// <summary>Medidas corporais (formato 5 em diante).</summary>
    public List<BodyCircumference> BodyCircumferences { get; set; } = [];

    /// <summary>Fotos de evolução (formato 5 em diante); os arquivos vão em media/user.</summary>
    public List<ProgressPhoto> ProgressPhotos { get; set; } = [];

    /// <summary>Atividade diária por fonte (formato 6 em diante).</summary>
    public List<DailyHealthValue> DailyHealthValues { get; set; } = [];

    /// <summary>Atividades físicas fora da musculação (formato 6 em diante).</summary>
    public List<ActivitySession> ActivitySessions { get; set; } = [];

    /// <summary>Registro das importações (formato 6 em diante).</summary>
    public List<ImportBatch> ImportBatches { get; set; } = [];

    /// <summary>
    /// Ligações com plataformas de saúde (formato 6 em diante). Valem só no aparelho de origem: restauradas em outro
    /// aparelho, ficam inativas até serem refeitas.
    /// </summary>
    public List<HealthConnection> HealthConnections { get; set; } = [];

    /// <summary>Alimentos: os personalizados de cada perfil e os da biblioteca (formato 7 em diante).</summary>
    public List<Food> Foods { get; set; } = [];

    /// <summary>Favoritos e arquivados de alimentos de cada perfil (formato 7 em diante).</summary>
    public List<ProfileFoodState> ProfileFoodStates { get; set; } = [];

    /// <summary>Diário alimentar, com a cópia dos valores de cada alimento (formato 7 em diante).</summary>
    public List<FoodEntry> FoodEntries { get; set; } = [];

    /// <summary>Refeições favoritas (formato 7 em diante).</summary>
    public List<FavoriteMeal> FavoriteMeals { get; set; } = [];

    public List<FavoriteMealItem> FavoriteMealItems { get; set; } = [];

    /// <summary>Hidratação (formato 7 em diante).</summary>
    public List<WaterEntry> WaterEntries { get; set; } = [];

    /// <summary>Ciclos de treinamento (formato 8 em diante).</summary>
    public List<TrainingCycle> TrainingCycles { get; set; } = [];

    /// <summary>Fases dos ciclos (formato 8 em diante).</summary>
    public List<TrainingCyclePhase> TrainingCyclePhases { get; set; } = [];

    /// <summary>Lembretes locais (formato 9 em diante).</summary>
    public List<Reminder> Reminders { get; set; } = [];

    /// <summary>Estado do aparelho (no formato 1, a linha única de configurações com as preferências).</summary>
    public DeviceSettings? Settings { get; set; }
}

/// <summary>Campos do formato 1 que viraram camada pessoal: lidos do mesmo data.json para a conversão.</summary>
internal sealed class LegacyBackupData
{
    public List<LegacyExercise> Exercises { get; set; } = [];
    public LegacySettings? Settings { get; set; }
}

internal sealed class LegacyExercise
{
    public Guid Id { get; set; }
    public bool IsFavorite { get; set; }
    public string? Notes { get; set; }
    public int? DefaultRestSeconds { get; set; }
    public bool IsArchived { get; set; }
}

/// <summary>Preferências pessoais da linha única de configurações do formato 1 (padrões iguais aos de então).</summary>
internal sealed class LegacySettings
{
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;
    public WeightUnit WeightUnit { get; set; } = WeightUnit.Kg;
    public int DefaultRestSeconds { get; set; } = 90;
    public bool AutoStartRestTimer { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;
    public bool VibrationEnabled { get; set; } = true;
    public bool NotificationsEnabled { get; set; } = true;
    public bool HapticsEnabled { get; set; } = true;
    public bool KeepScreenOn { get; set; } = true;
    public bool ShowRpe { get; set; }
    public bool ShowRir { get; set; }
    public decimal WeightIncrementKg { get; set; } = 2.5m;
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BackupData))]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(LegacyBackupData))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;

/// <summary>
/// Backup completo em .zip, com todos os perfis: manifest.json (formato, versão, integridade e perfis),
/// data.json (todas as tabelas) e media/ (imagens importadas e fotos de perfil). A restauração valida tudo antes
/// de tocar no banco e substitui os dados de todos os perfis em uma única transação.
/// Formatos: 1 = antes dos perfis (convertido com as mesmas regras da migração AddProfiles: tudo vai para o
/// Perfil principal); 2 = perfis; 3 = perfis e peso; 4 = metas; 5 = medidas, fotos e composição corporal; 6 = atividade
/// diária; 7 = alimentação e água; 8 = grupos de exercícios, substituições, calculadoras e ciclos. Um app antigo
/// recusa um formato mais novo em vez de perder dados.
/// </summary>
public sealed class BackupService(
    IDbContextFactory<GymTrackDbContext> factory,
    StorageOptions options,
    IMediaStorage mediaStorage,
    IClock clock,
    ExerciseLibrarySeeder seeder,
    PersonalRecordService personalRecords,
    SettingsService settings,
    SyncSecrets syncSecrets) : IBackupService
{
    public const string FormatName = "GymTrack.Backup";
    /// <summary>
    /// 1: antes dos perfis · 2: perfis · 3: peso e gordura · 4: experiência e metas diárias do perfil ·
    /// 5: medidas corporais, fotos de evolução, composição corporal e observações do peso ·
    /// 6: atividade diária, atividades físicas, registro de importações e ligações com plataformas de saúde ·
    /// 7: alimentos, diário alimentar, refeições favoritas e hidratação ·
    /// 8: grupos de exercícios (superset, bi-set…), substituições no treino, calculadoras de aquecimento e de anilhas e
    /// ciclos de treinamento ·
    /// 9: cartões da tela inicial (ordem, visibilidade e indicadores do resumo) e lembretes locais.
    /// Um app mais antigo recusa backups de formato mais novo (não descarta em silêncio os dados que não conhece).
    /// </summary>
    public const int CurrentFormatVersion = 9;

    /// <summary>Nome do perfil que recebe os dados de antes dos perfis (igual ao da migração AddProfiles).</summary>
    public const string MainProfileName = "Perfil principal";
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

        // Exceção explícita ao filtro de perfil: o backup leva todos os perfis (D10).
        var data = new BackupData
        {
            Profiles = await db.Profiles.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ProfileSettings = await db.ProfileSettings.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ProfileExerciseStates = await db.ProfileExerciseStates.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Exercises = await db.Exercises.IgnoreQueryFilters().IgnoreAutoIncludes().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ExerciseSecondaryMuscles = await db.ExerciseSecondaryMuscles.AsNoTracking().OrderBy(x => x.ExerciseId).ThenBy(x => x.MuscleGroupId).ToListAsync(ct),
            ExerciseMedia = await db.ExerciseMedia.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Programs = await db.Programs.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Templates = await db.Templates.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TemplateVersions = await db.TemplateVersions.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TemplateExercises = await db.TemplateExercises.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Sessions = await db.Sessions.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            SessionExercises = await db.SessionExercises.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            SessionSets = await db.SessionSets.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            PersonalRecords = await db.PersonalRecords.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            BodyMeasurements = await db.BodyMeasurements.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            BodyCircumferences = await db.BodyCircumferences.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ProgressPhotos = await db.ProgressPhotos.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            DailyHealthValues = await db.DailyHealthValues.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ActivitySessions = await db.ActivitySessions.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ImportBatches = await db.ImportBatches.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            HealthConnections = await db.HealthConnections.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Foods = await db.Foods.IgnoreQueryFilters().IgnoreAutoIncludes().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            ProfileFoodStates = await db.ProfileFoodStates.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            FoodEntries = await db.FoodEntries.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            FavoriteMeals = await db.FavoriteMeals.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            FavoriteMealItems = await db.FavoriteMealItems.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            WaterEntries = await db.WaterEntries.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TrainingCycles = await db.TrainingCycles.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            TrainingCyclePhases = await db.TrainingCyclePhases.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
            Reminders = await db.Reminders.IgnoreQueryFilters().AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct),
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
            Counts = Counts(data, mediaFiles.Count),
            Profiles = data.Profiles.Select(p => new BackupProfileInfo { Id = p.Id, Name = p.Name, IsSample = p.IsSample }).ToList()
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
            data.Programs.Count, data.Templates.Count, data.Sessions.Count, data.SessionSets.Count, data.Exercises.Count, mediaEntries.Count,
            data.BodyMeasurements.Count,
            data.Profiles.OrderBy(p => p.IsSample).ThenBy(p => p.CreatedAt).Select(p => p.Name).ToList(),
            data.BodyCircumferences.Select(c => (c.ProfileId, c.MeasuredOn)).Distinct().Count(),
            data.ProgressPhotos.Count,
            data.DailyHealthValues.Select(v => (v.ProfileId, v.Date)).Distinct().Count(),
            data.ActivitySessions.Count,
            data.FoodEntries.Select(e => (e.ProfileId, e.Date)).Distinct().Count(),
            data.Foods.Count(f => f.OwnerProfileId is not null),
            data.WaterEntries.Select(e => (e.ProfileId, e.Date)).Distinct().Count(),
            data.TrainingCycles.Count);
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

            // 4) Substitui os dados de todos os perfis em uma única transação: qualquer falha desfaz tudo.
            await using (var db = (await factory.CreateDbContextAsync(ct)).ForAllProfiles())
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                // A sincronização fica fora do backup (exceção à invariante 7): restaurar a desliga em todos os perfis.
                // Ao religar, a pessoa escolhe se valem os dados do aparelho ou os da conta (docs/sincronizacao.md).
                await db.SyncPendingDocuments.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.SyncDocStates.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.SyncLinks.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.PersonalRecords.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.BodyMeasurements.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.BodyCircumferences.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ProgressPhotos.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.DailyHealthValues.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ActivitySessions.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ImportBatches.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.HealthConnections.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.FoodEntries.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.FavoriteMealItems.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.FavoriteMeals.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.WaterEntries.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ProfileFoodStates.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Foods.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Reminders.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.TrainingCyclePhases.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.TrainingCycles.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.SessionSets.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.SessionExercises.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Sessions.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.TemplateExercises.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.TemplateVersions.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Templates.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Programs.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ProfileExerciseStates.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ProfileSettings.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ExerciseMedia.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.ExerciseSecondaryMuscles.ExecuteDeleteAsync(ct);
                await db.Exercises.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
                await db.Profiles.ExecuteDeleteAsync(ct);
                await db.Settings.ExecuteDeleteAsync(ct);

                db.Profiles.AddRange(data.Profiles);
                db.ProfileSettings.AddRange(data.ProfileSettings);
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
                db.BodyMeasurements.AddRange(data.BodyMeasurements);
                db.BodyCircumferences.AddRange(data.BodyCircumferences);
                db.ProgressPhotos.AddRange(data.ProgressPhotos);
                db.DailyHealthValues.AddRange(data.DailyHealthValues);
                db.ActivitySessions.AddRange(data.ActivitySessions);
                db.ImportBatches.AddRange(data.ImportBatches);
                db.HealthConnections.AddRange(data.HealthConnections);
                db.ProfileExerciseStates.AddRange(data.ProfileExerciseStates);
                db.Foods.AddRange(data.Foods);
                db.ProfileFoodStates.AddRange(data.ProfileFoodStates);
                db.FavoriteMeals.AddRange(data.FavoriteMeals);
                db.FavoriteMealItems.AddRange(data.FavoriteMealItems);
                db.FoodEntries.AddRange(data.FoodEntries);
                db.WaterEntries.AddRange(data.WaterEntries);
                db.TrainingCycles.AddRange(data.TrainingCycles);
                db.TrainingCyclePhases.AddRange(data.TrainingCyclePhases);
                db.Reminders.AddRange(data.Reminders);
                if (data.Settings is not null) db.Settings.Add(data.Settings);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            await ForgetSyncKeysAsync();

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
        await personalRecords.RebuildAllProfilesAsync(ct);
        settings.Invalidate();
    }

    /// <summary>
    /// A sincronização desligada pela restauração não deixa a chave das contas no cofre do aparelho. Falhar aqui não
    /// desfaz a restauração: a chave que sobrar não é usada (nenhum vínculo aponta para ela).
    /// </summary>
    private async Task ForgetSyncKeysAsync()
    {
        try
        {
            await syncSecrets.RemoveAllAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Sincronização: chaves não removidas do cofre ({ex.GetType().Name}).");
        }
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
            if (manifest.FormatVersion == 1)
            {
                var legacy = (LegacyBackupData?)JsonSerializer.Deserialize(bytes, JsonOptions.GetTypeInfo(typeof(LegacyBackupData)))
                             ?? throw new BackupValidationException("Os dados do backup são inválidos.");
                ConvertFormat1(data, legacy, manifest.CreatedAtUtc);
            }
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

    /// <summary>
    /// Formato 1 (antes dos perfis) → formato 2, com as mesmas regras da migração AddProfiles: um Perfil principal
    /// recebe tudo; preferências e camada pessoal do catálogo saem das colunas antigas; personalizados e imagens
    /// importadas ganham dono; a imagem importada escolhida vira a preferida do perfil e a da biblioteca volta a
    /// ser a imagem padrão do exercício.
    /// </summary>
    internal static void ConvertFormat1(BackupData data, LegacyBackupData legacy, DateTime createdAtUtc)
    {
        var main = new Profile { Name = MainProfileName, CreatedAt = createdAtUtc, UpdatedAt = createdAtUtc };
        var id = main.Id;
        data.Profiles = [main];
        foreach (var x in data.Programs) x.ProfileId = id;
        foreach (var x in data.Templates) x.ProfileId = id;
        foreach (var x in data.TemplateVersions) x.ProfileId = id;
        foreach (var x in data.TemplateExercises) x.ProfileId = id;
        foreach (var x in data.Sessions) x.ProfileId = id;
        foreach (var x in data.SessionExercises) x.ProfileId = id;
        foreach (var x in data.SessionSets) x.ProfileId = id;
        foreach (var x in data.PersonalRecords) x.ProfileId = id;

        var custom = data.Exercises.Where(e => e.IsCustom).Select(e => e.Id).ToHashSet();
        foreach (var e in data.Exercises.Where(e => e.IsCustom)) e.OwnerProfileId = id;
        foreach (var m in data.ExerciseMedia.Where(m => m.Source == MediaSource.UserImported || custom.Contains(m.ExerciseId)))
            m.OwnerProfileId = id;

        var old = legacy.Settings ?? new LegacySettings();
        data.ProfileSettings =
        [
            new ProfileSettings
            {
                ProfileId = id,
                Theme = old.Theme,
                WeightUnit = old.WeightUnit,
                DefaultRestSeconds = old.DefaultRestSeconds,
                AutoStartRestTimer = old.AutoStartRestTimer,
                SoundEnabled = old.SoundEnabled,
                VibrationEnabled = old.VibrationEnabled,
                NotificationsEnabled = old.NotificationsEnabled,
                HapticsEnabled = old.HapticsEnabled,
                KeepScreenOn = old.KeepScreenOn,
                ShowRpe = old.ShowRpe,
                ShowRir = old.ShowRir,
                WeightIncrementKg = old.WeightIncrementKg,
                FirstDayOfWeek = old.FirstDayOfWeek,
                UpdatedAt = data.Settings?.UpdatedAt ?? createdAtUtc
            }
        ];

        var exercises = data.Exercises.ToDictionary(e => e.Id);
        var media = data.ExerciseMedia.ToLookup(m => m.ExerciseId);
        data.ProfileExerciseStates = [];
        foreach (var e in legacy.Exercises.Where(e => exercises.ContainsKey(e.Id)))
        {
            var imported = media[e.Id].Where(m => m.IsPrimary && m.Source == MediaSource.UserImported)
                .OrderByDescending(m => m.CreatedAt).FirstOrDefault();
            if (!e.IsFavorite && e.Notes is null && e.DefaultRestSeconds is null && !e.IsArchived && imported is null) continue;
            data.ProfileExerciseStates.Add(new ProfileExerciseState
            {
                ProfileId = id,
                ExerciseId = e.Id,
                IsFavorite = e.IsFavorite,
                Notes = e.Notes,
                DefaultRestSeconds = e.DefaultRestSeconds,
                IsArchived = e.IsArchived,
                PreferredMediaId = imported?.Id,
                UpdatedAt = exercises[e.Id].UpdatedAt
            });
        }

        foreach (var m in data.ExerciseMedia.Where(m => m.IsPrimary && m.Source == MediaSource.UserImported))
            m.IsPrimary = false;
        foreach (var group in media.Where(g => !g.Any(m => m.IsPrimary)))
        {
            var fallback = group.Where(m => m.Source != MediaSource.UserImported)
                .OrderBy(m => m.Source == MediaSource.Bundled ? 0 : 1).ThenByDescending(m => m.CreatedAt).FirstOrDefault();
            if (fallback is not null) fallback.IsPrimary = true;
        }

        data.Settings ??= new DeviceSettings { UpdatedAt = createdAtUtc };
        data.Settings.ActiveProfileId = id;
        data.Settings.AskProfileOnStart = false;
        data.Settings.ShowProfilesIntro = true;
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
        var profiles = Ids(d.Profiles, x => x.Id, "perfis");
        Require(profiles.Count > 0, "nenhum perfil");
        Require(d.Profiles.All(p => !string.IsNullOrWhiteSpace(p.Name)), "perfil sem nome");
        Require(d.Profiles.All(p => Enum.IsDefined(p.Goal) && Enum.IsDefined(p.ExperienceLevel) && Enum.IsDefined(p.BiologicalSex)), "dados do perfil inválidos");
        Require(d.ProfileSettings.All(s => !s.InvalidGoals().Any()), "meta diária fora da faixa aceita");
        Require(d.ProfileSettings.All(s => DashboardLayout.IsValid(s.DashboardCards, s.DashboardIndicators)), "cartões da tela inicial inválidos");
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

        Ids(d.ProfileSettings, x => x.Id, "configurações dos perfis");
        Ids(d.ProfileExerciseStates, x => x.Id, "dados pessoais dos exercícios");
        Ids(d.BodyMeasurements, x => x.Id, "medições corporais");
        Ids(d.BodyCircumferences, x => x.Id, "medidas corporais");
        Ids(d.ProgressPhotos, x => x.Id, "fotos de evolução");
        Ids(d.DailyHealthValues, x => x.Id, "atividade diária");
        Ids(d.ActivitySessions, x => x.Id, "atividades físicas");
        Ids(d.ImportBatches, x => x.Id, "registro de importações");
        Ids(d.HealthConnections, x => x.Id, "ligações com plataformas de saúde");
        var foods = Ids(d.Foods, x => x.Id, "alimentos");
        Ids(d.ProfileFoodStates, x => x.Id, "dados pessoais dos alimentos");
        Ids(d.FoodEntries, x => x.Id, "diário alimentar");
        var favoriteMeals = Ids(d.FavoriteMeals, x => x.Id, "refeições favoritas");
        Ids(d.FavoriteMealItems, x => x.Id, "itens das refeições favoritas");
        Ids(d.WaterEntries, x => x.Id, "hidratação");
        var cycles = Ids(d.TrainingCycles, x => x.Id, "ciclos de treinamento");
        Ids(d.TrainingCyclePhases, x => x.Id, "fases dos ciclos");
        Ids(d.Reminders, x => x.Id, "lembretes");
        Require(d.Exercises.All(e => !string.IsNullOrWhiteSpace(e.Name) && groups.Contains(e.PrimaryMuscleGroupId)), "exercício sem nome ou grupo muscular");
        Require(d.ExerciseSecondaryMuscles.All(s => exercises.Contains(s.ExerciseId) && groups.Contains(s.MuscleGroupId)), "grupo muscular secundário inconsistente");
        Require(d.ExerciseMedia.All(m => exercises.Contains(m.ExerciseId) && !string.IsNullOrWhiteSpace(m.Path)), "mídia sem exercício");
        Require(d.Programs.Where(p => p.Status == ProgramStatus.Active).GroupBy(p => p.ProfileId).All(g => g.Count() <= 1), "mais de um programa ativo no mesmo perfil");
        Require(d.Templates.All(t => programs.Contains(t.ProgramId)), "ficha sem programa");
        Require(d.TemplateVersions.All(v => templates.Contains(v.TemplateId)), "versão sem ficha");
        Require(d.TemplateExercises.All(e => versions.Contains(e.TemplateVersionId) && exercises.Contains(e.ExerciseId)), "exercício de ficha inconsistente");
        // Grupos (superset, bi-set…) e substituições: números positivos e nome do substituído dentro do limite da coluna.
        Require(d.TemplateExercises.All(e => e.GroupNumber is null or >= 1)
                && d.SessionExercises.All(e => e.GroupNumber is null or >= 1
                                               && (e.ReplacedExerciseName is null || e.ReplacedExerciseName.Length <= 100)
                                               && (e.ReplacedExerciseId is null) == (e.ReplacedExerciseName is null)), "grupo ou substituição de exercício inválido");
        Require(d.ProfileSettings.All(s => !s.InvalidLoadingTools().Any()), "configuração das calculadoras inválida");
        Require(d.Sessions.All(s => (s.ProgramId is null || programs.Contains(s.ProgramId.Value))
                                    && (s.TemplateId is null || templates.Contains(s.TemplateId.Value))
                                    && (s.TemplateVersionId is null || versions.Contains(s.TemplateVersionId.Value))), "sessão com origem inexistente");
        Require(d.SessionExercises.All(e => sessions.Contains(e.SessionId) && exercises.Contains(e.ExerciseId)), "exercício de sessão inconsistente");
        Require(d.SessionSets.All(s => sessionExercises.Contains(s.SessionExerciseId)), "série sem exercício");
        Require(d.PersonalRecords.All(p => exercises.Contains(p.ExerciseId) && sessions.Contains(p.SessionId)), "recorde inconsistente");
        // Mesmas regras das restrições da tabela BodyMeasurements.
        Require(d.BodyMeasurements.All(m => (m.WeightKg is not null || m.BodyFatPercent is not null || m.LeanMassKg is not null
                                             || m.FatMassKg is not null || m.MuscleMassKg is not null)
                                            && (m.WeightKg is null or (> 0 and <= 1000))
                                            && (m.BodyFatPercent is null or (>= 0 and <= 100))
                                            && (m.LeanMassKg is null or (> 0 and <= 1000))
                                            && (m.FatMassKg is null or (> 0 and <= 1000))
                                            && (m.MuscleMassKg is null or (> 0 and <= 1000))
                                            && (m.Notes is null || m.Notes.Length <= BodyMeasurement.NotesMaxLength)
                                            && (m.Source is >= DataSource.Manual and <= DataSource.SamsungHealth)), "medição corporal inválida");
        Require(d.BodyMeasurements.Where(m => m.ExternalId is not null).GroupBy(m => (m.ProfileId, m.Source, m.ExternalId))
            .All(g => g.Count() == 1), "medição corporal importada em duplicidade");
        // Mesmas regras das restrições de BodyCircumferences e ProgressPhotos.
        Require(d.BodyCircumferences.All(c => c.ValueCm is > 0 and <= 400 && Enum.IsDefined(c.Site)
                                              && c.Source is >= DataSource.Manual and <= DataSource.SamsungHealth), "medida corporal inválida");
        Require(d.BodyCircumferences.Where(c => c.Source == DataSource.Manual).GroupBy(c => (c.ProfileId, c.MeasuredOn, c.Site)).All(g => g.Count() == 1)
                && d.BodyCircumferences.Where(c => c.ExternalId is not null).GroupBy(c => (c.ProfileId, c.Source, c.ExternalId)).All(g => g.Count() == 1),
            "medida corporal em duplicidade");
        Require(d.ProgressPhotos.All(p => Enum.IsDefined(p.Category) && MediaPaths.IsUserMedia(p.FilePath)
                                          && p.FilePath.Length <= ProgressPhoto.FilePathMaxLength
                                          && (p.Notes is null || p.Notes.Length <= ProgressPhoto.NotesMaxLength)), "foto de evolução inválida");

        // Mesmas regras das restrições de DailyHealthValues, ActivitySessions, ImportBatches e HealthConnections.
        static bool KnownSource(DataSource s) => s is >= DataSource.Manual and <= DataSource.SamsungHealth;
        Require(d.DailyHealthValues.All(v => Enum.IsDefined(v.Metric) && KnownSource(v.Source) && v.Value is >= 0 and <= 500_000
                                             && (v.Origin is null || v.Origin.Length <= DailyHealthValue.OriginMaxLength)), "atividade diária inválida");
        Require(d.DailyHealthValues.GroupBy(v => (v.ProfileId, v.Date, v.Metric, v.Source)).All(g => g.Count() == 1), "atividade diária em duplicidade");
        Require(d.ActivitySessions.All(a => a.EndedAt >= a.StartedAt && Enum.IsDefined(a.Kind) && KnownSource(a.Source)
                                            && (a.DistanceMeters is null or (>= 0 and <= 1_000_000))
                                            && (a.ActiveEnergyKcal is null or (>= 0 and <= 20_000))
                                            && (a.Steps is null or (>= 0 and <= 200_000))
                                            && (a.AverageHeartRate is null or (>= 20 and <= 250))
                                            && (a.Title is null || a.Title.Length <= ActivitySession.TitleMaxLength)
                                            && (a.Notes is null || a.Notes.Length <= ActivitySession.NotesMaxLength)), "atividade física inválida");
        Require(d.ActivitySessions.Where(a => a.ExternalId is not null).GroupBy(a => (a.ProfileId, a.Source, a.ExternalId)).All(g => g.Count() == 1),
            "atividade física importada em duplicidade");
        Require(d.ImportBatches.All(b => KnownSource(b.Source) && Enum.IsDefined(b.Kind) && Enum.IsDefined(b.Status)
                                         && (b.Message is null || b.Message.Length <= ImportBatch.MessageMaxLength)), "registro de importação inválido");
        Require(d.HealthConnections.All(c => c.Provider is DataSource.HealthConnect or DataSource.HealthKit
                                             && !string.IsNullOrWhiteSpace(c.DeviceInstallationId)
                                             && c.DeviceInstallationId.Length <= HealthConnection.DeviceIdMaxLength)
                && d.HealthConnections.GroupBy(c => (c.ProfileId, c.Provider)).All(g => g.Count() == 1)
                && d.HealthConnections.GroupBy(c => (c.Provider, c.DeviceInstallationId)).All(g => g.Count() == 1),
            "ligação com plataforma de saúde inválida");

        // Mesmas regras das restrições de Foods, FoodEntries, FavoriteMealItems e WaterEntries (e de FoodRules).
        static bool Nutrients(decimal energy, decimal? protein, decimal? carbs, decimal? fat, decimal? fiber) =>
            FoodRules.IsValidEnergy(energy) && FoodRules.IsValidNutrient(protein) && FoodRules.IsValidNutrient(carbs)
            && FoodRules.IsValidNutrient(fat) && FoodRules.IsValidNutrient(fiber);
        Require(d.Foods.All(f => !string.IsNullOrWhiteSpace(f.Name) && f.Name.Length <= Food.NameMaxLength
                                 && (f.Description is null || f.Description.Length <= Food.DescriptionMaxLength)
                                 && (f.SeedKey is null || f.SeedKey.Length <= Food.SeedKeyMaxLength)
                                 && (f.OwnerProfileId is null) != (f.SeedKey is null)
                                 && Enum.IsDefined(f.Unit) && Enum.IsDefined(f.Category) && FoodRules.IsValidAmount(f.ReferenceAmount)
                                 && Nutrients(f.EnergyKcal, f.ProteinG, f.CarbsG, f.FatG, f.FiberG)), "alimento inválido");
        Require(d.Foods.Where(f => f.SeedKey is not null).GroupBy(f => f.SeedKey).All(g => g.Count() == 1), "alimento da biblioteca em duplicidade");
        Require(d.FoodEntries.All(e => foods.Contains(e.FoodId) && Enum.IsDefined(e.Meal) && Enum.IsDefined(e.Unit)
                                       && !string.IsNullOrWhiteSpace(e.FoodName) && e.FoodName.Length <= Food.NameMaxLength
                                       && FoodRules.IsValidAmount(e.Quantity) && FoodRules.IsValidAmount(e.ReferenceAmount)
                                       && Nutrients(e.ReferenceEnergyKcal, e.ReferenceProteinG, e.ReferenceCarbsG, e.ReferenceFatG, e.ReferenceFiberG)),
            "registro do diário alimentar inválido");
        Require(d.FavoriteMeals.All(m => !string.IsNullOrWhiteSpace(m.Name) && m.Name.Length <= FavoriteMeal.NameMaxLength && Enum.IsDefined(m.Meal))
                && d.FavoriteMealItems.All(i => favoriteMeals.Contains(i.FavoriteMealId) && foods.Contains(i.FoodId) && FoodRules.IsValidAmount(i.Quantity)),
            "refeição favorita inválida");
        Require(d.WaterEntries.All(w => HydrationRules.IsValidAmount(w.AmountMl)), "registro de hidratação inválido");
        Require(d.ProfileFoodStates.All(s => foods.Contains(s.FoodId))
                && d.ProfileFoodStates.GroupBy(s => (s.ProfileId, s.FoodId)).All(g => g.Count() == 1), "dados pessoais de alimento inconsistentes");

        // Mesmas regras das restrições de TrainingCycles e TrainingCyclePhases (e de CyclePlanner).
        Require(d.TrainingCycles.All(c => !string.IsNullOrWhiteSpace(c.Name) && c.Name.Length <= TrainingCycle.NameMaxLength
                                          && (c.Notes is null || c.Notes.Length <= TrainingCycle.NotesMaxLength)
                                          && (c.EndedOn is null || c.EndedOn >= c.StartDate))
                && d.TrainingCyclePhases.All(x => cycles.Contains(x.CycleId) && Enum.IsDefined(x.Kind)
                                                  && x.Weeks is >= 1 and <= TrainingCyclePhase.MaxWeeks
                                                  && (x.Notes is null || x.Notes.Length <= TrainingCyclePhase.NotesMaxLength)
                                                  && (x.ProgramId is null || programs.Contains(x.ProgramId.Value)))
                && d.TrainingCyclePhases.GroupBy(x => x.CycleId).All(g => g.Count() <= CyclePlanner.MaxPhases
                                                                         && g.Sum(x => x.Weeks) <= CyclePlanner.MaxTotalWeeks),
            "ciclo de treinamento inválido");

        // Mesmas regras das restrições de Reminders (e de ReminderRules): um por tipo e perfil; na alimentação, um por refeição.
        Require(d.Reminders.All(ReminderRules.IsValid)
                && d.Reminders.GroupBy(r => (r.ProfileId, r.Kind, r.Meal)).All(g => g.Count() == 1), "lembrete inválido");

        // Perfis: cada linha pessoal tem um dono existente, e os filhos ficam no perfil do pai.
        static bool Owned<T>(IEnumerable<T> rows, HashSet<Guid> profiles) where T : IProfileOwned => rows.All(r => profiles.Contains(r.ProfileId));
        Require(Owned(d.Programs, profiles) && Owned(d.Templates, profiles) && Owned(d.TemplateVersions, profiles)
                && Owned(d.TemplateExercises, profiles) && Owned(d.Sessions, profiles) && Owned(d.SessionExercises, profiles)
                && Owned(d.SessionSets, profiles) && Owned(d.PersonalRecords, profiles)
                && Owned(d.ProfileSettings, profiles) && Owned(d.ProfileExerciseStates, profiles)
                && Owned(d.BodyMeasurements, profiles) && Owned(d.BodyCircumferences, profiles)
                && Owned(d.ProgressPhotos, profiles) && Owned(d.DailyHealthValues, profiles)
                && Owned(d.ActivitySessions, profiles) && Owned(d.ImportBatches, profiles)
                && Owned(d.HealthConnections, profiles) && Owned(d.ProfileFoodStates, profiles)
                && Owned(d.FoodEntries, profiles) && Owned(d.FavoriteMeals, profiles)
                && Owned(d.FavoriteMealItems, profiles) && Owned(d.WaterEntries, profiles)
                && Owned(d.TrainingCycles, profiles) && Owned(d.TrainingCyclePhases, profiles)
                && Owned(d.Reminders, profiles), "registro sem perfil");
        Require(d.Exercises.All(e => e.OwnerProfileId is null || profiles.Contains(e.OwnerProfileId.Value))
                && d.ExerciseMedia.All(m => m.OwnerProfileId is null || profiles.Contains(m.OwnerProfileId.Value))
                && d.Foods.All(f => f.OwnerProfileId is null || profiles.Contains(f.OwnerProfileId.Value)), "exercício, mídia ou alimento de perfil inexistente");
        Require(d.ProfileSettings.GroupBy(s => s.ProfileId).All(g => g.Count() == 1), "configurações duplicadas de um perfil");
        Require(d.ProfileExerciseStates.All(s => exercises.Contains(s.ExerciseId))
                && d.ProfileExerciseStates.GroupBy(s => (s.ProfileId, s.ExerciseId)).All(g => g.Count() == 1), "dados pessoais de exercício inconsistentes");

        var programProfile = d.Programs.ToDictionary(x => x.Id, x => x.ProfileId);
        var templateProfile = d.Templates.ToDictionary(x => x.Id, x => x.ProfileId);
        var versionProfile = d.TemplateVersions.ToDictionary(x => x.Id, x => x.ProfileId);
        var sessionProfile = d.Sessions.ToDictionary(x => x.Id, x => x.ProfileId);
        var sessionExerciseProfile = d.SessionExercises.ToDictionary(x => x.Id, x => x.ProfileId);
        var mediaById = d.ExerciseMedia.ToDictionary(x => x.Id);
        var exerciseOwner = d.Exercises.ToDictionary(x => x.Id, x => x.OwnerProfileId);
        bool Visible(Guid exerciseId, Guid profileId) => exerciseOwner[exerciseId] is not { } owner || owner == profileId;
        var foodOwner = d.Foods.ToDictionary(x => x.Id, x => x.OwnerProfileId);
        var favoriteMealProfile = d.FavoriteMeals.ToDictionary(x => x.Id, x => x.ProfileId);
        var cycleProfile = d.TrainingCycles.ToDictionary(x => x.Id, x => x.ProfileId);
        bool FoodVisible(Guid foodId, Guid profileId) => foodOwner[foodId] is not { } owner || owner == profileId;
        Require(d.Templates.All(t => programProfile[t.ProgramId] == t.ProfileId)
                && d.TemplateVersions.All(v => templateProfile[v.TemplateId] == v.ProfileId)
                && d.TemplateExercises.All(e => versionProfile[e.TemplateVersionId] == e.ProfileId && Visible(e.ExerciseId, e.ProfileId))
                && d.Sessions.All(s => (s.ProgramId is null || programProfile[s.ProgramId.Value] == s.ProfileId)
                                       && (s.TemplateId is null || templateProfile[s.TemplateId.Value] == s.ProfileId)
                                       && (s.TemplateVersionId is null || versionProfile[s.TemplateVersionId.Value] == s.ProfileId))
                && d.SessionExercises.All(e => sessionProfile[e.SessionId] == e.ProfileId && Visible(e.ExerciseId, e.ProfileId))
                && d.SessionSets.All(s => sessionExerciseProfile[s.SessionExerciseId] == s.ProfileId)
                && d.PersonalRecords.All(r => sessionProfile[r.SessionId] == r.ProfileId && Visible(r.ExerciseId, r.ProfileId))
                && d.ProfileExerciseStates.All(s => Visible(s.ExerciseId, s.ProfileId)
                                                    && (s.PreferredMediaId is not { } m || (mediaById.TryGetValue(m, out var pm)
                                                        && pm.ExerciseId == s.ExerciseId && (pm.OwnerProfileId is null || pm.OwnerProfileId == s.ProfileId))))
                && d.ProfileFoodStates.All(s => FoodVisible(s.FoodId, s.ProfileId))
                && d.FoodEntries.All(e => FoodVisible(e.FoodId, e.ProfileId))
                && d.FavoriteMealItems.All(i => favoriteMealProfile[i.FavoriteMealId] == i.ProfileId && FoodVisible(i.FoodId, i.ProfileId))
                && d.TrainingCyclePhases.All(x => cycleProfile[x.CycleId] == x.ProfileId
                                                  && (x.ProgramId is not { } program || programProfile[program] == x.ProfileId)),
            "dados misturados entre perfis");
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
        ["bodyMeasurements"] = d.BodyMeasurements.Count,
        ["bodyCircumferences"] = d.BodyCircumferences.Count,
        ["progressPhotos"] = d.ProgressPhotos.Count,
        ["dailyHealthValues"] = d.DailyHealthValues.Count,
        ["activitySessions"] = d.ActivitySessions.Count,
        ["importBatches"] = d.ImportBatches.Count,
        ["healthConnections"] = d.HealthConnections.Count,
        ["foods"] = d.Foods.Count,
        ["foodEntries"] = d.FoodEntries.Count,
        ["favoriteMeals"] = d.FavoriteMeals.Count,
        ["waterEntries"] = d.WaterEntries.Count,
        ["trainingCycles"] = d.TrainingCycles.Count,
        ["reminders"] = d.Reminders.Count,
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
