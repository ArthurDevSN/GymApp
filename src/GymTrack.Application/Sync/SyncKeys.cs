using System.Security.Cryptography;
using System.Text;

namespace GymTrack.Application.Sync;

/// <summary>
/// Chaves derivadas da <see cref="AccountKey"/> com HKDF-SHA256 (RFC 5869), cada uma com um rótulo próprio:
/// <list type="bullet">
/// <item><see cref="AccountId"/>: identifica a conta no servidor (não revela a chave).</item>
/// <item><see cref="AuthSecret"/>: segredo de acesso enviado ao servidor, que guarda só o hash dele.</item>
/// <item>chave dos dados (AES-256-GCM) e chave dos identificadores dos documentos (HMAC-SHA256): nunca saem do aparelho.</item>
/// </list>
/// Quem tem só o identificador e o segredo de acesso (o servidor) não consegue ler nem forjar documentos.
/// </summary>
public sealed class SyncKeys
{
    private static readonly byte[] Salt = "GymTrack.Sync.v1"u8.ToArray();
    private const int DocIdBytes = 16;

    private readonly byte[] _authSecret;

    private SyncKeys(string accountId, byte[] authSecret, byte[] dataKey, byte[] docIdKey)
    {
        AccountId = accountId;
        _authSecret = authSecret;
        DataKey = dataKey;
        DocIdKey = docIdKey;
    }

    /// <summary>32 caracteres hexadecimais minúsculos.</summary>
    public string AccountId { get; }

    /// <summary>Segredo de acesso em Base64url (43 caracteres), para o login do aparelho no servidor.</summary>
    public string AuthSecret => Base64Url(_authSecret);

    internal byte[] DataKey { get; }

    internal byte[] DocIdKey { get; }

    public static SyncKeys Derive(AccountKey key)
    {
        var secret = key.Secret;
        var accountId = Derive(secret, "account-id", 16);
        return new SyncKeys(
            Convert.ToHexStringLower(accountId),
            Derive(secret, "auth", 32),
            Derive(secret, "data-key", 32),
            Derive(secret, "doc-id", 32));
    }

    /// <summary>
    /// Identificador do documento no servidor: HMAC do nome com a chave da conta (22 caracteres Base64url). O mesmo
    /// nome dá o mesmo identificador em todos os aparelhos da conta; sem a chave, não dá para saber o nome nem
    /// testar nomes prováveis (datas, tipos).
    /// </summary>
    public string DocIdFor(string name)
    {
        var mac = HMACSHA256.HashData(DocIdKey, Encoding.UTF8.GetBytes("doc\n" + name));
        return Base64Url(mac.AsSpan(0, DocIdBytes));
    }

    private static byte[] Derive(ReadOnlySpan<byte> secret, string label, int length)
    {
        var output = new byte[length];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, output, Salt, Encoding.ASCII.GetBytes(label));
        return output;
    }

    internal static string Base64Url(ReadOnlySpan<byte> bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);
}
