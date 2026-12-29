using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

public sealed partial class SessionSummaryViewModel(AppServices services) : BaseViewModel(services), IQueryAttributable
{
    private SessionSummaryResult? _summary;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string DateText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial string? ComparisonText { get; set; }
    [ObservableProperty] public partial bool HasRecords { get; set; }
    [ObservableProperty] public partial bool ShowNoRecords { get; set; }

    public ObservableCollection<RecordItem> Records { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("summary", out var value) && value is SessionSummaryResult summary) _summary = summary;
    }

    protected override Task LoadAsync()
    {
        if (_summary is not { } s) return Task.CompletedTask;
        var unit = Unit;
        Name = s.Name;
        DateText = $"{Labels.DateLong(s.Date)}{(s.ProgramName is null ? "" : $" · {s.ProgramName}")}";
        Stats =
        [
            new StatItem("Duração", Labels.LongDuration(s.DurationSeconds), Icons.Clock),
            new StatItem("Volume", Labels.Volume(s.TotalVolumeKg, unit), Icons.Weight),
            new StatItem("Séries", s.TotalSets.ToString(), Icons.Format),
            new StatItem("Repetições", s.TotalReps.ToString(), Icons.Replay)
        ];
        if (s.Previous is { } p)
        {
            var parts = new List<string>();
            if (p.TotalVolumeKg > 0 && s.TotalVolumeKg > 0)
            {
                var change = (s.TotalVolumeKg - p.TotalVolumeKg) / p.TotalVolumeKg * 100;
                parts.Add($"volume {(change >= 0 ? "+" : "")}{change.ToString("0.#", Labels.Culture)}%");
            }
            parts.Add(Labels.SignedCount(s.TotalSets - p.TotalSets, "série", "séries"));
            if (p.DurationSeconds is { } d) parts.Add($"duração {Labels.LongDuration(d)} → {Labels.LongDuration(s.DurationSeconds)}");
            ComparisonText = $"Comparado ao treino de {Labels.Date(p.Date)}: {string.Join(" · ", parts)}";
        }
        Records.Clear();
        foreach (var r in s.NewRecords) Records.Add(RecordItem.From(r, unit));
        HasRecords = Records.Count > 0;
        ShowNoRecords = !HasRecords;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Details() => _summary is null ? Task.CompletedTask
        : Navigation.GoToAsync($"../{nameof(SessionDetailPage)}", Params(("id", _summary.SessionId)));

    [RelayCommand]
    private Task Done() => Navigation.GoToAsync("//home");
}

public sealed partial class CalendarDayItem(DateOnly date, bool inMonth, int sessions, bool isToday) : ObservableObject
{
    public DateOnly Date { get; } = date;
    public string DayText { get; } = date.Day.ToString();
    public bool InMonth { get; } = inMonth;
    public bool HasSession { get; } = sessions > 0;
    public bool IsToday { get; } = isToday;
    public string CountText { get; } = sessions > 1 ? sessions.ToString() : "";
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public System.Windows.Input.ICommand? TapCommand { get; set; }
}

public sealed partial class SessionGroup(string title, IEnumerable<SessionCardItem> items) : ObservableCollection<SessionCardItem>(items)
{
    public string Title { get; } = title;
}

public sealed partial class HistoryViewModel(AppServices services, HistoryService history)
    : BaseViewModel(services), IQueryAttributable
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private static readonly (string Label, int Days)[] Periods =
        [("Todo o período", 0), ("Últimos 7 dias", 7), ("Últimos 30 dias", 30), ("Últimos 90 dias", 90), ("Últimos 6 meses", 182), ("Último ano", 365)];

    private HistoryFilterOptions? _options;
    private IReadOnlyList<SessionListItem> _sessions = [];
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private Guid? _programId;
    private Guid? _templateId;
    private Guid? _exerciseId;
    private int? _muscleGroupId;
    private int _periodDays;

    [ObservableProperty] public partial bool IsCalendar { get; set; }
    [ObservableProperty] public partial bool ShowFilters { get; set; }
    [ObservableProperty] public partial string FilterSummary { get; set; } = "Sem filtros";
    [ObservableProperty] public partial bool HasFilters { get; set; }
    [ObservableProperty] public partial string PeriodText { get; set; } = "Todo o período";
    [ObservableProperty] public partial string ProgramText { get; set; } = "Todos os programas";
    [ObservableProperty] public partial string TemplateText { get; set; } = "Todas as fichas";
    [ObservableProperty] public partial string ExerciseText { get; set; } = "Todos os exercícios";
    [ObservableProperty] public partial string MuscleText { get; set; } = "Todos os grupos";
    [ObservableProperty] public partial string MonthText { get; set; } = "";
    [ObservableProperty] public partial string SelectedDayText { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string CountText { get; set; } = "";

    public ObservableCollection<SessionGroup> Groups { get; } = [];
    public ObservableCollection<CalendarDayItem> Days { get; } = [];
    public ObservableCollection<SessionCardItem> DaySessions { get; } = [];
    public IReadOnlyList<string> WeekHeader => Enumerable.Range(0, 7)
        .Select(i => Labels.WeekDayShort[((int)Services.Settings.Current.FirstDayOfWeek + i) % 7][..1]).ToList();

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var program = GetGuid(query, "programId");
        if (program != Guid.Empty)
        {
            _programId = program;
            _templateId = null;
        }
    }

    protected override async Task LoadAsync()
    {
        _options = await history.GetFilterOptionsAsync();
        await QueryAsync();
    }

    private async Task QueryAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var filter = new SessionFilter(
            _periodDays > 0 ? today.AddDays(-_periodDays + 1) : null,
            null,
            _programId,
            _templateId,
            _exerciseId,
            _muscleGroupId);
        _sessions = await history.GetSessionsAsync(filter);
        var unit = Unit;
        Groups.Clear();
        foreach (var month in _sessions.GroupBy(s => new DateOnly(s.Date.Year, s.Date.Month, 1)))
            Groups.Add(new SessionGroup($"{Labels.MonthYear(month.Key)} · {month.Count()} treino{(month.Count() == 1 ? "" : "s")}",
                month.Select(s => SessionCardItem.From(s, unit) with { TapCommand = OpenCommand })));
        IsEmpty = _sessions.Count == 0;
        CountText = _sessions.Count == 1 ? "1 treino" : $"{_sessions.Count} treinos";
        UpdateFilterTexts();
        BuildCalendar();
    }

    private void UpdateFilterTexts()
    {
        PeriodText = Periods.First(p => p.Days == _periodDays).Label;
        ProgramText = _options?.Programs.FirstOrDefault(p => p.Id == _programId)?.Name ?? "Todos os programas";
        TemplateText = _options?.Templates.FirstOrDefault(t => t.Id == _templateId) is { } t ? $"{t.Name} ({t.Detail})" : "Todas as fichas";
        ExerciseText = _options?.Exercises.FirstOrDefault(e => e.Id == _exerciseId)?.Name ?? "Todos os exercícios";
        MuscleText = _muscleGroupId is { } g ? MuscleGroup.NameOf(g) : "Todos os grupos";
        var active = new List<string>();
        if (_periodDays > 0) active.Add(PeriodText);
        if (_programId is not null) active.Add(ProgramText);
        if (_templateId is not null) active.Add(TemplateText);
        if (_exerciseId is not null) active.Add(ExerciseText);
        if (_muscleGroupId is not null) active.Add(MuscleText);
        HasFilters = active.Count > 0;
        FilterSummary = HasFilters ? string.Join(" · ", active) : "Sem filtros";
    }

    private void BuildCalendar()
    {
        var firstDay = Services.Settings.Current.FirstDayOfWeek;
        var start = Domain.Analytics.FrequencyCalculator.StartOfWeek(_month, firstDay);
        var counts = _sessions.GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.Count());
        var today = DateOnly.FromDateTime(DateTime.Today);
        var selected = Days.FirstOrDefault(d => d.IsSelected)?.Date;
        Days.Clear();
        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            Days.Add(new CalendarDayItem(date, date.Month == _month.Month, counts.GetValueOrDefault(date), date == today)
            {
                TapCommand = SelectDayCommand,
                IsSelected = date == selected
            });
        }
        MonthText = Labels.MonthYear(_month);
        OnPropertyChanged(nameof(WeekHeader));
        ShowDay(selected ?? (counts.Keys.Where(d => d.Month == _month.Month && d.Year == _month.Year).DefaultIfEmpty(today).Max()));
    }

    private void ShowDay(DateOnly date)
    {
        foreach (var d in Days) d.IsSelected = d.Date == date;
        var unit = Unit;
        DaySessions.Clear();
        foreach (var s in _sessions.Where(s => s.Date == date)) DaySessions.Add(SessionCardItem.From(s, unit) with { TapCommand = OpenCommand });
        var groups = _sessions.Where(s => s.Date == date).SelectMany(s => s.MuscleGroupIds).Distinct().Select(MuscleGroup.NameOf).ToList();
        SelectedDayText = DaySessions.Count == 0
            ? $"{Labels.DateLong(date)} · descanso"
            : $"{Labels.DateLong(date)}{(groups.Count > 0 ? " · " + string.Join(", ", groups) : "")}";
    }

    [RelayCommand]
    private void SelectDay(CalendarDayItem day) => ShowDay(day.Date);

    [RelayCommand]
    private void PreviousMonth()
    {
        _month = _month.AddMonths(-1);
        BuildCalendar();
    }

    [RelayCommand]
    private void NextMonth()
    {
        _month = _month.AddMonths(1);
        BuildCalendar();
    }

    [RelayCommand]
    private void ShowList() => IsCalendar = false;

    [RelayCommand]
    private void ShowCalendar() => IsCalendar = true;

    [RelayCommand]
    private void ToggleFilters() => ShowFilters = !ShowFilters;

    [RelayCommand]
    private Task Open(SessionCardItem item) => Navigation.GoToAsync(nameof(SessionDetailPage), Params(("id", item.Id)));

    [RelayCommand]
    private async Task ChoosePeriod()
    {
        var choice = await Dialogs.ChooseAsync("Período", Periods.Select(p => p.Label));
        if (choice is null) return;
        _periodDays = Periods.First(p => p.Label == choice).Days;
        await RunAsync(QueryAsync);
    }

    [RelayCommand]
    private async Task ChooseProgram()
    {
        if (_options is null) return;
        var labels = _options.Programs.Select(p => $"{p.Name} ({p.Detail})").ToList();
        var choice = await Dialogs.ChooseAsync("Programa", new[] { "Todos os programas" }.Concat(labels));
        if (choice is null) return;
        _programId = choice == "Todos os programas" ? null : _options.Programs[labels.IndexOf(choice)].Id;
        await RunAsync(QueryAsync);
    }

    [RelayCommand]
    private async Task ChooseTemplate()
    {
        if (_options is null) return;
        var source = _options.Templates.Where(t => _programId is null || _options.Programs.Any(p => p.Id == _programId && p.Name == t.Detail)).ToList();
        var labels = source.Select(t => $"{t.Name} ({t.Detail})").ToList();
        var choice = await Dialogs.ChooseAsync("Ficha", new[] { "Todas as fichas" }.Concat(labels));
        if (choice is null) return;
        _templateId = choice == "Todas as fichas" ? null : source[labels.IndexOf(choice)].Id;
        await RunAsync(QueryAsync);
    }

    [RelayCommand]
    private async Task ChooseExercise()
    {
        if (_options is null) return;
        var labels = _options.Exercises.Select(e => e.Name).ToList();
        var choice = await Dialogs.ChooseAsync("Exercício", new[] { "Todos os exercícios" }.Concat(labels));
        if (choice is null) return;
        _exerciseId = choice == "Todos os exercícios" ? null : _options.Exercises[labels.IndexOf(choice)].Id;
        await RunAsync(QueryAsync);
    }

    [RelayCommand]
    private async Task ChooseMuscle()
    {
        var choice = await Dialogs.ChooseAsync("Grupo muscular", new[] { "Todos os grupos" }.Concat(MuscleGroup.Defaults.Select(g => g.Name)));
        if (choice is null) return;
        _muscleGroupId = MuscleGroup.Defaults.FirstOrDefault(g => g.Name == choice)?.Id;
        await RunAsync(QueryAsync);
    }

    [RelayCommand]
    private Task ClearFilters()
    {
        _periodDays = 0;
        _programId = _templateId = _exerciseId = null;
        _muscleGroupId = null;
        return RunAsync(QueryAsync);
    }
}

