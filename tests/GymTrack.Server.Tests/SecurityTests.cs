using System.Net;
using System.Text;
using GymTrack.Application.Sync;
using Npgsql;

namespace GymTrack.Server.Tests;

/// <summary>Limites, permissões do banco e registros (precisam do PostgreSQL).</summary>
[Collection(PostgresCollection.Name)]
public sealed class SecurityTests(PostgresFixture db)
{
    [PostgresFact]
    public async Task New_accounts_are_limited_per_ip_and_in_total()
    {
        using (var perIp = new ServerFactory(db.ApiConnectionString,
                   new Dictionary<string, string?> { ["Sync:NewAccountsPerIpPerDay"] = "2" }))
        {
            var api = perIp.Client();
            perIp.ClientIp = "198.51.100.1";
            await api.CreateAccountAsync(SyncTestClient.NewKeys());
            await api.CreateAccountAsync(SyncTestClient.NewKeys());
            var refused = await api.PostCredentialsAsync(SyncApi.AccountPath, SyncTestClient.NewKeys());
            await SyncTestClient.AssertErrorAsync(refused, HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
            Assert.True(int.Parse(refused.Headers.GetValues("Retry-After").Single()) > 0);
            perIp.ClientIp = "198.51.100.2"; // outro IP tem a cota dele
            await api.CreateAccountAsync(SyncTestClient.NewKeys());
        }

        using var total = new ServerFactory(db.ApiConnectionString,
            new Dictionary<string, string?> { ["Sync:NewAccountsPerDay"] = "1" });
        var client = total.Client();
        await client.CreateAccountAsync(SyncTestClient.NewKeys());
        var full = await client.PostCredentialsAsync(SyncApi.AccountPath, SyncTestClient.NewKeys());
        await SyncTestClient.AssertErrorAsync(full, HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        Assert.True(full.Headers.Contains("Retry-After"));
    }

    [PostgresFact]
    public async Task Attempts_with_the_secret_are_limited_per_ip()
    {
        using var factory = new ServerFactory(db.ApiConnectionString,
            new Dictionary<string, string?> { ["Sync:CredentialAttemptsPerIpPerHour"] = "3" });
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();
        await api.CreateAccountAsync(keys); // criar conta tem limite próprio
        await api.SignInAsync(keys);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.PostCredentialsAsync(SyncApi.SessionPath, SyncTestClient.NewKeys())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, SyncTestClient.NewKeys())).StatusCode);
        await SyncTestClient.AssertErrorAsync(await api.PostCredentialsAsync(SyncApi.SessionPath, keys),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        await SyncTestClient.AssertErrorAsync(await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, keys),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
    }

