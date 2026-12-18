// Gera, com o código da versão anterior aos perfis, um banco "real" usado pelo teste de migração AddProfiles.
using System.Text;
using GymTrack.Application;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var output = Path.GetFullPath(args[0]);
if (Directory.Exists(output)) Directory.Delete(output, true);
var clock = new FixedClock();
var options = new StorageOptions
{
    DatabasePath = Path.Combine(output, "data", "gymtrack.db3"),
    MediaRootPath = Path.Combine(output, "media"),
    BackupsPath = Path.Combine(output, "backups"),
    AppVersion = "1.0.0"
};
var services = new ServiceCollection();
services.AddGymTrackInfrastructure(options);
services.AddGymTrackApplication();
services.AddSingleton<IClock>(clock);
var provider = services.BuildServiceProvider();
await provider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
T Get<T>() where T : notnull => provider.GetRequiredService<T>();

async Task<Guid> Ex(string key)
{
    await using var db = Get<IDbContextFactory<GymTrackDbContext>>().CreateDbContext();
    return await db.Exercises.Where(e => e.SeedKey == key).Select(e => e.Id).SingleAsync();
}

static ExerciseInput Personal(Exercise e, string? notes, int? rest) =>
    new(e.Name, e.NameEn, e.PrimaryMuscleGroupId, e.SecondaryMuscleGroupIds.ToList(), e.Equipment, e.Type, e.IsUnilateral,
        e.Description, e.Instructions, notes, rest);

static PlannedExerciseSpec Spec(Guid id, int sets, int warmup, int min, int max, decimal weight, int rest, string? notes = null) =>
    new(id, sets, warmup, min, max, null, weight, rest, notes);

async Task Run(Guid templateId, decimal weight, int reps = 8)
{
    var sessions = Get<SessionService>();
    var id = await sessions.StartFromTemplateAsync(templateId);
    var session = (await sessions.GetAsync(id))!;
    foreach (var set in session.Exercises.SelectMany(e => e.Sets))
    {
        await sessions.UpdateSetAsync(new SetUpdate(set.Id, reps, set.SetType == SetType.Warmup ? weight / 2 : weight, null, null, 8, 2, set.SetType, null));
        await sessions.SetCompletedAsync(set.Id, true);
    }
    clock.Advance(TimeSpan.FromMinutes(55));
    await sessions.FinishAsync(id);
    clock.Advance(TimeSpan.FromDays(2));
}

// 1. Preferências diferentes das padrão.
await Get<SettingsService>().UpdateAsync(s =>
{
    s.Theme = ThemePreference.Light; s.WeightUnit = WeightUnit.Lb; s.DefaultRestSeconds = 120; s.AutoStartRestTimer = false;
    s.SoundEnabled = false; s.KeepScreenOn = false; s.ShowRpe = true; s.ShowRir = true; s.WeightIncrementKg = 1.25m;
    s.FirstDayOfWeek = DayOfWeek.Sunday;
});

// 2. Camada pessoal do catálogo: favoritos, anotações, descanso, ocultos e imagem importada em exercício da biblioteca.
var exercises = Get<ExerciseService>();
var bench = await Ex("supino-reto-barra");
var fly = await Ex("crucifixo-halteres");
var squat = await Ex("agachamento-livre");
var row = await Ex("remada-curvada-barra");
var hack = await Ex("agachamento-hack");
await exercises.ToggleFavoriteAsync(bench);
await exercises.ToggleFavoriteAsync(squat);
await exercises.UpdateAsync(bench, Personal((await exercises.GetAsync(bench))!, "Pegada média, escápulas aduzidas", 150));
await exercises.UpdateAsync(fly, Personal((await exercises.GetAsync(fly))!, null, 75));
await exercises.SetImageAsync(squat, new MemoryStream(Encoding.UTF8.GetBytes("foto do agachamento (usuário)")), ".jpg");
await exercises.DeleteOrArchiveAsync(hack); // biblioteca: arquivado (oculto)

// 3. Personalizados: um usado, com imagem própria; outro nunca usado.
var custom = await exercises.CreateCustomAsync(new ExerciseInput("Supino com pausa", "Paused bench press", MuscleGroupIds.Chest,
    [MuscleGroupIds.Triceps, MuscleGroupIds.Shoulders], EquipmentType.Barbell, ExerciseType.WeightReps, false,
    "Pausa de 2 s no peito.", "Desça controlado, pause e suba.", "Usar 80% da carga do supino", 180));
