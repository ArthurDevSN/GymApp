using Foundation;
using GymTrack.Application.Models;
using GymTrack.Mobile.Services;
using UserNotifications;

namespace GymTrack.Mobile.Platforms.iOS;

/// <summary>
/// Lembretes no iOS: notificações locais agendadas pelo calendário (horário do relógio do aparelho), com os
/// identificadores "gymtrack.reminder.N". O sistema guarda até 64 notificações pendentes por app: a agenda usa no máximo
/// 60 e o cronômetro de descanso, uma. O próprio sistema mantém os avisos depois de religar o aparelho.
/// </summary>
public sealed class IosReminderPlatform : IReminderPlatform
{
    private const string Prefix = "gymtrack.reminder.";

    public async Task<bool> AreAllowedAsync()
    {
        var settings = await UNUserNotificationCenter.Current.GetNotificationSettingsAsync();
        return settings.AuthorizationStatus is UNAuthorizationStatus.Authorized or UNAuthorizationStatus.Provisional
            or UNAuthorizationStatus.Ephemeral;
    }

    public async Task ReplaceAsync(IReadOnlyList<PlannedReminder> plan)
    {
        var center = UNUserNotificationCenter.Current;
        var pending = await center.GetPendingNotificationRequestsAsync();
        var old = pending.Select(r => r.Identifier).Where(id => id.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
        if (old.Length > 0) center.RemovePendingNotificationRequests(old);

        for (var i = 0; i < plan.Count; i++)
        {
            var reminder = plan[i];
            var values = ReminderLink.From(reminder).ToValues();
            var content = new UNMutableNotificationContent
            {
                Title = reminder.Title,
                Body = reminder.Body,
                Sound = UNNotificationSound.Default,
                ThreadIdentifier = reminder.Topic,
                UserInfo = NSDictionary.FromObjectsAndKeys(
                    values.Select(v => (NSObject)new NSString(v.Value)).ToArray(),
                    values.Select(v => (NSObject)new NSString(v.Key)).ToArray())
            };
            var at = reminder.At;
            var when = new NSDateComponents { Year = at.Year, Month = at.Month, Day = at.Day, Hour = at.Hour, Minute = at.Minute };
            var trigger = UNCalendarNotificationTrigger.CreateTrigger(when, false);
            await center.AddNotificationRequestAsync(UNNotificationRequest.FromIdentifier(Prefix + i, content, trigger));
        }
    }

    /// <summary>Ajustes do app no sistema (a opção Notificações fica nele).</summary>
    public void OpenSettings() => MainThread.BeginInvokeOnMainThread(AppInfo.Current.ShowSettingsUI);

    /// <summary>Dados de um lembrete tocado; nulo para as outras notificações do app (cronômetro).</summary>
    public static ReminderLink? LinkFrom(UNNotificationRequest request)
    {
        if (!request.Identifier.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var info = request.Content.UserInfo;
        return ReminderLink.Parse(key => info.TryGetValue(new NSString(key), out var value) ? value?.ToString() : null);
    }
}