public sealed record SetLine(string Badge, string Text, string Extra, bool Completed, bool IsRecord, Guid SetId);

public sealed record ExerciseBlock(string Name, string Subtitle, ImageSource Image, string VolumeText, IReadOnlyList<SetLine> Sets, string? Notes,
    string? GroupText = null, string? InPlaceOfText = null)
{
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool IsGrouped => GroupText is not null;
    public bool IsSubstitute => InPlaceOfText is not null;
}

public sealed partial class SessionDetailViewModel(
    AppServices services,
    HistoryService history,
    SessionService sessions,
    PersonalRecordService records) : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;
    private WorkoutSession? _session;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string ProgramText { get; set; } = "";
    [ObservableProperty] public partial string DateText { get; set; } = "";
    [ObservableProperty] public partial string TimeText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<StatItem> Stats { get; set; } = [];
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial int RecordCount { get; set; }
    [ObservableProperty] public partial bool HasRecords { get; set; }

    public ObservableCollection<ExerciseBlock> Exercises { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        _session = await history.GetSessionAsync(_id);
        if (_session is null)
        {
            await Navigation.GoBackAsync();
            return;
        }
        var s = _session;
        var unit = Unit;
        var recordSets = (await records.GetRecordsAchievedInSessionAsync(_id)).Where(r => r.SetId.HasValue).Select(r => r.SetId!.Value).ToHashSet();
        RecordCount = recordSets.Count;
        HasRecords = RecordCount > 0;
        Name = s.Name;
        ProgramText = s.ProgramName is null ? "Treino livre" : $"{s.ProgramName}{(s.TemplateVersionNumber is { } v ? $" · versão {v} da ficha" : "")}";
        DateText = Labels.DateLong(s.SessionDate);
        TimeText = $"{Labels.Time(s.StartedAt)} – {(s.EndedAt is { } end ? Labels.Time(end) : "—")}";
        Stats =
        [
            new StatItem("Duração", s.DurationSeconds is { } d ? Labels.LongDuration(d) : "—", Icons.Clock),
            new StatItem("Volume", Labels.Volume(s.TotalVolumeKg, unit), Icons.Weight),
            new StatItem("Séries", s.TotalSets.ToString(), Icons.Format),
            new StatItem("Repetições", s.TotalReps.ToString(), Icons.Replay)
        ];
        Notes = s.Notes;
        Exercises.Clear();
        // Grupos e trocas vêm do snapshot da sessão (como foi feito), nunca da ficha atual.
        var ordered = s.OrderedExercises.ToList();
        var groups = GroupText.Describe(ordered.Select(e => e.GroupNumber).ToList(), ordered.Select(e => e.MuscleGroupId).ToList());
        foreach (var (e, index) in ordered.Select((e, i) => (e, i)))
        {
            var working = 0;
            var lines = e.OrderedSets.Select(set =>
            {
                if (set.SetType != SetType.Warmup) working++;
                var extra = string.Join(" · ", new[]
                {
                    set.SetType is SetType.Working or SetType.Warmup ? null : Labels.SetKind(set.SetType),
                    set.Rpe is { } rpe ? $"RPE {NumberParser.Format(rpe)}" : null,
                    set.Rir is { } rir ? $"RIR {rir}" : null,
                    set.Notes
                }.Where(x => !string.IsNullOrWhiteSpace(x)));
                return new SetLine(Labels.SetBadge(set.SetType, working),
                    Labels.SetSummary(e.ExerciseType, set.WeightKg, set.Reps, set.DurationSeconds, set.DistanceMeters, unit),
                    extra, set.IsCompleted, recordSets.Contains(set.Id), set.Id);
            }).ToList();
            var plan = ExerciseMetrics.UsesDuration(e.ExerciseType)
                ? Labels.Count(e.PlannedSets, "série planejada", "séries planejadas")
                : $"Planejado: {e.PlannedSets} × {Labels.RepsRange(e.RepsMin, e.RepsMax)}";
            Exercises.Add(new ExerciseBlock(e.ExerciseName, $"{MuscleGroup.NameOf(e.MuscleGroupId)} · {plan}",
                MediaImage.From(e.ImagePath, e.MuscleGroupId),
                ExerciseMetrics.HasVolume(e.ExerciseType) ? Labels.Volume(e.Volume, unit) : "",
                lines, e.Notes,
                groups[index] is { } g ? $"{g.Code} · {g.KindName}" : null,
                e.ReplacedExerciseName is { } original ? SubstitutionText.InPlaceOf(original) : null));
        }
    }

    [RelayCommand]
    private Task Compare() => Navigation.GoToAsync(nameof(SessionComparePage), Params(("id", _id)));

    [RelayCommand]
    private void ToggleEdit()
    {
        IsEditing = !IsEditing;
        if (IsEditing)
            _ = Dialogs.ToastAsync("Modo de correção: toque em uma série para editá-la", longDuration: true);
    }

    [RelayCommand]
    private Task EditSet(SetLine line) => !IsEditing ? Task.CompletedTask : RunAsync(async () =>
    {
        var set = _session?.Exercises.SelectMany(e => e.Sets.Select(s => (Exercise: e, Set: s))).FirstOrDefault(x => x.Set.Id == line.SetId);
        if (set is not { Set: { } s, Exercise: { } e }) return;
        var unit = Unit;
        var options = new List<string>();
        if (ExerciseMetrics.UsesWeight(e.ExerciseType)) options.Add("Corrigir carga");
        if (ExerciseMetrics.UsesReps(e.ExerciseType)) options.Add("Corrigir repetições");
        if (ExerciseMetrics.UsesDuration(e.ExerciseType)) options.Add("Corrigir duração");
        options.Add(s.IsCompleted ? "Marcar como não concluída" : "Marcar como concluída");
        var choice = await Dialogs.ChooseAsync($"{e.ExerciseName} — série {line.Badge}", options, destructive: "Excluir série");
        if (choice is null) return;
        var update = new SetUpdate(s.Id, s.Reps, s.WeightKg, s.DurationSeconds, s.DistanceMeters, s.Rpe, s.Rir, s.SetType, s.Notes);
        switch (choice)
        {
            case "Corrigir carga":
                var weight = await Dialogs.PromptAsync("Carga", $"Carga em {UnitConverter.Symbol(unit)}", NumberParser.FormatWeight(s.WeightKg, unit), keyboard: Keyboard.Numeric, maxLength: 8);
                if (weight is null) return;
                await sessions.UpdateSetAsync(update with { WeightKg = NumberParser.WeightToKg(weight, unit) });
                break;
            case "Corrigir repetições":
                var reps = await Dialogs.PromptAsync("Repetições", "Quantidade de repetições", s.Reps?.ToString() ?? "", keyboard: Keyboard.Numeric, maxLength: 4);
                if (reps is null) return;
                await sessions.UpdateSetAsync(update with { Reps = NumberParser.ParseInt(reps) });
                break;
            case "Corrigir duração":
                var duration = await Dialogs.PromptAsync("Duração", "Segundos ou m:ss", s.DurationSeconds?.ToString() ?? "", maxLength: 8);
                if (duration is null) return;
                await sessions.UpdateSetAsync(update with { DurationSeconds = NumberParser.ParseSeconds(duration) });
                break;
            case "Marcar como não concluída" or "Marcar como concluída":
                await sessions.SetCompletedAsync(s.Id, !s.IsCompleted);
                break;
            case "Excluir série":
                if (!await Dialogs.ConfirmAsync("Excluir série?", "A série será removida deste treino e os recordes serão recalculados.", "Excluir")) return;
                await sessions.RemoveSetAsync(s.Id);
                break;
        }
        await Dialogs.ToastAsync("Registro corrigido — totais e recordes recalculados");
        await LoadAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Excluir treino do histórico?",
                "Esta ação é permanente: o treino e todas as suas séries serão apagados e os recordes recalculados.", "Continuar"))
            return;
        var typed = await Dialogs.PromptAsync("Confirmação", "Digite EXCLUIR para apagar este treino definitivamente.", placeholder: "EXCLUIR");
        if (!string.Equals(typed?.Trim(), "EXCLUIR", StringComparison.OrdinalIgnoreCase)) return;
        await sessions.DeleteCompletedAsync(_id);
        await Dialogs.ToastAsync("Treino excluído");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task More() => RunAsync(async () =>
    {
        var choice = await Dialogs.ChooseAsync(Name, ["Comparar com outro treino", IsEditing ? "Concluir correções" : "Corrigir registros"], destructive: "Excluir treino");
        switch (choice)
        {
            case "Comparar com outro treino": await Compare(); break;
            case "Corrigir registros" or "Concluir correções": ToggleEdit(); break;
            case "Excluir treino": await Delete(); break;
        }
    }, showBusy: false);
}

