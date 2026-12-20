using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;

namespace GymTrack.Desktop.ViewModels;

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

/// <summary>Evolução: segmentos Treino (volume, frequência, grupos e exercícios) e Corpo (peso e gordura corporal).</summary>
public sealed partial class ProgressViewModel(AppServices services, ProgressService progress, BodyMeasurementService body) : BaseViewModel(services)
{
    private ObservableCollection<ChipItem>? _segments;
    private ObservableCollection<ChipItem>? _ranges;
    private ObservableCollection<ChipItem>? _modes;
    private OverviewProgress? _overview;
    private IReadOnlyList<ExerciseUsage> _usage = [];

    public ObservableCollection<ChipItem> Segments => _segments ??= ChipItem.Create(SelectSegmentCommand, ("Treino", 0, true), ("Corpo", 1, false));
    public ObservableCollection<ChipItem> Ranges => _ranges ??= RangeChips.Create(SelectRangeCommand, ProgressRange.Days90);
    public ObservableCollection<ChipItem> Modes => _modes ??= ChipItem.Create(SelectModeCommand, ("Semanal", 0, true), ("Mensal", 1, false));

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsTraining), nameof(Subtitle))] public partial bool IsBody { get; set; }
    public bool IsTraining => !IsBody;

    public string Subtitle => IsBody
        ? "Peso e gordura corporal ao longo do tempo"
        : "Volume, frequência, grupos musculares e cargas ao longo do tempo";

    // ---------- Corpo ----------
    [ObservableProperty] public partial IReadOnlyList<StatItem> BodyStats { get; set; } = [];
    [ObservableProperty] public partial bool HasBodyData { get; set; }
    [ObservableProperty] public partial bool ShowNoBodyData { get; set; }
    [ObservableProperty] public partial bool HasWeightChart { get; set; }
    [ObservableProperty] public partial bool ShowNoWeightInRange { get; set; }
    [ObservableProperty] public partial bool HasBodyFatChart { get; set; }
    [ObservableProperty] public partial string WeightChartTitle { get; set; } = "PESO";
    [ObservableProperty] public partial ISeries[] WeightSeries { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] WeightX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] WeightY { get; set; } = [];
    [ObservableProperty] public partial ISeries[] BodyFatSeries { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] BodyFatX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] BodyFatY { get; set; } = [];
    public ObservableCollection<WeightEntryItem> RecentWeights { get; } = [];

    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial ISeries[] VolumeSeries { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] VolumeX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] VolumeY { get; set; } = [];
    [ObservableProperty] public partial ISeries[] FrequencySeries { get; set; } = [];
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

    // Só o segmento visível é carregado (o outro carrega ao ser escolhido).
    protected override Task LoadAsync() => IsBody ? LoadBodyAsync() : LoadTrainingAsync();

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
        WeightChartTitle = $"PESO ({symbol.ToUpperInvariant()})";
        WeightSeries = ChartFactory.Line(p.Weights.Select(v => (v.Date.ToDateTime(TimeOnly.MinValue), (double)UnitConverter.ToDisplay(v.Value, unit))),
            "Peso", v => $"{v:0.#} {symbol}");
        WeightX = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
        WeightY = ChartFactory.ValueAxis(v => $"{v:0.#}", null);
        HasBodyFatChart = p.BodyFat.Count > 0;
        BodyFatSeries = ChartFactory.Line(p.BodyFat.Select(v => (v.Date.ToDateTime(TimeOnly.MinValue), (double)v.Value)),
            "Gordura corporal", v => $"{v:0.#}%");
        BodyFatX = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
        BodyFatY = ChartFactory.ValueAxis(v => $"{v:0.#}%", null);

        RecentWeights.Clear();
        foreach (var entry in p.Recent)
            RecentWeights.Add(WeightEntryItem.From(entry, null, unit, OpenWeightEntryCommand));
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

    [RelayCommand]
    private Task SelectSegment(ChipItem chip)
    {
        ChipItem.SelectOnly(Segments, chip);
        IsBody = chip.Value == 1;
        return RunAsync(LoadAsync);
    }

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
    private void SelectMode(ChipItem chip)
    {
        ChipItem.SelectOnly(Modes, chip);
        BuildCharts();
    }

    [RelayCommand]
    private Task OpenExercise(UsageItem item) => Navigation.GoToAsync(nameof(ExerciseProgressPage), Params(("id", item.Id)));
}

public sealed record SessionRow(string Date, string Best, string Volume);

public sealed partial class ExerciseProgressViewModel(AppServices services, ProgressService progress)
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

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string TypeText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial ISeries[] Series { get; set; } = [];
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
            XAxes = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
            YAxes = ChartFactory.ValueAxis(format, null);
            ChartHint = hint;
        }

        void Columns(IReadOnlyList<PeriodValue> values, Func<PeriodValue, string> label, Func<double, string> format, Func<decimal, double> map, string hint)
        {
            HasChartData = values.Any(v => v.Value > 0);
            ShowNoChartData = !HasChartData;
            Series = ChartFactory.Columns(values.Select(v => map(v.Value)), ChartTitle, format);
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
                Columns(d.WeeklyVolume, WeekLabel, v => $"{v:#,0} {symbol}", W, "Volume somado por semana.");
                break;
            case Metric.MonthlyVolume:
                Columns(d.MonthlyVolume, MonthLabel, v => $"{v:#,0} {symbol}", W, "Volume somado por mês.");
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
                Columns(d.SessionsPerWeek, WeekLabel, v => $"{v:0}", v => (double)v, "Quantidade de treinos com este exercício por semana.");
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
}
