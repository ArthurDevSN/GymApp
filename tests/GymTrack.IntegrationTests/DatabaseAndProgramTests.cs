using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

public class MigrationTests
{
    [Fact]
    public async Task Fresh_database_is_migrated_and_seeded()
    {
        await using var app = await TestApp.CreateAsync();
        await using var db = app.CreateDb();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges(), "O modelo possui alterações sem migração.");
        Assert.Equal(14, await db.MuscleGroups.CountAsync());
        Assert.Equal(101, await db.Exercises.CountAsync(e => !e.IsCustom));
        Assert.True(await db.Exercises.AllAsync(e => e.Media.Any(m => m.IsPrimary)), "Todo exercício deve ter uma imagem (ou placeholder identificado).");
        Assert.NotNull(await db.Settings.SingleOrDefaultAsync());
        var journal = await db.Database.SqlQueryRaw<string>("PRAGMA journal_mode").ToListAsync();
        Assert.Equal("wal", journal.Single(), ignoreCase: true);
    }

    [Fact]
    public async Task Reinitializing_an_existing_database_preserves_data()
    {
        var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("Hipertrofia — Dezembro de 2026", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        var customId = await app.Get<ExerciseService>().CreateCustomAsync(new ExerciseInput("Supino com pausa", null, MuscleGroupIds.Chest, [], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));

        // Reabre o app (as migrações e a biblioteca são reaplicadas de forma idempotente).
        app = await app.RestartAsync();
        await using (app)
        {
            await using var db = app.CreateProfileDb();
            Assert.Equal(1, await db.Sessions.CountAsync());
            Assert.Equal(101, await db.Exercises.CountAsync(e => !e.IsCustom));
            Assert.True(await db.Exercises.AnyAsync(e => e.Id == customId));
            Assert.True(await db.SessionSets.AllAsync(s => s.WeightKg == 40));
        }
    }

    [Fact]
    public async Task Database_enforces_a_single_active_program()
    {
        await using var app = await TestApp.CreateAsync();
        await using var db = app.CreateProfileDb();
        db.Programs.Add(new TrainingProgram { Name = "A", Status = ProgramStatus.Active });
        db.Programs.Add(new TrainingProgram { Name = "B", Status = ProgramStatus.Active });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_rejects_invalid_set_values()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
        var sessions = app.Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        await using var db = app.CreateProfileDb();
        var set = await db.SessionSets.FirstAsync();
        set.Reps = -3;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}

public class ExerciseLibraryTests
{
    [Fact]
    public async Task Search_ignores_accents_and_case()
    {
        await using var app = await TestApp.CreateAsync();
        var results = await app.Get<ExerciseService>().SearchAsync(new ExerciseFilter("triceps"));
        Assert.Contains(results, e => e.Name == "Tríceps pulley");
    }

    [Fact]
    public async Task Filters_by_muscle_group_and_equipment()
    {
        await using var app = await TestApp.CreateAsync();
        var results = await app.Get<ExerciseService>().SearchAsync(new ExerciseFilter(null, MuscleGroupIds.Chest, EquipmentType.Dumbbell));
        Assert.NotEmpty(results);
        Assert.All(results, e => { Assert.Equal(MuscleGroupIds.Chest, e.PrimaryMuscleGroupId); Assert.Equal(EquipmentType.Dumbbell, e.Equipment); });
    }

    [Fact]
    public async Task Custom_exercise_lifecycle()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ExerciseService>();
        var input = new ExerciseInput("Remada Pendlay", "Pendlay Row", MuscleGroupIds.Back, [MuscleGroupIds.Biceps], EquipmentType.Barbell, ExerciseType.WeightReps, false, "Remada do chão", null, null, 120);

        var id = await service.CreateCustomAsync(input);
        var created = await service.GetAsync(id);
        Assert.NotNull(created);
        Assert.True(created.IsCustom);
        Assert.Equal(MediaSource.Placeholder, created.PrimaryMedia!.Source);
        Assert.Contains(MuscleGroupIds.Biceps, created.SecondaryMuscleGroupIds);

        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCustomAsync(input with { Name = "remada pendlay" }));
        Assert.True(await service.ToggleFavoriteAsync(id));
        Assert.Contains(await service.SearchAsync(new ExerciseFilter(FavoritesOnly: true)), e => e.Id == id);

        // Nunca usado → exclusão definitiva.
        Assert.True(await service.DeleteOrArchiveAsync(id));
        Assert.Null(await service.GetAsync(id));
    }

    [Fact]
    public async Task Exercise_used_in_history_is_archived_not_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ExerciseService>();
        var id = await service.CreateCustomAsync(new ExerciseInput("Meu supino", null, MuscleGroupIds.Chest, [], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));
        var programId = await app.Get<ProgramService>().CreateAsync(new ProgramInput("P", null, TrainingGoal.Strength, null, null, null), true);
        var templateId = await app.Get<TemplateService>().CreateAsync(programId, new TemplateInput("A", null, WeekDays.None));
        await app.Get<TemplateService>().SaveExercisesAsync(templateId, [new PlannedExerciseSpec(id, 3, 0, 5, 5, null, 60, 180, null)]);
        await app.RunSessionAsync(templateId, 60, 5);

        Assert.False(await service.DeleteOrArchiveAsync(id));
        var archived = await service.GetAsync(id);
        Assert.True(archived!.IsArchived);
        Assert.DoesNotContain(await service.SearchAsync(new ExerciseFilter()), e => e.Id == id);
    }

    [Fact]
    public async Task Imported_image_becomes_primary_and_can_be_reset()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ExerciseService>();
        var id = await app.ExerciseIdAsync("supino-reto-barra");
        await service.SetImageAsync(id, new MemoryStream([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]), ".png");

        var exercise = await service.GetAsync(id);
        Assert.Equal(MediaSource.UserImported, exercise!.PrimaryMedia!.Source);
        Assert.True(app.Get<IMediaStorage>().Exists(exercise.PrimaryMedia.Path));

        await service.ResetImageAsync(id);
        Assert.NotEqual(MediaSource.UserImported, (await service.GetAsync(id))!.PrimaryMedia!.Source);
    }

    [Fact]
    public void Bundled_images_have_files_and_real_credits()
    {
        var manifest = ExerciseLibrarySeeder.LoadMediaManifest();
        var keys = ExerciseLibrarySeeder.LoadLibrary().Exercises.Select(e => e.Key).ToHashSet();
        var root = RepoRoot();
        var media = Path.Combine(root, "src", "GymTrack.Mobile", "Resources", "Raw", "media");
        var credits = File.ReadAllText(Path.Combine(root, "docs", "licenses", "imagens-exercicios.md"));

        Assert.True(manifest.Version >= 2);
        Assert.NotEmpty(manifest.Items);
        Assert.Equal(manifest.Items.Count, manifest.Items.Select(i => i.ExerciseKey).Distinct().Count());
        foreach (var item in manifest.Items)
        {
            Assert.Contains(item.ExerciseKey, keys);
            Assert.StartsWith("bundled/exercises/", item.File);
            Assert.False(string.IsNullOrWhiteSpace(item.License), item.ExerciseKey);
            Assert.False(string.IsNullOrWhiteSpace(item.Attribution), item.ExerciseKey);
            Assert.StartsWith("https://", item.SourceUrl);
            Assert.True(File.Exists(Path.Combine(media, item.File)), $"Arquivo ausente: {item.File}");
            Assert.Contains($"`{Path.GetFileName(item.File)}`", credits);

            if (item.Animation is { } animation)
            {
                // GIF da mesma ilustração, ao lado da imagem estática, com crédito próprio e copiado para o aparelho.
                Assert.Equal(Path.ChangeExtension(item.File, ".gif"), animation);
                var path = Path.Combine(media, animation);
                Assert.True(File.Exists(path), $"Arquivo ausente: {animation}");
                Assert.Equal("GIF89a"u8.ToArray(), File.ReadAllBytes(path)[..6]);
                Assert.Contains($"`{Path.GetFileName(animation)}`", credits);
                Assert.Contains(animation, ExerciseLibrarySeeder.BundledMediaFiles());
            }
            // A animação é encontrada a partir do caminho da imagem estática (o mesmo gravado nos snapshots das sessões).
            Assert.Equal(item.Animation, ExerciseLibrarySeeder.AnimationFor(item.File));
        }
        Assert.Contains(manifest.Items, i => i.Animation is not null);
        Assert.Null(ExerciseLibrarySeeder.AnimationFor(MediaPaths.PlaceholderFor(MuscleGroupIds.Chest)));
        Assert.Null(ExerciseLibrarySeeder.AnimationFor("user/foto.jpg"));
        Assert.Null(ExerciseLibrarySeeder.AnimationFor(null));

        // Nenhum arquivo empacotado fica sem registro (e, portanto, sem crédito).
        var registered = manifest.Items.SelectMany(i => new[] { i.File, i.Animation }).OfType<string>().Select(Path.GetFileName).ToHashSet();
        Assert.All(Directory.GetFiles(Path.Combine(media, "bundled", "exercises")), f => Assert.Contains(Path.GetFileName(f), registered));
    }

    [Fact]
    public async Task Library_images_replace_placeholders_on_update_but_keep_user_images()
    {
        var manifest = ExerciseLibrarySeeder.LoadMediaManifest().Items.ToDictionary(i => i.ExerciseKey);
        await using var first = await TestApp.CreateAsync();
        await using (var db = first.CreateDb())
        {
            foreach (var e in await db.Exercises.Include(e => e.Media).Where(e => e.SeedKey != null).ToListAsync())
            {
                var primary = e.Media.Single(m => m.IsPrimary);
                if (manifest.TryGetValue(e.SeedKey!, out var item))
                {
                    Assert.Equal(MediaSource.Bundled, primary.Source);
                    Assert.Equal(item.File, primary.Path);
                    Assert.Equal(item.License, primary.License);
                    Assert.Equal(item.Attribution, primary.Attribution);
                }
                else
                {
                    Assert.Equal(MediaSource.Placeholder, primary.Source);
                }
            }
        }

        // Simula uma instalação feita com o manifesto 1: só placeholders, e uma foto escolhida pelo usuário.
        var bench = await first.ExerciseIdAsync("supino-reto-barra");
        var curl = await first.ExerciseIdAsync("rosca-direta-barra");
        await first.Get<ExerciseService>().SetImageAsync(curl, new MemoryStream([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]), ".png");
        await using (var db = first.CreateDb())
        {
            var exercise = await db.Exercises.Include(e => e.Media).SingleAsync(e => e.Id == bench);
            db.RemoveRange(exercise.Media);
            db.Add(new ExerciseMedia
            {
                ExerciseId = bench, Source = MediaSource.Placeholder, IsPrimary = true, CreatedAt = first.Clock.UtcNow,
                Path = MediaPaths.PlaceholderFor(exercise.PrimaryMuscleGroupId)
            });
            (await db.Settings.SingleAsync()).LibraryVersion = 1001;
            await db.SaveChangesAsync();
        }

        await using var app = await first.RestartAsync();
        var service = app.Get<ExerciseService>();
        Assert.Equal(MediaSource.Bundled, (await service.GetAsync(bench))!.PrimaryMedia!.Source);
        Assert.Equal(MediaSource.UserImported, (await service.GetAsync(curl))!.PrimaryMedia!.Source);

        // "Restaurar imagem" volta para a ilustração da biblioteca, não para o placeholder antigo.
        await service.ResetImageAsync(curl);
        Assert.Equal(MediaSource.Bundled, (await service.GetAsync(curl))!.PrimaryMedia!.Source);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GymTrack.sln"))) return dir.FullName;
        throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}

