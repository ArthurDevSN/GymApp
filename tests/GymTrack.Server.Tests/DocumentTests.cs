using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GymTrack.Application.Sync;
using GymTrack.Domain.Sync;

namespace GymTrack.Server.Tests;

[Collection(PostgresCollection.Name)]
public sealed class DocumentTests(PostgresFixture db)
{
    private static readonly SyncClock Clock = new(1_765_000_000_000, 0, "0123456789abcdef");

    [PostgresFact]
    public async Task Encrypted_documents_come_back_exactly_as_sent_and_versions_follow_the_writes()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var key = AccountKey.Generate();
        var keys = SyncKeys.Derive(key);
        var session = await api.CreateAccountAsync(keys);

        // Envelopes de verdade (S1): o servidor recebe só o identificador e os bytes cifrados.
        var profile = SyncEnvelope.Seal(keys, new SyncEnvelopeContent("profile", Clock, Encoding.UTF8.GetBytes("""{"name":"Ana"}""")));
        var water = SyncEnvelope.Seal(keys, new SyncEnvelopeContent("water:0193e5a1-0000-7000-8000-000000000002", Clock,
            Encoding.UTF8.GetBytes("""{"amountMl":250}""")));
        var removed = SyncEnvelope.Seal(keys, new SyncEnvelopeContent("water:0193e5a1-0000-7000-8000-000000000003", Clock, null));
        var push = await api.PushAsync(session.Token,
            new SyncPushItem(profile.DocId, 0, profile.Payload),
            new SyncPushItem(water.DocId, 0, water.Payload),
            new SyncPushItem(removed.DocId, 0, removed.Payload));
        Assert.Equal(session.Epoch, push.Epoch);
        Assert.Equal([1L, 2L, 3L], push.Results.Select(r => r.Version));
        Assert.All(push.Results, r => Assert.Equal(SyncPushStatus.Stored, r.Status));
        Assert.Equal(profile.Payload.Length + water.Payload.Length + removed.Payload.Length, push.BytesUsed);

        var page = await api.PullAsync(session.Token);
        Assert.Equal(session.Epoch, page.Epoch);
        Assert.Equal(3, page.Cursor);
        Assert.False(page.More);
        Assert.Equal([profile.DocId, water.DocId, removed.DocId], page.Documents.Select(d => d.DocId));
        Assert.Equal(profile.Payload, page.Documents[0].Payload);
        var opened = SyncEnvelope.Open(keys, page.Documents[1].DocId, page.Documents[1].Payload);
        Assert.Equal("water:0193e5a1-0000-7000-8000-000000000002", opened.Name);
        Assert.True(SyncEnvelope.Open(keys, page.Documents[2].DocId, page.Documents[2].Payload).Deleted);

        // Nada de novo depois do cursor.
        var empty = await api.PullAsync(session.Token, page.Cursor);
        Assert.Empty(empty.Documents);
        Assert.Equal(3, empty.Cursor);
        Assert.False(empty.More);

        // Atualizar com a versão certa grava a versão 4; com a versão antiga, conflito com a atual (e nada muda).
        var edited = SyncEnvelope.Seal(keys, new SyncEnvelopeContent("profile", Clock with { Counter = 1 },
            Encoding.UTF8.GetBytes("""{"name":"Ana Paula"}""")));
        var update = await api.PushAsync(session.Token, new SyncPushItem(profile.DocId, 1, edited.Payload));
        Assert.Equal(new SyncPushResult(profile.DocId, SyncPushStatus.Stored, 4), update.Results.Single());
        var stale = await api.PushAsync(session.Token, new SyncPushItem(profile.DocId, 1, profile.Payload));
        Assert.Equal(new SyncPushResult(profile.DocId, SyncPushStatus.Conflict, 4), stale.Results.Single());
        var renew = await api.PushAsync(session.Token, new SyncPushItem(water.DocId, 0, water.Payload));
        Assert.Equal(new SyncPushResult(water.DocId, SyncPushStatus.Conflict, 2), renew.Results.Single());

        var changes = await api.PullAsync(session.Token, 3);
        var changed = Assert.Single(changes.Documents);
        Assert.Equal(4, changed.Version);
        Assert.Equal(edited.Payload, changed.Payload);
        Assert.Equal(4, changes.Cursor);

