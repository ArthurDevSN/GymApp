using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;

namespace GymTrack.Desktop.ViewModels;

/// <summary>Execução do treino. Cada alteração é salva automaticamente.</summary>
public sealed partial class SessionViewModel : BaseViewModel, IQueryAttributable
{
    private readonly SessionService _sessions;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly Debouncer _notesDebounce = new(TimeSpan.FromMilliseconds(800));
    private DispatcherTimer? _clock;
    private Guid _id;
    private DateTime _startedAt;
    private DateTime? _pausedAt;
    private int _pausedSeconds;

    public SessionViewModel(AppServices services, SessionService sessions, RestTimerService timer) : base(services)
    {
        _sessions = sessions;
        Timer = timer;
    }

    public RestTimerService Timer { get; }

    public ObservableCollection<SessionExerciseItem> Exercises { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "Treino";
    [ObservableProperty] public partial string? Subtitle { get; set; }
    [ObservableProperty] public partial string ElapsedText { get; set; } = "00:00";
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial string VolumeText { get; set; } = "";
    [ObservableProperty] public partial double CompletionProgress { get; set; }
    [ObservableProperty] public partial bool IsPaused { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    internal HapticsService Haptics => Services.Haptics;
    internal bool AutoStartRest => Services.Settings.Current.AutoStartRestTimer;
    internal bool ShowRpe => Services.Settings.Current.ShowRpe;
    internal bool ShowRir => Services.Settings.Current.ShowRir;
    internal SessionService SessionService => _sessions;
    internal IDialogService DialogService => Dialogs;
    internal INavigationService NavigationService => Navigation;

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        await FlushAllAsync();
        var session = await _sessions.GetAsync(_id);
        if (session is null || !session.IsActive)
        {
            await Dialogs.AlertAsync("Treino indisponível", "Este treino já foi finalizado ou descartado.");
            await Navigation.GoToAsync("//home");
            return;
        }
        var contexts = await _sessions.GetExerciseContextsAsync(_id);

        Title = session.Name;
        Subtitle = session.ProgramName is null ? "Treino livre" : $"{session.ProgramName}{(session.TemplateVersionNumber is { } v ? $" · v{v}" : "")}";
        _startedAt = session.StartedAt;
        _pausedAt = session.PausedAt;
        _pausedSeconds = session.PausedSeconds;
        IsPaused = session.Status == SessionStatus.Paused;
        Notes = session.Notes;

        Exercises.Clear();
        var index = 0;
        var ordered = session.OrderedExercises.ToList();
        foreach (var item in ordered)
            Exercises.Add(new SessionExerciseItem(this, item, contexts.GetValueOrDefault(item.Id), Unit, ++index, ordered.Count));
        IsEmpty = Exercises.Count == 0;
        UpdateStats();
        TickClock();
        StartClock();
    }

    public void StartClock()
    {
        Timer.Finished -= OnRestFinished;
        Timer.Finished += OnRestFinished;
        if (_clock is not null) return;
        // Este construtor já inicia o timer.
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, Dispatcher.UIThread, (_, _) => TickClock());
    }

    public override void OnDisappearing()
    {
        Timer.Finished -= OnRestFinished;
        _clock?.Stop();
        _clock = null;
        _ = FlushAllAsync();
    }

    // Grava na hora as séries editadas há menos de 0,7 s quando a janela perde o foco ou vai ser fechada.
    public override void OnAppDeactivated() => _ = FlushAllAsync();

    public override Task FlushPendingAsync() => FlushAllAsync();

    private void TickClock()
    {
        if (_startedAt == default) return;
        var end = _pausedAt ?? DateTime.UtcNow;
        var elapsed = end - _startedAt - TimeSpan.FromSeconds(_pausedSeconds);
        ElapsedText = Labels.Clock(elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed);
    }

    internal void UpdateStats()
    {
        var sets = Exercises.SelectMany(e => e.Sets).ToList();
        var done = sets.Count(s => s.IsCompleted);
        ProgressText = $"{done}/{sets.Count} séries";
        CompletionProgress = sets.Count == 0 ? 0 : (double)done / sets.Count;
        var volume = Exercises.Sum(e => e.Sets.Where(s => s.IsCompleted).Sum(s => s.Volume));
        VolumeText = volume > 0 ? Labels.Volume(volume, Unit) : "0 " + UnitSymbol;
    }

