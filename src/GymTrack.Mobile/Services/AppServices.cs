using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using GymTrack.Application.Services;

namespace GymTrack.Mobile.Services;

public interface INavigationService
{
    Task GoToAsync(string route, IDictionary<string, object>? parameters = null);
    Task GoBackAsync(IDictionary<string, object>? parameters = null);
}

public sealed class NavigationService : INavigationService
{
    public Task GoToAsync(string route, IDictionary<string, object>? parameters = null) =>
        MainThread.InvokeOnMainThreadAsync(() => parameters is null
            ? Shell.Current.GoToAsync(route)
            : Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters(parameters)));

    public Task GoBackAsync(IDictionary<string, object>? parameters = null) => GoToAsync("..", parameters);
}

public interface IDialogService
{
    Task AlertAsync(string title, string message, string ok = "OK");
    Task<bool> ConfirmAsync(string title, string message, string accept = "Confirmar", string cancel = "Cancelar");
    Task<string?> ChooseAsync(string title, IEnumerable<string> options, string cancel = "Cancelar", string? destructive = null);
    Task<string?> PromptAsync(string title, string message, string initialValue = "", string accept = "OK", Keyboard? keyboard = null, int maxLength = 100, string placeholder = "");
    Task ToastAsync(string message, bool longDuration = false);
}

public sealed class DialogService : IDialogService
{
    private static Page Page => Shell.Current?.CurrentPage ?? Microsoft.Maui.Controls.Application.Current!.Windows[0].Page!;

    public Task AlertAsync(string title, string message, string ok = "OK") =>
        MainThread.InvokeOnMainThreadAsync(() => Page.DisplayAlertAsync(title, message, ok));

    public Task<bool> ConfirmAsync(string title, string message, string accept = "Confirmar", string cancel = "Cancelar") =>
        MainThread.InvokeOnMainThreadAsync(() => Page.DisplayAlertAsync(title, message, accept, cancel));

    public async Task<string?> ChooseAsync(string title, IEnumerable<string> options, string cancel = "Cancelar", string? destructive = null)
    {
        var result = await MainThread.InvokeOnMainThreadAsync(() => Page.DisplayActionSheetAsync(title, cancel, destructive, options.ToArray()));
        return result == cancel ? null : result;
    }

    public Task<string?> PromptAsync(string title, string message, string initialValue = "", string accept = "OK", Keyboard? keyboard = null, int maxLength = 100, string placeholder = "") =>
        MainThread.InvokeOnMainThreadAsync(() => Page.DisplayPromptAsync(title, message, accept, "Cancelar", placeholder, maxLength, keyboard ?? Keyboard.Text, initialValue));

    public Task ToastAsync(string message, bool longDuration = false) =>
        MainThread.InvokeOnMainThreadAsync(() => Toast.Make(message, longDuration ? ToastDuration.Long : ToastDuration.Short, 14).Show());
}

/// <summary>Feedback tátil opcional (respeita a configuração do usuário).</summary>
public sealed class HapticsService(SettingsService settings)
{
    public void Tap()
    {
        if (!settings.Current.HapticsEnabled) return;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
        catch { /* dispositivo sem suporte */ }
    }

    public void Success()
    {
        if (!settings.Current.HapticsEnabled) return;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
        catch { /* dispositivo sem suporte */ }
    }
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
