using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;

namespace GymTrack.Mobile.ViewModels;

public sealed record MuscleShareItem(string Name, string SetsText, double Fraction);

public sealed record UsageItem(Guid Id, string Name, string Detail);

internal static class RangeChips
{
    public static readonly (string Label, ProgressRange Range)[] All =
    [
        ("7 dias", ProgressRange.Days7), ("30 dias", ProgressRange.Days30), ("90 dias", ProgressRange.Days90),
        ("6 meses", ProgressRange.Months6), ("1 ano", ProgressRange.Year1), ("Tudo", ProgressRange.All)
    ];

    public static ObservableCollection<ChipItem> Create(System.Windows.Input.ICommand command, ProgressRange selected) =>
        ChipItem.Create(command, All.Select(r => (r.Label, (int)r.Range, r.Range == selected)).ToArray());
}

/// <summary>
/// Evolução: segmentos Treino (volume, frequência, grupos e exercícios), Corpo (peso e gordura corporal), Atividade
/// (passos, distância, energia ativa e atividades físicas dos últimos 30 dias) e Nutrição (consumo, água e balanço de hoje
/// e dos últimos 30 dias).
/// </summary>
public sealed partial class ProgressViewModel(
    AppServices services, ProgressService progress, BodyMeasurementService body, ActivityService activity, NutritionService nutrition)
    : BaseViewModel(services), IQueryAttributable
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private const int TrainingSegment = 0;
    private const int BodySegment = 1;
    private const int ActivitySegment = 2;
    private const int NutritionSegment = 3;

    private ObservableCollection<ChipItem>? _segments;
    private ObservableCollection<ChipItem>? _ranges;
    private ObservableCollection<ChipItem>? _modes;
    private OverviewProgress? _overview;
    private IReadOnlyList<ExerciseUsage> _usage = [];

    public ObservableCollection<ChipItem> Segments => _segments ??= ChipItem.Create(SelectSegmentCommand,
        ("Treino", TrainingSegment, true), ("Corpo", BodySegment, false), ("Atividade", ActivitySegment, false),
        ("Nutrição", NutritionSegment, false));
    public ObservableCollection<ChipItem> Ranges => _ranges ??= RangeChips.Create(SelectRangeCommand, ProgressRange.Days90);
    public ObservableCollection<ChipItem> Modes => _modes ??= ChipItem.Create(SelectModeCommand, ("Semanal", 0, true), ("Mensal", 1, false));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTraining), nameof(IsBody), nameof(IsActivity), nameof(IsNutrition), nameof(ShowRanges))]
    public partial int Segment { get; set; }

    public bool IsTraining => Segment == TrainingSegment;
    public bool IsBody => Segment == BodySegment;
    public bool IsActivity => Segment == ActivitySegment;
    public bool IsNutrition => Segment == NutritionSegment;

    /// <summary>Atividade e Nutrição mostram sempre os últimos 30 dias; o período vale para Treino e Corpo.</summary>
    public bool ShowRanges => IsTraining || IsBody;

    // ---------- Nutrição ----------
    [ObservableProperty] public partial bool HasNutrition { get; set; }
    [ObservableProperty] public partial bool ShowNoNutrition { get; set; }
    [ObservableProperty] public partial string TodayCalories { get; set; } = "—";
    [ObservableProperty] public partial string TodayCaloriesGoal { get; set; } = "";
    [ObservableProperty] public partial bool HasCalorieGoal { get; set; }
    [ObservableProperty] public partial double CaloriesFraction { get; set; }
    [ObservableProperty] public partial string TodayMacros { get; set; } = "";
    [ObservableProperty] public partial string TodayWater { get; set; } = "";
    [ObservableProperty] public partial string TodayBalance { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> NutritionStats { get; set; } = [];
    [ObservableProperty] public partial bool HasCaloriesChart { get; set; }
    [ObservableProperty] public partial ISeries[] CaloriesSeries { get; set; } = [];
    [ObservableProperty] public partial string CaloriesDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] CaloriesX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] CaloriesY { get; set; } = [];
    public string LibraryNote => NutritionText.LibraryNote;

    // ---------- Atividade ----------
    [ObservableProperty] public partial bool HasActivity { get; set; }
    [ObservableProperty] public partial bool ShowNoActivity { get; set; }
    [ObservableProperty] public partial string TodaySteps { get; set; } = "—";
    [ObservableProperty] public partial string TodayCaption { get; set; } = "";
    [ObservableProperty] public partial string TodayDetails { get; set; } = "";
    [ObservableProperty] public partial bool HasGoal { get; set; }
    [ObservableProperty] public partial double GoalProgress { get; set; }
    [ObservableProperty] public partial IReadOnlyList<StatItem> ActivityStats { get; set; } = [];
    [ObservableProperty] public partial bool HasStepsChart { get; set; }
    [ObservableProperty] public partial ISeries[] StepsSeries { get; set; } = [];
    [ObservableProperty] public partial string StepsDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] StepsX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] StepsY { get; set; } = [];
    [ObservableProperty] public partial bool HasEnergyChart { get; set; }
    [ObservableProperty] public partial ISeries[] EnergySeries { get; set; } = [];
    [ObservableProperty] public partial string EnergyDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] EnergyX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] EnergyY { get; set; } = [];
    [ObservableProperty] public partial bool HasRecentSessions { get; set; }
    [ObservableProperty] public partial bool HasRecentDays { get; set; }
    public ObservableCollection<ActivityDayRow> RecentDays { get; } = [];
    public ObservableCollection<ActivitySessionRow> RecentSessions { get; } = [];
    public string PolicyExplanation => ActivityText.PolicyExplanation;
    public string EnergyExplanation => ActivityText.EnergyExplanation;
    private bool _listening;

    // ---------- Corpo ----------
    [ObservableProperty] public partial IReadOnlyList<StatItem> BodyStats { get; set; } = [];
    [ObservableProperty] public partial bool HasBodyData { get; set; }
    [ObservableProperty] public partial bool ShowNoBodyData { get; set; }
    [ObservableProperty] public partial bool HasWeightChart { get; set; }
    [ObservableProperty] public partial bool ShowNoWeightInRange { get; set; }
    [ObservableProperty] public partial bool HasBodyFatChart { get; set; }
    [ObservableProperty] public partial string WeightChartTitle { get; set; } = "Peso";
    [ObservableProperty] public partial ISeries[] WeightSeries { get; set; } = [];
    [ObservableProperty] public partial string WeightDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] WeightX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] WeightY { get; set; } = [];
    [ObservableProperty] public partial ISeries[] BodyFatSeries { get; set; } = [];
    [ObservableProperty] public partial string BodyFatDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] BodyFatX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] BodyFatY { get; set; } = [];
    public ObservableCollection<WeightEntryItem> RecentWeights { get; } = [];
    public ObservableCollection<SummaryLine> TrendLines { get; } = [];
    public ObservableCollection<SummaryLine> WindowLines { get; } = [];
    public ObservableCollection<SummaryLine> ComparisonLines { get; } = [];
    public ObservableCollection<SummaryLine> CompositionLines { get; } = [];
    [ObservableProperty] public partial bool HasComparison { get; set; }
    [ObservableProperty] public partial bool HasComposition { get; set; }
    [ObservableProperty] public partial string CompositionCaption { get; set; } = "";

    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial ISeries[] VolumeSeries { get; set; } = [];
    [ObservableProperty] public partial string VolumeDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] VolumeX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] VolumeY { get; set; } = [];
    [ObservableProperty] public partial ISeries[] FrequencySeries { get; set; } = [];
    [ObservableProperty] public partial string FrequencyDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] FrequencyX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] FrequencyY { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<HeatmapCell> Heatmap { get; set; } = [];
    [ObservableProperty] public partial DayOfWeek FirstDayOfWeek { get; set; }
    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial bool ShowNoData { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; } = "";

    public ObservableCollection<MuscleShareItem> Muscles { get; } = [];
    public ObservableCollection<UsageItem> ExercisesWithHistory { get; } = [];

    private ProgressRange SelectedRange => (ProgressRange)(Ranges.FirstOrDefault(c => c.IsSelected)?.Value ?? (int)ProgressRange.Days90);

    // Só o segmento visível é carregado (os outros carregam ao serem escolhidos).
    protected override Task LoadAsync()
    {
        if (!_listening)
        {
            // Atualização em segundo plano (ao voltar ao app): recarrega se a atividade (ou o balanço, que depende dela)
            // estiver na tela.
            _listening = true;
            WeakReferenceMessenger.Default.Register<ProgressViewModel, ActivityDataChangedMessage>(this, static (vm, message) =>
            {
                if (vm.IsActivity) _ = vm.RunAsync(vm.LoadActivityAsync, showBusy: false);
                else if (vm.IsNutrition) _ = vm.RunAsync(vm.LoadNutritionAsync, showBusy: false);
            });
        }
        return Segment switch
        {
            BodySegment => LoadBodyAsync(),
            ActivitySegment => LoadActivityAsync(),
            NutritionSegment => LoadNutritionAsync(),
            _ => LoadTrainingAsync()
        };
    }

    private async Task LoadNutritionAsync()
    {
        var o = await nutrition.GetOverviewAsync();
        HasNutrition = o.HasData;
        ShowNoNutrition = !o.HasData;
        var calories = o.Today.Progress(Nutrient.Energy);
        TodayCalories = NutritionText.Kcal(calories.Consumed);
        TodayCaloriesGoal = NutritionText.GoalLine(Nutrient.Energy, calories);
        HasCalorieGoal = calories.Goal is > 0;
        CaloriesFraction = NutrientRow.FractionOf(calories);
        TodayMacros = o.Today.HasEntries ? NutritionText.MacroTotals(o.Today.Totals) : "Nenhum alimento registrado hoje";
        TodayWater = $"Água: {NutritionText.WaterProgress(o.TodayWater)}";
        TodayBalance = o.TodayEnergy.BalanceKcal is { } balance
            ? $"Saldo estimado: {EnergyText.Balance(balance)} · {EnergyText.BalanceMeaning(balance)}"
            : EnergyText.NoBalance(o.TodayEnergy);

        string Average(Nutrient nutrient) => o.History.Average(nutrient) is { } avg ? NutritionText.Value(nutrient, avg) : "—";
        var water = o.Water.Count == 0 ? (decimal?)null : o.Water.Average(d => d.Value);
        var (total, _) = EnergyBalanceCalculator.AverageTotal(o.EnergyDays);
        NutritionStats =
        [
            new StatItem("Dias com refeições (30 dias)", o.History.DaysWithEntries.ToString(Labels.Culture), Icons.CalendarCheck),
            new StatItem("Média de calorias", Average(Nutrient.Energy), Icons.Fire),
            new StatItem("Média de proteínas", Average(Nutrient.Protein), Icons.ArmFlex),
            new StatItem("Água por dia registrado", water is { } ml ? NutritionText.Water(ml) : "—", Icons.Water),
            new StatItem("Gasto total estimado (média)", total is { } kcal ? NutritionText.Kcal(kcal) : "—", Icons.Scale),
            new StatItem("Alimentos cadastrados", o.CustomFoods.ToString(Labels.Culture), Icons.Food)
        ];
        HasCaloriesChart = o.History.Days.Count > 0;
        CaloriesSeries = ChartFactory.Columns(o.History.Days.Select(d => (double)d.Totals.Energy.Amount), "Calorias", v => NutritionText.Kcal((decimal)v));
        CaloriesDescription = ChartText.Describe("Calorias por dia registrado", o.History.Days.Select(d => new ChartPoint(d.Date, (double)d.Totals.Energy.Amount)),
            ChartPeriod.Day, v => NutritionText.Kcal((decimal)v));
        CaloriesX = ChartFactory.LabelAxis(o.History.Days.Select(d => d.Date.ToString("dd/MM", Labels.Culture)).ToList());
        CaloriesY = ChartFactory.ValueAxis(v => $"{v:0}");
    }

    private async Task LoadActivityAsync()
    {
        var o = await activity.GetOverviewAsync();
        HasActivity = o.HasData;
        ShowNoActivity = !o.HasData;
        var today = o.TodayValues;
        var steps = today?.Get(DailyMetric.Steps);
        TodaySteps = steps is null ? "—" : Labels.Integer((int)steps.Value);
        HasGoal = o.StepGoal is > 0;
        GoalProgress = o.StepGoal is > 0 and var goal && steps is not null ? Math.Min(1d, (double)steps.Value / goal) : 0;
        TodayCaption = o.StepGoal is > 0 and var g
            ? $"de {ActivityText.Steps(g)} na meta diária" + (steps is null ? "" : $" · {Math.Round(steps.Value * 100m / g):0}%")
            : steps is null ? "Nenhum passo registrado hoje" : "passos hoje";
        TodayDetails = today is null ? "" : string.Join(" · ", today.Values
            .Where(v => v.Metric != DailyMetric.Steps)
            .Select(v => $"{ActivityText.MetricName(v.Metric)} {ActivityText.Value(v.Metric, v.Value)}")
            .Append(steps is null ? null : ActivityText.SourceLabel(steps.Source, steps.Origin))
            .OfType<string>());

        string Average(DailyMetricSummary s, Func<decimal, string> format) => s.Average is { } avg ? format(avg) : "—";
        var stats = new List<StatItem>
        {
            new("Média de passos (7 dias)", Average(o.Steps7, v => Labels.Integer((int)Math.Round(v))), Icons.Steps),
            new("Média de passos (30 dias)", Average(o.Steps30, v => Labels.Integer((int)Math.Round(v))), Icons.Walk)
        };
        if (o.StepGoal is > 0)
            stats.Add(new StatItem("Dias na meta (30 dias)", $"{o.Steps30.DaysGoalReached ?? 0} de {o.Steps30.DaysWithData}", Icons.Target));
        stats.Add(new StatItem("Distância (30 dias)", o.Distance30.DaysWithData > 0 ? ActivityText.Kilometers(o.Distance30.Total) : "—", Icons.Run));
        stats.Add(new StatItem("Energia ativa média", Average(o.ActiveEnergy30, ActivityText.Kcal), Icons.Fire));
        stats.Add(new StatItem("FC de repouso média", Average(o.RestingHeartRate30, ActivityText.Bpm), Icons.Heart));
        ActivityStats = stats;

        HasStepsChart = o.Steps.Count > 0;
        StepsSeries = ChartFactory.Columns(o.Steps.Select(p => (double)p.Value), "Passos", v => ActivityText.Steps((decimal)v));
        StepsDescription = ChartText.Describe("Passos por dia", o.Steps.Select(p => new ChartPoint(p.Date, (double)p.Value)), ChartPeriod.Day,
            v => ActivityText.Steps((decimal)v));
        StepsX = ChartFactory.LabelAxis(o.Steps.Select(p => p.Date.ToString("dd/MM", Labels.Culture)).ToList());
        StepsY = ChartFactory.ValueAxis(v => v >= 1000 ? $"{v / 1000:0.#}k" : $"{v:0}");
        HasEnergyChart = o.ActiveEnergy.Count > 0;
        EnergySeries = ChartFactory.Columns(o.ActiveEnergy.Select(p => (double)p.Value), "Energia ativa", v => ActivityText.Kcal((decimal)v));
        EnergyDescription = ChartText.Describe("Energia ativa por dia", o.ActiveEnergy.Select(p => new ChartPoint(p.Date, (double)p.Value)),
            ChartPeriod.Day, v => ActivityText.Kcal((decimal)v));
        EnergyX = ChartFactory.LabelAxis(o.ActiveEnergy.Select(p => p.Date.ToString("dd/MM", Labels.Culture)).ToList());
        EnergyY = ChartFactory.ValueAxis(v => $"{v:0}");

        RecentSessions.Clear();
        foreach (var s in o.RecentSessions) RecentSessions.Add(ActivitySessionRow.From(s));
        HasRecentSessions = RecentSessions.Count > 0;
        RecentDays.Clear();
        foreach (var d in o.RecentDays) RecentDays.Add(ActivityDayRow.From(d));
        HasRecentDays = RecentDays.Count > 0;
    }

    private async Task LoadTrainingAsync()
    {
        var range = SelectedRange;
        _overview = await progress.GetOverviewAsync(range);
        _usage = await progress.GetExercisesWithHistoryAsync();
        FirstDayOfWeek = Services.Settings.Current.FirstDayOfWeek;
        var o = _overview;
        var unit = Unit;
        HasData = o.TotalSessions > 0 || _usage.Count > 0;
        ShowNoData = !HasData;
        Stats =
        [
            new StatItem("Treinos no período", o.TotalSessions.ToString(), Icons.CalendarCheck),
            new StatItem("Média por semana", o.AverageSessionsPerWeek.ToString("0.#", Labels.Culture), Icons.Gauge),
            new StatItem("Volume no período", Labels.Volume(o.TotalVolumeKg, unit), Icons.Weight),
            new StatItem("Tempo treinando", Labels.LongDuration(o.TotalDurationSeconds), Icons.Clock),
            new StatItem("Semanas seguidas", o.CurrentStreakWeeks.ToString(), Icons.Fire),
            new StatItem("Melhor sequência", $"{o.BestStreakWeeks} sem.", Icons.Trophy)
        ];
        Heatmap = o.Heatmap;
        BuildCharts();
        Muscles.Clear();
        var max = o.MuscleGroups.Count == 0 ? 1 : o.MuscleGroups.Max(m => m.Sets);
        foreach (var m in o.MuscleGroups)
            Muscles.Add(new MuscleShareItem(m.Name, Labels.Count(m.Sets, "série", "séries"), (double)m.Sets / max));
        ApplySearch();
    }

    private async Task LoadBodyAsync()
    {
        var p = await body.GetProgressAsync(SelectedRange);
        var unit = Unit;
        var symbol = UnitConverter.Symbol(unit);
        var summary = p.WeightSummary;
        string W(decimal? kg) => kg is { } v ? Labels.Weight(v, unit) : "—";
        HasBodyData = p.HasAny;
        ShowNoBodyData = !p.HasAny;
        BodyStats =
        [
            new StatItem("Último peso", W(p.LatestWeight?.WeightKg), Icons.Weight),
            new StatItem("Variação no período", summary.Change is { } change ? Labels.SignedWeight(change, unit) : "—",
                summary.Change switch { < 0 => Icons.TrendDown, > 0 => Icons.TrendUp, _ => Icons.Equal }),
            new StatItem("Menor no período", W(summary.Min), Icons.ArrowDown),
            new StatItem("Maior no período", W(summary.Max), Icons.ArrowUp),
            new StatItem("Gordura corporal", p.LatestBodyFat?.BodyFatPercent is { } fat ? Labels.Percent(fat) : "—", Icons.Ruler),
            new StatItem("Registros no período", p.EntriesInRange.ToString(), Icons.CalendarCheck)
        ];

        HasWeightChart = p.Weights.Count > 0;
        ShowNoWeightInRange = p.HasAny && !HasWeightChart;
        WeightChartTitle = $"Peso ({symbol})";
        WeightSeries = ChartFactory.LineWithTrend(
            p.Weights.Select(v => (v.Date.ToDateTime(TimeOnly.MinValue), (double)UnitConverter.ToDisplay(v.Value, unit))),
            p.TrendInRange.Select(t => (t.Date.ToDateTime(TimeOnly.MinValue), (double)UnitConverter.ToDisplay(t.Trend, unit))),
            "Peso", "Tendência", v => $"{v:0.#} {symbol}");
        WeightDescription = ChartText.Describe("Peso", p.Weights.Select(v => new ChartPoint(v.Date, (double)v.Value)), ChartPeriod.Day,
            v => Labels.Weight((decimal)v, unit));
        WeightX = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
        WeightY = ChartFactory.ValueAxis(v => $"{v:0.#}", null);
        HasBodyFatChart = p.BodyFat.Count > 0;
        BodyFatSeries = ChartFactory.Line(p.BodyFat.Select(v => (v.Date.ToDateTime(TimeOnly.MinValue), (double)v.Value)),
            "Gordura corporal", v => $"{v:0.#}%");
        BodyFatDescription = ChartText.Describe("Gordura corporal", p.BodyFat.Select(v => new ChartPoint(v.Date, (double)v.Value)), ChartPeriod.Day,
            v => Labels.Percent((decimal)v));
        BodyFatX = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
        BodyFatY = ChartFactory.ValueAxis(v => $"{v:0.#}%", null);

        RecentWeights.Clear();
        foreach (var entry in p.Recent)
            RecentWeights.Add(WeightEntryItem.From(entry, null, unit, OpenWeightEntryCommand));

        Fill(TrendLines, BodyText.Trend(p.Analysis, unit));
        Fill(WindowLines, BodyText.Windows(p.Analysis, unit));
        Fill(ComparisonLines, p.Comparison is { } comparison ? BodyText.Comparison(comparison, unit) : []);
        HasComparison = p.Comparison is not null;
        Fill(CompositionLines, p.LatestComposition is { } composition ? BodyText.Composition(composition, unit) : []);
        HasComposition = CompositionLines.Count > 0;
        CompositionCaption = p.LatestComposition is { } c ? BodyText.CompositionCaption(c) : "";
    }

    private static void Fill(ObservableCollection<SummaryLine> target, IEnumerable<SummaryLine> lines)
    {
        target.Clear();
        foreach (var line in lines) target.Add(line);
    }

    private void BuildCharts()
    {
        if (_overview is not { } o) return;
        var unit = Unit;
        var monthly = Modes.First(m => m.IsSelected).Value == 1;
        var volume = monthly ? o.MonthlyVolume : o.WeeklyVolume;
        var frequency = monthly ? o.SessionsPerMonth : o.SessionsPerWeek;
        string Label(PeriodValue p) => monthly ? p.PeriodStart.ToString("MMM/yy", Labels.Culture) : p.PeriodStart.ToString("dd/MM", Labels.Culture);
        VolumeSeries = ChartFactory.Columns(volume.Select(v => (double)UnitConverter.ToDisplay(v.Value, unit)), "Volume", v => $"{v:#,0} {UnitConverter.Symbol(unit)}");
        VolumeX = ChartFactory.LabelAxis(volume.Select(Label).ToList());
        VolumeY = ChartFactory.ValueAxis(v => v >= 1000 ? $"{v / 1000:0.#}k" : $"{v:0}");
        FrequencySeries = ChartFactory.Columns(frequency.Select(v => (double)v.Value), "Treinos", v => $"{v:0} treino(s)");
        var period = monthly ? ChartPeriod.Month : ChartPeriod.Week;
        VolumeDescription = ChartText.Describe("Volume de treino", volume.Select(v => new ChartPoint(v.PeriodStart, (double)v.Value)), period,
            v => Labels.Volume((decimal)v, unit));
        FrequencyDescription = ChartText.Describe("Frequência de treinos", frequency.Select(v => new ChartPoint(v.PeriodStart, (double)v.Value)), period,
            v => Labels.Count((int)Math.Round(v), "treino", "treinos"));
        FrequencyX = ChartFactory.LabelAxis(frequency.Select(Label).ToList());
        FrequencyY = ChartFactory.ValueAxis(v => $"{v:0}");
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    private void ApplySearch()
    {
        ExercisesWithHistory.Clear();
        foreach (var u in _usage.Where(u => SearchNormalizer.Matches(u.Name, SearchText)))
            ExercisesWithHistory.Add(new UsageItem(u.ExerciseId, u.Name,
                $"{MuscleGroup.NameOf(u.MuscleGroupId)} · {u.SessionCount} treino{(u.SessionCount == 1 ? "" : "s")} · último {Labels.Date(u.LastDate)}"));
    }

    /// <summary>Abre num segmento (<c>segment=body</c>, a partir dos cartões do Início).</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("segment", out var raw)) return;
        var segment = raw?.ToString() switch
        {
            "training" => TrainingSegment,
            "body" => BodySegment,
            "activity" => ActivitySegment,
            "nutrition" => NutritionSegment,
            _ => -1
        };
        if (segment < 0) return;
        ChipItem.SelectOnly(Segments, Segments.First(c => c.Value == segment));
        Segment = segment;
    }

    [RelayCommand]
    private Task SelectSegment(ChipItem chip)
    {
        ChipItem.SelectOnly(Segments, chip);
        Segment = chip.Value;
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private Task RegisterActivityDay() => Navigation.GoToAsync(nameof(ActivityDayPage));

    [RelayCommand]
    private Task OpenActivityDay(ActivityDayRow row) =>
        Navigation.GoToAsync(nameof(ActivityDayPage), Params(("date", row.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));

    [RelayCommand]
    private Task NewActivitySession() => Navigation.GoToAsync(nameof(ActivitySessionPage));

    [RelayCommand]
    private Task OpenActivitySession(ActivitySessionRow row) => Navigation.GoToAsync(nameof(ActivitySessionPage), Params(("id", row.Id)));

    [RelayCommand]
    private Task OpenIntegrations() => Navigation.GoToAsync(nameof(HealthIntegrationPage));

    [RelayCommand]
    private Task OpenFoodDiary() => Navigation.GoToAsync(nameof(FoodDiaryPage));

    [RelayCommand]
    private Task OpenHydration() => Navigation.GoToAsync(nameof(HydrationPage));

    [RelayCommand]
    private Task OpenEnergyBalance() => Navigation.GoToAsync(nameof(EnergyBalancePage));

    [RelayCommand]
    private Task OpenRecovery() => Navigation.GoToAsync(nameof(RecoveryPage));

    [RelayCommand]
    private Task OpenReports() => Navigation.GoToAsync(nameof(ReportsPage));

    [RelayCommand]
    private Task OpenNutritionDetails() => Navigation.GoToAsync(nameof(NutritionDetailsPage));

    [RelayCommand]
    private Task OpenFoods() => Navigation.GoToAsync(nameof(FoodsPage));

    [RelayCommand]
    private Task CreateFood() => Navigation.GoToAsync(nameof(FoodEditPage));

    [RelayCommand]
    private Task OpenFavoriteMeals() => Navigation.GoToAsync(nameof(MealsPage));

    [RelayCommand]
    private Task OpenDailyGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));

    [RelayCommand]
    private Task SelectRange(ChipItem chip)
    {
        ChipItem.SelectOnly(Ranges, chip);
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private Task RegisterWeight() => Navigation.GoToAsync(nameof(WeightEntryPage));

    [RelayCommand]
    private Task OpenWeightEntry(WeightEntryItem item) => Navigation.GoToAsync(nameof(WeightEntryPage), Params(("id", item.Id)));

    [RelayCommand]
    private Task OpenWeightHistory() => Navigation.GoToAsync(nameof(WeightHistoryPage));

    [RelayCommand]
    private Task OpenMeasurements() => Navigation.GoToAsync(nameof(MeasurementsPage));

    [RelayCommand]
    private Task OpenPhotos() => Navigation.GoToAsync(nameof(ProgressPhotosPage));

    [RelayCommand]
    private void SelectMode(ChipItem chip)
    {
        ChipItem.SelectOnly(Modes, chip);
        BuildCharts();
    }

    [RelayCommand]
    private Task OpenExercise(UsageItem item) => Navigation.GoToAsync(nameof(ExerciseProgressPage), Params(("id", item.Id)));
}

public sealed record SessionRow(string Date, string Best, string Volume);

public sealed partial class ExerciseProgressViewModel(AppServices services, ProgressService progress, TrainingIntelligenceService intelligence)
    : BaseViewModel(services), IQueryAttributable
{
    private enum Metric
    {
        BestWeight, OneRepMax, Reps, BestReps, SessionVolume, WeeklyVolume, MonthlyVolume, Frequency, BestDuration, TotalDuration, Distance
    }

    private Guid _id;
    private ExerciseProgress? _data;
    private ObservableCollection<ChipItem>? _ranges;

    public ObservableCollection<ChipItem> Ranges => _ranges ??= RangeChips.Create(SelectRangeCommand, ProgressRange.All);
    public ObservableCollection<ChipItem> Metrics { get; } = [];
    public ObservableCollection<InfoLine> Records { get; } = [];
    public ObservableCollection<SessionRow> Sessions { get; } = [];
    public ObservableCollection<string> TrendIndicators { get; } = [];
    public string TrendExplanation => TrendText.Explanation;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string TypeText { get; set; } = "";
    [ObservableProperty] public partial bool HasTrend { get; set; }
    [ObservableProperty] public partial string TrendTitle { get; set; } = "";
    [ObservableProperty] public partial string TrendIcon { get; set; } = Icons.Info;
    [ObservableProperty] public partial Color TrendColor { get; set; } = Colors.Transparent;
    [ObservableProperty] public partial string TrendSummary { get; set; } = "";
    [ObservableProperty] public partial string TrendBasis { get; set; } = "";
    [ObservableProperty] public partial bool HasTrendBasis { get; set; }
    [ObservableProperty] public partial bool ShowTrendHelp { get; set; }
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial ISeries[] Series { get; set; } = [];
    [ObservableProperty] public partial string ChartDescription { get; set; } = "";
    [ObservableProperty] public partial ICartesianAxis[] XAxes { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] YAxes { get; set; } = [];
    [ObservableProperty] public partial bool HasChartData { get; set; }
    [ObservableProperty] public partial bool ShowNoChartData { get; set; }
    [ObservableProperty] public partial string ChartTitle { get; set; } = "";
    [ObservableProperty] public partial string ChartHint { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        var range = (ProgressRange)(Ranges.FirstOrDefault(c => c.IsSelected)?.Value ?? (int)ProgressRange.All);
        _data = await progress.GetExerciseProgressAsync(_id, range);
        var d = _data;
        var unit = Unit;
        Name = d.Name;
        TypeText = Labels.ExerciseKind(d.Type) + (d.IsUnilateral ? " · unilateral" : "");
        BuildMetricChips(d.Type);

        var points = d.Sessions;
        var stats = new List<StatItem> { new("Treinos no período", points.Count.ToString(), Icons.CalendarCheck) };
        if (ExerciseMetrics.UsesWeight(d.Type) && points.Any(p => p.BestWeight.HasValue))
        {
            var lowerBetter = ExerciseMetrics.LowerWeightIsBetter(d.Type);
            var weights = points.Where(p => p.BestWeight.HasValue).Select(p => p.BestWeight!.Value).ToList();
            stats.Add(new StatItem(lowerBetter ? "Menor assistência" : "Maior carga", Labels.Weight(lowerBetter ? weights.Min() : weights.Max(), unit), Icons.Weight));
            if (weights.Count > 1 && weights[0] > 0)
            {
                var change = (weights[^1] - weights[0]) / weights[0] * 100 * (lowerBetter ? -1 : 1);
                stats.Add(new StatItem("Evolução no período", $"{(change >= 0 ? "+" : "")}{change.ToString("0.#", Labels.Culture)}%", change >= 0 ? Icons.TrendUp : Icons.TrendDown));
            }
        }
        if (ExerciseMetrics.HasOneRepMax(d.Type) && points.Any(p => p.BestEstimatedOneRepMax.HasValue))
            stats.Add(new StatItem("Melhor 1RM estimado", Labels.Weight(points.Max(p => p.BestEstimatedOneRepMax ?? 0), unit), Icons.Target));
        if (ExerciseMetrics.HasVolume(d.Type) && points.Count > 0)
            stats.Add(new StatItem("Maior volume/sessão", Labels.Volume(points.Max(p => p.Volume), unit), Icons.Sigma));
        if (ExerciseMetrics.UsesReps(d.Type) && !ExerciseMetrics.HasVolume(d.Type) && points.Count > 0)
            stats.Add(new StatItem("Mais repetições", $"{points.Max(p => p.BestReps ?? 0)}", Icons.Replay));
        if (ExerciseMetrics.UsesDuration(d.Type) && points.Count > 0)
            stats.Add(new StatItem("Maior duração", Labels.Duration(points.Max(p => p.BestDuration ?? 0)), Icons.Timer));
        Stats = stats;

        Records.Clear();
        foreach (var r in d.Records.Where(r => r.RecordType != RecordType.MaxRepsAtWeight).OrderBy(r => r.RecordType))
            Records.Add(new InfoLine(Labels.Record(r.RecordType, r.WeightKg, unit), $"{Labels.RecordValue(r.RecordType, r.Value, unit)} · {Labels.Date(r.SessionDate)}"));
        foreach (var r in d.Records.Where(r => r.RecordType == RecordType.MaxRepsAtWeight).OrderByDescending(r => r.WeightKg).Take(6))
            Records.Add(new InfoLine(Labels.Record(r.RecordType, r.WeightKg, unit), $"{r.Value:0} rep. · {Labels.Date(r.SessionDate)}"));

        Sessions.Clear();
        foreach (var p in points.OrderByDescending(p => p.Date).Take(12))
        {
            var best = ExerciseMetrics.UsesDuration(d.Type)
                ? Labels.Duration(p.BestDuration ?? 0) + (p.TotalDistance is { } dist ? $" · {Labels.Distance(dist)}" : "")
                : p.BestWeight is { } w ? $"{Labels.Weight(w, unit)} · {p.TotalReps} rep." : $"{p.TotalReps} rep.";
            Sessions.Add(new SessionRow(Labels.Date(p.Date), best, ExerciseMetrics.HasVolume(d.Type) ? Labels.Volume(p.Volume, unit) : Labels.Count(p.Sets, "série", "séries")));
        }
        BuildChart();

        // Tendência: sempre as últimas 8 semanas, independente do período escolhido nos gráficos.
        var trend = await intelligence.GetExerciseTrendAsync(_id);
        HasTrend = trend.Status != TrendStatus.NotApplicable;
        TrendTitle = TrendText.Status(trend.Status);
        (TrendIcon, TrendColor) = TrendVisuals.Of(trend.Status);
        TrendSummary = TrendText.Summary(trend);
        TrendBasis = TrendText.Basis(trend);
        HasTrendBasis = TrendBasis.Length > 0;
        TrendIndicators.Clear();
        foreach (var indicator in trend.Indicators)
            TrendIndicators.Add(TrendText.Indicator(indicator, d.Type, unit));
    }

    private void BuildMetricChips(ExerciseType type)
    {
        var selected = Metrics.FirstOrDefault(m => m.IsSelected)?.Value;
        var metrics = new List<(string, Metric)>();
        if (ExerciseMetrics.UsesWeight(type))
            metrics.Add((ExerciseMetrics.LowerWeightIsBetter(type) ? "Assistência" : "Carga máxima", Metric.BestWeight));
        if (ExerciseMetrics.HasOneRepMax(type)) metrics.Add(("1RM estimado", Metric.OneRepMax));
        if (ExerciseMetrics.UsesReps(type))
        {
            metrics.Add(("Repetições", Metric.Reps));
            if (!ExerciseMetrics.UsesWeight(type)) metrics.Add(("Melhor série", Metric.BestReps));
        }
        if (ExerciseMetrics.HasVolume(type))
        {
            metrics.Add(("Volume/sessão", Metric.SessionVolume));
            metrics.Add(("Volume semanal", Metric.WeeklyVolume));
            metrics.Add(("Volume mensal", Metric.MonthlyVolume));
        }
        if (ExerciseMetrics.UsesDuration(type))
        {
            metrics.Add(("Maior duração", Metric.BestDuration));
            metrics.Add(("Tempo total", Metric.TotalDuration));
        }
        if (ExerciseMetrics.UsesDistance(type)) metrics.Add(("Distância", Metric.Distance));
        metrics.Add(("Frequência", Metric.Frequency));

        Metrics.Clear();
        var keep = selected is { } s && metrics.Any(m => (int)m.Item2 == s) ? s : (int)metrics[0].Item2;
        foreach (var (label, metric) in metrics)
            Metrics.Add(new ChipItem(label, (int)metric, (int)metric == keep) { TapCommand = SelectMetricCommand });
    }

    private void BuildChart()
    {
        if (_data is not { } d) return;
        var unit = Unit;
        var symbol = UnitConverter.Symbol(unit);
        var metric = (Metric)(Metrics.FirstOrDefault(m => m.IsSelected)?.Value ?? 0);
        var points = d.Sessions;
        ChartTitle = Metrics.FirstOrDefault(m => m.IsSelected)?.Label ?? "";

        void Line(IEnumerable<(DateTime, double)> values, Func<double, string> format, string hint)
        {
            var list = values.ToList();
            HasChartData = list.Count > 0;
            ShowNoChartData = !HasChartData;
            Series = ChartFactory.Line(list, ChartTitle, format);
            ChartDescription = ChartText.Describe(ChartTitle, list.Select(p => new ChartPoint(DateOnly.FromDateTime(p.Item1), p.Item2)), ChartPeriod.Day, format);
            XAxes = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
            YAxes = ChartFactory.ValueAxis(format, null);
            ChartHint = hint;
        }

        void Columns(IReadOnlyList<PeriodValue> values, ChartPeriod period, Func<double, string> format, Func<decimal, double> map, string hint,
            Func<double, string>? spoken = null)
        {
            Func<PeriodValue, string> label = period == ChartPeriod.Month ? MonthLabel : WeekLabel;
            HasChartData = values.Any(v => v.Value > 0);
            ShowNoChartData = !HasChartData;
            Series = ChartFactory.Columns(values.Select(v => map(v.Value)), ChartTitle, format);
            ChartDescription = ChartText.Describe(ChartTitle, values.Select(v => new ChartPoint(v.PeriodStart, map(v.Value))), period, spoken ?? format);
            XAxes = ChartFactory.LabelAxis(values.Select(label).ToList());
            YAxes = ChartFactory.ValueAxis(format);
            ChartHint = hint;
        }

        DateTime X(SessionPoint p) => p.Date.ToDateTime(TimeOnly.MinValue);
        double W(decimal kg) => (double)UnitConverter.ToDisplay(kg, unit);
        string WeekLabel(PeriodValue p) => p.PeriodStart.ToString("dd/MM", Labels.Culture);
        string MonthLabel(PeriodValue p) => p.PeriodStart.ToString("MMM/yy", Labels.Culture);

        switch (metric)
        {
            case Metric.BestWeight:
                Line(points.Where(p => p.BestWeight.HasValue).Select(p => (X(p), W(p.BestWeight!.Value))), v => $"{v:0.#} {symbol}",
                    ExerciseMetrics.LowerWeightIsBetter(d.Type) ? "Menor assistência por treino (quanto menor, melhor)." : "Maior carga de trabalho utilizada em cada treino.");
                break;
            case Metric.OneRepMax:
                Line(points.Where(p => p.BestEstimatedOneRepMax.HasValue).Select(p => (X(p), W(p.BestEstimatedOneRepMax!.Value))), v => $"{v:0.#} {symbol}",
                    "Estimativa de 1 repetição máxima (Epley), calculada com séries de até 12 repetições.");
                break;
            case Metric.Reps:
                Line(points.Select(p => (X(p), (double)p.TotalReps)), v => $"{v:0} rep.", "Total de repetições concluídas em cada treino.");
                break;
            case Metric.BestReps:
                Line(points.Where(p => p.BestReps.HasValue).Select(p => (X(p), (double)p.BestReps!.Value)), v => $"{v:0} rep.", "Maior número de repetições em uma única série.");
                break;
            case Metric.SessionVolume:
                Line(points.Select(p => (X(p), W(p.Volume))), v => $"{v:#,0} {symbol}", "Soma de carga × repetições das séries concluídas em cada treino.");
                break;
            case Metric.WeeklyVolume:
                Columns(d.WeeklyVolume, ChartPeriod.Week, v => $"{v:#,0} {symbol}", W, "Volume somado por semana.");
                break;
            case Metric.MonthlyVolume:
                Columns(d.MonthlyVolume, ChartPeriod.Month, v => $"{v:#,0} {symbol}", W, "Volume somado por mês.");
                break;
            case Metric.BestDuration:
                Line(points.Where(p => p.BestDuration.HasValue).Select(p => (X(p), (double)p.BestDuration!.Value)), v => Labels.Duration((int)v), "Maior duração em uma série.");
                break;
            case Metric.TotalDuration:
                Line(points.Select(p => (X(p), (double)p.TotalDuration)), v => Labels.Duration((int)v), "Tempo total por treino.");
                break;
            case Metric.Distance:
                Line(points.Where(p => p.TotalDistance.HasValue).Select(p => (X(p), (double)p.TotalDistance!.Value)), v => Labels.Distance((decimal)v), "Distância total por treino.");
                break;
            default:
                Columns(d.SessionsPerWeek, ChartPeriod.Week, v => $"{v:0}", v => (double)v, "Quantidade de treinos com este exercício por semana.",
                    v => Labels.Count((int)Math.Round(v), "treino", "treinos"));
                break;
        }
    }

    [RelayCommand]
    private Task SelectRange(ChipItem chip)
    {
        ChipItem.SelectOnly(Ranges, chip);
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private void SelectMetric(ChipItem chip)
    {
        ChipItem.SelectOnly(Metrics, chip);
        BuildChart();
    }

    [RelayCommand]
    private Task OpenExercise() => Navigation.GoToAsync(nameof(ExerciseDetailPage), Params(("id", _id)));

    [RelayCommand]
    private void ToggleTrendHelp() => ShowTrendHelp = !ShowTrendHelp;
}
