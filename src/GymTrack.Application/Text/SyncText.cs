using GymTrack.Application.Sync;
using GymTrack.Domain.Enums;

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

    public const string NotAvailable = "A sincronização não está disponível nesta versão do app.";
    public const string NoProfile = "Entre em um perfil para usar a sincronização.";
    public const string SampleProfile = "O perfil de exemplo não sincroniza. Crie o seu perfil para ligar a sincronização.";
    public const string AlreadyOn = "A sincronização já está ligada neste perfil.";
    public const string NotOn = "A sincronização está desligada neste perfil.";
    public const string KeyInUse =
        "Esta chave já sincroniza outro perfil deste aparelho. Cada conta fica em um perfil só: use outra conta neste perfil.";
    public const string NoAccount = "Nenhuma conta usa essa chave. Confira a chave ou crie uma conta nova.";
    public const string AccountGone =
        "A conta foi excluída (em outro aparelho ou pela página de exclusão). A sincronização parou neste perfil; os dados deste aparelho continuam aqui.";
    public const string KeyMissingForDelete =
        "A chave da conta não está neste aparelho. Para excluir a conta, use a página de exclusão com a chave.";
    public const string RemoveThisDevice = "Para tirar este aparelho da conta, desligue a sincronização.";
    public const string UnnamedDevice = "Aparelho sem nome";

    /// <summary>Por que a última sincronização não terminou (o app tenta de novo sozinho, exceto quando diz o contrário).</summary>
    public static string Problem(SyncProblem problem) => problem switch
    {
        SyncProblem.Offline => "Sem conexão com o servidor da sincronização. O app tenta de novo mais tarde.",
        SyncProblem.ServerUnavailable => "O servidor da sincronização não respondeu. O app tenta de novo mais tarde.",
        SyncProblem.RateLimited => "Muitas sincronizações em pouco tempo. O app tenta de novo mais tarde.",
        SyncProblem.ServerRefused =>
            "O servidor recusou a sincronização. Atualize o app; se continuar, desligue a sincronização e entre de novo com a chave.",
        SyncProblem.KeyMissing =>
            "A chave da conta não está mais neste aparelho. Desligue a sincronização e entre de novo com a chave.",
        SyncProblem.Unsupported => "Este aparelho não tem a cifra usada pela sincronização.",
        SyncProblem.LocalError => "Algo deu errado ao gravar a sincronização neste aparelho. O app tenta de novo mais tarde.",
        _ => ""
    };

    /// <summary>Falha numa operação pedida pela pessoa (criar, entrar, ver aparelhos, excluir a conta).</summary>
    public static string Failure(SyncApiException failure) => failure.Failure switch
    {
        SyncApiFailure.Network => "Sem conexão com o servidor. Confira a internet e tente de novo.",
        SyncApiFailure.ServerError => "O servidor da sincronização não respondeu. Tente de novo em alguns minutos.",
        SyncApiFailure.RateLimited => failure.RetryAfter is { } wait && wait >= TimeSpan.FromHours(1)
            ? "Muitas tentativas. Tente de novo amanhã."
            : "Muitas tentativas. Tente de novo mais tarde.",
        SyncApiFailure.InvalidCredentials => NoAccount,
        SyncApiFailure.AccountExists => "Não foi possível criar a conta agora. Tente de novo.",
        SyncApiFailure.Unauthorized => "A sessão deste aparelho na conta terminou. Tente de novo.",
        _ => "O servidor recusou o pedido. Atualize o app e tente de novo."
    };

    // ---------- Tela da sincronização ----------

    public const string Title = "Sincronização entre aparelhos";

    public const string Intro =
        "Use este perfil em mais de um celular. Os dados são cifrados neste aparelho antes de sair, com uma chave que só você " +
        "tem: o servidor guarda apenas dados que não consegue ler. Não há e-mail, senha nem login, e nada é enviado enquanto a " +
        "sincronização estiver desligada.";

    public const string WhatSyncs =
        "Vão para a conta: o perfil (nome, nascimento, sexo, altura, objetivo e experiência), as preferências de treino e as " +
        "metas, exercícios e alimentos personalizados, programas, fichas e ciclos, treinos concluídos, peso, composição, medidas " +
        "e atividade digitados ou importados de arquivo, alimentação e água.";

    public const string WhatStays =
        "Ficam só neste aparelho: PIN, foto do perfil, fotos de evolução e imagens, dados da plataforma de saúde, lembretes, " +
        "tema, som, vibração e notificações, e o treino em andamento (vai quando termina). Os recordes são recalculados em cada " +
        "aparelho. O perfil de exemplo não sincroniza.";

    public const string Triggers =
        "O app sincroniza ao abrir (no máximo a cada 30 minutos), ao terminar um treino e no botão abaixo. Nada roda com o app " +
        "fechado.";

    public const string KeyWarning =
        "Guarde a chave fora deste aparelho, num gerenciador de senhas ou no papel. Ela é a única forma de entrar na conta: sem " +
        "ela, ninguém consegue abrir os dados, nem quem mantém o servidor.";

    public const string CreateConfirm =
        "Uma conta nova é criada para este perfil, e os dados dele são cifrados e enviados. Depois, a chave da conta aparece " +
        "nesta tela: guarde-a para entrar com ela nos outros aparelhos.";

    public const string JoinQuestion =
        "Os dados deste aparelho e os da conta se juntam. Quando o mesmo item foi alterado nos dois, qual versão fica?";

    public const string KeepAccountOption = "A da conta";
    public const string KeepDeviceOption = "A deste aparelho";

    public const string JoinNote =
        "Com “A da conta”, um item excluído na conta também sai deste aparelho, exceto se for usado aqui (aí ele fica " +
        "arquivado). Com “A deste aparelho”, o que está aqui prevalece. Depois da primeira sincronização, vale sempre a alteração " +
        "mais recente.";

    public const string RemoveDeviceExplanation =
        "Tirar um aparelho da lista não o bloqueia: se ele ainda tiver a chave, volta a entrar na próxima sincronização. Para " +
        "tirar um aparelho de vez, exclua a conta e crie outra nos aparelhos que continuam.";

    public const string TurnOffConfirm =
        "A sincronização para neste perfil e a chave sai deste aparelho. Os dados continuam aqui e na conta. Para ligar de novo, " +
        "entre com a chave: anote-a antes, se ainda não anotou.";

    public const string DeleteAccountConfirm =
        "Tudo o que a conta guarda no servidor é apagado, de todos os aparelhos, e não há como desfazer. Os dados que estão nos " +
        "celulares continuam neles; os outros aparelhos param de sincronizar.";

    public const string DeletePageNote = "A conta também pode ser excluída sem o app, só com a chave, nesta página:";

    public const string AccountGoneTitle = "A conta não existe mais";

    public const string FirstPullNote = "Juntando os dados da conta com os deste aparelho. Termine a primeira sincronização.";

    public const string QuotaFull =
        "O espaço da conta acabou. As exclusões continuam sendo enviadas; as alterações novas ficam neste aparelho até haver " +
        "espaço.";

    public const string RestoreNote =
        "Se a sincronização entre aparelhos estiver ligada, ela é desligada em todos os perfis deste aparelho. As contas " +
        "continuam: para voltar, entre de novo com a chave.";

    public const string DeleteProfileNote =
        "Se este perfil sincroniza, a cópia dele na conta continua no servidor. Para apagá-la, exclua a conta na tela de " +
        "sincronização antes de excluir o perfil.";

    /// <summary>Parágrafo da privacidade (Configurações) no build com sincronização.</summary>
    public const string Privacy =
        "A sincronização entre aparelhos é opcional e vem desligada. Ligada num perfil, ela cifra os dados dele neste aparelho " +
        "antes de enviar: o servidor guarda só dados cifrados, que não consegue ler, e a chave da conta fica com você e no cofre " +
        "do aparelho. Fotos, dados da plataforma de saúde, lembretes e PIN nunca são enviados. É o único uso de internet do app, " +
        "e a conta pode ser excluída a qualquer momento, no app ou na página de exclusão.";

    public static string When(DateTime utc) => $"{Labels.Date(DateOnly.FromDateTime(utc.ToLocalTime()))} às {Labels.Time(utc)}";

    public static string LastSync(DateTime? lastSyncAt) =>
        lastSyncAt is { } at ? $"Última sincronização em {When(at)}." : "Ainda não sincronizou.";

    public static string RetryAt(DateTime utc) => $"Nova tentativa automática a partir de {When(utc)}.";

    /// <summary>O que ainda falta: o que não subiu, o que espera e o que não pôde ser aplicado. Vazio se nada.</summary>
    public static string Pending(int outgoing, int waiting, int rejected)
    {
        var parts = new List<string>();
        if (outgoing > 0) parts.Add($"{Labels.Count(outgoing, "alteração", "alterações")} deste aparelho a enviar");
        if (waiting > 0)
            parts.Add($"{Labels.Count(waiting, "item recebido aguarda", "itens recebidos aguardam")} outro dado ou uma versão mais nova do app");
        if (rejected > 0) parts.Add($"{Labels.Count(rejected, "item recebido não pôde", "itens recebidos não puderam")} ser aplicado{(rejected == 1 ? "" : "s")} aqui");
        return parts.Count == 0 ? "" : Labels.Capitalize(Labels.JoinWithAnd(parts)) + ".";
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{Labels.Number(Math.Round(bytes / 1024m, 0))} KB",
        _ => $"{Labels.Number(Math.Round(bytes / (1024m * 1024m), 1))} MB"
    };

    public static string Usage(long bytes, long quota, int documents) =>
        $"{Size(bytes)} de {Size(quota)} usados, em {Labels.Count(documents, "item", "itens")}.";

    public static string Progress(SyncProgress progress) => progress.Stage switch
    {
        SyncStage.Receiving => progress.Done > 0 ? $"Recebendo da conta ({Labels.Integer(progress.Done)})…" : "Recebendo da conta…",
        SyncStage.Sending => progress.Total > 0
            ? $"Enviando {Labels.Integer(Math.Min(progress.Done, progress.Total))} de {Labels.Integer(progress.Total)}…"
            : "Enviando…",
        _ => "Procurando alterações…"
    };

    /// <summary>Resultado do botão "Sincronizar agora".</summary>
    public static string RunSummary(SyncRunResult result)
    {
        if (result.AccountGone) return AccountGone;
        var lines = new List<string>();
        if (!result.Completed) lines.Add(Problem(result.Problem));
        else
        {
            var moved = new List<string>();
            if (result.Sent > 0) moved.Add(Labels.Count(result.Sent, "item enviado", "itens enviados"));
            if (result.Received > 0) moved.Add(Labels.Count(result.Received, "item recebido", "itens recebidos"));
            lines.Add(moved.Count == 0 ? "Tudo em dia." : $"Sincronizado: {Labels.JoinWithAnd(moved)}.");
        }
        if (result.QuotaFull) lines.Add(QuotaFull);
        if (result.TooLarge > 0)
            lines.Add($"{Labels.Count(result.TooLarge, "item é grande demais", "itens são grandes demais")} para a conta e fica{(result.TooLarge == 1 ? "" : "m")} só neste aparelho.");
        if (result.Unreadable > 0)
            lines.Add($"{Labels.Count(result.Unreadable, "item da conta não abriu", "itens da conta não abriram")} com a chave e não {(result.Unreadable == 1 ? "foi aplicado" : "foram aplicados")}.");
        return string.Join("\n", lines);
    }

    public static string DeviceDetails(SyncDeviceRow device) =>
        device.Current
            ? $"Este aparelho · entrou em {Labels.Date(DateOnly.FromDateTime(device.CreatedAt.ToLocalTime()))}"
            : $"Visto pela última vez em {When(device.LastSeenAt)}";

    public static string RemoveDeviceConfirm(string label) => $"Tirar “{label}” da lista? {RemoveDeviceExplanation}";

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