    /// <summary>Executa gravações em sequência (evita condições de corrida no salvamento automático).</summary>
    internal async Task SaveAsync(Func<Task> action)
    {
        await _saveLock.WaitAsync();
        try
        {
            await RunAsync(action, showBusy: false);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal async Task FlushAllAsync()
    {
        foreach (var set in Exercises.SelectMany(e => e.Sets).ToList())
            await set.FlushAsync();
        await _notesDebounce.FlushAsync(SaveNotesAsync);
    }

    partial void OnNotesChanged(string? value)
    {
        if (!IsLoaded) return;
        _notesDebounce.Run(SaveNotesAsync);
    }

    private Task SaveNotesAsync() => SaveAsync(() => _sessions.UpdateNotesAsync(_id, Notes));

    internal void StartRest(SessionExerciseItem exercise, string label)
    {
        if (exercise.RestSeconds <= 0) return;
        Timer.Start(exercise.RestSeconds, label);
    }

    private void OnRestFinished(object? sender, EventArgs e)
    {
        Services.Haptics.Success();
        _ = Dialogs.ToastAsync("Descanso finalizado — próxima série!");
    }

    internal async Task ReloadAsync() => await RunAsync(LoadAsync, showBusy: false);

    [RelayCommand]
    private Task TogglePause() => RunAsync(async () =>
    {
        await FlushAllAsync();
        if (IsPaused)
        {
            await _sessions.ResumeAsync(_id);
            await Dialogs.ToastAsync("Treino retomado");
        }
        else
        {
            await _sessions.PauseAsync(_id);
            await Dialogs.ToastAsync("Treino pausado — o tempo pausado não conta na duração");
        }
        var session = await _sessions.GetAsync(_id);
        _pausedAt = session?.PausedAt;
        _pausedSeconds = session?.PausedSeconds ?? 0;
        IsPaused = session?.Status == SessionStatus.Paused;
        TickClock();
    }, showBusy: false);

    [RelayCommand]
    private Task Finish() => RunAsync(async () =>
    {
        await FlushAllAsync();
        var sets = Exercises.SelectMany(e => e.Sets).ToList();
        var pending = sets.Count(s => !s.IsCompleted);
        var message = pending == 0
            ? "Todas as séries foram concluídas. Bom treino!"
            : $"{pending} série{(pending == 1 ? "" : "s")} não concluída{(pending == 1 ? "" : "s")} {(pending == 1 ? "ficará" : "ficarão")} registrada{(pending == 1 ? "" : "s")} como não realizada{(pending == 1 ? "" : "s")}.";
        if (!await Dialogs.ConfirmAsync("Finalizar treino?", message, "Finalizar", "Continuar treinando")) return;
        var summary = await _sessions.FinishAsync(_id);
        Timer.Cancel();
        Services.Haptics.Success();
        await Navigation.GoToAsync($"../{nameof(SessionSummaryPage)}", Params(("summary", summary)));
    });

    [RelayCommand]
    private Task Discard() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Descartar treino?", "Este treino em andamento e todas as séries registradas nele serão apagados.", "Descartar", "Cancelar"))
            return;
        await _sessions.CancelAsync(_id);
        Timer.Cancel();
        await Navigation.GoToAsync("//home");
    });

    [RelayCommand]
    private Task More() => RunAsync(async () =>
    {
        var choice = await Dialogs.ChooseAsync(Title, [IsPaused ? "Retomar treino" : "Pausar treino", "Adicionar exercício"], destructive: "Descartar treino");
        switch (choice)
        {
            case "Retomar treino" or "Pausar treino": await TogglePause(); break;
            case "Adicionar exercício": await AddExercise(); break;
            case "Descartar treino": await Discard(); break;
        }
    }, showBusy: false);