        var info = await api.AccountAsync(session.Token);
        Assert.Equal(3, info.DocumentCount);
        Assert.Equal(edited.Payload.Length + water.Payload.Length + removed.Payload.Length, info.BytesUsed);
        Assert.Equal(info.BytesUsed, await db.ScalarAsync<long>("SELECT sum(size) FROM documents WHERE account_id = $1", session.Epoch));
        Assert.Equal(info.BytesUsed, await db.ScalarAsync<long>("SELECT sum(length(payload)) FROM documents WHERE account_id = $1",
            session.Epoch));
    }

    [PostgresFact]
    public async Task Pages_are_cut_by_count_and_by_size()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var big = Enumerable.Range(0, 5).Select(_ => SyncTestClient.RandomItem(SyncApi.MaxPayloadBytes)).ToList();
        await api.PushAsync(session.Token, [.. big.Take(4)]); // 4 MB: o máximo de um envio
        await api.PushAsync(session.Token, big[4]);

        var first = await api.PullAsync(session.Token);
        Assert.Equal(4, first.Documents.Count); // 4 MB por página
        Assert.True(first.More);
        Assert.Equal(4, first.Cursor);
        var second = await api.PullAsync(session.Token, first.Cursor);
        Assert.Equal(big[4].DocId, Assert.Single(second.Documents).DocId);
        Assert.False(second.More);
        Assert.Equal(5, second.Cursor);

        var small = await api.PullAsync(session.Token, 0, 2);
        Assert.Equal(2, small.Documents.Count);
        Assert.True(small.More);
        Assert.Equal(2, small.Cursor);
        Assert.Equal(big.Select(b => b.DocId), first.Documents.Concat(second.Documents).Select(d => d.DocId));
    }

    [PostgresFact]
    public async Task Pull_parameters_are_checked()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        foreach (var query in new[] { "since=-1", "since=abc", "since=1.5", "since=+1", "limit=0", "limit=501", "limit=x", "since=1&since=2" })
            await SyncTestClient.AssertErrorAsync(await api.SendAsync(HttpMethod.Get, $"{SyncApi.ChangesPath}?{query}", session.Token),
                HttpStatusCode.BadRequest, SyncApiErrors.InvalidRequest);
        Assert.Empty((await api.PullAsync(session.Token, 0, SyncApi.MaxPullItems)).Documents);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, SyncApi.ChangesPath, session.Token)).StatusCode);
    }

    [PostgresFact]
    public async Task A_bad_batch_is_refused_whole()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var good = SyncTestClient.RandomItem();

        List<SyncPushItem>[] bad =
        [
            [good, good with { BaseVersion = 0 }],                                                   // documento repetido
            [good, good with { DocId = good.DocId[..21] }],                                         // identificador curto
            [good, good with { DocId = good.DocId[..21] + "+" }],                                   // fora do Base64url
            [good, SyncTestClient.RandomItem(baseVersion: -1)],                                     // versão negativa
            [good, SyncTestClient.RandomItem(SyncApi.MinPayloadBytes - 1)],                         // menor que um envelope
            [good, SyncTestClient.RandomItem(SyncApi.MaxPayloadBytes + 1)],                         // maior que 1 MB
            [.. Enumerable.Range(0, SyncApi.MaxPushItems + 1).Select(_ => SyncTestClient.RandomItem(SyncApi.MinPayloadBytes))]
        ];
        foreach (var items in bad)
            await SyncTestClient.AssertErrorAsync(await api.SendPushAsync(session.Token, items),
                HttpStatusCode.BadRequest, SyncApiErrors.InvalidRequest);

        // Mais de 4 MB somados (cabe no corpo, passa do limite do lote).
        var tooMuch = Enumerable.Range(0, 4).Select(_ => SyncTestClient.RandomItem(SyncApi.MaxPayloadBytes))
            .Append(SyncTestClient.RandomItem(SyncApi.MinPayloadBytes)).ToList();
        await SyncTestClient.AssertErrorAsync(await api.SendPushAsync(session.Token, tooMuch),
            HttpStatusCode.RequestEntityTooLarge, SyncApiErrors.PayloadTooLarge);
        // Corpo maior que o limite da rota (com Content-Length): recusado antes de ser lido.
        var huge = JsonSerializer.Serialize(new SyncPushRequest(
            [.. Enumerable.Range(0, 5).Select(_ => SyncTestClient.RandomItem(SyncApi.MaxPayloadBytes))]), SyncApiJson.Default.SyncPushRequest);
        Assert.True(huge.Length > SyncEndpoints.PushBodyBytes);
        await SyncTestClient.AssertErrorAsync(
            await api.SendAsync(HttpMethod.Post, SyncApi.ChangesPath, session.Token, new StringContent(huge, Encoding.UTF8, "application/json")),
            HttpStatusCode.RequestEntityTooLarge, SyncApiErrors.PayloadTooLarge);

        foreach (var body in new[] { "{}", """{"items":null}""", """{"items":[null]}""", """{"items":[{"docId":"x"}]}""", "{", """{"items":[{"docId":"AAAAAAAAAAAAAAAAAAAAAA","baseVersion":0,"payload":"não é base64"}]}""" })
            await SyncTestClient.AssertErrorAsync(
                await api.SendAsync(HttpMethod.Post, SyncApi.ChangesPath, session.Token, new StringContent(body, Encoding.UTF8, "application/json")),
                HttpStatusCode.BadRequest, SyncApiErrors.InvalidRequest);

        Assert.Empty((await api.PullAsync(session.Token)).Documents);
        Assert.Equal(0, (await api.AccountAsync(session.Token)).DocumentCount);
        Assert.Empty((await api.PushAsync(session.Token)).Results); // lote vazio: nada a fazer
    }

    [PostgresFact]
    public async Task Parallel_pushes_never_share_a_version_and_only_one_edit_of_a_version_wins()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var shared = SyncTestClient.RandomItem();
        await api.PushAsync(session.Token, shared);

        var pushes = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => api.PushAsync(session.Token,
            SyncTestClient.RandomItem(docId: shared.DocId, baseVersion: 1), SyncTestClient.RandomItem())));

        var sharedResults = pushes.Select(p => p.Results.Single(r => r.DocId == shared.DocId)).ToList();
        Assert.Single(sharedResults, r => r.Status == SyncPushStatus.Stored);
        Assert.Equal(11, sharedResults.Count(r => r.Status == SyncPushStatus.Conflict));
        Assert.All(pushes, p => Assert.Equal(SyncPushStatus.Stored, p.Results.Single(r => r.DocId != shared.DocId).Status));

        // 1 (o primeiro envio) + 1 edição + 12 novos = versões de 1 a 14, sem buraco nem repetição.
        var versions = pushes.SelectMany(p => p.Results).Where(r => r.Status == SyncPushStatus.Stored).Select(r => r.Version)
            .Append(1).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 14).Select(v => (long)v), versions);
        var page = await api.PullAsync(session.Token);
        Assert.Equal(13, page.Documents.Count);
        Assert.Equal(page.Documents.Select(d => d.Version).Order(), page.Documents.Select(d => d.Version));
        Assert.Equal(14, page.Cursor);
        Assert.Equal(13, (await api.AccountAsync(session.Token)).DocumentCount);
    }

    [PostgresFact]
    public async Task Quota_counts_the_stored_bytes_and_still_accepts_what_does_not_grow()
    {
        var settings = new Dictionary<string, string?> { ["Sync:QuotaBytes"] = "1000" };
        using var factory = new ServerFactory(db.ApiConnectionString, settings);
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var a = SyncTestClient.RandomItem(600);
        var b = SyncTestClient.RandomItem(600);

        Assert.Equal(SyncPushStatus.Stored, (await api.PushAsync(session.Token, a)).Results.Single().Status);
        var full = await api.PushAsync(session.Token, b);
        Assert.Equal(new SyncPushResult(b.DocId, SyncPushStatus.QuotaExceeded, 0), full.Results.Single());
        Assert.Equal(600, full.BytesUsed);

        // Diminuir um documento libera espaço para o outro.
        var batch = await api.PushAsync(session.Token, SyncTestClient.RandomItem(300, 1, a.DocId), b);
        Assert.All(batch.Results, r => Assert.Equal(SyncPushStatus.Stored, r.Status));
        Assert.Equal(900, batch.BytesUsed);
        Assert.Equal(SyncPushStatus.QuotaExceeded, (await api.PushAsync(session.Token, SyncTestClient.RandomItem(101))).Results.Single().Status);
        Assert.Equal(SyncPushStatus.Stored, (await api.PushAsync(session.Token, SyncTestClient.RandomItem(100))).Results.Single().Status);

        // Com a cota reduzida abaixo do uso, nada cresce, mas o que diminui (como uma exclusão) continua aceito.
        using var reduced = new ServerFactory(db.ApiConnectionString, new Dictionary<string, string?> { ["Sync:QuotaBytes"] = "500" });
        var api2 = reduced.Client();
        var grow = await api2.PushAsync(session.Token, SyncTestClient.RandomItem(301, 2, a.DocId));
        Assert.Equal(new SyncPushResult(a.DocId, SyncPushStatus.QuotaExceeded, 2), grow.Results.Single());
        var shrink = await api2.PushAsync(session.Token, SyncTestClient.RandomItem(SyncApi.MinPayloadBytes, 3, b.DocId));
        Assert.Equal(SyncPushStatus.Stored, shrink.Results.Single().Status);
        Assert.Equal(300 + SyncApi.MinPayloadBytes + 100, shrink.BytesUsed);
    }

    [PostgresFact]
    public async Task Document_limit_blocks_only_new_documents()
    {
        using var factory = new ServerFactory(db.ApiConnectionString, new Dictionary<string, string?> { ["Sync:MaxDocuments"] = "2" });
        var api = factory.Client();
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var a = SyncTestClient.RandomItem();
        var push = await api.PushAsync(session.Token, a, SyncTestClient.RandomItem(), SyncTestClient.RandomItem());
        Assert.Equal([SyncPushStatus.Stored, SyncPushStatus.Stored, SyncPushStatus.QuotaExceeded], push.Results.Select(r => r.Status));
        Assert.Equal(SyncPushStatus.Stored, (await api.PushAsync(session.Token, SyncTestClient.RandomItem(docId: a.DocId, baseVersion: 1)))
            .Results.Single().Status);
    }

    [PostgresFact]
    public async Task Accounts_never_see_each_other()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var one = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var two = await api.CreateAccountAsync(SyncTestClient.NewKeys());
        var item = SyncTestClient.RandomItem();
        await api.PushAsync(one.Token, item);

        // O mesmo identificador em outra conta é outro documento, com a contagem de versões dela.
        var other = SyncTestClient.RandomItem(docId: item.DocId);
        Assert.Equal(new SyncPushResult(item.DocId, SyncPushStatus.Stored, 1), (await api.PushAsync(two.Token, other)).Results.Single());
        Assert.Equal(item.Payload, Assert.Single((await api.PullAsync(one.Token)).Documents).Payload);
        Assert.Equal(other.Payload, Assert.Single((await api.PullAsync(two.Token)).Documents).Payload);

        // E um aparelho não desconecta aparelho de outra conta.
        await SyncTestClient.AssertErrorAsync(
            await api.SendAsync(HttpMethod.Delete, $"{SyncApi.DevicesPath}/{one.DeviceId}", two.Token),
            HttpStatusCode.NotFound, SyncApiErrors.NotFound);
        Assert.Single((await api.AccountAsync(one.Token)).Devices);
    }

    [PostgresFact]
    public async Task Kestrel_applies_the_body_limit_of_each_route_also_without_content_length()
    {
        // O servidor em memória dos outros testes não aplica o limite de corpo do Kestrel: este roda no Kestrel de verdade.
        using var factory = new ServerFactory(db.ApiConnectionString, new Dictionary<string, string?> { ["Sync:RequireHttps"] = "false" });
        factory.UseKestrel(0);
        factory.StartServer();
        var api = new SyncTestClient(factory.CreateClient());
        var session = await api.CreateAccountAsync(SyncTestClient.NewKeys());

        static byte[] Batch(int documents) => JsonSerializer.SerializeToUtf8Bytes(new SyncPushRequest(
            [.. Enumerable.Range(0, documents).Select(_ => SyncTestClient.RandomItem(SyncApi.MaxPayloadBytes))]), SyncApiJson.Default.SyncPushRequest);

        // Uns 4 MB em pedaços: acima do limite padrão (8 KB) e abaixo do da rota de envio (6 MB).
        var stored = await api.SendAsync(HttpMethod.Post, SyncApi.ChangesPath, session.Token, new ChunkedJson(Batch(3)));
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal(3, (await api.AccountAsync(session.Token)).DocumentCount);

        // Acima do limite, o servidor responde 413 e fecha a conexão antes do fim do corpo.
        var server = api.Http.BaseAddress!;
        var (status, body) = await PostChunkedAsync(server, SyncApi.ChangesPath, session.Token, Batch(5));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.Contains("\"error\":\"payload_too_large\"", body);
        Assert.Equal(3, (await api.AccountAsync(session.Token)).DocumentCount);

        (status, body) = await PostChunkedAsync(server, SyncApi.SessionPath, null, Encoding.UTF8.GetBytes(new string(' ', 9 * 1024)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.Contains("\"error\":\"payload_too_large\"", body);
    }

    /// <summary>
    /// Envia o corpo em pedaços por um socket e lê a resposta ao mesmo tempo, como o curl. O HttpClient só lê a resposta
    /// depois de mandar o corpo inteiro e falha quando o servidor fecha a conexão antes, que é o que acontece acima do limite.
    /// </summary>
    private static async Task<(HttpStatusCode Status, string Body)> PostChunkedAsync(Uri server, string path, string? token, byte[] body)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(server.Host, server.Port);
        var stream = tcp.GetStream();
        var head = new StringBuilder($"POST {path} HTTP/1.1\r\nHost: {server.Authority}\r\n")
            .Append("Content-Type: application/json\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n");
        if (token is not null) head.Append($"Authorization: Bearer {token}\r\n");
        head.Append("\r\n");
        var sending = Task.Run(async () =>
        {
            try
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
                for (var offset = 0; offset < body.Length; offset += 16 * 1024)
                {
                    var size = Math.Min(16 * 1024, body.Length - offset);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"{size:x}\r\n"));
                    await stream.WriteAsync(body.AsMemory(offset, size));
                    await stream.WriteAsync("\r\n"u8.ToArray());
                }
                await stream.WriteAsync("0\r\n\r\n"u8.ToArray());
            }
            catch (IOException)
            {
                // o servidor fechou a conexão antes do fim do corpo
            }
        });
        var received = new MemoryStream();
        var buffer = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0) received.Write(buffer, 0, read);
        }
        catch (IOException) when (received.Length > 0)
        {
            // conexão desfeita depois da resposta
        }
        await sending;
        var text = Encoding.UTF8.GetString(received.ToArray());
        var headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        Assert.True(headerEnd > 0, "Resposta sem cabeçalhos: " + text);
        return ((HttpStatusCode)int.Parse(text.Split(' ', 3)[1]), text[(headerEnd + 4)..]);
    }

    /// <summary>JSON sem Content-Length (Transfer-Encoding: chunked).</summary>
    private sealed class ChunkedJson : HttpContent
    {
        private readonly byte[] _bytes;

        public ChunkedJson(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [PostgresFact]
    public async Task Requests_for_a_deleted_account_get_401()
    {
        using var factory = new ServerFactory(db.ApiConnectionString);
        var api = factory.Client();
        var keys = SyncTestClient.NewKeys();
        var session = await api.CreateAccountAsync(keys);
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostCredentialsAsync(SyncApi.DeleteAccountPath, keys)).StatusCode);
        foreach (var response in new[]
                 {
                     await api.SendPushAsync(session.Token, [SyncTestClient.RandomItem()]),
                     await api.SendAsync(HttpMethod.Get, SyncApi.ChangesPath, session.Token),
                     await api.SendAsync(HttpMethod.Get, SyncApi.AccountPath, session.Token)
                 })
            await SyncTestClient.AssertErrorAsync(response, HttpStatusCode.Unauthorized, SyncApiErrors.Unauthorized);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM documents WHERE account_id = $1", session.Epoch));
    }
}
