using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Domain.Sync;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Sincronização, etapa S3 (docs/sincronizacao.md, seção 12): o motor completo entre dois aparelhos (dois TestApps) e um
/// servidor em memória com as regras do servidor real. Depois de sincronizar até não haver mais nada a trocar, os dois
/// aparelhos geram exatamente os mesmos documentos.
/// </summary>
public class SyncEngineTests
{
    // ---- Apoio ----

    private static Task<TestApp> DeviceAsync(FakeSyncServer server, FakeClock clock) =>
        TestApp.CreateAsync(clock: clock, syncServer: server);

    internal static SyncService Sync(TestApp app) => app.Get<SyncService>();

    internal static async Task<SyncRunResult> SyncAsync(TestApp app)
    {
        var result = await Sync(app).SyncNowAsync(SyncTrigger.Manual);
        Assert.NotNull(result);
        Assert.Null(result.Error);
        return result;
    }

    /// <summary>Sincroniza os aparelhos em sequência até nenhum ter mais nada a enviar ou a receber.</summary>
    internal static async Task SettleAsync(params TestApp[] devices)
    {
        for (var round = 0; round < 4; round++)
        {
            var quiet = true;
            foreach (var device in devices)
            {
                var result = await SyncAsync(device);
                Assert.True(result.Completed, $"Sincronização não terminou: {result.Problem}");
                quiet &= result.Sent == 0 && result.Received == 0;
            }
            if (quiet) return;
        }
        Assert.Fail("Os aparelhos não chegaram ao mesmo estado.");
    }

    internal static async Task<Dictionary<string, string>> DocsAsync(TestApp app)
    {
        var docs = new Dictionary<string, string>(StringComparer.Ordinal);
        await foreach (var doc in app.Get<ISyncDocumentStore>().ExportAsync(app.ProfileId)) docs[doc.Name.ToString()] = doc.Hash;
        return docs;
    }

