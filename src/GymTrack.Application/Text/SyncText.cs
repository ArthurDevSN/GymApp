using GymTrack.Application.Sync;

namespace GymTrack.Application.Text;

/// <summary>Textos da sincronização (regras em docs/sincronizacao.md).</summary>
public static class SyncText
{
    public static string KeyError(AccountKeyError error) => error switch
    {
        AccountKeyError.Empty => "Digite a chave da conta.",
        AccountKeyError.Length => $"A chave da conta tem {AccountKey.CharCount} letras e números (os traços não contam).",
        AccountKeyError.InvalidCharacter => "A chave da conta usa só números e as letras de A a Z, exceto U.",
        AccountKeyError.Checksum => "A chave não confere. Veja se nenhuma letra ou número foi trocado.",
        _ => ""
    };

    public static string Issue(SyncIssue issue) => issue switch
    {
        SyncIssue.UnsupportedDocument => "Dado de uma versão mais nova do GymTrack: atualize o app neste aparelho.",
        SyncIssue.InvalidData => "Dado recebido inválido: não foi aplicado.",
        SyncIssue.UnknownLibraryItem => "Exercício ou alimento que a biblioteca deste aparelho ainda não tem: atualize o app.",
        SyncIssue.MissingReference => "Aguardando outro dado da conta: será aplicado na próxima sincronização.",
        SyncIssue.IdConflict => "Este dado já existe em outro perfil deste aparelho: não foi aplicado.",
        SyncIssue.DatabaseRefused => "O banco deste aparelho recusou o dado recebido.",
        _ => ""
    };
}
