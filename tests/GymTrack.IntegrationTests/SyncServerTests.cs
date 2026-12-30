using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Sync;
using GymTrack.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using static GymTrack.IntegrationTests.SyncEngineTests;

namespace GymTrack.IntegrationTests;

/// <summary>
/// Banco PostgreSQL do servidor da sincronização para os testes de ponta a ponta: criado do zero pelas migrações do
/// servidor, com o papel da API só com as permissões que o migrate dá, e apagado no fim. A conexão de administração vem de
/// GYMTRACK_TEST_PG (um papel com CREATEDB e CREATEROLE, como nos testes do servidor).
/// </summary>
public sealed class SyncServerDatabase : IAsyncLifetime
{
    public const string Variable = "GYMTRACK_TEST_PG";

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly string _password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static string? AdminConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } value ? value : null;

    private string DatabaseName => "gymtrack_e2e_" + _suffix;

    private string ApiRole => "gymtrack_e2e_api_" + _suffix;

    public string ApiConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        if (AdminConnectionString is not { } admin) return;
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await ExecuteAsync(connection, $"CREATE DATABASE \"{DatabaseName}\"");
            await ExecuteAsync(connection, $"CREATE ROLE \"{ApiRole}\" LOGIN PASSWORD '{_password}'");
        }
        var owner = new NpgsqlConnectionStringBuilder(admin) { Database = DatabaseName }.ConnectionString;
        await DatabaseSetup.MigrateAsync(owner);
        await DatabaseSetup.GrantApiRoleAsync(owner, ApiRole);
        ApiConnectionString = new NpgsqlConnectionStringBuilder(admin)
        {
            Database = DatabaseName, Username = ApiRole, Password = _password
        }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (AdminConnectionString is not { } admin) return;
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await ExecuteAsync(connection, $"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)");
        await ExecuteAsync(connection, $"DROP ROLE IF EXISTS \"{ApiRole}\"");
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class SyncServerCollection : ICollectionFixture<SyncServerDatabase>
{
    public const string Name = "Servidor da sincronização";
}

/// <summary>Teste que precisa do PostgreSQL: ignorado, com o motivo, quando GYMTRACK_TEST_PG não está definida.</summary>
public sealed class SyncServerFactAttribute : FactAttribute
{
    public SyncServerFactAttribute()
    {
        if (SyncServerDatabase.AdminConnectionString is null)
            Skip = $"PostgreSQL de teste não configurado: defina {SyncServerDatabase.Variable} (veja docs/sincronizacao.md).";
    }
}

/// <summary>
/// O servidor real em memória (TestServer, ambiente de produção) sobre o banco de teste. Os pedidos do TestServer chegam
/// sem IP: os limites por IP ficam altos, como nos testes do servidor.
/// </summary>
internal sealed class SyncTestServer(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Sync"] = connectionString,
            ["Sync:PurgeEnabled"] = "false",
            ["Sync:NewAccountsPerIpPerDay"] = "100000",
            ["Sync:NewAccountsPerDay"] = "100000",
            ["Sync:CredentialAttemptsPerIpPerHour"] = "100000",
            ["Sync:RequestsPerAccountPerHour"] = "100000",
            ["Sync:RequestsPerIpPerHour"] = "100000"
        };
        if (settings is not null)
            foreach (var (key, value) in settings) values[key] = value;
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(values));
    }

    /// <summary>O cliente HTTP do app (o mesmo do celular), apontado para este servidor.</summary>
    public ISyncApiClient AppClient() =>
        new SyncApiClient(CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        }));
}

