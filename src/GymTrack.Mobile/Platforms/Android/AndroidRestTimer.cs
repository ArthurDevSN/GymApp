using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using Android.Runtime;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using GymTrack.Mobile.Services;
using Java.Lang;
using AApplication = Android.App.Application;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>
/// Serviço em primeiro plano do cronômetro de descanso: mostra a contagem regressiva na notificação
/// (inclusive na tela de bloqueio) e emite o alerta no horário exato, mesmo com o app minimizado.
/// Um wake lock parcial com tempo limite garante a execução com a tela desligada.
/// </summary>
[Register("com.gymtrack.app.RestTimerService")]
public sealed class RestTimerForegroundService : Service
{
    public const string ActionSchedule = "com.gymtrack.app.REST_SCHEDULE";
    public const string ActionPause = "com.gymtrack.app.REST_PAUSE";
    public const string ExtraEndsAt = "endsAt";
    public const string ExtraRemaining = "remaining";
    public const string ExtraLabel = "label";
    public const string ExtraSound = "sound";
    public const string ExtraVibrate = "vibrate";
    public const string ExtraNotify = "notify";

    private const string ChannelOngoing = "rest_timer";
    private const string ChannelAlert = "rest_timer_alert";
    private const int OngoingId = 4100;
    private const int AlertId = 4101;

    private Handler? _handler;
    private PowerManager.WakeLock? _wakeLock;
    private string _label = "";
    private bool _sound;
    private bool _vibrate;
    private bool _notify;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        EnsureChannels();
        _handler ??= new Handler(Looper.MainLooper!);
        _label = intent?.GetStringExtra(ExtraLabel) ?? _label;
        _sound = intent?.GetBooleanExtra(ExtraSound, true) ?? _sound;
        _vibrate = intent?.GetBooleanExtra(ExtraVibrate, true) ?? _vibrate;
        _notify = intent?.GetBooleanExtra(ExtraNotify, true) ?? _notify;

