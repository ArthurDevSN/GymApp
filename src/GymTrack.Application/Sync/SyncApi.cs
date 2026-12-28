using System.Buffers.Text;
using System.Text.Json.Serialization;

namespace GymTrack.Application.Sync;

/// <summary>
/// Contrato HTTP da sincronização entre o app e o servidor (docs/sincronizacao.md, seção "Servidor"). O mesmo código
/// descreve os dois lados: o servidor (src/GymTrack.Server) e o cliente do app (etapa S3). JSON em camelCase e bytes em
/// Base64. O servidor só recebe identificadores derivados da chave (<see cref="SyncKeys"/>) e envelopes cifrados
/// (<see cref="SyncEnvelope"/>): nunca a chave da conta, nomes de documentos ou conteúdo legível.
/// </summary>
public static class SyncApi
{
    /// <summary>POST cria a conta (com o primeiro aparelho); GET mostra o uso e os aparelhos.</summary>
    public const string AccountPath = "/v1/account";

    /// <summary>POST exclui a conta e tudo o que ela guarda (pede o segredo de acesso, não o token).</summary>
    public const string DeleteAccountPath = "/v1/account/delete";

    /// <summary>POST entra na conta com o segredo de acesso e devolve o token de um aparelho novo.</summary>
    public const string SessionPath = "/v1/session";

    /// <summary>DELETE /v1/devices/{id} desconecta um aparelho da conta.</summary>
    public const string DevicesPath = "/v1/devices";

    /// <summary>GET ?since=&amp;limit= baixa as mudanças depois do cursor; POST envia um lote.</summary>
    public const string ChangesPath = "/v1/changes";

    /// <summary>Página web de exclusão da conta (exigida pelo Google Play).</summary>
    public const string DeletePagePath = "/excluir-conta/";

    /// <summary>Cota por conta (decisão D22): soma dos envelopes guardados.</summary>
    public const long QuotaBytes = 25L * 1024 * 1024;

    public const int MaxPayloadBytes = SyncEnvelope.MaxPayloadBytes;

    /// <summary>Menor envelope possível: versão, nonce e etiqueta.</summary>
    public const int MinPayloadBytes = 1 + SyncEnvelope.NonceSize + SyncEnvelope.TagSize;

    public const int MaxPushItems = 200;
    public const int MaxPushPayloadBytes = 4 * 1024 * 1024;
    public const int MaxPullItems = 500;
    public const int MaxPullPayloadBytes = 4 * 1024 * 1024;

    /// <summary>Rótulo do aparelho: bytes que o app cifra antes de enviar (o servidor nunca vê o nome do aparelho).</summary>
    public const int MaxDeviceLabelBytes = 256;

    /// <summary>Aparelhos por conta. Ao entrar com o 21º, sai o usado há mais tempo (ele guarda a chave e entra de novo).</summary>
    public const int MaxDevices = 20;

    public const int AccountIdLength = 32;
    public const int DocIdLength = 22;

    /// <summary>Segredo de acesso e token: 32 bytes em Base64url sem preenchimento.</summary>
    public const int SecretLength = 43;

    /// <summary>Identificador da conta: 32 caracteres hexadecimais minúsculos (<see cref="SyncKeys.AccountId"/>).</summary>
    public static bool IsAccountId(string? text) =>
        text is { Length: AccountIdLength } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Identificador de documento: 16 bytes em Base64url (<see cref="SyncKeys.DocIdFor"/>).</summary>
    public static bool IsDocId(string? text) => text is { Length: DocIdLength } && TryDecode(text, 16) is not null;

    /// <summary>Os 32 bytes de um segredo de acesso ou token, ou nulo se o texto não for um.</summary>
    public static byte[]? DecodeSecret(string? text) => text is { Length: SecretLength } ? TryDecode(text, 32) : null;

