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
        var reminders = _services.GetRequiredService<Services.ReminderScheduler>();
        var sync = _services.GetRequiredService<Services.SyncFlow>();
        // De volta ao app: atualiza a atividade da plataforma de saúde (respeita o intervalo mínimo entre leituras),
        // refaz a agenda dos lembretes (o que foi registrado tira o aviso do dia) e sincroniza, se a sincronização estiver
        // ligada no perfil e a última tiver sido há mais de 30 minutos.
        window.Resumed += (_, _) =>
        {
            _services.GetRequiredService<Services.HealthFlow>().RefreshInBackground();
            reminders.RequestRefresh();
            sync.SyncInBackground(GymTrack.Domain.Sync.SyncTrigger.AppOpen);
        };
        // Saindo do app: a agenda leva em conta o que acabou de ser registrado, e as alterações recebem o carimbo de
        // agora (sem rede), para valerem pela hora em que foram feitas.
        window.Stopped += (_, _) =>
        {
            reminders.RequestRefresh();
            sync.DetectInBackground();
        };
        return window;
    }
}