    [RelayCommand]
    private Task AddExercise() => Navigation.GoToAsync(nameof(ExercisePickerPage), Params(
        ("title", "Adicionar ao treino"),
        ("onSelected", new Action<IReadOnlyList<Guid>>(ids => MainThread.BeginInvokeOnMainThread(async () =>
        {
            foreach (var id in ids)
                await SaveAsync(() => _sessions.AddExerciseAsync(_id, id));
            await ReloadAsync();
        })))));

    [RelayCommand] private void TimerPause() => Timer.TogglePause();
    [RelayCommand] private void TimerAdd15() => Timer.Add(15);
    [RelayCommand] private void TimerAdd30() => Timer.Add(30);
    [RelayCommand] private void TimerRestart() => Timer.Restart();
    [RelayCommand] private void TimerCancel() => Timer.Cancel();
}

public sealed partial class SessionExerciseItem : ObservableObject
{
    private readonly SessionViewModel _owner;
    private readonly WorkoutSessionExercise _model;
    private decimal? _maxWeight;
    private decimal? _maxE1rm;
    private readonly Dictionary<decimal, int> _repsAtWeight;
    private int? _maxReps;
    private int? _maxDuration;
    private readonly bool _hasHistory;

    public SessionExerciseItem(SessionViewModel owner, WorkoutSessionExercise model, ExerciseContext? context, WeightUnit unit, int position, int total)
    {
        _owner = owner;
        _model = model;
        Unit = unit;
        Id = model.Id;
        ExerciseId = model.ExerciseId;
        Name = model.ExerciseName;
        Type = model.ExerciseType;
        IsUnilateral = model.IsUnilateral;
        RestSeconds = model.RestSeconds;
        Image = MediaImage.From(model.ImagePath, model.MuscleGroupId);
        PositionText = $"{position}/{total}";

        var plan = ExerciseMetrics.UsesDuration(Type)
            ? $"{model.PlannedSets} × {(model.PlannedDurationSeconds is { } d ? Labels.Duration(d) : "tempo livre")}"
            : $"{model.PlannedSets} × {Labels.RepsRange(model.RepsMin, model.RepsMax)}";
        if (model.WarmupSets > 0) plan = $"{model.WarmupSets} aq. + {plan}";
        Subtitle = $"{plan} · descanso {Labels.Duration(model.RestSeconds)}{(IsUnilateral ? " · por lado" : "")}";
        PlannedNotes = model.PlannedNotes;
        Notes = model.Notes;

        var bests = context?.Bests ?? ExerciseBests.Empty;
        _maxWeight = bests.MaxWeight;
        _maxE1rm = bests.MaxEstimatedOneRepMax;
        _repsAtWeight = new Dictionary<decimal, int>(bests.RepsAtWeight);
        _maxReps = bests.MaxReps;
        _maxDuration = bests.MaxDuration;
        _hasHistory = context?.Last is not null;

        if (context?.Last is { } last)
        {
            LastText = $"Último ({Labels.DateShort(last.Date)}): " + string.Join(" · ", last.Sets.Where(s => s.SetType != SetType.Warmup)
                .Select(s => Labels.SetSummary(Type, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, unit).Replace(" kg", "").Replace(" lb", "")));
        }
        else LastText = "Primeira vez neste exercício";

        if (context?.Suggestion is { WeightKg: { } suggested } suggestion && ExerciseMetrics.UsesWeight(Type))
        {
            SuggestedWeightKg = suggested;
            SuggestionText = $"Sugestão: {Labels.Weight(suggested, unit)}{(suggestion.TargetReps is { } r ? $" × {r}" : "")} — {suggestion.Reason}"
                + (suggestion.Note is { Length: > 0 } note ? $"\n{note}" : "");
            SuggestionIsIncrease = suggestion.IsIncrease;
        }

        var lastWarmups = context?.Last?.Sets.Where(s => s.SetType == SetType.Warmup).ToList() ?? [];
        var lastWorking = context?.Last?.Sets.Where(s => s.SetType != SetType.Warmup).ToList() ?? [];
        int warmIndex = 0, workIndex = 0;
        foreach (var set in model.OrderedSets)
        {
            PerformedSetDto? previous = set.SetType == SetType.Warmup
                ? warmIndex < lastWarmups.Count ? lastWarmups[warmIndex++] : null
                : workIndex < lastWorking.Count ? lastWorking[workIndex++] : null;
            Sets.Add(new SessionSetItem(this, set, previous));
        }
        RenumberBadges();
        UpdateHeader();
    }