    private static byte[]? TryDecode(string text, int length)
    {
        foreach (var c in text)
            if (c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')) return null;
        try
        {
            var bytes = Base64Url.DecodeFromChars(text);
            // Só a forma canônica: bits de sobra diferentes de zero dariam dois textos para os mesmos bytes.
            return bytes.Length == length && Base64Url.EncodeToString(bytes) == text ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>Resultado de cada documento de um envio.</summary>
public static class SyncPushStatus
{
    /// <summary>Guardado com a versão nova.</summary>
    public const string Stored = "stored";

    /// <summary>A versão no servidor não é a esperada: baixe as mudanças, junte e envie de novo.</summary>
    public const string Conflict = "conflict";

    /// <summary>A cota da conta acabou (envios que não aumentam o uso continuam aceitos).</summary>
    public const string QuotaExceeded = "quota";
}

/// <summary>Códigos de erro do servidor (o app mostra os textos dele; a mensagem do servidor é só para registro).</summary>
public static class SyncApiErrors
{
    public const string InvalidRequest = "invalid_request";
    public const string InvalidCredentials = "invalid_credentials";
    public const string AccountExists = "account_exists";
    public const string Unauthorized = "unauthorized";
    public const string NotFound = "not_found";
    public const string PayloadTooLarge = "payload_too_large";
    public const string RateLimited = "rate_limited";
    public const string HttpsRequired = "https_required";
    public const string ServerError = "server_error";
}

/// <param name="AccountId">Identificador derivado da chave (<see cref="SyncKeys.AccountId"/>).</param>
/// <param name="AuthSecret">Segredo de acesso (<see cref="SyncKeys.AuthSecret"/>); o servidor guarda só o hash.</param>
/// <param name="DeviceLabel">Nome do aparelho cifrado pelo app (opcional).</param>
public sealed record SyncCredentialsRequest(string AccountId, string AuthSecret, byte[]? DeviceLabel = null);

/// <param name="Token">Token do aparelho, enviado como "Authorization: Bearer".</param>
/// <param name="Epoch">Identidade desta conta no servidor: muda se a conta for excluída e criada de novo.</param>
public sealed record SyncSessionResponse(string Token, Guid DeviceId, Guid Epoch);

public sealed record SyncDeviceInfo(Guid Id, byte[]? Label, DateTime CreatedAt, DateTime LastSeenAt, bool Current);

public sealed record SyncAccountInfo(Guid Epoch, long BytesUsed, long QuotaBytes, int DocumentCount, DateTime CreatedAt,
    IReadOnlyList<SyncDeviceInfo> Devices);

/// <param name="BaseVersion">Versão do documento que o aparelho conhece (0 = documento novo).</param>
public sealed record SyncPushItem(string DocId, long BaseVersion, byte[] Payload);

public sealed record SyncPushRequest(IReadOnlyList<SyncPushItem> Items);

/// <param name="Version">Versão guardada (stored) ou a que está no servidor (conflict, quota).</param>
public sealed record SyncPushResult(string DocId, string Status, long Version);

public sealed record SyncPushResponse(Guid Epoch, IReadOnlyList<SyncPushResult> Results, long BytesUsed);

public sealed record SyncPulledDocument(string DocId, long Version, byte[] Payload);

/// <param name="Cursor">Próximo "since": a maior versão entregue (ou o mesmo cursor, se não houve nada).</param>
/// <param name="More">Há mais mudanças depois desta página.</param>
public sealed record SyncPullResponse(Guid Epoch, IReadOnlyList<SyncPulledDocument> Documents, long Cursor, bool More);

public sealed record SyncApiError(string Error, string Message);

/// <summary>Serialização do contrato (geração de código: sem reflexão, como o app exige no Release).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SyncCredentialsRequest))]
[JsonSerializable(typeof(SyncSessionResponse))]
[JsonSerializable(typeof(SyncAccountInfo))]
[JsonSerializable(typeof(SyncPushRequest))]
[JsonSerializable(typeof(SyncPushResponse))]
[JsonSerializable(typeof(SyncPullResponse))]
[JsonSerializable(typeof(SyncApiError))]
public sealed partial class SyncApiJson : JsonSerializerContext;
