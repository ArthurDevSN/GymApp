using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile;

public partial class App : Microsoft.Maui.Controls.Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        // Último tema usado (escuro na primeira execução) até as configurações do perfil serem carregadas.
        ThemeHelper.Apply(ThemeHelper.Saved);
        // "Seguir o sistema": quando o aparelho troca entre claro e escuro, as barras do sistema acompanham.
        RequestedThemeChanged += (_, _) => ThemeHelper.ApplySystemBars();
    }

    /// <summary>
    /// A janela abre na tela inicial: ela abre o banco e decide o perfil (criar, escolher ou digitar o PIN). O AppShell
    /// só entra depois, com o perfil ativo (veja <see cref="Services.ProfileFlow"/>).
    /// </summary>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_services.GetRequiredService<StartPage>()) { Title = "GymTrack" };
        // De volta ao app: atualiza a atividade da plataforma de saúde (respeita o intervalo mínimo entre leituras).
        window.Resumed += (_, _) => _services.GetRequiredService<Services.HealthFlow>().RefreshInBackground();
        return window;
    }
}
