using System.Security.Cryptography;
using System.Text;
using GymTrack.Application.Abstractions;

namespace GymTrack.Application.Sync;

/// <summary>
/// Configuração da sincronização, dada pelo app. Sem endereço do servidor (definido no build do app), a sincronização
/// não existe nesta versão: a opção some das Configurações e o Android não recebe a permissão de internet.
/// </summary>
public sealed class SyncOptions
{
    /// <summary>Endereço do servidor (HTTPS, na raiz), ou nulo.</summary>
    public Uri? ServerUri { get; init; }

    /// <summary>Versão do app: documentos recusados são tentados de novo quando ela muda.</summary>
    public string AppVersion { get; init; } = "";

    /// <summary>Nome do aparelho na lista de aparelhos da conta (fabricante e modelo). Sai cifrado.</summary>
    public string DeviceLabel { get; init; } = "";

    public bool IsConfigured => ServerUri is not null;

    /// <summary>Página web de exclusão da conta (exigida pelo Google Play).</summary>
    public Uri? DeletePageUri => ServerUri is { } server ? new Uri(server, SyncApi.DeletePagePath) : null;

    /// <summary>
    /// Endereço do servidor como o build o informa: só HTTPS, absoluto, na raiz, sem usuário, consulta ou fragmento.
    /// Qualquer outra coisa (inclusive vazio) deixa a sincronização indisponível.
    /// </summary>
    public static Uri? ParseServer(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0
            || uri.AbsolutePath != "/" || string.IsNullOrEmpty(uri.Host))
            return null;
        return uri;
    }
}

/// <summary>Por que um pedido ao servidor falhou (o motor decide o que fazer por isto, nunca pela mensagem).</summary>
public enum SyncApiFailure
{
    /// <summary>Sem conexão, falha de nome ou de TLS, conexão caída ou tempo esgotado.</summary>
    Network = 1,

    /// <summary>Erro do servidor (5xx).</summary>
    ServerError = 2,

    /// <summary>Pedidos demais (429).</summary>
    RateLimited = 3,

    /// <summary>Token inválido: o aparelho foi desconectado ou a conta foi excluída (401 unauthorized).</summary>
    Unauthorized = 4,

    /// <summary>Nenhuma conta usa essa chave (401 invalid_credentials).</summary>
    InvalidCredentials = 5,

    /// <summary>A conta já existe (409).</summary>
    AccountExists = 6,

    /// <summary>Pedido recusado ou resposta ilegível (outros 4xx): versão do app ou do servidor incompatível.</summary>
    Refused = 7
}

