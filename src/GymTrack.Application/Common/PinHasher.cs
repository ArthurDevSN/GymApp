using System.Security.Cryptography;
using System.Text;

namespace GymTrack.Application.Common;

/// <summary>
/// PIN e código de recuperação guardados só como hash PBKDF2-SHA256 com sal (D1). O PIN protege as telas
/// do perfil, não o arquivo do banco: quem copia o banco lê os dados sem precisar do PIN.
/// </summary>
public static class PinHasher
{
    public const int MinPinLength = 4;
    public const int MaxPinLength = 8;
    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 120_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>Sem 0/O e 1/I/L, para não haver confusão ao copiar o código à mão.</summary>
    private const string RecoveryAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public static bool IsValidPin(string? pin) =>
        pin is { Length: >= MinPinLength and <= MaxPinLength } && pin.All(char.IsAsciiDigit);

    public static string Hash(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(secret, salt, Iterations);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string? secret, string? stored)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(stored)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out var iterations) || iterations < 1)
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            return CryptographicOperations.FixedTimeEquals(Derive(secret, salt, iterations), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Código de recuperação no formato XXXX-XXXX-XXXX (mostrado uma vez; só o hash fica guardado).</summary>
    public static string NewRecoveryCode()
    {
        var chars = new char[12];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
        var code = new string(chars);
        return $"{code[..4]}-{code[4..8]}-{code[8..]}";
    }

    /// <summary>Aceita o código com ou sem hífens, espaços e minúsculas.</summary>
    public static string NormalizeRecoveryCode(string? code) =>
        new((code ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static byte[] Derive(string secret, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
}
