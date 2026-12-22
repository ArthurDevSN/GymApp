using System.Text.Json;
using System.Text.Json.Serialization;
using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.Core.App;
using GymTrack.Application.Models;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Services;
using AApplication = Android.App.Application;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>Um aviso agendado, guardado no aparelho para ser refeito depois de religar, atualizar o app ou mudar o fuso.</summary>
internal sealed record StoredReminder(int Slot, DateTime LocalTime, string Title, string Body, string Topic, string[] Link);

[JsonSerializable(typeof(List<StoredReminder>))]
internal sealed partial class StoredReminderJson : JsonSerializerContext;

/// <summary>
/// Lembretes no Android: um alarme inexato por aviso (<c>setAndAllowWhileIdle</c>, que dispensa a permissão de alarme
/// exato e pode atrasar alguns minutos para poupar bateria), que publica a notificação no canal "Lembretes". O horário é
/// o do relógio do aparelho: depois de religar, atualizar o app ou mudar o fuso, os alarmes são refeitos a partir da agenda
/// guardada nos arquivos privados do app.
/// </summary>
internal static class ReminderAlarms
{
    public const string ChannelId = "reminders";
    private const string ActionFire = "com.gymtrack.app.REMINDER";
    private const string FileName = "reminder-plan.json";
    private const string ExtraTitle = "title";
    private const string ExtraBody = "body";
    private const string ExtraTopic = "topic";
    private const int NotificationId = 4200;

    public static void Replace(Context context, IReadOnlyList<StoredReminder> reminders)
    {
        CancelAll(context);
        Save(context, reminders);
        ScheduleFuture(context, reminders);
    }

    /// <summary>Depois de religar o aparelho, atualizar o app ou mudar o fuso: agenda de novo o que ainda vai acontecer.</summary>
    public static void Restore(Context context)
    {
        var reminders = Load(context);
        CancelAll(context);
        ScheduleFuture(context, reminders);
    }

    /// <summary>Publica o aviso (no horário do alarme). O toque abre o app com o assunto do aviso.</summary>
    public static void Show(Context context, Intent intent)
    {
        EnsureChannel(context);
        var topic = intent.GetStringExtra(ExtraTopic) ?? "reminder";
        var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!) ?? new Intent(context, typeof(MainActivity));
        open.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        foreach (var key in new[] { ReminderLink.ProfileKey, ReminderLink.KindKey, ReminderLink.MealKey, ReminderLink.DateKey })
            open.PutExtra(key, intent.GetStringExtra(key));
        // Um PendingIntent por assunto (o mesmo aviso substitui o anterior): os dados de cada aviso não se misturam.
        var content = PendingIntent.GetActivity(context, RequestCode(topic), open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        // Na tela de bloqueio, sem o conteúdo (o sistema mostra esta versão quando o aparelho está bloqueado).
        var hidden = new NotificationCompat.Builder(context, ChannelId);
        hidden.SetSmallIcon(Resource.Drawable.ic_stat_reminder);
        hidden.SetContentTitle("GymTrack");
        hidden.SetContentText("Lembrete");

        var body = intent.GetStringExtra(ExtraBody) ?? "";
        var builder = new NotificationCompat.Builder(context, ChannelId);
        builder.SetSmallIcon(Resource.Drawable.ic_stat_reminder);
        builder.SetContentTitle(intent.GetStringExtra(ExtraTitle) ?? "GymTrack");
        builder.SetContentText(body);
        builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(body));
        builder.SetCategory(NotificationCompat.CategoryReminder);
        builder.SetPriority(NotificationCompat.PriorityDefault);
        builder.SetVisibility(NotificationCompat.VisibilityPrivate);
        builder.SetPublicVersion(hidden.Build());
        builder.SetAutoCancel(true);
        builder.SetContentIntent(content);
        try { NotificationManagerCompat.From(context)?.Notify(topic, NotificationId, builder.Build()!); }
        catch (Java.Lang.SecurityException) { /* notificações negadas depois do agendamento */ }
    }

    /// <summary>Notificações do app permitidas e canal dos lembretes não desligado.</summary>
    public static bool AreAllowed(Context context)
    {
        if (NotificationManagerCompat.From(context)?.AreNotificationsEnabled() != true) return false;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        return manager?.GetNotificationChannel(ChannelId) is not { Importance: NotificationImportance.None };
    }

    /// <summary>Canal "Lembretes" (o texto aparece nas configurações de notificação do sistema).</summary>
    public static void EnsureChannel(Context context)
    {
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null || manager.GetNotificationChannel(ChannelId) is not null) return;
        var channel = new NotificationChannel(ChannelId, "Lembretes", NotificationImportance.Default)
        {
            Description = "Treino, água, peso, refeições e resumo semanal, quando ligados no GymTrack",
            LockscreenVisibility = NotificationVisibility.Private
        };
        manager.CreateNotificationChannel(channel);
    }

    private static void ScheduleFuture(Context context, IReadOnlyList<StoredReminder> reminders)
    {
        if (reminders.Count == 0) return;
        var alarms = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarms is null) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var reminder in reminders)
        {
            var at = UtcMillis(reminder.LocalTime);
            if (at <= now) continue;
            var intent = new Intent(context, typeof(ReminderReceiver)).SetAction(ActionFire)
                .PutExtra(ExtraTitle, reminder.Title)
                .PutExtra(ExtraBody, reminder.Body)
                .PutExtra(ExtraTopic, reminder.Topic);
            for (var i = 0; i + 1 < reminder.Link.Length; i += 2) intent.PutExtra(reminder.Link[i], reminder.Link[i + 1]);
            var pending = PendingIntent.GetBroadcast(context, reminder.Slot, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (pending is not null) alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, at, pending);
        }
    }

    private static void CancelAll(Context context)
    {
        var alarms = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        for (var slot = 0; slot < ReminderPlanner.MaxScheduled; slot++)
        {
            var intent = new Intent(context, typeof(ReminderReceiver)).SetAction(ActionFire);
            if (PendingIntent.GetBroadcast(context, slot, intent, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate) is not { } pending)
                continue;
            alarms?.Cancel(pending);
            pending.Cancel();
        }
    }

    /// <summary>Horário do relógio do aparelho em UTC (um horário que não existe, no início do horário de verão, vai uma hora adiante).</summary>
    private static long UtcMillis(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        var zone = TimeZoneInfo.Local;
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero).ToUnixTimeMilliseconds();
    }

    private static int RequestCode(string topic)
    {
        // FNV-1a: estável entre processos (o hash de string do .NET muda a cada execução).
        var hash = 2166136261u;
        foreach (var c in topic) hash = unchecked((hash ^ c) * 16777619u);
        return 1000 + (int)(hash & 0x3FFFFFFF);
    }

    private static string PlanPath(Context context) => Path.Combine(context.FilesDir!.AbsolutePath, FileName);

    private static void Save(Context context, IReadOnlyList<StoredReminder> reminders)
    {
        var path = PlanPath(context);
        if (reminders.Count == 0)
        {
            File.Delete(path);
            return;
        }
        File.WriteAllText(path, JsonSerializer.Serialize(reminders.ToList(), StoredReminderJson.Default.ListStoredReminder));
    }

    private static List<StoredReminder> Load(Context context)
    {
        try
        {
            var path = PlanPath(context);
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), StoredReminderJson.Default.ListStoredReminder) ?? []
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }
}

