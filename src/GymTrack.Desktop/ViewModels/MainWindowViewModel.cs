using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;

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

/// <summary>Janela principal: menu lateral, tela atual, diálogos e cronômetro de descanso sempre visível.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(NavigationService navigation, DialogService dialogs, RestTimerService restTimer)
    {
        Navigation = navigation;
        Dialogs = dialogs;
        RestTimer = restTimer;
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
        UpdateSelection();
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
