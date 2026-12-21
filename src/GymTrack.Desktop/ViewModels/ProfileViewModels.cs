using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Infrastructure.Persistence;

namespace GymTrack.Desktop.ViewModels;

/// <summary>Avatar (iniciais ou foto) e nome do perfil, para o menu lateral e as configurações.</summary>
public sealed record ProfileBadge(string Name, string Initials, Bitmap? Photo)
{
    public bool HasPhoto => Photo is not null;

    public string FirstName => Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? Name;

    public static ProfileBadge From(ProfileSummary profile) =>
        new(profile.Name, profile.Initials, MediaImage.Optional(profile.PhotoPath));
}

/// <summary>Perfil na lista de perfis e no menu de troca do menu lateral.</summary>
public sealed class ProfileItem(ProfileSummary summary, ICommand tap)
{
    public ProfileSummary Summary { get; } = summary;
    public Guid Id => Summary.Id;
    public string Name => Summary.Name;
    public string Initials => Summary.Initials;
    public Bitmap? Photo { get; } = MediaImage.Optional(summary.PhotoPath);
    public bool HasPhoto => Photo is not null;
    public bool IsActive => Summary.IsActive;
    public bool HasPin => Summary.HasPin;
    public string Details { get; } = DetailsOf(summary);
    public ICommand TapCommand { get; } = tap;

    private static string DetailsOf(ProfileSummary p)
    {
        var parts = new List<string>
        {
            p.IsActive ? "Em uso agora"
            : p.LastUsedAt is { } used ? $"Usado em {Labels.Date(DateOnly.FromDateTime(used.ToLocalTime()))}"
            : "Ainda não usado"
        };
        if (p.IsSample) parts.Add("dados de exemplo");
        if (p.HasPin) parts.Add("protegido por PIN");
        return string.Join(" · ", parts);
    }
}

/// <summary>Tela de abertura: abre o banco e decide o perfil. Se o banco não abrir, mostra o erro e as saídas possíveis.</summary>
public sealed partial class StartViewModel(AppServices services, ProfileFlow flow, DatabaseInitializer database) : BaseViewModel(services)
{
    private string? _backupPath;

    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorTitle { get; set; } = "";
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    [ObservableProperty] public partial bool CanRestoreCopy { get; set; }

    /// <summary>Falha de atualização não se resolve tentando de novo: só restaurando a cópia (ou com uma nova versão).</summary>
    [ObservableProperty] public partial bool CanRetry { get; set; }

    protected override Task LoadAsync()
    {
        HasError = false;
        return flow.StartAsync();
    }

