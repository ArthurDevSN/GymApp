using Android.App;
using Android.Content;
using Android.Content.PM;
using GymTrack.Application.Models;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Android.OS.Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // O tema do app foi aplicado antes de a janela existir; agora as barras do sistema podem acompanhá-lo.
        GymTrack.Mobile.Platforms.Android.SystemBars.Apply(Helpers.Palette.IsDark, Helpers.Palette.Background, Helpers.Palette.Surface, this);
        // Aberto pelo toque num lembrete (uma recriação da atividade não repete a abertura).
        if (savedInstanceState is null) ReceiveReminder(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ReceiveReminder(intent);
    }

    private static void ReceiveReminder(Intent? intent)
    {
        if (intent is null || ReminderLink.Parse(intent.GetStringExtra) is not { } link) return;
        intent.RemoveExtra(ReminderLink.ProfileKey);
        ReminderNavigator.Receive(link);
    }
}
