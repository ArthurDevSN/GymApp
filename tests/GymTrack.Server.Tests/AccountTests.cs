using System.Net;
using GymTrack.Application.Sync;

namespace GymTrack.Server.Tests;

[Collection(PostgresCollection.Name)]
public sealed class AccountTests(PostgresFixture db)
{
    [PostgresFact]
    public async Task Account_is_created_used_on_two_devices_and_deleted_with_everything()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();

        var first = await api.CreateAccountAsync(keys, [1, 2, 3]);
        Assert.NotNull(SyncApi.DecodeSecret(first.Token));
        await SyncTestClient.AssertErrorAsync(await api.PostCredentialsAsync(SyncApi.AccountPath, keys),
            HttpStatusCode.Conflict, SyncApiErrors.AccountExists);

        // Entrar de novo é um aparelho novo, com token próprio, na mesma conta (mesma época).
        var second = await api.SignInAsync(keys, [4, 5]);
        Assert.NotEqual(first.Token, second.Token);
        Assert.NotEqual(first.DeviceId, second.DeviceId);
        Assert.Equal(first.Epoch, second.Epoch);

        await api.PushAsync(second.Token, SyncTestClient.RandomItem(300), SyncTestClient.RandomItem(500));
        var info = await api.AccountAsync(second.Token);
        Assert.Equal(first.Epoch, info.Epoch);
        Assert.Equal(2, info.DocumentCount);
        Assert.Equal(800, info.BytesUsed);
        Assert.Equal(SyncApi.QuotaBytes, info.QuotaBytes);
        Assert.Equal(2, info.Devices.Count);
        Assert.True(info.Devices.Single(d => d.Id == second.DeviceId).Current);
        Assert.False(info.Devices.Single(d => d.Id == first.DeviceId).Current);
        Assert.Equal(new byte[] { 1, 2, 3 }, info.Devices.Single(d => d.Id == first.DeviceId).Label);