    protected override Task OnStartupFailedAsync(Exception ex)
    {
        HasError = true;
        CanRetry = ex is not DatabaseUpgradeException;
        if (ex is DatabaseUpgradeException upgrade)
        {
            _backupPath = upgrade.BackupPath;
            CanRestoreCopy = _backupPath is not null && File.Exists(_backupPath);
            ErrorTitle = "Não foi possível atualizar seus dados";
            ErrorMessage = $"{upgrade.Message} O GymTrack não abriu o banco para não arriscar seus treinos" +
                           (CanRestoreCopy
                               ? ": eles estão guardados na cópia feita antes da atualização. Restaure a cópia para tentar de novo. Se o erro continuar, aguarde uma nova versão do app, sem desinstalar nem apagar a pasta de dados."
                               : ". Aguarde uma nova versão do app, sem desinstalar nem apagar a pasta de dados.");
        }
        else
        {
            CanRestoreCopy = false;
            ErrorTitle = "Erro ao iniciar";
            ErrorMessage = $"Não foi possível abrir o banco de dados: {ex.Message}";
        }
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Retry() => OnAppearingAsync();

    [RelayCommand]
    private Task RestoreCopy() => RunAsync(async () =>
    {
        if (_backupPath is null) return;
        if (!await Dialogs.ConfirmAsync("Restaurar a cópia?",
                "Os dados voltam ao estado de antes da atualização e o GymTrack tenta atualizar de novo. O banco que falhou fica guardado na pasta de dados, para análise.",
                "Restaurar"))
            return;
        await database.RestorePreMigrationBackupAsync(_backupPath);
        await OnAppearingAsync();
    });

    [RelayCommand]
    private void OpenDataFolder() => DesktopPaths.OpenFolder(DesktopPaths.DataDirectory);
}

/// <summary>
/// Lista de perfis. No app aberto: trocar, editar o perfil em uso e adicionar. Na abertura ("Quem vai treinar?"):
/// entrar no perfil clicado.
/// </summary>
public sealed partial class ProfilesViewModel(AppServices services, ProfileService profiles, ProfileFlow flow)
    : BaseViewModel(services), IQueryAttributable
{
    private bool _loading;

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle), nameof(PageSubtitle), nameof(HeaderBackCommand))]
    public partial bool IsChooser { get; set; }

    [ObservableProperty] public partial bool AskOnStart { get; set; }

    public string PageTitle => IsChooser ? "Quem vai treinar?" : "Perfis";

    public string PageSubtitle => IsChooser
        ? "Escolha o seu perfil. Cada perfil tem os próprios treinos, histórico, recordes e preferências."
        : "Troque de perfil, edite o perfil em uso ou adicione outro";

    /// <summary>Na abertura não há para onde voltar.</summary>
    public ICommand? HeaderBackCommand => IsChooser ? null : BackCommand;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        IsChooser = query.TryGetValue("mode", out var mode) && mode as string == "choose";

    protected override async Task LoadAsync()
    {
        var list = await profiles.ListAsync();
        var device = await Services.Settings.GetDeviceAsync();
        _loading = true;
        try
        {
            Profiles.Clear();
            foreach (var profile in list.OrderByDescending(p => p.IsActive).ThenBy(p => p.IsSample)
                         .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                Profiles.Add(new ProfileItem(profile, OpenCommand));
            AskOnStart = device.AskProfileOnStart;
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnAskOnStartChanged(bool value)
    {
        if (_loading) return;
        _ = RunAsync(() => Services.Settings.UpdateDeviceAsync(d => d.AskProfileOnStart = value), showBusy: false);
    }

    [RelayCommand]
    private Task Open(ProfileItem? item) => item is null ? Task.CompletedTask : RunAsync(async () =>
    {
        if (IsChooser) await flow.OpenFromChooserAsync(item.Summary);
        else if (item.IsActive) await Navigation.GoToAsync(nameof(ProfileEditPage), Params(("id", item.Id)));
        else await flow.SwitchToAsync(item.Id);
    });

    [RelayCommand]
    private Task Add() => IsChooser
        ? flow.ShowCreateFromChooserAsync()
        : Navigation.GoToAsync(nameof(ProfileEditPage), Params(("mode", "create")));
}

/// <summary>
/// Criar ou editar um perfil. Modos: "first" (primeiro perfil do app), "chooser" (novo perfil na abertura),
/// "create" (novo perfil com o app aberto) e edição do perfil em uso (com foto, PIN e exclusão).
/// </summary>
public sealed partial class ProfileEditViewModel(
    AppServices services,
    ProfileService profiles,
    ProfileSession session,
    ProfileFlow flow,
    BackupFlow backups,
    FileDialogService files,
    BodyMeasurementService body) : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private static readonly BiologicalSex[] Sexes = [BiologicalSex.NotInformed, BiologicalSex.Female, BiologicalSex.Male];

    private static readonly BodyGoal[] Goals = [.. Labels.BodyGoalChoices];
    private static readonly ExperienceLevel[] Experiences = [.. Labels.ExperienceChoices];
    private static readonly WeightUnit[] Units = [.. Labels.UnitChoices];

    private enum PinAction { Set, Change, Remove }

    private Guid? _id;
    private string _mode = "create";
    private string _savedName = "";
    private bool _loaded;
    private bool _unitReady;
    private PinAction _pinAction;

    public IReadOnlyList<string> SexNames { get; } = Sexes.Select(Labels.Sex).ToList();
    public IReadOnlyList<string> GoalNames { get; } = Goals.Select(Labels.BodyGoalName).ToList();
    public IReadOnlyList<string> ExperienceNames { get; } = Experiences.Select(Labels.Experience).ToList();
    public IReadOnlyList<string> UnitNames { get; } = Units.Select(Labels.UnitName).ToList();
    public DateTime MinBirthDate { get; } = new(1900, 1, 1);
    public DateTime MaxBirthDate { get; } = DateTime.Today;
    public int NameMaxLength => Domain.Entities.Profile.NameMaxLength;
    public int PinMaxLength => PinHasher.MaxPinLength;

    [ObservableProperty] public partial string PageTitle { get; set; } = "Novo perfil";
    [ObservableProperty] public partial string Intro { get; set; } = "";
    [ObservableProperty] public partial bool IsGate { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HeaderBackCommand))] public partial bool IsFirstProfile { get; set; }
    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial string SaveText { get; set; } = "Criar perfil";

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Initials { get; set; } = "";
    [ObservableProperty] public partial Bitmap? Photo { get; set; }
    [ObservableProperty] public partial bool HasPhoto { get; set; }
    [ObservableProperty] public partial bool HasBirthDate { get; set; }
    [ObservableProperty] public partial DateTime? BirthDate { get; set; } = DateTime.Today.AddYears(-30);
    [ObservableProperty] public partial int SexIndex { get; set; }
    [ObservableProperty] public partial string HeightText { get; set; } = "";
    [ObservableProperty] public partial int GoalIndex { get; set; }
    [ObservableProperty] public partial int ExperienceIndex { get; set; }

    /// <summary>Unidade de peso do perfil (a mesma de Configurações). No perfil novo, vale também para o peso inicial.</summary>
    [ObservableProperty] public partial int UnitIndex { get; set; }

    /// <summary>Peso inicial (novo perfil): vira o primeiro registro de peso, na unidade escolhida.</summary>
    [ObservableProperty] public partial string WeightText { get; set; } = "";
    [ObservableProperty] public partial string WeightLabel { get; set; } = "PESO";

    /// <summary>Perfil em edição: o peso é um histórico, registrado na própria tela (Evolução › Corpo).</summary>
    [ObservableProperty] public partial string LatestWeightText { get; set; } = "";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPinButtons))] public partial bool CanUsePin { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PinStatus), nameof(CanSetPin))] public partial bool HasPin { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPinButtons))] public partial bool IsPinFormVisible { get; set; }
    [ObservableProperty] public partial bool PinFormAsksCurrent { get; set; }
    [ObservableProperty] public partial bool PinFormAsksNew { get; set; }
    [ObservableProperty] public partial string PinFormTitle { get; set; } = "";
    [ObservableProperty] public partial string PinFormAction { get; set; } = "";
    [ObservableProperty] public partial string CurrentPin { get; set; } = "";
    [ObservableProperty] public partial string NewPin { get; set; } = "";
    [ObservableProperty] public partial string ConfirmPin { get; set; } = "";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDeleteButton))] public partial bool CanDelete { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDeleteButton))] public partial bool IsDeleteFormVisible { get; set; }
    [ObservableProperty] public partial string DeleteSummary { get; set; } = "";
    [ObservableProperty] public partial string DeleteNameHint { get; set; } = "";
    [ObservableProperty] public partial string DeleteName { get; set; } = "";
    [ObservableProperty] public partial string DeletePin { get; set; } = "";

    public string PinStatus => HasPin
        ? "O PIN é pedido ao abrir o app e ao entrar neste perfil. Ele protege as telas, não o arquivo do banco."
        : "Sem PIN: qualquer pessoa com acesso a este computador entra neste perfil.";

    public bool ShowPinButtons => CanUsePin && !IsPinFormVisible;
    public bool CanSetPin => !HasPin;
    public bool ShowDeleteButton => CanDelete && !IsDeleteFormVisible;

    /// <summary>Novo perfil a partir da lista da abertura (o botão "Voltar" fica na tela).</summary>
    [ObservableProperty] public partial bool CanGoBackToChooser { get; set; }

    /// <summary>No primeiro perfil do app não há para onde voltar.</summary>
    public ICommand? HeaderBackCommand => IsFirstProfile ? null : BackCommand;

    /// <summary>Novo perfil a partir da lista da abertura: voltar (Esc) retorna à lista.</summary>
    public override bool InterceptsBack => _mode == "chooser";

    public override Task RequestBackAsync() => _mode == "chooser" ? flow.ShowChooserAsync() : Navigation.GoBackAsync();

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _id = id == Guid.Empty ? null : id;
        _mode = _id is not null ? "edit" : query.TryGetValue("mode", out var mode) && mode is string m ? m : "create";
        IsEditing = _mode == "edit";
        IsGate = _mode is "first" or "chooser";
        IsFirstProfile = _mode == "first";
        CanGoBackToChooser = _mode == "chooser";
        PageTitle = _mode switch
        {
            "edit" => "Editar perfil",
            "first" => "Bem-vindo ao GymTrack",
            _ => "Novo perfil"
        };
        Intro = _mode switch
        {
            "first" => "Crie o seu perfil para começar. Só o nome é obrigatório: o resto pode ficar para depois.",
            "edit" => "",
            _ => "Cada perfil tem os próprios treinos, histórico, recordes e preferências. A biblioteca de exercícios é compartilhada."
        };
        SaveText = _mode switch
        {
            "edit" => "Salvar",
            "first" => "Criar perfil e começar",
            _ => "Criar perfil"
        };
    }

    private WeightUnit SelectedUnit => Units[Math.Clamp(UnitIndex, 0, Units.Length - 1)];

    partial void OnUnitIndexChanged(int value) => WeightLabel = $"PESO ({UnitConverter.Symbol(SelectedUnit).ToUpperInvariant()})";

    protected override async Task LoadAsync()
    {
        if (!_unitReady)
        {
            // Perfil novo: começa com a unidade do perfil em uso (ou kg, na primeira abertura).
            _unitReady = true;
            UnitIndex = Math.Max(0, Array.IndexOf(Units, Unit));
            OnUnitIndexChanged(UnitIndex);
        }
        if (IsEditing)
            LatestWeightText = await body.GetLatestWeightAsync() is { WeightKg: { } kg } latest
                ? $"Último peso: {Labels.Weight(kg, Unit)} em {Labels.Date(latest.Date)}."
                : "Nenhum peso registrado ainda.";
        // A foto escolhida e os campos digitados não são descartados quando a tela reaparece.
        if (_loaded || _id is not { } id) return;
        var profile = await profiles.GetAsync(id) ?? throw new NotFoundException("Perfil não encontrado.");
        _loaded = true;
        _savedName = profile.Name;
        Name = profile.Name;
        Initials = profile.Initials;
        SetPhoto(profile.PhotoPath);
        HasBirthDate = profile.BirthDate is not null;
        BirthDate = profile.BirthDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today.AddYears(-30);
        SexIndex = Math.Max(0, Array.IndexOf(Sexes, profile.BiologicalSex));
        HeightText = profile.HeightCm is { } height ? NumberParser.Format(height) : "";
        GoalIndex = Math.Max(0, Array.IndexOf(Goals, profile.Goal));
        ExperienceIndex = Math.Max(0, Array.IndexOf(Experiences, profile.ExperienceLevel));
        UnitIndex = Math.Max(0, Array.IndexOf(Units, (await Services.Settings.GetAsync()).WeightUnit));
        CanUsePin = !profile.IsSample;
        HasPin = profile.HasPin;
        CanDelete = (await profiles.ListAsync()).Count > 1;
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var input = BuildInput();
        switch (_mode)
        {
            case "edit":
                await profiles.UpdateAsync(_id!.Value, input);
                Services.Haptics.Success();
                await Dialogs.ToastAsync("Perfil salvo");
                await Navigation.GoBackAsync();
                break;
            case "create":
                var created = await profiles.CreateAsync(input, ParseInitialWeight());
                if (await Dialogs.ConfirmAsync("Perfil criado", $"Entrar no perfil “{input.Name.Trim()}” agora?", "Entrar", "Agora não"))
                    await flow.SwitchToAsync(created);
                if (session.ProfileId != created) await Navigation.GoBackAsync();
                break;
            default:
                var id = await profiles.CreateAsync(input, ParseInitialWeight());
                await session.ActivateAsync(id);
                await flow.EnterAsync();
                break;
        }
    });

    private ProfileInput BuildInput()
    {
        decimal? height = null;
        if (!string.IsNullOrWhiteSpace(HeightText))
            height = NumberParser.ParseDecimal(HeightText) ?? throw new ValidationException(["Informe a altura em centímetros (ex.: 172)."]);
        return new ProfileInput(
            Name,
            HasBirthDate && BirthDate is { } birth ? DateOnly.FromDateTime(birth) : null,
            Sexes[Math.Clamp(SexIndex, 0, Sexes.Length - 1)],
            height,
            Goals[Math.Clamp(GoalIndex, 0, Goals.Length - 1)],
            Experiences[Math.Clamp(ExperienceIndex, 0, Experiences.Length - 1)],
            SelectedUnit);
    }

    private decimal? ParseInitialWeight() =>
        string.IsNullOrWhiteSpace(WeightText)
            ? null
            : NumberParser.WeightToKg(WeightText, SelectedUnit)
              ?? throw new ValidationException([$"Informe o peso em {UnitConverter.Symbol(SelectedUnit)} (ex.: 72,5)."]);

    [RelayCommand]
    private Task RegisterWeight() => Navigation.GoToAsync(nameof(WeightEntryPage));

    [RelayCommand]
    private Task OpenSummary() => Navigation.GoToAsync(nameof(ProfileSummaryPage));

    [RelayCommand]
    private Task OpenGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));

    /// <summary>Primeiro uso: quem troca de computador restaura o backup do anterior ou do celular (com todos os perfis).</summary>
    [RelayCommand]
    private Task RestoreBackup() => RunAsync(async () =>
    {
        if (!await backups.RestoreAsync()) return;
        await Dialogs.AlertAsync("Backup restaurado", "Seus dados foram restaurados com sucesso.");
        await flow.RestartAsync();
    });

    // ---------- Foto ----------

    [RelayCommand]
    private Task PickPhoto() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        var picked = await files.PickImageAsync("Escolha a foto do perfil", maxSide: 800);
        if (picked is not { } image) return;
        await using (image.Content)
            await profiles.SetPhotoAsync(id, image.Content, image.Extension);
        SetPhoto((await profiles.GetAsync(id))?.PhotoPath);
    });

    [RelayCommand]
    private Task RemovePhoto() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        await profiles.RemovePhotoAsync(id);
        SetPhoto(null);
    });

    private void SetPhoto(string? path)
    {
        Photo = MediaImage.Optional(path, 400);
        HasPhoto = Photo is not null;
    }

    // ---------- PIN ----------

    [RelayCommand]
    private void StartSetPin() => ShowPinForm(PinAction.Set);

    [RelayCommand]
    private void StartChangePin() => ShowPinForm(PinAction.Change);

    [RelayCommand]
    private void StartRemovePin() => ShowPinForm(PinAction.Remove);

    [RelayCommand]
    private void CancelPin() => HidePinForm();

    private void ShowPinForm(PinAction action)
    {
        _pinAction = action;
        CurrentPin = NewPin = ConfirmPin = "";
        PinFormAsksCurrent = action != PinAction.Set;
        PinFormAsksNew = action != PinAction.Remove;
        PinFormTitle = action switch
        {
            PinAction.Set => $"Novo PIN ({PinHasher.MinPinLength} a {PinHasher.MaxPinLength} números)",
            PinAction.Change => $"Trocar o PIN ({PinHasher.MinPinLength} a {PinHasher.MaxPinLength} números)",
            _ => "Remover o PIN"
        };
        PinFormAction = action switch
        {
            PinAction.Set => "Salvar PIN",
            PinAction.Change => "Trocar PIN",
            _ => "Remover PIN"
        };
        IsDeleteFormVisible = false;
        IsPinFormVisible = true;
    }

    private void HidePinForm()
    {
        IsPinFormVisible = false;
        CurrentPin = NewPin = ConfirmPin = "";
    }

    [RelayCommand]
    private Task SavePin() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        if (_pinAction == PinAction.Remove)
        {
            await profiles.RemovePinAsync(id, CurrentPin);
            HidePinForm();
            HasPin = false;
            await Dialogs.ToastAsync("PIN removido");
            return;
        }
        if (NewPin != ConfirmPin) throw new ValidationException(["Os dois PINs digitados são diferentes."]);
        var result = await profiles.SetPinAsync(id, NewPin, PinFormAsksCurrent ? CurrentPin : null);
        HidePinForm();
        HasPin = true;
        await ShowRecoveryCodeAsync(result.RecoveryCode);
    });

    private async Task ShowRecoveryCodeAsync(string code)
    {
        if (await Dialogs.ConfirmAsync("Anote o código de recuperação",
                $"{code}\n\nSe você esquecer o PIN, este código entra no perfil e remove o PIN. Ele aparece só agora: anote-o e guarde-o fora do computador.",
                "Copiar código", "Já anotei"))
        {
            await Clipboard.Default.SetTextAsync(code);
            await Dialogs.ToastAsync("Código copiado");
        }
    }

    // ---------- Exclusão (D4: definitiva, com backup oferecido antes, nome digitado e PIN) ----------

    [RelayCommand]
    private Task StartDelete() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        const string backupFirst = "Fazer backup antes";
        const string skipBackup = "Continuar sem backup";
        var choice = await Dialogs.ChooseAsync($"Excluir o perfil “{_savedName}”?", [backupFirst, skipBackup]);
        if (choice is null || (choice == backupFirst && !await backups.ExportAsync())) return;

        var counts = await profiles.CountDataAsync(id);
        DeleteSummary = OverviewText.DeleteSummary(counts, "computador");
        DeleteNameHint = $"Digite “{_savedName}” para confirmar";
        DeleteName = DeletePin = "";
        IsPinFormVisible = false;
        IsDeleteFormVisible = true;
    });

    [RelayCommand]
    private void CancelDelete()
    {
        IsDeleteFormVisible = false;
        DeleteName = DeletePin = "";
    }

    [RelayCommand]
    private Task ConfirmDelete() => RunAsync(async () =>
    {
        if (_id is not { } id) return;
        await profiles.DeleteAsync(id, DeleteName, HasPin ? DeletePin : null);
        await Dialogs.ToastAsync("Perfil excluído");
        await flow.ContinueAfterProfileChangeAsync();
    });
}