/// <summary>
/// Sincronização de ponta a ponta: dois aparelhos (dois TestApps, cada um com o seu SQLite) com o motor e o cliente HTTP do
/// app, falando com o servidor real sobre um PostgreSQL de teste. Confere que o contrato do app e o do servidor batem.
/// </summary>
[Collection(SyncServerCollection.Name)]
public sealed class SyncServerTests(SyncServerDatabase database)
{
    [SyncServerFact]
    public async Task Two_devices_exchange_everything_through_the_real_server()
    {
        await using var server = new SyncTestServer(database.ApiConnectionString);
        var clock = new FakeClock();
        await using var a = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient());
        await using var b = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient());

        var (programId, templateId) = await a.CreateProgramAsync("Força", activate: true, "Treino A", "agachamento-livre", "supino-reto-barra");
        await a.RunSessionAsync(templateId, 80m);
        await a.Get<BodyMeasurementService>().SaveEntryAsync(null, new BodyEntryInput(a.Clock.Today, new TimeOnly(7, 0), 82.5m, null));

        var key = await Sync(a).CreateAccountAsync();
        var first = await SyncAsync(a);
        Assert.True(first.Completed);
        Assert.True(first.Sent > 0);

        await Sync(b).JoinAsync(key, SyncJoinMode.KeepAccount);
        var received = await SyncAsync(b);
        Assert.True(received.Completed);
        Assert.True(received.DataChanged);
        await SettleAsync(a, b);
        await AssertSameDocumentsAsync(a, b);

        // Edição num aparelho e exclusão no outro.
        clock.Advance(TimeSpan.FromMinutes(3));
        await RenameProgramAsync(b, programId, "Força total");
        var extra = await ProgramAsync(a, "Extra");
        await SettleAsync(b, a);
        Assert.Equal("Força total", await ProgramNameAsync(a, programId));
        Assert.Equal("Extra", await ProgramNameAsync(b, extra));
        await a.Get<ProgramService>().DeleteAsync(extra);
        await SettleAsync(a, b);
        Assert.Null(await ProgramNameAsync(b, extra));
        await AssertSameDocumentsAsync(a, b);

        // Aparelhos e espaço, com os nomes abertos pela chave.
        var account = await Sync(b).GetAccountAsync();
        Assert.Equal(2, account.Devices.Count);
        Assert.All(account.Devices, d => Assert.Equal("Celular de teste", d.Label));
        Assert.Single(account.Devices, d => d.Current);
        Assert.True(account.BytesUsed > 0);
        Assert.Equal(SyncApi.QuotaBytes, account.QuotaBytes);
    }

    [SyncServerFact]
    public async Task Removed_device_returns_with_the_key_and_a_deleted_account_stops_the_other_device()
    {
        await using var server = new SyncTestServer(database.ApiConnectionString);
        var clock = new FakeClock();
        await using var a = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient());
        await using var b = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient());
        await ProgramAsync(a, "Força");
        var key = await Sync(a).CreateAccountAsync();
        await SyncAsync(a);
        await Sync(b).JoinAsync(key, SyncJoinMode.KeepAccount);
        await SettleAsync(a, b);

        // Chave que nenhuma conta usa.
        var wrong = await Assert.ThrowsAsync<DomainException>(() => Sync(b).JoinAsync(AccountKey.Generate(), SyncJoinMode.KeepAccount));
        Assert.Equal(SyncText.AlreadyOn, wrong.Message);
        await using (var c = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient()))
        {
            var none = await Assert.ThrowsAsync<DomainException>(() => Sync(c).JoinAsync(AccountKey.Generate(), SyncJoinMode.KeepAccount));
            Assert.Equal(SyncText.NoAccount, none.Message);
        }

        // Tirado da lista: o token de B deixa de valer, e B entra de novo com a chave (aparelho novo na lista).
        var other = (await Sync(a).GetAccountAsync()).Devices.Single(d => !d.Current);
        await Sync(a).RemoveDeviceAsync(other.Id);
        Assert.Single((await Sync(a).GetAccountAsync()).Devices);
        var newer = await ProgramAsync(a, "Depois da remoção");
        await SyncAsync(a);
        var back = await SyncAsync(b);
        Assert.True(back.Completed);
        Assert.Equal("Depois da remoção", await ProgramNameAsync(b, newer));
        var devices = (await Sync(a).GetAccountAsync()).Devices;
        Assert.Equal(2, devices.Count);
        Assert.DoesNotContain(devices, d => d.Id == other.Id);

        // A exclui a conta: B para e mantém os dados.
        await Sync(a).DeleteAccountAsync();
        Assert.Equal(SyncStatusKind.Off, (await Sync(a).GetStatusAsync()).Kind);
        var gone = await Sync(b).SyncNowAsync(GymTrack.Domain.Sync.SyncTrigger.Manual);
        Assert.NotNull(gone);
        Assert.True(gone.AccountGone);
        Assert.Equal(SyncStatusKind.AccountGone, (await Sync(b).GetStatusAsync()).Kind);
        Assert.Equal("Depois da remoção", await ProgramNameAsync(b, newer));
    }

    [SyncServerFact]
    public async Task Full_account_on_the_real_server_keeps_changes_on_the_device()
    {
        // Cota mínima: o primeiro envio não cabe inteiro (cada documento desta ficha tem algumas centenas de bytes).
        await using var server = new SyncTestServer(database.ApiConnectionString, new Dictionary<string, string?> { ["Sync:QuotaBytes"] = "500" });
        var clock = new FakeClock();
        await using var a = await TestApp.CreateAsync(clock: clock, syncServer: server.AppClient());
        await a.CreateProgramAsync("Força", activate: true, "Treino A", "agachamento-livre", "supino-reto-barra");

        await Sync(a).CreateAccountAsync();
        var result = await SyncAsync(a);
        Assert.True(result.QuotaFull);
        var status = await Sync(a).GetStatusAsync();
        Assert.NotNull(status.QuotaFullAt);
        Assert.True(status.Outgoing > 0);
        Assert.True((await Sync(a).GetAccountAsync()).BytesUsed <= 500);
        Assert.Contains(SyncText.QuotaFull, SyncText.RunSummary(result));
    }
}

