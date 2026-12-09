using Android.App;
using Android.Content.PM;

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
    }
}
