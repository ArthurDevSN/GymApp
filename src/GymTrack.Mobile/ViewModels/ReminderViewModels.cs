using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;

namespace GymTrack.Mobile.ViewModels;

/// <summary>
/// Um lembrete na tela: liga e desliga, horário, dias e, na água, o último horário e o intervalo. Cada mudança válida é
/// gravada na hora; a inválida mostra o motivo e não é gravada.
/// </summary>
public sealed partial class ReminderItem : ObservableObject
{
    private readonly RemindersViewModel _owner;
    private readonly bool _ready;

    public ReminderItem(ReminderSetting setting, ReminderOverview overview, RemindersViewModel owner)
    {
        _owner = owner;
        Kind = setting.Kind;
        Meal = setting.Meal;
        Title = ReminderText.Name(Kind, Meal);
        Description = ReminderText.Description(Kind, Meal);
        Icon = Kind switch
        {
            ReminderKind.Workout => Icons.Dumbbell,
            ReminderKind.Water => Icons.Water,
            ReminderKind.Weight => Icons.Scale,
            ReminderKind.Meal => Icons.Food,
            ReminderKind.WeeklySummary => Icons.Report,
            _ => Icons.Bell
        };
        IsEnabled = setting.IsEnabled;
        Time = TimeSpan.FromMinutes(setting.TimeMinutes);
        EndTime = setting.EndTimeMinutes is { } end ? TimeSpan.FromMinutes(end) : null;
        Days = ChipItem.Create(ToggleDayCommand, [.. Enumerable.Range(0, 7)
            .Select(i => (DayOfWeek)(((int)overview.FirstDayOfWeek + i) % 7))
            .Select(d => (Labels.WeekDayShort[(int)d], (int)d, setting.Days.Includes(d)))]);
        foreach (var chip in Days) chip.SpokenLabel = Labels.WeekDayName((DayOfWeek)chip.Value);
        Intervals = IsWater
            ? ChipItem.Create(SelectIntervalCommand, [.. ReminderRules.WaterIntervals.Select(i => (ReminderText.IntervalName(i), i, i == setting.IntervalMinutes))])
            : [];
        ProgramDays = Kind == ReminderKind.Workout ? overview.ProgramDays : WeekDays.None;
        _ready = true;
    }

    public ReminderKind Kind { get; }
    public MealType? Meal { get; }
    public string Title { get; }
    public string Description { get; }
    public string Icon { get; }
    public ObservableCollection<ChipItem> Days { get; }
    public ObservableCollection<ChipItem> Intervals { get; }
    public WeekDays ProgramDays { get; }

    public bool IsWater => Kind == ReminderKind.Water;
    public string TimeLabel => IsWater ? "Primeiro aviso" : "Horário";
    public string DaysLabel => Kind == ReminderKind.WeeklySummary ? "Dia da semana" : "Dias";
    public bool ShowProgramDays => ProgramDays != WeekDays.None;
    public string ProgramDaysText => $"Usar os dias das fichas: {ReminderText.DaysName(ProgramDays)}";
    public string SwitchDescription => $"Lembrete de {Title.ToLowerInvariant()}";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] public partial bool IsEnabled { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] public partial TimeSpan? Time { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] public partial TimeSpan? EndTime { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))] public partial string? Error { get; set; }

    public bool HasError => Error is not null;

    public string Summary => ReminderText.Summary(Kind, IsEnabled, Minutes(Time), SelectedDays(), SelectedInterval(),
        EndTime is { } end ? Minutes(end) : null);

    public ReminderSetting ToSetting() => new(Kind, Meal, IsEnabled, Minutes(Time), SelectedDays(),
        IsWater ? SelectedInterval() : null,
        IsWater && EndTime is { } end ? Minutes(end) : null);

    partial void OnIsEnabledChanged(bool value) => Changed(enabling: value);
    partial void OnTimeChanged(TimeSpan? value) => Changed();
    partial void OnEndTimeChanged(TimeSpan? value) => Changed();

    [RelayCommand]
    private void ToggleDay(ChipItem chip)
    {
        if (Kind == ReminderKind.WeeklySummary) ChipItem.SelectOnly(Days, chip);
        else chip.IsSelected = !chip.IsSelected;
        OnPropertyChanged(nameof(Summary));
        Changed();
    }

    [RelayCommand]
    private void SelectInterval(ChipItem chip)
    {
        ChipItem.SelectOnly(Intervals, chip);
        OnPropertyChanged(nameof(Summary));
        Changed();
    }

    [RelayCommand]
    private void UseProgramDays()
    {
        foreach (var chip in Days) chip.IsSelected = ProgramDays.Includes((DayOfWeek)chip.Value);
        OnPropertyChanged(nameof(Summary));
        Changed();
    }

    private void Changed(bool enabling = false)
    {
        if (_ready) _ = _owner.SaveAsync(this, enabling);
    }

    private WeekDays SelectedDays() =>
        Days.Where(c => c.IsSelected).Aggregate(WeekDays.None, (days, c) => days | ((DayOfWeek)c.Value).ToFlag());

    private int? SelectedInterval() => Intervals.FirstOrDefault(c => c.IsSelected)?.Value;

    private static int Minutes(TimeSpan? time) => time is { } t ? (int)t.TotalMinutes % ReminderRules.MinutesPerDay : 0;
}

