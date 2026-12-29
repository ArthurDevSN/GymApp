using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

/// <summary>
/// Configurações. Tema, unidades, cronômetro e feedback são do perfil em uso; backup e dados de exemplo valem para o
/// aparelho (o backup leva todos os perfis).
/// </summary>
public sealed partial class SettingsViewModel(
    AppServices services,
    SettingsService settings,
    CsvExportService csv,
    SampleDataService samples,
    BackupFlow backups,
    ProfileSession profileSession,
    ProfileFlow profileFlow,
    NotificationPermissionService notifications,
    SyncFlow syncFlow,
    SyncOptions syncOptions) : BaseViewModel(services)
{
    private static readonly ThemePreference[] Themes = [ThemePreference.Dark, ThemePreference.Light, ThemePreference.System];
    private static readonly int[] RestOptions = [30, 45, 60, 75, 90, 105, 120, 150, 180, 240, 300];
    private static readonly decimal[] IncrementOptions = [0.5m, 1m, 1.25m, 2m, 2.5m, 5m];
    private bool _loading;

    public IReadOnlyList<string> ThemeNames { get; } = ["Escuro (padrão)", "Claro", "Seguir o sistema"];
    public IReadOnlyList<string> UnitNames { get; } = ["Quilogramas (kg)", "Libras (lb)"];
    public IReadOnlyList<string> RestNames { get; } = RestOptions.Select(s => Labels.Duration(s)).ToList();
    public IReadOnlyList<string> IncrementNames { get; } = IncrementOptions.Select(i => $"{Labels.Number(i)} kg").ToList();
    public IReadOnlyList<string> FirstDayNames { get; } = ["Segunda-feira", "Domingo"];

    /// <summary>Perfil em uso (toque: lista de perfis).</summary>
    [ObservableProperty] public partial ProfileBadge? Profile { get; set; }

    [ObservableProperty] public partial int ThemeIndex { get; set; }
    [ObservableProperty] public partial int UnitIndex { get; set; }
    [ObservableProperty] public partial int RestIndex { get; set; }
    [ObservableProperty] public partial int IncrementIndex { get; set; }
    [ObservableProperty] public partial int FirstDayIndex { get; set; }
    [ObservableProperty] public partial bool AutoStartRestTimer { get; set; }
    [ObservableProperty] public partial bool SoundEnabled { get; set; }
    [ObservableProperty] public partial bool VibrationEnabled { get; set; }
    [ObservableProperty] public partial bool NotificationsEnabled { get; set; }
    [ObservableProperty] public partial bool HapticsEnabled { get; set; }
    [ObservableProperty] public partial bool KeepScreenOn { get; set; }
    [ObservableProperty] public partial bool ShowRpe { get; set; }
    [ObservableProperty] public partial bool ShowRir { get; set; }
    [ObservableProperty] public partial string LastBackupText { get; set; } = "";
    [ObservableProperty] public partial bool HasSampleData { get; set; }
    [ObservableProperty] public partial bool ShowLoadSample { get; set; }

    /// <summary>A sincronização entre aparelhos existe nesta versão do app e neste aparelho.</summary>
    public bool IsSyncAvailable => syncFlow.IsAvailable;

    /// <summary>"100% offline" só no build sem sincronização (sem a permissão de internet).</summary>
    public string PrivacyRowText => syncOptions.IsConfigured ? "Privacidade" : "Privacidade · 100% offline";

    public string VersionText => $"GymTrack {AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})";

    protected override async Task LoadAsync()
    {
        _loading = true;
        try
        {
            settings.Invalidate();
            var s = await settings.GetAsync();
            var device = await settings.GetDeviceAsync();
            Profile = profileSession.Active is { } profile ? ProfileBadge.From(profile) : null;
            ThemeIndex = Math.Max(0, Array.IndexOf(Themes, s.Theme));
            UnitIndex = s.WeightUnit == WeightUnit.Lb ? 1 : 0;
            RestIndex = NearestIndex(RestOptions, s.DefaultRestSeconds);
            IncrementIndex = Math.Max(0, Array.IndexOf(IncrementOptions, s.WeightIncrementKg));
            FirstDayIndex = s.FirstDayOfWeek == DayOfWeek.Sunday ? 1 : 0;
            AutoStartRestTimer = s.AutoStartRestTimer;
            SoundEnabled = s.SoundEnabled;
            VibrationEnabled = s.VibrationEnabled;
            NotificationsEnabled = s.NotificationsEnabled;
            HapticsEnabled = s.HapticsEnabled;
            KeepScreenOn = s.KeepScreenOn;
            ShowRpe = s.ShowRpe;
            ShowRir = s.ShowRir;
            LastBackupText = device.LastBackupAt is { } last
                ? $"Último backup: {Labels.Date(DateOnly.FromDateTime(last.ToLocalTime()))} às {Labels.Time(last)}"
                : "Nenhum backup realizado ainda. Recomendamos exportar periodicamente.";
            HasSampleData = await samples.HasSampleDataAsync();
            ShowLoadSample = !HasSampleData;
        }
        finally
        {
            _loading = false;
        }
    }

    private static int NearestIndex(int[] options, int value) =>
        Array.IndexOf(options, options.OrderBy(o => Math.Abs(o - value)).First());

    private void Update(Action<ProfileSettings> change)
    {
        if (_loading) return;
        _ = RunAsync(() => settings.UpdateAsync(change), showBusy: false);
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        var theme = Themes[value];
        ThemeHelper.Apply(theme);
        Update(s => s.Theme = theme);
    }

    partial void OnUnitIndexChanged(int value) => Update(s => s.WeightUnit = value == 1 ? WeightUnit.Lb : WeightUnit.Kg);
    partial void OnRestIndexChanged(int value) { if (value >= 0) Update(s => s.DefaultRestSeconds = RestOptions[value]); }
    partial void OnIncrementIndexChanged(int value) { if (value >= 0) Update(s => s.WeightIncrementKg = IncrementOptions[value]); }
    partial void OnFirstDayIndexChanged(int value) => Update(s => s.FirstDayOfWeek = value == 1 ? DayOfWeek.Sunday : DayOfWeek.Monday);
    partial void OnAutoStartRestTimerChanged(bool value) => Update(s => s.AutoStartRestTimer = value);
    partial void OnSoundEnabledChanged(bool value) => Update(s => s.SoundEnabled = value);
    partial void OnVibrationEnabledChanged(bool value) => Update(s => s.VibrationEnabled = value);
    partial void OnHapticsEnabledChanged(bool value) => Update(s => s.HapticsEnabled = value);
    partial void OnKeepScreenOnChanged(bool value) => Update(s => s.KeepScreenOn = value);
    partial void OnShowRpeChanged(bool value) => Update(s => s.ShowRpe = value);
    partial void OnShowRirChanged(bool value) => Update(s => s.ShowRir = value);

    partial void OnNotificationsEnabledChanged(bool value)
    {
        if (_loading) return;
        Update(s => s.NotificationsEnabled = value);
        if (value)
        {
            _ = MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (!await notifications.EnsureAsync())
                    await Dialogs.AlertAsync("Notificações bloqueadas",
                        DeviceInfo.Platform == DevicePlatform.iOS
                            ? "Permita as notificações do GymTrack em Ajustes › Notificações para receber o aviso de fim do descanso."
                            : "Permita as notificações do GymTrack nas configurações do Android para ver o cronômetro na tela de bloqueio.");
            });
        }
    }

    [RelayCommand]
    private Task OpenProfiles() => Navigation.GoToAsync(nameof(ProfilesPage));

    [RelayCommand]
    private Task OpenProfileSummary() => Navigation.GoToAsync(nameof(ProfileSummaryPage));

    [RelayCommand]
    private Task OpenDailyGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));

    [RelayCommand]
    private Task OpenHomeCustomize() => Navigation.GoToAsync(nameof(HomeCustomizePage));

    [RelayCommand]
    private Task OpenReminders() => Navigation.GoToAsync(nameof(RemindersPage));

    [RelayCommand]
    private Task OpenCalculators() => Navigation.GoToAsync(nameof(CalculatorsPage));

    [RelayCommand]
    private Task ExportBackup() => RunAsync(async () =>
    {
        await backups.ExportAsync();
        await LoadAsync();
    });

    [RelayCommand]
    private Task ExportCsv() => RunAsync(async () =>
        await ShareCsvAsync(await csv.BuildCsvAsync(), "gymtrack-historico", "Histórico de treinos (CSV)"));

    [RelayCommand]
    private Task ExportWeightCsv() => RunAsync(async () =>
        await ShareCsvAsync(await csv.BuildWeightCsvAsync(), "gymtrack-peso", "Histórico de peso (CSV)"));

    [RelayCommand]
    private Task ExportFoodCsv() => RunAsync(async () =>
        await ShareCsvAsync(await csv.BuildFoodCsvAsync(), "gymtrack-alimentacao", "Diário alimentar (CSV)"));

    [RelayCommand]
    private Task ExportWaterCsv() => RunAsync(async () =>
        await ShareCsvAsync(await csv.BuildWaterCsvAsync(), "gymtrack-agua", "Registros de água (CSV)"));

    private Task ShareCsvAsync(string content, string name, string title) => backups.ShareCsvAsync(content, name, title);

    /// <summary>A restauração troca todos os perfis: a abertura do app recomeça (perfil, PIN, tema e cronômetro).</summary>
    [RelayCommand]
    private Task RestoreBackup() => RunAsync(async () =>
    {
        if (!await backups.RestoreAsync()) return;
        await Dialogs.AlertAsync("Backup restaurado", "Seus dados foram restaurados com sucesso.");
        await profileFlow.RestartAsync();
    });

    [RelayCommand]
    private Task LoadSample() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Carregar dados de exemplo?",
                $"Cria o “{SampleDataService.SampleProfileName}”, separado do seu, com um programa ABC e 8 semanas de treinos e pesagens fictícios. Seus dados reais não são alterados.",
                "Carregar"))
            return;
        var sampleProfileId = await samples.LoadAsync();
        profileFlow.RefreshReminders();
        HasSampleData = true;
        ShowLoadSample = false;
        await profileFlow.OfferSampleProfileAsync(sampleProfileId);
    });

    [RelayCommand]
    private Task RemoveSample() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Remover dados de exemplo?",
                $"O “{SampleDataService.SampleProfileName}” e os programas e treinos de exemplo serão apagados. Seus dados reais permanecem intactos.",
                "Remover"))
            return;
        var before = profileSession.ProfileId;
        await samples.RemoveAsync();
        profileFlow.RefreshReminders();
        await Dialogs.ToastAsync("Dados de exemplo removidos");
        // Removido o perfil de exemplo em uso: o app entra no perfil usado antes dele (ou pede o PIN).
        if (profileSession.ProfileId != before)
        {
            await profileFlow.ContinueAfterProfileChangeAsync();
            return;
        }
        HasSampleData = false;
        ShowLoadSample = true;
    });

    [RelayCommand]
    private Task ShowLicenses() => Dialogs.AlertAsync("Licenças e créditos",
        "• Fonte Inter — SIL Open Font License 1.1 (The Inter Project Authors), também embutida nos relatórios em PDF\n" +
        "• Material Design Icons — Apache 2.0 (Pictogrammers)\n" +
        "• .NET MAUI, EF Core, Microsoft.Data.Sqlite, CommunityToolkit — MIT\n" +
        "• SQLite — domínio público · SQLitePCLRaw — Apache 2.0\n" +
        "• LiveCharts2 — MIT · SkiaSharp — MIT\n\n" +
        "Imagens dos exercícios: ilustrações do Everkinetic (everkinetic.com, Greg Priday) sob CC BY-SA 4.0 e fotos/ilustrações do " +
        "Wikimedia Commons (CC BY, CC BY-SA, CC0 ou domínio público), todas adaptadas (recorte e cores; as do Everkinetic também em GIF, " +
        "alternando os quadros de início e fim do movimento publicados pelo autor) e redistribuídas sob a mesma licença. " +
        "O autor e a licença de cada uma aparecem na tela do exercício; a lista completa acompanha o código-fonte (docs/licenses). " +
        "Exercícios sem imagem livre verificada usam placeholders próprios do GymTrack. Imagens importadas por você pertencem a você.");

    [RelayCommand]
    private Task OpenSync() => Navigation.GoToAsync(nameof(SyncPage));

    [RelayCommand]
    private Task ShowPrivacy() => Dialogs.AlertAsync("Privacidade", syncOptions.IsConfigured
        ? "O GymTrack funciona por inteiro sem internet: não exige cadastro, login nem assinatura, e não possui telemetria nem publicidade. " +
          "Seus dados ficam neste aparelho e só saem dele quando você exporta um backup ou CSV, ou quando liga a sincronização entre aparelhos num perfil.\n\n" +
          SyncText.Privacy + "\n\n" +
          "Dados de saúde só são lidos se você ligar a integração em Evolução › Atividade › Integrações, e só as categorias que você escolher. " +
          "Os lembretes são opcionais e agendados no próprio aparelho, sem nenhum servidor."
        : "O GymTrack funciona 100% offline: não exige cadastro, login, assinatura ou internet, e não possui telemetria nem publicidade. " +
          "O aplicativo nem solicita permissão de acesso à internet. Seus dados ficam apenas neste aparelho e só saem dele quando você exporta um backup ou CSV. " +
          "Dados de saúde só são lidos se você ligar a integração em Evolução › Atividade › Integrações, e só as categorias que você escolher. " +
          "Os lembretes são opcionais e agendados no próprio aparelho, sem nenhum servidor.");
}

public sealed partial class ImageViewerViewModel(AppServices services) : BaseViewModel(services), IQueryAttributable
{
    [ObservableProperty] public partial ImageSource? Image { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Caption { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var path = query.TryGetValue("path", out var p) ? p as string : null;
        var group = query.TryGetValue("group", out var g) && g is int gi && gi > 0 ? gi : MuscleGroupIds.FullBody;
        Image = MediaImage.Animated(string.IsNullOrWhiteSpace(path) ? null : path, group);
        Title = query.TryGetValue("title", out var t) ? t as string ?? "" : "";
        Caption = query.TryGetValue("caption", out var c) ? c as string ?? "" : "";
    }

    [RelayCommand]
    private Task Close() => Navigation.GoBackAsync();
}
