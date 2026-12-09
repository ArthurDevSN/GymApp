using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

public class BackupTests
{
    private static async Task<(int Programs, int Sessions, int Sets, int Custom)> CountsAsync(TestApp app)
    {
        await using var db = app.CreateDb();
        return (await db.Programs.CountAsync(), await db.Sessions.CountAsync(), await db.SessionSets.CountAsync(), await db.Exercises.CountAsync(e => e.IsCustom));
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
        await using var db = app.CreateDb();
        Assert.True(await db.Programs.AnyAsync(p => p.Name == "Criado depois"));
    }
}

public class SampleDataAndExportTests
{
    [Fact]
    public async Task Sample_data_can_be_loaded_and_removed_without_touching_real_data()
    {
        await using var app = await TestApp.CreateAsync();
        var (realProgram, realTemplate) = await app.CreateProgramAsync("Meu programa", true, "A", "supino-reto-barra");
        var realSession = await app.RunSessionAsync(realTemplate, 40);
        var samples = app.Get<SampleDataService>();

        await samples.LoadAsync();
        Assert.True(await samples.HasSampleDataAsync());
        var sessions = await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        Assert.True(sessions.Count(s => s.IsSample) >= 20);
        Assert.Equal(realProgram, (await app.Get<ProgramService>().GetActiveAsync())!.Id); // não substitui o programa ativo

        var overview = await app.Get<ProgressService>().GetOverviewAsync(ProgressRange.Days90);
        Assert.True(overview.TotalSessions > 20);
        var bench = await app.ExerciseIdAsync("supino-reto-barra");
        var progress = await app.Get<ProgressService>().GetExerciseProgressAsync(bench, ProgressRange.All);
        Assert.True(progress.Sessions.Count > 5);
        Assert.True(progress.Sessions.Max(s => s.BestWeight) > progress.Sessions.Min(s => s.BestWeight)); // progressão de carga no exemplo

        await samples.RemoveAsync();
        Assert.False(await samples.HasSampleDataAsync());
        var remaining = await app.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        Assert.Equal(realSession.SessionId, Assert.Single(remaining).Id);
        Assert.NotNull(await app.Get<ProgramService>().GetAsync(realProgram));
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