    internal static async Task AssertSameDocumentsAsync(TestApp a, TestApp b)
    {
        var docsA = await DocsAsync(a);
        var docsB = await DocsAsync(b);
        Assert.Equal(docsA.Keys.Order(StringComparer.Ordinal), docsB.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, hash) in docsA) Assert.True(hash == docsB[name], $"Documento diferente nos aparelhos: {name}");
    }

    internal static Task<Guid> ProgramAsync(TestApp app, string name) =>
        app.Get<ProgramService>().CreateAsync(new ProgramInput(name, null, TrainingGoal.Hypertrophy, app.Clock.Today, null, null), false);

    internal static Task RenameProgramAsync(TestApp app, Guid id, string name) =>
        app.Get<ProgramService>().UpdateAsync(id, new ProgramInput(name, null, TrainingGoal.Hypertrophy, app.Clock.Today, null, null));

    internal static async Task<string?> ProgramNameAsync(TestApp app, Guid id) => (await app.Get<ProgramService>().GetAsync(id))?.Name;

    private static string AccountIdOf(AccountKey key) => SyncKeys.Derive(key).AccountId;

    private static async Task<int> CountAsync<T>(TestApp app, Func<GymTrack.Infrastructure.Persistence.GymTrackDbContext, IQueryable<T>> query)
    {
        await using var db = app.CreateProfileDb();
        return await query(db).CountAsync();
    }

    // ---- Ligar e trocar ----

    [Fact]
    public async Task New_account_and_join_bring_the_same_data_to_both_devices()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await using var b = await DeviceAsync(server, clock);
        Assert.Equal(SyncStatusKind.Off, (await Sync(a).GetStatusAsync()).Kind);

        var (_, templateId) = await a.CreateProgramAsync("Força", activate: true, "Treino A", "agachamento-livre", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 80m);
        await a.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(a.Clock.Today, new TimeOnly(7, 0), 82.5m, null));

        var key = await Sync(a).CreateAccountAsync();
        var first = await SyncAsync(a);
        Assert.True(first.Completed);
        Assert.True(first.Sent > 0);
        var status = await Sync(a).GetStatusAsync();
        Assert.Equal(SyncStatusKind.On, status.Kind);
        Assert.Equal(0, status.Outgoing);
        Assert.Equal(SyncProblem.None, status.Problem);
        Assert.Equal(key, await Sync(a).GetKeyAsync());

        await Sync(b).JoinAsync(key, SyncJoinMode.KeepAccount);
        Assert.True((await Sync(b).GetStatusAsync()).FirstPullPending);
        var received = await SyncAsync(b);
        Assert.True(received.Completed);
        Assert.True(received.DataChanged);
        Assert.False((await Sync(b).GetStatusAsync()).FirstPullPending);
        await SettleAsync(a, b);

        await AssertSameDocumentsAsync(a, b);
        Assert.Equal(1, await CountAsync(b, db => db.Sessions));
        Assert.Equal(1, await CountAsync(b, db => db.BodyMeasurements));
        Assert.NotEmpty(await CountRecordsAsync(b)); // recordes recalculados no aparelho que recebeu
    }

    private static async Task<List<Guid>> CountRecordsAsync(TestApp app)
    {
        await using var db = app.CreateProfileDb();
        return await db.PersonalRecords.Select(r => r.Id).ToListAsync();
    }

    [Fact]
    public async Task Later_edit_wins_on_both_devices_whatever_the_sync_order()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Original");
        var (_, b, _) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;

        // A edita primeiro, B depois; B sincroniza antes de A: vale a edição de B.
        await RenameProgramAsync(a, programId, "Nome de A");
        await Sync(a).DetectLocalChangesAsync(); // sai do app logo depois de editar
        clock.Advance(TimeSpan.FromMinutes(5));
        await RenameProgramAsync(b, programId, "Nome de B");
        await Sync(b).DetectLocalChangesAsync();
        await SettleAsync(b, a);
        Assert.Equal("Nome de B", await ProgramNameAsync(a, programId));
        Assert.Equal("Nome de B", await ProgramNameAsync(b, programId));

        // B edita primeiro, A depois; A sincroniza antes de B: vale a edição de A.
        clock.Advance(TimeSpan.FromHours(1));
        await RenameProgramAsync(b, programId, "Segunda de B");
        await Sync(b).DetectLocalChangesAsync();
        clock.Advance(TimeSpan.FromMinutes(5));
        await RenameProgramAsync(a, programId, "Segunda de A");
        await Sync(a).DetectLocalChangesAsync();
        await SettleAsync(a, b);
        Assert.Equal("Segunda de A", await ProgramNameAsync(a, programId));
        Assert.Equal("Segunda de A", await ProgramNameAsync(b, programId));
        await AssertSameDocumentsAsync(a, b);
    }

    private static async Task<(TestApp A, TestApp B, AccountKey Key)> LinkedPairFrom(TestApp a, FakeSyncServer server, FakeClock clock)
    {
        var b = await DeviceAsync(server, clock);
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        await Sync(b).JoinAsync(key, SyncJoinMode.KeepAccount);
        await SettleAsync(a, b);
        return (a, b, key);
    }

    [Fact]
    public async Task Edit_detected_when_leaving_the_app_keeps_its_time()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Original");
        var (_, b, _) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;

        // A edita às 10h e sai do app (sem rede); B edita às 10h05 e sincroniza; A só sincroniza às 11h.
        await RenameProgramAsync(a, programId, "Editado em A às 10h");
        await Sync(a).DetectLocalChangesAsync();
        clock.Advance(TimeSpan.FromMinutes(5));
        await RenameProgramAsync(b, programId, "Editado em B às 10h05");
        await SyncAsync(b);
        clock.Advance(TimeSpan.FromMinutes(55));
        await SettleAsync(a, b);

        Assert.Equal("Editado em B às 10h05", await ProgramNameAsync(a, programId));
        Assert.Equal("Editado em B às 10h05", await ProgramNameAsync(b, programId));
    }

    [Fact]
    public async Task Detection_when_leaving_only_reads_after_a_change()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        Assert.False(SyncChangeMarker.TryConsume(a.ProfileId)); // a sincronização já cobriu tudo

        await ProgramAsync(a, "Novo");
        Assert.True(SyncChangeMarker.TryConsume(a.ProfileId));
        SyncChangeMarker.Mark(a.ProfileId);
        await Sync(a).DetectLocalChangesAsync();
        Assert.Equal(1, (await Sync(a).GetStatusAsync()).Outgoing);
        Assert.False(SyncChangeMarker.TryConsume(a.ProfileId));
    }

    // ---- Exclusões e referências ----

    [Fact]
    public async Task Deleting_something_used_on_the_other_device_keeps_it_on_both()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var custom = await a.Get<ExerciseService>().CreateCustomAsync(new ExerciseInput("Remada cavalinho", null, MuscleGroupIds.Back, [],
            EquipmentType.Barbell, ExerciseType.WeightReps, false, null, null, null, null));
        var (_, b, _) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;
        Assert.NotNull(await b.Get<ExerciseService>().GetAsync(custom));

        // B treina com o exercício; A, que ainda não sabe, apaga o exercício (sem uso em A, sai de vez).
        var programId = await b.Get<ProgramService>().CreateAsync(new ProgramInput("Costas", null, TrainingGoal.Hypertrophy, b.Clock.Today, null, null), true);
        var templateId = await b.Get<TemplateService>().CreateAsync(programId, new TemplateInput("Treino C", null, WeekDays.None));
        await b.Get<TemplateService>().SaveExercisesAsync(templateId, [new PlannedExerciseSpec(custom, 3, 0, 8, 12, null, 40, 90, null)]);
        await b.RunSessionAsync(templateId, 60m);
        await SyncAsync(b);
        Assert.True(await a.Get<ExerciseService>().DeleteOrArchiveAsync(custom)); // excluído de vez
        Assert.Null(await a.Get<ExerciseService>().GetAsync(custom));

        await SettleAsync(a, b);

        // B manteve o exercício (é usado lá) e o publicou de novo: A recebeu de volta, com o treino que o usa.
        Assert.NotNull(await b.Get<ExerciseService>().GetAsync(custom));
        Assert.NotNull(await a.Get<ExerciseService>().GetAsync(custom));
        Assert.Equal(1, await CountAsync(a, db => db.Sessions));
        Assert.Equal(0, (await Sync(a).GetStatusAsync()).Waiting);
        await AssertSameDocumentsAsync(a, b);
    }

    [Fact]
    public async Task Deletion_reaches_the_other_device()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Para apagar");
        var (_, b, _) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;
        Assert.NotNull(await ProgramNameAsync(b, programId));

        await a.Get<ProgramService>().DeleteAsync(programId);
        await SettleAsync(a, b);
        Assert.Null(await ProgramNameAsync(b, programId));
        await AssertSameDocumentsAsync(a, b);
    }

    [Fact]
    public async Task Reference_that_arrives_later_is_applied_after_the_whole_read()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await using var b = await DeviceAsync(server, clock);
        var custom = await a.Get<ExerciseService>().CreateCustomAsync(new ExerciseInput("Elevação lateral no cabo", null, MuscleGroupIds.Shoulders, [],
            EquipmentType.Cable, ExerciseType.WeightReps, false, null, null, null, null));
        var programId = await a.Get<ProgramService>().CreateAsync(new ProgramInput("Ombros", null, TrainingGoal.Hypertrophy, a.Clock.Today, null, null), true);
        var templateId = await a.Get<TemplateService>().CreateAsync(programId, new TemplateInput("Treino O", null, WeekDays.None));
        await a.Get<TemplateService>().SaveExercisesAsync(templateId, [new PlannedExerciseSpec(custom, 3, 0, 10, 15, null, 30, 60, null)]);
        await a.RunSessionAsync(templateId, 10m);
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);

        // O exercício passa para o fim da conta, e B lê um documento por página: o treino chega antes do exercício.
        var keys = SyncKeys.Derive(key);
        server.Touch(keys.AccountId, keys.DocIdFor(SyncDocName.Of(SyncDocKind.Exercise, custom).ToString()));
        server.PageSize = 1;
        await Sync(b).JoinAsync(key, SyncJoinMode.KeepAccount);
        var result = await SyncAsync(b);

        Assert.True(result.Completed);
        Assert.Equal(0, result.Waiting);
        Assert.Equal(1, await CountAsync(b, db => db.Sessions));
        Assert.NotNull(await b.Get<ExerciseService>().GetAsync(custom));
        server.PageSize = SyncApi.MaxPullItems;
        await SettleAsync(a, b);
        await AssertSameDocumentsAsync(a, b);
    }

    // ---- Modos de entrada ----

    [Theory]
    [InlineData(SyncJoinMode.KeepAccount, "Ana")]
    [InlineData(SyncJoinMode.KeepDevice, "Bia")]
    public async Task Joining_keeps_the_data_of_both_sides_and_the_chosen_side_wins(SyncJoinMode mode, string expectedName)
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await using var b = await DeviceAsync(server, clock);
        await a.Get<ProfileService>().UpdateAsync(a.ProfileId, new ProfileInput("Ana", null, BiologicalSex.NotInformed, null, BodyGoal.NotInformed));
        var programA = await ProgramAsync(a, "Do aparelho A");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);

        // B editou o perfil depois (carimbo mais novo), mas quem decide na entrada é o lado escolhido.
        clock.Advance(TimeSpan.FromHours(1));
        await b.Get<ProfileService>().UpdateAsync(b.ProfileId, new ProfileInput("Bia", null, BiologicalSex.NotInformed, null, BodyGoal.NotInformed));
        var programB = await ProgramAsync(b, "Do aparelho B");
        await Sync(b).JoinAsync(key, mode);
        await SettleAsync(b, a);

        Assert.Equal("Do aparelho A", await ProgramNameAsync(b, programA));
        Assert.Equal("Do aparelho B", await ProgramNameAsync(a, programB));
        Assert.Equal(expectedName, (await a.Get<ProfileService>().ListAsync()).Single().Name);
        Assert.Equal(expectedName, (await b.Get<ProfileService>().ListAsync()).Single().Name);
        await AssertSameDocumentsAsync(a, b);
    }

    [Fact]
    public async Task Synced_template_version_counts_as_used()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var (_, templateId) = await a.CreateProgramAsync("Força", activate: true, "Treino A", "agachamento-livre");
        var before = (await a.Get<TemplateService>().GetAsync(templateId))!.CurrentVersion!;
        await Sync(a).CreateAccountAsync();
        await SyncAsync(a);

        await a.Get<TemplateService>().SaveExercisesAsync(templateId,
            [new PlannedExerciseSpec(await a.ExerciseIdAsync("supino-reto-barra"), 3, 0, 8, 12, null, 40, 90, null)]);
        var after = (await a.Get<TemplateService>().GetAsync(templateId))!.CurrentVersion!;
        Assert.NotEqual(before.Id, after.Id);
        Assert.Equal(before.VersionNumber + 1, after.VersionNumber);
    }

    // ---- Conta, chave e aparelhos ----

    [Fact]
    public async Task Deleted_account_stops_sync_on_the_other_device_and_keeps_its_data()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Fica nos aparelhos");
        var (_, b, _) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;

        await Sync(a).DeleteAccountAsync();
        Assert.Equal(0, server.AccountCount);
        Assert.Equal(SyncStatusKind.Off, (await Sync(a).GetStatusAsync()).Kind);

        var result = await SyncAsync(b);
        Assert.True(result.AccountGone);
        Assert.Equal(SyncStatusKind.AccountGone, (await Sync(b).GetStatusAsync()).Kind);
        Assert.DoesNotContain(b.SecureStore.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
        Assert.Null(await Sync(b).GetKeyAsync());
        Assert.Equal("Fica nos aparelhos", await ProgramNameAsync(b, programId));
        Assert.Equal("Fica nos aparelhos", await ProgramNameAsync(a, programId));
        Assert.Equal(0, await CountAsync(b, db => db.SyncDocStates));

        await Sync(b).TurnOffAsync();
        Assert.Equal(SyncStatusKind.Off, (await Sync(b).GetStatusAsync()).Kind);
    }

    [Fact]
    public async Task Recreated_account_receives_everything_again()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await ProgramAsync(a, "Um");
        await ProgramAsync(a, "Dois");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        var keys = SyncKeys.Derive(key);
        var request = new SyncCredentialsRequest(keys.AccountId, keys.AuthSecret);
        await server.DeleteAccountAsync(request);
        await server.CreateAccountAsync(request); // mesma chave, conta nova (época nova)

        var result = await SyncAsync(a);
        Assert.True(result.Completed);
        Assert.Equal((await DocsAsync(a)).Count, server.Documents(keys.AccountId).Count);
    }

    [Fact]
    public async Task Removed_device_signs_in_again_with_the_key()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var (_, b, key) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;
        var account = await Sync(a).GetAccountAsync();
        Assert.Equal(2, account.Devices.Count);
        Assert.All(account.Devices, d => Assert.Equal("Celular de teste", d.Label));
        var other = account.Devices.Single(d => !d.Current);
        var self = account.Devices.Single(d => d.Current);
        await Assert.ThrowsAsync<DomainException>(() => Sync(a).RemoveDeviceAsync(self.Id));

        await Sync(a).RemoveDeviceAsync(other.Id);
        Assert.Equal(1, server.DeviceCount(AccountIdOf(key)));
        var signIns = server.SignIns;
        var programId = await ProgramAsync(a, "Depois da remoção");
        await SettleAsync(a, b);

        Assert.Equal(signIns + 1, server.SignIns);
        Assert.Equal(2, server.DeviceCount(AccountIdOf(key)));
        Assert.Equal("Depois da remoção", await ProgramNameAsync(b, programId));
    }

    [Fact]
    public async Task Same_account_cannot_be_used_by_two_profiles_or_by_the_sample()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var key = await Sync(a).CreateAccountAsync();
        await Assert.ThrowsAsync<DomainException>(() => Sync(a).CreateAccountAsync()); // já ligada

        var second = await a.CreateProfileAsync("Segundo perfil");
        await a.SwitchToAsync(second);
        var error = await Assert.ThrowsAsync<DomainException>(() => Sync(a).JoinAsync(key, SyncJoinMode.KeepAccount));
        Assert.Equal(SyncText.KeyInUse, error.Message);

        var sample = await a.Get<SampleDataService>().LoadAsync(includeHistory: false);
        await a.SwitchToAsync(sample);
        Assert.Equal(SyncStatusKind.NotAllowed, (await Sync(a).GetStatusAsync()).Kind);
        error = await Assert.ThrowsAsync<DomainException>(() => Sync(a).CreateAccountAsync());
        Assert.Equal(SyncText.SampleProfile, error.Message);
    }

    [Fact]
    public async Task Wrong_key_and_offline_join_explain_what_happened()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var error = await Assert.ThrowsAsync<DomainException>(() => Sync(a).JoinAsync(AccountKey.Generate(), SyncJoinMode.KeepAccount));
        Assert.Equal(SyncText.NoAccount, error.Message);

        server.Fail = _ => new SyncApiException(SyncApiFailure.Network);
        error = await Assert.ThrowsAsync<DomainException>(() => Sync(a).CreateAccountAsync());
        Assert.Contains("Sem conexão", error.Message);
        Assert.Equal(SyncStatusKind.Off, (await Sync(a).GetStatusAsync()).Kind);
        Assert.DoesNotContain(a.SecureStore.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Key_token_and_contents_never_reach_the_database_or_the_server_in_clear()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await ProgramAsync(a, "Programa secreto de teste");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        var keys = SyncKeys.Derive(key);
        var token = a.SecureStore.Values.Single(kv => kv.Key.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal)).Value.Split('|')[2];

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var dbFiles = Directory.GetFiles(Path.Combine(a.Root, "data")).Select(File.ReadAllBytes).ToList();
        foreach (var secret in new[] { key.ToString(), Convert.ToBase64String(key.ToSecret()), keys.AuthSecret, token })
            Assert.DoesNotContain(dbFiles, bytes => Contains(bytes, Encoding.UTF8.GetBytes(secret)));

        foreach (var (_, _, payload) in server.Documents(keys.AccountId))
            Assert.False(Contains(payload, Encoding.UTF8.GetBytes("Programa secreto")));
        Assert.All(server.DeviceLabels(keys.AccountId), label => Assert.False(Contains(label!, Encoding.UTF8.GetBytes("Celular"))));
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    // ---- Restauração e exclusão de perfil ----

    [Fact]
    public async Task Restoring_a_backup_turns_sync_off_everywhere_on_the_device()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        var backup = await a.Get<IBackupService>().CreateBackupAsync(Path.Combine(a.Root, "export"));

        await using (await Sync(a).PauseAsync())
            await a.Get<IBackupService>().RestoreAsync(backup);

        await using var restarted = await a.RestartAsync();
        Assert.Equal(SyncStatusKind.Off, (await Sync(restarted).GetStatusAsync()).Kind);
        Assert.DoesNotContain(restarted.SecureStore.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
        await using var db = restarted.CreateAllProfilesDb();
        Assert.Equal(0, await db.SyncLinks.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await db.SyncDocStates.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task Deleting_a_synced_profile_leaves_the_account_and_forgets_the_key()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var second = await a.CreateProfileAsync("Perfil que sincroniza");
        await a.SwitchToAsync(second);
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        Assert.Equal(1, server.DeviceCount(AccountIdOf(key)));

        await a.Get<ProfileService>().DeleteAsync(second, "Perfil que sincroniza", null);

        Assert.Equal(1, server.AccountCount);
        Assert.Equal(0, server.DeviceCount(AccountIdOf(key)));
        Assert.DoesNotContain(a.SecureStore.Values.Keys, k => k.StartsWith("gymtrack.sync.link.", StringComparison.Ordinal));
        await using var db = a.CreateAllProfilesDb();
        Assert.Equal(0, await db.SyncLinks.IgnoreQueryFilters().CountAsync());
    }

    // ---- Falhas ----

    [Fact]
    public async Task Network_failures_back_off_and_the_button_still_tries()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        clock.Advance(TimeSpan.FromHours(1));

        server.Fail = op => op == "pull" ? new SyncApiException(SyncApiFailure.ServerError) : null;
        var failed = await Sync(a).SyncNowAsync(SyncTrigger.AppOpen);
        Assert.NotNull(failed);
        Assert.False(failed.Completed);
        Assert.Equal(SyncProblem.ServerUnavailable, failed.Problem);
        var status = await Sync(a).GetStatusAsync();
        Assert.Equal(SyncProblem.ServerUnavailable, status.Problem);
        Assert.NotNull(status.RetryAt);

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(await Sync(a).SyncNowAsync(SyncTrigger.WorkoutFinished)); // espera o tempo de nova tentativa
        server.Fail = op => op == "pull" ? new SyncApiException(SyncApiFailure.RateLimited, retryAfter: TimeSpan.FromHours(2)) : null;
        var limited = await Sync(a).SyncNowAsync(SyncTrigger.Manual); // o botão tenta mesmo assim
        Assert.Equal(SyncProblem.RateLimited, limited!.Problem);
        Assert.True((await Sync(a).GetStatusAsync()).RetryAt >= clock.UtcNow.AddHours(2));

        server.Fail = null;
        var ok = await Sync(a).SyncNowAsync(SyncTrigger.Manual);
        Assert.True(ok!.Completed);
        status = await Sync(a).GetStatusAsync();
        Assert.Equal(SyncProblem.None, status.Problem);
        Assert.Null(status.RetryAt);
        Assert.Null(await Sync(a).SyncNowAsync(SyncTrigger.AppOpen)); // abriu o app há pouco: não sincroniza de novo
    }

    [Fact]
    public async Task Full_account_keeps_changes_here_and_still_sends_deletions()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var old = await ProgramAsync(a, "Antigo");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        var accountId = AccountIdOf(key);
        server.QuotaBytes = server.Documents(accountId).Sum(d => (long)d.Payload.Length);

        var added = await ProgramAsync(a, "Novo, sem espaço na conta");
        var result = await SyncAsync(a);
        Assert.True(result.QuotaFull);
        var status = await Sync(a).GetStatusAsync();
        Assert.NotNull(status.QuotaFullAt);
        Assert.True(status.Outgoing > 0);

        var keys = SyncKeys.Derive(key);
        var oldDocId = keys.DocIdFor(SyncDocName.Of(SyncDocKind.Program, old).ToString());
        var before = server.Documents(accountId).Single(d => d.DocId == oldDocId).Version;
        await a.Get<ProgramService>().DeleteAsync(old);
        await SyncAsync(a);
        Assert.True(server.Documents(accountId).Single(d => d.DocId == oldDocId).Version > before); // a exclusão subiu

        server.QuotaBytes = SyncApi.QuotaBytes;
        await SyncAsync(a);
        status = await Sync(a).GetStatusAsync();
        Assert.Null(status.QuotaFullAt);
        Assert.Equal(0, status.Outgoing);
        Assert.Contains(server.Documents(accountId),
            d => d.DocId == keys.DocIdFor(SyncDocName.Of(SyncDocKind.Program, added).ToString()));
    }

    [Fact]
    public async Task Document_from_a_newer_app_waits_and_is_not_overwritten()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Programa");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        var keys = SyncKeys.Derive(key);
        var docId = keys.DocIdFor(SyncDocName.Of(SyncDocKind.Program, programId).ToString());
        var newer = new byte[64];
        newer[0] = SyncEnvelope.FormatVersion + 1;
        server.Put(keys.AccountId, docId, newer);

        var result = await SyncAsync(a);
        Assert.Equal(1, result.Waiting);
        await RenameProgramAsync(a, programId, "Editado aqui");
        await SyncAsync(a);

        Assert.Equal(newer, server.Documents(keys.AccountId).Single(d => d.DocId == docId).Payload);
        Assert.Equal("Editado aqui", await ProgramNameAsync(a, programId));
        Assert.Equal(1, (await Sync(a).GetStatusAsync()).Waiting);
    }

    [Fact]
    public async Task Corrupted_document_is_never_applied_and_a_valid_version_replaces_it()
    {
        var server = new FakeSyncServer();
        var clock = new FakeClock();
        await using var a = await DeviceAsync(server, clock);
        var programId = await ProgramAsync(a, "Programa");
        var (_, b, key) = await LinkedPairFrom(a, server, clock);
        await using var _b = b;
        var keys = SyncKeys.Derive(key);
        var docId = keys.DocIdFor(SyncDocName.Of(SyncDocKind.Program, programId).ToString());
        var garbage = new byte[80];
        Random.Shared.NextBytes(garbage);
        garbage[0] = SyncEnvelope.FormatVersion;
        server.Put(keys.AccountId, docId, garbage);

        var result = await SyncAsync(b);
        Assert.Equal(1, result.Unreadable);
        Assert.Equal("Programa", await ProgramNameAsync(b, programId));

        await RenameProgramAsync(a, programId, "Versão válida");
        await SettleAsync(a, b);
        Assert.Equal("Versão válida", await ProgramNameAsync(b, programId));
        await AssertSameDocumentsAsync(a, b);
    }
}