/// <summary>
/// Configurações › Lembretes: avisos opcionais do perfil em uso (treino, água, peso, refeições e resumo semanal). A
/// permissão de notificações é pedida ao ligar um lembrete; se estiver negada, a tela avisa e leva às configurações.
/// </summary>
public sealed partial class RemindersViewModel(
    AppServices services,
    ReminderService reminders,
    ReminderScheduler scheduler,
    IReminderPlatform platform,
    NotificationPermissionService permission) : BaseViewModel(services)
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private Window? _window;

    public ObservableCollection<ReminderItem> Items { get; } = [];

    public string Intro => ReminderText.Intro;
    public string Timing => ReminderText.Timing;
    public string BlockedText => ReminderText.Blocked;
    public string OpenSettingsText => ReminderText.OpenSettings;

    [ObservableProperty] public partial bool ShowBlocked { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNote))] public partial string? Note { get; set; }

    public bool HasNote => Note is not null;

    protected override async Task LoadAsync()
    {
        if (Items.Count == 0)
        {
            var overview = await reminders.GetAsync();
            Note = overview.HasPin ? ReminderText.PinNote : overview.SeveralProfiles ? ReminderText.SeveralProfilesNote : null;
            foreach (var setting in overview.Items) Items.Add(new ReminderItem(setting, overview, this));
        }
        // De volta das configurações do sistema: o aviso de notificações bloqueadas é conferido de novo.
        if (_window is null && Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is { } window)
        {
            _window = window;
            window.Resumed += OnResumed;
        }
        await UpdateBlockedAsync();
    }

    public override void OnDisappearing()
    {
        if (_window is null) return;
        _window.Resumed -= OnResumed;
        _window = null;
    }

    /// <summary>Grava o lembrete (se válido), pede a permissão ao ligar e refaz a agenda.</summary>
    internal async Task SaveAsync(ReminderItem item, bool enabling)
    {
        await _saveLock.WaitAsync();
        try
        {
            var setting = item.ToSetting();
            var errors = setting.Validate();
            item.Error = errors.Count > 0 ? errors[0] : null;
            if (errors.Count > 0) return;
            await RunAsync(async () =>
            {
                await reminders.SaveAsync(setting);
                if (enabling) await permission.EnsureAsync();
                scheduler.RequestRefresh();
                await UpdateBlockedAsync();
            }, showBusy: false);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    [RelayCommand]
    private void OpenNotificationSettings() => platform.OpenSettings();

    private void OnResumed(object? sender, EventArgs e) => _ = RunAsync(UpdateBlockedAsync, showBusy: false);

    private async Task UpdateBlockedAsync()
    {
        var blocked = Items.Any(i => i.IsEnabled) && !await platform.AreAllowedAsync();
        MainThread.BeginInvokeOnMainThread(() => ShowBlocked = blocked);
    }
}
