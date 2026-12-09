using Android.App;
using AndroidX.Core.View;
using Microsoft.Maui.Platform;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>
/// Barras do sistema (status e navegação) acompanhando o tema do app: fundo com as cores do tema e ícones escuros no tema
/// claro ou claros no escuro. O tema nativo do Android não muda sozinho quando o usuário troca o tema nas configurações.
/// </summary>
internal static class SystemBars
{
    public static void Apply(bool dark, Color statusBar, Color navigationBar, Activity? activity = null)
    {
        activity ??= Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
        if (activity?.Window is not { } window) return;

        // A partir do Android 15 o app desenha atrás das barras e o sistema ignora a cor delas; só os ícones são ajustados.
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
#pragma warning disable CS0618, CA1422
            window.SetStatusBarColor(statusBar.ToPlatform());
            window.SetNavigationBarColor(navigationBar.ToPlatform());
#pragma warning restore CS0618, CA1422
        }

        if (WindowCompat.GetInsetsController(window, window.DecorView) is not { } controller) return;
        controller.AppearanceLightStatusBars = !dark;
        controller.AppearanceLightNavigationBars = !dark;
    }
}
