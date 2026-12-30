using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GymTrack.Application.Sync;
using GymTrack.Domain.Sync;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace GymTrack.Server.Tests;

/// <summary>Contrato, HTTPS, cabeçalhos, página de exclusão e validação: nada disso usa o banco (o endereço dele nem existe).</summary>
public sealed class ServerTests : IDisposable
{
    private readonly ServerFactory _factory = new(ServerFactory.NoDatabase);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Health_answers_without_the_database_and_without_https()
    {
        foreach (var address in new[] { "http://localhost", "https://localhost" })
        {
            var response = await _factory.Client(address).Http.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("ok", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Plain_http_is_refused_everywhere_else()
    {
        var api = _factory.Client("http://localhost");
        foreach (var response in new[]
                 {
                     await api.PostCredentialsAsync(SyncApi.AccountPath, SyncTestClient.NewKeys()),
                     await api.SendAsync(HttpMethod.Get, SyncApi.ChangesPath, "token"),
                     await api.Http.GetAsync(SyncApi.DeletePagePath)
                 })
            await SyncTestClient.AssertErrorAsync(response, HttpStatusCode.Forbidden, SyncApiErrors.HttpsRequired);
    }

    [Fact]
    public async Task Responses_carry_the_security_headers()
    {
        var response = await _factory.Client("https://sync.example").Http.GetAsync(SyncApi.DeletePagePath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SyncServer.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.StartsWith("max-age=31536000", response.Headers.GetValues("Strict-Transport-Security").Single());
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin")); // sem CORS: outro site não usa a API
    }

    [Fact]
    public async Task Missing_or_unknown_tokens_get_401_without_touching_the_database()
    {
        var api = _factory.Client();
        foreach (var token in new[] { null, "", "abc", new string('A', 44) })
            await SyncTestClient.AssertErrorAsync(await api.SendAsync(HttpMethod.Get, SyncApi.ChangesPath, token),
                HttpStatusCode.Unauthorized, SyncApiErrors.Unauthorized);
        var basic = new HttpRequestMessage(HttpMethod.Get, SyncApi.AccountPath);
        basic.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", "dXNlcjpwYXNz");
        await SyncTestClient.AssertErrorAsync(await api.Http.SendAsync(basic), HttpStatusCode.Unauthorized, SyncApiErrors.Unauthorized);
    }

    [Fact]
    public async Task Bodies_over_the_route_limit_are_refused_before_reading()
    {
        var api = _factory.Client();
        var body = new StringContent(new string(' ', (int)SyncEndpoints.DefaultBodyBytes + 1), Encoding.UTF8, "application/json");
        await SyncTestClient.AssertErrorAsync(await api.Http.PostAsync(SyncApi.SessionPath, body),
            HttpStatusCode.RequestEntityTooLarge, SyncApiErrors.PayloadTooLarge);
    }

    [Fact]
    public async Task Unknown_addresses_get_404_json()
    {
        var api = _factory.Client();
        await SyncTestClient.AssertErrorAsync(await api.Http.GetAsync("/v1/nada"), HttpStatusCode.NotFound, SyncApiErrors.NotFound);
        await SyncTestClient.AssertErrorAsync(await api.Http.GetAsync("/"), HttpStatusCode.NotFound, SyncApiErrors.NotFound);
        await SyncTestClient.AssertErrorAsync(await api.Http.GetAsync("/robots.txt"), HttpStatusCode.NotFound, SyncApiErrors.NotFound);
        await SyncTestClient.AssertErrorAsync(await api.Http.GetAsync("/excluir-conta/nada.js"), HttpStatusCode.NotFound,
            SyncApiErrors.NotFound);
    }

    public static TheoryData<string, string> InvalidCredentialBodies()
    {
        var keys = SyncTestClient.NewKeys();
        var id = keys.AccountId;
        var secret = keys.AuthSecret;
        // O último caractere de 32 bytes em Base64url só leva 2 bits; com os outros 4 diferentes de zero, o texto não é canônico.
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var nonCanonical = secret[..^1] + alphabet[alphabet.IndexOf(secret[^1]) + 1];
        string Body(string accountId, string authSecret, string? label = null) =>
            $$"""{"accountId":"{{accountId}}","authSecret":"{{authSecret}}"{{(label is null ? "" : $",\"deviceLabel\":\"{label}\"")}}}""";
        return new TheoryData<string, string>
        {
            { "application/json", Body(id.ToUpperInvariant(), secret) },
            { "application/json", Body(id[..31], secret) },
            { "application/json", Body(id[..31] + "g", secret) },
            { "application/json", Body(id, secret + "=") },
            { "application/json", Body(id, secret[..42]) },
            { "application/json", Body(id, secret[..42] + "+") },
            { "application/json", Body(id, nonCanonical) },
            { "application/json", Body(id, secret, Convert.ToBase64String(new byte[SyncApi.MaxDeviceLabelBytes + 1])) },
            { "application/json", $$"""{"accountId":"{{id}}"}""" },
            { "application/json", "{\"accountId\":" },
            { "application/json", "null" },
            { "application/json", "[]" },
            { "text/plain", Body(id, secret) }
        };
    }

    [Theory]
    [MemberData(nameof(InvalidCredentialBodies))]
    public async Task Malformed_credentials_are_refused_without_touching_the_database(string contentType, string body)
    {
        var api = _factory.Client();
        foreach (var path in new[] { SyncApi.AccountPath, SyncApi.SessionPath, SyncApi.DeleteAccountPath })
            await SyncTestClient.AssertErrorAsync(await api.Http.PostAsync(path, new StringContent(body, Encoding.UTF8, contentType)),
                HttpStatusCode.BadRequest, SyncApiErrors.InvalidRequest);
    }

    [Fact]
    public async Task Deletion_page_is_served_in_portuguese_with_local_files_only()
    {
        var api = _factory.Client();
        var redirect = await api.Http.GetAsync("/excluir-conta");
        Assert.True(redirect.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect);
        Assert.EndsWith(SyncApi.DeletePagePath, redirect.Headers.Location!.OriginalString);

        var page = await api.Http.GetAsync(SyncApi.DeletePagePath);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"pt-BR\">", html);
        Assert.Contains("<script type=\"module\" src=\"app.mjs\"></script>", html);
        foreach (var file in new[] { "app.mjs", "keys.mjs", "style.css" })
        {
            var response = await api.Http.GetAsync(SyncApi.DeletePagePath + file);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(file.EndsWith(".css") ? "text/css" : "text/javascript", response.Content.Headers.ContentType?.MediaType);
        }

        // Nada externo: sem endereço de outro site nos arquivos da página.
        var root = Path.Combine(FindServerProject(), "wwwroot");
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("http:", text);
            Assert.DoesNotContain("https:", text);
            Assert.DoesNotContain("//cdn", text);
        }
    }

    [Fact]
    public void Page_derives_the_credentials_with_the_same_labels_as_the_app()
    {
        // O cálculo em si é conferido pelo teste em Node (web/keys.test.mjs), com os valores fixos de SyncTests.
        var keys = File.ReadAllText(Path.Combine(FindServerProject(), "wwwroot", "excluir-conta", "keys.mjs"));
        foreach (var expected in new[] { "'0123456789ABCDEFGHJKMNPQRSTVWXYZ'", "'GymTrack.AccountKey.v1'", "'GymTrack.Sync.v1'",
                     "'account-id', 16", "'auth', 32", "const KEY_CHARS = 28;", "const SECRET_BYTES = 16;" })
            Assert.Contains(expected, keys);
        Assert.Equal(28, AccountKey.CharCount);
        Assert.Equal(16, AccountKey.SecretLength);

        var app = File.ReadAllText(Path.Combine(FindServerProject(), "wwwroot", "excluir-conta", "app.mjs"));
        Assert.Contains("../v1/account/delete", app);
        Assert.Equal("/v1/account/delete", SyncApi.DeleteAccountPath);
        foreach (var error in new[] { AccountKeyError.Empty, AccountKeyError.Length, AccountKeyError.InvalidCharacter, AccountKeyError.Checksum })
            Assert.Contains(GymTrack.Application.Text.SyncText.KeyError(error), app);
    }

    [Fact]
    public void Contract_accepts_exactly_what_the_app_derives()
    {
        for (var i = 0; i < 50; i++)
        {
            var keys = SyncTestClient.NewKeys();
            Assert.True(SyncApi.IsAccountId(keys.AccountId));
            Assert.NotNull(SyncApi.DecodeSecret(keys.AuthSecret));
            var sealedDoc = SyncEnvelope.Seal(keys, new SyncEnvelopeContent("profile", new SyncClock(1, 0, "0123456789abcdef"), null));
            Assert.True(SyncApi.IsDocId(sealedDoc.DocId));
            Assert.InRange(sealedDoc.Payload.Length, SyncApi.MinPayloadBytes, SyncApi.MaxPayloadBytes);
        }
        Assert.Equal(29, SyncApi.MinPayloadBytes);
        Assert.Equal(SyncEnvelope.MaxPayloadBytes, SyncApi.MaxPayloadBytes);

        foreach (var bad in new[] { null, "", "031340C45D414B0B15B1D212FF7182CD", "031340c45d414b0b15b1d212ff7182c", "031340c45d414b0b15b1d212ff7182cdx", "g31340c45d414b0b15b1d212ff7182cd" })
            Assert.False(SyncApi.IsAccountId(bad));
        Assert.True(SyncApi.IsAccountId("031340c45d414b0b15b1d212ff7182cd"));
        foreach (var bad in new[] { null, "", "f9XDTeOp9zYirY-PxYPX-", "f9XDTeOp9zYirY-PxYPX-g=", "f9XDTeOp9zYirY+PxYPX-g", "f9XDTeOp9zYirY-PxYPX-h" })
            Assert.False(SyncApi.IsDocId(bad));
        Assert.True(SyncApi.IsDocId("f9XDTeOp9zYirY-PxYPX-g"));
        Assert.NotNull(SyncApi.DecodeSecret("EwJgwJcGeG87_X9mD2tR298tiZnySJm3h7_jZ4AjurE"));
        Assert.Null(SyncApi.DecodeSecret("EwJgwJcGeG87_X9mD2tR298tiZnySJm3h7_jZ4AjurF"));
    }

    [Fact]
    public void Wire_format_keeps_its_names()
    {
        // Os nomes do JSON são o contrato entre versões do app e do servidor: mudar um quebra quem já está instalado.
        var push = JsonSerializer.Serialize(new SyncPushRequest([new SyncPushItem("f9XDTeOp9zYirY-PxYPX-g", 7, [1, 2, 3])]),
            SyncApiJson.Default.SyncPushRequest);
        Assert.Equal("""{"items":[{"docId":"f9XDTeOp9zYirY-PxYPX-g","baseVersion":7,"payload":"AQID"}]}""", push);
        var credentials = JsonSerializer.Serialize(new SyncCredentialsRequest("a", "b"), SyncApiJson.Default.SyncCredentialsRequest);
        Assert.Equal("""{"accountId":"a","authSecret":"b"}""", credentials);
        var epoch = Guid.Parse("0193e5a1-0000-7000-8000-000000000001");
        var pull = JsonSerializer.Serialize(new SyncPullResponse(epoch, [new SyncPulledDocument("d", 3, [9])], 3, true),
            SyncApiJson.Default.SyncPullResponse);
        Assert.Equal("""{"epoch":"0193e5a1-0000-7000-8000-000000000001","documents":[{"docId":"d","version":3,"payload":"CQ=="}],"cursor":3,"more":true}""", pull);
        var result = JsonSerializer.Serialize(new SyncPushResponse(epoch, [new SyncPushResult("d", SyncPushStatus.Conflict, 4)], 10),
            SyncApiJson.Default.SyncPushResponse);
        Assert.Equal("""{"epoch":"0193e5a1-0000-7000-8000-000000000001","results":[{"docId":"d","status":"conflict","version":4}],"bytesUsed":10}""", result);
        var session = JsonSerializer.Serialize(new SyncSessionResponse("t", epoch, epoch), SyncApiJson.Default.SyncSessionResponse);
        Assert.Equal("""{"token":"t","deviceId":"0193e5a1-0000-7000-8000-000000000001","epoch":"0193e5a1-0000-7000-8000-000000000001"}""", session);
        var error = JsonSerializer.Serialize(new SyncApiError(SyncApiErrors.RateLimited, "m"), SyncApiJson.Default.SyncApiError);
        Assert.Equal("""{"error":"rate_limited","message":"m"}""", error);
        Assert.Equal(new[] { "invalid_request", "invalid_credentials", "account_exists", "unauthorized", "not_found",
                "payload_too_large", "rate_limited", "https_required", "server_error" },
            new[] { SyncApiErrors.InvalidRequest, SyncApiErrors.InvalidCredentials, SyncApiErrors.AccountExists, SyncApiErrors.Unauthorized,
                SyncApiErrors.NotFound, SyncApiErrors.PayloadTooLarge, SyncApiErrors.RateLimited, SyncApiErrors.HttpsRequired,
                SyncApiErrors.ServerError });
        Assert.Equal(new[] { "stored", "conflict", "quota" },
            new[] { SyncPushStatus.Stored, SyncPushStatus.Conflict, SyncPushStatus.QuotaExceeded });
    }

    [Fact]
    public void Ip_limits_group_ipv6_by_its_network()
    {
        Assert.Equal("203.0.113.7", ClientAddress.Key(IPAddress.Parse("203.0.113.7")));
        Assert.Equal("203.0.113.7", ClientAddress.Key(IPAddress.Parse("::ffff:203.0.113.7")));
        Assert.Equal(ClientAddress.Key(IPAddress.Parse("2001:db8:1:2:aaaa::1")), ClientAddress.Key(IPAddress.Parse("2001:db8:1:2:bbbb::2")));
        Assert.NotEqual(ClientAddress.Key(IPAddress.Parse("2001:db8:1:2::1")), ClientAddress.Key(IPAddress.Parse("2001:db8:1:3::1")));
        Assert.Equal("2001:db8:1:2::/64", ClientAddress.Key(IPAddress.Parse("2001:db8:1:2:aaaa::1")));
        Assert.Equal("-", ClientAddress.Key((IPAddress?)null));
    }

    [Fact]
    public async Task Behind_a_proxy_only_the_hop_added_by_the_proxy_counts()
    {
        using var factory = new ServerFactory(ServerFactory.NoDatabase, new Dictionary<string, string?>
        {
            ["Sync:BehindProxy"] = "true", ["Sync:NewAccountsPerIpPerDay"] = "1"
        }) { ClientIp = "10.0.0.5" };
        var api = factory.Client("http://localhost");

        // Sem X-Forwarded-Proto: https, o pedido chegou ao proxy sem HTTPS.
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, "198.51.100.77", null), HttpStatusCode.Forbidden, SyncApiErrors.HttpsRequired);

        // O IP é o último da lista (o que o proxy acrescentou); o que o cliente escreve antes dele não muda nada.
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, "203.0.113.9, 198.51.100.77")).StatusCode);
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, "203.0.113.10, 198.51.100.77"),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, "198.51.100.78")).StatusCode);
    }

    [Fact]
    public async Task Without_a_proxy_forwarded_headers_are_ignored()
    {
        using var factory = new ServerFactory(ServerFactory.NoDatabase, new Dictionary<string, string?>
        {
            ["Sync:NewAccountsPerIpPerDay"] = "1"
        }) { ClientIp = "198.51.100.5" };
        await SyncTestClient.AssertErrorAsync(await SendAsync(factory.Client("http://localhost"), "203.0.113.1"),
            HttpStatusCode.Forbidden, SyncApiErrors.HttpsRequired);
        var api = factory.Client();
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, "203.0.113.1")).StatusCode);
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, "203.0.113.2"), HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
    }

    /// <summary>X-Forwarded-For como chega no Render: o que o cliente escreveu, o IP dele, a Cloudflare e o proxy interno.</summary>
    private const string RenderForwardedFor = "203.0.113.9, 198.51.100.77, 172.71.0.1, 10.0.0.5";

    private static ServerFactory RenderLikeFactory() => new(ServerFactory.NoDatabase, new Dictionary<string, string?>
    {
        ["Sync:BehindProxy"] = "true", ["Sync:ClientIpHeader"] = "CF-Connecting-IP", ["Sync:NewAccountsPerIpPerDay"] = "1"
    }) { ClientIp = "127.0.0.1" };

    [Fact]
    public async Task Behind_the_render_edge_the_client_ip_header_counts_and_forwarded_for_is_ignored()
    {
        using var factory = RenderLikeFactory();
        var api = factory.Client("http://localhost");

        // O esquema continua vindo de X-Forwarded-Proto.
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, RenderForwardedFor, null, "198.51.100.77"),
            HttpStatusCode.Forbidden, SyncApiErrors.HttpsRequired);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, RenderForwardedFor, "https", "198.51.100.77")).StatusCode);
        // O mesmo IP no cabeçalho com outro X-Forwarded-For conta junto; outro IP no cabeçalho conta separado.
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, "198.51.100.200, 10.0.0.6", "https", "198.51.100.77"),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, RenderForwardedFor, "https", "198.51.100.78")).StatusCode);
        // No IPv6, a mesma rede /64 conta junto, como sem proxy.
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, RenderForwardedFor, "https", "2001:db8:1:2::1")).StatusCode);
        await SyncTestClient.AssertErrorAsync(await SendAsync(api, RenderForwardedFor, "https", " 2001:db8:1:2::abcd "),
            HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);

        Assert.DoesNotContain(factory.Logs.Lines, line => line.StartsWith("Warning") && line.Contains("CF-Connecting-IP"));
    }

    [Fact]
    public async Task Without_a_valid_client_ip_header_requests_share_the_connection_address_and_warn_once_an_hour()
    {
        using var factory = RenderLikeFactory();
        var api = factory.Client("http://localhost");
        int Warnings() => factory.Logs.Lines.Count(line => line.StartsWith("Warning") && line.Contains("CF-Connecting-IP"));

        // Sem um IP só no cabeçalho, todos contam como o endereço da conexão (o proxy): nunca escapam do limite.
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, "198.51.100.77, 10.0.0.5")).StatusCode);
        foreach (var value in new[] { "198.51.100.78, 198.51.100.79", "10.1", "167772161", "nome.exemplo", "" })
            await SyncTestClient.AssertErrorAsync(await SendAsync(api, "198.51.100.80, 10.0.0.5", "https", value),
                HttpStatusCode.TooManyRequests, SyncApiErrors.RateLimited);

        // A verificação da hospedagem (/health) chega sem o cabeçalho e não avisa.
        Assert.Equal(HttpStatusCode.OK, (await api.Http.GetAsync("/health")).StatusCode);

        Assert.Equal(1, Warnings());
        Assert.DoesNotContain(factory.Logs.Lines, line =>
            line.Contains("198.51.100") || line.Contains("10.0.0") || line.Contains("127.0.0.1") || line.Contains("nome.exemplo"));

        factory.Time.Advance(TimeSpan.FromMinutes(59));
        await SendAsync(api, RenderForwardedFor);
        Assert.Equal(1, Warnings());
        factory.Time.Advance(TimeSpan.FromMinutes(2));
        await SendAsync(api, RenderForwardedFor);
        Assert.Equal(2, Warnings());
    }

    [Theory]
    [InlineData("false", "CF-Connecting-IP")]
    [InlineData("true", "CF Connecting IP")]
    [InlineData("true", "CF-Connecting-IP:")]
    public void Client_ip_header_needs_a_proxy_and_a_header_name(string behindProxy, string header)
    {
        using var factory = new ServerFactory(ServerFactory.NoDatabase, new Dictionary<string, string?>
        {
            ["Sync:BehindProxy"] = behindProxy, ["Sync:ClientIpHeader"] = header
        });
        var error = Assert.ThrowsAny<Exception>(() => factory.Client());
        Assert.Contains("Sync:ClientIpHeader", error.ToString());
    }

    [Fact]
    public void Client_ip_header_accepts_one_complete_address_only()
    {
        foreach (var value in new[] { "198.51.100.7", " 198.51.100.7 ", "2001:db8::1", "::ffff:198.51.100.7" })
            Assert.True(ClientAddress.TryParseSingle(value, out _), value);
        foreach (var value in new[] { null, "", " ", "10.1", "167772161", "198.51.100.7, 10.0.0.5", "nome.exemplo", "unknown" })
            Assert.False(ClientAddress.TryParseSingle(value, out _), value ?? "(nulo)");
        Assert.True(ClientAddress.TryParseSingle("::ffff:198.51.100.7", out var mapped));
        Assert.Equal("198.51.100.7", ClientAddress.Key(mapped));
    }

    [Fact]
    public void Connections_skip_gss_encryption_unless_the_connection_requires_it()
    {
        var connection = new NpgsqlConnectionStringBuilder(
            DatabaseSetup.ForServer("Host=db.example;Username=api;Password=x;SSL Mode=VerifyFull"));
        Assert.Equal(GssEncryptionMode.Disable, connection.GssEncryptionMode);
        Assert.Equal(SslMode.VerifyFull, connection.SslMode);
        Assert.Equal(("db.example", "api", "x"), (connection.Host, connection.Username, connection.Password));
        Assert.Equal(GssEncryptionMode.Require,
            new NpgsqlConnectionStringBuilder(DatabaseSetup.ForServer("Host=x;GSS Encryption Mode=Require")).GssEncryptionMode);
        Assert.Contains("GSS Encryption Mode=Disable", SyncServer.ConnectionString(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Sync"] = "Host=x" }).Build()));
    }

    /// <summary>
    /// Pedido de conta nova (corpo inválido: conta no limite e não toca no banco) com os cabeçalhos de um proxy e, se dado,
    /// o CF-Connecting-IP que a Cloudflare põe na frente do Render.
    /// </summary>
    private static Task<HttpResponseMessage> SendAsync(SyncTestClient api, string forwardedFor, string? forwardedProto = "https",
        string? connectingIp = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, SyncApi.AccountPath)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (forwardedProto is not null) request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        if (connectingIp is not null) request.Headers.TryAddWithoutValidation("CF-Connecting-IP", connectingIp);
        return api.Http.SendAsync(request);
    }

    [Fact]
    public async Task Json_from_the_server_uses_the_contract_context()
    {
        var response = await _factory.Client().Http.GetAsync("/v1/nada");
        var error = await response.Content.ReadFromJsonAsync(SyncApiJson.Default.SyncApiError);
        Assert.Equal("Endereço desconhecido.", error!.Message);
    }

    private static string FindServerProject()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "GymTrack.Server"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("src/GymTrack.Server"), "src", "GymTrack.Server");
    }
}