await exercises.SetImageAsync(custom, new MemoryStream(Encoding.UTF8.GetBytes("foto do supino com pausa (usuário)")), ".png");
var plank = await exercises.CreateCustomAsync(new ExerciseInput("Prancha com anilha", null, MuscleGroupIds.Abs, [],
    EquipmentType.Bodyweight, ExerciseType.Duration, false, null, null, null, null));
await exercises.ToggleFavoriteAsync(plank);

// 4. Programas: o ativo com duas fichas (A ganha nova versão depois de usada) e um inativo.
var programs = Get<ProgramService>();
var templates = Get<TemplateService>();
var main = await programs.CreateAsync(new ProgramInput("Hipertrofia — Outubro", "ABC adaptado", TrainingGoal.Hypertrophy,
    new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31), "Foco em peito"), activate: true);
var a = await templates.CreateAsync(main, new TemplateInput("Treino A — Peito", "Aquecer o ombro", WeekDays.Monday | WeekDays.Thursday));
await templates.SaveExercisesAsync(a, [Spec(bench, 4, 1, 6, 10, 60, 120, "Última série até a falha"), Spec(custom, 3, 0, 8, 10, 50, 150), Spec(fly, 3, 0, 10, 12, 14, 90)]);
var b = await templates.CreateAsync(main, new TemplateInput("Treino B — Costas e pernas", null, WeekDays.Tuesday | WeekDays.Friday));
await templates.SaveExercisesAsync(b, [Spec(squat, 4, 1, 6, 8, 80, 150), Spec(row, 3, 0, 8, 12, 50, 120)]);
var old = await programs.CreateAsync(new ProgramInput("Força — Antigo", null, TrainingGoal.Strength, null, null, null), activate: false);
var full = await templates.CreateAsync(old, new TemplateInput("Corpo inteiro", null, WeekDays.None));
await templates.SaveExercisesAsync(full, [Spec(squat, 5, 0, 5, 5, 90, 180), Spec(bench, 5, 0, 5, 5, 70, 180)]);

for (var week = 0; week < 3; week++)
{
    await Run(a, 60 + week * 2.5m);
    await Run(b, 80 + week * 5);
}
await templates.SaveExercisesAsync(a, [Spec(bench, 5, 1, 5, 5, 70, 180), Spec(fly, 3, 0, 10, 12, 16, 90)]); // nova versão
await Run(a, 72.5m, reps: 5);
await Run(full, 95, reps: 5);

// 5. Dados de exemplo (programa e 8 semanas de treinos marcados como exemplo).
await Get<SampleDataService>().LoadAsync();

// 6. Treino em andamento, com uma série feita.
var sessionsService = Get<SessionService>();
var current = await sessionsService.StartFromTemplateAsync(b);
var first = (await sessionsService.GetAsync(current))!.Exercises.OrderBy(e => e.SortOrder).First().Sets.OrderBy(s => s.SetNumber).First();
await sessionsService.UpdateSetAsync(new SetUpdate(first.Id, 8, 85, null, null, 7.5m, 3, first.SetType, "Boa"));
await sessionsService.SetCompletedAsync(first.Id, true);

// 7. Backup no formato 1, com o mesmo conteúdo do banco.
var backupPath = await Get<IBackupService>().CreateBackupAsync(Path.Combine(output, "export"));
File.Move(backupPath, Path.Combine(output, "backup-v1.zip"));
Directory.Delete(Path.Combine(output, "export"), true);

await provider.DisposeAsync();
SqliteConnection.ClearAllPools();
await using (var connection = new SqliteConnection($"Data Source={options.DatabasePath};Pooling=False"))
{
    await connection.OpenAsync();
    foreach (var sql in new[] { "PRAGMA wal_checkpoint(TRUNCATE);", "VACUUM;", "PRAGMA journal_mode = DELETE;" })
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
foreach (var extra in new[] { "-wal", "-shm" })
    if (File.Exists(options.DatabasePath + extra)) File.Delete(options.DatabasePath + extra);
if (Directory.Exists(options.BackupsPath)) Directory.Delete(options.BackupsPath, true);
Console.WriteLine($"ok: {output}");

sealed class FixedClock : IClock
{
    public DateTime UtcNow { get; private set; } = new(2026, 10, 1, 13, 0, 0, DateTimeKind.Utc);
    public DateTime LocalNow => UtcNow.AddHours(-3);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);
    public void Advance(TimeSpan span) => UtcNow = UtcNow.Add(span);
}
