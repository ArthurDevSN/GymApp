using GymTrack.Application.Sync;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GymTrack.Infrastructure.Persistence;

/// <summary>Como uma instância do contexto trata os dados pessoais (veja <see cref="GymTrackDbContext"/>).</summary>
public enum DataScope
{
    /// <summary>Sem perfil (seeder, inicialização): dados pessoais invisíveis e gravações pessoais recusadas.</summary>
    NoProfile = 0,

    /// <summary>Um perfil: só os dados dele são lidos; inclusões recebem o perfil; gravar em outro perfil é recusado.</summary>
    Profile = 1,

    /// <summary>
    /// Manutenção (backup, restauração, exclusão de perfil): gravações sem restrição de perfil. As leituras
    /// continuam filtradas; o código de manutenção usa IgnoreQueryFilters() de forma explícita.
    /// </summary>
    AllProfiles = 2
}

/// <summary>
/// Banco do app. Toda tabela pessoal (<see cref="IProfileOwned"/>) tem filtro global pelo perfil do contexto;
/// exercícios, mídias e alimentos da biblioteca são compartilhados e os personalizados/importados têm dono.
/// </summary>
public sealed class GymTrackDbContext(DbContextOptions<GymTrackDbContext> options) : DbContext(options)
{
    /// <summary>Perfil usado pelos filtros globais (<see cref="Guid.Empty"/> = nenhum: nada pessoal aparece).</summary>
    private Guid _profileFilter = Guid.Empty;

    public DataScope Scope { get; private set; } = DataScope.NoProfile;

    /// <summary>Perfil desta instância (escopo <see cref="DataScope.Profile"/>).</summary>
    public Guid? ProfileId { get; private set; }

    /// <summary>Liga esta instância a um perfil (uma única vez, antes de qualquer consulta).</summary>
    public GymTrackDbContext ForProfile(Guid profileId)
    {
        if (profileId == Guid.Empty) throw new ArgumentException("Perfil inválido.", nameof(profileId));
        EnsureUnbound();
        Scope = DataScope.Profile;
        ProfileId = profileId;
        _profileFilter = profileId;
        return this;
    }

    /// <summary>Escopo de manutenção: só para backup, restauração e exclusão de perfil (Infrastructure).</summary>
    public GymTrackDbContext ForAllProfiles()
    {
        EnsureUnbound();
        Scope = DataScope.AllProfiles;
        return this;
    }

    private void EnsureUnbound()
    {
        if (Scope != DataScope.NoProfile)
            throw new InvalidOperationException("O escopo de perfil do contexto já foi definido.");
    }

    public DbSet<Profile> Profiles => Set<Profile>();
    public DbSet<ProfileSettings> ProfileSettings => Set<ProfileSettings>();
    public DbSet<ProfileExerciseState> ProfileExerciseStates => Set<ProfileExerciseState>();
    public DbSet<MuscleGroup> MuscleGroups => Set<MuscleGroup>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<ExerciseSecondaryMuscle> ExerciseSecondaryMuscles => Set<ExerciseSecondaryMuscle>();
    public DbSet<ExerciseMedia> ExerciseMedia => Set<ExerciseMedia>();
    public DbSet<TrainingProgram> Programs => Set<TrainingProgram>();
    public DbSet<WorkoutTemplate> Templates => Set<WorkoutTemplate>();
    public DbSet<WorkoutTemplateVersion> TemplateVersions => Set<WorkoutTemplateVersion>();
    public DbSet<WorkoutTemplateExercise> TemplateExercises => Set<WorkoutTemplateExercise>();
    public DbSet<WorkoutSession> Sessions => Set<WorkoutSession>();
    public DbSet<WorkoutSessionExercise> SessionExercises => Set<WorkoutSessionExercise>();
    public DbSet<WorkoutSessionSet> SessionSets => Set<WorkoutSessionSet>();
    public DbSet<PersonalRecord> PersonalRecords => Set<PersonalRecord>();
    public DbSet<BodyMeasurement> BodyMeasurements => Set<BodyMeasurement>();
    public DbSet<BodyCircumference> BodyCircumferences => Set<BodyCircumference>();
    public DbSet<ProgressPhoto> ProgressPhotos => Set<ProgressPhoto>();
    public DbSet<DailyHealthValue> DailyHealthValues => Set<DailyHealthValue>();
    public DbSet<ActivitySession> ActivitySessions => Set<ActivitySession>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<HealthConnection> HealthConnections => Set<HealthConnection>();
    public DbSet<Food> Foods => Set<Food>();
    public DbSet<ProfileFoodState> ProfileFoodStates => Set<ProfileFoodState>();
    public DbSet<FoodEntry> FoodEntries => Set<FoodEntry>();
    public DbSet<FavoriteMeal> FavoriteMeals => Set<FavoriteMeal>();
    public DbSet<FavoriteMealItem> FavoriteMealItems => Set<FavoriteMealItem>();
    public DbSet<WaterEntry> WaterEntries => Set<WaterEntry>();
    public DbSet<Reminder> Reminders => Set<Reminder>();
    public DbSet<TrainingCycle> TrainingCycles => Set<TrainingCycle>();
    public DbSet<TrainingCyclePhase> TrainingCyclePhases => Set<TrainingCyclePhase>();
    public DbSet<DeviceSettings> Settings => Set<DeviceSettings>();

