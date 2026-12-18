using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Common;
using GymTrack.Application.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Domain.Common;

namespace GymTrack.Desktop.ViewModels;

/// <summary>Item do menu lateral.</summary>
public sealed partial class NavItem(AppSection section, string label, string icon, string shortcut) : ObservableObject
{
    public AppSection Section { get; } = section;
    public string Label { get; } = label;
    public string Icon { get; } = icon;
    public string Shortcut { get; } = shortcut;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>
/// Janela principal: menu lateral (com o perfil em uso no alto), tela atual, diálogos e cronômetro de descanso sempre
/// visível. Sem perfil ativo, a tela de abertura (criar, escolher ou desbloquear o perfil) ocupa a janela inteira.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly ProfileSession _session;
    private readonly ProfileService _profiles;

    public MainWindowViewModel(NavigationService navigation, DialogService dialogs, RestTimerService restTimer,
        ProfileFlow flow, ProfileSession session, ProfileService profiles)
    {
        Navigation = navigation;
        Dialogs = dialogs;
        RestTimer = restTimer;
        Flow = flow;
        _session = session;
        _profiles = profiles;
        MainItems =
        [
            new NavItem(AppSection.Home, "Início", Icons.Home, Shortcut("1")),
            new NavItem(AppSection.Programs, "Meus treinos", Icons.Programs, Shortcut("2")),
            new NavItem(AppSection.Exercises, "Exercícios", Icons.Dumbbell, Shortcut("3")),
            new NavItem(AppSection.History, "Histórico", Icons.History, Shortcut("4")),
            new NavItem(AppSection.Progress, "Evolução", Icons.Chart, Shortcut("5"))
        ];
        SettingsItem = new NavItem(AppSection.Settings, "Configurações", Icons.CogOutline, Shortcut(","));
        Navigation.PropertyChanged += OnNavigationChanged;
        RestTimer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RestTimerService.IsActive)) OnPropertyChanged(nameof(ShowSidebarTimer));
        };
        Flow.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ProfileFlow.Gate)) return;
            OnPropertyChanged(nameof(HasGate));
            OnPropertyChanged(nameof(ToastMargin));
        };
        // Troca, saída ou edição do perfil (pode vir de uma thread de segundo plano).
        _session.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateProfile);
        UpdateSelection();
        UpdateProfile();
    }

    public ProfileFlow Flow { get; }

    /// <summary>Sem perfil ativo: a tela de abertura ocupa a janela e o menu lateral some.</summary>
    public bool HasGate => Flow.Gate is not null;

    /// <summary>Avisos centralizados na área da tela (à direita do menu lateral, quando ele aparece).</summary>
    public Thickness ToastMargin => HasGate ? new Thickness(0, 0, 0, 28) : new Thickness(232, 0, 0, 28);

    /// <summary>Perfil em uso, no alto do menu lateral.</summary>
    [ObservableProperty] public partial ProfileBadge? Profile { get; private set; }

    /// <summary>Outros perfis do menu de troca (carregados ao abrir o menu).</summary>
    public ObservableCollection<ProfileItem> OtherProfiles { get; } = [];

    [ObservableProperty] public partial bool HasOtherProfiles { get; private set; }

    /// <summary>Janela aberta: tela inicial (abre o banco) e, em seguida, o perfil.</summary>
    public Task OpenAsync() => Flow.OpenAsync();

    /// <summary>Menu do perfil: lista os outros perfis para trocar com um clique.</summary>
    public async Task LoadProfileMenuAsync()
    {
        try
        {
            var list = await _profiles.ListAsync();
            OtherProfiles.Clear();
            foreach (var profile in list.Where(p => !p.IsActive).OrderBy(p => p.IsSample)
                         .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                OtherProfiles.Add(new ProfileItem(profile, SwitchProfileCommand));
            HasOtherProfiles = OtherProfiles.Count > 0;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    [RelayCommand]
    private Task SwitchProfile(ProfileItem? item) => item is null ? Task.CompletedTask : RunAsync(() => Flow.SwitchToAsync(item.Id));

    [RelayCommand]
    private Task OpenProfiles() => RunAsync(() => Navigation.GoToAsync("//settings/ProfilesPage"));

    [RelayCommand]
    private Task EditProfile() => _session.ProfileId is { } id
        ? RunAsync(() => Navigation.GoToAsync("//settings/ProfileEditPage", new Dictionary<string, object> { ["id"] = id }))
        : Task.CompletedTask;

    /// <summary>Perfil do menu lateral; a lista de troca já fica pronta para quando o menu abrir.</summary>
    private void UpdateProfile()
    {
        Profile = _session.Active is { } active ? ProfileBadge.From(active) : null;
        if (Profile is not null)
        {
            _ = LoadProfileMenuAsync();
            return;
        }
        OtherProfiles.Clear();
        HasOtherProfiles = false;
    }

    /// <summary>Erros de regra viram avisos (como nas telas); os inesperados também vão para o registro de erros.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (DomainException ex)
        {
            await Dialogs.AlertAsync("Atenção", ex.Message);
        }
        catch (NotFoundException ex)
        {
            await Dialogs.AlertAsync("Não encontrado", ex.Message);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await Dialogs.AlertAsync("Algo deu errado", ex.Message);
        }
    }

    /// <summary>O mini cronômetro do menu some na tela do treino, que já mostra o cronômetro completo.</summary>
    public bool ShowSidebarTimer => RestTimer.IsActive && Navigation.Current?.Route != "SessionPage";

    public NavigationService Navigation { get; }
    public DialogService Dialogs { get; }
    public RestTimerService RestTimer { get; }
    public ObservableCollection<NavItem> MainItems { get; }
    public NavItem SettingsItem { get; }

    /// <summary>Texto do atalho de teclado: ⌘ no macOS, Ctrl nos demais.</summary>
    public static string Shortcut(string key) => OperatingSystem.IsMacOS() ? $"⌘{key}" : $"Ctrl+{key}";

    public string VersionText => $"Versão {AppStartup.AppVersion} · dados só neste computador";

    [RelayCommand]
    private Task Select(NavItem item) => Navigation.SelectSectionAsync(item.Section);

    /// <summary>Grava o que está pendente e confirma alterações não salvas. Falso mantém a janela aberta.</summary>
    public async Task<bool> PrepareToCloseAsync()
    {
        foreach (var page in Navigation.OpenPages)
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
        foreach (var page in Navigation.OpenPages)
        {
            if (!await page.ViewModel.ConfirmLeaveAsync()) return false;
        }
        return true;
    }

    public Task SelectSectionAsync(AppSection section) => Navigation.SelectSectionAsync(section);

    [RelayCommand]
    private void ToggleRestPause() => RestTimer.TogglePause();

    [RelayCommand]
    private void AddRest() => RestTimer.Add(15);

    [RelayCommand]
    private void SkipRest() => RestTimer.Cancel();

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NavigationService.Section) or nameof(NavigationService.Current)) UpdateSelection();
        if (e.PropertyName == nameof(NavigationService.Current)) OnPropertyChanged(nameof(ShowSidebarTimer));
    }

    private void UpdateSelection()
    {
        foreach (var item in MainItems) item.IsSelected = item.Section == Navigation.Section;
        SettingsItem.IsSelected = Navigation.Section == AppSection.Settings;
    }
}
