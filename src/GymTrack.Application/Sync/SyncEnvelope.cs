using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GymTrack.Domain.Sync;

namespace GymTrack.Application.Sync;

/// <summary>Documento dentro do envelope: nome, carimbo e dados canônicos (nulos = exclusão).</summary>
public sealed record SyncEnvelopeContent(string Name, SyncClock Clock, byte[]? Data)
{
    public bool Deleted => Data is null;
}

/// <summary>Envelope pronto para o servidor: identificador do documento e conteúdo cifrado.</summary>
public sealed record SyncSealedDocument(string DocId, byte[] Payload);

/// <summary>Envelope recusado: corrompido, de outra conta, de formato desconhecido ou grande demais.</summary>
public sealed class SyncEnvelopeException(string message) : Exception(message);

/// <summary>
/// Cifra de ponta a ponta de um documento (decisão D18, docs/sincronizacao.md): o conteúdo (nome, carimbo e dados)
/// é comprimido (Deflate) e cifrado com AES-256-GCM. O servidor recebe só bytes opacos.
/// Formato: versão (1 byte) · nonce aleatório (12) · conteúdo cifrado · etiqueta de autenticação (16).
/// Os dados autenticados ligam o envelope à conta, ao identificador do documento e à versão do formato: o servidor não
/// consegue trocar documentos de lugar nem de conta sem que a abertura falhe. Só a chave da conta abre o envelope.
/// </summary>
public static class SyncEnvelope
{
    public const byte FormatVersion = 1;
    private const byte ContentVersion = 1;
    public const int NonceSize = 12;
    /// <summary>16 bytes: o único tamanho de etiqueta aceito pelo AES-GCM em todas as plataformas (inclusive iOS).</summary>
    public const int TagSize = 16;
    /// <summary>Limite dos dados de um documento, sem compressão (um treino enorme fica bem abaixo disso).</summary>
    public const int MaxDataBytes = 4 * 1024 * 1024;
    /// <summary>Limite do envelope cifrado.</summary>
    public const int MaxPayloadBytes = 1024 * 1024;
    private const int MaxNameBytes = 1024;
    private static readonly byte[] AadLabel = "GymTrack.Sync.v1\n"u8.ToArray();

    /// <summary>AES-GCM disponível neste aparelho (sem ele, a sincronização fica indisponível).</summary>
    public static bool IsSupported => AesGcm.IsSupported;

    /// <summary>
    /// Envelope de um formato mais novo que este app: fica guardado sem abrir e é tentado de novo depois de atualizar o app
    /// (um envelope corrompido, ao contrário, nunca é aplicado).
    /// </summary>
    public static bool IsNewerFormat(ReadOnlySpan<byte> payload) => payload.Length > 0 && payload[0] > FormatVersion;

    public static SyncSealedDocument Seal(SyncKeys keys, SyncEnvelopeContent content)
    {
        var docId = keys.DocIdFor(content.Name);
        var compressed = Compress(Frame(content));
        if (1 + NonceSize + compressed.Length + TagSize > MaxPayloadBytes)
            throw new SyncEnvelopeException("Documento grande demais para sincronizar.");

        var payload = new byte[1 + NonceSize + compressed.Length + TagSize];
        payload[0] = FormatVersion;
        var nonce = payload.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(keys.DataKey, TagSize);
        aes.Encrypt(nonce, compressed, payload.AsSpan(1 + NonceSize, compressed.Length), payload.AsSpan(payload.Length - TagSize),
            AssociatedData(keys, docId, FormatVersion));
        return new SyncSealedDocument(docId, payload);
    }

    public static SyncEnvelopeContent Open(SyncKeys keys, string docId, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1 + NonceSize + TagSize || payload.Length > MaxPayloadBytes)
            throw new SyncEnvelopeException("Documento sincronizado com tamanho inválido.");
        if (payload[0] != FormatVersion)
            throw new SyncEnvelopeException("Documento sincronizado em formato desconhecido: atualize o GymTrack.");

