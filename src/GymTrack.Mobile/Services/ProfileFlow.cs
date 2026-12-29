using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Sync;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.Services;

/// <summary>
/// Abertura e troca de perfil no celular. Decide a primeira tela (criar o primeiro perfil, escolher o perfil ou
/// digitar o PIN) e, ao entrar num perfil, aplica o tema dele, restaura o cronômetro dele, troca a janela por um
/// AppShell novo (o Início do perfil, com todas as pilhas vazias), atualiza a atividade da plataforma de saúde e a agenda
/// dos lembretes e sincroniza, se a sincronização entre aparelhos estiver ligada no perfil.
/// </summary>
public sealed class ProfileFlow(
    IServiceProvider services,
    ProfileSession session,
    ProfileService profiles,
    SessionService sessions,
    SettingsService settings,
    RestTimerService timer,
    HealthFlow health,
    ReminderScheduler reminders,
    SyncFlow sync,
    INavigationService navigation,
    IDialogService dialogs)
{
    private static Window? Window => Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();

    /// <summary>
    /// Abertura do app (tela inicial, já com o banco aberto). Uma janela nova com o processo ainda vivo também é uma
    /// abertura: o app sai do perfil para que o PIN, se houver, seja pedido de novo.
    /// </summary>
    public async Task StartAsync()
    {
        if (session.ProfileId is not null) await session.SignOutAsync();
        // Depois de restaurar um backup, a agenda dos lembretes passa a ser a dos perfis restaurados.
        reminders.RequestRefresh();
        await RouteAsync();
    }

    /// <summary>Depois de restaurar um backup: os perfis mudaram, então a abertura recomeça do zero.</summary>
    public Task RestartAsync() => StartAsync();

    /// <summary>
    /// Refaz a agenda dos lembretes depois de criar ou renomear um perfil, ligar ou tirar o PIN ou carregar e remover o
    /// exemplo: o texto dos avisos depende do nome, do PIN e de quantos perfis há no aparelho.
    /// </summary>
    public void RefreshReminders() => reminders.RequestRefresh();

    /// <summary>
    /// Depois de excluir o perfil ativo (ou o perfil de exemplo em uso): o serviço já entrou no perfil usado mais
    /// recentemente ou, se ele tiver PIN, saiu do perfil. Abre o Início dele ou a escolha e o desbloqueio.
    /// </summary>
    public Task ContinueAfterProfileChangeAsync()
    {
        // Os lembretes do perfil excluído saem da agenda mesmo que ninguém entre em outro perfil agora.
        reminders.RequestRefresh();
        return session.ProfileId is null ? RouteAsync() : EnterAsync();
    }

    /// <summary>Lista de perfis da abertura ("Perguntar o perfil ao abrir" ou "Trocar de perfil" no desbloqueio).</summary>
    public Task ShowChooserAsync() => ShowAsync<ProfilesPage>(("mode", "choose"));

    /// <summary>Novo perfil a partir da lista da abertura (o botão voltar retorna a ela).</summary>
    public Task ShowCreateFromChooserAsync() => ShowAsync<ProfileEditPage>(("mode", "chooser"));

    /// <summary>Perfil escolhido na lista da abertura: pede o PIN, se houver, e entra.</summary>
    public async Task OpenFromChooserAsync(ProfileSummary target)
    {
        if (target.HasPin && target.Id != session.ProfileId)
        {
            await ShowAsync<ProfileUnlockPage>(("id", target.Id), ("mode", "start"));
            return;
        }
        await session.ActivateAsync(target.Id);
        await EnterAsync();
    }

    /// <summary>
    /// Troca de perfil com o app aberto: confirma se há alterações não salvas (são descartadas) e treino em andamento
    /// (ele é pausado e continua salvo), pede o PIN do perfil escolhido, se houver, e abre o Início dele.
    /// </summary>
    public async Task SwitchToAsync(Guid profileId)
    {
        if (profileId == session.ProfileId) return;
        var target = (await profiles.ListAsync()).FirstOrDefault(p => p.Id == profileId)
                     ?? throw new NotFoundException("Perfil não encontrado.");

        if (await MainThread.InvokeOnMainThreadAsync(HasUnsavedChanges)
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
            await navigation.GoToAsync(nameof(ProfileUnlockPage), new Dictionary<string, object> { ["id"] = target.Id, ["mode"] = "switch" });
            return;
        }
        await session.ActivateAsync(target.Id);
        await EnterAsync();
    }

    /// <summary>Perfil de exemplo recém-criado (Início ou Configurações): oferece entrar nele.</summary>
    public async Task OfferSampleProfileAsync(Guid sampleProfileId)
    {
        if (await dialogs.ConfirmAsync("Perfil de exemplo criado",
                "Entrar no perfil de exemplo agora? Para voltar ao seu perfil, toque no avatar no Início.",
                "Entrar", "Agora não"))
            await SwitchToAsync(sampleProfileId);
        else
            await dialogs.ToastAsync("Perfil de exemplo criado");
    }

    /// <summary>Com um perfil ativo: tema e cronômetro dele e um AppShell novo, que abre no Início.</summary>
    public async Task EnterAsync()
    {
        if (session.ProfileId is not { } profileId)
        {
            await RouteAsync();
            return;
        }
        var current = await settings.GetAsync();
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            ThemeHelper.Apply(current.Theme);
            timer.Restore(profileId);
            SetPage(services.GetRequiredService<AppShell>());
        });
        // Atividade do Health Connect/app Saúde, se este perfil estiver ligado neste aparelho.
        health.RefreshInBackground();
        // Agenda dos lembretes de todos os perfis (o banco já está aberto).
        reminders.Start();
        // Sincronização entre aparelhos, se estiver ligada neste perfil (no máximo a cada 30 minutos).
        sync.SyncInBackground(SyncTrigger.AppOpen);
    }

    private async Task RouteAsync()
    {
        var start = await session.GetStartAsync();
        switch (start.Step)
        {
            case ProfileStartStep.CreateFirstProfile:
                await ShowAsync<ProfileEditPage>(("mode", "first"));
                break;
            case ProfileStartStep.ChooseProfile:
                await ShowChooserAsync();
                break;
            case ProfileStartStep.Unlock:
                await ShowAsync<ProfileUnlockPage>(("id", start.Profile!.Id), ("mode", "start"));
                break;
            default:
                await session.ActivateAsync(start.Profile!.Id);
                await EnterAsync();
                break;
        }
    }

    /// <summary>Alguma tela aberta, em qualquer aba, com alterações não salvas (ex.: ficha em edição).</summary>
    private static bool HasUnsavedChanges() =>
        Shell.Current is { } shell
        && shell.Items.SelectMany(item => item.Items).SelectMany(section => section.Stack)
            .Any(page => page?.BindingContext is ViewModels.BaseViewModel { InterceptsBack: true });

    /// <summary>Telas da abertura ficam sozinhas na janela (sem o Shell): não há como voltar ao perfil anterior.</summary>
    private Task ShowAsync<TPage>(params (string Key, object Value)[] parameters) where TPage : Page =>
        MainThread.InvokeOnMainThreadAsync(() =>
        {
            var page = services.GetRequiredService<TPage>();
            if (page.BindingContext is IQueryAttributable target)
                target.ApplyQueryAttributes(parameters.ToDictionary(p => p.Key, p => p.Value));
            SetPage(page);
        });

    private static void SetPage(Page page)
    {
        if (Window is { } window) window.Page = page;
    }
}
