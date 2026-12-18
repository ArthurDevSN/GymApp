using CommunityToolkit.Mvvm.ComponentModel;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Abertura e troca de perfil no computador. Sem perfil ativo, a janela mostra só a tela de abertura (criar o primeiro
/// perfil, escolher o perfil ou digitar o PIN), sem o menu lateral. Ao entrar num perfil, aplica o tema dele, restaura o
/// cronômetro dele e fecha todas as telas abertas, voltando ao Início.
/// </summary>
public sealed partial class ProfileFlow(
    NavigationService navigation,
    ProfileSession session,
    ProfileService profiles,
    SessionService sessions,
    SettingsService settings,
    RestTimerService timer,
    IDialogService dialogs) : ObservableObject
{
    /// <summary>Tela de abertura na janela (sem perfil ativo); nula com o app aberto num perfil.</summary>
    [ObservableProperty] public partial PageEntry? Gate { get; private set; }

    /// <summary>Janela aberta: a tela inicial abre o banco e chama <see cref="StartAsync"/>.</summary>
    public Task OpenAsync() => ShowGateAsync("StartPage");

    /// <summary>Abertura do app, já com o banco aberto: decide entre criar, escolher ou desbloquear o perfil.</summary>
    public async Task StartAsync()
    {
        if (session.ProfileId is not null) await session.SignOutAsync();
        await RouteAsync();
    }

    /// <summary>Depois de restaurar um backup: os perfis mudaram, então a abertura recomeça do zero.</summary>
    public Task RestartAsync() => StartAsync();

    /// <summary>
    /// Depois de excluir o perfil ativo (ou o perfil de exemplo em uso): o serviço já entrou no perfil usado mais
    /// recentemente ou, se ele tiver PIN, saiu do perfil. Abre o Início dele ou a escolha e o desbloqueio.
    /// </summary>
    public Task ContinueAfterProfileChangeAsync() => session.ProfileId is null ? RouteAsync() : EnterAsync();

    /// <summary>Lista de perfis da abertura ("Perguntar o perfil ao abrir" ou "Entrar em outro perfil" no desbloqueio).</summary>
    public Task ShowChooserAsync() => ShowGateAsync("ProfilesPage", ("mode", "choose"));

    /// <summary>Novo perfil a partir da lista da abertura ("Voltar" retorna a ela).</summary>
    public Task ShowCreateFromChooserAsync() => ShowGateAsync("ProfileEditPage", ("mode", "chooser"));

    /// <summary>Perfil escolhido na lista da abertura: pede o PIN, se houver, e entra.</summary>
    public async Task OpenFromChooserAsync(ProfileSummary target)
    {
        if (target.HasPin && target.Id != session.ProfileId)
        {
            await ShowGateAsync("ProfileUnlockPage", ("id", target.Id), ("mode", "start"));
            return;
        }
        await session.ActivateAsync(target.Id);
        await EnterAsync();
    }

    /// <summary>
    /// Troca de perfil com o app aberto: grava o que está pendente, confirma se há alterações não salvas (são
    /// descartadas) e treino em andamento (ele é pausado e continua salvo), pede o PIN do perfil escolhido, se houver,
    /// e abre o Início dele.
    /// </summary>
    public async Task SwitchToAsync(Guid profileId)
    {
        if (profileId == session.ProfileId) return;
        var target = (await profiles.ListAsync()).FirstOrDefault(p => p.Id == profileId)
                     ?? throw new NotFoundException("Perfil não encontrado.");

        foreach (var page in navigation.OpenPages)
        {
            try
            {
                await page.ViewModel.FlushPendingAsync();
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex);
            }
        }
        if (navigation.OpenPages.Any(p => p.ViewModel.InterceptsBack)
            && !await dialogs.ConfirmAsync("Descartar alterações?",
                "Uma ficha aberta tem alterações não salvas. Ao trocar de perfil, elas serão descartadas.",
                "Descartar e trocar", "Continuar editando"))
            return;

        if (await sessions.GetActiveAsync() is { Status: SessionStatus.InProgress } active)
        {
            var rest = timer.IsActive ? " O cronômetro de descanso será encerrado." : "";
            if (!await dialogs.ConfirmAsync("Trocar de perfil?",
                    $"O treino em andamento ({active.Name}) será pausado. Ele continua salvo e pode ser retomado quando você voltar a este perfil.{rest}",
                    "Trocar de perfil"))
                return;
        }

        if (target.HasPin)
        {
            await navigation.GoToAsync("ProfileUnlockPage", new Dictionary<string, object> { ["id"] = target.Id, ["mode"] = "switch" });
            return;
        }
        await session.ActivateAsync(target.Id);
        await EnterAsync();
    }

    /// <summary>Perfil de exemplo recém-criado (Início ou Configurações): oferece entrar nele.</summary>
    public async Task OfferSampleProfileAsync(Guid sampleProfileId)
    {
        if (await dialogs.ConfirmAsync("Perfil de exemplo criado",
                "Entrar no perfil de exemplo agora? Para voltar ao seu perfil, clique no perfil no alto do menu lateral.",
                "Entrar", "Agora não"))
            await SwitchToAsync(sampleProfileId);
        else
            await dialogs.ToastAsync("Perfil de exemplo criado");
    }

    /// <summary>Com um perfil ativo: tema e cronômetro dele e todas as telas fechadas, com o Início do perfil aberto.</summary>
    public async Task EnterAsync()
    {
        if (session.ProfileId is not { } profileId)
        {
            await RouteAsync();
            return;
        }
        var current = await settings.GetAsync();
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            ThemeHelper.Apply(current.Theme);
            timer.Restore(profileId);
            await navigation.ResetAsync();
            var gate = Gate;
            if (gate is null) return;
            gate.ViewModel.OnDisappearing();
            Gate = null;
            gate.Close();
        });
    }

    private async Task RouteAsync()
    {
        var start = await session.GetStartAsync();
        switch (start.Step)
        {
            case ProfileStartStep.CreateFirstProfile:
                await ShowGateAsync("ProfileEditPage", ("mode", "first"));
                break;
            case ProfileStartStep.ChooseProfile:
                await ShowChooserAsync();
                break;
            case ProfileStartStep.Unlock:
                await ShowGateAsync("ProfileUnlockPage", ("id", start.Profile!.Id), ("mode", "start"));
                break;
            default:
                await session.ActivateAsync(start.Profile!.Id);
                await EnterAsync();
                break;
        }
    }

    /// <summary>
    /// Mostra uma tela de abertura na janela inteira. As telas do perfil anterior, se houver, são fechadas: não há
    /// como voltar a elas sem entrar de novo num perfil.
    /// </summary>
    private Task ShowGateAsync(string route, params (string Key, object Value)[] parameters) =>
        MainThread.InvokeOnMainThreadAsync(() =>
        {
            navigation.CloseAll();
            var entry = navigation.CreatePage(route, parameters.ToDictionary(p => p.Key, p => p.Value));
            var previous = Gate;
            previous?.ViewModel.OnDisappearing();
            Gate = entry;
            _ = entry.AppearAsync();
            previous?.Close();
        });
}
