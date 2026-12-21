using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;

namespace GymTrack.Desktop.ViewModels;

/// <summary>Grupo muscular na lista da recuperação estimada.</summary>
public sealed record RecoveryMuscleItem(string Name, string Percent, string Level, Color Color, string Detail, string Forecast)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color);
    public bool HasForecast => Forecast.Length > 0;
}

/// <summary>Estímulo dos últimos 7 dias de um grupo (barra relativa ao maior valor da lista).</summary>
public sealed record WeeklyStimulusItem(string Name, string Value, double Fraction, string Detail, string Comparison)
{
    public bool HasComparison => Comparison.Length > 0;
}

/// <summary>Ficha do programa ativo com a recuperação estimada dos grupos que trabalha.</summary>
public sealed record WorkoutSuggestionItem(Guid TemplateId, string Name, string Readiness, string Detail, Color Color, bool IsNext)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color);
}

public sealed record DeloadSignalItem(string Name, string State, string Detail, Color StateColor)
{
    public IBrush StateBrush { get; } = new SolidColorBrush(StateColor);
}

public sealed record ExerciseTrendItem(Guid ExerciseId, string Name, string Detail, string Icon, Color Color)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color);
}

/// <summary>Ícone e cor da tendência de um exercício (mesmos na lista da recuperação e na evolução do exercício).</summary>
internal static class TrendVisuals
{
    public static (string Icon, Color Color) Of(TrendStatus status) => status switch
    {
        TrendStatus.Progressing => (Icons.TrendUp, Palette.Trend(1)),
        TrendStatus.Declining => (Icons.TrendDown, Palette.Trend(-1)),
        TrendStatus.Plateau => (Icons.Equal, Palette.Warning),
        _ => (Icons.Info, Palette.TextTertiary)
    };
}

