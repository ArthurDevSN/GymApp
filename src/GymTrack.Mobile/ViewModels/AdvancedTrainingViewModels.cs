using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Exercício que pode entrar no lugar do atual, com os motivos da sugestão.</summary>
public sealed record SubstituteItem(Guid Id, string Name, string Subtitle, string? Reasons, ImageSource Image)
{
    public SubstituteItem(Exercise e, string? reasons) : this(e.Id, e.Name,
        $"{MuscleGroup.NameOf(e.PrimaryMuscleGroupId)} · {Labels.Equipment(e.Equipment)}{(e.IsUnilateral ? " · unilateral" : "")}",
        reasons, MediaImage.From(e.PrimaryMedia?.Path, e.PrimaryMuscleGroupId))
    {
    }

    public bool HasReasons => Reasons is not null;
}

/// <summary>
/// Troca de exercício só neste treino: sugestões do mesmo grupo muscular (motivos ao lado) e busca na biblioteca.
/// A ficha não muda; o histórico guarda o exercício feito e o planejado.
/// </summary>
public sealed partial class ExerciseSubstituteViewModel(AppServices services, SessionService sessions, ExerciseService exercises)
    : BaseViewModel(services), IQueryAttributable
{
    private readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(250));
    private Guid _id;
    private SubstituteOverview? _overview;
    private IReadOnlyList<Exercise> _all = [];

    [ObservableProperty] public partial string Heading { get; set; } = "";
    [ObservableProperty] public partial string InfoText { get; set; } = SubstitutionText.Explanation;
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial string ListTitle { get; set; } = "Sugestões";
    [ObservableProperty] public partial string EmptyText { get; set; } = "";
    [ObservableProperty] public partial SubstituteItem? Planned { get; set; }
    [ObservableProperty] public partial bool HasPlanned { get; set; }

    public ObservableCollection<SubstituteItem> Items { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        _overview = await sessions.GetSubstitutesAsync(_id);
        _all = await exercises.SearchAsync(new ExerciseFilter());
        Heading = $"Trocar {_overview.CurrentName}";
        InfoText = _overview switch
        {
            { PendingSets: 0, CompletedSets: > 0 } => SubstitutionText.AllDone(_overview.CurrentName),
            { CompletedSets: > 0 } => $"{SubstitutionText.Explanation} {SubstitutionText.PartialNote(_overview.CompletedSets, _overview.PendingSets)}",
            _ => SubstitutionText.Explanation
        };
        Planned = _overview.Planned is { } planned ? new SubstituteItem(planned, $"Planejado na ficha (no lugar dele está {_overview.CurrentName})") : null;
        HasPlanned = Planned is not null;
        Apply();
    }

    partial void OnSearchTextChanged(string value) => _searchDebounce.Run(() =>
    {
        Apply();
        return Task.CompletedTask;
    });

    private void Apply()
    {
        if (_overview is null) return;
        Items.Clear();
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            ListTitle = _overview.Suggestions.Count == 0 ? "Sem sugestões" : "Sugestões do mesmo grupo muscular";
            foreach (var option in _overview.Suggestions)
                Items.Add(new SubstituteItem(option.Exercise, SubstitutionText.Reasons(option.Reasons, option.TimesUsedForTarget)));
            EmptyText = "Nenhum outro exercício do mesmo grupo muscular na biblioteca. Busque pelo nome para escolher qualquer exercício.";
            return;
        }
        ListTitle = "Resultados da busca";
        foreach (var e in _all.Where(e => !_overview.InSession.Contains(e.Id) && SearchNormalizer.Matches($"{e.Name} {e.NameEn}", SearchText)).Take(60))
            Items.Add(new SubstituteItem(e, null));
        EmptyText = "Nenhum exercício encontrado. Os que já estão no treino ficam de fora.";
    }

    [RelayCommand]
    private Task Choose(SubstituteItem item) => RunAsync(async () =>
    {
        if (_overview is null) return;
        if (_overview is { PendingSets: 0, CompletedSets: > 0 })
        {
            await Dialogs.AlertAsync("Exercício concluído", SubstitutionText.AllDone(_overview.CurrentName));
            return;
        }
        var message = SubstitutionText.Confirm(_overview.CurrentName, item.Name);
        if (_overview.CompletedSets > 0)
            message += "\n\n" + SubstitutionText.PartialNote(_overview.CompletedSets, _overview.PendingSets);
        if (!await Dialogs.ConfirmAsync("Trocar exercício?", message, "Trocar", "Cancelar")) return;
        await sessions.SubstituteAsync(_id, item.Id);
        Services.Haptics.Success();
        await Dialogs.ToastAsync($"{item.Name} entrou no treino");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task ChoosePlanned() => Planned is { } planned ? Choose(planned) : Task.CompletedTask;
}

/// <summary>Etapa do aquecimento em edição (percentual e repetições como texto).</summary>
public sealed partial class WarmupStepItem(CalculatorsViewModel owner, int percent, int reps) : ObservableObject
{
    [ObservableProperty] public partial string PercentText { get; set; } = percent.ToString();
    [ObservableProperty] public partial string RepsText { get; set; } = reps.ToString();

    partial void OnPercentTextChanged(string value) => owner.Recalculate();
    partial void OnRepsTextChanged(string value) => owner.Recalculate();

    [RelayCommand] private void Remove() => owner.RemoveStep(this);

    public WarmupStep ToStep() => new(NumberParser.ParseInt(PercentText) ?? 0, NumberParser.ParseInt(RepsText) ?? 0);
}

/// <summary>Série de aquecimento calculada (e as anilhas de cada lado, com barra).</summary>
public sealed record WarmupRow(string Title, string Load, string? Plates)
{
    public bool HasPlates => Plates is not null;
}

/// <summary>
/// Calculadoras de aquecimento e de anilhas, na unidade de carga do perfil. A configuração (barra, anilhas, etapas e
/// descanso) é pessoal e fica salva no perfil. Aberta de um exercício do treino, pode aplicar o aquecimento a ele.
/// </summary>
public sealed partial class CalculatorsViewModel(AppServices services, SessionService sessions) : BaseViewModel(services), IQueryAttributable
{
    private static readonly decimal[] CandidatesKg = [50m, 25m, 20m, 15m, 10m, 5m, 2.5m, 2m, 1.25m, 1m, 0.5m];
    private static readonly decimal[] CandidatesLb = [55m, 45m, 35m, 25m, 15m, 10m, 5m, 2.5m, 1.25m];

    private readonly List<decimal> _sizes = [];
    private LoadingSettings? _saved;
    private Guid? _sessionExerciseId;
    private bool _hasCompletedSets;
    private decimal? _initialKg;
    private bool _suspend;
    private ObservableCollection<ChipItem>? _plateChips;

    [ObservableProperty] public partial string? ExerciseName { get; set; }
    [ObservableProperty] public partial bool HasExercise { get; set; }
    [ObservableProperty] public partial string WeightText { get; set; } = "";
    [ObservableProperty] public partial bool UseBar { get; set; } = true;
    [ObservableProperty] public partial string WeightLabel { get; set; } = "";

    [ObservableProperty] public partial string PlateTitle { get; set; } = "";
    [ObservableProperty] public partial string PlateText { get; set; } = "";
    [ObservableProperty] public partial string? PlateNote { get; set; }
    [ObservableProperty] public partial IReadOnlyList<PlateDrawItem> PlateVisual { get; set; } = [];
    [ObservableProperty] public partial string WarmupRestText { get; set; } = "";
    [ObservableProperty] public partial string WarmupEmptyText { get; set; } = "";
    [ObservableProperty] public partial bool CanApply { get; set; }
    [ObservableProperty] public partial string? ApplyNote { get; set; }

    [ObservableProperty] public partial bool ShowSettings { get; set; }
    [ObservableProperty] public partial string BarText { get; set; } = "";
    [ObservableProperty] public partial string RestText { get; set; } = "";
    [ObservableProperty] public partial string? SettingsError { get; set; }
    [ObservableProperty] public partial bool IsSettingsDirty { get; set; }

    public ObservableCollection<WarmupRow> WarmupSets { get; } = [];
    public ObservableCollection<WarmupStepItem> Steps { get; } = [];
    public ObservableCollection<ChipItem> PlateChips => _plateChips ??= [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("sessionExerciseId", out var id) && id is Guid g) _sessionExerciseId = g;
        if (query.TryGetValue("name", out var name) && name is string n) ExerciseName = n;
        if (query.TryGetValue("barbell", out var bar) && bar is bool b) UseBar = b;
        if (query.TryGetValue("weightKg", out var kg) && kg is decimal w) _initialKg = w;
        if (query.TryGetValue("hasCompletedSets", out var done) && done is bool d) _hasCompletedSets = d;
        HasExercise = _sessionExerciseId is not null;
        ApplyNote = HasExercise && _hasCompletedSets
            ? "Este exercício já tem série concluída: o aquecimento calculado serve de consulta, sem alterar o treino."
            : null;
    }

    protected override async Task LoadAsync()
    {
        if (_saved is not null) return; // volta de outra tela: mantém o que está sendo editado
        _saved = LoadingSettings.From(await Services.Settings.GetAsync());
        _suspend = true;
        WeightLabel = $"Carga de trabalho ({UnitSymbol})";
        if (_initialKg is { } kg) WeightText = NumberParser.FormatWeight(kg, Unit);
        LoadSettingsFields(_saved);
        _suspend = false;
        IsSettingsDirty = false;
        Recalculate();
    }

    private void LoadSettingsFields(LoadingSettings settings)
    {
        BarText = NumberParser.Format(settings.BarWeight);
        RestText = settings.WarmupRestSeconds?.ToString() ?? "";
        _sizes.Clear();
        _sizes.AddRange((Unit == Domain.Enums.WeightUnit.Lb ? CandidatesLb : CandidatesKg).Union(settings.Plates).Distinct().OrderByDescending(p => p));
        PlateChips.Clear();
        for (var i = 0; i < _sizes.Count; i++)
            PlateChips.Add(new ChipItem(NumberParser.Format(_sizes[i]), i, settings.Plates.Contains(_sizes[i])) { TapCommand = TogglePlateCommand });
        Steps.Clear();
        foreach (var step in settings.WarmupSteps) Steps.Add(new WarmupStepItem(this, step.Percent, step.Reps));
    }

    partial void OnWeightTextChanged(string value) => Recalculate(settingsChanged: false);
    partial void OnUseBarChanged(bool value) => Recalculate(settingsChanged: false);
    partial void OnBarTextChanged(string value) => Recalculate();
    partial void OnRestTextChanged(string value) => Recalculate();

    [RelayCommand]
    private void ToggleSettings() => ShowSettings = !ShowSettings;

    [RelayCommand]
    private void TogglePlate(ChipItem chip)
    {
        chip.IsSelected = !chip.IsSelected;
        Recalculate();
    }

    [RelayCommand]
    private async Task AddPlate()
    {
        var text = await Dialogs.PromptAsync("Outra anilha", $"Peso da anilha ({UnitSymbol})", "", keyboard: Keyboard.Numeric, maxLength: 6);
        if (NumberParser.ParseDecimal(text) is not { } weight) return;
        weight = Math.Round(weight, 2);
        var kg = UnitConverter.ToKg(weight, Unit);
        if (kg < PlateInventory.MinPlateKg || kg > PlateInventory.MaxPlateKg)
        {
            await Dialogs.ToastAsync($"Informe uma anilha entre {Labels.Weight(PlateInventory.MinPlateKg, Unit)} e {Labels.Weight(PlateInventory.MaxPlateKg, Unit)}.");
            return;
        }
        if (!_sizes.Contains(weight))
        {
            _sizes.Add(weight);
            PlateChips.Add(new ChipItem(NumberParser.Format(weight), _sizes.Count - 1, true) { TapCommand = TogglePlateCommand });
        }
        else PlateChips.First(c => _sizes[c.Value] == weight).IsSelected = true;
        Recalculate();
    }

    [RelayCommand]
    private void AddStep()
    {
        if (Steps.Count >= WarmupScheme.MaxSteps) return;
        var last = Steps.LastOrDefault()?.ToStep();
        Steps.Add(new WarmupStepItem(this, Math.Min(WarmupScheme.MaxPercent, (last?.Percent ?? 30) + 10), Math.Max(1, (last?.Reps ?? 6) - 2)));
        Recalculate();
    }

    internal void RemoveStep(WarmupStepItem step)
    {
        if (Steps.Count <= 1) return;
        Steps.Remove(step);
        Recalculate();
    }

    /// <summary>Configuração como está nos campos (para o cálculo ao vivo) e o primeiro problema encontrado.</summary>
    private (LoadingSettings Settings, string? Error) Edited()
    {
        var saved = _saved!;
        string? error = null;
        var bar = NumberParser.ParseDecimal(BarText);
        if (bar is null || bar < 0 || UnitConverter.ToKg(bar.Value, Unit) > PlateInventory.MaxBarKg)
        {
            error = $"Peso da barra: informe de 0 a {Labels.Weight(PlateInventory.MaxBarKg, Unit)}.";
            bar = saved.BarWeight;
        }
        var plates = PlateChips.Where(c => c.IsSelected).Select(c => _sizes[c.Value]).ToList();
        if (plates.Count == 0) error ??= "Escolha pelo menos uma anilha.";
        else if (!PlateInventory.IsValid(plates.Select(p => UnitConverter.ToKg(p, Unit)).ToList()))
            error ??= $"Anilhas: escolha de 1 a {PlateInventory.MaxSizes} pesos entre {Labels.Weight(PlateInventory.MinPlateKg, Unit)} e {Labels.Weight(PlateInventory.MaxPlateKg, Unit)}.";
        var steps = Steps.Select(s => s.ToStep()).ToList();
        if (!WarmupScheme.IsValid(steps))
        {
            error ??= $"Aquecimento: percentuais crescentes entre {WarmupScheme.MinPercent}% e {WarmupScheme.MaxPercent}% e de 1 a {WarmupScheme.MaxReps} repetições.";
            steps = [.. saved.WarmupSteps];
        }
        int? rest = null;
        if (RestText.Trim().Length > 0)
        {
            rest = NumberParser.ParseSeconds(RestText);
            if (rest is null or < 0 or > 1800)
            {
                error ??= "Descanso do aquecimento: de 0 a 1800 segundos (ou vazio para usar o do exercício).";
                rest = saved.WarmupRestSeconds;
            }
        }
        return (saved with { BarWeight = bar.Value, Plates = plates, WarmupSteps = steps, WarmupRestSeconds = rest }, error);
    }

    internal void Recalculate(bool settingsChanged = true)
    {
        if (_suspend || _saved is null) return;
        if (settingsChanged) IsSettingsDirty = true;
        var (settings, error) = Edited();
        SettingsError = error;
        var unit = Unit;
        var target = NumberParser.ParseDecimal(WeightText);

        WarmupSets.Clear();
        WarmupRestText = LoadingText.Rest(settings.WarmupRestSeconds);
        if (target is not { } weight || weight <= 0)
        {
            PlateTitle = "Informe a carga";
            PlateText = UseBar ? $"Barra de {LoadingText.Amount(settings.BarWeight, unit)}" : "";
            PlateNote = null;
            PlateVisual = [];
            WarmupEmptyText = "Informe a carga de trabalho para calcular o aquecimento.";
            CanApply = false;
            return;
        }
        weight = Math.Min(weight, PlateCalculator.MaxTarget);

        if (UseBar)
        {
            var result = PlateCalculator.Calculate(weight, settings.BarWeight, settings.Plates);
            var load = result.Best;
            if (result.IsBelowBar)
            {
                PlateTitle = "Carga menor que a barra";
                PlateText = $"A barra sozinha pesa {LoadingText.Amount(settings.BarWeight, unit)}.";
                PlateNote = null;
                PlateVisual = [];
            }
            else if (load is not null)
            {
                PlateTitle = load.IsBarOnly ? "Só a barra" : LoadingText.PerSide(load.PerSide, unit);
                PlateText = LoadingText.Plates(load.PlatesPerSide, unit);
                var other = load == result.Below ? result.Above : result.Below;
                PlateNote = result.Exact is not null
                    ? $"Total: {LoadingText.Amount(load.Total, unit)} (barra de {LoadingText.Amount(settings.BarWeight, unit)})"
                    : $"{LoadingText.Amount(weight, unit)} não fecha com estas anilhas. Mais próxima: {LoadingText.Amount(load.Total, unit)}"
                      + (other is not null ? $" (ou {LoadingText.Amount(other.Total, unit)})" : "") + ".";
                PlateVisual = PlateDrawItem.From(load.PlatesPerSide, settings.Plates);
            }
        }
        else
        {
            PlateTitle = "Sem barra";
            PlateText = "Halteres, máquinas e polias: o aquecimento usa o incremento de carga do perfil.";
            PlateNote = null;
            PlateVisual = [];
        }

        var plan = settings.Warmup(weight, UseBar);
        foreach (var (set, i) in plan.Select((s, i) => (s, i + 1)))
        {
            string? plates = null;
            if (UseBar && PlateCalculator.Calculate(set.Weight, settings.BarWeight, settings.Plates).Best is { } warm)
                plates = warm.IsBarOnly ? "Só a barra" : $"{LoadingText.Plates(warm.PlatesPerSide, unit)} de cada lado";
            WarmupSets.Add(new WarmupRow($"{i}ª · {set.Percent}%", $"{LoadingText.Amount(set.Weight, unit)} × {set.Reps}", plates));
        }
        WarmupEmptyText = plan.Count == 0 ? "Carga baixa demais para séries de aquecimento com estes percentuais." : "";
        CanApply = HasExercise && !_hasCompletedSets && plan.Count > 0;
    }

    [RelayCommand]
    private Task SaveSettings() => RunAsync(async () =>
    {
        var (settings, error) = Edited();
        if (error is not null)
        {
            await Dialogs.AlertAsync("Configuração inválida", error);
            return;
        }
        await Services.Settings.UpdateAsync(settings.ApplyTo);
        _saved = settings;
        IsSettingsDirty = false;
        await Dialogs.ToastAsync("Configuração das calculadoras salva");
    });

    [RelayCommand]
    private Task ResetSettings() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Restaurar padrões?", "Barra, anilhas e aquecimento voltam aos valores padrão da unidade de carga.", "Restaurar"))
            return;
        await Services.Settings.UpdateAsync(s =>
        {
            s.BarWeightKg = null;
            s.AvailablePlatesKg = null;
            s.WarmupScheme = null;
            s.WarmupRestSeconds = null;
        });
        _saved = LoadingSettings.From(await Services.Settings.GetAsync());
        _suspend = true;
        LoadSettingsFields(_saved);
        _suspend = false;
        IsSettingsDirty = false;
        Recalculate(settingsChanged: false);
    });

    [RelayCommand]
    private Task Apply() => RunAsync(async () =>
    {
        if (_sessionExerciseId is not { } id || NumberParser.ParseDecimal(WeightText) is not { } weight) return;
        var (settings, _) = Edited();
        var plan = settings.Warmup(Math.Min(weight, PlateCalculator.MaxTarget), UseBar);
        if (plan.Count == 0) return;
        if (!await Dialogs.ConfirmAsync("Aplicar ao treino?",
                $"As séries de aquecimento de {ExerciseName} passam a ser as {plan.Count} calculadas, antes das séries de trabalho. A ficha não muda.",
                "Aplicar"))
            return;
        await sessions.ApplyWarmupAsync(id, plan.Select(w => new WarmupSetInput(UnitConverter.ToKg(w.Weight, Unit), w.Reps)).ToList());
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Aquecimento aplicado ao treino");
        await Navigation.GoBackAsync();
    });
}

/// <summary>Anilha desenhada: peso, altura relativa (0–1) e cor pela posição entre os pesos disponíveis.</summary>
public sealed record PlateDrawItem(decimal Weight, float Height, Color Color)
{
    public static IReadOnlyList<PlateDrawItem> From(IReadOnlyList<decimal> perSide, IReadOnlyList<decimal> available)
    {
        var sizes = available.Distinct().OrderByDescending(p => p).ToList();
        var max = sizes.Count > 0 ? sizes[0] : 1m;
        Color[] colors = [Palette.Danger, Palette.Info, Palette.ChartAccent, Palette.Success, Palette.TextSecondary];
        return perSide.Select(p =>
        {
            var rank = sizes.IndexOf(p);
            var height = (float)Math.Clamp(0.35 + 0.65 * Math.Sqrt((double)(p / max)), 0.35, 1.0);
            return new PlateDrawItem(p, height, rank >= 0 && rank < colors.Length ? colors[rank] : Palette.TextTertiary);
        }).ToList();
    }
}