public class ProgramTests
{
    [Fact]
    public async Task Only_one_program_is_active_at_a_time()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ProgramService>();
        var first = await service.CreateAsync(new ProgramInput("Treino ABC", null, TrainingGoal.Hypertrophy, null, null, null), activate: true);
        var second = await service.CreateAsync(new ProgramInput("Push/Pull/Legs", null, TrainingGoal.Hypertrophy, null, null, null), activate: true);

        var all = await service.ListAsync(null);
        Assert.Single(all, p => p.Status == ProgramStatus.Active);
        Assert.Equal(second, all.Single(p => p.Status == ProgramStatus.Active).Id);

        await service.ActivateAsync(first);
        Assert.Equal(first, (await service.GetActiveAsync())!.Id);
        Assert.Equal(ProgramStatus.Inactive, (await service.GetAsync(second))!.Status);
    }

    [Fact]
    public async Task Archived_program_must_be_unarchived_before_activation()
    {
        await using var app = await TestApp.CreateAsync();
        var service = app.Get<ProgramService>();
        var id = await service.CreateAsync(new ProgramInput("Upper/Lower", null, TrainingGoal.Strength, null, null, null), activate: true);
        await service.ArchiveAsync(id);
        Assert.Null(await service.GetActiveAsync());
        await Assert.ThrowsAsync<DomainException>(() => service.ActivateAsync(id));

        await service.UnarchiveAsync(id);
        await service.ActivateAsync(id);
        Assert.Equal(id, (await service.GetActiveAsync())!.Id);
    }

    [Fact]
    public async Task Duplicate_copies_current_structure_and_keeps_lineage()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("Treino ABCDE", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        var service = app.Get<ProgramService>();

        var copyId = await service.DuplicateAsync(programId);

        var copy = await service.GetAsync(copyId);
        Assert.Equal("Treino ABCDE (cópia)", copy!.Name);
        Assert.Equal(ProgramStatus.Inactive, copy.Status);
        var copiedTemplate = Assert.Single(copy.Templates);
        Assert.Equal(2, copiedTemplate.CurrentVersion!.Exercises.Count);
        var original = await app.Get<TemplateService>().GetAsync(templateId);
        Assert.Equal(original!.LineageId, copiedTemplate.LineageId);
        Assert.NotEqual(original.Id, copiedTemplate.Id);
    }

    [Fact]
    public async Task Validation_errors_are_reported_in_portuguese()
    {
        await using var app = await TestApp.CreateAsync();
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            app.Get<ProgramService>().CreateAsync(new ProgramInput("", null, TrainingGoal.Hypertrophy, null, null, null), false));
        Assert.Contains("Nome é obrigatório.", ex.Errors);
    }
}

