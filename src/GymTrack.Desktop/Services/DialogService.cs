using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GymTrack.Desktop.Services;

public interface IDialogService
{
    Task AlertAsync(string title, string message, string ok = "OK");
    Task<bool> ConfirmAsync(string title, string message, string accept = "Confirmar", string cancel = "Cancelar");
    Task<string?> ChooseAsync(string title, IEnumerable<string> options, string cancel = "Cancelar", string? destructive = null);
    Task<string?> PromptAsync(string title, string message, string initialValue = "", string accept = "OK", Keyboard? keyboard = null, int maxLength = 100, string placeholder = "");
    Task ToastAsync(string message, bool longDuration = false);
}

public enum DialogKind
{
    Alert,
    Confirm,
    Choose,
    Prompt
}

/// <summary>Opção de um diálogo de escolha.</summary>
public sealed class DialogOption(string text, bool isDestructive, IRelayCommand<DialogOption> command)
{
    public string Text { get; } = text;
    public bool IsDestructive { get; } = isDestructive;
    public IRelayCommand<DialogOption> Command { get; } = command;
}

/// <summary>Diálogo exibido sobre a janela (mesma aparência nos três sistemas).</summary>
public sealed partial class DialogRequest : ObservableObject
{
    private readonly TaskCompletionSource<string?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DialogRequest(DialogKind kind, string title, string message)
    {
        Kind = kind;
        Title = title;
        Message = message;
    }

    public DialogKind Kind { get; }
    public string Title { get; }
    public string Message { get; }
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public string AcceptText { get; init; } = "OK";
    public string? CancelText { get; init; }
    public bool HasCancel => !string.IsNullOrEmpty(CancelText);
    public bool ShowAccept => Kind is not DialogKind.Choose;
    public bool IsPrompt => Kind == DialogKind.Prompt;
    public bool IsChoose => Kind == DialogKind.Choose;
    public bool IsDestructiveAccept { get; init; }
    public string Placeholder { get; init; } = "";
    public int MaxLength { get; init; } = 100;
    public bool IsNumeric { get; init; }
    public ObservableCollection<DialogOption> Options { get; } = [];

    [ObservableProperty] public partial string Input { get; set; } = "";

    public Task<string?> Completion => _completion.Task;

    [RelayCommand]
    private void Accept() => _completion.TrySetResult(Kind == DialogKind.Prompt ? Input : AcceptText);

    [RelayCommand]
    private void Cancel() => _completion.TrySetResult(null);

    public void Choose(DialogOption option) => _completion.TrySetResult(option.Text);

    partial void OnInputChanged(string value)
    {
        if (!IsNumeric || string.IsNullOrEmpty(value)) return;
        var filtered = new string(value.Where(c => char.IsDigit(c) || c is ',' or '.' or ':' or '-').ToArray());
        if (filtered != value) Input = filtered;
    }
}

/// <summary>Diálogos e avisos ("toasts") desenhados na própria janela. Um diálogo por vez, na ordem em que foram pedidos.</summary>
public sealed partial class DialogService : ObservableObject, IDialogService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _toastCts;

    [ObservableProperty] public partial DialogRequest? Current { get; private set; }
    [ObservableProperty] public partial string? Toast { get; private set; }

    public async Task AlertAsync(string title, string message, string ok = "OK") =>
        await ShowAsync(new DialogRequest(DialogKind.Alert, title, message) { AcceptText = ok });

    public async Task<bool> ConfirmAsync(string title, string message, string accept = "Confirmar", string cancel = "Cancelar")
    {
        var destructive = accept.StartsWith("Excluir", StringComparison.OrdinalIgnoreCase)
                          || accept.StartsWith("Descartar", StringComparison.OrdinalIgnoreCase)
                          || accept.StartsWith("Apagar", StringComparison.OrdinalIgnoreCase)
                          || accept.StartsWith("Remover", StringComparison.OrdinalIgnoreCase)
                          || accept.StartsWith("Substituir", StringComparison.OrdinalIgnoreCase);
        var result = await ShowAsync(new DialogRequest(DialogKind.Confirm, title, message)
        {
            AcceptText = accept,
            CancelText = cancel,
            IsDestructiveAccept = destructive
        });
        return result is not null;
    }

    public async Task<string?> ChooseAsync(string title, IEnumerable<string> options, string cancel = "Cancelar", string? destructive = null)
    {
        var request = new DialogRequest(DialogKind.Choose, title, "") { CancelText = cancel };
        var choose = new RelayCommand<DialogOption>(o => { if (o is not null) request.Choose(o); });
        foreach (var option in options) request.Options.Add(new DialogOption(option, false, choose));
        if (!string.IsNullOrEmpty(destructive)) request.Options.Add(new DialogOption(destructive, true, choose));
        return await ShowAsync(request);
    }

    public async Task<string?> PromptAsync(string title, string message, string initialValue = "", string accept = "OK", Keyboard? keyboard = null, int maxLength = 100, string placeholder = "")
    {
        var request = new DialogRequest(DialogKind.Prompt, title, message)
        {
            AcceptText = accept,
            CancelText = "Cancelar",
            Placeholder = placeholder,
            MaxLength = maxLength,
            IsNumeric = keyboard?.IsNumeric == true
        };
        request.Input = initialValue;
        return await ShowAsync(request);
    }

    public Task ToastAsync(string message, bool longDuration = false) => MainThread.InvokeOnMainThreadAsync(() =>
    {
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        Toast = message;
        _ = HideToastLaterAsync(longDuration ? 4000 : 2500, cts.Token);
    });

    private async Task HideToastLaterAsync(int milliseconds, CancellationToken token)
    {
        try
        {
            await Task.Delay(milliseconds, token);
            await MainThread.InvokeOnMainThreadAsync(() => { if (!token.IsCancellationRequested) Toast = null; });
        }
        catch (OperationCanceledException)
        {
            // substituído por outro aviso
        }
    }

    /// <summary>Esc fecha o diálogo aberto como "Cancelar" (ou "OK" num alerta).</summary>
    public bool TryCancelCurrent()
    {
        if (Current is not { } dialog) return false;
        if (dialog.Kind == DialogKind.Alert) dialog.AcceptCommand.Execute(null);
        else dialog.CancelCommand.Execute(null);
        return true;
    }

    private async Task<string?> ShowAsync(DialogRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => Current = request);
            return await request.Completion;
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => Current = null);
            _gate.Release();
        }
    }
}
