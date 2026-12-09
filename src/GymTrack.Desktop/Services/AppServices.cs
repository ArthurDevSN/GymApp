using GymTrack.Application.Common;
using GymTrack.Application.Services;

namespace GymTrack.Desktop.Services;

/// <summary>No computador não há vibração; mantém a mesma API do celular para os ViewModels.</summary>
public sealed class HapticsService
{
    public void Tap() { }

    public void Success() { }
}

/// <summary>Serviços comuns aos ViewModels.</summary>
public sealed class AppServices(
    INavigationService navigation,
    IDialogService dialogs,
    AppStartup startup,
    SettingsService settings,
    HapticsService haptics)
{
    public INavigationService Navigation { get; } = navigation;
    public IDialogService Dialogs { get; } = dialogs;
    public AppStartup Startup { get; } = startup;
    public SettingsService Settings { get; } = settings;
    public HapticsService Haptics { get; } = haptics;
}

/// <summary>Inicia/retoma treinos tratando o caso de já existir uma sessão em andamento.</summary>
public sealed class WorkoutLauncher(
    SessionService sessions,
    INavigationService navigation,
    IDialogService dialogs)
{
    private const string Resume = "Retomar treino em andamento";
    private const string DiscardAndStart = "Descartar e iniciar novo";

    public Task StartTemplateAsync(Guid templateId) => StartAsync(() => sessions.StartFromTemplateAsync(templateId));

    public Task StartFreeAsync() => StartAsync(() => sessions.StartEmptyAsync());

    public Task OpenSessionAsync(Guid sessionId) =>
        // O treino em andamento sempre fica na seção Início: ao concluir ou descartar, "//home" fecha o fluxo inteiro.
        navigation.GoToAsync("//home/SessionPage", new Dictionary<string, object> { ["id"] = sessionId });

    private async Task StartAsync(Func<Task<Guid>> start)
    {
        try
        {
            await OpenSessionAsync(await start());
        }
        catch (ActiveSessionExistsException ex)
        {
            var choice = await dialogs.ChooseAsync("Já existe um treino em andamento", [Resume, DiscardAndStart]);
            if (choice == Resume)
                await OpenSessionAsync(ex.SessionId);
            else if (choice == DiscardAndStart
                     && await dialogs.ConfirmAsync("Descartar treino?", "As séries registradas no treino em andamento serão perdidas.", "Descartar"))
            {
                await sessions.CancelAsync(ex.SessionId);
                await OpenSessionAsync(await start());
            }
        }
    }
}
