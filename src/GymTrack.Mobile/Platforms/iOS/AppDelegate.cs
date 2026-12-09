using Foundation;
using GymTrack.Mobile.Platforms.iOS;
using UIKit;
using UserNotifications;

namespace GymTrack.Mobile;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    // Mantém a referência gerenciada viva enquanto o app estiver aberto.
    private static readonly RestNotificationDelegate NotificationDelegate = new();

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        // Exibe o aviso de fim do descanso (com som) também quando o app está aberto.
        UNUserNotificationCenter.Current.Delegate = NotificationDelegate;
        return base.FinishedLaunching(application, launchOptions);
    }
}