public sealed class SyncApiException(SyncApiFailure failure, string? code = null, TimeSpan? retryAfter = null, Exception? inner = null)
    : Exception($"Sincronização: {failure}{(code is null ? "" : $" ({code})")}.", inner)
{
    public SyncApiFailure Failure { get; } = failure;

    /// <summary>Código de erro do servidor (<see cref="SyncApiErrors"/>), quando veio.</summary>
    public string? Code { get; } = code;

    /// <summary>Espera pedida pelo servidor (<c>Retry-After</c>).</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>Chave da conta e token de um vínculo.</summary>
public sealed record SyncCredentials(AccountKey Key, string? Token);

/// <summary>
/// Guarda da chave da conta e do token de cada vínculo no armazenamento seguro do sistema: nunca no banco, no backup ou
/// em registros. Um índice lista os vínculos guardados e a instalação do app que os guardou. No iOS, o Keychain sobrevive
/// à remoção do app: as chaves de uma instalação anterior são apagadas na primeira leitura.
/// </summary>
public sealed class SyncSecrets(ISecureStore store, IAppInstallation installation)
{
    private const string IndexKey = "gymtrack.sync.index";
    private const string EntryPrefix = "gymtrack.sync.link.";
    private const string Format = "1";
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<SyncCredentials?> GetAsync(Guid linkId)
    {
        await _lock.WaitAsync();
        try
        {
            var index = await LoadIndexAsync();
            if (!index.Contains(linkId)) return null;
            return Parse(await store.GetAsync(EntryKey(linkId)));
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(Guid linkId, SyncCredentials credentials)
    {
        await _lock.WaitAsync();
        try
        {
            var index = await LoadIndexAsync();
            var value = string.Join('|', Format, Convert.ToBase64String(credentials.Key.ToSecret()), credentials.Token ?? "");
            await store.SetAsync(EntryKey(linkId), value);
            if (index.Add(linkId)) await SaveIndexAsync(index);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(Guid linkId)
    {
        await _lock.WaitAsync();
        try
        {
            var index = await LoadIndexAsync();
            await store.RemoveAsync(EntryKey(linkId));
            if (index.Remove(linkId)) await SaveIndexAsync(index);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Depois de restaurar um backup: nenhum perfil continua ligado, então nenhuma chave fica.</summary>
    public async Task RemoveAllAsync()
    {
        await _lock.WaitAsync();
        try
        {
            var index = await LoadIndexAsync();
            foreach (var id in index) await store.RemoveAsync(EntryKey(id));
            index.Clear();
            await SaveIndexAsync(index);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string EntryKey(Guid linkId) => EntryPrefix + linkId.ToString("N");

    private static SyncCredentials? Parse(string? value)
    {
        var parts = value?.Split('|');
        if (parts is not { Length: 3 } || parts[0] != Format) return null;
        try
        {
            var secret = Convert.FromBase64String(parts[1]);
            if (secret.Length != AccountKey.SecretLength) return null;
            return new SyncCredentials(AccountKey.FromSecret(secret), parts[2].Length == 0 ? null : parts[2]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Índice "formato|instalação|id,id…". De outra instalação: apaga as chaves dela e começa vazio.</summary>
    private async Task<HashSet<Guid>> LoadIndexAsync()
    {
        var parts = (await store.GetAsync(IndexKey))?.Split('|');
        var ids = new HashSet<Guid>();
        if (parts is { Length: 3 } && parts[0] == Format)
            foreach (var item in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (Guid.TryParseExact(item, "N", out var id)) ids.Add(id);
        if (parts is { Length: 3 } && parts[1] == installation.InstallationId) return ids;

        foreach (var id in ids) await store.RemoveAsync(EntryKey(id));
        ids.Clear();
        await SaveIndexAsync(ids);
        return ids;
    }

    private Task SaveIndexAsync(HashSet<Guid> ids) =>
        store.SetAsync(IndexKey, string.Join('|', Format, installation.InstallationId, string.Join(',', ids.Select(i => i.ToString("N")))));
}

/// <summary>
/// Nome do aparelho na lista de aparelhos da conta, cifrado com a chave dos dados (o servidor guarda bytes que não lê).
/// Os dados autenticados levam um rótulo próprio e a conta: um nome nunca abre como documento, nem em outra conta.
/// </summary>
public static class SyncDeviceLabel
{
    public const int MaxChars = 60;
    private const byte Version = 1;
    private const int MaxTextBytes = 200;

    public static byte[] Seal(SyncKeys keys, string label)
    {
        var text = Normalize(label);
        var plain = Encoding.UTF8.GetBytes(text);
        var output = new byte[1 + SyncEnvelope.NonceSize + plain.Length + SyncEnvelope.TagSize];
        output[0] = Version;
        var nonce = output.AsSpan(1, SyncEnvelope.NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(keys.DataKey, SyncEnvelope.TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(1 + SyncEnvelope.NonceSize, plain.Length),
            output.AsSpan(1 + SyncEnvelope.NonceSize + plain.Length), Aad(keys));
        return output;
    }

    /// <summary>O nome, ou nulo se o aparelho não mandou um ou se ele não abre com esta chave.</summary>
    public static string? Open(SyncKeys keys, byte[]? sealedLabel)
    {
        if (sealedLabel is null || sealedLabel.Length < 1 + SyncEnvelope.NonceSize + SyncEnvelope.TagSize || sealedLabel[0] != Version)
            return null;
        var cipherLength = sealedLabel.Length - 1 - SyncEnvelope.NonceSize - SyncEnvelope.TagSize;
        var plain = new byte[cipherLength];
        try
        {
            using var aes = new AesGcm(keys.DataKey, SyncEnvelope.TagSize);
            aes.Decrypt(sealedLabel.AsSpan(1, SyncEnvelope.NonceSize), sealedLabel.AsSpan(1 + SyncEnvelope.NonceSize, cipherLength),
                sealedLabel.AsSpan(sealedLabel.Length - SyncEnvelope.TagSize), plain, Aad(keys));
        }
        catch (CryptographicException)
        {
            return null;
        }
        var text = Encoding.UTF8.GetString(plain);
        return text.Length == 0 ? null : text;
    }

    /// <summary>Espaços juntados, até 60 caracteres e 200 bytes (o servidor aceita até 256 com a cifra).</summary>
    public static string Normalize(string? label)
    {
        var text = string.Join(' ', (label ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > MaxChars) text = Cut(text, MaxChars).TrimEnd();
        while (Encoding.UTF8.GetByteCount(text) > MaxTextBytes) text = Cut(text, text.Length - 1);
        return text;
    }

    /// <summary>Corta sem separar um par substituto (emoji e outros caracteres fora do plano básico).</summary>
    private static string Cut(string text, int length) =>
        length > 0 && char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];

    private static byte[] Aad(SyncKeys keys) => Encoding.ASCII.GetBytes("GymTrack.Sync.v1\ndevice-label\n" + keys.AccountId);
}