/// <summary>
/// Desbloqueio por PIN: na abertura do app ("start") ou ao trocar para um perfil com PIN ("switch"). O código de
/// recuperação entra no perfil e remove o PIN. Depois de 5 erros, a espera dobra a cada erro (até 5 min).
/// No computador o PIN é digitado num campo mascarado (Enter entra).
/// </summary>
public sealed partial class ProfileUnlockViewModel(AppServices services, ProfileSession session, ProfileService profiles, ProfileFlow flow)
    : BaseViewModel(services), IQueryAttributable
{
    private const string Prompt = "Digite o PIN para entrar";
    private Guid _id;
    private CancellationTokenSource? _lockout;

    public int PinMaxLength => PinHasher.MaxPinLength;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Initials { get; set; } = "";
    [ObservableProperty] public partial Bitmap? Photo { get; set; }
    [ObservableProperty] public partial bool HasPhoto { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = Prompt;
    [ObservableProperty] public partial bool IsError { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanType))] public partial bool IsLocked { get; set; }
    [ObservableProperty] public partial string Pin { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HeaderBackCommand))] public partial bool IsSwitching { get; set; }
    [ObservableProperty] public partial bool CanChooseOther { get; set; }

    public bool CanType => !IsLocked;

    /// <summary>Na troca de perfil, voltar desiste da troca; na abertura não há para onde voltar.</summary>
    public ICommand? HeaderBackCommand => IsSwitching ? BackCommand : null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _id = GetGuid(query, "id");
        IsSwitching = query.TryGetValue("mode", out var mode) && mode as string == "switch";
    }

    protected override async Task LoadAsync()
    {
        var list = await profiles.ListAsync();
        var profile = list.FirstOrDefault(p => p.Id == _id) ?? throw new NotFoundException("Perfil não encontrado.");
        Name = profile.Name;
        Initials = profile.Initials;
        Photo = MediaImage.Optional(profile.PhotoPath, 400);
        HasPhoto = Photo is not null;
        CanChooseOther = !IsSwitching && list.Count > 1;
        Pin = "";
    }

    public override void OnDisappearing()
    {
        _lockout?.Cancel();
        Pin = "";
    }

    partial void OnPinChanged(string value)
    {
        // Só números, no máximo o tamanho do PIN.
        var digits = new string(value.Where(char.IsAsciiDigit).Take(PinHasher.MaxPinLength).ToArray());
        if (digits != value)
        {
            Pin = digits;
            return;
        }
        if (IsError && !IsLocked && digits.Length > 0)
        {
            IsError = false;
            Message = Prompt;
        }
    }

    [RelayCommand]
    private Task Submit() => RunAsync(async () =>
    {
        if (IsLocked) return;
        if (Pin.Length < PinHasher.MinPinLength)
        {
            ShowError($"O PIN tem de {PinHasher.MinPinLength} a {PinHasher.MaxPinLength} números.");
            return;
        }
        var result = await session.ActivateAsync(_id, Pin);
        Pin = "";
        if (result.Success) await flow.EnterAsync();
        else if (result.RetryAfter is { } wait) StartLockout(wait);
        else ShowError("PIN incorreto. Tente de novo.");
    });

    [RelayCommand]
    private Task ForgotPin() => RunAsync(async () =>
    {
        if (IsLocked) return;
        var code = await Dialogs.PromptAsync("Esqueci o PIN",
            "Digite o código de recuperação mostrado quando o PIN foi criado. O PIN será removido e você poderá criar outro em Editar perfil.",
            accept: "Entrar", maxLength: 20, placeholder: "XXXX-XXXX-XXXX");
        if (string.IsNullOrWhiteSpace(code)) return;
        var result = await session.UnlockWithRecoveryCodeAsync(_id, code);
        if (result.Success)
        {
            await Dialogs.AlertAsync("PIN removido",
                "Você entrou com o código de recuperação e o PIN deste perfil foi removido. Para proteger o perfil de novo, defina um PIN em Editar perfil.");
            await flow.EnterAsync();
        }
        else if (result.RetryAfter is { } wait) StartLockout(wait);
        else ShowError("Código de recuperação incorreto.");
    });

    /// <summary>Na abertura: escolher outro perfil. Na troca: desistir e voltar.</summary>
    [RelayCommand]
    private Task ChooseOther() => IsSwitching ? Navigation.GoBackAsync() : flow.ShowChooserAsync();

    private void ShowError(string message)
    {
        IsError = true;
        Message = message;
    }

    private void StartLockout(TimeSpan wait)
    {
        _lockout?.Cancel();
        var cts = _lockout = new CancellationTokenSource();
        var until = DateTime.UtcNow + wait;
        IsLocked = true;
        IsError = true;
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                await MainThread.InvokeOnMainThreadAsync(() =>
                    Message = $"Muitas tentativas. Tente de novo em {Labels.Duration((int)Math.Ceiling(left.TotalSeconds))}.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                IsLocked = false;
                IsError = false;
                Message = Prompt;
            });
        });
    }
}
