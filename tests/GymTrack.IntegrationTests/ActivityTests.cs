using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Atividade diária, atividades físicas, importação de CSV e sincronização com a plataforma de saúde (simulada pelo
/// <see cref="FakeHealthDataProvider"/>, que só existe nos testes).
/// </summary>
public class ActivityTests
{
    private static MemoryStream Csv(string text) => new(Encoding.UTF8.GetBytes(text));

    /// <summary>Concede as categorias no "sistema" e liga o perfil ativo à plataforma.</summary>
    private static async Task<(HealthSyncService Sync, FakeHealthDataProvider Platform)> ConnectAsync(TestApp app,
        HealthDataCategory categories = FakeHealthDataProvider.All)
    {
        var platform = app.Get<FakeHealthDataProvider>();
        var sync = app.Get<HealthSyncService>();
        await platform.RequestAccessAsync(categories, history: false);
        Assert.Equal(categories, await sync.ConnectAsync(categories));
        return (sync, platform);
    }

    private static DateTime At(TestApp app, DateOnly date, int hour) => app.Clock.ToUtc(date.ToDateTime(new TimeOnly(hour, 0)));

    private static HealthExerciseRecord Exercise(TestApp app, string id, DateOnly date, ActivityKind kind, decimal? meters = null,
        decimal? kcal = null) =>
        new(id, At(app, date, 7), At(app, date, 7).AddMinutes(30), date, kind, null, null, meters, kcal, "Samsung Health");

    private static HealthBodyRecord Body(TestApp app, string id, DateOnly date, HealthBodyMetric metric, decimal value) =>
        new(id, At(app, date, 6), date, metric, value, "Samsung Health");

    private static ActivityDayInput Steps(DateOnly date, int? steps) => new(date, steps, null, null, null, null);

    /// <summary>Progresso entregue na hora (o <see cref="Progress{T}"/> do .NET entrega depois, em outra thread).</summary>
    private sealed class Collect<T> : IProgress<T>
    {
        public List<T> Items { get; } = [];
        public void Report(T value) => Items.Add(value);
    }

    [Fact]
    public async Task Typed_values_win_over_imported_ones_without_changing_them()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today, DailyMetric.Steps, 8000, "Samsung Health"));
        platform.Daily.Add(new(today, DailyMetric.Distance, 6100, "Samsung Health"));
        var imported = await sync.RefreshAsync(force: false);
        Assert.Equal((ImportStatus.Succeeded, 2), (imported!.Status, imported.Added));

        var activity = app.Get<ActivityService>();
        await activity.SaveDayAsync(Steps(today, 9000));
        var values = (await activity.GetOverviewAsync()).TodayValues!;
        var steps = values.Get(DailyMetric.Steps)!;
        Assert.Equal((9000m, DataSource.Manual, 2), (steps.Value, steps.Source, steps.SourceCount)); // nada somado
        var distance = values.Get(DailyMetric.Distance)!;
        Assert.Equal((6100m, DataSource.HealthConnect, "Samsung Health"), (distance.Value, distance.Source, distance.Origin));

        var day = await activity.GetDayAsync(today);
        Assert.Equal(9000m, day.Manual(DailyMetric.Steps));
        Assert.Contains(day.Values, v => v is { Metric: DailyMetric.Steps, Source: DataSource.Manual, IsUsed: true });
        Assert.Contains(day.Values, v => v is { Metric: DailyMetric.Steps, Source: DataSource.HealthConnect, Value: 8000m, IsUsed: false });

        // A atualização seguinte não mexe no valor digitado, e o importado continua como veio.
        app.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.False((await sync.RefreshAsync(force: false))!.HasChanges);
        Assert.Equal(9000m, (await activity.GetDayAsync(today)).Manual(DailyMetric.Steps));

        // Apagar o valor digitado volta a valer o importado.
        await activity.SaveDayAsync(Steps(today, null));
        var back = (await activity.GetOverviewAsync()).TodayValues!.Get(DailyMetric.Steps)!;
        Assert.Equal((8000m, DataSource.HealthConnect, 1), (back.Value, back.Source, back.SourceCount));

        var errors = (await Assert.ThrowsAsync<ValidationException>(() => activity.SaveDayAsync(new(today.AddDays(1), 250_000, null, null, 10, null)))).Errors;
        Assert.Contains("A data não pode estar no futuro.", errors);
        Assert.Contains("Os passos devem ficar entre 0 e 200.000.", errors);
        Assert.Contains("A frequência cardíaca de repouso deve ficar entre 20 e 250 bpm.", errors);
    }

    [Fact]
    public async Task Refresh_imports_once_mirrors_the_last_30_days_and_waits_15_minutes_between_automatic_runs()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.AddRange([
            new(today, DailyMetric.Steps, 7000, "Samsung Health"),
            new(today.AddDays(-1), DailyMetric.Steps, 11000, "Samsung Health"),
            new(today.AddDays(-1), DailyMetric.RestingHeartRate, 58, "Galaxy Watch"),
            new(today.AddDays(-2), DailyMetric.Steps, 300_000, "Samsung Health"), // fora da faixa: ignorado
            new(today.AddDays(-40), DailyMetric.Steps, 5000, "Samsung Health") // antes do período da atualização
        ]);
        var run = Exercise(app, "run-1", today.AddDays(-2), ActivityKind.Running, 5200, 310);
        platform.Exercises.AddRange([run, run, Exercise(app, "bad", today, ActivityKind.Walking) with { EndUtc = At(app, today, 6) }]);
        platform.Body.AddRange([
            Body(app, "w-1", today.AddDays(-3), HealthBodyMetric.Weight, 80.24m),
            Body(app, "w-1", today.AddDays(-3), HealthBodyMetric.BodyFat, 18.46m), // mesmo registro de origem, outra métrica
            Body(app, "w-2", today.AddDays(-3), HealthBodyMetric.Weight, 5m) // fora da faixa: ignorado
        ]);

        var first = await sync.RefreshAsync(force: false);
        Assert.Equal((ImportStatus.Succeeded, 6, 0, 0, 3), (first!.Status, first.Added, first.Updated, first.Removed, first.Skipped));
        Assert.Equal((today.AddDays(-29), today), (first.From, first.To));
        Assert.Null(await sync.RefreshAsync(force: false)); // menos de 15 minutos depois
        var forced = await sync.RefreshAsync(force: true); // "Atualizar agora" não espera
        Assert.False(forced!.HasChanges);

        // Na origem: passos de hoje corrigidos, a corrida e a gordura apagadas.
        platform.Daily.RemoveAll(d => d.Date == today && d.Metric == DailyMetric.Steps);
        platform.Daily.Add(new(today, DailyMetric.Steps, 9500, "Samsung Health"));
        platform.Exercises.RemoveAll(e => e.ExternalId == "run-1");
        platform.Body.RemoveAll(b => b.Metric == HealthBodyMetric.BodyFat);
        app.Clock.Advance(TimeSpan.FromMinutes(16));
        var second = await sync.RefreshAsync(force: false);
        Assert.Equal((0, 1, 2), (second!.Added, second.Updated, second.Removed));

        await using (var db = app.CreateProfileDb())
        {
            var daily = await db.DailyHealthValues.ToListAsync();
            Assert.Equal(3, daily.Count);
            Assert.All(daily, v => Assert.Equal(DataSource.HealthConnect, v.Source));
            Assert.Equal(9500m, daily.Single(v => v.Date == today && v.Metric == DailyMetric.Steps).Value);
            Assert.Equal("Galaxy Watch", daily.Single(v => v.Metric == DailyMetric.RestingHeartRate).Origin);
            Assert.Empty(await db.ActivitySessions.ToListAsync());
            var weight = Assert.Single(await db.BodyMeasurements.ToListAsync());
            Assert.Equal((80.24m, "weight:w-1", "Samsung Health"), (weight.WeightKg, weight.ExternalId, weight.Origin));
        }

        var status = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.Connected, app.Clock.UtcNow, app.Clock.UtcNow), (status.State, status.LastSyncAt, status.LastSuccessAt));
        Assert.Equal(new ImportedDataCounts(2, 0, 1, 0), status.Imported);
        Assert.Equal(3, status.RecentImports.Count);
        var last = status.RecentImports[0];
        Assert.Equal((ImportKind.Refresh, ImportStatus.Succeeded, 1, 2, 3, "Health Connect"),
            (last.Kind, last.Status, last.Updated, last.Removed, last.Skipped, last.Origin));
    }

    [Fact]
    public async Task Revoked_or_failed_categories_keep_what_was_already_imported()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today, DailyMetric.Steps, 7000, null));
        platform.Daily.Add(new(today, DailyMetric.ActiveEnergy, 420, null));
        platform.Body.Add(Body(app, "w-1", today, HealthBodyMetric.Weight, 81m));
        Assert.Equal(3, (await sync.RefreshAsync(force: true))!.Added);

        // A pessoa retira a permissão de passos no sistema: os passos já importados ficam.
        platform.Granted &= ~HealthDataCategory.Steps;
        platform.Daily.RemoveAll(d => d.Metric == DailyMetric.Steps);
        var revoked = await sync.RefreshAsync(force: true);
        Assert.Equal((ImportStatus.Partial, 0), (revoked!.Status, revoked.Removed));
        Assert.Contains("Sem permissão no Health Connect para passos: os dados já importados continuam no GymTrack.", revoked.Issues);
        Assert.Equal(HealthDataCategory.Steps, (await sync.GetStatusAsync()).RevokedCategories);

        // Uma leitura que falha não apaga nada, mesmo que a origem pareça vazia.
        platform.FailDaily = HealthReadError.Failed;
        platform.Daily.Clear();
        var failed = await sync.RefreshAsync(force: true);
        Assert.Equal((ImportStatus.Partial, 0), (failed!.Status, failed.Removed));
        Assert.Contains("Falha simulada nos totais diários.", failed.Issues);
        await using (var db = app.CreateProfileDb())
            Assert.Equal([(DailyMetric.Steps, 7000m), (DailyMetric.ActiveEnergy, 420m)],
                (await db.DailyHealthValues.OrderBy(v => v.Metric).ToListAsync()).Select(v => (v.Metric, v.Value)));

        // A permissão volta: a atualização retoma normalmente.
        platform.Granted = FakeHealthDataProvider.All;
        platform.Daily.Add(new(today, DailyMetric.Steps, 7600, null));
        platform.Daily.Add(new(today, DailyMetric.ActiveEnergy, 450, null));
        var restored = await sync.RefreshAsync(force: true);
        Assert.Equal((ImportStatus.Succeeded, 2), (restored!.Status, restored.Updated));
        Assert.Equal(HealthDataCategory.None, (await sync.GetStatusAsync()).RevokedCategories);
    }

    [Fact]
    public async Task History_import_needs_its_permission_only_adds_and_reports_progress()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today.AddDays(-45), DailyMetric.Steps, 6000, null));
        platform.Daily.Add(new(today.AddDays(-100), DailyMetric.Steps, 12000, null));
        platform.Exercises.Add(Exercise(app, "ride-1", today.AddDays(-70), ActivityKind.Cycling, 21000, 520));

        var denied = await Assert.ThrowsAsync<DomainException>(() => sync.ImportHistoryAsync(today.AddDays(-120)));
        Assert.Contains("Permita o acesso ao histórico", denied.Message);
        await platform.RequestAccessAsync(HealthDataCategory.None, history: true);
        await Assert.ThrowsAsync<ValidationException>(() => sync.ImportHistoryAsync(today.AddDays(-10))); // já entra pela atualização

        var progress = new Collect<HealthImportProgress>();
        var result = await sync.ImportHistoryAsync(today.AddDays(-120), progress);
        Assert.Equal((ImportStatus.Succeeded, 3, 0), (result.Status, result.Added, result.Removed));
        Assert.Equal((today.AddDays(-120), today.AddDays(-30)), (result.From, result.To));
        Assert.Equal([1, 2, 3, 4], progress.Items.Select(p => p.Done));
        Assert.All(progress.Items, p => Assert.Equal(4, p.Total));
        Assert.Equal((today.AddDays(-59), today.AddDays(-30)), (progress.Items[0].From, progress.Items[0].To)); // do mais recente
        Assert.Equal((today.AddDays(-120), today.AddDays(-120)), (progress.Items[3].From, progress.Items[3].To));
        var status = await sync.GetStatusAsync();
        Assert.Equal((today.AddDays(-120), true), (status.HistoryFrom, status.HasHistoryAccess));

        // Apagado na origem: o histórico não espelha exclusões (uma resposta vazia nunca apaga dados antigos).
        platform.Daily.Clear();
        platform.Exercises.Clear();
        var again = await sync.ImportHistoryAsync(today.AddDays(-120));
        Assert.Equal((0, 0, 0), (again.Added, again.Updated, again.Removed));
        await using (var db = app.CreateProfileDb())
        {
            Assert.Equal(2, await db.DailyHealthValues.CountAsync(v => v.Source == DataSource.HealthConnect));
            Assert.Equal(1, await db.ActivitySessions.CountAsync());
        }

        // Plataforma sem acesso ao histórico (versões antigas): só os 30 dias das atualizações.
        platform.SupportsHistoryAccess = false;
        var unsupported = await Assert.ThrowsAsync<DomainException>(() => sync.ImportHistoryAsync(today.AddDays(-120)));
        Assert.Contains("30 dias antes da primeira permissão", unsupported.Message);
        Assert.False((await sync.GetStatusAsync()).HasHistoryAccess);
    }

    [Fact]
    public async Task Rate_limit_stops_the_import_keeps_what_was_read_and_the_next_run_resumes()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app, HealthDataCategory.Steps);
        await platform.RequestAccessAsync(HealthDataCategory.None, history: true);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today.AddDays(-35), DailyMetric.Steps, 6000, null)); // 1º bloco
        platform.Daily.Add(new(today.AddDays(-75), DailyMetric.Steps, 8000, null)); // 2º bloco
        platform.RateLimitAfter = platform.Reads + 1; // uma leitura por bloco (só passos)

        var result = await sync.ImportHistoryAsync(today.AddDays(-120));
        Assert.Equal((ImportStatus.Partial, 1), (result.Status, result.Added));
        Assert.Contains(result.Issues, i => i.StartsWith("O Health Connect limitou as leituras", StringComparison.Ordinal));
        Assert.Equal(today.AddDays(-59), (await sync.GetStatusAsync()).HistoryFrom); // só o trecho lido inteiro

        platform.RateLimitAfter = null;
        var resumed = await sync.ImportHistoryAsync(today.AddDays(-120));
        Assert.Equal((ImportStatus.Succeeded, 1, 0), (resumed.Status, resumed.Added, resumed.Updated));
        Assert.Equal(today.AddDays(-120), (await sync.GetStatusAsync()).HistoryFrom);
    }

    [Fact]
    public async Task Sync_keeps_writing_to_the_profile_it_started_in_when_another_profile_is_opened()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var b = await app.CreateProfileAsync("Convidado");
        var (sync, platform) = await ConnectAsync(app, HealthDataCategory.Steps);
        await platform.RequestAccessAsync(HealthDataCategory.None, history: true);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today.AddDays(-35), DailyMetric.Steps, 6000, null));
        platform.Daily.Add(new(today.AddDays(-75), DailyMetric.Steps, 8000, null));
        platform.DuringRead = () => app.SwitchToAsync(b); // outro perfil aberto no meio da importação

        Assert.Equal(2, (await sync.ImportHistoryAsync(today.AddDays(-90))).Added);
        Assert.Equal(b, app.ProfileId);
        await using var db = app.CreateAllProfilesDb();
        Assert.Equal([a, a], await db.DailyHealthValues.IgnoreQueryFilters().Select(v => v.ProfileId).ToListAsync());
        Assert.Equal(a, (await db.ImportBatches.IgnoreQueryFilters().SingleAsync()).ProfileId);
        Assert.Equal(today.AddDays(-90), (await db.HealthConnections.IgnoreQueryFilters().SingleAsync()).HistoryFrom);
    }

    [Fact]
    public async Task The_platform_of_a_device_belongs_to_one_profile_and_a_restored_link_waits_for_this_device()
    {
        await using var app = await TestApp.CreateAsync();
        var sync = app.Get<HealthSyncService>();
        var platform = app.Get<FakeHealthDataProvider>();
        var a = app.ProfileId;
        var today = app.Clock.Today;

        Assert.Equal(HealthLinkState.NotConnected, (await sync.GetStatusAsync()).State);
        Assert.Null(await sync.RefreshAsync(force: true));
        Assert.Contains("Ligue a integração", (await Assert.ThrowsAsync<DomainException>(() => sync.ImportHistoryAsync(today.AddDays(-60)))).Message);
        Assert.Contains("Escolha ao menos uma categoria de dados.",
            (await Assert.ThrowsAsync<ValidationException>(() => sync.ConnectAsync(HealthDataCategory.None))).Errors);
        Assert.Contains("Gerenciar permissões", (await Assert.ThrowsAsync<DomainException>(() => sync.ConnectAsync(HealthDataCategory.Steps))).Message);

        // Só ficam ligadas as categorias escolhidas que o sistema concedeu.
        await platform.RequestAccessAsync(HealthDataCategory.Steps | HealthDataCategory.Weight, history: false);
        Assert.Equal(HealthDataCategory.Steps, await sync.ConnectAsync(HealthDataCategory.Steps | HealthDataCategory.Exercise));
        platform.Daily.Add(new(today, DailyMetric.Steps, 4000, null));
        Assert.Equal(1, (await sync.RefreshAsync(force: true))!.Added);

        var b = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(b);
        var other = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.OtherProfile, TestApp.DefaultProfileName), (other.State, other.OtherProfileName));
        Assert.Contains(TestApp.DefaultProfileName, (await Assert.ThrowsAsync<DomainException>(() => sync.ConnectAsync(HealthDataCategory.Steps))).Message);
        Assert.Null(await sync.RefreshAsync(force: true));
        await using (var db = app.CreateProfileDb())
            Assert.Empty(await db.DailyHealthValues.ToListAsync());

        // Backup restaurado em outro aparelho: a ligação espera ser refeita lá, e recomeça do zero.
        await app.SwitchToAsync(a);
        app.Get<FakeInstallation>().InstallationId = "aparelho-b";
        Assert.Equal(HealthLinkState.ConnectedElsewhere, (await sync.GetStatusAsync()).State);
        Assert.Null(await sync.RefreshAsync(force: true));
        Assert.Equal(HealthDataCategory.Steps, await sync.ConnectAsync(HealthDataCategory.Steps));
        var moved = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.Connected, null, null), (moved.State, moved.LastSyncAt, moved.LastSuccessAt));
    }

    [Fact]
    public async Task Disconnecting_keeps_the_imported_data_unless_asked_and_deleting_keeps_the_typed_values()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today, DailyMetric.Steps, 7000, null));
        platform.Exercises.Add(Exercise(app, "walk-1", today, ActivityKind.Walking, 3000, 150));
        platform.Body.Add(Body(app, "w-1", today, HealthBodyMetric.Weight, 81m));
        Assert.Equal(3, (await sync.RefreshAsync(force: true))!.Added);
        var activity = app.Get<ActivityService>();
        var body = app.Get<BodyMeasurementService>();
        await activity.SaveDayAsync(Steps(today, 7500));
        await body.SaveEntryAsync(null, new BodyEntryInput(today, new TimeOnly(8, 0), 80.5m, null));

        Assert.Equal(0, await sync.DisconnectAsync(deleteImported: false));
        var status = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.NotConnected, new ImportedDataCounts(1, 1, 1, 0)), (status.State, status.Imported));
        Assert.Single(status.RecentImports); // o registro de importações fica
        Assert.Null(await sync.RefreshAsync(force: true));

        Assert.Equal(3, await sync.DeleteImportedAsync());
        Assert.Equal(new ImportedDataCounts(0, 0, 0, 0), (await sync.GetStatusAsync()).Imported);
        Assert.Equal(7500m, (await activity.GetDayAsync(today)).Manual(DailyMetric.Steps));
        Assert.Equal(DataSource.Manual, Assert.Single(await body.ListEntriesAsync()).Source);

        await sync.ConnectAsync(FakeHealthDataProvider.All);
        Assert.Equal(3, (await sync.RefreshAsync(force: true))!.Added);
        Assert.Equal(3, await sync.DisconnectAsync(deleteImported: true));
        Assert.Equal(HealthLinkState.NotConnected, (await sync.GetStatusAsync()).State);
    }

    [Fact]
    public async Task Csv_import_updates_instead_of_duplicating_is_logged_and_can_be_removed()
    {
        await using var app = await TestApp.CreateAsync();
        var import = app.Get<ActivityImportService>();
        var activity = app.Get<ActivityService>();
        const string file = "Data;Passos;Distância (km);Energia ativa (kcal)\n01/12/2026;8.532;6,2;310\n02/12/2026;10.100;7,45;402\n";
        var december2 = new DateOnly(2026, 12, 2);

        var first = await import.ImportCsvAsync(Csv(file), "/storage/emulated/0/Download/passos.csv");
        Assert.Equal((ImportStatus.Succeeded, 6, 0, 0), (first.Status, first.Added, first.Updated, first.Skipped));
        Assert.Equal((new DateOnly(2026, 12, 1), december2), (first.From, first.To));
        Assert.False((await import.ImportCsvAsync(Csv(file), "passos.csv")).HasChanges);
        var changed = await import.ImportCsvAsync(Csv(file.Replace("10.100", "10.250")), "passos.csv");
        Assert.Equal((0, 1), (changed.Added, changed.Updated));
        var day = Assert.Single(await activity.ListDaysAsync(december2, december2));
        Assert.Equal((10250m, DataSource.FileImport, "passos.csv"), (day.Get(DailyMetric.Steps)!.Value, day.Get(DailyMetric.Steps)!.Source, day.Get(DailyMetric.Steps)!.Origin));
        Assert.Equal(7450m, day.Get(DailyMetric.Distance)!.Value); // gravada em metros

        var partial = await import.ImportCsvAsync(Csv("Data;Passos\n03/12/2026;abc\n04/12/2026;5000\n"), "parcial.csv");
        Assert.Equal((ImportStatus.Partial, 1, 1), (partial.Status, partial.Added, partial.Skipped));
        Assert.Equal(["Linha 2: “abc” não é um número válido em Passos."], partial.Issues);
        var failed = await import.ImportCsvAsync(Csv("Data;Passos\n31/12/2030;5000\n"), "futuro.csv");
        Assert.Equal(ImportStatus.Failed, failed.Status);
        Assert.Equal(["Nenhum valor válido no arquivo.", "Linha 2: a data 31/12/2030 está no futuro."], failed.Issues);
        await Assert.ThrowsAsync<ValidationException>(() => import.ImportCsvAsync(Csv("Nome;Valor\nx;1\n"), "outro.csv"));

        // Uma fonte por dia e métrica: digitado > plataforma > arquivo.
        var (sync, platform) = await ConnectAsync(app);
        platform.Daily.Add(new(december2, DailyMetric.Steps, 9000, null));
        await sync.RefreshAsync(force: true);
        var resolved = Assert.Single(await activity.ListDaysAsync(december2, december2)).Get(DailyMetric.Steps)!;
        Assert.Equal((9000m, DataSource.HealthConnect, 2), (resolved.Value, resolved.Source, resolved.SourceCount));
        await activity.SaveDayAsync(Steps(december2, 11000));
        resolved = Assert.Single(await activity.ListDaysAsync(december2, december2)).Get(DailyMetric.Steps)!;
        Assert.Equal((11000m, DataSource.Manual, 3), (resolved.Value, resolved.Source, resolved.SourceCount));

        var log = await import.ListImportsAsync();
        Assert.Equal(6, log.Count);
        Assert.Equal(5, log.Count(i => i.Kind == ImportKind.File));
        Assert.Contains(log, i => i is { Kind: ImportKind.File, Status: ImportStatus.Failed, Origin: "futuro.csv" });
        Assert.Contains(log, i => i is { Status: ImportStatus.Succeeded, Added: 6, Origin: "passos.csv" });
        Assert.Contains(log, i => i is { Kind: ImportKind.Refresh, Source: DataSource.HealthConnect });

        // Apagar o que veio de arquivos deixa os valores digitados e os da plataforma.
        Assert.Equal(3, await import.CountFileDaysAsync());
        Assert.Equal(7, await import.DeleteFileImportsAsync());
        Assert.Equal(0, await import.CountFileDaysAsync());
        var after = Assert.Single(await activity.ListDaysAsync(december2, december2));
        Assert.Null(after.Get(DailyMetric.Distance));
        Assert.Equal((11000m, 2), (after.Get(DailyMetric.Steps)!.Value, after.Get(DailyMetric.Steps)!.SourceCount));

        // O CSV exportado volta pelo importador em outro perfil, com os mesmos valores escolhidos.
        var exported = await app.Get<CsvExportService>().BuildActivityCsvAsync();
        var copy = await app.CreateProfileAsync("Cópia");
        await app.SwitchToAsync(copy);
        await import.ImportCsvAsync(Csv(exported), "atividade.csv");
        var copied = Assert.Single(await activity.ListDaysAsync(december2, december2));
        Assert.Equal(11000m, copied.Get(DailyMetric.Steps)!.Value);
    }

    [Fact]
    public async Task Platform_entries_follow_the_origin_and_cannot_be_changed_here()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Body.Add(Body(app, "w-1", today, HealthBodyMetric.Weight, 81.3m));
        platform.Exercises.Add(Exercise(app, "run-1", today, ActivityKind.Running, 5000, 300));
        await sync.RefreshAsync(force: true);

        var body = app.Get<BodyMeasurementService>();
        var entry = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal((DataSource.HealthConnect, "Samsung Health", 81.3m), (entry.Source, entry.Origin, entry.WeightKg));
        var edit = await Assert.ThrowsAsync<DomainException>(() => body.SaveEntryAsync(entry.Id, new BodyEntryInput(today, new TimeOnly(7, 0), 80m, null)));
        Assert.Contains("veio do Health Connect", edit.Message);
        await Assert.ThrowsAsync<DomainException>(() => body.DeleteEntryAsync(entry.Id));

        var activity = app.Get<ActivityService>();
        var run = Assert.Single((await activity.GetOverviewAsync()).RecentSessions);
        Assert.Equal((ActivityKind.Running, 5000m, 300m, false), (run.Kind, run.DistanceMeters, run.ActiveEnergyKcal, run.IsEditable));
        var input = new ActivitySessionInput(ActivityKind.Running, today, new TimeOnly(7, 0), 30, null, 5m, null, null, null, null);
        Assert.Contains("veio do Health Connect", (await Assert.ThrowsAsync<DomainException>(() => activity.SaveSessionAsync(run.Id, input))).Message);
        await Assert.ThrowsAsync<DomainException>(() => activity.DeleteSessionAsync(run.Id));
        Assert.Single((await activity.GetOverviewAsync()).RecentSessions);
    }

    [Fact]
    public async Task Manual_activities_are_validated_and_flag_a_gymtrack_workout_at_the_same_time()
    {
        await using var app = await TestApp.CreateAsync();
        var (_, template) = await app.CreateProgramAsync("Programa", true, "Treino A", "supino-reto-barra");
        var workoutDay = app.Clock.Today; // treino das 12:00 às 12:50 (horário local)
        await app.RunSessionAsync(template, 40);
        var activity = app.Get<ActivityService>();

        var walk = await activity.SaveSessionAsync(null,
            new ActivitySessionInput(ActivityKind.Walking, workoutDay, new TimeOnly(12, 30), 40, "Esteira", 3.2m, 180m, 4200, 118, "Depois do supino"));
        var running = await activity.SaveSessionAsync(null,
            new ActivitySessionInput(ActivityKind.Running, workoutDay, new TimeOnly(18, 0), 30, null, 5m, 320m, null, null, null));
        var items = await activity.ListSessionsAsync(workoutDay, workoutDay);
        Assert.Equal([running, walk], items.Select(i => i.Id)); // da mais recente para a mais antiga
        var saved = items[1];
        Assert.Equal(("Treino A", "Esteira", 3200m, 180m, 4200, 118, TimeSpan.FromMinutes(40)),
            (saved.OverlappingWorkout, saved.Title, saved.DistanceMeters, saved.ActiveEnergyKcal, saved.Steps, saved.AverageHeartRate, saved.Duration));
        Assert.True(saved.IsEditable);
        Assert.Null(items[0].OverlappingWorkout);

        var errors = (await Assert.ThrowsAsync<ValidationException>(() => activity.SaveSessionAsync(null,
            new ActivitySessionInput((ActivityKind)0, app.Clock.Today.AddDays(1), new TimeOnly(9, 0), 0, null, -1m, null, null, 300, null)))).Errors;
        Assert.Contains("Escolha o tipo de atividade.", errors);
        Assert.Contains("A duração deve ficar entre 1 e 1.440 minutos.", errors);
        Assert.Contains("A distância deve ficar entre 0 e 1.000 km.", errors);
        Assert.Contains("A frequência cardíaca média deve ficar entre 20 e 250 bpm.", errors);
        Assert.Contains("O início não pode estar no futuro.", errors);

        // Corrigida para depois do treino: deixa de coincidir.
        await activity.SaveSessionAsync(walk, new ActivitySessionInput(ActivityKind.Walking, workoutDay, new TimeOnly(13, 0), 30, "Esteira", 3.2m, null, null, null, null));
        var corrected = (await activity.GetSessionAsync(walk))!;
        Assert.Equal((null, null, TimeSpan.FromMinutes(30)), (corrected.OverlappingWorkout, corrected.ActiveEnergyKcal, corrected.Duration));

        await activity.DeleteSessionAsync(running);
        Assert.Null(await activity.GetSessionAsync(running));
        await Assert.ThrowsAsync<NotFoundException>(() => activity.DeleteSessionAsync(running));
    }

    [Fact]
    public async Task Backup_round_trips_activity_imports_and_links_and_refuses_inconsistent_rows()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app);
        var today = app.Clock.Today;
        platform.Daily.Add(new(today, DailyMetric.Steps, 7000, "Samsung Health"));
        platform.Exercises.Add(Exercise(app, "run-1", today.AddDays(-1), ActivityKind.Running, 5000, 300));
        await sync.RefreshAsync(force: true);
        var activity = app.Get<ActivityService>();
        await activity.SaveDayAsync(new(today.AddDays(-1), 9000, 6.5m, null, 61, null));
        var walk = await activity.SaveSessionAsync(null, new ActivitySessionInput(ActivityKind.Walking, today, new TimeOnly(8, 0), 45, "Parque", 3.5m, null, null, null, null));

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        var info = await backup.InspectAsync(path);
        Assert.Equal((BackupService.CurrentFormatVersion, 2, 2), (info.FormatVersion, info.ActivityDays, info.ActivitySessions));

        Assert.Equal(2, await sync.DisconnectAsync(deleteImported: true));
        await activity.DeleteSessionAsync(walk);
        await activity.SaveDayAsync(new(today.AddDays(-1), null, null, null, null, null));
        Assert.False((await activity.GetOverviewAsync()).HasData);

        await backup.RestoreAsync(path);
        await app.EnterProfileAsync();
        var overview = await activity.GetOverviewAsync();
        Assert.Equal((2, 2), (overview.TotalDays, overview.TotalSessions));
        Assert.Equal((7000m, "Samsung Health"), (overview.TodayValues!.Get(DailyMetric.Steps)!.Value, overview.TodayValues.Get(DailyMetric.Steps)!.Origin));
        var yesterday = Assert.Single(await activity.ListDaysAsync(today.AddDays(-1), today.AddDays(-1)));
        Assert.Equal((9000m, 6500m, 61m), (yesterday.Get(DailyMetric.Steps)!.Value, yesterday.Get(DailyMetric.Distance)!.Value, yesterday.Get(DailyMetric.RestingHeartRate)!.Value));
        var status = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.Connected, 1), (status.State, status.RecentImports.Count)); // mesmo aparelho
        app.Get<FakeInstallation>().InstallationId = "outro-aparelho";
        Assert.Equal(HealthLinkState.ConnectedElsewhere, (await sync.GetStatusAsync()).State);

        var profile = app.ProfileId;
        var other = Guid.NewGuid();
        var now = app.Clock.UtcNow;
        BackupData Data(Action<BackupData> change)
        {
            var data = new BackupData { Profiles = [new() { Id = profile, Name = "P" }, new() { Id = other, Name = "Q" }] };
            change(data);
            return data;
        }
        string Error(BackupData data) => Assert.Throws<BackupValidationException>(() => BackupService.ValidateIntegrity(data)).Message;
        DailyHealthValue Daily(DataSource source, Guid? owner = null) =>
            new() { ProfileId = owner ?? profile, Date = today, Metric = DailyMetric.Steps, Source = source, Value = 5000 };
        ActivitySession Imported(string id) =>
            new() { ProfileId = profile, StartedAt = now, EndedAt = now.AddMinutes(30), Date = today, Kind = ActivityKind.Walking, Source = DataSource.HealthConnect, ExternalId = id };
        HealthConnection Link(Guid owner, DataSource provider = DataSource.HealthConnect) =>
            new() { ProfileId = owner, Provider = provider, DeviceInstallationId = "aparelho-a" };

        BackupService.ValidateIntegrity(Data(d => d.DailyHealthValues = [Daily(DataSource.Manual), Daily(DataSource.HealthConnect), Daily(DataSource.Manual, other)]));
        Assert.Contains("atividade diária em duplicidade", Error(Data(d => d.DailyHealthValues = [Daily(DataSource.Manual), Daily(DataSource.Manual)])));
        Assert.Contains("atividade diária inválida", Error(Data(d => d.DailyHealthValues = [new() { ProfileId = profile, Metric = (DailyMetric)9, Source = DataSource.Manual }])));
        Assert.Contains("atividade física inválida", Error(Data(d => d.ActivitySessions = [Imported("x").With(s => s.EndedAt = now.AddMinutes(-1))])));
        Assert.Contains("atividade física importada em duplicidade", Error(Data(d => d.ActivitySessions = [Imported("x"), Imported("x")])));
        Assert.Contains("registro de importação inválido", Error(Data(d => d.ImportBatches = [new() { ProfileId = profile, Source = DataSource.FileImport, Kind = (ImportKind)7, Status = ImportStatus.Succeeded }])));
        Assert.Contains("ligação com plataforma de saúde inválida", Error(Data(d => d.HealthConnections = [Link(profile, DataSource.Manual)])));
        Assert.Contains("ligação com plataforma de saúde inválida", Error(Data(d => d.HealthConnections = [Link(profile), Link(other)]))); // um perfil por aparelho
        Assert.Contains("registro sem perfil", Error(Data(d => d.DailyHealthValues = [Daily(DataSource.Manual, Guid.NewGuid())])));
    }

    [Fact]
    public async Task Deleting_a_profile_removes_its_activity_and_nothing_from_the_others()
    {
        await using var app = await TestApp.CreateAsync();
        var a = app.ProfileId;
        var activity = app.Get<ActivityService>();
        await activity.SaveDayAsync(Steps(app.Clock.Today, 6000));

        var guest = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(guest);
        var (sync, platform) = await ConnectAsync(app);
        platform.Daily.Add(new(app.Clock.Today, DailyMetric.Steps, 7000, null));
        platform.Exercises.Add(Exercise(app, "run-1", app.Clock.Today, ActivityKind.Running, 5000, 300));
        await sync.RefreshAsync(force: true);
        await activity.SaveSessionAsync(null, new ActivitySessionInput(ActivityKind.Yoga, app.Clock.Today, new TimeOnly(7, 0), 50, null, null, null, null, null, null));
        await app.Get<ActivityImportService>().ImportCsvAsync(Csv("Data;Passos\n01/12/2026;5000\n"), "a.csv");

        var profiles = app.Get<ProfileService>();
        var counts = await profiles.CountDataAsync(guest);
        Assert.Equal((2, 2), (counts.ActivityDays, counts.ActivitySessions));
        Assert.Contains("2 dias de atividade e 2 atividades físicas", OverviewText.DeleteSummary(counts));

        await app.SwitchToAsync(a);
        await profiles.DeleteAsync(guest, "Convidado", null);
        await using (var db = app.CreateAllProfilesDb())
        {
            Assert.False(await db.DailyHealthValues.IgnoreQueryFilters().AnyAsync(v => v.ProfileId == guest));
            Assert.False(await db.ActivitySessions.IgnoreQueryFilters().AnyAsync(v => v.ProfileId == guest));
            Assert.False(await db.ImportBatches.IgnoreQueryFilters().AnyAsync(v => v.ProfileId == guest));
            Assert.False(await db.HealthConnections.IgnoreQueryFilters().AnyAsync(v => v.ProfileId == guest));
            var kept = await db.DailyHealthValues.IgnoreQueryFilters().SingleAsync();
            Assert.Equal((a, 6000m), (kept.ProfileId, kept.Value));
        }

        // Sem o perfil que estava ligado, a plataforma do aparelho fica livre para outro.
        Assert.Equal(HealthLinkState.NotConnected, (await sync.GetStatusAsync()).State);
        Assert.Equal(FakeHealthDataProvider.All, await sync.ConnectAsync(FakeHealthDataProvider.All));
    }

    [Fact]
    public async Task Sample_profile_brings_activity_and_removing_the_samples_takes_it_away()
    {
        await using var app = await TestApp.CreateAsync();
        var samples = app.Get<SampleDataService>();
        var activity = app.Get<ActivityService>();
        var main = app.ProfileId;
        await activity.SaveDayAsync(Steps(app.Clock.Today, 4000));
        Assert.False(await samples.HasSampleDataAsync());

        var sample = await samples.LoadAsync();
        await app.SwitchToAsync(sample);
        var overview = await activity.GetOverviewAsync();
        Assert.Equal((21, 3), (overview.TotalDays, overview.TotalSessions));
        Assert.All(overview.RecentDays, d => Assert.True(d.IsSample));
        Assert.All(overview.RecentSessions, s => Assert.True(s is { IsSample: true, Source: DataSource.Manual }));
        Assert.Equal(21, overview.Steps30.DaysWithData);

        // Exemplo antigo num perfil real também sai pelo mesmo botão; o valor real fica.
        await app.SwitchToAsync(main);
        await using (var db = app.CreateProfileDb())
        {
            var now = app.Clock.UtcNow;
            db.DailyHealthValues.Add(new DailyHealthValue
            {
                Date = app.Clock.Today.AddDays(-1), Metric = DailyMetric.Steps, Value = 9000, IsSample = true, CreatedAt = now, UpdatedAt = now
            });
            await db.SaveChangesAsync();
        }
        await samples.RemoveAsync();

        Assert.False(await samples.HasSampleDataAsync());
        await using var all = app.CreateAllProfilesDb();
        Assert.False(await all.DailyHealthValues.IgnoreQueryFilters().AnyAsync(v => v.IsSample));
        Assert.False(await all.ActivitySessions.IgnoreQueryFilters().AnyAsync(v => v.IsSample));
        Assert.Equal(4000m, (await all.DailyHealthValues.IgnoreQueryFilters().SingleAsync()).Value);
    }

    [Fact]
    public async Task After_weeks_away_the_refresh_catches_up_without_deleting_older_days()
    {
        await using var app = await TestApp.CreateAsync();
        var (sync, platform) = await ConnectAsync(app, HealthDataCategory.Steps);
        var start = app.Clock.Today;
        platform.Daily.Add(new(start, DailyMetric.Steps, 5000, null));
        await sync.RefreshAsync(force: false);

        app.Clock.Advance(TimeSpan.FromDays(60));
        var today = app.Clock.Today;
        platform.Daily.Add(new(start.AddDays(20), DailyMetric.Steps, 9000, null)); // só a recuperação lê este dia
        platform.Daily.Add(new(today, DailyMetric.Steps, 3000, null));
        platform.Daily.RemoveAll(d => d.Date == start); // apagado na origem, fora dos 30 dias espelhados
        platform.DailyReads.Clear();
        var result = await sync.RefreshAsync(force: false);
        Assert.Equal((ImportStatus.Succeeded, 2, 0), (result!.Status, result.Added, result.Removed));
        Assert.Equal((start.AddDays(-1), today), (result.From, result.To));
        Assert.Equal(3, platform.DailyReads.Count); // 62 dias em blocos de 30
        await using (var db = app.CreateProfileDb())
            Assert.Equal([start, start.AddDays(20), today], await db.DailyHealthValues.OrderBy(v => v.Date).Select(v => v.Date).ToListAsync());

        // Muito tempo fechado: a recuperação automática vai só até um ano.
        app.Clock.Advance(TimeSpan.FromDays(500));
        var late = await sync.RefreshAsync(force: false);
        Assert.Equal(app.Clock.Today.AddDays(-(HealthSyncService.MaxCatchUpDays - 1)), late!.From);
    }

    [Fact]
    public async Task An_unavailable_platform_is_reported_and_never_read()
    {
        await using var app = await TestApp.CreateAsync();
        var platform = app.Get<FakeHealthDataProvider>();
        var sync = app.Get<HealthSyncService>();
        platform.Available = false;

        var status = await sync.GetStatusAsync();
        Assert.Equal((HealthLinkState.Unavailable, "Plataforma indisponível no teste."), (status.State, status.UnavailableReason));
        Assert.Null(await sync.RefreshAsync(force: true));
        await Assert.ThrowsAsync<DomainException>(() => sync.ConnectAsync(HealthDataCategory.Steps));
        await Assert.ThrowsAsync<DomainException>(() => sync.ImportHistoryAsync(app.Clock.Today.AddDays(-90)));
        Assert.Equal(0, platform.Reads);

        // O provedor sem integração (iOS por enquanto, com o HealthKit pendente, e Android 10 a 13) diz o motivo e não lê nada.
        var none = new UnavailableHealthDataProvider(DataSource.HealthKit, "Apple Saúde", "Ainda não disponível neste sistema.");
        var withoutIntegration = new HealthSyncService(app.Get<IUnitOfWorkFactory>(), app.Clock, app.Get<IAppInstallation>(), none);
        var unavailable = await withoutIntegration.GetStatusAsync();
        Assert.Equal((HealthLinkState.Unavailable, "Ainda não disponível neste sistema.", "Apple Saúde", HealthDataCategory.None),
            (unavailable.State, unavailable.UnavailableReason, unavailable.ProviderName, unavailable.SupportedCategories));
        Assert.Null(await withoutIntegration.RefreshAsync(force: true));
        Assert.Equal("Ainda não disponível neste sistema.",
            (await Assert.ThrowsAsync<DomainException>(() => withoutIntegration.ConnectAsync(HealthDataCategory.Steps))).Message);
    }
}

internal static class EntityTestExtensions
{
    /// <summary>Altera a entidade e a devolve (para montar variações dentro de uma expressão).</summary>
    public static T With<T>(this T entity, Action<T> change)
    {
        change(entity);
        return entity;
    }
}
