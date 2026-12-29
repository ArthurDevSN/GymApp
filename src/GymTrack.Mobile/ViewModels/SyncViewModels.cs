using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Aparelho da conta na lista da tela da sincronização.</summary>
public sealed record SyncDeviceItem(Guid Id, string Label, string Details, bool CanRemove);

/// <summary>
/// Sincronização entre aparelhos do perfil ativo (docs/sincronizacao.md, seção 12): ligar com uma conta nova ou com a
/// chave de uma conta que já existe, ver e copiar a chave, sincronizar agora, aparelhos e espaço da conta, desligar e
/// excluir a conta. A chave só aparece quando a pessoa pede e nunca é gravada fora do cofre do aparelho.
/// </summary>
public sealed partial class SyncViewModel(AppServices services, SyncService sync, SyncFlow flow) : BaseViewModel(services)
{
    private const string HiddenKey = "••••-••••-••••-••••-••••-••••-••••";
    private AccountKey? _key;
    private ObservableCollection<ChipItem>? _joinModes;
    private bool _listening;

    public string Intro => SyncText.Intro;
    public string WhatSyncs => SyncText.WhatSyncs;
    public string WhatStays => SyncText.WhatStays;
    public string Triggers => SyncText.Triggers;
    public string KeyWarning => SyncText.KeyWarning;
    public string JoinNote => SyncText.JoinNote;
    public string RemoveDeviceExplanation => SyncText.RemoveDeviceExplanation;
    public string DeletePageNote => SyncText.DeletePageNote;
    public string AccountGoneTitle => SyncText.AccountGoneTitle;
    public string AccountGoneText => SyncText.AccountGone;
    public string DeletePageText => sync.DeletePageUri?.ToString() ?? "";
    public bool HasDeletePage => sync.DeletePageUri is not null;

    [ObservableProperty] public partial bool IsUnavailable { get; set; }
    [ObservableProperty] public partial bool IsNotAllowed { get; set; }
    [ObservableProperty] public partial string NotAllowedText { get; set; } = "";
    [ObservableProperty] public partial bool IsOn { get; set; }
    [ObservableProperty] public partial bool IsAccountGone { get; set; }

    /// <summary>Desligada ou com a conta excluída: mostra criar uma conta e entrar com uma chave.</summary>
    [ObservableProperty] public partial bool ShowSetup { get; set; }

    [ObservableProperty] public partial string LastSyncText { get; set; } = "";
    [ObservableProperty] public partial string ProblemText { get; set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; set; }
    [ObservableProperty] public partial string PendingText { get; set; } = "";
    [ObservableProperty] public partial bool HasPending { get; set; }
    [ObservableProperty] public partial bool IsQuotaFull { get; set; }
    [ObservableProperty] public partial bool IsFirstPull { get; set; }
    public string QuotaFullText => SyncText.QuotaFull;
    public string FirstPullText => SyncText.FirstPullNote;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial string LastResultText { get; set; } = "";
    [ObservableProperty] public partial bool HasLastResult { get; set; }

    [ObservableProperty] public partial bool HasKey { get; set; }
    [ObservableProperty] public partial bool IsKeyVisible { get; set; }

    /// <summary>Chave recém-criada: o aviso de guardá-la fica em destaque.</summary>
    [ObservableProperty] public partial bool IsNewKey { get; set; }

    [ObservableProperty] public partial string KeyText { get; set; } = HiddenKey;
    [ObservableProperty] public partial string KeySpoken { get; set; } = "Chave oculta";
    [ObservableProperty] public partial string ShowKeyText { get; set; } = "Mostrar a chave";

    [ObservableProperty] public partial string JoinKey { get; set; } = "";
    [ObservableProperty] public partial string JoinError { get; set; } = "";
    [ObservableProperty] public partial bool HasJoinError { get; set; }

    [ObservableProperty] public partial bool HasDevices { get; set; }
    [ObservableProperty] public partial string UsageText { get; set; } = "";

    public ObservableCollection<SyncDeviceItem> Devices { get; } = [];

