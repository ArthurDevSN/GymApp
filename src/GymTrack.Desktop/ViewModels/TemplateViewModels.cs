using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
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

/// <summary>Exercício planejado em edição (valores como texto para edição direta nos campos).</summary>
public sealed partial class PlannedExerciseItem : ObservableObject
{
    private readonly TemplateEditViewModel _owner;

    public PlannedExerciseItem(TemplateEditViewModel owner, Exercise exercise, WeightUnit unit,
        int sets, int warmups, int? repsMin, int? repsMax, int? duration, decimal? weightKg, int rest, string? notes)
    {
        _owner = owner;
        ExerciseId = exercise.Id;
        Name = exercise.Name;
        Type = exercise.Type;
        Subtitle = $"{MuscleGroup.NameOf(exercise.PrimaryMuscleGroupId)} · {Labels.Equipment(exercise.Equipment)}{(exercise.IsUnilateral ? " · unilateral" : "")}";
        Image = MediaImage.From(exercise.PrimaryMedia?.Path, exercise.PrimaryMuscleGroupId);
        WeightLabel = $"{Labels.WeightLabel(exercise.Type)} ({UnitConverter.Symbol(unit)})";
        SetsText = sets.ToString();
        WarmupText = warmups.ToString();
        RepsMinText = repsMin?.ToString() ?? "";
        RepsMaxText = repsMax?.ToString() ?? "";
        DurationText = duration?.ToString() ?? "";
        WeightText = NumberParser.FormatWeight(weightKg, unit);
        RestText = rest.ToString();
        Notes = notes;
    }

    public Guid ExerciseId { get; }
    public string Name { get; }
    public string Subtitle { get; }
    public Bitmap? Image { get; }
    public ExerciseType Type { get; }
    public string WeightLabel { get; }
    public bool UsesWeight => ExerciseMetrics.UsesWeight(Type);
    public bool UsesReps => ExerciseMetrics.UsesReps(Type);
    public bool UsesDuration => ExerciseMetrics.UsesDuration(Type);

    [ObservableProperty] public partial string SetsText { get; set; }
    [ObservableProperty] public partial string WarmupText { get; set; }
    [ObservableProperty] public partial string RepsMinText { get; set; }
    [ObservableProperty] public partial string RepsMaxText { get; set; }
    [ObservableProperty] public partial string DurationText { get; set; }
    [ObservableProperty] public partial string WeightText { get; set; }
    [ObservableProperty] public partial string RestText { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        _owner.MarkDirty();
    }

    [RelayCommand] private void MoveUp() => _owner.Move(this, -1);
    [RelayCommand] private void MoveDown() => _owner.Move(this, 1);
    [RelayCommand] private void Remove() => _owner.RemoveItem(this);
    [RelayCommand] private void IncrementSets() => SetsText = Math.Min(20, (NumberParser.ParseInt(SetsText) ?? 0) + 1).ToString();
    [RelayCommand] private void DecrementSets() => SetsText = Math.Max(1, (NumberParser.ParseInt(SetsText) ?? 2) - 1).ToString();

    public PlannedExerciseSpec ToSpec(WeightUnit unit) => new(
        ExerciseId,
        NumberParser.ParseInt(SetsText) ?? 0,
        NumberParser.ParseInt(WarmupText) ?? 0,
        UsesReps ? NumberParser.ParseInt(RepsMinText) : null,
        UsesReps ? NumberParser.ParseInt(RepsMaxText) ?? NumberParser.ParseInt(RepsMinText) : null,
        UsesDuration ? NumberParser.ParseInt(DurationText) : null,
        UsesWeight ? NumberParser.WeightToKg(WeightText, unit) : null,
        NumberParser.ParseSeconds(RestText) ?? 0,
        Notes);
}