        var cipher = payload.Slice(1 + NonceSize, payload.Length - 1 - NonceSize - TagSize);
        var compressed = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(keys.DataKey, TagSize);
            aes.Decrypt(payload.Slice(1, NonceSize), cipher, payload[^TagSize..], compressed, AssociatedData(keys, docId, payload[0]));
        }
        catch (CryptographicException)
        {
            // Etiqueta que não confere (AuthenticationTagMismatchException, ou o erro genérico em alguns sistemas).
            throw new SyncEnvelopeException("Documento sincronizado corrompido ou de outra conta.");
        }

        var content = Unframe(Decompress(compressed));
        if (!string.Equals(keys.DocIdFor(content.Name), docId, StringComparison.Ordinal))
            throw new SyncEnvelopeException("Documento sincronizado fora do lugar.");
        return content;
    }

    private static byte[] AssociatedData(SyncKeys keys, string docId, byte version)
    {
        var text = Encoding.ASCII.GetBytes($"{keys.AccountId}\n{docId}\n");
        var aad = new byte[AadLabel.Length + text.Length + 1];
        AadLabel.CopyTo(aad, 0);
        text.CopyTo(aad, AadLabel.Length);
        aad[^1] = version;
        return aad;
    }

    /// <summary>versão (1) · marcas (1: bit 0 = exclusão) · nome (2 + UTF-8) · carimbo (1 + ASCII) · dados.</summary>
    private static byte[] Frame(SyncEnvelopeContent content)
    {
        var name = Encoding.UTF8.GetBytes(content.Name);
        if (name.Length is 0 or > MaxNameBytes) throw new SyncEnvelopeException("Nome de documento inválido.");
        var clock = Encoding.ASCII.GetBytes(content.Clock.ToString());
        var data = content.Data ?? [];
        if (data.Length > MaxDataBytes) throw new SyncEnvelopeException("Documento grande demais para sincronizar.");

        var frame = new byte[2 + 2 + name.Length + 1 + clock.Length + data.Length];
        var span = frame.AsSpan();
        span[0] = ContentVersion;
        span[1] = content.Deleted ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16BigEndian(span[2..], (ushort)name.Length);
        name.CopyTo(span[4..]);
        var at = 4 + name.Length;
        span[at] = (byte)clock.Length;
        clock.CopyTo(span[(at + 1)..]);
        data.CopyTo(span[(at + 1 + clock.Length)..]);
        return frame;
    }

    private static SyncEnvelopeContent Unframe(byte[] frame)
    {
        static SyncEnvelopeException Invalid() => new("Documento sincronizado inválido.");
        var span = frame.AsSpan();
        if (span.Length < 5 || span[0] != ContentVersion || span[1] > 1) throw Invalid();
        var deleted = span[1] == 1;
        var nameLength = BinaryPrimitives.ReadUInt16BigEndian(span[2..]);
        if (nameLength is 0 or > MaxNameBytes || span.Length < 4 + nameLength + 1) throw Invalid();
        var name = Encoding.UTF8.GetString(span.Slice(4, nameLength));
        var at = 4 + nameLength;
        var clockLength = span[at];
        if (span.Length < at + 1 + clockLength) throw Invalid();
        if (!SyncClock.TryParse(Encoding.ASCII.GetString(span.Slice(at + 1, clockLength)), out var clock)) throw Invalid();
        var data = span[(at + 1 + clockLength)..];
        if (deleted && data.Length > 0) throw Invalid();
        if (!deleted && data.Length == 0) throw Invalid();
        return new SyncEnvelopeContent(name, clock, deleted ? null : data.ToArray());
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(data);
        return output.ToArray();
    }

    /// <summary>Descomprime com limite: um envelope pequeno não pode virar gigabytes na memória.</summary>
    private static byte[] Decompress(byte[] compressed)
    {
        const int limit = MaxDataBytes + MaxNameBytes + 64;
        try
        {
            using var input = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                if (output.Length + read > limit) throw new SyncEnvelopeException("Documento grande demais para sincronizar.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            throw new SyncEnvelopeException("Documento sincronizado inválido.");
        }
    }
}