    public Guid Id { get; }
    public Guid ExerciseId { get; }
    public string Name { get; }
    public string Subtitle { get; }
    public string PositionText { get; }
    public ExerciseType Type { get; }
    public bool IsUnilateral { get; }
    public int RestSeconds { get; private set; }
    public Bitmap? Image { get; }
    public WeightUnit Unit { get; }
    public string LastText { get; }
    public string? PlannedNotes { get; }
    public bool HasPlannedNotes => !string.IsNullOrWhiteSpace(PlannedNotes);
    public decimal? SuggestedWeightKg { get; }
    public string? SuggestionText { get; }
    public bool HasSuggestion => SuggestionText is not null;
    public bool SuggestionIsIncrease { get; }
    public bool IsRepBased => !ExerciseMetrics.UsesDuration(Type);
    public bool IsTimeBased => ExerciseMetrics.UsesDuration(Type);
    public bool ShowWeight => ExerciseMetrics.UsesWeight(Type);
    public bool ShowDistance => ExerciseMetrics.UsesDistance(Type);
    public bool IsBodyweightOnly => IsRepBased && !ShowWeight;
    public bool ShowRpeRir => _owner.ShowRpe || _owner.ShowRir;
    public bool ShowRpe => _owner.ShowRpe;
    public bool ShowRir => _owner.ShowRir;
    public string WeightHeader => (Type switch
    {
        ExerciseType.WeightedBodyweight => "+",
        ExerciseType.AssistedBodyweight => "−",
        _ => ""
    }) + UnitConverter.Symbol(Unit).ToUpperInvariant();

    public ObservableCollection<SessionSetItem> Sets { get; } = [];

    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string DoneText { get; set; } = "";
    [ObservableProperty] public partial bool IsDone { get; set; }

    internal SessionViewModel Owner => _owner;

    internal void UpdateHeader()
    {
        var done = Sets.Count(s => s.IsCompleted);
        DoneText = $"{done}/{Sets.Count}";
        IsDone = Sets.Count > 0 && done == Sets.Count;
        _owner.UpdateStats();
    }

    internal void RenumberBadges()
    {
        var working = 0;
        var number = 0;
        foreach (var set in Sets)
        {
            number++;
            if (set.SetType != SetType.Warmup) working++;
            set.Number = number;
            set.Badge = Labels.SetBadge(set.SetType, working);
        }
    }

    /// <summary>Verifica (e atualiza) recordes pessoais em tempo real ao concluir uma série.</summary>
    internal string? CheckRecord(SessionSetItem set)
    {
        if (!_hasHistory || set.SetType == SetType.Warmup) return null;
        var weight = set.WeightKg;
        var reps = set.Reps;
        string? message = null;
        if (ExerciseMetrics.UsesWeight(Type) && !ExerciseMetrics.LowerWeightIsBetter(Type) && weight > 0 && reps > 0)
        {
            var key = Math.Round(weight.Value, 2);
            var e1rm = ExerciseMetrics.HasOneRepMax(Type) ? OneRepMaxCalculator.Estimate(weight, reps) : null;
            if (_maxWeight is { } mw && weight > mw) message = $"Novo recorde de carga: {Labels.Weight(weight.Value, Unit)}!";
            else if (e1rm is { } est && _maxE1rm is { } me && est > me) message = $"Novo 1RM estimado: {Labels.Weight(est, Unit)}!";
            else if (_repsAtWeight.TryGetValue(key, out var best) && reps > best) message = $"Recorde de repetições com {Labels.Weight(weight.Value, Unit)}: {reps}!";
            if (_maxWeight is null || weight > _maxWeight) _maxWeight = weight;
            if (e1rm is { } newE1rm && (_maxE1rm is null || newE1rm > _maxE1rm)) _maxE1rm = newE1rm;
            if (!_repsAtWeight.TryGetValue(key, out var current) || reps > current) _repsAtWeight[key] = reps.Value;
        }
        else if (ExerciseMetrics.UsesReps(Type) && !ExerciseMetrics.HasVolume(Type) && reps > 0)
        {
            if (_maxReps is { } mr && reps > mr) message = $"Recorde de repetições: {reps}!";
            if (_maxReps is null || reps > _maxReps) _maxReps = reps;
        }
        else if (ExerciseMetrics.UsesDuration(Type) && set.DurationSeconds > 0)
        {
            if (_maxDuration is { } md && set.DurationSeconds > md) message = $"Recorde de duração: {Labels.Duration(set.DurationSeconds.Value)}!";
            if (_maxDuration is null || set.DurationSeconds > _maxDuration) _maxDuration = set.DurationSeconds;
        }
        return message;
    }