public sealed partial class TemplateEditViewModel(
    AppServices services,
    TemplateService templates,
    ExerciseService exercises,
    WorkoutLauncher launcher) : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private Guid _id;
    private bool _loadedOnce;
    private bool _suspendDirty;
    private bool _programActive;
    private ObservableCollection<ChipItem>? _days;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string ProgramName { get; set; } = "";
    [ObservableProperty] public partial string InfoText { get; set; } = "";
    [ObservableProperty] public partial bool HasVersions { get; set; }
    [ObservableProperty] public partial bool IsDirty { get; set; }
    [ObservableProperty] public partial bool IsArchived { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;
    [ObservableProperty] public partial bool CanStart { get; set; }
    [ObservableProperty] public partial bool ShowDetails { get; set; }

    public ObservableCollection<PlannedExerciseItem> Exercises { get; } = [];

    [RelayCommand]
    private void ToggleDetails() => ShowDetails = !ShowDetails;

    public ObservableCollection<ChipItem> Days => _days ??= ChipItem.Create(ToggleDayCommand,
        Enumerable.Range(0, 7).Select(i => (Labels.WeekDayShort[i], i, false)).ToArray());

    public override bool InterceptsBack => IsDirty;

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        if (_loadedOnce) return;
        await ReloadAsync();
        _loadedOnce = true;
    }

    private async Task ReloadAsync()
    {
        var template = await templates.GetAsync(_id);
        if (template is null)
        {
            await Navigation.GoBackAsync();
            return;
        }
        _suspendDirty = true;
        Name = template.Name;
        Notes = template.Notes;
        ProgramName = template.Program?.Name ?? "";
        IsArchived = template.IsArchived;
        _programActive = template.Program?.IsActive == true;
        HasVersions = template.Versions.Count > 1;
        foreach (var chip in Days) chip.IsSelected = template.ScheduledDays.Includes((DayOfWeek)chip.Value);

        Exercises.Clear();
        var current = template.CurrentVersion;
        foreach (var e in current?.OrderedExercises ?? [])
        {
            if (e.Exercise is null) continue;
            Exercises.Add(new PlannedExerciseItem(this, e.Exercise, Unit, e.PlannedSets, e.WarmupSets, e.RepsMin, e.RepsMax,
                e.DurationSeconds, e.SuggestedWeightKg, e.RestSeconds, e.Notes));
        }
        var muscles = string.Join(", ", (current?.OrderedExercises ?? []).Where(e => e.Exercise is not null)
            .Select(e => e.Exercise!.PrimaryMuscleGroupId).Distinct().Select(MuscleGroup.NameOf));
        InfoText = current is null ? "" :
            $"Versão {current.VersionNumber} · ~{current.EstimateDurationMinutes()} min{(muscles.Length > 0 ? $" · {muscles}" : "")}";
        _suspendDirty = false;
        IsDirty = false;
        RefreshState();
    }

    internal void MarkDirty()
    {
        if (_suspendDirty) return;
        IsDirty = true;
        RefreshState();
    }

    private void RefreshState()
    {
        IsEmpty = Exercises.Count == 0;
        CanStart = _programActive && !IsArchived && !IsDirty && Exercises.Count > 0;
    }

    partial void OnNameChanged(string value) => MarkDirty();
    partial void OnNotesChanged(string? value) => MarkDirty();

    internal void Move(PlannedExerciseItem item, int delta)
    {
        var index = Exercises.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Exercises.Count) return;
        Exercises.Move(index, target);
        MarkDirty();
    }

    internal void RemoveItem(PlannedExerciseItem item)
    {
        Exercises.Remove(item);
        MarkDirty();
    }

    public void OnReordered() => MarkDirty();

    [RelayCommand]
    private void ToggleDay(ChipItem chip)
    {
        chip.IsSelected = !chip.IsSelected;
        MarkDirty();
    }

    [RelayCommand]
    private Task AddExercises() => Navigation.GoToAsync(nameof(ExercisePickerPage), Params(
        ("title", "Adicionar à ficha"),
        ("onSelected", new Action<IReadOnlyList<Guid>>(ids => MainThread.BeginInvokeOnMainThread(async () => await AddAsync(ids))))));

    private async Task AddAsync(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0) return;
        await RunAsync(async () =>
        {
            var defaultRest = Services.Settings.Current.DefaultRestSeconds;
            var loaded = (await exercises.GetManyAsync(ids)).ToDictionary(e => e.Id);
            foreach (var id in ids)
            {
                if (!loaded.TryGetValue(id, out var e)) continue;
                var reps = ExerciseMetrics.UsesReps(e.Type);
                Exercises.Add(new PlannedExerciseItem(this, e, Unit, 3, 0, reps ? 8 : null, reps ? 12 : null,
                    ExerciseMetrics.UsesDuration(e.Type) ? 60 : null, null, e.DefaultRestSeconds ?? defaultRest, null));
            }
            MarkDirty();
        });
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var days = Days.Where(d => d.IsSelected).Aggregate(WeekDays.None, (acc, d) => acc | ((DayOfWeek)d.Value).ToFlag());
        var specs = Exercises.Select(e => e.ToSpec(Unit)).ToList();
        await templates.UpdateDetailsAsync(_id, new TemplateInput(Name, Notes, days));
        var result = await templates.SaveExercisesAsync(_id, specs);
        await Dialogs.ToastAsync(result.Decision == VersioningDecision.CreateNewVersion
            ? $"Nova versão (v{result.VersionNumber}) criada. Os treinos anteriores foram preservados."
            : "Ficha salva", longDuration: result.Decision == VersioningDecision.CreateNewVersion);
        Services.Haptics.Success();
        await ReloadAsync();
    });

    [RelayCommand]
    private Task StartWorkout() => RunAsync(() => launcher.StartTemplateAsync(_id));

    [RelayCommand]
    private Task OpenVersions() => Navigation.GoToAsync(nameof(TemplateVersionsPage), Params(("id", _id)));

    [RelayCommand]
    private Task More() => RunAsync(async () =>
    {
        var options = new List<string> { "Duplicar ficha", "Histórico de versões" };
        if (IsArchived) options.Add("Restaurar ficha");
        var choice = await Dialogs.ChooseAsync(Name, options, destructive: IsArchived ? null : "Excluir ou arquivar ficha");
        switch (choice)
        {
            case "Duplicar ficha":
                var copy = await templates.DuplicateAsync(_id);
                await Dialogs.ToastAsync("Ficha duplicada");
                await Navigation.GoToAsync($"../{nameof(TemplateEditPage)}", Params(("id", copy)));
                break;
            case "Histórico de versões":
                await OpenVersions();
                break;
            case "Restaurar ficha":
                await templates.RestoreAsync(_id);
                await ReloadAsync();
                break;
            case "Excluir ou arquivar ficha":
                if (!await Dialogs.ConfirmAsync("Remover ficha?",
                        "Se a ficha nunca foi usada, ela será excluída. Se já foi usada, será arquivada e o histórico continuará intacto.", "Remover"))
                    return;
                var deleted = await templates.DeleteOrArchiveAsync(_id);
                IsDirty = false;
                await Dialogs.ToastAsync(deleted ? "Ficha excluída" : "Ficha arquivada (histórico preservado)");
                await Navigation.GoBackAsync();
                break;
        }
    });

    public override async Task RequestBackAsync()
    {
        if (await ConfirmLeaveAsync()) await Navigation.GoBackAsync();
    }

    public override async Task<bool> ConfirmLeaveAsync()
    {
        if (IsDirty && !await Dialogs.ConfirmAsync("Descartar alterações?", $"As alterações na ficha \"{Name}\" ainda não foram salvas.", "Descartar", "Continuar editando"))
            return false;
        IsDirty = false;
        return true;
    }
}

