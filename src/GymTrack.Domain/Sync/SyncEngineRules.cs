using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Sync;

/// <summary>O que dispara uma sincronização (docs/sincronizacao.md, seção 12). Nada roda com o app fechado.</summary>
public enum SyncTrigger
{
    /// <summary>Abrir o app ou voltar a ele: no máximo a cada 30 minutos e fora da espera depois de falhas.</summary>
    AppOpen = 1,

    /// <summary>Fim de um treino: na hora, fora da espera depois de falhas.</summary>
    WorkoutFinished = 2,

    /// <summary>Botão "Sincronizar agora" (e a primeira sincronização depois de ligar): sempre.</summary>
    Manual = 3
}

/// <summary>Quando sincronizar e quanto esperar depois de uma falha.</summary>
public static class SyncSchedule
{
    /// <summary>Intervalo mínimo entre sincronizações disparadas pela abertura do app.</summary>
    public static readonly TimeSpan AppOpenInterval = TimeSpan.FromMinutes(30);

    /// <summary>Maior espera entre tentativas automáticas depois de falhas seguidas.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(6);

    /// <summary>Maior espera aceita no <c>Retry-After</c> do servidor.</summary>
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(24);

    public static bool IsDue(SyncTrigger trigger, DateTime? lastAttemptAt, DateTime? retryAt, DateTime utcNow)
    {
        if (trigger == SyncTrigger.Manual) return true;
        if (retryAt is { } wait && wait > utcNow) return false;
        if (trigger == SyncTrigger.WorkoutFinished) return true;
        // Relógio do celular que voltou para antes da última tentativa também libera (senão esperaria até alcançá-la).
        return lastAttemptAt is not { } last || last > utcNow || utcNow - last >= AppOpenInterval;
    }

    /// <summary>Espera depois da falha número <paramref name="failures"/>: 1, 2, 4, 8… minutos, até 6 horas.</summary>
    public static TimeSpan Backoff(int failures)
    {
        if (failures <= 0) return TimeSpan.Zero;
        var minutes = Math.Pow(2, Math.Min(failures - 1, 16));
        return TimeSpan.FromMinutes(Math.Min(minutes, MaxBackoff.TotalMinutes));
    }

    /// <summary>Próxima tentativa automática: a espera crescente ou o <c>Retry-After</c> do servidor, o que for maior.</summary>
    public static DateTime RetryAt(int failures, DateTime utcNow, TimeSpan? retryAfter = null)
    {
        var wait = Backoff(failures);
        if (retryAfter is { } server && server > wait)
            wait = server < MaxRetryAfter ? server : MaxRetryAfter;
        return utcNow + wait;
    }
}

/// <summary>O que fazer com um documento na detecção de mudanças deste aparelho.</summary>
public enum SyncLocalChange
{
    /// <summary>Igual ao combinado com a conta: nada a enviar.</summary>
    None = 0,

    /// <summary>Voltou ao combinado depois de uma alteração ainda não enviada: a alteração deixa de existir.</summary>
    Cancel = 1,

    /// <summary>A alteração pendente continua a mesma: mantém o carimbo dela.</summary>
    Keep = 2,

    /// <summary>Alteração nova: recebe um carimbo novo.</summary>
    Stamp = 3
}

/// <summary>Regras puras da troca de documentos (o motor fica em Application/Sync/SyncEngine.cs).</summary>
public static class SyncExchangeRules
{
    /// <summary>
    /// Compara o conteúdo atual de um documento (nulo = não existe mais) com o combinado com a conta e com a alteração
    /// pendente, se houver (<paramref name="pendingHash"/> nulo = exclusão pendente).
    /// </summary>
    public static SyncLocalChange Detect(string? combinedHash, bool hasPending, string? pendingHash, string? currentHash)
    {
        if (string.Equals(currentHash, combinedHash, StringComparison.Ordinal))
            return hasPending ? SyncLocalChange.Cancel : SyncLocalChange.None;
        if (hasPending && string.Equals(currentHash, pendingHash, StringComparison.Ordinal))
            return SyncLocalChange.Keep;
        return SyncLocalChange.Stamp;
    }

    /// <summary>
    /// Documento recebido contra uma alteração deste aparelho ainda não enviada: verdadeiro se o recebido vale. Sem
    /// alteração pendente, o recebido sempre vale. Na primeira leitura da conta, quem vale é o lado escolhido pela pessoa.
    /// </summary>
    public static bool RemoteWins(SyncJoinMode mode, SyncClock? localPending, SyncClock remote) =>
        localPending is null || mode switch
        {
            SyncJoinMode.KeepAccount => true,
            SyncJoinMode.KeepDevice => false,
            _ => SyncConflict.RemoteWins(localPending, remote)
        };
}
