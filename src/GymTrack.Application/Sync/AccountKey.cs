using System.Security.Cryptography;
using System.Text;

namespace GymTrack.Application.Sync;

/// <summary>Por que um texto não é uma chave da conta válida.</summary>
public enum AccountKeyError
{
    None = 0,
    Empty,
    Length,
    InvalidCharacter,
    Checksum
}

/// <summary>
/// Chave da conta de sincronização (decisão D18): 128 bits aleatórios gerados no aparelho, sem e-mail nem senha.
/// Dela saem o identificador da conta, o segredo de acesso e a chave que cifra os dados (<see cref="SyncKeys"/>).
/// Mostrada à pessoa como 28 caracteres em grupos de 4 (Base32 de Crockford, sem I, L, O e U): os 26 primeiros
/// levam a chave e os 2 últimos, uma verificação que pega erros de digitação. Fica no armazenamento seguro do sistema,
/// nunca no banco, no backup ou em registros.
/// </summary>
public sealed class AccountKey : IEquatable<AccountKey>
{
    public const int SecretLength = 16;
    public const int CharCount = 28;
    public const int GroupSize = 4;
    private const int ChecksumBits = 12;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private static readonly byte[] ChecksumLabel = "GymTrack.AccountKey.v1"u8.ToArray();

    private readonly byte[] _secret;

    private AccountKey(byte[] secret) => _secret = secret;

    public static AccountKey Generate() => new(RandomNumberGenerator.GetBytes(SecretLength));

    /// <summary>Chave a partir dos bytes (testes e leitura do armazenamento seguro).</summary>
    public static AccountKey FromSecret(ReadOnlySpan<byte> secret)
    {
        if (secret.Length != SecretLength) throw new ArgumentException("A chave da conta tem 16 bytes.", nameof(secret));
        return new AccountKey(secret.ToArray());
    }

    internal ReadOnlySpan<byte> Secret => _secret;

    /// <summary>Os bytes da chave, para o armazenamento seguro do sistema.</summary>
    public byte[] ToSecret() => _secret.ToArray();

    /// <summary>"XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX".</summary>
    public override string ToString()
    {
        var chars = Encode(_secret, Checksum(_secret));
        var text = new StringBuilder(CharCount + CharCount / GroupSize);
        for (var i = 0; i < chars.Length; i++)
        {
            if (i > 0 && i % GroupSize == 0) text.Append('-');
            text.Append(chars[i]);
        }
        return text.ToString();
    }

    /// <summary>
    /// Lê a chave digitada: ignora espaços e traços, aceita minúsculas e troca O por 0 e I ou L por 1 (como o Base32 de
    /// Crockford), para que um erro comum de leitura não impeça a entrada.
    /// </summary>
    public static bool TryParse(string? text, out AccountKey? key, out AccountKeyError error)
    {
        key = null;
        var normalized = new StringBuilder(CharCount);
        foreach (var c in text ?? "")
        {
            if (char.IsWhiteSpace(c) || c is '-' or '–' or '—') continue;
            normalized.Append(char.ToUpperInvariant(c) switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var u => u
            });
        }
        if (normalized.Length == 0)
        {
            error = AccountKeyError.Empty;
            return false;
        }
        if (normalized.Length != CharCount)
        {
            error = AccountKeyError.Length;
            return false;
        }

        var values = new int[CharCount];
        for (var i = 0; i < CharCount; i++)
        {
            values[i] = Alphabet.IndexOf(normalized[i]);
            if (values[i] < 0)
            {
                error = AccountKeyError.InvalidCharacter;
                return false;
            }
        }

        var (secret, checksum) = Decode(values);
        if (checksum != Checksum(secret))
        {
            error = AccountKeyError.Checksum;
            return false;
        }
        key = new AccountKey(secret);
        error = AccountKeyError.None;
        return true;
    }

    private static int Checksum(ReadOnlySpan<byte> secret)
    {
        Span<byte> input = stackalloc byte[ChecksumLabel.Length + SecretLength];
        ChecksumLabel.CopyTo(input);
        secret.CopyTo(input[ChecksumLabel.Length..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return (hash[0] << 4) | (hash[1] >> 4);
    }

    /// <summary>128 bits da chave + 12 de verificação = 140 bits = 28 caracteres de 5 bits.</summary>
    private static char[] Encode(ReadOnlySpan<byte> secret, int checksum)
    {
        var chars = new char[CharCount];
        ulong buffer = 0;
        int bits = 0, next = 0;
        void Push(int value, int count)
        {
            buffer = (buffer << count) | (uint)value;
            bits += count;
            while (bits >= 5)
            {
                bits -= 5;
                chars[next++] = Alphabet[(int)((buffer >> bits) & 31)];
            }
        }
        foreach (var b in secret) Push(b, 8);
        Push(checksum, ChecksumBits);
        return chars;
    }

    private static (byte[] Secret, int Checksum) Decode(int[] values)
    {
        var secret = new byte[SecretLength];
        ulong buffer = 0;
        int bits = 0, next = 0;
        foreach (var value in values)
        {
            buffer = (buffer << 5) | (uint)value;
            bits += 5;
            if (next < SecretLength && bits >= 8)
            {
                bits -= 8;
                secret[next++] = (byte)(buffer >> bits);
            }
        }
        return (secret, (int)(buffer & ((1u << ChecksumBits) - 1)));
    }

    public bool Equals(AccountKey? other) =>
        other is not null && CryptographicOperations.FixedTimeEquals(_secret, other._secret);

    public override bool Equals(object? obj) => Equals(obj as AccountKey);

    public override int GetHashCode() => BitConverter.ToInt32(_secret, 0);
}
