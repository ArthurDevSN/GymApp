using System.Collections.Concurrent;
using System.Security.Cryptography;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Sync;

namespace GymTrack.IntegrationTests;

/// <summary>Cofre do aparelho só dos testes (no app, o armazenamento seguro de cada sistema).</summary>
public sealed class FakeSecureStore : ISecureStore
{
    public ConcurrentDictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    public Task<string?> GetAsync(string key) => Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);

    public Task SetAsync(string key, string value)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key)
    {
        Values.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Servidor da sincronização em memória, com as mesmas regras do GymTrack.Server (versões em sequência por conta,
/// conflito pela versão esperada, cota que ainda aceita o que não aumenta o uso, limite de aparelhos, época = id da
/// conta). Vários aparelhos (TestApps) usam a mesma instância; o token diz qual aparelho chama. Não existe no app.
/// </summary>
public sealed class FakeSyncServer : ISyncApiClient
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);

    public long QuotaBytes { get; set; } = SyncApi.QuotaBytes;
    public int MaxDevices { get; set; } = SyncApi.MaxDevices;

    /// <summary>Itens por página na leitura (o servidor real também corta pelo tamanho).</summary>
    public int PageSize { get; set; } = SyncApi.MaxPullItems;

    /// <summary>Falha a devolver antes de atender a operação ("create", "signin", "delete", "account", "device", "pull", "push").</summary>
    public Func<string, SyncApiException?>? Fail { get; set; }

    public int Pulls { get; private set; }
    public int Pushes { get; private set; }
    public int SignIns { get; private set; }

    private sealed class Account
    {
        public Guid Id { get; init; }
        public required string PublicId { get; init; }
        public required byte[] SecretHash { get; init; }
        public long LastVersion { get; set; }
        public long BytesUsed { get; set; }
        public DateTime CreatedAt { get; init; }
        public Dictionary<string, Doc> Docs { get; } = new(StringComparer.Ordinal);
        public List<Device> Devices { get; } = [];
    }

    private sealed class Doc
    {
        public required string DocId { get; init; }
        public long Version { get; set; }
        public required byte[] Payload { get; set; }
    }

    private sealed class Device
    {
        public Guid Id { get; init; }
        public required string Token { get; init; }
        public byte[]? Label { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime LastSeenAt { get; set; }
    }

    // ---- ISyncApiClient ----

    public Task<SyncSessionResponse> CreateAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        Run("create", () =>
        {
            if (_accounts.ContainsKey(request.AccountId)) throw new SyncApiException(SyncApiFailure.AccountExists, SyncApiErrors.AccountExists);
            var account = new Account
            {
                Id = Guid.CreateVersion7(), PublicId = request.AccountId, SecretHash = Hash(request.AuthSecret), CreatedAt = DateTime.UtcNow
            };
            _accounts[request.AccountId] = account;
            return NewDevice(account, request.DeviceLabel);
        });

    public Task<SyncSessionResponse> SignInAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        Run("signin", () =>
        {
            SignIns++;
            var account = Find(request);
            var excess = account.Devices.Count - (MaxDevices - 1);
            if (excess > 0)
                foreach (var old in account.Devices.OrderBy(d => d.LastSeenAt).Take(excess).ToList()) account.Devices.Remove(old);
            return NewDevice(account, request.DeviceLabel);
        });

    public Task DeleteAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default) =>
        Run("delete", () => _accounts.Remove(Find(request).PublicId));

    public Task<SyncAccountInfo> GetAccountAsync(string token, CancellationToken ct = default) =>
        Run("account", () =>
        {
            var (account, device) = Authenticate(token);
            return new SyncAccountInfo(account.Id, account.BytesUsed, QuotaBytes, account.Docs.Count, account.CreatedAt,
                account.Devices.Select(d => new SyncDeviceInfo(d.Id, d.Label, d.CreatedAt, d.LastSeenAt, d == device)).ToList());
        });

    public Task DisconnectDeviceAsync(string token, Guid deviceId, CancellationToken ct = default) =>
        Run("device", () =>
        {
            var (account, _) = Authenticate(token);
            if (account.Devices.RemoveAll(d => d.Id == deviceId) == 0)
                throw new SyncApiException(SyncApiFailure.Refused, SyncApiErrors.NotFound);
            return true;
        });

    public Task<SyncPullResponse> PullAsync(string token, long since, int limit, CancellationToken ct = default) =>
        Run("pull", () =>
        {
            Pulls++;
            var (account, _) = Authenticate(token);
            var size = Math.Min(limit, PageSize);
            var after = account.Docs.Values.Where(d => d.Version > since).OrderBy(d => d.Version).ToList();
            var page = after.Take(size).ToList();
            var cursor = page.Count == 0 ? since : page[^1].Version;
            return new SyncPullResponse(account.Id,
                page.Select(d => new SyncPulledDocument(d.DocId, d.Version, d.Payload.ToArray())).ToList(), cursor, after.Count > size);
        });

    public Task<SyncPushResponse> PushAsync(string token, SyncPushRequest request, CancellationToken ct = default) =>
        Run("push", () =>
        {
            Pushes++;
            var (account, _) = Authenticate(token);
            if (request.Items.Count > SyncApi.MaxPushItems || request.Items.Sum(i => (long)i.Payload.Length) > SyncApi.MaxPushPayloadBytes
                || request.Items.Select(i => i.DocId).Distinct().Count() != request.Items.Count)
                throw new SyncApiException(SyncApiFailure.Refused, SyncApiErrors.InvalidRequest);
            var results = new List<SyncPushResult>();
            foreach (var item in request.Items)
            {
                account.Docs.TryGetValue(item.DocId, out var head);
                var current = head?.Version ?? 0;
                if (current != item.BaseVersion)
                {
                    results.Add(new SyncPushResult(item.DocId, SyncPushStatus.Conflict, current));
                    continue;
                }
                var oldSize = head?.Payload.Length ?? 0;
                if (item.Payload.Length > oldSize && account.BytesUsed - oldSize + item.Payload.Length > QuotaBytes)
                {
                    results.Add(new SyncPushResult(item.DocId, SyncPushStatus.QuotaExceeded, current));
                    continue;
                }
                var version = ++account.LastVersion;
                if (head is null) account.Docs[item.DocId] = new Doc { DocId = item.DocId, Version = version, Payload = item.Payload.ToArray() };
                else
                {
                    head.Version = version;
                    head.Payload = item.Payload.ToArray();
                }
                account.BytesUsed += item.Payload.Length - oldSize;
                results.Add(new SyncPushResult(item.DocId, SyncPushStatus.Stored, version));
            }
            return new SyncPushResponse(account.Id, results, account.BytesUsed);
        });

    // ---- Apoio dos testes ----

    public int AccountCount
    {
        get { lock (_lock) return _accounts.Count; }
    }

    /// <summary>Documentos guardados na conta (só envelopes cifrados, como no servidor real).</summary>
    public IReadOnlyList<(string DocId, long Version, byte[] Payload)> Documents(string accountId)
    {
        lock (_lock)
            return _accounts.TryGetValue(accountId, out var account)
                ? account.Docs.Values.OrderBy(d => d.Version).Select(d => (d.DocId, d.Version, d.Payload.ToArray())).ToList()
                : [];
    }

    public IReadOnlyList<byte[]?> DeviceLabels(string accountId)
    {
        lock (_lock) return _accounts.TryGetValue(accountId, out var account) ? account.Devices.Select(d => d.Label).ToList() : [];
    }

    public int DeviceCount(string accountId)
    {
        lock (_lock) return _accounts.TryGetValue(accountId, out var account) ? account.Devices.Count : 0;
    }

    /// <summary>Grava um envelope direto na conta (outro app, de outra versão), com a versão seguinte.</summary>
    public void Put(string accountId, string docId, byte[] payload)
    {
        lock (_lock)
        {
            var account = _accounts[accountId];
            var version = ++account.LastVersion;
            if (account.Docs.TryGetValue(docId, out var head))
            {
                account.BytesUsed += payload.Length - head.Payload.Length;
                head.Version = version;
                head.Payload = payload.ToArray();
            }
            else
            {
                account.Docs[docId] = new Doc { DocId = docId, Version = version, Payload = payload.ToArray() };
                account.BytesUsed += payload.Length;
            }
        }
    }

    /// <summary>Dá a versão seguinte a um documento sem mudar o conteúdo (ele passa para o fim da leitura).</summary>
    public void Touch(string accountId, string docId)
    {
        lock (_lock)
        {
            var account = _accounts[accountId];
            account.Docs[docId].Version = ++account.LastVersion;
        }
    }

    // ---- Interno ----

    private Task<T> Run<T>(string operation, Func<T> action)
    {
        if (Fail?.Invoke(operation) is { } failure) return Task.FromException<T>(failure);
        lock (_lock)
        {
            try
            {
                return Task.FromResult(action());
            }
            catch (SyncApiException ex)
            {
                return Task.FromException<T>(ex);
            }
        }
    }

    private Task Run(string operation, Func<bool> action) => Run<bool>(operation, action);

    private static byte[] Hash(string secret) => SHA256.HashData(Convert.FromBase64String(ToBase64(secret)));

    private static string ToBase64(string base64Url)
    {
        var text = base64Url.Replace('-', '+').Replace('_', '/');
        return text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
    }

    private Account Find(SyncCredentialsRequest request)
    {
        if (_accounts.TryGetValue(request.AccountId, out var account)
            && CryptographicOperations.FixedTimeEquals(account.SecretHash, Hash(request.AuthSecret)))
            return account;
        throw new SyncApiException(SyncApiFailure.InvalidCredentials, SyncApiErrors.InvalidCredentials);
    }

    private (Account Account, Device Device) Authenticate(string token)
    {
        foreach (var account in _accounts.Values)
            if (account.Devices.FirstOrDefault(d => d.Token == token) is { } device)
            {
                device.LastSeenAt = DateTime.UtcNow;
                return (account, device);
            }
        throw new SyncApiException(SyncApiFailure.Unauthorized, SyncApiErrors.Unauthorized);
    }

    private static SyncSessionResponse NewDevice(Account account, byte[]? label)
    {
        var device = new Device
        {
            Id = Guid.CreateVersion7(), Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Label = label?.ToArray(),
            CreatedAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow
        };
        account.Devices.Add(device);
        return new SyncSessionResponse(device.Token, device.Id, account.Id);
    }
}
