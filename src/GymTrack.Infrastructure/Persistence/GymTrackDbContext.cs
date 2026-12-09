using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GymTrack.Infrastructure.Persistence;

public sealed class GymTrackDbContext(DbContextOptions<GymTrackDbContext> options) : DbContext(options)
{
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
    public DbSet<UserSettings> Settings => Set<UserSettings>();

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
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasOne(x => x.PrimaryMuscleGroup).WithMany().HasForeignKey(x => x.PrimaryMuscleGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.SecondaryMuscles).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Media).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.PrimaryMedia);
            e.Ignore(x => x.SecondaryMuscleGroupIds);
            e.HasIndex(x => x.SeedKey).IsUnique().HasFilter("\"SeedKey\" IS NOT NULL");
            e.HasIndex(x => x.Name);
            e.HasIndex(x => new { x.PrimaryMuscleGroupId, x.IsArchived });
            e.ToTable(t => t.HasCheckConstraint("CK_Exercises_DefaultRest", "\"DefaultRestSeconds\" IS NULL OR \"DefaultRestSeconds\" BETWEEN 0 AND 1800"));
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
            // Apenas um programa ativo por vez (garantido também pelo banco).
            e.HasIndex(x => x.Status).IsUnique().HasFilter($"\"Status\" = {(int)ProgramStatus.Active}").HasDatabaseName("UX_TrainingPrograms_SingleActive");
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
            e.HasIndex(x => new { x.ProgramId, x.SortOrder });
            e.HasIndex(x => x.LineageId);
        });

        m.Entity<WorkoutTemplateVersion>(e =>
        {
            e.ToTable("WorkoutTemplateVersions");
            e.Property(x => x.ChangeNote).HasMaxLength(300);
            e.Ignore(x => x.OrderedExercises);
            e.HasMany(x => x.Exercises).WithOne().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Cascade);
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
            e.HasIndex(x => new { x.Status, x.StartedAt });
            e.HasIndex(x => x.SessionDate);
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
            e.Ignore(x => x.OrderedSets);
            e.Ignore(x => x.Volume);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Sets).WithOne().HasForeignKey(x => x.SessionExerciseId).OnDelete(DeleteBehavior.Cascade);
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
            e.HasIndex(x => new { x.SessionExerciseId, x.SetNumber });
        });

        m.Entity<PersonalRecord>(e =>
        {
            e.ToTable("PersonalRecords");
            e.Ignore(x => x.IsImprovement);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WorkoutSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ExerciseId, x.RecordType });
            e.HasIndex(x => x.SessionDate);
        });

        m.Entity<UserSettings>(e =>
        {
            e.ToTable("UserSettings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });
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