/// <summary>Recebe o alarme de um lembrete e publica a notificação.</summary>
[Register("com.gymtrack.app.ReminderReceiver")]
public sealed class ReminderReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null) return;
        ReminderAlarms.Show(context, intent);
    }
}

/// <summary>Aparelho religado, app atualizado ou relógio/fuso alterado: os alarmes dos lembretes são refeitos.</summary>
[Register("com.gymtrack.app.ReminderRescheduleReceiver")]
public sealed class ReminderRescheduleReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        if (intent?.Action is Intent.ActionTimezoneChanged or Intent.ActionTimeChanged) TimeZoneInfo.ClearCachedData();
        try
        {
            ReminderAlarms.Restore(context);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("GymTrack", $"Lembretes não reagendados: {ex.Message}");
        }
    }
}

public sealed class AndroidReminderPlatform : IReminderPlatform
{
    public Task<bool> AreAllowedAsync()
    {
        var context = AApplication.Context;
        ReminderAlarms.EnsureChannel(context);
        return Task.FromResult(ReminderAlarms.AreAllowed(context));
    }

    public Task ReplaceAsync(IReadOnlyList<PlannedReminder> plan)
    {
        var stored = plan.Select((r, slot) => new StoredReminder(slot, r.At, r.Title, r.Body, r.Topic,
            ReminderLink.From(r).ToValues().SelectMany(v => new[] { v.Key, v.Value }).ToArray())).ToList();
        ReminderAlarms.Replace(AApplication.Context, stored);
        return Task.CompletedTask;
    }

    public void OpenSettings()
    {
        var context = AApplication.Context;
        ReminderAlarms.EnsureChannel(context);
        var intent = new Intent(global::Android.Provider.Settings.ActionAppNotificationSettings)
            .PutExtra(global::Android.Provider.Settings.ExtraAppPackage, context.PackageName)
            .AddFlags(ActivityFlags.NewTask);
        try { context.StartActivity(intent); }
        catch (ActivityNotFoundException) { AppInfo.Current.ShowSettingsUI(); }
    }
}