    internal string NextLabel(SessionSetItem completed)
    {
        var next = Sets.SkipWhile(s => s != completed).Skip(1).FirstOrDefault(s => !s.IsCompleted);
        return next is null ? $"{Name} concluído" : $"{Name} — série {next.Badge}";
    }

    [RelayCommand]
    private async Task AddSet()
    {
        await _owner.SaveAsync(async () =>
        {
            await FlushSetsAsync();
            await _owner.SessionService.AddSetAsync(Id);
        });
        await _owner.ReloadAsync();
    }

    [RelayCommand]
    private void ApplySuggestion()
    {
        if (SuggestedWeightKg is not { } kg) return;
        foreach (var set in Sets.Where(s => !s.IsCompleted && s.SetType != SetType.Warmup))
            set.WeightText = NumberParser.FormatWeight(kg, Unit);
        _ = _owner.DialogService.ToastAsync("Carga sugerida aplicada às séries pendentes");
    }

    [RelayCommand]
    private void StartRest() => _owner.StartRest(this, Name);

    [RelayCommand]
    private Task Zoom() => _owner.NavigationService.GoToAsync(nameof(ImageViewerPage), new Dictionary<string, object>
    {
        ["path"] = _model.ImagePath ?? "",
        ["group"] = _model.MuscleGroupId,
        ["title"] = Name,
        ["caption"] = ""
    });

    [RelayCommand]
    private async Task Menu()
    {
        const string up = "Mover para cima", down = "Mover para baixo", rest = "Alterar descanso", notes = "Observações do exercício",
            progress = "Ver evolução", remove = "Remover do treino";
        var choice = await _owner.DialogService.ChooseAsync(Name, [up, down, rest, notes, progress], destructive: remove);
        switch (choice)
        {
            case up or down:
                await _owner.SaveAsync(() => _owner.SessionService.MoveExerciseAsync(Id, choice == up ? -1 : 1));
                await _owner.ReloadAsync();
                break;
            case rest:
                var text = await _owner.DialogService.PromptAsync("Descanso", "Tempo de descanso entre séries (segundos ou m:ss)", RestSeconds.ToString(), keyboard: Keyboard.Text, maxLength: 6);
                if (text is null) return;
                var seconds = NumberParser.ParseSeconds(text);
                if (seconds is null) return;
                await _owner.SaveAsync(async () =>
                {
                    await _owner.SessionService.UpdateExerciseAsync(Id, Notes, seconds.Value);
                    RestSeconds = seconds.Value;
                });
                break;
            case notes:
                var note = await _owner.DialogService.PromptAsync("Observações", "Anotações sobre este exercício neste treino", Notes ?? "", maxLength: 1000);
                if (note is null) return;
                await _owner.SaveAsync(async () =>
                {
                    await _owner.SessionService.UpdateExerciseAsync(Id, note, RestSeconds);
                    Notes = string.IsNullOrWhiteSpace(note) ? null : note;
                });
                break;
            case progress:
                await _owner.NavigationService.GoToAsync(nameof(ExerciseProgressPage), new Dictionary<string, object> { ["id"] = ExerciseId });
                break;
            case remove:
                if (!await _owner.DialogService.ConfirmAsync("Remover exercício?", $"\"{Name}\" e suas séries serão removidos deste treino (a ficha não é alterada).", "Remover"))
                    return;
                await _owner.SaveAsync(() => _owner.SessionService.RemoveExerciseAsync(Id));
                await _owner.ReloadAsync();
                break;
        }
    }

