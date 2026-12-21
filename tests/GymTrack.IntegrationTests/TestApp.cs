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

    public DateTime ToUtc(DateTime local) => DateTime.SpecifyKind(local.AddHours(3), DateTimeKind.Utc);
    public DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc.AddHours(-3), DateTimeKind.Unspecified);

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

    public const string DefaultProfileName = "Perfil de teste";

    /// <param name="enterProfile">
    /// Como o app ao abrir: entra no último perfil usado; em banco sem perfil, cria o "Perfil de teste" e entra nele.
    /// </param>
    public static async Task<TestApp> CreateAsync(string? root = null, FakeClock? clock = null, bool ownsRoot = true,
        bool enterProfile = true)
    {
        root ??= NewRoot();
        clock ??= new FakeClock();
        var provider = BuildServices(root, clock);
        try
        {
            await provider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        }
        catch
        {
            await provider.DisposeAsync();
            SqliteConnection.ClearAllPools();
            throw;
        }
        var app = new TestApp(root, clock, provider, ownsRoot);
        if (enterProfile) await app.EnterProfileAsync();
        return app;
    }

    public static string NewRoot() => Path.Combine(Path.GetTempPath(), "gymtrack-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Container de DI do app sobre a pasta indicada, sem inicializar o banco.</summary>
    public static ServiceProvider BuildServices(string root, IClock clock)
    {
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
        services.AddSingleton(clock);
        // Plataforma de saúde e instalação só dos testes (no app, cada sistema registra as suas).
        services.AddSingleton<FakeHealthDataProvider>();
        services.AddSingleton<IHealthDataProvider>(sp => sp.GetRequiredService<FakeHealthDataProvider>());
        services.AddSingleton<FakeInstallation>();
        services.AddSingleton<IAppInstallation>(sp => sp.GetRequiredService<FakeInstallation>());
        return services.BuildServiceProvider();
    }

    public Guid ProfileId => Get<ProfileSession>().ProfileId ?? throw new InvalidOperationException("Nenhum perfil ativo.");

    /// <summary>Entra no último perfil usado (sem PIN) ou, se não houver perfil, cria o perfil padrão dos testes.</summary>
    public async Task<Guid> EnterProfileAsync()
    {
        var start = await Get<ProfileSession>().GetStartAsync();
        var id = start.Profile?.Id ?? await CreateProfileAsync(DefaultProfileName);
        await SwitchToAsync(id);
        return id;
    }

    public Task<Guid> CreateProfileAsync(string name) =>
        Get<ProfileService>().CreateAsync(new ProfileInput(name, null, BiologicalSex.NotInformed, null, BodyGoal.NotInformed));

    public async Task SwitchToAsync(Guid profileId, string? pin = null)
    {
        var result = await Get<ProfileSession>().ActivateAsync(profileId, pin);
        if (!result.Success) throw new InvalidOperationException("Não foi possível entrar no perfil.");
    }

    /// <summary>Simula fechar e reabrir o aplicativo (novo container de DI sobre o mesmo banco).</summary>
    public async Task<TestApp> RestartAsync(bool enterProfile = true)
    {
        _ownsRoot = false;
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        return await CreateAsync(Root, Clock, ownsRoot: true, enterProfile);
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    /// <summary>Contexto sem perfil: só a biblioteca compartilhada e os dados do dispositivo ficam visíveis.</summary>
    public GymTrackDbContext CreateDb() => Get<IDbContextFactory<GymTrackDbContext>>().CreateDbContext();

    /// <summary>Contexto do perfil ativo (o mesmo filtro que os serviços usam).</summary>
    public GymTrackDbContext CreateProfileDb()
    {
        var db = CreateDb();
        db.ForProfile(ProfileId);
        return db;
    }

    /// <summary>
    /// Contexto de manutenção, que grava em todos os perfis (como backup e exclusão de perfil). Os filtros continuam
    /// ligados: para ler todos os perfis, use <c>IgnoreQueryFilters()</c>, como a infraestrutura faz.
    /// </summary>
    public GymTrackDbContext CreateAllProfilesDb()
    {
        var db = CreateDb();
        db.ForAllProfiles();
        return db;
    }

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