        switch (intent?.Action)
        {
            case ActionSchedule:
                var endsAt = intent.GetLongExtra(ExtraEndsAt, 0);
                StartInForeground(BuildOngoing(endsAt, null));
                var delay = System.Math.Max(0, endsAt - JavaSystem.CurrentTimeMillis());
                _handler.RemoveCallbacksAndMessages(null);
                _handler.PostDelayed(new Runnable(OnFinished), delay);
                AcquireWakeLock(delay + 15_000);
                break;
            case ActionPause:
                _handler.RemoveCallbacksAndMessages(null);
                StartInForeground(BuildOngoing(0, intent.GetIntExtra(ExtraRemaining, 0)));
                ReleaseWakeLock();
                break;
            default:
                StopEverything();
                break;
        }
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        _handler?.RemoveCallbacksAndMessages(null);
        ReleaseWakeLock();
        base.OnDestroy();
    }

    private void OnFinished()
    {
        if (_sound) PlaySound();
        if (_vibrate) Vibrate();
        if (_notify) PostFinishedNotification();
        StopForeground(StopForegroundFlags.Remove);
        // Mantém a CPU acordada por mais alguns segundos para concluir o som/vibração.
        _handler?.PostDelayed(new Runnable(() =>
        {
            ReleaseWakeLock();
            StopSelf();
        }), 3000);
    }

    private void StopEverything()
    {
        _handler?.RemoveCallbacksAndMessages(null);
        StopForeground(StopForegroundFlags.Remove);
        ReleaseWakeLock();
        StopSelf();
    }

    private void StartInForeground(Notification notification)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartForeground(OngoingId, notification, ForegroundService.TypeSpecialUse);
        else
            StartForeground(OngoingId, notification);
    }

    private Notification BuildOngoing(long endsAtMs, int? pausedRemaining)
    {
        var builder = new NotificationCompat.Builder(this, ChannelOngoing);
        builder.SetSmallIcon(Resource.Drawable.ic_stat_timer);
        builder.SetContentTitle(pausedRemaining is null ? "Descanso" : "Descanso pausado");
        builder.SetOngoing(true);
        builder.SetOnlyAlertOnce(true);
        builder.SetSilent(true);
        builder.SetCategory(NotificationCompat.CategoryStopwatch);
        builder.SetVisibility(NotificationCompat.VisibilityPublic);
        builder.SetPriority(NotificationCompat.PriorityLow);
        builder.SetContentIntent(OpenAppIntent());

        if (pausedRemaining is { } remaining)
        {
            builder.SetContentText($"{_label} · {remaining / 60}:{remaining % 60:00} restantes");
        }
        else
        {
            builder.SetContentText(string.IsNullOrWhiteSpace(_label) ? "Próxima série em breve" : $"Próxima série: {_label}");
            builder.SetUsesChronometer(true);
            builder.SetChronometerCountDown(true);
            builder.SetWhen(endsAtMs);
            builder.SetShowWhen(true);
        }
        return builder.Build()!;
    }

    private void PostFinishedNotification()
    {
        var builder = new NotificationCompat.Builder(this, ChannelAlert);
        builder.SetSmallIcon(Resource.Drawable.ic_stat_timer);
        builder.SetContentTitle("Descanso finalizado");
        builder.SetContentText(string.IsNullOrWhiteSpace(_label) ? "Hora da próxima série!" : $"Hora da próxima série: {_label}");
        builder.SetPriority(NotificationCompat.PriorityHigh);
        builder.SetCategory(NotificationCompat.CategoryAlarm);
        builder.SetVisibility(NotificationCompat.VisibilityPublic);
        builder.SetAutoCancel(true);
        builder.SetTimeoutAfter(60_000);
        builder.SetContentIntent(OpenAppIntent());
        try { NotificationManagerCompat.From(this)?.Notify(AlertId, builder.Build()!); }
        catch (Java.Lang.SecurityException) { /* permissão de notificações negada */ }
    }

    private void PlaySound()
    {
        try
        {
            var uri = RingtoneManager.GetDefaultUri(RingtoneType.Notification);
            RingtoneManager.GetRingtone(this, uri)?.Play();
        }
        catch { /* sem som disponível */ }
    }

    private void Vibrate()
    {
        try
        {
            long[] pattern = [0, 350, 180, 350];
            var effect = VibrationEffect.CreateWaveform(pattern, -1);
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                ((VibratorManager?)GetSystemService(VibratorManagerService))?.DefaultVibrator.Vibrate(effect);
            else
#pragma warning disable CA1422
                ((Vibrator?)GetSystemService(VibratorService))?.Vibrate(effect);
#pragma warning restore CA1422
        }
        catch { /* sem vibração */ }
    }

    private PendingIntent OpenAppIntent()
    {
        var intent = PackageManager?.GetLaunchIntentForPackage(PackageName!) ?? new Intent(this, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(this, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private void EnsureChannels()
    {
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null) return;
        if (manager.GetNotificationChannel(ChannelOngoing) is null)
        {
            var ongoing = new NotificationChannel(ChannelOngoing, "Cronômetro de descanso", NotificationImportance.Low)
            {
                Description = "Contagem regressiva do descanso entre séries"
            };
            ongoing.SetSound(null, null);
            ongoing.EnableVibration(false);
            ongoing.LockscreenVisibility = NotificationVisibility.Public;
            manager.CreateNotificationChannel(ongoing);
        }
        if (manager.GetNotificationChannel(ChannelAlert) is null)
        {
            // Canal silencioso: som e vibração são controlados pelas configurações do app.
            var alert = new NotificationChannel(ChannelAlert, "Fim do descanso", NotificationImportance.High)
            {
                Description = "Aviso quando o descanso termina"
            };
            alert.SetSound(null, null);
            alert.EnableVibration(false);
            alert.LockscreenVisibility = NotificationVisibility.Public;
            manager.CreateNotificationChannel(alert);
        }
    }

    private void AcquireWakeLock(long timeoutMs)
    {
        var power = (PowerManager?)GetSystemService(PowerService);
        if (power is null) return;
        _wakeLock ??= power.NewWakeLock(WakeLockFlags.Partial, "GymTrack:RestTimer");
        _wakeLock?.SetReferenceCounted(false);
        _wakeLock?.Acquire(timeoutMs);
    }

    private void ReleaseWakeLock()
    {
        try
        {
            if (_wakeLock?.IsHeld == true) _wakeLock.Release();
        }
        catch { /* já liberado */ }
    }
}

public sealed class AndroidRestTimerPlatform : IRestTimerPlatform
{
    public bool HandlesAlerts => true;

    public void Schedule(DateTime endsAtUtc, string label, bool sound, bool vibrate, bool showNotification)
    {
        var context = AApplication.Context;
        var intent = new Intent(context, typeof(RestTimerForegroundService))
            .SetAction(RestTimerForegroundService.ActionSchedule)
            .PutExtra(RestTimerForegroundService.ExtraEndsAt, new DateTimeOffset(endsAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds())
            .PutExtra(RestTimerForegroundService.ExtraLabel, label)
            .PutExtra(RestTimerForegroundService.ExtraSound, sound)
            .PutExtra(RestTimerForegroundService.ExtraVibrate, vibrate)
            .PutExtra(RestTimerForegroundService.ExtraNotify, showNotification);
        Start(context, intent);
    }

    public void ShowPaused(int remainingSeconds, string label, bool showNotification)
    {
        var context = AApplication.Context;
        var intent = new Intent(context, typeof(RestTimerForegroundService))
            .SetAction(RestTimerForegroundService.ActionPause)
            .PutExtra(RestTimerForegroundService.ExtraRemaining, remainingSeconds)
            .PutExtra(RestTimerForegroundService.ExtraLabel, label)
            .PutExtra(RestTimerForegroundService.ExtraNotify, showNotification);
        Start(context, intent);
    }

    public void Cancel()
    {
        var context = AApplication.Context;
        context.StopService(new Intent(context, typeof(RestTimerForegroundService)));
    }

    // O serviço em primeiro plano já emite som e vibração (HandlesAlerts = true); mantido apenas pelo contrato.
    public void AlertNow(bool sound, bool vibrate)
    {
        if (!vibrate) return;
        try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(600)); } catch { /* sem vibração */ }
    }

    private static void Start(Context context, Intent intent)
    {
        try
        {
            ContextCompat.StartForegroundService(context, intent);
        }
        catch (Java.Lang.Exception)
        {
            // Restrições do sistema (ex.: app em segundo plano): o cronômetro continua funcionando dentro do app.
        }
    }
}
