using GymTrack.Application;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure;
using GymTrack.Infrastructure.Media;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.IntegrationTests;

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc);
    public DateTime LocalNow => UtcNow.AddHours(-3);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);

    public void Advance(TimeSpan span) => UtcNow = UtcNow.Add(span);
}

/// <summary>Instância completa do app (DI + SQLite em arquivo + pastas de mídia/backup) para testes.</summary>
public sealed class TestApp : IAsyncDisposable
{
    private bool _ownsRoot;

    private TestApp(string root, FakeClock clock, ServiceProvider services, bool ownsRoot)
    {
        Root = root;
        Clock = clock;
        Services = services;
        _ownsRoot = ownsRoot;
    }

    public string Root { get; }
    public FakeClock Clock { get; }
    public ServiceProvider Services { get; }

    public static async Task<TestApp> CreateAsync(string? root = null, FakeClock? clock = null, bool ownsRoot = true)
    {
        root ??= Path.Combine(Path.GetTempPath(), "gymtrack-tests", Guid.NewGuid().ToString("N"));
        clock ??= new FakeClock();
        var options = new StorageOptions
        {
            DatabasePath = Path.Combine(root, "data", "gymtrack.db3"),
            MediaRootPath = Path.Combine(root, "media"),
            BackupsPath = Path.Combine(root, "backups"),
            AppVersion = "1.0.0-test"
        };
        var services = new ServiceCollection();
        services.AddGymTrackInfrastructure(options);
        services.AddGymTrackApplication();
        services.AddSingleton<IClock>(clock);
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        return new TestApp(root, clock, provider, ownsRoot);
    }

    /// <summary>Simula fechar e reabrir o aplicativo (novo container de DI sobre o mesmo banco).</summary>
    public async Task<TestApp> RestartAsync()
    {
        _ownsRoot = false;
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        return await CreateAsync(Root, Clock, ownsRoot: true);
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public GymTrackDbContext CreateDb() => Get<IDbContextFactory<GymTrackDbContext>>().CreateDbContext();

    public async Task<Guid> ExerciseIdAsync(string seedKey)
    {
        await using var db = CreateDb();
        return await db.Exercises.Where(e => e.SeedKey == seedKey).Select(e => e.Id).SingleAsync();
    }

    public async Task<(Guid ProgramId, Guid TemplateId)> CreateProgramAsync(string name, bool activate, string templateName, params string[] exerciseKeys)
    {
        var programs = Get<ProgramService>();
        var templates = Get<TemplateService>();
        var programId = await programs.CreateAsync(new ProgramInput(name, null, TrainingGoal.Hypertrophy, Clock.Today, null, null), activate);
        var templateId = await templates.CreateAsync(programId, new TemplateInput(templateName, null, WeekDays.None));
        var specs = new List<PlannedExerciseSpec>();
        foreach (var key in exerciseKeys)
            specs.Add(new PlannedExerciseSpec(await ExerciseIdAsync(key), 3, 0, 8, 12, null, 40, 90, null));
        await templates.SaveExercisesAsync(templateId, specs);
        return (programId, templateId);
    }

    /// <summary>Executa um treino completo: todas as séries com a carga informada e 10 repetições.</summary>
    public async Task<SessionSummaryResult> RunSessionAsync(Guid templateId, decimal weightKg, int reps = 10)
    {
        var sessions = Get<SessionService>();
        var id = await sessions.StartFromTemplateAsync(templateId);
        var session = (await sessions.GetAsync(id))!;
        foreach (var set in session.Exercises.SelectMany(e => e.Sets))
        {
            await sessions.UpdateSetAsync(new SetUpdate(set.Id, reps, weightKg, null, null, null, null, set.SetType, null));
            await sessions.SetCompletedAsync(set.Id, true);
        }
        Clock.Advance(TimeSpan.FromMinutes(50));
        var summary = await sessions.FinishAsync(id);
        Clock.Advance(TimeSpan.FromDays(2));
        return summary;
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (_ownsRoot && Directory.Exists(Root))
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { /* arquivos temporários; ignorar */ }
        }
    }
}
