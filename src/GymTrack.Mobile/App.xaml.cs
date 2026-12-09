using GymTrack.Mobile.Helpers;

namespace GymTrack.Mobile;

public partial class App : Microsoft.Maui.Controls.Application
{
    private readonly AppShell _shell;

    public App(AppShell shell)
    {
        InitializeComponent();
        _shell = shell;
        // Último tema usado (escuro na primeira execução) até as configurações serem carregadas.
        ThemeHelper.Apply(ThemeHelper.Saved);
        // "Seguir o sistema": quando o aparelho troca entre claro e escuro, as barras do sistema acompanham.
        RequestedThemeChanged += (_, _) => ThemeHelper.ApplySystemBars();
    }

    protected override Window CreateWindow(IActivationState? activationState) => new(_shell) { Title = "GymTrack" };
}
