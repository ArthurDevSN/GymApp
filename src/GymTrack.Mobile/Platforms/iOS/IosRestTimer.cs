using AudioToolbox;
using GymTrack.Mobile.Services;
using UserNotifications;

namespace GymTrack.Mobile.Platforms.iOS;

/// <summary>
/// Cronômetro de descanso no iOS. O sistema não permite serviços em primeiro plano, então o fim do descanso é
/// agendado como notificação local: ela toca no horário exato mesmo com o app suspenso ou a tela bloqueada.
/// O iOS não exibe contagem regressiva contínua fora do app (isso exigiria Live Activities, em Swift).
/// </summary>
public sealed class IosRestTimerPlatform : IRestTimerPlatform
{
    private const string RequestId = "gymtrack.rest.finished";
    private static readonly SystemSound AlertSound = new(1007);

    private int _generation;
    private volatile bool _systemPlaysSound;

    /// <summary>Verdadeiro quando a notificação agendada (com som) foi aceita pelo sistema.</summary>
    public bool HandlesAlerts => _systemPlaysSound;

    public void Schedule(DateTime endsAtUtc, string label, bool sound, bool vibrate, bool showNotification)
    {
        var generation = Reset();
        // Sem notificação o iOS não consegue tocar nada com o app em segundo plano.
        if (!showNotification && !sound) return;

        var seconds = (endsAtUtc - DateTime.UtcNow).TotalSeconds;
        if (seconds < 1) return;

        var content = new UNMutableNotificationContent
        {
            Title = "Descanso finalizado",
            Body = string.IsNullOrWhiteSpace(label) ? "Hora da próxima série!" : $"Hora da próxima série: {label}",
            ThreadIdentifier = "rest-timer"
        };
        if (sound)
            content.Sound = UNNotificationSound.Default;

        var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(seconds, false);
        var request = UNNotificationRequest.FromIdentifier(RequestId, content, trigger);
        UNUserNotificationCenter.Current.AddNotificationRequest(request, error =>
        {
            // Falha mais comum: notificações não autorizadas. Nesse caso o app avisa sozinho quando estiver aberto.
            if (error is null && generation == Volatile.Read(ref _generation))
                _systemPlaysSound = sound;
        });
    }

    public void ShowPaused(int remainingSeconds, string label, bool showNotification) => Reset();

    public void Cancel() => Reset();

    public void AlertNow(bool sound, bool vibrate)
    {
        try
        {
            if (sound && vibrate) AlertSound.PlayAlertSound();
            else if (sound) AlertSound.PlaySystemSound();
            else if (vibrate) SystemSound.Vibrate.PlaySystemSound();
        }
        catch
        {
            // Sem som ou vibração disponíveis.
        }
    }

    private int Reset()
    {
        _systemPlaysSound = false;
        var center = UNUserNotificationCenter.Current;
        center.RemovePendingNotificationRequests([RequestId]);
        center.RemoveDeliveredNotifications([RequestId]);
        return Interlocked.Increment(ref _generation);
    }
}

/// <summary>
/// Mostra o aviso e toca o som mesmo com o app aberto (por padrão o iOS só avisa em segundo plano) e, no toque num
/// lembrete, abre a tela do assunto (<see cref="ReminderNavigator"/>).
/// </summary>
public sealed class RestNotificationDelegate : UNUserNotificationCenterDelegate
{
    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification,
        Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner
                          | UNNotificationPresentationOptions.List
                          | UNNotificationPresentationOptions.Sound);

    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response,
        Action completionHandler)
    {
        if (response.IsDefaultAction && IosReminderPlatform.LinkFrom(response.Notification.Request) is { } link)
            MainThread.BeginInvokeOnMainThread(() => ReminderNavigator.Receive(link));
        completionHandler();
    }
}

/// <summary>Autorização de notificações do iOS (pedida ao iniciar um treino ou ao ativar as notificações).</summary>
public static class IosNotifications
{
    public static async Task<bool> EnsureAuthorizedAsync()
    {
        var center = UNUserNotificationCenter.Current;
        var settings = await center.GetNotificationSettingsAsync();
        switch (settings.AuthorizationStatus)
        {
            case UNAuthorizationStatus.Authorized:
            case UNAuthorizationStatus.Provisional:
            case UNAuthorizationStatus.Ephemeral:
                return true;
            case UNAuthorizationStatus.Denied:
                return false;
            default:
                var result = await center.RequestAuthorizationAsync(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
                return result.Item1;
        }
    }
}