public sealed record VersionExerciseLine(string Text);

public sealed record VersionItem(string Title, string Subtitle, bool IsCurrent, IReadOnlyList<VersionExerciseLine> Lines);

public sealed partial class TemplateVersionsViewModel(AppServices services, TemplateService templates, HistoryService history)
    : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;

    [ObservableProperty] public partial string TemplateName { get; set; } = "";

    public ObservableCollection<VersionItem> Versions { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        var template = await templates.GetAsync(_id);
        if (template is null) return;
        TemplateName = template.Name;
        var usage = (await history.GetSessionsAsync(new SessionFilter(TemplateId: _id)))
            .GroupBy(s => s.TemplateVersionNumber ?? 0)
            .ToDictionary(g => g.Key, g => g.Count());
        var unit = Unit;
        var currentNumber = template.CurrentVersion?.VersionNumber;
        Versions.Clear();
        foreach (var v in template.Versions.OrderByDescending(v => v.VersionNumber))
        {
            var used = usage.GetValueOrDefault(v.VersionNumber);
            var lines = v.OrderedExercises.Select((e, i) =>
            {
                var plan = e.DurationSeconds is { } d
                    ? $"{e.PlannedSets} × {Labels.Duration(d)}"
                    : $"{e.PlannedSets} × {Labels.RepsRange(e.RepsMin, e.RepsMax)}";
                if (e.WarmupSets > 0) plan = $"{e.WarmupSets} aq. + {plan}";
                var load = e.SuggestedWeightKg is { } w ? $" · {Labels.Weight(w, unit)}" : "";
                return new VersionExerciseLine($"{i + 1}. {e.Exercise?.Name ?? "Exercício"} — {plan}{load} · descanso {Labels.Duration(e.RestSeconds)}");
            }).ToList();
            Versions.Add(new VersionItem(
                $"Versão {v.VersionNumber}",
                $"Criada em {Labels.Date(DateOnly.FromDateTime(v.CreatedAt.ToLocalTime()))} · usada em {used} treino{(used == 1 ? "" : "s")}",
                v.VersionNumber == currentNumber,
                lines.Count == 0 ? [new VersionExerciseLine("Sem exercícios")] : lines));
        }
    }
}