    // Estado da sincronização deste aparelho (fora do backup; sai com o perfil).
    public DbSet<SyncLink> SyncLinks => Set<SyncLink>();
    public DbSet<SyncDocState> SyncDocStates => Set<SyncDocState>();
    public DbSet<SyncPendingDocument> SyncPendingDocuments => Set<SyncPendingDocument>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite não ordena/agrega decimal (TEXT); REAL permite consultas numéricas no banco.
        builder.Properties<decimal>().HaveConversion<double>();
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<MuscleGroup>(e =>
        {
            e.ToTable("MuscleGroups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.HasData(MuscleGroup.Defaults.Select(g => new MuscleGroup { Id = g.Id, Code = g.Code, Name = g.Name, SortOrder = g.SortOrder }));
        });

        m.Entity<Exercise>(e =>
        {
            e.ToTable("Exercises");
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(100);
            e.Property(x => x.SeedKey).HasMaxLength(80);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Instructions).HasMaxLength(4000);
            e.HasOne(x => x.PrimaryMuscleGroup).WithMany().HasForeignKey(x => x.PrimaryMuscleGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.SecondaryMuscles).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Media).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.ProfileStates).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            // A camada pessoal acompanha o exercício em toda consulta (o filtro traz só a do perfil).
            e.Navigation(x => x.ProfileStates).AutoInclude();
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.OwnerProfileId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.PrimaryMedia);
            e.Ignore(x => x.SecondaryMuscleGroupIds);
            e.Ignore(x => x.PersonalState);
            e.Ignore(x => x.IsFavorite);
            e.Ignore(x => x.Notes);
            e.Ignore(x => x.DefaultRestSeconds);
            e.Ignore(x => x.IsArchived);
            // Colunas da camada pessoal de antes dos perfis: copiadas para ProfileExerciseStates pela migração
            // AddProfiles e mantidas no banco até uma migração de limpeza aprovada. Não são lidas pelo app.
            e.Property<bool>(Legacy.ExerciseIsFavorite).HasColumnName("IsFavorite");
            e.Property<string?>(Legacy.ExerciseNotes).HasColumnName("Notes").HasMaxLength(2000);
            e.Property<int?>(Legacy.ExerciseDefaultRestSeconds).HasColumnName("DefaultRestSeconds");
            e.Property<bool>(Legacy.ExerciseIsArchived).HasColumnName("IsArchived");
            e.HasIndex(x => x.SeedKey).IsUnique().HasFilter("\"SeedKey\" IS NOT NULL");
            e.HasIndex(x => x.Name);
            e.HasIndex(nameof(Exercise.PrimaryMuscleGroupId), Legacy.ExerciseIsArchived);
            e.ToTable(t => t.HasCheckConstraint("CK_Exercises_DefaultRest", "\"DefaultRestSeconds\" IS NULL OR \"DefaultRestSeconds\" BETWEEN 0 AND 1800"));
            // Biblioteca para todos; personalizados só para o dono.
            e.HasQueryFilter(x => x.OwnerProfileId == null || x.OwnerProfileId == _profileFilter);
        });

        m.Entity<ExerciseSecondaryMuscle>(e =>
        {
            e.ToTable("ExerciseSecondaryMuscles");
            e.HasKey(x => new { x.ExerciseId, x.MuscleGroupId });
            e.HasOne<MuscleGroup>().WithMany().HasForeignKey(x => x.MuscleGroupId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ExerciseMedia>(e =>
        {
            e.ToTable("ExerciseMedia");
            e.Property(x => x.Path).HasMaxLength(400).IsRequired();
            e.Property(x => x.License).HasMaxLength(200);
            e.Property(x => x.Attribution).HasMaxLength(400);
            e.Property(x => x.SourceUrl).HasMaxLength(500);
            e.HasIndex(x => x.ExerciseId);
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.OwnerProfileId).OnDelete(DeleteBehavior.Restrict);
            // Mídias da biblioteca para todos; imagens importadas e mídias de personalizados só para o dono.
            e.HasQueryFilter(x => x.OwnerProfileId == null || x.OwnerProfileId == _profileFilter);
        });

        m.Entity<TrainingProgram>(e =>
        {
            e.ToTable("TrainingPrograms");
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Ignore(x => x.IsActive);
            e.Ignore(x => x.IsArchived);
            e.HasMany(x => x.Templates).WithOne(x => x.Program).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e);
            // Apenas um programa ativo por vez em cada perfil (garantido também pelo banco).
            e.HasIndex(x => new { x.ProfileId, x.Status }).IsUnique().HasFilter($"\"Status\" = {(int)ProgramStatus.Active}").HasDatabaseName("UX_TrainingPrograms_SingleActive");
            e.HasIndex(x => x.IsSample);
            e.ToTable(t => t.HasCheckConstraint("CK_TrainingPrograms_Dates", "\"StartDate\" IS NULL OR \"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\""));
        });

        m.Entity<WorkoutTemplate>(e =>
        {
            e.ToTable("WorkoutTemplates");
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Ignore(x => x.CurrentVersion);
            e.HasMany(x => x.Versions).WithOne(x => x.Template).HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.ProgramId, x.SortOrder });
            e.HasIndex(x => x.LineageId);
        });

        m.Entity<WorkoutTemplateVersion>(e =>
        {
            e.ToTable("WorkoutTemplateVersions");
            e.Property(x => x.ChangeNote).HasMaxLength(300);
            e.Ignore(x => x.OrderedExercises);
            e.HasMany(x => x.Exercises).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.TemplateId, x.VersionNumber }).IsUnique();
        });

        m.Entity<WorkoutTemplateExercise>(e =>
        {
            e.ToTable("WorkoutTemplateExercises", t =>
            {
                t.HasCheckConstraint("CK_TemplateExercises_Sets", "\"PlannedSets\" BETWEEN 1 AND 20 AND \"WarmupSets\" BETWEEN 0 AND 10");
                t.HasCheckConstraint("CK_TemplateExercises_Reps", "\"RepsMin\" IS NULL OR \"RepsMax\" IS NULL OR \"RepsMin\" <= \"RepsMax\"");
                t.HasCheckConstraint("CK_TemplateExercises_Rest", "\"RestSeconds\" BETWEEN 0 AND 1800");
            });
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Ignore(x => x.TargetReps);
            e.HasOne(x => x.Exercise).WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Restrict);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.TemplateVersionId, x.SortOrder });
        });

        m.Entity<WorkoutSession>(e =>
        {
            e.ToTable("WorkoutSessions", t =>
            {
                t.HasCheckConstraint("CK_WorkoutSessions_Totals", "\"TotalVolumeKg\" >= 0 AND \"TotalSets\" >= 0 AND \"TotalReps\" >= 0 AND \"PausedSeconds\" >= 0");
                t.HasCheckConstraint("CK_WorkoutSessions_Status", "\"Status\" IN (1, 2, 3)");
            });
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.ProgramName).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Ignore(x => x.IsActive);
            e.Ignore(x => x.OrderedExercises);
            // Referências de origem: se o programa/ficha for excluído, a sessão permanece (snapshot) e o vínculo é anulado.
            e.HasOne<TrainingProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<WorkoutTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<WorkoutTemplateVersion>().WithMany().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Exercises).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.Status, x.StartedAt });
            e.HasIndex(x => new { x.ProfileId, x.SessionDate });
            e.HasIndex(x => x.TemplateLineageId);
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<WorkoutSessionExercise>(e =>
        {
            e.ToTable("WorkoutSessionExercises");
            e.Property(x => x.ExerciseName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ExerciseNameEn).HasMaxLength(100);
            e.Property(x => x.ImagePath).HasMaxLength(400);
            e.Property(x => x.PlannedNotes).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.ReplacedExerciseName).HasMaxLength(100);
            e.Ignore(x => x.OrderedSets);
            e.Ignore(x => x.Volume);
            e.Ignore(x => x.IsSubstitute);
            e.Ignore(x => x.PlannedWeightKg);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Sets).WithOne().HasForeignKey(x => x.SessionExerciseId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.SessionId, x.SortOrder });
            e.HasIndex(x => x.ExerciseId);
        });

        m.Entity<WorkoutSessionSet>(e =>
        {
            e.ToTable("WorkoutSessionSets", t =>
                t.HasCheckConstraint("CK_WorkoutSessionSets_Values",
                    "(\"Reps\" IS NULL OR \"Reps\" >= 0) AND (\"WeightKg\" IS NULL OR \"WeightKg\" >= 0) AND " +
                    "(\"DurationSeconds\" IS NULL OR \"DurationSeconds\" >= 0) AND (\"DistanceMeters\" IS NULL OR \"DistanceMeters\" >= 0) AND " +
                    "(\"Rpe\" IS NULL OR \"Rpe\" BETWEEN 1 AND 10) AND (\"Rir\" IS NULL OR \"Rir\" BETWEEN 0 AND 10)"));
            e.Property(x => x.Notes).HasMaxLength(500);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.SessionExerciseId, x.SetNumber });
        });

        m.Entity<PersonalRecord>(e =>
        {
            e.ToTable("PersonalRecords");
            e.Ignore(x => x.IsImprovement);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WorkoutSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.ExerciseId, x.RecordType });
            e.HasIndex(x => new { x.ProfileId, x.SessionDate });
        });

        m.Entity<BodyMeasurement>(e =>
        {
            e.ToTable("BodyMeasurements", t =>
            {
                t.HasCheckConstraint("CK_BodyMeasurements_HasValue",
                    "\"WeightKg\" IS NOT NULL OR \"BodyFatPercent\" IS NOT NULL OR \"LeanMassKg\" IS NOT NULL OR \"FatMassKg\" IS NOT NULL OR \"MuscleMassKg\" IS NOT NULL");
                t.HasCheckConstraint("CK_BodyMeasurements_Weight", "\"WeightKg\" IS NULL OR (\"WeightKg\" > 0 AND \"WeightKg\" <= 1000)");
                t.HasCheckConstraint("CK_BodyMeasurements_BodyFat", "\"BodyFatPercent\" IS NULL OR \"BodyFatPercent\" BETWEEN 0 AND 100");
                t.HasCheckConstraint("CK_BodyMeasurements_LeanMass", "\"LeanMassKg\" IS NULL OR (\"LeanMassKg\" > 0 AND \"LeanMassKg\" <= 1000)");
                t.HasCheckConstraint("CK_BodyMeasurements_FatMass", "\"FatMassKg\" IS NULL OR (\"FatMassKg\" > 0 AND \"FatMassKg\" <= 1000)");
                t.HasCheckConstraint("CK_BodyMeasurements_MuscleMass", "\"MuscleMassKg\" IS NULL OR (\"MuscleMassKg\" > 0 AND \"MuscleMassKg\" <= 1000)");
                t.HasCheckConstraint("CK_BodyMeasurements_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
            });
            e.Property(x => x.ExternalId).HasMaxLength(BodyMeasurement.ExternalIdMaxLength);
            e.Property(x => x.Origin).HasMaxLength(BodyMeasurement.OriginMaxLength);
            e.Property(x => x.Notes).HasMaxLength(BodyMeasurement.NotesMaxLength);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.MeasuredOn });
            // O mesmo registro de origem entra uma única vez por perfil (reimportar não duplica).
            e.HasIndex(x => new { x.ProfileId, x.Source, x.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<BodyCircumference>(e =>
        {
            e.ToTable("BodyCircumferences", t =>
            {
                t.HasCheckConstraint("CK_BodyCircumferences_Value", "\"ValueCm\" > 0 AND \"ValueCm\" <= 400");
                t.HasCheckConstraint("CK_BodyCircumferences_Site", "\"Site\" BETWEEN 1 AND 12");
                t.HasCheckConstraint("CK_BodyCircumferences_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
            });
            e.Property(x => x.ExternalId).HasMaxLength(BodyMeasurement.ExternalIdMaxLength);
            e.Property(x => x.Origin).HasMaxLength(BodyMeasurement.OriginMaxLength);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            // Uma medida digitada por local e por dia; importações têm a própria chave de origem.
            e.HasIndex(x => new { x.ProfileId, x.MeasuredOn, x.Site }).IsUnique().HasFilter("\"Source\" = 1");
            e.HasIndex(x => new { x.ProfileId, x.Source, x.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<ProgressPhoto>(e =>
        {
            e.ToTable("ProgressPhotos", t => t.HasCheckConstraint("CK_ProgressPhotos_Category", "\"Category\" IN (1, 2, 3)"));
            e.Property(x => x.FilePath).HasMaxLength(ProgressPhoto.FilePathMaxLength).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(ProgressPhoto.NotesMaxLength);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => new { x.ProfileId, x.TakenOn });
        });

        m.Entity<DailyHealthValue>(e =>
        {
            e.ToTable("DailyHealthValues", t =>
            {
                t.HasCheckConstraint("CK_DailyHealthValues_Metric", "\"Metric\" BETWEEN 1 AND 5");
                t.HasCheckConstraint("CK_DailyHealthValues_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                t.HasCheckConstraint("CK_DailyHealthValues_Value", "\"Value\" >= 0 AND \"Value\" <= 500000");
            });
            e.Property(x => x.Origin).HasMaxLength(DailyHealthValue.OriginMaxLength);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            // Uma linha por dia, métrica e fonte: reimportar atualiza em vez de duplicar, e as fontes ficam separadas.
            e.HasIndex(x => new { x.ProfileId, x.Date, x.Metric, x.Source }).IsUnique();
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<ActivitySession>(e =>
        {
            e.ToTable("ActivitySessions", t =>
            {
                t.HasCheckConstraint("CK_ActivitySessions_Period", "\"EndedAt\" >= \"StartedAt\"");
                t.HasCheckConstraint("CK_ActivitySessions_Kind", "\"Kind\" BETWEEN 1 AND 16 OR \"Kind\" = 99");
                t.HasCheckConstraint("CK_ActivitySessions_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                t.HasCheckConstraint("CK_ActivitySessions_Distance", "\"DistanceMeters\" IS NULL OR \"DistanceMeters\" BETWEEN 0 AND 1000000");
                t.HasCheckConstraint("CK_ActivitySessions_Energy", "\"ActiveEnergyKcal\" IS NULL OR \"ActiveEnergyKcal\" BETWEEN 0 AND 20000");
                t.HasCheckConstraint("CK_ActivitySessions_Steps", "\"Steps\" IS NULL OR \"Steps\" BETWEEN 0 AND 200000");
                t.HasCheckConstraint("CK_ActivitySessions_HeartRate", "\"AverageHeartRate\" IS NULL OR \"AverageHeartRate\" BETWEEN 20 AND 250");
            });
            e.Property(x => x.Title).HasMaxLength(ActivitySession.TitleMaxLength);
            e.Property(x => x.Notes).HasMaxLength(ActivitySession.NotesMaxLength);
            e.Property(x => x.ExternalId).HasMaxLength(ActivitySession.ExternalIdMaxLength);
            e.Property(x => x.Origin).HasMaxLength(ActivitySession.OriginMaxLength);
            e.Ignore(x => x.Duration);
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.Date });
            e.HasIndex(x => new { x.ProfileId, x.Source, x.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<ImportBatch>(e =>
        {
            e.ToTable("ImportBatches", t =>
            {
                t.HasCheckConstraint("CK_ImportBatches_Source", "\"Source\" IN (1, 2, 3, 4, 5)");
                t.HasCheckConstraint("CK_ImportBatches_Kind", "\"Kind\" BETWEEN 1 AND 3");
                t.HasCheckConstraint("CK_ImportBatches_Status", "\"Status\" BETWEEN 1 AND 3");
            });
            e.Property(x => x.Origin).HasMaxLength(ImportBatch.OriginMaxLength);
            e.Property(x => x.Message).HasMaxLength(ImportBatch.MessageMaxLength);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => new { x.ProfileId, x.StartedAt });
        });

        m.Entity<HealthConnection>(e =>
        {
            e.ToTable("HealthConnections", t => t.HasCheckConstraint("CK_HealthConnections_Provider", "\"Provider\" IN (3, 4)"));
            e.Property(x => x.DeviceInstallationId).HasMaxLength(HealthConnection.DeviceIdMaxLength).IsRequired();
            OwnedByProfile(e, indexed: false);
            // Uma ligação por perfil e plataforma, e um perfil por plataforma em cada aparelho: os dados de saúde
            // do aparelho são de uma pessoa só.
            e.HasIndex(x => new { x.ProfileId, x.Provider }).IsUnique();
            e.HasIndex(x => new { x.Provider, x.DeviceInstallationId }).IsUnique();
        });

        // Faixas iguais às de FoodRules e HydrationRules (o serviço recusa antes, com mensagem).
        const string nutrients = "(\"{0}ProteinG\" IS NULL OR \"{0}ProteinG\" BETWEEN 0 AND 5000) AND (\"{0}CarbsG\" IS NULL OR \"{0}CarbsG\" BETWEEN 0 AND 5000) "
                                 + "AND (\"{0}FatG\" IS NULL OR \"{0}FatG\" BETWEEN 0 AND 5000) AND (\"{0}FiberG\" IS NULL OR \"{0}FiberG\" BETWEEN 0 AND 5000)";

        m.Entity<Food>(e =>
        {
            e.ToTable("Foods", t =>
            {
                t.HasCheckConstraint("CK_Foods_Unit", "\"Unit\" BETWEEN 1 AND 3");
                t.HasCheckConstraint("CK_Foods_Category", "\"Category\" BETWEEN 1 AND 16 OR \"Category\" = 99");
                t.HasCheckConstraint("CK_Foods_Reference", "\"ReferenceAmount\" > 0 AND \"ReferenceAmount\" <= 5000");
                t.HasCheckConstraint("CK_Foods_Energy", "\"EnergyKcal\" BETWEEN 0 AND 20000");
                t.HasCheckConstraint("CK_Foods_Nutrients", string.Format(nutrients, ""));
                // Biblioteca (chave estável, sem dono) ou personalizado (com dono, sem chave): nunca os dois.
                t.HasCheckConstraint("CK_Foods_Origin", "(\"OwnerProfileId\" IS NULL) <> (\"SeedKey\" IS NULL)");
            });
            e.Property(x => x.Name).HasMaxLength(Food.NameMaxLength).IsRequired();
            e.Property(x => x.Description).HasMaxLength(Food.DescriptionMaxLength);
            e.Property(x => x.SeedKey).HasMaxLength(Food.SeedKeyMaxLength);
            e.HasMany(x => x.ProfileStates).WithOne().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.Cascade);
            // A camada pessoal acompanha o alimento em toda consulta (o filtro traz só a do perfil).
            e.Navigation(x => x.ProfileStates).AutoInclude();
            e.HasOne<Profile>().WithMany().HasForeignKey(x => x.OwnerProfileId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.PersonalState);
            e.Ignore(x => x.IsFavorite);
            e.Ignore(x => x.IsArchived);
            e.Ignore(x => x.IsCustom);
            e.Ignore(x => x.Nutrients);
            e.HasIndex(x => x.SeedKey).IsUnique().HasFilter("\"SeedKey\" IS NOT NULL");
            e.HasIndex(x => x.Name);
            // Biblioteca para todos; personalizados só para o dono.
            e.HasQueryFilter(x => x.OwnerProfileId == null || x.OwnerProfileId == _profileFilter);
        });

        m.Entity<ProfileFoodState>(e =>
        {
            e.ToTable("ProfileFoodStates");
            e.Ignore(x => x.IsEmpty);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => new { x.ProfileId, x.FoodId }).IsUnique();
        });

        m.Entity<FoodEntry>(e =>
        {
            e.ToTable("FoodEntries", t =>
            {
                t.HasCheckConstraint("CK_FoodEntries_Meal", "\"Meal\" BETWEEN 1 AND 8");
                t.HasCheckConstraint("CK_FoodEntries_Unit", "\"Unit\" BETWEEN 1 AND 3");
                t.HasCheckConstraint("CK_FoodEntries_Quantity", "\"Quantity\" > 0 AND \"Quantity\" <= 5000");
                t.HasCheckConstraint("CK_FoodEntries_Reference", "\"ReferenceAmount\" > 0 AND \"ReferenceAmount\" <= 5000");
                t.HasCheckConstraint("CK_FoodEntries_Energy", "\"ReferenceEnergyKcal\" BETWEEN 0 AND 20000");
                t.HasCheckConstraint("CK_FoodEntries_Nutrients", string.Format(nutrients, "Reference"));
            });
            e.Property(x => x.FoodName).HasMaxLength(Food.NameMaxLength).IsRequired();
            e.Ignore(x => x.ReferenceNutrients);
            e.Ignore(x => x.Nutrients);
            // O registro guarda a cópia do alimento; o alimento usado é arquivado, nunca apagado.
            e.HasOne<Food>().WithMany().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.Restrict);
            OwnedByProfile(e, indexed: false); // o índice abaixo começa por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.Date, x.Meal, x.SortOrder });
        });

        m.Entity<FavoriteMeal>(e =>
        {
            e.ToTable("FavoriteMeals", t => t.HasCheckConstraint("CK_FavoriteMeals_Meal", "\"Meal\" BETWEEN 1 AND 8"));
            e.Property(x => x.Name).HasMaxLength(FavoriteMeal.NameMaxLength).IsRequired();
            e.Ignore(x => x.OrderedItems);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.FavoriteMealId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e);
        });

        m.Entity<FavoriteMealItem>(e =>
        {
            e.ToTable("FavoriteMealItems", t => t.HasCheckConstraint("CK_FavoriteMealItems_Quantity", "\"Quantity\" > 0 AND \"Quantity\" <= 5000"));
            e.HasOne(x => x.Food).WithMany().HasForeignKey(x => x.FoodId).OnDelete(DeleteBehavior.Restrict);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.FavoriteMealId, x.SortOrder });
        });

        m.Entity<WaterEntry>(e =>
        {
            e.ToTable("WaterEntries", t => t.HasCheckConstraint("CK_WaterEntries_Amount", "\"AmountMl\" BETWEEN 10 AND 5000"));
            OwnedByProfile(e, indexed: false); // o índice abaixo começa por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.Date });
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<Profile>(e =>
        {
            e.ToTable("Profiles", t => t.HasCheckConstraint("CK_Profiles_Height", "\"HeightCm\" IS NULL OR \"HeightCm\" BETWEEN 50 AND 260"));
            e.Property(x => x.Name).HasMaxLength(Profile.NameMaxLength).IsRequired();
            e.Property(x => x.PhotoPath).HasMaxLength(400);
            e.Property(x => x.PinHash).HasMaxLength(200);
            e.Property(x => x.RecoveryCodeHash).HasMaxLength(200);
            e.Ignore(x => x.HasPin);
            e.Ignore(x => x.Initials);
        });

        m.Entity<ProfileSettings>(e =>
        {
            e.ToTable("ProfileSettings");
            e.Property(x => x.AvailablePlatesKg).HasMaxLength(PlateInventory.MaxTextLength);
            e.Property(x => x.WarmupScheme).HasMaxLength(WarmupScheme.MaxTextLength);
            e.Property(x => x.DashboardCards).HasMaxLength(DashboardLayout.CardsMaxLength);
            e.Property(x => x.DashboardIndicators).HasMaxLength(DashboardLayout.IndicatorsMaxLength);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => x.ProfileId).IsUnique();
        });

        m.Entity<Reminder>(e =>
        {
            // Mesmas regras de ReminderRules (o backup confere todas, inclusive a do intervalo da água).
            e.ToTable("Reminders", t =>
            {
                t.HasCheckConstraint("CK_Reminders_Kind", "\"Kind\" BETWEEN 1 AND 5");
                t.HasCheckConstraint("CK_Reminders_Time", "\"TimeMinutes\" BETWEEN 0 AND 1439");
                t.HasCheckConstraint("CK_Reminders_Days", "\"Days\" BETWEEN 1 AND 127");
                t.HasCheckConstraint("CK_Reminders_Meal", "(\"Kind\" = 4) = (\"Meal\" IS NOT NULL)");
                t.HasCheckConstraint("CK_Reminders_Water",
                    "(\"Kind\" = 2 AND \"IntervalMinutes\" BETWEEN 120 AND 240 AND \"EndTimeMinutes\" BETWEEN \"TimeMinutes\" AND 1439)"
                    + " OR (\"Kind\" <> 2 AND \"IntervalMinutes\" IS NULL AND \"EndTimeMinutes\" IS NULL)");
            });
            OwnedByProfile(e, indexed: false); // os índices abaixo começam por ProfileId
            // Um lembrete por tipo e perfil; na alimentação, um por refeição.
            e.HasIndex(x => new { x.ProfileId, x.Kind }).IsUnique().HasFilter("\"Meal\" IS NULL");
            e.HasIndex(x => new { x.ProfileId, x.Meal }).IsUnique().HasFilter("\"Meal\" IS NOT NULL");
        });

        m.Entity<TrainingCycle>(e =>
        {
            e.ToTable("TrainingCycles", t => t.HasCheckConstraint("CK_TrainingCycles_EndedOn", "\"EndedOn\" IS NULL OR \"EndedOn\" >= \"StartDate\""));
            e.Property(x => x.Name).HasMaxLength(TrainingCycle.NameMaxLength).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(TrainingCycle.NotesMaxLength);
            e.Ignore(x => x.OrderedPhases);
            e.Ignore(x => x.TotalWeeks);
            e.Ignore(x => x.PlannedEnd);
            e.Ignore(x => x.EffectiveEnd);
            e.HasMany(x => x.Phases).WithOne().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Cascade);
            OwnedByProfile(e, indexed: false); // o índice abaixo começa por ProfileId
            e.HasIndex(x => new { x.ProfileId, x.StartDate });
            e.HasIndex(x => x.IsSample);
        });

        m.Entity<TrainingCyclePhase>(e =>
        {
            e.ToTable("TrainingCyclePhases", t =>
            {
                t.HasCheckConstraint("CK_TrainingCyclePhases_Weeks", $"\"Weeks\" BETWEEN 1 AND {TrainingCyclePhase.MaxWeeks}");
                t.HasCheckConstraint("CK_TrainingCyclePhases_Kind", "\"Kind\" BETWEEN 1 AND 6");
            });
            e.Property(x => x.Notes).HasMaxLength(TrainingCyclePhase.NotesMaxLength);
            // Programa apagado (só os nunca usados podem ser apagados): a fase fica sem programa.
            e.HasOne<TrainingProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.SetNull);
            OwnedByProfile(e);
            e.HasIndex(x => new { x.CycleId, x.SortOrder });
        });

        m.Entity<ProfileExerciseState>(e =>
        {
            e.ToTable("ProfileExerciseStates", t => t.HasCheckConstraint("CK_ProfileExerciseStates_DefaultRest", "\"DefaultRestSeconds\" IS NULL OR \"DefaultRestSeconds\" BETWEEN 0 AND 1800"));
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Ignore(x => x.IsEmpty);
            OwnedByProfile(e, indexed: false);
            e.HasOne<ExerciseMedia>().WithMany().HasForeignKey(x => x.PreferredMediaId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.ProfileId, x.ExerciseId }).IsUnique();
        });

        // Sincronização (docs/sincronizacao.md, seção 12): estado do aparelho, um vínculo por perfil. Fora do backup
        // (exceção documentada à invariante 7) e apagado com o perfil. A chave e o token nunca ficam no banco.
        m.Entity<SyncLink>(e =>
        {
            e.ToTable("SyncLinks", t =>
            {
                t.HasCheckConstraint("CK_SyncLinks_Status", "\"Status\" BETWEEN 1 AND 2");
                t.HasCheckConstraint("CK_SyncLinks_Mode", "\"Mode\" BETWEEN 0 AND 2");
                t.HasCheckConstraint("CK_SyncLinks_Cursor", "\"Cursor\" >= 0");
            });
            e.Property(x => x.AccountId).HasMaxLength(32).IsRequired();
            e.Property(x => x.Node).HasMaxLength(16).IsRequired();
            e.Property(x => x.LastClock).HasMaxLength(40);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => x.ProfileId).IsUnique();
        });

        m.Entity<SyncDocState>(e =>
        {
            e.ToTable("SyncDocStates", t => t.HasCheckConstraint("CK_SyncDocStates_Version", "\"Version\" >= 0"));
            e.Property(x => x.Name).HasMaxLength(1024).IsRequired();
            e.Property(x => x.Clock).HasMaxLength(40);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.Property(x => x.PendingClock).HasMaxLength(40);
            e.Property(x => x.PendingHash).HasMaxLength(64);
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => new { x.ProfileId, x.Name }).IsUnique();
        });

        m.Entity<SyncPendingDocument>(e =>
        {
            e.ToTable("SyncPendingDocuments", t => t.HasCheckConstraint("CK_SyncPendingDocuments_Version", "\"Version\" > 0"));
            e.Property(x => x.DocId).HasMaxLength(22).IsRequired();
            e.Property(x => x.Name).HasMaxLength(1024);
            e.Property(x => x.Clock).HasMaxLength(40);
            e.Property(x => x.RemoteHash).HasMaxLength(64);
            e.Property(x => x.LocalHash).HasMaxLength(64);
            e.Property(x => x.Issue).HasMaxLength(40).IsRequired();
            e.Property(x => x.AppVersion).HasMaxLength(40).IsRequired();
            OwnedByProfile(e, indexed: false);
            e.HasIndex(x => new { x.ProfileId, x.DocId }).IsUnique();
        });

        m.Entity<DeviceSettings>(e =>
        {
            e.ToTable("UserSettings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            // Preferências pessoais de antes dos perfis: copiadas para ProfileSettings pela migração AddProfiles
            // e mantidas no banco até uma migração de limpeza aprovada. Não são lidas pelo app.
            e.Property<ThemePreference>(Legacy.Theme).HasColumnName("Theme");
            e.Property<WeightUnit>(Legacy.WeightUnit).HasColumnName("WeightUnit");
            e.Property<int>(Legacy.DefaultRestSeconds).HasColumnName("DefaultRestSeconds");
            e.Property<bool>(Legacy.AutoStartRestTimer).HasColumnName("AutoStartRestTimer");
            e.Property<bool>(Legacy.SoundEnabled).HasColumnName("SoundEnabled");
            e.Property<bool>(Legacy.VibrationEnabled).HasColumnName("VibrationEnabled");
            e.Property<bool>(Legacy.NotificationsEnabled).HasColumnName("NotificationsEnabled");
            e.Property<bool>(Legacy.HapticsEnabled).HasColumnName("HapticsEnabled");
            e.Property<bool>(Legacy.KeepScreenOn).HasColumnName("KeepScreenOn");
            e.Property<bool>(Legacy.ShowRpe).HasColumnName("ShowRpe");
            e.Property<bool>(Legacy.ShowRir).HasColumnName("ShowRir");
            e.Property<decimal>(Legacy.WeightIncrementKg).HasColumnName("WeightIncrementKg");
            e.Property<DayOfWeek>(Legacy.FirstDayOfWeek).HasColumnName("FirstDayOfWeek");
        });
    }

    /// <summary>Dono obrigatório, chave estrangeira para o perfil e filtro global pelo perfil do contexto.</summary>
    private void OwnedByProfile<T>(EntityTypeBuilder<T> e, bool indexed = true) where T : class, IProfileOwned
    {
        e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Restrict);
        if (indexed) e.HasIndex(x => x.ProfileId);
        e.HasQueryFilter(x => x.ProfileId == _profileFilter);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyProfileRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyProfileRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Carimbo e falha fechada: inclusões pessoais recebem o perfil do contexto; alterações em dados de outro
    /// perfil (ou sem perfil) são recusadas; a biblioteca compartilhada só é alterada sem perfil (seeder).
    /// </summary>
    private void ApplyProfileRules()
    {
        if (Scope == DataScope.AllProfiles) return;
        var entries = ChangeTracker.Entries().ToList(); // Entries() já detecta as alterações
        var exercises = new Dictionary<Guid, Exercise>();
        foreach (var entry in entries)
            if (entry.Entity is Exercise tracked) exercises.TryAdd(tracked.Id, tracked);

        var changed = false;
        foreach (var entry in entries)
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            changed |= entry.Entity is not (SyncLink or SyncDocState or SyncPendingDocument);
            switch (entry.Entity)
            {
                case IProfileOwned owned:
                    if (entry.State == EntityState.Added && owned.ProfileId == Guid.Empty)
                        owned.ProfileId = ProfileId ?? throw NoActiveProfile();
                    RequireCurrentProfile(entry, nameof(IProfileOwned.ProfileId), owned.ProfileId);
                    break;

                case Exercise exercise:
                    if (entry.State == EntityState.Added && exercise.IsCustom && exercise.OwnerProfileId is null)
                        exercise.OwnerProfileId = ProfileId ?? throw NoActiveProfile();
                    RequireOwner(entry, nameof(Exercise.OwnerProfileId), exercise.OwnerProfileId);
                    break;

                case ExerciseMedia media:
                    if (entry.State == EntityState.Added && media.OwnerProfileId is null
                        && (media.Source == MediaSource.UserImported || exercises.GetValueOrDefault(media.ExerciseId)?.IsCustom == true))
                        media.OwnerProfileId = ProfileId ?? throw NoActiveProfile();
                    RequireOwner(entry, nameof(Domain.Entities.ExerciseMedia.OwnerProfileId), media.OwnerProfileId);
                    break;

                case Food food:
                    // Alimento novo sem chave da biblioteca é personalizado: recebe o perfil como dono.
                    if (entry.State == EntityState.Added && food.OwnerProfileId is null && food.SeedKey is null)
                        food.OwnerProfileId = ProfileId ?? throw NoActiveProfile();
                    RequireOwner(entry, nameof(Food.OwnerProfileId), food.OwnerProfileId);
                    break;

                case ExerciseSecondaryMuscle muscle:
                    // Músculos secundários: só os de um personalizado do próprio perfil (a biblioteca é do seeder).
                    if (Scope == DataScope.Profile && exercises.GetValueOrDefault(muscle.ExerciseId)?.OwnerProfileId != ProfileId)
                        throw Refused();
                    break;

                case MuscleGroup when Scope == DataScope.Profile:
                    throw Refused();
            }
        }
        // Atalho da sincronização: ao sair do app, só detecta as mudanças de quem gravou algo (docs/sincronizacao.md).
        if (changed && Scope == DataScope.Profile && ProfileId is { } profileId) SyncChangeMarker.Mark(profileId);
    }

    private void RequireCurrentProfile(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string property, Guid value)
    {
        if (ProfileId is null) throw NoActiveProfile();
        if (value != ProfileId || OriginalDiffers(entry, property, value)) throw Refused();
    }

    /// <summary>Linha com dono: só o dono grava. Linha da biblioteca (sem dono): só o contexto sem perfil grava.</summary>
    private void RequireOwner(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string property, Guid? owner)
    {
        if (OriginalDiffers(entry, property, owner)) throw Refused();
        if (owner is null)
        {
            if (Scope == DataScope.Profile) throw Refused();
            return;
        }
        if (ProfileId is null) throw NoActiveProfile();
        if (owner != ProfileId) throw Refused();
    }

    private static bool OriginalDiffers(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string property, object? value) =>
        entry.State != EntityState.Added && !Equals(entry.Property(property).OriginalValue, value);

    private static InvalidOperationException NoActiveProfile() =>
        new("Nenhum perfil ativo: não é possível gravar dados pessoais.");

    private static InvalidOperationException Refused() => new(RefusedMessage);

    /// <summary>Mensagem da falha fechada (a sincronização recusa só o documento que a provocou).</summary>
    internal const string RefusedMessage = "Gravação recusada: os dados pertencem a outro perfil ou à biblioteca compartilhada.";

    /// <summary>Nomes das propriedades de sombra que mapeiam as colunas antigas (antes dos perfis).</summary>
    internal static class Legacy
    {
        public const string ExerciseIsFavorite = "LegacyIsFavorite";
        public const string ExerciseNotes = "LegacyNotes";
        public const string ExerciseDefaultRestSeconds = "LegacyDefaultRestSeconds";
        public const string ExerciseIsArchived = "LegacyIsArchived";
        public const string Theme = "LegacyTheme";
        public const string WeightUnit = "LegacyWeightUnit";
        public const string DefaultRestSeconds = "LegacyDefaultRestSeconds";
        public const string AutoStartRestTimer = "LegacyAutoStartRestTimer";
        public const string SoundEnabled = "LegacySoundEnabled";
        public const string VibrationEnabled = "LegacyVibrationEnabled";
        public const string NotificationsEnabled = "LegacyNotificationsEnabled";
        public const string HapticsEnabled = "LegacyHapticsEnabled";
        public const string KeepScreenOn = "LegacyKeepScreenOn";
        public const string ShowRpe = "LegacyShowRpe";
        public const string ShowRir = "LegacyShowRir";
        public const string WeightIncrementKg = "LegacyWeightIncrementKg";
        public const string FirstDayOfWeek = "LegacyFirstDayOfWeek";
    }
}

/// <summary>Grava DateTime em UTC e o lê com Kind = Utc.</summary>
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

/// <summary>Usado apenas pelas ferramentas do EF Core (dotnet ef migrations).</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<GymTrackDbContext>
{
    public GymTrackDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<GymTrackDbContext>().UseSqlite("Data Source=gymtrack-design.db3").Options);
}
