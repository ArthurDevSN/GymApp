using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

public sealed partial class DashboardViewModel(
    AppServices services,
    DashboardService dashboard,
    SessionService sessions,
    SampleDataService samples,
    WorkoutLauncher launcher,
    ProfileSession profileSession,
    ProfileFlow profileFlow) : BaseViewModel(services)
{
    private static bool _recoveryPrompted;
    private Guid? _activeSessionId;
    private Guid? _activeProgramId;
    private Guid? _lastSessionId;

    /// <summary>Avatar do perfil ativo (toque: lista de perfis).</summary>
    [ObservableProperty] public partial ProfileBadge? Profile { get; set; }

    /// <summary>Aviso único, para quem atualizou o app: os dados viraram o "Perfil principal".</summary>
    [ObservableProperty] public partial bool ShowProfilesIntro { get; set; }

    [ObservableProperty] public partial bool HasPrograms { get; set; }
    /// <summary>Boas-vindas só depois de carregar (evita piscar o cartão antes dos dados chegarem).</summary>
    [ObservableProperty] public partial bool ShowWelcome { get; set; }
    [ObservableProperty] public partial bool HasActiveProgram { get; set; }
    [ObservableProperty] public partial bool HasActiveSession { get; set; }
    [ObservableProperty] public partial bool ShowNoActiveProgram { get; set; }
    [ObservableProperty] public partial string ActiveProgramName { get; set; } = "";
    [ObservableProperty] public partial string ActiveProgramDetails { get; set; } = "";
    [ObservableProperty] public partial TemplateCardItem? Suggested { get; set; }
    [ObservableProperty] public partial string ActiveSessionTitle { get; set; } = "";
    [ObservableProperty] public partial string ActiveSessionDetails { get; set; } = "";
    [ObservableProperty] public partial SessionCardItem? LastSession { get; set; }
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<HeatmapCell> Heatmap { get; set; } = [];
    [ObservableProperty] public partial DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;
    [ObservableProperty] public partial string StreakText { get; set; } = "";
    [ObservableProperty] public partial bool HasRecords { get; set; }
    [ObservableProperty] public partial bool HasTrends { get; set; }
    [ObservableProperty] public partial bool HasOtherTemplates { get; set; }

    public ObservableCollection<TemplateCardItem> Templates { get; } = [];
    public ObservableCollection<RecordItem> Records { get; } = [];
    public ObservableCollection<TrendItem> Trends { get; } = [];

    public string Greeting => DateTime.Now.Hour switch
    {
        < 12 => "Bom dia",
        < 18 => "Boa tarde",
        _ => "Boa noite"
    };

    public string TodayText => Labels.DateLong(DateOnly.FromDateTime(DateTime.Now));

    protected override async Task LoadAsync()
    {
        var data = await dashboard.GetAsync();
        var device = await Services.Settings.GetDeviceAsync();
        Profile = profileSession.Active is { } profile ? ProfileBadge.From(profile) : null;
        ShowProfilesIntro = device.ShowProfilesIntro;
        var unit = Unit;
        FirstDayOfWeek = Services.Settings.Current.FirstDayOfWeek;
        HasPrograms = data.HasAnyProgram;
        ShowWelcome = !data.HasAnyProgram;
        HasActiveProgram = data.ActiveProgram is not null;
        ShowNoActiveProgram = data.HasAnyProgram && data.ActiveProgram is null;
        _activeProgramId = data.ActiveProgram?.Id;

        Templates.Clear();
        Suggested = null;
        if (data.ActiveProgram is { } program)
        {
            ActiveProgramName = program.Name;
            var dates = program.StartDate is { } start
                ? program.EndDate is { } end ? $" · {Labels.DateShort(start)} – {Labels.DateShort(end)}" : $" · desde {Labels.DateShort(start)}"
                : "";
            ActiveProgramDetails = $"{Labels.Goal(program.Goal)} · {program.Templates.Count} ficha{(program.Templates.Count == 1 ? "" : "s")}{dates}";
            foreach (var t in program.Templates)
            {
                var item = TemplateCardItem.From(t, canStart: true, data.SuggestedTemplateId);
                if (item.IsSuggested) Suggested = item;
                else Templates.Add(item);
            }
        }
        HasOtherTemplates = Templates.Count > 0;

        HasActiveSession = data.ActiveSession is not null;
        _activeSessionId = data.ActiveSession?.Id;
        if (data.ActiveSession is { } active)
        {
            ActiveSessionTitle = active.Name;
            var status = active.Status == SessionStatus.Paused ? "Pausado" : $"Iniciado às {Labels.Time(active.StartedAt)}";
            ActiveSessionDetails = $"{status} · {active.CompletedSets} série{(active.CompletedSets == 1 ? "" : "s")} concluída{(active.CompletedSets == 1 ? "" : "s")}";
        }

        LastSession = data.LastSession is null ? null : SessionCardItem.From(data.LastSession, unit);
        _lastSessionId = data.LastSession?.Id;

        Stats =
        [
            new StatItem("Treinos na semana", data.SessionsThisWeek.ToString(), Icons.CalendarCheck),
            new StatItem("Treinos no mês", data.SessionsThisMonth.ToString(), Icons.Calendar),
            new StatItem("Tempo no mês", data.DurationThisMonthSeconds > 0 ? Labels.LongDuration(data.DurationThisMonthSeconds) : "0min", Icons.Clock),
            new StatItem("Volume no mês", Labels.Volume(data.VolumeThisMonthKg, unit), Icons.Weight)
        ];
        StreakText = data.CurrentStreakWeeks switch
        {
            0 => $"Tempo total treinado: {Labels.LongDuration(data.DurationAllTimeSeconds)}",
            1 => $"1 semana seguida com treinos · total {Labels.LongDuration(data.DurationAllTimeSeconds)}",
            var n => $"{n} semanas seguidas com treinos · total {Labels.LongDuration(data.DurationAllTimeSeconds)}"
        };
        Heatmap = data.Heatmap;

        Records.Clear();
        foreach (var r in data.RecentRecords) Records.Add(RecordItem.From(r, unit));
        HasRecords = Records.Count > 0;

        Trends.Clear();
        foreach (var t in data.LoadTrends) Trends.Add(TrendItem.From(t, unit));
        HasTrends = Trends.Count > 0;

        OnPropertyChanged(nameof(Greeting));
        OnPropertyChanged(nameof(TodayText));

        if (!_recoveryPrompted && data.ActiveSession is { } recovering)
        {
            _recoveryPrompted = true;
            await OfferRecoveryAsync(recovering);
        }
        _recoveryPrompted = true;
    }

    /// <summary>Recuperação de sessão após fechamento inesperado do aplicativo.</summary>
    private async Task OfferRecoveryAsync(ActiveSessionInfo active)
    {
        const string resume = "Retomar treino";
        const string finish = "Finalizar treino";
        const string discard = "Descartar treino";
        var choice = await Dialogs.ChooseAsync($"Você tem um treino em andamento: {active.Name}", [resume, finish], destructive: discard);
        if (choice == resume) await launcher.OpenSessionAsync(active.Id);
        else if (choice == finish) await FinishRecoveredAsync(active);
        else if (choice == discard && await Dialogs.ConfirmAsync("Descartar treino?", "As séries registradas serão perdidas.", "Descartar"))
        {
            await sessions.CancelAsync(active.Id);
            await LoadAsync();
        }
    }

    private async Task FinishRecoveredAsync(ActiveSessionInfo active)
    {
        await RunAsync(async () =>
        {
            var session = await sessions.GetAsync(active.Id);
            var lastSet = session?.Exercises.SelectMany(e => e.Sets).Where(s => s.CompletedAt.HasValue).Select(s => s.CompletedAt!.Value).DefaultIfEmpty().Max();
            // Treino esquecido aberto: encerra no horário da última série (+2 min) em vez de agora.
            DateTime? endedAt = lastSet is { } last && last != default && DateTime.UtcNow - last > TimeSpan.FromHours(2) ? last.AddMinutes(2) : null;
            var summary = await sessions.FinishAsync(active.Id, endedAt);
            await Navigation.GoToAsync(nameof(SessionSummaryPage), Params(("summary", summary)));
        });
    }

    [RelayCommand]
    private Task StartSuggested() => Suggested is null ? Task.CompletedTask : RunAsync(() => launcher.StartTemplateAsync(Suggested.Id));

    [RelayCommand]
    private Task StartTemplate(TemplateCardItem? item) => item is null ? Task.CompletedTask : RunAsync(() => launcher.StartTemplateAsync(item.Id));

    [RelayCommand]
    private Task StartFree() => RunAsync(launcher.StartFreeAsync);

    [RelayCommand]
    private Task ResumeSession() => _activeSessionId is { } id ? launcher.OpenSessionAsync(id) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenLastSession() => _lastSessionId is { } id
        ? Navigation.GoToAsync(nameof(SessionDetailPage), Params(("id", id)))
        : Task.CompletedTask;

    [RelayCommand]
    private Task OpenActiveProgram() => _activeProgramId is { } id
        ? Navigation.GoToAsync(nameof(ProgramDetailPage), Params(("id", id)))
        : Task.CompletedTask;

    [RelayCommand]
    private Task CreateProgram() => Navigation.GoToAsync(nameof(ProgramEditPage));

    [RelayCommand]
    private Task OpenPrograms() => Navigation.GoToAsync("//programs");

    [RelayCommand]
    private Task OpenHistory() => Navigation.GoToAsync("//history");

    [RelayCommand]
    private Task OpenProgress() => Navigation.GoToAsync("//progress");

    [RelayCommand]
    private Task LoadSample() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Carregar dados de exemplo?",
                $"Será criado o “{SampleDataService.SampleProfileName}”, separado do seu, com um programa ABC e 8 semanas de treinos e pesagens fictícios para demonstração. Seus dados não mudam. Você pode removê-lo a qualquer momento em Configurações › Dados de exemplo.",
                "Carregar"))
            return;
        var sampleProfileId = await samples.LoadAsync();
        await profileFlow.OfferSampleProfileAsync(sampleProfileId);
    });

    [RelayCommand]
    private Task OpenProfiles() => Navigation.GoToAsync(nameof(ProfilesPage));

    [RelayCommand]
    private Task CompleteProfile() => RunAsync(async () =>
    {
        await DismissIntroAsync();
        if (profileSession.ProfileId is { } id)
            await Navigation.GoToAsync(nameof(ProfileEditPage), Params(("id", id)));
    });

    [RelayCommand]
    private Task DismissProfilesIntro() => RunAsync(DismissIntroAsync, showBusy: false);

    private async Task DismissIntroAsync()
    {
        ShowProfilesIntro = false;
        await Services.Settings.UpdateDeviceAsync(d => d.ShowProfilesIntro = false);
    }
}
