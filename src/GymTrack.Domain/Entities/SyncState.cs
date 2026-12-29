using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Vínculo de um perfil deste aparelho com uma conta de sincronização (docs/sincronizacao.md, seção 12). É estado do
/// aparelho: fica fora do backup (exceção documentada à invariante 7) e sai com o perfil. A chave da conta e o token
/// ficam no armazenamento seguro do sistema, nunca aqui.
/// </summary>
public sealed class SyncLink : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }

    /// <summary>Identificador público da conta (derivado da chave). Sozinho não dá acesso a nada.</summary>
    public string AccountId { get; set; } = "";

    public SyncLinkStatus Status { get; set; } = SyncLinkStatus.Active;

    /// <summary>Quem vale quando o mesmo documento existe nos dois lados, até a primeira leitura completa da conta.</summary>
    public SyncJoinMode Mode { get; set; } = SyncJoinMode.Merge;

    /// <summary>Identidade da conta no servidor: muda se ela for excluída e criada de novo com a mesma chave.</summary>
    public Guid Epoch { get; set; }

    /// <summary>Este aparelho na lista de aparelhos da conta.</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Identificador aleatório deste aparelho nos carimbos (<see cref="Sync.SyncClock.Node"/>).</summary>
    public string Node { get; set; } = "";

    /// <summary>Último carimbo gerado ou visto: o relógio nunca volta, mesmo que o do celular volte.</summary>
    public string? LastClock { get; set; }

    /// <summary>Até onde as mudanças da conta já foram lidas (versão do servidor).</summary>
    public long Cursor { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Última sincronização que terminou sem erro.</summary>
    public DateTime? LastSyncAt { get; set; }

    public DateTime? LastAttemptAt { get; set; }

    /// <summary>Falhas seguidas (a espera entre tentativas automáticas cresce com elas).</summary>
    public int FailureCount { get; set; }

    /// <summary>Antes disso, só o botão "Sincronizar agora" tenta de novo.</summary>
    public DateTime? RetryAt { get; set; }

    public SyncProblem LastProblem { get; set; }

    /// <summary>Uso da conta no servidor, na última resposta que o trouxe.</summary>
    public long? BytesUsed { get; set; }

    /// <summary>Quando o servidor recusou um documento pela cota (nulo depois de um envio sem recusa).</summary>
    public DateTime? QuotaFullAt { get; set; }
}

/// <summary>
/// Estado de um documento na última troca com a conta (um por nome). A detecção de mudanças compara o hash do conteúdo
/// atual com <see cref="Hash"/>: é a fonte da verdade, porque há exclusões em massa que não passam pelo SaveChanges.
/// </summary>
public sealed class SyncDocState : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }

    /// <summary>Nome do documento (<see cref="Sync.SyncDocName"/>, em texto).</summary>
    public string Name { get; set; } = "";

    /// <summary>Versão do documento no servidor que este aparelho conhece (0 = nenhuma).</summary>
    public long Version { get; set; }

    /// <summary>Carimbo dessa versão.</summary>
    public string? Clock { get; set; }

    /// <summary>Conteúdo combinado com a conta (hash SHA-256); nulo = o documento não existe (ou foi excluído).</summary>
    public string? Hash { get; set; }

    /// <summary>Carimbo da alteração deste aparelho que ainda não foi enviada (nulo = nada a enviar).</summary>
    public string? PendingClock { get; set; }

    /// <summary>Conteúdo dessa alteração; nulo com <see cref="PendingClock"/> preenchido = exclusão.</summary>
    public string? PendingHash { get; set; }
}

/// <summary>
/// Documento recebido da conta e ainda não aplicado: fica para depois (referência que ainda não chegou, biblioteca ou
/// versão do app mais antigas) ou foi recusado (tentado de novo quando a versão do app muda). Guarda o envelope como veio.
/// </summary>
public sealed class SyncPendingDocument : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }

    /// <summary>Identificador do documento no servidor.</summary>
    public string DocId { get; set; } = "";

    public long Version { get; set; }

    /// <summary>Envelope cifrado, como veio do servidor.</summary>
    public byte[] Payload { get; set; } = [];

    /// <summary>Nome do documento; nulo quando o envelope é de um formato mais novo e ainda não pôde ser aberto.</summary>
    public string? Name { get; set; }

    public string? Clock { get; set; }

    /// <summary>Hash do conteúdo recebido (nulo = exclusão, ou envelope ainda fechado).</summary>
    public string? RemoteHash { get; set; }

    /// <summary>Conteúdo local quando o documento ficou pendente: uma edição local depois disso vale mais que ele.</summary>
    public string? LocalHash { get; set; }

    /// <summary>Motivo (nome de <c>SyncIssue</c>).</summary>
    public string Issue { get; set; } = "";

    /// <summary>Recusado: só é tentado de novo quando a versão do app muda.</summary>
    public bool Rejected { get; set; }

    /// <summary>Versão do app na última tentativa.</summary>
    public string AppVersion { get; set; } = "";

    public DateTime ReceivedAt { get; set; }
}
