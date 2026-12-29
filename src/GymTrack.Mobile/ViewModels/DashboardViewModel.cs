using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using CommunityToolkit.Mvvm.Messaging;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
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
    ProfileFlow profileFlow,
    HydrationService hydration) : BaseViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private static bool _recoveryPrompted;
    private Guid? _activeSessionId;
    private Guid? _activeProgramId;
    private Guid? _lastSessionId;
    private bool _listening;
    private DashboardLayout _layout = DashboardLayout.Default;

    // Os cartões são reaproveitados entre as atualizações: a lista só é refeita quando a ordem ou a visibilidade muda.
    private readonly Dictionary<DashboardCard, HomeCardItem> _cardItems = [];

    /// <summary>Cartões visíveis do Início, na ordem escolhida (Configurações › Tela inicial).</summary>
    public ObservableCollection<HomeCardItem> Cards { get; } = [];

    /// <summary>Registro rápido de água no cartão "Consumo de água".</summary>
    public IReadOnlyList<QuickWaterItem> QuickWater { get; } =
        HydrationRules.QuickAmountsMl.Select((ml, i) => new QuickWaterItem(ml, $"+{NutritionText.Ml(ml)}", i)).ToList();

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

    /// <summary>A pessoa escondeu todos os cartões: o Início mostra só o atalho para personalizar.</summary>
    [ObservableProperty] public partial bool ShowNoCards { get; set; }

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
        if (!_listening)
        {
            // Dados de saúde atualizados em segundo plano (ao voltar ao app): recarrega se algum cartão depende deles.
            _listening = true;
            WeakReferenceMessenger.Default.Register<DashboardViewModel, ActivityDataChangedMessage>(this, static (vm, message) =>
            {
                if (vm.UsesActivityData) _ = vm.RunAsync(vm.LoadAsync, showBusy: false);
            });
        }

        var home = await dashboard.GetHomeAsync();
        var data = home.Training;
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

        // Indicadores do Resumo: os escolhidos pela pessoa, na ordem dela (padrão: os quatro de treino de antes).
        Stats = home.Layout.Indicators
            .Select(i => new StatItem(HomeText.IndicatorName(i), HomeText.IndicatorValue(i, home, unit), IndicatorIcon(i)))
            .ToList();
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

        UpdateCards(home, unit);

        OnPropertyChanged(nameof(Greeting));
        OnPropertyChanged(nameof(TodayText));

        if (!_recoveryPrompted && data.ActiveSession is { } recovering)
        {
            _recoveryPrompted = true;
            await OfferRecoveryAsync(recovering);
        }
        _recoveryPrompted = true;
    }

    private bool UsesActivityData =>
        _layout.IsVisible(DashboardCard.Steps) || _layout.IsVisible(DashboardCard.ActiveCalories) || _layout.IsVisible(DashboardCard.EnergyBalance)
        || (_layout.IsVisible(DashboardCard.Summary) && _layout.Indicators.Any(i =>
            i is DashboardIndicator.StepsToday or DashboardIndicator.ActiveEnergyToday or DashboardIndicator.EnergyBalanceToday));

    private static string IndicatorIcon(DashboardIndicator indicator) => indicator switch
    {
        DashboardIndicator.SessionsThisWeek => Icons.CalendarCheck,
        DashboardIndicator.SessionsThisMonth => Icons.Calendar,
        DashboardIndicator.DurationThisMonth => Icons.Clock,
        DashboardIndicator.VolumeThisMonth => Icons.Weight,
        DashboardIndicator.WeeklyStreak => Icons.Fire,
        DashboardIndicator.DurationAllTime => Icons.Timer,
        DashboardIndicator.RecordsThisMonth => Icons.Trophy,
        DashboardIndicator.StepsToday => Icons.Steps,
        DashboardIndicator.CaloriesToday => Icons.Food,
        DashboardIndicator.ProteinToday => Icons.Meal,
        DashboardIndicator.ActiveEnergyToday => Icons.Run,
        DashboardIndicator.EnergyBalanceToday => Icons.Gauge,
        DashboardIndicator.WaterToday => Icons.Water,
        DashboardIndicator.CurrentWeight => Icons.Scale,
        _ => Icons.Info
    };

    private static bool IsTrainingIndicator(DashboardIndicator indicator) => indicator <= DashboardIndicator.RecordsThisMonth;

    private void UpdateCards(HomeData home, WeightUnit unit)
    {
        _layout = home.Layout;
        var visible = home.Layout.VisibleCards.ToList();
        if (!Cards.Select(c => c.Kind).SequenceEqual(visible))
        {
            Cards.Clear();
            foreach (var kind in visible)
            {
                if (!_cardItems.TryGetValue(kind, out var item)) _cardItems[kind] = item = new HomeCardItem(kind, this);
                Cards.Add(item);
            }
        }
        foreach (var card in Cards) Fill(card, home, unit);
        ShowNoCards = visible.Count == 0 && !ShowWelcome;
    }

    private void Fill(HomeCardItem card, HomeData home, WeightUnit unit)
    {
        var c = home.Cards;
        var today = DateOnly.FromDateTime(DateTime.Today);
        switch (card.Kind)
        {
            // Cartões de treino de antes: mesmas regras de exibição (sem programas, só as boas-vindas aparecem).
            case DashboardCard.NextWorkout:
            case DashboardCard.Frequency:
                card.HasContent = HasPrograms;
                break;
            case DashboardCard.Summary:
                card.HasContent = HasPrograms || home.Layout.Indicators.Any(i => !IsTrainingIndicator(i));
                break;
            case DashboardCard.LastSession:
                card.HasContent = LastSession is not null;
                break;
            case DashboardCard.RecentRecords:
                card.HasContent = HasRecords;
                break;
            case DashboardCard.LoadTrends:
                card.HasContent = HasTrends;
                break;

            case DashboardCard.TodayWorkout when c.Today is { } t:
                card.HasContent = HasPrograms || t.CompletedToday.Count > 0;
                card.Icon = Icons.Today;
                card.Value = HomeText.TodayHeadline(t);
                card.Lines = t.CompletedToday.Select(HomeText.Completed).ToList();
                card.Templates = t.ScheduledToday.Select(x => TemplateCardItem.From(x, canStart: true)).ToList();
                card.Note = HomeText.CycleLine(t) ?? "";
                break;

            case DashboardCard.Steps when c.Steps is { } steps:
                card.HasContent = true;
                card.Icon = Icons.Steps;
                card.Value = HomeText.StepsValue(steps);
                card.Detail = HomeText.StepsGoal(steps);
                card.ShowProgress = steps.Goal is > 0 && steps.Today is not null;
                card.Fraction = HomeText.StepsFraction(steps);
                card.Secondary = HomeText.StepsWeek(steps);
                card.Note = HomeText.StepsSource(steps) is { } source ? $"Fonte: {source}" : "";
                break;

            case DashboardCard.CaloriesConsumed when c.Nutrition is { } food:
                card.HasContent = true;
                card.Icon = Icons.Food;
                card.Value = HomeText.CaloriesValue(food);
                card.Detail = HomeText.CaloriesDetail(food);
                var energyGoal = food.Progress(Nutrient.Energy);
                card.ShowProgress = food.HasEntries && energyGoal.Goal is > 0;
                card.Fraction = NutrientRow.FractionOf(energyGoal);
                card.Secondary = HomeText.ProteinLine(food);
                break;

            case DashboardCard.ActiveCalories when c.Energy is { } energy:
                card.HasContent = true;
                card.Icon = Icons.Run;
                card.Value = EnergyText.Active(energy.Active);
                card.Detail = HomeText.ActiveDetail(energy.Active);
                card.Note = energy.Active.Method == ActiveEnergyMethod.Estimated ? HomeText.EstimateNote : "";
                break;

            case DashboardCard.EnergyBalance when c.Energy is { } energy:
                card.HasContent = true;
                card.Icon = Icons.Gauge;
                card.Value = HomeText.BalanceValue(energy);
                card.Detail = HomeText.BalanceDetail(energy);
                card.Note = energy.BalanceKcal is not null ? HomeText.EstimateNote : "";
                break;

            case DashboardCard.Water when c.Water is { } water:
                card.HasContent = true;
                card.Icon = Icons.Water;
                card.Value = HomeText.WaterValue(water);
                card.Detail = HomeText.WaterDetail(water);
                card.ShowProgress = water.GoalMl is > 0;
                card.Fraction = NutrientRow.FractionOf(water.Progress);
                break;

            case DashboardCard.CurrentWeight when c.Weight is { } weight:
                card.HasContent = true;
                card.Icon = Icons.Scale;
                card.Value = HomeText.WeightValue(weight, unit);
                card.Detail = HomeText.WeightDetail(weight, unit, today);
                card.Secondary = weight.MovingAverage7 is { } average ? $"Média dos últimos 7 dias: {Labels.Weight(average, unit)}" : "";
                card.ActionText = "Registrar peso";
                break;

            case DashboardCard.BodyEvolution when c.Body is { } body:
                card.HasContent = true;
                card.Icon = Icons.TapeMeasure;
                card.Lines = HomeText.BodyLines(body, unit);
                card.Value = card.Lines.Count == 0 ? HomeText.BodyEmpty : "";
                card.Detail = card.Lines.Count == 0 ? HomeText.BodyEmptyDetail : "";
                card.Note = card.Lines.Count > 0 ? HomeText.BodyNote : "";
                break;

            case DashboardCard.MuscleRecovery when c.Recovery is { } recovery:
                card.HasContent = true;
                card.Icon = Icons.Human;
                card.Value = HomeText.RecoveryHeadline(recovery);
                card.Lines = HomeText.RecoveryLines(recovery);
                card.Note = HomeText.RecoveryNote;
                break;

            default:
                card.HasContent = false;
                break;
        }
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
    private Task Customize() => Navigation.GoToAsync(nameof(HomeCustomizePage));

    /// <summary>Toque num cartão novo: abre a tela com os detalhes do dia.</summary>
    [RelayCommand]
    private Task OpenCard(HomeCardItem card)
    {
        var today = NutritionQuery.Date(DateOnly.FromDateTime(DateTime.Today));
        return card.Kind switch
        {
            DashboardCard.TodayWorkout => _activeProgramId is { } id
                ? Navigation.GoToAsync(nameof(ProgramDetailPage), Params(("id", id)))
                : Navigation.GoToAsync("//programs"),
            DashboardCard.Steps => Navigation.GoToAsync(nameof(ActivityDayPage), Params(today)),
            DashboardCard.CaloriesConsumed => Navigation.GoToAsync(nameof(FoodDiaryPage), Params(today)),
            DashboardCard.ActiveCalories or DashboardCard.EnergyBalance => Navigation.GoToAsync(nameof(EnergyBalancePage), Params(today)),
            DashboardCard.Water => Navigation.GoToAsync(nameof(HydrationPage), Params(today)),
            DashboardCard.CurrentWeight or DashboardCard.BodyEvolution => Navigation.GoToAsync("//progress", Params(("segment", "body"))),
            DashboardCard.MuscleRecovery => Navigation.GoToAsync(nameof(RecoveryPage)),
            _ => Task.CompletedTask
        };
    }

    [RelayCommand]
    private Task CardAction(HomeCardItem card) => card.Kind switch
    {
        DashboardCard.CurrentWeight => Navigation.GoToAsync(nameof(WeightEntryPage)),
        _ => Task.CompletedTask
    };

    [RelayCommand]
    private Task AddWater(QuickWaterItem item) => RunAsync(async () =>
    {
        await hydration.AddAsync(DateOnly.FromDateTime(DateTime.Today), item.Ml);
        Services.Haptics.Success();
        SemanticScreenReader.Announce($"{NutritionText.Ml(item.Ml)} de água registrados");
        await LoadAsync();
    }, showBusy: false);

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