    /// <summary>Quem vence quando o mesmo item mudou nos dois lados, até a primeira sincronização completa.</summary>
    public ObservableCollection<ChipItem> JoinModes => _joinModes ??= ChipItem.Create(SelectJoinModeCommand,
        (SyncText.KeepAccountOption, (int)SyncJoinMode.KeepAccount, true),
        (SyncText.KeepDeviceOption, (int)SyncJoinMode.KeepDevice, false));

    protected override async Task LoadAsync()
    {
        if (!_listening)
        {
            // Sincronização automática que terminou com a tela aberta: mostra o estado novo.
            _listening = true;
            flow.Finished += OnSyncFinished;
        }

        var status = await sync.GetStatusAsync();
        IsUnavailable = status.Kind == SyncStatusKind.Unavailable;
        IsNotAllowed = status.Kind == SyncStatusKind.NotAllowed;
        NotAllowedText = IsNotAllowed ? SyncText.SampleProfile : "";
        IsOn = status.Kind == SyncStatusKind.On;
        IsAccountGone = status.Kind == SyncStatusKind.AccountGone;
        ShowSetup = status.Kind is SyncStatusKind.Off or SyncStatusKind.AccountGone;

        LastSyncText = SyncText.LastSync(status.LastSyncAt);
        var problem = status.Problem == SyncProblem.None ? "" : SyncText.Problem(status.Problem);
        if (problem.Length > 0 && status.RetryAt is { } retry && retry > DateTime.UtcNow) problem += " " + SyncText.RetryAt(retry);
        ProblemText = problem;
        HasProblem = IsOn && problem.Length > 0;
        PendingText = SyncText.Pending(status.Outgoing, status.Waiting, status.Rejected);
        HasPending = IsOn && PendingText.Length > 0;
        IsQuotaFull = IsOn && status.QuotaFullAt is not null;
        IsFirstPull = IsOn && status.FirstPullPending;

        if (IsOn)
        {
            _key = await sync.GetKeyAsync();
            HasKey = _key is not null;
            if (!HasKey) IsKeyVisible = false;
            ShowKey();
        }
        else
        {
            ForgetKey();
            Devices.Clear();
            HasDevices = false;
            HasLastResult = false;
        }
    }

    public override void OnDisappearing()
    {
        // A chave volta a ficar oculta ao sair da tela.
        IsKeyVisible = false;
        IsNewKey = false;
        ShowKey();
        if (_listening)
        {
            _listening = false;
            flow.Finished -= OnSyncFinished;
        }
    }

