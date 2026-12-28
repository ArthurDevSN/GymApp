using System.Security.Cryptography;
using GymTrack.Domain.Sync;

namespace GymTrack.Application.Sync;

/// <summary>
/// Documento como está neste aparelho: nome e dados canônicos (JSON compacto, sempre os mesmos bytes para os mesmos
/// valores). O hash dos dados detecta mudanças: se o hash difere do último sincronizado, o documento mudou.
/// </summary>
public sealed class SyncDocument
{
    public SyncDocument(SyncDocName name, byte[] data)
    {
        Name = name;
        Data = data;
        Hash = HashOf(data);
    }

    public SyncDocName Name { get; }

    public byte[] Data { get; }

    /// <summary>SHA-256 dos dados, em hexadecimal minúsculo.</summary>
    public string Hash { get; }

    public static string HashOf(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public override string ToString() => Name.ToString();
}

/// <summary>Documento recebido para aplicar neste aparelho: dados canônicos, ou nulos para exclusão.</summary>
public sealed record SyncIncoming(string Name, byte[]? Data)
{
    public bool Deleted => Data is null;
}

/// <summary>Por que um documento recebido não foi aplicado.</summary>
public enum SyncIssue
{
    /// <summary>Nome ou tipo de documento desconhecido (app mais antigo que o do outro aparelho).</summary>
    UnsupportedDocument = 1,
    /// <summary>Dados ilegíveis ou fora das faixas aceitas.</summary>
    InvalidData,
    /// <summary>Exercício ou alimento da biblioteca que este aparelho ainda não tem (atualize o app).</summary>
    UnknownLibraryItem,
    /// <summary>Referência a um documento que ainda não chegou (aplicado numa próxima vez).</summary>
    MissingReference,
    /// <summary>O id já pertence a outro perfil deste aparelho ou à biblioteca.</summary>
    IdConflict,
    /// <summary>O banco recusou a gravação.</summary>
    DatabaseRefused
}

public sealed record SyncApplyProblem(string Name, SyncIssue Issue, string? Detail = null);

/// <summary>Resultado de aplicar documentos recebidos.</summary>
public sealed class SyncApplyReport
{
    /// <summary>Aplicados (inclusive os que já estavam iguais).</summary>
    public List<string> Applied { get; } = [];

    /// <summary>Esperam outro documento ou uma atualização do app: tentar de novo depois.</summary>
    public List<SyncApplyProblem> Deferred { get; } = [];

    /// <summary>Recusados: não adianta tentar de novo com os mesmos dados.</summary>
    public List<SyncApplyProblem> Rejected { get; } = [];

    /// <summary>Exclusões que este aparelho não pôde fazer porque o item é usado aqui: o item foi arquivado e deve subir de novo.</summary>
    public List<string> KeptInUse { get; } = [];

    /// <summary>O perfil (nome, dados pessoais) mudou: atualizar o avatar e os lembretes.</summary>
    public bool ProfileChanged { get; set; }

    /// <summary>As preferências do perfil mudaram.</summary>
    public bool SettingsChanged { get; set; }

    public bool AnyChange => Applied.Count > 0 || KeptInUse.Count > 0;
}