    private async Task FlushSetsAsync()
    {
        foreach (var set in Sets) await set.FlushAsync(insideLock: true);
    }
}

public sealed partial class SessionSetItem : ObservableObject
{
    private readonly SessionExerciseItem _exercise;
    private readonly PerformedSetDto? _previous;
    private readonly Debouncer _debounce = new(TimeSpan.FromMilliseconds(700));
    private readonly int? _targetReps;
    private bool _dirty;
    private bool _initializing = true;

    public SessionSetItem(SessionExerciseItem exercise, WorkoutSessionSet set, PerformedSetDto? previous)
    {
        _exercise = exercise;
        _previous = previous;
        Id = set.Id;
        SetType = set.SetType;
        IsCompleted = set.IsCompleted;
        _targetReps = set.TargetReps;
        var unit = exercise.Unit;
        WeightText = NumberParser.FormatWeight(set.WeightKg, unit);
        RepsText = set.Reps?.ToString() ?? "";
        DurationText = set.DurationSeconds?.ToString() ?? "";
        DistanceText = NumberParser.Format(set.DistanceMeters);
        RpeText = NumberParser.Format(set.Rpe);
        RirText = set.Rir?.ToString() ?? "";
        Notes = set.Notes;
        PreviousText = previous is null
            ? "—"
            : Labels.SetSummary(exercise.Type, previous.WeightKg, previous.Reps, previous.DurationSeconds, previous.DistanceMeters, unit)
                .Replace(" kg", "").Replace(" lb", "").Replace("× ", "×");
        _initializing = false;
        UpdateTrend();
    }

    public Guid Id { get; }
    public string PreviousText { get; }
    public bool ShowWeight => _exercise.ShowWeight;
    public bool IsRepBased => _exercise.IsRepBased;
    public bool IsTimeBased => _exercise.IsTimeBased;
    public bool ShowDistance => _exercise.ShowDistance;
    public bool ShowRpe => _exercise.ShowRpe;
    public bool ShowRir => _exercise.ShowRir;
    public bool ShowRpeRir => _exercise.ShowRpeRir;
    public bool IsBodyweightOnly => IsRepBased && !ShowWeight;
    public bool IsDurationOnly => IsTimeBased && !ShowDistance;

    [ObservableProperty] public partial int Number { get; set; }
    [ObservableProperty] public partial string Badge { get; set; } = "";
    [ObservableProperty] public partial SetType SetType { get; set; }
    [ObservableProperty] public partial bool IsCompleted { get; set; }
    [ObservableProperty] public partial bool IsRecord { get; set; }
    [ObservableProperty] public partial string WeightText { get; set; } = "";
    [ObservableProperty] public partial string RepsText { get; set; } = "";
    [ObservableProperty] public partial string DurationText { get; set; } = "";
    [ObservableProperty] public partial string DistanceText { get; set; } = "";
    [ObservableProperty] public partial string RpeText { get; set; } = "";
    [ObservableProperty] public partial string RirText { get; set; } = "";
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string TrendIcon { get; set; } = "";
    [ObservableProperty] public partial IBrush TrendBrush { get; set; } = Brushes.Transparent;
    [ObservableProperty] public partial bool IsWarmup { get; set; }

    public decimal? WeightKg => NumberParser.WeightToKg(WeightText, _exercise.Unit);
    public int? Reps => NumberParser.ParseInt(RepsText);
    public int? DurationSeconds => NumberParser.ParseSeconds(DurationText);
    public decimal Volume => VolumeCalculator.SetVolume(_exercise.Type, _exercise.IsUnilateral, true, WeightKg, Reps);

    partial void OnSetTypeChanged(SetType value) => IsWarmup = value == SetType.Warmup;
    partial void OnWeightTextChanged(string value) => Changed();
    partial void OnRepsTextChanged(string value) => Changed();
    partial void OnDurationTextChanged(string value) => Changed();
    partial void OnDistanceTextChanged(string value) => Changed();
    partial void OnRpeTextChanged(string value) => Changed();
    partial void OnRirTextChanged(string value) => Changed();