    private void OnSyncFinished(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!IsSyncing) _ = RunAsync(LoadAsync, showBusy: false);
    });

    // ---------- Ligar ----------

    [RelayCommand]
    private Task CreateAccount() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Criar uma conta?", SyncText.CreateConfirm, "Criar conta")) return;
        _key = await sync.CreateAccountAsync();
        IsNewKey = true;
        IsKeyVisible = true;
        JoinKey = "";
        await LoadAsync();
        await SyncNowCoreAsync();
    });

    [RelayCommand]
    private void SelectJoinMode(ChipItem chip) => ChipItem.SelectOnly(JoinModes, chip);

    [RelayCommand]
    private Task Join() => RunAsync(async () =>
    {
        HasJoinError = false;
        if (!AccountKey.TryParse(JoinKey, out var key, out var error) || key is null)
        {
            JoinError = SyncText.KeyError(error);
            HasJoinError = true;
            return;
        }
        var mode = (SyncJoinMode)(JoinModes.FirstOrDefault(c => c.IsSelected)?.Value ?? (int)SyncJoinMode.KeepAccount);
        await sync.JoinAsync(key, mode);
        JoinKey = "";
        await LoadAsync();
        await SyncNowCoreAsync();
    });

    // ---------- Sincronizar ----------

    private bool CanSyncNow() => !IsSyncing;

    [RelayCommand(CanExecute = nameof(CanSyncNow))]
    private Task SyncNow() => RunAsync(SyncNowCoreAsync, showBusy: false);

    private async Task SyncNowCoreAsync()
    {
        if (IsSyncing) return;
        IsSyncing = true;
        HasLastResult = false;
        ProgressText = SyncText.Progress(new SyncProgress(SyncStage.Checking, 0, 0));
        try
        {
            var progress = new Progress<SyncProgress>(p => ProgressText = SyncText.Progress(p));
            if (await flow.SyncNowAsync(progress) is { } result)
            {
                LastResultText = SyncText.RunSummary(result);
                HasLastResult = true;
            }
        }
        finally
        {
            IsSyncing = false;
        }
        await LoadAsync();
    }

    // ---------- Chave ----------

    [RelayCommand]
    private void ToggleKey()
    {
        IsKeyVisible = HasKey && !IsKeyVisible;
        ShowKey();
    }

    [RelayCommand]
    private Task CopyKey() => RunAsync(async () =>
    {
        if (_key is null) return;
        await KeyClipboard.CopyAsync(_key.ToString());
        await Dialogs.ToastAsync("Chave copiada. Cole-a num lugar seguro.");
    }, showBusy: false);

    private void ShowKey()
    {
        var visible = IsKeyVisible && _key is not null;
        KeyText = visible ? _key!.ToString() : HiddenKey;
        KeySpoken = visible ? _key!.ToString() : "Chave oculta";
        ShowKeyText = visible ? "Ocultar a chave" : "Mostrar a chave";
    }

    private void ForgetKey()
    {
        _key = null;
        HasKey = false;
        IsKeyVisible = false;
        IsNewKey = false;
        ShowKey();
    }

    // ---------- Aparelhos ----------

    [RelayCommand]
    private async Task LoadDevices()
    {
        var loaded = await RunAsync(async () =>
        {
            var account = await sync.GetAccountAsync();
            UsageText = SyncText.Usage(account.BytesUsed, account.QuotaBytes, account.DocumentCount);
            Devices.Clear();
            foreach (var device in account.Devices.OrderByDescending(d => d.Current).ThenByDescending(d => d.LastSeenAt))
                Devices.Add(new SyncDeviceItem(device.Id, device.Label, SyncText.DeviceDetails(device), !device.Current));
            HasDevices = true;
        });
        // Conta excluída enquanto a tela estava aberta: o estado mudou.
        if (!loaded) await RunAsync(LoadAsync, showBusy: false);
    }

    [RelayCommand]
    private Task RemoveDevice(SyncDeviceItem device) => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Tirar da lista?", SyncText.RemoveDeviceConfirm(device.Label), "Tirar da lista")) return;
        await sync.RemoveDeviceAsync(device.Id);
        Devices.Remove(device);
        await Dialogs.ToastAsync("Aparelho tirado da lista");
    });

    // ---------- Desligar e excluir ----------

    [RelayCommand]
    private Task TurnOff() => RunAsync(async () =>
    {
        if (IsOn && !await Dialogs.ConfirmAsync("Desligar a sincronização?", SyncText.TurnOffConfirm, "Desligar")) return;
        await sync.TurnOffAsync();
        ForgetKey();
        await LoadAsync();
        await Dialogs.ToastAsync("Sincronização desligada neste perfil");
    });

    [RelayCommand]
    private Task DeleteAccount() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Excluir a conta?", SyncText.DeleteAccountConfirm, "Excluir a conta")) return;
        await sync.DeleteAccountAsync();
        ForgetKey();
        await LoadAsync();
        await Dialogs.ToastAsync("Conta excluída");
    });

    [RelayCommand]
    private Task OpenDeletePage() => RunAsync(async () =>
    {
        if (sync.DeletePageUri is not { } page) return;
        try
        {
            await Browser.Default.OpenAsync(page, BrowserLaunchMode.External);
        }
        catch (Exception ex)
        {
            // Sem navegador que abra o endereço: copia para a pessoa colar onde quiser.
            Debug.WriteLine($"Página de exclusão: {ex.GetType().Name}");
            await Clipboard.Default.SetTextAsync(page.ToString());
            await Dialogs.ToastAsync("Endereço da página copiado");
        }
    }, showBusy: false);
}
