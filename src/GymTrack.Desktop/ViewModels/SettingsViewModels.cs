using System.Text;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;

namespace GymTrack.Desktop.ViewModels;

/// <summary>
/// Configurações da versão para computador. As preferências ficam no mesmo banco do app (e viajam no backup);
/// opções exclusivas do celular (vibração, tela ligada) não aparecem aqui, mas são preservadas.
/// </summary>
public sealed partial class SettingsViewModel(
    AppServices services,
    SettingsService settings,
    IBackupService backup,
    CsvExportService csv,
    SampleDataService samples,
    FileDialogService files,
    RestTimerService timer) : BaseViewModel(services)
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

    [ObservableProperty] public partial int ThemeIndex { get; set; }
    [ObservableProperty] public partial int UnitIndex { get; set; }
    [ObservableProperty] public partial int RestIndex { get; set; }
    [ObservableProperty] public partial int IncrementIndex { get; set; }
    [ObservableProperty] public partial int FirstDayIndex { get; set; }
    [ObservableProperty] public partial bool AutoStartRestTimer { get; set; }
    [ObservableProperty] public partial bool SoundEnabled { get; set; }
    [ObservableProperty] public partial bool NotificationsEnabled { get; set; }
    [ObservableProperty] public partial bool ShowRpe { get; set; }
    [ObservableProperty] public partial bool ShowRir { get; set; }
    [ObservableProperty] public partial string LastBackupText { get; set; } = "";
    [ObservableProperty] public partial bool HasSampleData { get; set; }
    [ObservableProperty] public partial bool ShowLoadSample { get; set; }

    public string VersionText => $"GymTrack para computador {AppStartup.AppVersion}";
    public string DataFolderText => DesktopPaths.DataDirectory;

    protected override async Task LoadAsync()
    {
        _loading = true;
        try
        {
            settings.Invalidate();
            var s = await settings.GetAsync();
            ThemeIndex = Math.Max(0, Array.IndexOf(Themes, s.Theme));
            UnitIndex = s.WeightUnit == WeightUnit.Lb ? 1 : 0;
            RestIndex = NearestIndex(RestOptions, s.DefaultRestSeconds);
            IncrementIndex = Math.Max(0, Array.IndexOf(IncrementOptions, s.WeightIncrementKg));
            FirstDayIndex = s.FirstDayOfWeek == DayOfWeek.Sunday ? 1 : 0;
            AutoStartRestTimer = s.AutoStartRestTimer;
            SoundEnabled = s.SoundEnabled;
            NotificationsEnabled = s.NotificationsEnabled;
            ShowRpe = s.ShowRpe;
            ShowRir = s.ShowRir;
            LastBackupText = s.LastBackupAt is { } last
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

    private void Update(Action<UserSettings> change)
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
    partial void OnNotificationsEnabledChanged(bool value) => Update(s => s.NotificationsEnabled = value);
    partial void OnShowRpeChanged(bool value) => Update(s => s.ShowRpe = value);
    partial void OnShowRirChanged(bool value) => Update(s => s.ShowRir = value);

    [RelayCommand]
    private void TestSound() => AlertSound.Play();

    [RelayCommand]
    private Task ExportBackup() => RunAsync(async () =>
    {
        var saved = await files.SaveGeneratedAsync($"gymtrack-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            "Salvar backup do GymTrack", "Backup do GymTrack", ".zip",
            folder => backup.CreateBackupAsync(folder));
        if (saved is null) return;
        await LoadAsync();
        await Dialogs.AlertAsync("Backup salvo",
            $"Arquivo salvo em:\n{saved}\n\nGuarde uma cópia fora deste computador (pen drive, nuvem...) para maior segurança. " +
            "O mesmo arquivo pode ser restaurado no GymTrack do celular.");
    });

    [RelayCommand]
    private Task ExportCsv() => RunAsync(async () =>
    {
        var saved = await files.SaveGeneratedAsync($"gymtrack-historico-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            "Exportar histórico (CSV)", "Planilha CSV", ".csv",
            async folder =>
            {
                var content = await csv.BuildCsvAsync();
                var path = Path.Combine(folder, "historico.csv");
                await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                return path;
            });
        if (saved is not null) await Dialogs.ToastAsync("Histórico exportado em CSV", longDuration: true);
    });

    [RelayCommand]
    private Task RestoreBackup() => RunAsync(async () =>
    {
        var local = await files.OpenCopyAsync("Selecione o backup do GymTrack (.zip)", "Backup do GymTrack", ".zip");
        if (local is null) return;
        try
        {
            var info = await backup.InspectAsync(local);
            var created = info.CreatedAtUtc.ToLocalTime();
            var message =
                $"Backup de {created:dd/MM/yyyy HH:mm} (app {info.AppVersion}).\n\n" +
                $"• {info.Programs} programa(s) e {info.Templates} ficha(s)\n" +
                $"• {info.Sessions} treino(s) e {info.Sets} série(s)\n" +
                $"• {info.Exercises} exercício(s) e {info.MediaFiles} imagem(ns)\n\n" +
                "TODOS os dados atuais serão substituídos. Antes disso, um backup de segurança automático dos dados atuais será criado neste computador.";
            if (!await Dialogs.ConfirmAsync("Restaurar backup?", message, "Substituir dados", "Cancelar")) return;

            timer.Cancel();
            await backup.RestoreAsync(local);
            MediaImage.ClearCache();
            settings.Invalidate();
            var restored = await settings.GetAsync();
            ThemeHelper.Apply(restored.Theme);
            await Dialogs.AlertAsync("Backup restaurado", "Seus dados foram restaurados com sucesso.");
            await Navigation.ResetAsync();
        }
        finally
        {
            try { File.Delete(local); }
            catch (IOException) { /* temporário */ }
        }
    });

    [RelayCommand]
    private void OpenDataFolder() => DesktopPaths.OpenFolder(DesktopPaths.DataDirectory);

    [RelayCommand]
    private Task LoadSample() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Carregar dados de exemplo?",
                "Cria um programa ABC de exemplo com 8 semanas de treinos fictícios. Seus dados reais não são alterados.", "Carregar"))
            return;
        await samples.LoadAsync();
        HasSampleData = true;
        ShowLoadSample = false;
        await Dialogs.ToastAsync("Dados de exemplo carregados");
    });

    [RelayCommand]
    private Task RemoveSample() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Remover dados de exemplo?",
                "O programa de exemplo e seus treinos serão apagados. Seus dados reais permanecem intactos.", "Remover"))
            return;
        await samples.RemoveAsync();
        HasSampleData = false;
        ShowLoadSample = true;
        await Dialogs.ToastAsync("Dados de exemplo removidos");
    });

    [RelayCommand]
    private Task ShowLicenses() => Dialogs.AlertAsync("Licenças e créditos",
        "• Fonte Inter — SIL Open Font License 1.1 (The Inter Project Authors)\n" +
        "• Material Design Icons — Apache 2.0 (Pictogrammers)\n" +
        "• Avalonia UI, EF Core, Microsoft.Data.Sqlite, CommunityToolkit.Mvvm — MIT\n" +
        "• SQLite — domínio público · SQLitePCLRaw — Apache 2.0\n" +
        "• LiveCharts2, SkiaSharp e HarfBuzzSharp — MIT\n\n" +
        "Imagens dos exercícios: ilustrações do Everkinetic (everkinetic.com, Greg Priday) sob CC BY-SA 4.0 e fotos/ilustrações do " +
        "Wikimedia Commons (CC BY, CC BY-SA, CC0 ou domínio público), todas adaptadas (recorte e cores; as do Everkinetic também em GIF, " +
        "alternando os quadros de início e fim do movimento publicados pelo autor) e redistribuídas sob a mesma licença. " +
        "O autor e a licença de cada uma aparecem na tela do exercício; a lista completa está na pasta \"licencas\" que acompanha o programa. " +
        "Exercícios sem imagem livre verificada usam placeholders próprios do GymTrack. Imagens escolhidas por você pertencem a você.");

    [RelayCommand]
    private Task ShowPrivacy() => Dialogs.AlertAsync("Privacidade",
        "O GymTrack funciona 100% offline: não exige cadastro, login, assinatura ou internet, e não possui telemetria nem publicidade. " +
        "Seus dados ficam apenas neste computador, na pasta de dados do app, e só saem dele quando você exporta um backup ou CSV.");
}

public sealed partial class ImageViewerViewModel(AppServices services) : BaseViewModel(services), IQueryAttributable
{
    [ObservableProperty] public partial Bitmap? Image { get; set; }
    [ObservableProperty] public partial GifAnimation? Animation { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Caption { get; set; } = "";
    [ObservableProperty] public partial bool HasCaption { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var path = query.TryGetValue("path", out var p) ? p as string : null;
        var group = query.TryGetValue("group", out var g) && g is int gi && gi > 0 ? gi : MuscleGroupIds.FullBody;
        Image = MediaImage.FromFile(MediaImage.FullPath(path)) ?? MediaImage.Large(null, group);
        Animation = MediaImage.Animation(path);
        Title = query.TryGetValue("title", out var t) ? t as string ?? "" : "";
        Caption = query.TryGetValue("caption", out var c) ? c as string ?? "" : "";
        HasCaption = !string.IsNullOrWhiteSpace(Caption);
    }

    [RelayCommand]
    private Task Close() => Navigation.GoBackAsync();
}
