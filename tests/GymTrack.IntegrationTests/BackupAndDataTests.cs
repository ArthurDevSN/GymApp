using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

public class BackupTests
{
    private static async Task<(int Programs, int Sessions, int Sets, int Custom)> CountsAsync(TestApp app)
    {
        await using var db = app.CreateAllProfilesDb(); // o backup cobre todos os perfis
        return (await db.Programs.IgnoreQueryFilters().CountAsync(), await db.Sessions.IgnoreQueryFilters().CountAsync(),
            await db.SessionSets.IgnoreQueryFilters().CountAsync(), await db.Exercises.IgnoreQueryFilters().CountAsync(e => e.IsCustom));
    }

    [Fact]
    public async Task Full_backup_round_trip_restores_programs_versions_sessions_settings_and_images()
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("Hipertrofia — Dezembro de 2026", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        await app.RunSessionAsync(templateId, 40);
        await app.Get<TemplateService>().SaveExercisesAsync(templateId,
            [new GymTrack.Domain.Services.PlannedExerciseSpec(await app.ExerciseIdAsync("supino-reto-barra"), 5, 0, 5, 5, null, 60, 180, null)]);
        await app.RunSessionAsync(templateId, 45);
        var customId = await app.Get<ExerciseService>().CreateCustomAsync(new ExerciseInput("Supino com correntes", null, 1, [4], EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));
        await app.Get<ExerciseService>().SetImageAsync(customId, new MemoryStream(Encoding.UTF8.GetBytes("imagem-fake")), ".jpg");
        await app.Get<SettingsService>().UpdateAsync(s => { s.WeightUnit = WeightUnit.Lb; s.DefaultRestSeconds = 150; });
        var before = await CountsAsync(app);

        var backupPath = await app.Get<IBackupService>().CreateBackupAsync(Path.Combine(app.Root, "export"));
        var info = await app.Get<IBackupService>().InspectAsync(backupPath);
        Assert.Equal(1, info.Programs);
        Assert.Equal(2, info.Sessions);
        Assert.Equal(1, info.MediaFiles);

        // Altera tudo após o backup.
        await app.Get<ProgramService>().DeleteAsync(programId);
        foreach (var s in await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter()))
            await app.Get<SessionService>().DeleteCompletedAsync(s.Id);
        await app.Get<ProgramService>().CreateAsync(new ProgramInput("Outro", null, TrainingGoal.Strength, null, null, null), true);
        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Kg);
        foreach (var file in app.Get<IMediaStorage>().ListUserFiles())
            File.Delete(app.Get<IMediaStorage>().GetFullPath(file));

        await app.Get<IBackupService>().RestoreAsync(backupPath);

        Assert.Equal(before, await CountsAsync(app));
        var program = await app.Get<ProgramService>().GetAsync(programId);
        Assert.Equal(2, program!.Templates.Single().Versions.Count);
        var settings = await app.Get<SettingsService>().GetAsync();
        Assert.Equal(WeightUnit.Lb, settings.WeightUnit);
        Assert.Equal(150, settings.DefaultRestSeconds);
        var custom = await app.Get<ExerciseService>().GetAsync(customId);
        Assert.True(app.Get<IMediaStorage>().Exists(custom!.PrimaryMedia!.Path));
        var records = await app.Get<PersonalRecordService>().GetForExerciseAsync(await app.ExerciseIdAsync("supino-reto-barra"));
        Assert.Equal(45m, records.Single(r => r.RecordType == RecordType.MaxWeight).Value);
        Assert.Single(Directory.GetFiles(Path.Combine(app.Root, "backups", "pre-restore"), "*.zip"));
    }

    [Fact]
    public async Task Invalid_files_are_rejected_without_changes()
    {
        await using var app = await TestApp.CreateAsync();
        await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
        var backup = app.Get<IBackupService>();
        var folder = Directory.CreateDirectory(Path.Combine(app.Root, "bad")).FullName;

        var garbage = Path.Combine(folder, "lixo.zip");
        await File.WriteAllBytesAsync(garbage, RandomNumberGenerator.GetBytes(256));
        await Assert.ThrowsAsync<BackupValidationException>(() => backup.InspectAsync(garbage));
        await Assert.ThrowsAsync<BackupValidationException>(() => backup.RestoreAsync(garbage));

        var wrongFormat = Path.Combine(folder, "outro.zip");
        using (var zip = ZipFile.Open(wrongFormat, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("manifest.json");
            await using var w = new StreamWriter(entry.Open());
            await w.WriteAsync("{\"format\":\"OutroApp\",\"formatVersion\":1}");
        }
        await Assert.ThrowsAsync<BackupValidationException>(() => backup.RestoreAsync(wrongFormat));

        var newer = Path.Combine(folder, "futuro.zip");
        using (var zip = ZipFile.Open(newer, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("manifest.json");
            await using var w = new StreamWriter(entry.Open());
            await w.WriteAsync("{\"format\":\"GymTrack.Backup\",\"formatVersion\":99}");
        }
        var ex = await Assert.ThrowsAsync<BackupValidationException>(() => backup.RestoreAsync(newer));
        Assert.Contains("versão mais nova", ex.Message);

        Assert.Equal(1, (await CountsAsync(app)).Programs);
    }

    [Fact]
    public async Task Tampered_backup_fails_integrity_check()
    {
        await using var app = await TestApp.CreateAsync();
        await app.CreateProgramAsync("P", true, "A", "supino-reto-barra");
        var path = await app.Get<IBackupService>().CreateBackupAsync(Path.Combine(app.Root, "export"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("data.json")!.Delete();
            var entry = zip.CreateEntry("data.json");
            await using var w = new StreamWriter(entry.Open());
            await w.WriteAsync("{\"programs\":[]}");
        }
        var ex = await Assert.ThrowsAsync<BackupValidationException>(() => app.Get<IBackupService>().RestoreAsync(path));
        Assert.Contains("integridade", ex.Message);
    }

    [Fact]
    public async Task Failure_during_restore_leaves_the_database_untouched()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("Original", true, "A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        var path = await app.Get<IBackupService>().CreateBackupAsync(Path.Combine(app.Root, "export"));

        // Gera um backup "válido" (hash correto) mas que viola uma restrição do banco (repetições negativas).
        string json;
        using (var zip = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(zip.GetEntry("data.json")!.Open()))
            json = await reader.ReadToEndAsync();
        json = json.Replace("\"reps\":10", "\"reps\":-10");
        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        string manifest;
        using (var zip = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open()))
            manifest = await reader.ReadToEndAsync();
        manifest = System.Text.RegularExpressions.Regex.Replace(manifest, "\"dataSha256\":\"[0-9A-F]+\"", $"\"dataSha256\":\"{hash}\"");
        var broken = Path.Combine(app.Root, "export", "quebrado.zip");
        using (var zip = ZipFile.Open(broken, ZipArchiveMode.Create))
        {
            await using (var s = zip.CreateEntry("manifest.json").Open()) await s.WriteAsync(Encoding.UTF8.GetBytes(manifest));
            await using (var s = zip.CreateEntry("data.json").Open()) await s.WriteAsync(bytes);
        }

        // Dados atuais diferentes do backup.
        await app.Get<ProgramService>().CreateAsync(new ProgramInput("Criado depois", null, TrainingGoal.Strength, null, null, null), false);
        var before = await CountsAsync(app);

        await Assert.ThrowsAnyAsync<Exception>(() => app.Get<IBackupService>().RestoreAsync(broken));

        Assert.Equal(before, await CountsAsync(app));
        await using var db = app.CreateProfileDb();
        Assert.True(await db.Programs.AnyAsync(p => p.Name == "Criado depois"));
    }

    private sealed record AllCounts(int Profiles, int Programs, int Sessions, int Sets, int Weights, int Circumferences,
        int ActivityDays, int ActivitySessions, int Water, int Cycles, int CyclePhases, int Reminders);

    private static async Task<AllCounts> AllCountsAsync(TestApp app)
    {
        await using var db = app.CreateAllProfilesDb();
        return new AllCounts(await db.Profiles.CountAsync(), await db.Programs.IgnoreQueryFilters().CountAsync(),
            await db.Sessions.IgnoreQueryFilters().CountAsync(), await db.SessionSets.IgnoreQueryFilters().CountAsync(),
            await db.BodyMeasurements.IgnoreQueryFilters().CountAsync(), await db.BodyCircumferences.IgnoreQueryFilters().CountAsync(),
            await db.DailyHealthValues.IgnoreQueryFilters().CountAsync(), await db.ActivitySessions.IgnoreQueryFilters().CountAsync(),
            await db.WaterEntries.IgnoreQueryFilters().CountAsync(), await db.TrainingCycles.IgnoreQueryFilters().CountAsync(),
            await db.TrainingCyclePhases.IgnoreQueryFilters().CountAsync(), await db.Reminders.IgnoreQueryFilters().CountAsync());
    }

    /// <summary>
    /// Reescreve um backup atual como um de formato anterior: tira as listas e as colunas que vieram depois desse
    /// formato (veja <see cref="BackupService.CurrentFormatVersion"/>) e refaz o hash do manifesto.
    /// </summary>
    private static async Task RewriteAsFormatAsync(string path, int formatVersion)
    {
        string[] Lists(int from) => from switch
        {
            3 => ["bodyMeasurements"],
            5 => ["bodyCircumferences", "progressPhotos"],
            6 => ["dailyHealthValues", "activitySessions", "importBatches", "healthConnections"],
            7 => ["foods", "profileFoodStates", "foodEntries", "favoriteMeals", "favoriteMealItems", "waterEntries"],
            8 => ["trainingCycles", "trainingCyclePhases"],
            9 => ["reminders"],
            _ => []
        };
        (string List, string[] Properties)[] Columns(int from) => from switch
        {
            4 => [("profiles", ["experienceLevel"]),
                  ("profileSettings", ["dailyStepGoal", "dailyCalorieGoalKcal", "dailyProteinGoalG", "dailyCarbsGoalG",
                      "dailyFatGoalG", "dailyFiberGoalG", "dailyWaterGoalMl"])],
            5 => [("bodyMeasurements", ["leanMassKg", "fatMassKg", "muscleMassKg", "notes"])],
            8 => [("templateExercises", ["groupNumber"]),
                  ("sessionExercises", ["groupNumber", "replacedExerciseId", "replacedExerciseName"]),
                  ("profileSettings", ["barWeightKg", "availablePlatesKg", "warmupScheme", "warmupRestSeconds"])],
            9 => [("profileSettings", ["dashboardCards", "dashboardIndicators"])],
            _ => []
        };

        JsonObject data, manifest;
        using (var zip = ZipFile.OpenRead(path))
        {
            data = JsonNode.Parse(await new StreamReader(zip.GetEntry("data.json")!.Open()).ReadToEndAsync())!.AsObject();
            manifest = JsonNode.Parse(await new StreamReader(zip.GetEntry("manifest.json")!.Open()).ReadToEndAsync())!.AsObject();
        }
        for (var later = formatVersion + 1; later <= BackupService.CurrentFormatVersion; later++)
        {
            foreach (var list in Lists(later))
                Assert.True(data.Remove(list), $"lista {list} ausente no backup atual");
            foreach (var (list, properties) in Columns(later))
            {
                if (data[list] is not JsonArray items) continue; // a lista já saiu com um formato anterior
                foreach (var item in items)
                    foreach (var property in properties)
                        item!.AsObject().Remove(property);
            }
        }
        var bytes = Encoding.UTF8.GetBytes(data.ToJsonString());
        manifest["formatVersion"] = formatVersion;
        manifest["dataSha256"] = Convert.ToHexString(SHA256.HashData(bytes));

        File.Delete(path);
        using var rewritten = ZipFile.Open(path, ZipArchiveMode.Create);
        await using (var s = rewritten.CreateEntry("manifest.json").Open()) await s.WriteAsync(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        await using (var s = rewritten.CreateEntry("data.json").Open()) await s.WriteAsync(bytes);
    }

    /// <summary>
    /// Backups de versões anteriores do GymTrack (formatos 2 a 8, inclusive os gerados pelo antigo app para computador,
    /// que usava este mesmo formato) não têm as listas nem as colunas criadas depois: continuam restaurando, com o que
    /// trazem, e o que não trazem não é inventado.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task Backups_in_older_formats_still_restore_with_the_data_they_carry(int formatVersion)
    {
        await using var app = await TestApp.CreateAsync();
        var (programId, templateId) = await app.CreateProgramAsync("Programa de antes", true, "A", "supino-reto-barra");
        await app.RunSessionAsync(templateId, 40);
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null,
            new BodyEntryInput(app.Clock.Today, new TimeOnly(7, 0), 80m, 20m, Notes: "Em jejum", LeanMassKg: 64m));
        await using (var db = app.CreateProfileDb())
        {
            (await db.Profiles.SingleAsync(p => p.Id == app.ProfileId)).ExperienceLevel = ExperienceLevel.Intermediate;
            var current = await db.ProfileSettings.SingleAsync();
            current.DailyStepGoal = 9000;
            current.DashboardCards = DashboardLayout.Default.WithVisibility(DashboardCard.Steps, true).CardsValue; // formato 9
            db.Reminders.Add(ReminderRules.CreateDefault(ReminderKind.Weight)); // formato 9
            await db.SaveChangesAsync();
        }
        await app.Get<SampleDataService>().LoadAsync(); // treinos, peso, medidas, atividade e água num perfil de exemplo
        var before = await AllCountsAsync(app);
        Assert.True(before is { Profiles: 2, Weights: > 1, Circumferences: > 0, ActivityDays: > 0, ActivitySessions: > 0, Water: > 0, Cycles: > 0, Reminders: 1 });

        var path = await app.Get<IBackupService>().CreateBackupAsync(Path.Combine(app.Root, "export"));
        await RewriteAsFormatAsync(path, formatVersion);
        Assert.Equal(formatVersion, (await app.Get<IBackupService>().InspectAsync(path)).FormatVersion);

        await app.Get<ProgramService>().CreateAsync(new ProgramInput("Criado depois", null, TrainingGoal.Strength, null, null, null), false);
        await app.Get<IBackupService>().RestoreAsync(path);

        Assert.Equal(before with
        {
            Weights = formatVersion >= 3 ? before.Weights : 0,
            Circumferences = formatVersion >= 5 ? before.Circumferences : 0,
            ActivityDays = formatVersion >= 6 ? before.ActivityDays : 0,
            ActivitySessions = formatVersion >= 6 ? before.ActivitySessions : 0,
            Water = formatVersion >= 7 ? before.Water : 0,
            Cycles = formatVersion >= 8 ? before.Cycles : 0,
            CyclePhases = formatVersion >= 8 ? before.CyclePhases : 0,
            Reminders = 0 // os lembretes chegaram no formato 9
        }, await AllCountsAsync(app));
        await using (var db = app.CreateProfileDb())
        {
            Assert.False(await db.Programs.AnyAsync(p => p.Name == "Criado depois"));
            var profile = await db.Profiles.SingleAsync(p => p.Id == app.ProfileId);
            var settings = await db.ProfileSettings.SingleAsync();
            (ExperienceLevel, int?) details = formatVersion >= 4 ? (ExperienceLevel.Intermediate, 9000) : (ExperienceLevel.NotInformed, null);
            Assert.Equal(details, (profile.ExperienceLevel, settings.DailyStepGoal));
            Assert.Null(settings.DashboardCards); // antes do formato 9: o Início padrão
            Assert.True(DashboardLayout.Parse(settings.DashboardCards, settings.DashboardIndicators).IsDefault);
            if (formatVersion >= 3)
            {
                var weight = await db.BodyMeasurements.SingleAsync(m => m.WeightKg == 80m);
                (string?, decimal?) composition = formatVersion >= 5 ? ("Em jejum", 64m) : (null, null);
                Assert.Equal(composition, (weight.Notes, weight.LeanMassKg));
                Assert.Equal(((decimal?)80m, (decimal?)20m), (weight.WeightKg, weight.BodyFatPercent));
            }
        }
        Assert.Equal("Programa de antes", (await app.Get<ProgramService>().GetAsync(programId))!.Name);
        var records = await app.Get<PersonalRecordService>().GetForExerciseAsync(await app.ExerciseIdAsync("supino-reto-barra"));
        Assert.Equal(40m, records.Single(r => r.RecordType == RecordType.MaxWeight).Value); // recalculados na restauração
    }
}

public class SampleDataAndExportTests
{
    [Fact]
    public async Task Sample_data_lives_in_its_own_profile_and_is_removed_whole()
    {
        await using var app = await TestApp.CreateAsync();
        var realProfile = app.ProfileId;
        var (realProgram, realTemplate) = await app.CreateProgramAsync("Meu programa", true, "A", "supino-reto-barra");
        var realSession = await app.RunSessionAsync(realTemplate, 40);
        var samples = app.Get<SampleDataService>();

        var sampleProfile = await samples.LoadAsync();
        Assert.True(await samples.HasSampleDataAsync());
        Assert.Equal(realProfile, app.ProfileId); // carregar não troca de perfil
        var mine = await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        Assert.Equal(realSession.SessionId, Assert.Single(mine).Id); // o exemplo não se mistura aos dados reais
        var sample = Assert.Single(await app.Get<ProfileService>().ListAsync(), p => p.IsSample);
        Assert.Equal(sampleProfile, sample.Id);
        Assert.Equal(SampleDataService.SampleProfileName, sample.Name);
        await Assert.ThrowsAsync<DomainException>(() => samples.LoadAsync()); // um perfil de exemplo por vez

        await app.SwitchToAsync(sampleProfile);
        var sessions = await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        Assert.True(sessions.Count >= 20);
        Assert.All(sessions, s => Assert.True(s.IsSample));
        Assert.NotNull(await app.Get<ProgramService>().GetActiveAsync()); // o exemplo tem o próprio programa ativo
        var overview = await app.Get<ProgressService>().GetOverviewAsync(ProgressRange.Days90);
        Assert.True(overview.TotalSessions > 20);
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        var progress = await app.Get<ProgressService>().GetExerciseProgressAsync(bench, ProgressRange.All);
        Assert.True(progress.Sessions.Count > 5);
        Assert.True(progress.Sessions.Max(s => s.BestWeight) > progress.Sessions.Min(s => s.BestWeight)); // progressão de carga no exemplo

        await app.SwitchToAsync(realProfile);
        Assert.Equal(realProgram, (await app.Get<ProgramService>().GetActiveAsync())!.Id); // não substitui o programa ativo

        await samples.RemoveAsync();
        Assert.False(await samples.HasSampleDataAsync());
        Assert.DoesNotContain(await app.Get<ProfileService>().ListAsync(), p => p.IsSample);
        var remaining = await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        Assert.Equal(realSession.SessionId, Assert.Single(remaining).Id);
        Assert.NotNull(await app.Get<ProgramService>().GetAsync(realProgram));
        await using var db = app.CreateAllProfilesDb();
        Assert.False(await db.Sessions.AnyAsync(s => s.IsSample));
        Assert.Equal(1, await db.Profiles.CountAsync());
    }

    [Fact]
    public async Task Removing_sample_data_from_inside_the_sample_profile_returns_to_a_real_profile()
    {
        await using var app = await TestApp.CreateAsync();
        var realProfile = app.ProfileId;
        var samples = app.Get<SampleDataService>();
        await app.SwitchToAsync(await samples.LoadAsync(includeHistory: false));

        await samples.RemoveAsync();

        Assert.Equal(realProfile, app.ProfileId);
        Assert.Equal(realProfile, Assert.Single(await app.Get<ProfileService>().ListAsync()).Id);
    }

    [Fact]
    public async Task Csv_export_contains_every_set()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, templateId) = await app.CreateProgramAsync("P", true, "Treino A", "supino-reto-barra", "crucifixo-halteres");
        await app.RunSessionAsync(templateId, 40);

        var csv = await app.Get<CsvExportService>().BuildCsvAsync();

        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1 + 6, lines.Length);
        Assert.StartsWith("Data;Início;Fim", lines[0]);
        Assert.Contains("Supino reto com barra", csv);
    }
}