/// <summary>
/// Cliente HTTP do app (Infrastructure/Sync/SyncApiClient.cs) com respostas fabricadas: o motor decide pelo tipo de falha,
/// nunca pela mensagem, então cada resposta do servidor (ou de um proxy no caminho) tem de cair no tipo certo.
/// </summary>
public sealed class SyncApiClientTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    private static (SyncApiClient Client, Handler Handler) Client(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new Handler(respond);
        return (new SyncApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://sync.gymtrack.test/") }), handler);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Error(HttpStatusCode status, string code) =>
        Json(status, $$"""{"error":"{{code}}","message":"x"}""");

    private static async Task<SyncApiException> FailAsync(HttpResponseMessage response)
    {
        var (client, _) = Client(_ => response);
        return await Assert.ThrowsAsync<SyncApiException>(() => client.GetAccountAsync("token"));
    }

    [Fact]
    public async Task Credentials_and_token_problems_are_told_apart()
    {
        var gone = await FailAsync(Error(HttpStatusCode.Unauthorized, SyncApiErrors.InvalidCredentials));
        Assert.Equal(SyncApiFailure.InvalidCredentials, gone.Failure);
        Assert.Equal(SyncApiErrors.InvalidCredentials, gone.Code);

        Assert.Equal(SyncApiFailure.Unauthorized, (await FailAsync(Error(HttpStatusCode.Unauthorized, SyncApiErrors.Unauthorized))).Failure);
        // 401 sem o JSON do contrato (um proxy no caminho): só o token, nunca "a conta não existe".
        Assert.Equal(SyncApiFailure.Unauthorized, (await FailAsync(new HttpResponseMessage(HttpStatusCode.Unauthorized))).Failure);
        Assert.Equal(SyncApiFailure.AccountExists, (await FailAsync(Error(HttpStatusCode.Conflict, SyncApiErrors.AccountExists))).Failure);
    }

    [Fact]
    public async Task Server_errors_limits_and_refusals()
    {
        var down = await FailAsync(new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>erro</html>") });
        Assert.Equal(SyncApiFailure.ServerError, down.Failure);
        Assert.Equal("502", down.Code);

        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
        var wait = await FailAsync(limited);
        Assert.Equal(SyncApiFailure.RateLimited, wait.Failure);
        Assert.Equal(TimeSpan.FromSeconds(120), wait.RetryAfter);

        var dated = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        dated.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(10));
        var later = await FailAsync(dated);
        Assert.Equal(SyncApiFailure.ServerError, later.Failure);
        Assert.InRange(later.RetryAfter!.Value, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(10));

        var refused = await FailAsync(Error(HttpStatusCode.BadRequest, SyncApiErrors.InvalidRequest));
        Assert.Equal(SyncApiFailure.Refused, refused.Failure);
        Assert.Equal(SyncApiErrors.InvalidRequest, refused.Code);
        Assert.Equal(SyncApiFailure.Refused, (await FailAsync(Json(HttpStatusCode.OK, "não é json"))).Failure);
        Assert.Equal(SyncApiFailure.Refused, (await FailAsync(Json(HttpStatusCode.OK, "null"))).Failure);
    }

    [Fact]
    public async Task A_success_page_from_the_hosting_is_never_taken_as_an_answer()
    {
        // Página da hospedagem com 200 (como a de espera enquanto o servidor acorda): indisponível, tenta de novo.
        static HttpResponseMessage Page() =>
            new(HttpStatusCode.OK) { Content = new StringContent("<html>acordando…</html>", Encoding.UTF8, "text/html") };
        var page = await FailAsync(Page());
        Assert.Equal(SyncApiFailure.ServerError, page.Failure);
        Assert.Equal(SyncProblem.ServerUnavailable, SyncEngine.ProblemOf(page.Failure));

        // Nas rotas que respondem 204, outro sucesso não conta como feito: a exclusão pode não ter chegado ao servidor.
        var (client, _) = Client(_ => Page());
        var credentials = new SyncCredentialsRequest(new string('a', SyncApi.AccountIdLength), new string('A', SyncApi.SecretLength));
        Assert.Equal(SyncApiFailure.ServerError,
            (await Assert.ThrowsAsync<SyncApiException>(() => client.DeleteAccountAsync(credentials))).Failure);
        Assert.Equal(SyncApiFailure.ServerError,
            (await Assert.ThrowsAsync<SyncApiException>(() => client.DisconnectDeviceAsync("t", Guid.NewGuid()))).Failure);

        // JSON no lugar do 204 veio de um servidor com outro contrato: recusado.
        var (other, _) = Client(_ => Json(HttpStatusCode.OK, "{}"));
        Assert.Equal(SyncApiFailure.Refused,
            (await Assert.ThrowsAsync<SyncApiException>(() => other.DisconnectDeviceAsync("t", Guid.NewGuid()))).Failure);
    }

    [Fact]
    public async Task Network_failures_and_cancellation()
    {
        var (offline, _) = Client(_ => throw new HttpRequestException("sem rede"));
        Assert.Equal(SyncApiFailure.Network, (await Assert.ThrowsAsync<SyncApiException>(() => offline.GetAccountAsync("t"))).Failure);

        var (timeout, _) = Client(_ => throw new TaskCanceledException("tempo esgotado"));
        Assert.Equal(SyncApiFailure.Network, (await Assert.ThrowsAsync<SyncApiException>(() => timeout.GetAccountAsync("t"))).Failure);

        // Cancelado por quem chamou (troca de perfil, desligar): não é falha de rede.
        var (client, _) = Client(_ => Json(HttpStatusCode.OK, "{}"));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAccountAsync("t", cancelled.Token));
    }

    [Fact]
    public async Task Requests_carry_only_the_token_and_the_documented_paths()
    {
        var (client, handler) = Client(request => request.RequestUri!.AbsolutePath switch
        {
            SyncApi.ChangesPath when request.Method == HttpMethod.Get =>
                Json(HttpStatusCode.OK, $$"""{"epoch":"{{Guid.Empty}}","documents":[],"cursor":7,"more":false}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent)
        });

        var page = await client.PullAsync("abc", 7, 50);
        Assert.Equal(7, page.Cursor);
        var device = Guid.NewGuid();
        await client.DisconnectDeviceAsync("abc", device);

        Assert.Equal("/v1/changes?since=7&limit=50", handler.Requests[0].RequestUri!.PathAndQuery);
        Assert.Equal($"/v1/devices/{device:D}", handler.Requests[1].RequestUri!.PathAndQuery);
        Assert.Equal(HttpMethod.Delete, handler.Requests[1].Method);
        foreach (var request in handler.Requests)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("abc", request.Headers.Authorization?.Parameter);
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
            Assert.False(request.Headers.Contains("Cookie"));
        }
    }

    [Fact]
    public async Task Without_a_server_the_client_refuses_to_run()
    {
        var client = new SyncApiClient(new SyncOptions());
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAccountAsync("t"));
    }
}
