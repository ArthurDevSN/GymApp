using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using GymTrack.Application.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GymTrack.Server.Tests;

/// <summary>
/// Banco PostgreSQL criado do zero para a execução e apagado no fim, com as tabelas criadas pelas migrações (como o
/// comando migrate faz) e um papel de API só com as permissões que o migrate dá. A conexão de administração vem de
/// GYMTRACK_TEST_PG (um papel com CREATEDB e CREATEROLE); sem ela, os testes do banco aparecem como ignorados.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Variable = "GYMTRACK_TEST_PG";

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly string _password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static string? AdminConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } value ? value : null;

    public string DatabaseName => "gymtrack_test_" + _suffix;

    public string ApiRole => "gymtrack_api_" + _suffix;

    /// <summary>Dono das tabelas (o papel das migrações).</summary>
    public string OwnerConnectionString { get; private set; } = "";

    /// <summary>Papel da API, com as permissões mínimas.</summary>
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
        OwnerConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = DatabaseName }.ConnectionString;
        await DatabaseSetup.MigrateAsync(OwnerConnectionString);
        await DatabaseSetup.GrantApiRoleAsync(OwnerConnectionString, ApiRole);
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

    /// <summary>Valor único lido pelo dono das tabelas (para conferir o banco por fora da API).</summary>
    public async Task<T> ScalarAsync<T>(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}

/// <summary>Teste que precisa do PostgreSQL: ignorado, com o motivo, quando GYMTRACK_TEST_PG não está definida.</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (PostgresFixture.AdminConnectionString is null)
            Skip = $"PostgreSQL de teste não configurado: defina {PostgresFixture.Variable} (veja docs/sincronizacao.md).";
    }
}

/// <summary>Teoria que precisa do PostgreSQL (veja <see cref="PostgresFactAttribute"/>).</summary>
public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (PostgresFixture.AdminConnectionString is null)
            Skip = $"PostgreSQL de teste não configurado: defina {PostgresFixture.Variable} (veja docs/sincronizacao.md).";
    }
}

/// <summary>Relógio controlado pelo teste.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private long _ticks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>Guarda tudo o que o servidor registraria com a configuração dele (appsettings.json).</summary>
internal sealed class LogCapture : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines;

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(LogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            owner._lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>
/// O servidor em memória (TestServer), em produção, com o banco de teste. Os pedidos do TestServer chegam sem IP e caem
/// todos no mesmo grupo dos limites por IP: por isso os limites daqui ficam altos, e cada teste de limite usa uma fábrica
/// com os valores dele.
/// </summary>
internal sealed class ServerFactory : WebApplicationFactory<Program>
{
    /// <summary>Endereço onde não há banco: para provar que uma rota não abre conexão.</summary>
    public const string NoDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1";

    private readonly Dictionary<string, string?> _settings;

    public ServerFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    {
        _settings = new Dictionary<string, string?>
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
            foreach (var (key, value) in settings) _settings[key] = value;
    }

    public ManualTime Time { get; } = new(new DateTimeOffset(2026, 12, 5, 15, 0, 0, TimeSpan.Zero));

    public LogCapture Logs { get; } = new();

    /// <summary>IP de origem dos próximos pedidos (o TestServer não tem um; nulo = sem IP).</summary>
    public string? ClientIp { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(_settings));
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<TimeProvider>(Time);
            s.AddSingleton<IStartupFilter>(new ClientIpFilter(this));
        });
        builder.ConfigureLogging(l => l.AddProvider(Logs));
    }

    /// <summary>Põe o IP de origem antes de todo o pipeline do servidor, como a conexão faria.</summary>
    private sealed class ClientIpFilter(ServerFactory factory) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, nextMiddleware) =>
            {
                if (factory.ClientIp is { } ip) http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
                return nextMiddleware(http);
            });
            next(app);
        };
    }

    public SyncTestClient Client(string baseAddress = "https://localhost") =>
        new(CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(baseAddress), AllowAutoRedirect = false }));

    /// <summary>Serviço da API num escopo próprio (para chamar a limpeza das contas inativas, por exemplo).</summary>
    public async Task<TResult> WithServiceAsync<TService, TResult>(Func<TService, Task<TResult>> action) where TService : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }
}

/// <summary>Cliente da API usado pelos testes, com as credenciais derivadas da chave como o app faz.</summary>
internal sealed class SyncTestClient(HttpClient http)
{
    public HttpClient Http => http;

    public static SyncKeys NewKeys() => SyncKeys.Derive(AccountKey.Generate());

    public Task<HttpResponseMessage> PostCredentialsAsync(string path, SyncKeys keys, byte[]? label = null) =>
        PostCredentialsAsync(path, new SyncCredentialsRequest(keys.AccountId, keys.AuthSecret, label));

    public Task<HttpResponseMessage> PostCredentialsAsync(string path, SyncCredentialsRequest request) =>
        http.PostAsJsonAsync(path, request, SyncApiJson.Default.SyncCredentialsRequest);

    public async Task<SyncSessionResponse> CreateAccountAsync(SyncKeys keys, byte[]? label = null)
    {
        var response = await PostCredentialsAsync(SyncApi.AccountPath, keys, label);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncSessionResponse))!;
    }

    public async Task<SyncSessionResponse> SignInAsync(SyncKeys keys, byte[]? label = null)
    {
        var response = await PostCredentialsAsync(SyncApi.SessionPath, keys, label);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncSessionResponse))!;
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http.SendAsync(request);
    }

    public async Task<SyncAccountInfo> AccountAsync(string token)
    {
        var response = await SendAsync(HttpMethod.Get, SyncApi.AccountPath, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncAccountInfo))!;
    }

    public Task<HttpResponseMessage> SendPushAsync(string token, IReadOnlyList<SyncPushItem> items) =>
        SendAsync(HttpMethod.Post, SyncApi.ChangesPath, token,
            JsonContent.Create(new SyncPushRequest(items), SyncApiJson.Default.SyncPushRequest));

    public async Task<SyncPushResponse> PushAsync(string token, params SyncPushItem[] items)
    {
        var response = await SendPushAsync(token, items);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncPushResponse))!;
    }

    public async Task<SyncPullResponse> PullAsync(string token, long since = 0, int? limit = null)
    {
        var path = $"{SyncApi.ChangesPath}?since={since}" + (limit is null ? "" : $"&limit={limit}");
        var response = await SendAsync(HttpMethod.Get, path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncPullResponse))!;
    }

    /// <summary>Confere o status e o código de erro do contrato.</summary>
    public static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var error = await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncApiError);
        Assert.Equal(code, error!.Error);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    /// <summary>Documento com conteúdo aleatório (o servidor não sabe distinguir de um envelope).</summary>
    public static SyncPushItem RandomItem(int size = 200, long baseVersion = 0, string? docId = null) =>
        new(docId ?? RandomDocId(), baseVersion, RandomNumberGenerator.GetBytes(size));

    public static string RandomDocId() => System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}