public class TemplateVersioningTests
{
    [Fact]
    public async Task Unused_template_is_updated_in_place()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        var templates = app.Get<TemplateService>();

        var result = await templates.SaveExercisesAsync(templateId,
            [new PlannedExerciseSpec(await app.ExerciseIdAsync("supino-reto-barra"), 5, 1, 5, 5, null, 60, 180, null)]);

        Assert.Equal(VersioningDecision.UpdateInPlace, result.Decision);
        var template = await templates.GetAsync(templateId);
        Assert.Single(template!.Versions);
        Assert.Equal(5, template.CurrentVersion!.Exercises.Single().PlannedSets);
    }

    [Fact]
    public async Task Changing_a_used_template_creates_a_new_version_and_preserves_history()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A — Peito", "supino-reto-barra", "crucifixo-halteres");
        var summary = await app.RunSessionAsync(templateId, 40);
        var templates = app.Get<TemplateService>();
        var history = app.Get<HistoryService>();

        // Remove o crucifixo, adiciona tríceps pulley e altera séries do supino.
        var result = await templates.SaveExercisesAsync(templateId,
        [
            new PlannedExerciseSpec(await app.ExerciseIdAsync("supino-reto-barra"), 5, 0, 6, 8, null, 45, 150, null),
            new PlannedExerciseSpec(await app.ExerciseIdAsync("triceps-pulley"), 3, 0, 10, 12, null, 25, 60, null)
        ]);
        await templates.UpdateDetailsAsync(templateId, new TemplateInput("Treino A — Peito e tríceps", null, WeekDays.None));

        Assert.Equal(VersioningDecision.CreateNewVersion, result.Decision);
        Assert.Equal(2, result.VersionNumber);

        var template = await templates.GetAsync(templateId);
        Assert.Equal(2, template!.Versions.Count);
        var v1 = template.Versions.Single(v => v.VersionNumber == 1);
        Assert.Equal(["supino-reto-barra", "crucifixo-halteres"], v1.OrderedExercises.Select(e => e.Exercise!.SeedKey));
        Assert.Equal(3, v1.OrderedExercises.First().PlannedSets);

        // A sessão antiga continua idêntica (snapshot independente).
        var session = await history.GetSessionAsync(summary.SessionId);
        Assert.Equal("Treino A — Peito", session!.Name);
        Assert.Equal(1, session.TemplateVersionNumber);
        Assert.Equal(v1.Id, session.TemplateVersionId);
        Assert.Equal(["Supino reto com barra", "Crucifixo com halteres"], session.OrderedExercises.Select(e => e.ExerciseName));
        Assert.All(session.OrderedExercises, e => Assert.Equal(3, e.PlannedSets));

        // Uma nova sessão usa a versão 2.
        var next = await app.RunSessionAsync(templateId, 45);
        var nextSession = await history.GetSessionAsync(next.SessionId);
        Assert.Equal(2, nextSession!.TemplateVersionNumber);
        Assert.Equal("Treino A — Peito e tríceps", nextSession.Name);
        Assert.Equal(["Supino reto com barra", "Tríceps pulley"], nextSession.OrderedExercises.Select(e => e.ExerciseName));
    }

    [Fact]
    public async Task Saving_identical_structure_does_not_create_versions()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        var templates = app.Get<TemplateService>();
        var current = (await templates.GetAsync(templateId))!.CurrentVersion!.Exercises.Single();

        var result = await templates.SaveExercisesAsync(templateId,
            [new PlannedExerciseSpec(current.ExerciseId, current.PlannedSets, current.WarmupSets, current.RepsMin, current.RepsMax, current.DurationSeconds, current.SuggestedWeightKg, current.RestSeconds, current.Notes)]);

        Assert.Equal(VersioningDecision.NoChanges, result.Decision);
        Assert.Single((await templates.GetAsync(templateId))!.Versions);
    }

    [Fact]
    public async Task Used_template_is_archived_instead_of_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);

        Assert.False(await app.Get<TemplateService>().DeleteOrArchiveAsync(templateId));
        Assert.True((await app.Get<TemplateService>().GetAsync(templateId))!.IsArchived);
        Assert.Single(await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()));
    }
}