/// <summary>
/// Recuperação muscular estimada, sugestões para o próximo treino, distribuição semanal do estímulo, deload e tendência
/// dos exercícios. Tudo só leitura e informativo: iniciar um treino daqui é o mesmo que iniciar pela tela inicial.
/// </summary>
public sealed partial class RecoveryViewModel(
    AppServices services,
    MuscleRecoveryService recovery,
    TrainingIntelligenceService intelligence,
    WorkoutLauncher launcher) : BaseViewModel(services)
{
    public ObservableCollection<WorkoutSuggestionItem> Workouts { get; } = [];
    public ObservableCollection<RecoveryMuscleItem> Muscles { get; } = [];
    public ObservableCollection<WeeklyStimulusItem> Weekly { get; } = [];
    public ObservableCollection<DeloadSignalItem> DeloadSignals { get; } = [];
    public ObservableCollection<ExerciseTrendItem> Trends { get; } = [];
    public IReadOnlyList<string> HowItWorks => RecoveryText.Explanation;
    public string Disclaimer => RecoveryText.Disclaimer;
    public string NotBlocking => RecoveryText.NotBlocking;
    public string NoHistoryText => RecoveryText.NoHistory;
    public string TrendExplanation => TrendText.Explanation;
    public string DeloadExplanation => DeloadText.Explanation;
    public string DeloadAdvice => DeloadText.Advice;
    public string DeloadOptional => DeloadText.Optional;

    [ObservableProperty] public partial IReadOnlyDictionary<int, RecoveryLevel>? Levels { get; set; }
    [ObservableProperty] public partial bool HasHistory { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string RecentText { get; set; } = "";
    [ObservableProperty] public partial string RecoveredText { get; set; } = "";
    [ObservableProperty] public partial bool HasWorkouts { get; set; }
    [ObservableProperty] public partial string WorkoutsCaption { get; set; } = "";
    [ObservableProperty] public partial string WorkoutHint { get; set; } = "";
    [ObservableProperty] public partial string DeloadTitle { get; set; } = "";
    [ObservableProperty] public partial string DeloadSummary { get; set; } = "";
    [ObservableProperty] public partial IBrush DeloadBrush { get; set; } = Brushes.Transparent;
    [ObservableProperty] public partial bool ShowDeloadAdvice { get; set; }
    [ObservableProperty] public partial bool HasTrends { get; set; }
    [ObservableProperty] public partial string TrendsCaption { get; set; } = "";
    [ObservableProperty] public partial bool ShowHowItWorks { get; set; }

    protected override async Task LoadAsync()
    {
        var overview = await recovery.GetOverviewAsync();
        var analysis = await intelligence.GetAnalysisAsync();
        var report = overview.Report;
        var order = MuscleRecoveryCalculator.MuscleGroups.ToList();

        Levels = report.Muscles.ToDictionary(m => m.MuscleGroupId, m => m.Level);
        HasHistory = overview.HasHistory;
        Summary = RecoveryText.EntrySummary(report);
        RecentText = overview.RecentlyTrained.Count == 0
            ? "Nenhum grupo nas últimas 72 horas."
            : RecoveryText.Groups(overview.RecentlyTrained.Select(m => m.MuscleGroupId));
        RecoveredText = overview.MostRecovered.Count == 0
            ? overview.RecentlyTrained.Count > 0 ? "Nenhum grupo com recuperação elevada fora os treinados nas últimas 72 horas." : "Nenhum grupo com recuperação elevada."
            : RecoveryText.Groups(overview.MostRecovered.Take(6).Select(m => m.MuscleGroupId));

        Workouts.Clear();
        foreach (var w in overview.Workouts)
            Workouts.Add(new WorkoutSuggestionItem(w.TemplateId, w.Name, RecoveryText.Readiness(w.Readiness),
                RecoveryText.ReadinessDetail(w.Readiness), Palette.Recovery(w.Readiness.Level), w.IsNextInRotation));
        HasWorkouts = Workouts.Count > 0;
        WorkoutsCaption = overview.ProgramName is { } program
            ? $"Fichas de \"{program}\", da maior para a menor recuperação estimada dos grupos que trabalham."
            : "";
        WorkoutHint = overview.ProgramName is null
            ? $"{RecoveryText.NextWorkoutHint(overview)} Ative um programa para comparar as fichas."
            : RecoveryText.NextWorkoutHint(overview);

        Muscles.Clear();
        foreach (var m in report.Muscles.OrderBy(m => m.Percent).ThenBy(m => order.IndexOf(m.MuscleGroupId)))
            Muscles.Add(new RecoveryMuscleItem(MuscleGroup.NameOf(m.MuscleGroupId), RecoveryText.Percent(m.Percent),
                RecoveryText.LevelShort(m.Level), Palette.Recovery(m.Level), RecoveryText.LastTrained(m, report.At), RecoveryText.TimeToHigh(m)));

        Weekly.Clear();
        var max = Math.Max(1m, report.Muscles.Max(m => Math.Max(m.WeeklySets, m.BaselineWeeklySets ?? 0)));
        foreach (var m in report.Muscles.OrderByDescending(m => m.WeeklySets).ThenBy(m => order.IndexOf(m.MuscleGroupId)))
        {
            var detail = m.BaselineWeeklySets is null ? RecoveryText.Weekly(m) : $"{RecoveryText.Weekly(m)} · {RecoveryText.Baseline(m)}";
            Weekly.Add(new WeeklyStimulusItem(MuscleGroup.NameOf(m.MuscleGroupId), RecoveryText.WeeklyValue(m.WeeklySets),
                (double)(m.WeeklySets / max), detail, RecoveryText.WeeklyComparison(m)));
        }

        var deload = analysis.Deload;
        DeloadTitle = DeloadText.Title(deload);
        DeloadSummary = DeloadText.Summary(deload);
        ShowDeloadAdvice = deload.HasEnoughHistory && deload.Level != DeloadLevel.NotIndicated;
        DeloadBrush = Palette.Brush(!deload.HasEnoughHistory ? Palette.TextSecondary
            : deload.Level switch
            {
                DeloadLevel.Suggested => Palette.Warning,
                DeloadLevel.Consider => Palette.AccentText,
                _ => Palette.Success
            });
        DeloadSignals.Clear();
        foreach (var s in deload.Signals)
            DeloadSignals.Add(new DeloadSignalItem(DeloadText.SignalName(s.Kind), DeloadText.SignalState(s), DeloadText.SignalDetail(s),
                !s.Evaluated ? Palette.TextTertiary : s.Triggered ? Palette.Warning : Palette.Success));

        Trends.Clear();
        foreach (var t in analysis.Exercises.Where(t => t.Analysis.Status is TrendStatus.Progressing or TrendStatus.Plateau or TrendStatus.Declining))
        {
            var (icon, color) = TrendVisuals.Of(t.Analysis.Status);
            Trends.Add(new ExerciseTrendItem(t.ExerciseId, t.Name, TrendText.ListDetail(t.Analysis), icon, color));
        }
        HasTrends = Trends.Count > 0;
        var pending = analysis.Exercises.Count(t => t.Analysis.Status == TrendStatus.InsufficientData);
        TrendsCaption = pending == 0
            ? "Exercícios treinados nas últimas 8 semanas. Clique para ver os indicadores."
            : $"Exercícios treinados nas últimas 8 semanas. Clique para ver os indicadores. " +
              $"{Labels.Count(pending, "exercício ainda não tem", "exercícios ainda não têm")} sessões suficientes para a análise.";
    }

    [RelayCommand]
    private Task StartWorkout(WorkoutSuggestionItem item) => RunAsync(() => launcher.StartTemplateAsync(item.TemplateId));

    [RelayCommand]
    private Task OpenExercise(ExerciseTrendItem item) => Navigation.GoToAsync(nameof(ExerciseProgressPage), Params(("id", item.ExerciseId)));

    [RelayCommand]
    private void ToggleHowItWorks() => ShowHowItWorks = !ShowHowItWorks;
}