        // O servidor só guarda hashes (SHA-256): nem o segredo de acesso nem os tokens ficam no banco.
        Assert.Equal(first.Epoch, await db.ScalarAsync<Guid>("SELECT id FROM accounts WHERE public_id = $1", keys.AccountId));
        var authSecret = SyncApi.DecodeSecret(keys.AuthSecret)!;
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM accounts WHERE auth_hash = sha256($1)", authSecret));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM accounts WHERE auth_hash = $1", authSecret));
        foreach (var token in new[] { SyncApi.DecodeSecret(first.Token)!, SyncApi.DecodeSecret(second.Token)! })
        {
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM devices WHERE token_hash = sha256($1)", token));
            Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM devices WHERE token_hash = $1", token));
        }

        // Desconectar o primeiro aparelho: o token dele deixa de valer; o do outro continua.
        Assert.Equal(HttpStatusCode.NoContent,
            (await api.SendAsync(HttpMethod.Delete, $"{SyncApi.DevicesPath}/{first.DeviceId}", second.Token)).StatusCode);
        await SyncTestClient.AssertErrorAsync(await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, first.Token),
            HttpStatusCode.Unauthorized, SyncApiErrors.Unauthorized);
        await SyncTestClient.AssertErrorAsync(
            await api.SendAsync(HttpMethod.Delete, $"{SyncApi.DevicesPath}/{Guid.NewGuid()}", second.Token),
            HttpStatusCode.NotFound, SyncApiErrors.NotFound);
        Assert.Single((await api.AccountAsync(second.Token)).Devices);

        // Excluir a conta com o segredo (o mesmo pedido da página web): some tudo.
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, keys)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, second.Token)).StatusCode);
        await SyncTestClient.AssertErrorAsync(await api.PostCredentialsAsync(SyncApi.SessionPath, keys),
            HttpStatusCode.Unauthorized, SyncApiErrors.InvalidCredentials);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM accounts WHERE id = $1", first.Epoch));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM devices WHERE account_id = $1", first.Epoch));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM documents WHERE account_id = $1", first.Epoch));

        // A mesma chave pode criar a conta de novo, com outra época: os aparelhos sabem que precisam reenviar tudo.
        var recreated = await api.CreateAccountAsync(keys);
        Assert.NotEqual(first.Epoch, recreated.Epoch);
        Assert.Equal(0, (await api.AccountAsync(recreated.Token)).DocumentCount);
    }

    [PostgresFact]
    public async Task Wrong_secret_and_unknown_account_get_the_same_answer_and_change_nothing()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();
        await api.CreateAccountAsync(keys);
        var otherSecret = SyncTestClient.NewKeys().AuthSecret;

        var wrongSecret = await api.PostCredentialsAsync(SyncApi.SessionPath, new SyncCredentialsRequest(keys.AccountId, otherSecret));
        var unknown = await api.PostCredentialsAsync(SyncApi.SessionPath, SyncTestClient.NewKeys());
        await SyncTestClient.AssertErrorAsync(wrongSecret, HttpStatusCode.Unauthorized, SyncApiErrors.InvalidCredentials);
        await SyncTestClient.AssertErrorAsync(unknown, HttpStatusCode.Unauthorized, SyncApiErrors.InvalidCredentials);
        Assert.Equal(await wrongSecret.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        // Excluir com o segredo errado não exclui.
        await SyncTestClient.AssertErrorAsync(
            await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, new SyncCredentialsRequest(keys.AccountId, otherSecret)),
            HttpStatusCode.Unauthorized, SyncApiErrors.InvalidCredentials);
        Assert.Single((await api.AccountAsync((await api.SignInAsync(keys)).Token)).Devices, d => d.Current);
        Assert.Equal(2L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM devices d JOIN accounts a ON a.id = d.account_id WHERE a.public_id = $1", keys.AccountId));
    }

    [PostgresFact]
    public async Task Too_many_devices_drop_the_one_used_longest_ago()
    {
        using var factory = new ServerFactory(db.ApiConnectionString,
            new Dictionary<string, string?> { ["Sync:MaxDevices"] = "3" });
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();

        var d1 = await api.CreateAccountAsync(keys);
        factory.Time.Advance(TimeSpan.FromHours(1));
        var d2 = await api.SignInAsync(keys);
        factory.Time.Advance(TimeSpan.FromHours(1));
        await api.AccountAsync(d1.Token); // d1 volta a ser usado: o último acesso dele é atualizado
        factory.Time.Advance(TimeSpan.FromHours(1));
        var d3 = await api.SignInAsync(keys);
        factory.Time.Advance(TimeSpan.FromHours(1));
        var d4 = await api.SignInAsync(keys);

        var devices = (await api.AccountAsync(d4.Token)).Devices.Select(d => d.Id).Order().ToList();
        Assert.Equal(new[] { d1.DeviceId, d3.DeviceId, d4.DeviceId }.Order().ToList(), devices);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, d2.Token)).StatusCode);
    }

    [PostgresFact]
    public async Task Last_access_is_written_at_most_once_an_hour()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();
        var session = await api.CreateAccountAsync(keys);
        var created = factory.Time.GetUtcNow().UtcDateTime;

        factory.Time.Advance(TimeSpan.FromMinutes(59));
        await api.AccountAsync(session.Token);
        Assert.Equal(created, await LastSeenAsync());

        factory.Time.Advance(TimeSpan.FromMinutes(1));
        await api.AccountAsync(session.Token);
        Assert.Equal(created.AddHours(1), await LastSeenAsync());
        var device = (await api.AccountAsync(session.Token)).Devices.Single();
        Assert.Equal(created.AddHours(1), device.LastSeenAt);
        return;

        Task<DateTime> LastSeenAsync() => db.ScalarAsync<DateTime>("SELECT last_seen_at FROM accounts WHERE id = $1", session.Epoch);
    }

    [PostgresFact]
    public async Task Accounts_without_access_for_a_year_are_deleted_with_their_data()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var idle = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var active = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        await api.PushAsync(idle.Token, SyncTestClient.RandomItem());
        await api.PushAsync(active.Token, SyncTestClient.RandomItem());

        factory.Time.Advance(TimeSpan.FromDays(200));
        await api.PullAsync(active.Token);
        factory.Time.Advance(TimeSpan.FromDays(166)); // 366 dias sem acesso para uma, 166 para a outra

        var removed = await factory.WithServiceAsync<AccountService, int>(s => s.PurgeInactiveAsync(CancellationToken.None));
        Assert.True(removed >= 1);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM accounts WHERE id = $1", idle.Epoch));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM devices WHERE account_id = $1", idle.Epoch));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM documents WHERE account_id = $1", idle.Epoch));
        Assert.Single((await api.PullAsync(active.Token)).Documents);

        // 0 desliga a limpeza.
        using var off = new ServerFactory(db.ApiConnectionString,
            new Dictionary<string, string?> { ["Sync:InactiveAccountDays"] = "0" });
        Assert.Equal(0, await off.WithServiceAsync<AccountService, int>(s => s.PurgeInactiveAsync(CancellationToken.None)));
    }

    [PostgresFact]
    public async Task Device_label_is_kept_as_opaque_bytes()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var label = new byte[SyncApi.MaxDeviceLabelBytes];
        Random.Shared.NextBytes(label);
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys(), label);
        var info = await api.AccountAsync(session.Token);
        Assert.Equal(label, info.Devices.Single().Label);

        var withoutLabel = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var json = await (await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, withoutLabel.Token)).Content.ReadAsStringAsync();
        Assert.DoesNotContain("label", json); // sem nome: o campo nem aparece
        Assert.Null((await api.AccountAsync(withoutLabel.Token)).Devices.Single().Label);
    }
}
