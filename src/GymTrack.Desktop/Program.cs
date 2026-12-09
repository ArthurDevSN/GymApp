using System.Globalization;
using Avalonia;
using GymTrack.Desktop.Services;

namespace GymTrack.Desktop;

internal static class Program
{
    // Nada de Avalonia, bibliotecas de terceiros ou código dependente de SynchronizationContext antes de AppMain.
    [STAThread]
    public static int Main(string[] args)
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        CrashLog.Install();
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            throw;
        }
    }

    // Configuração do Avalonia (também usada pelo designer visual e pelos testes de interface).
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