public sealed record ComparePairLine(string Label, string Older, string Newer, string TrendIcon, Color TrendColor, int? Sign = null)
{
    /// <summary>O valor novo com a comparação dita no lugar da seta, para os leitores de tela.</summary>
    public string NewerDescription => Sign is { } sign ? $"{Newer}, {Labels.Performance(sign)}" : Newer;
}

public sealed record CompareBlock(string Name, IReadOnlyList<ComparePairLine> Lines, string VolumeText, string VolumeIcon, Color VolumeColor);

public sealed partial class SessionCompareViewModel(AppServices services, HistoryService history)
    : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;
    private Guid? _otherId;

    [ObservableProperty] public partial bool IsChoosing { get; set; } = true;
    [ObservableProperty] public partial string OlderTitle { get; set; } = "";
    [ObservableProperty] public partial string NewerTitle { get; set; } = "";
    [ObservableProperty] public partial string TotalsText { get; set; } = "";
    [ObservableProperty] public partial bool HasCandidates { get; set; }

    public ObservableCollection<SessionCardItem> Candidates { get; } = [];
    public ObservableCollection<CompareBlock> Blocks { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _id = GetGuid(query, "id");
        var other = GetGuid(query, "otherId");
        _otherId = other == Guid.Empty ? null : other;
    }

    protected override async Task LoadAsync()
    {
        if (_otherId is { } other)
        {
            await CompareWithAsync(other);
            return;
        }
        var unit = Unit;
        Candidates.Clear();
        foreach (var c in await history.GetComparisonCandidatesAsync(_id))
            Candidates.Add(SessionCardItem.From(c, unit) with { TapCommand = ChooseCommand });
        HasCandidates = Candidates.Count > 0;
        IsChoosing = true;
    }

    [RelayCommand]
    private Task Choose(SessionCardItem item) => RunAsync(() => CompareWithAsync(item.Id));

    [RelayCommand]
    private Task ChangeOther() => RunAsync(async () =>
    {
        _otherId = null;
        await LoadAsync();
    });

    private async Task CompareWithAsync(Guid otherId)
    {
        _otherId = otherId;
        var result = await history.CompareAsync(_id, otherId);
        var unit = Unit;
        OlderTitle = $"{Labels.Date(result.Older.Date)}\n{result.Older.Name}";
        NewerTitle = $"{Labels.Date(result.Newer.Date)}\n{result.Newer.Name}";
        var volumeDelta = result.Older.TotalVolumeKg > 0
            ? $" ({(result.Newer.TotalVolumeKg >= result.Older.TotalVolumeKg ? "+" : "")}{((result.Newer.TotalVolumeKg - result.Older.TotalVolumeKg) / result.Older.TotalVolumeKg * 100).ToString("0.#", Labels.Culture)}%)"
            : "";
        TotalsText = $"Volume: {Labels.Volume(result.Older.TotalVolumeKg, unit)} → {Labels.Volume(result.Newer.TotalVolumeKg, unit)}{volumeDelta} · Séries: {result.Older.TotalSets} → {result.Newer.TotalSets}";
        Blocks.Clear();
        foreach (var e in result.Exercises)
        {
            var lines = e.Sets.Select(p => new ComparePairLine(
                $"Série {p.Index}",
                Describe(e.ExerciseType, p.Older, unit),
                Describe(e.ExerciseType, p.Newer, unit),
                p.Trend switch { Trend.Up => Icons.ArrowUp, Trend.Down => Icons.ArrowDown, Trend.Same => Icons.Equal, _ => "" },
                Palette.Trend(p.Trend switch { Trend.Up => 1, Trend.Down => -1, _ => 0 }),
                p.Trend switch { Trend.Up => 1, Trend.Down => -1, Trend.Same => 0, _ => null })).ToList();
            if (lines.Count == 0) lines.Add(new ComparePairLine("—", "não realizado", "não realizado", "", Palette.TextTertiary));
            var volumeText = ExerciseMetrics.HasVolume(e.ExerciseType)
                ? $"Volume: {Labels.Volume(e.OlderVolume, unit)} → {Labels.Volume(e.NewerVolume, unit)}"
                : "";
            var sign = e.VolumeTrend switch { Trend.Up => 1, Trend.Down => -1, _ => 0 };
            Blocks.Add(new CompareBlock(e.Name, lines, volumeText,
                e.VolumeTrend switch { Trend.Up => Icons.TrendUp, Trend.Down => Icons.TrendDown, Trend.Same => Icons.Equal, _ => "" },
                Palette.Trend(sign)));
        }
        IsChoosing = false;
    }

    private static string Describe(ExerciseType type, SetSnapshot? s, WeightUnit unit) =>
        s is null ? "—" : Labels.SetSummary(type, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, unit);
}