    private void Changed()
    {
        if (_initializing) return;
        _dirty = true;
        UpdateTrend();
        if (IsCompleted) _exercise.UpdateHeader();
        _debounce.Run(() => FlushAsync());
    }

    private void UpdateTrend()
    {
        if (_previous is null || (WeightText.Length == 0 && RepsText.Length == 0 && DurationText.Length == 0))
        {
            TrendIcon = "";
            return;
        }
        var current = new PerformedSet(SetType, WeightKg, Reps, DurationSeconds, NumberParser.ParseDecimal(DistanceText));
        var previous = new PerformedSet(_previous.SetType, _previous.WeightKg, _previous.Reps, _previous.DurationSeconds, _previous.DistanceMeters);
        var sign = PerformanceComparer.Compare(_exercise.Type, previous, current);
        TrendIcon = sign > 0 ? Icons.ArrowUp : sign < 0 ? Icons.ArrowDown : Icons.Equal;
        TrendBrush = Palette.Brush(Palette.Trend(sign));
    }

    private SetUpdate ToUpdate() => new(
        Id,
        Reps,
        ExerciseMetrics.UsesWeight(_exercise.Type) ? WeightKg : null,
        ExerciseMetrics.UsesDuration(_exercise.Type) ? DurationSeconds : null,
        ExerciseMetrics.UsesDistance(_exercise.Type) ? NumberParser.ParseDecimal(DistanceText) : null,
        NumberParser.ParseDecimal(RpeText),
        NumberParser.ParseInt(RirText),
        SetType,
        Notes);

    /// <summary>Grava imediatamente alterações pendentes desta série.</summary>
    public async Task FlushAsync(bool insideLock = false)
    {
        _debounce.Cancel();
        if (!_dirty) return;
        _dirty = false;
        var update = ToUpdate();
        if (insideLock) await _exercise.Owner.SessionService.UpdateSetAsync(update);
        else await _exercise.Owner.SaveAsync(() => _exercise.Owner.SessionService.UpdateSetAsync(update));
    }

    [RelayCommand]
    private Task ToggleComplete() => _exercise.Owner.SaveAsync(async () =>
    {
        if (!IsCompleted && RepsText.Length == 0 && _targetReps is { } target && ExerciseMetrics.UsesReps(_exercise.Type))
            RepsText = target.ToString();
        if (_dirty)
        {
            _dirty = false;
            _debounce.Cancel();
            await _exercise.Owner.SessionService.UpdateSetAsync(ToUpdate());
        }
        var result = await _exercise.Owner.SessionService.SetCompletedAsync(Id, !IsCompleted);
        IsCompleted = result.IsCompleted;
        if (IsCompleted)
        {
            var record = _exercise.CheckRecord(this);
            IsRecord = record is not null;
            if (record is not null)
            {
                _exercise.Owner.Haptics.Success();
                await _exercise.Owner.DialogService.ToastAsync(record, longDuration: true);
            }
            else _exercise.Owner.Haptics.Tap();
            if (_exercise.Owner.AutoStartRest) _exercise.Owner.StartRest(_exercise, _exercise.NextLabel(this));
        }
        else IsRecord = false;
        _exercise.UpdateHeader();
    });

    [RelayCommand]
    private async Task ChangeType()
    {
        var types = Enum.GetValues<SetType>();
        var choice = await _exercise.Owner.DialogService.ChooseAsync($"Série {Number}", types.Select(Labels.SetKind), destructive: "Remover série");
        if (choice is null) return;
        if (choice == "Remover série")
        {
            await _exercise.Owner.SaveAsync(() => _exercise.Owner.SessionService.RemoveSetAsync(Id));
            await _exercise.Owner.ReloadAsync();
            return;
        }
        SetType = types.First(t => Labels.SetKind(t) == choice);
        _exercise.RenumberBadges();
        _dirty = true;
        await FlushAsync();
    }
}