    [PostgresFact]
    public async Task Requests_are_limited_per_account_and_per_ip()
    {
        using (var perAccount = new ServerFactory(db.ApiConnectionString,
                   new Dictionary<string, string?> { ["Sync:RequestsPerAccountPerHour"] = "3" }))
        {
            var api = perAccount.Client();
            var keys = SyncTestClient.NewKeys();
            var first = await api.CreateAccountAsync(keys);
            var second = await api.SignInAsync(keys); // outro aparelho da mesma conta divide o limite
            var other = await api.CreateAccountAsync(SyncTestClient.NewKeys());
            await api.AccountAsync(first.Token);
            await api.PullAsync(second.Token);
            await api.PushAsync(first.Token, SyncTestClient.RandomItem());
            await SyncTestClient.AssertErrorAsync(await api.SendAsync(HttpMethod.Get, SyncApi.ChangesPath, second.Token),
                HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
            await api.AccountAsync(other.Token); // a outra conta não é afetada
        }

        using var perIp = new ServerFactory(db.ApiConnectionString,
            new Dictionary<string, string?> { ["Sync:RequestsPerIpPerHour"] = "4" });
        var client = perIp.Client();
        var session = await client.CreateAccountAsync(SyncTestClient.NewKeys());
        await client.AccountAsync(session.Token);
        await client.PullAsync(session.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, SyncApi.AccountPath, "x")).StatusCode);
        // O 5º pedido do mesmo IP é recusado antes de qualquer consulta, até com um token inventado.
        await SyncTestClient.AssertErrorAsync(await client.SendAsync(HttpMethod.Get, SyncApi.AccountPath, session.Token),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        await SyncTestClient.AssertErrorAsync(await client.PostCredentialsAsync(SyncApi.AccountPath, SyncTestClient.NewKeys()),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync("/health")).StatusCode); // a verificação da hospedagem não conta
    }

    [PostgresFact]
    public async Task Api_role_can_only_read_and_write_the_three_tables()
    {
        await using var connection = new NpgsqlConnection(db.ApiConnectionString);
        await connection.OpenAsync();
        foreach (var table in DatabaseSetup.Tables)
            await PostgresFixture.ExecuteAsync(connection, $"SELECT count(*) FROM {table}");

        foreach (var sql in new[]
                 {
                     "CREATE TABLE intruder (id int)",
                     "DROP TABLE documents",
                     "ALTER TABLE accounts ADD COLUMN extra int",
                     "TRUNCATE devices",
                     "CREATE INDEX ix_intruder ON documents (updated_at)",
                     "SELECT count(*) FROM \"__EFMigrationsHistory\"",
                     "CREATE ROLE intruder",
                     "CREATE DATABASE intruder"
                 })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(connection, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    [PostgresFact]
    public async Task Grant_refuses_the_owner_unknown_roles_and_roles_with_more_power()
    {
        var owner = new NpgsqlConnectionStringBuilder(db.OwnerConnectionString).Username!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, owner));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, "gymtrack_nobody_" + Guid.NewGuid().ToString("N")[..8]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, "x\"; DROP TABLE documents; --"));

        var powerful = "gymtrack_power_" + Guid.NewGuid().ToString("N")[..8];
        var member = "gymtrack_member_" + Guid.NewGuid().ToString("N")[..8];
        await using var admin = new NpgsqlConnection(PostgresFixture.AdminConnectionString);
        await admin.OpenAsync();
        await PostgresFixture.ExecuteAsync(admin, $"CREATE ROLE \"{powerful}\" LOGIN CREATEDB");
        await PostgresFixture.ExecuteAsync(admin, $"CREATE ROLE \"{member}\" LOGIN IN ROLE \"{db.ApiRole}\"");
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, powerful));
            await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, member));
        }
        finally
        {
            await PostgresFixture.ExecuteAsync(admin, $"DROP ROLE \"{powerful}\"");
            await PostgresFixture.ExecuteAsync(admin, $"DROP ROLE \"{member}\"");
        }

        // Refazer as migrações e as permissões não muda nada.
        Assert.Empty(await DatabaseSetup.MigrateAsync(db.OwnerConnectionString));
        await DatabaseSetup.GrantApiRoleAsync(db.OwnerConnectionString, db.ApiRole);
        Assert.Equal(3L, await db.ScalarAsync<long>(
            "SELECT count(DISTINCT table_name) FROM information_schema.role_table_grants WHERE grantee = $1", db.ApiRole));
        Assert.Equal(12L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.role_table_grants WHERE grantee = $1", db.ApiRole));
    }

    [PostgresFact]
    public async Task Logs_never_carry_keys_tokens_content_or_addresses()
    {
        using var factory = new ServerFactory(db.ApiConnectionString) { ClientIp = "198.51.100.23" };
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();
        var label = Encoding.UTF8.GetBytes("Celular da Ana");
        var first = await api.CreateAccountAsync(keys, label);
        var second = await api.SignInAsync(keys);
        var item = SyncTestClient.RandomItem(64);
        await api.PushAsync(first.Token, item);
        await api.PullAsync(second.Token);
        await api.PostCredentialsAsync(SyncApi.SessionPath, new SyncCredentialsRequest(keys.AccountId, SyncTestClient.NewKeys().AuthSecret));
        await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, SyncTestClient.NewKeys().AuthSecret); // token inventado
        await api.SendAsync(HttpMethod.Delete, $"{SyncApi.DevicesPath}/{second.DeviceId}", first.Token);
        await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, keys);

        // Erro do banco (conexão recusada) num pedido autenticado: o registro diz o que falhou, sem o token.
        using var broken = new ServerFactory(ServerFactory.NoDatabase) { ClientIp = "198.51.100.23" };
        var response = await broken.Client().SendAsync(HttpMethod.Get, SyncApi.AccountPath, first.Token);
        await SyncTestClient.AssertErrorAsync(response, HttpStatusCode.InternalServerError, SyncApiErrors.ServerError);
        Assert.Contains(broken.Logs.Lines, l => l.Contains("Falha no banco"));

        var secrets = new[]
        {
            keys.AccountId, keys.AuthSecret, first.Token, second.Token, item.DocId, Convert.ToBase64String(item.Payload),
            Convert.ToBase64String(label), "Celular da Ana", first.Epoch.ToString(), "198.51.100.23"
        };
        foreach (var line in factory.Logs.Lines.Concat(broken.Logs.Lines))
            foreach (var secret in secrets)
                Assert.DoesNotContain(secret, line);
    }
}
