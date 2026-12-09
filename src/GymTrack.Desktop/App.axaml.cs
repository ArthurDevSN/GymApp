using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GymTrack.Desktop;

public partial class App : Avalonia.Application
{
    /// <summary>Contêiner de serviços do app (criado na inicialização).</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Abre já no último tema usado; as configurações do banco confirmam logo depois.
        ThemeHelper.Apply(ThemeHelper.Saved);
        Services = Composition.Build();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = Services.GetRequiredService<MainWindow>();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
