using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using GymTrack.Mobile.Controls;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Ciclo na lista: situação, período, posição de hoje e a barra das fases.</summary>
public sealed record CycleCardItem(
    Guid Id,
    string Name,
    string StatusText,
    string SummaryText,
    string PeriodText,
    string PhasesText,
    bool IsActive,
    bool IsSample,
    IReadOnlyList<PhaseSegment> Segments,
    double? Marker)
{
    public static CycleCardItem From(CycleSummary c) => new(
        c.Id, c.Name, CycleText.Status(c.Status), CycleText.Summary(c), CycleText.Period(c.StartDate, c.EffectiveEnd),
        string.Join(" → ", c.Phases.Select(p => $"{CycleText.PhaseName(p.Kind)} {p.Weeks}")) + " (semanas)",
        c.Status == CycleStatus.Active, c.IsSample, PhaseSegment.From(c.Phases), CycleMarker(c));

    /// <summary>Posição de hoje na barra (0–1), só com o ciclo em andamento.</summary>
    internal static double? CycleMarker(CycleSummary c)
    {
        if (c.Status != CycleStatus.Active || c.Today is null) return null;
        var total = c.PlannedEnd.DayNumber - c.StartDate.DayNumber + 1;
        var today = DateOnly.FromDateTime(DateTime.Today).DayNumber - c.StartDate.DayNumber + 0.5;
        return Math.Clamp(today / total, 0, 1);
    }
}

/// <summary>Ciclos de treinamento: o em andamento primeiro e o histórico dos demais.</summary>
public sealed partial class CyclesViewModel(AppServices services, CycleService cycles) : BaseViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    public ObservableCollection<CycleCardItem> Cycles { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public string Explanation => CycleText.Explanation;

    protected override async Task LoadAsync()
    {
        var all = await cycles.ListAsync();
        Cycles.Clear();
        // Em andamento, depois os planejados (o mais próximo primeiro) e o histórico (o mais recente primeiro).
        foreach (var c in all.Where(c => c.Status == CycleStatus.Active)
                     .Concat(all.Where(c => c.Status == CycleStatus.Planned).OrderBy(c => c.StartDate))
                     .Concat(all.Where(c => c.Status is CycleStatus.Completed or CycleStatus.EndedEarly)))
            Cycles.Add(CycleCardItem.From(c));
        IsEmpty = Cycles.Count == 0;
    }

    [RelayCommand]
    private Task Create() => Navigation.GoToAsync(nameof(CycleEditPage));

    [RelayCommand]
    private Task Open(CycleCardItem item) => Navigation.GoToAsync(nameof(CycleDetailPage), Params(("id", item.Id)));
}

/// <summary>Fase no detalhe do ciclo, com o programa associado e o atalho para ativá-lo.</summary>
public sealed partial class CyclePhaseItem(CycleDetailViewModel owner, CyclePhaseDetail phase) : ObservableObject
{
    public Guid? ProgramId { get; } = phase.ProgramId;
    public string Title { get; } = $"{phase.Window.Index + 1}. {CycleText.PhaseName(phase.Window.Kind)} · {CycleText.Weeks(phase.Window.Weeks)}";
    public string Period { get; } = $"{CycleText.Period(phase.Window.Start, phase.Window.End)} · {CycleText.Workouts(phase.Workouts)}";
    public string Description { get; } = CycleText.PhaseDescription(phase.Window.Kind);
    public string ProgramText { get; } = phase.ProgramName is { } name
        ? $"Programa: {name}{phase.ProgramStatus switch { ProgramStatus.Active => " (ativo)", ProgramStatus.Archived => " (arquivado)", _ => "" }}"
        : "Sem programa associado";
    public string? Notes { get; } = phase.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool IsCurrent { get; } = phase.IsCurrent;
    public bool HasProgram => ProgramId is not null;
    /// <summary>O programa associado só é ativado quando a pessoa pede (e se não estiver arquivado).</summary>
    public bool CanActivate { get; } = phase.ProgramStatus == ProgramStatus.Inactive;
    public Color Color { get; } = Palette.Phase(phase.Window.Kind);
    public string? ProgramName { get; } = phase.ProgramName;

    [RelayCommand] private Task Activate() => owner.ActivateProgramAsync(this);
    [RelayCommand] private Task OpenProgram() => owner.OpenProgramAsync(this);
}

/// <summary>Semana no calendário do ciclo.</summary>
public sealed record CycleWeekItem(string Number, string Dates, string Workouts, Color Color, bool IsCurrent, bool IsAfterEnd, bool HasWorkouts)
{
    public static CycleWeekItem From(CycleWeekDetail w) => new(
        $"Sem. {w.Week.Number}", $"{w.Week.Start:dd/MM}", w.IsAfterEnd ? "—" : Labels.Count(w.Workouts, "treino", "treinos"),
        Palette.Phase(w.Week.Kind), w.IsCurrent, w.IsAfterEnd, w.Workouts > 0);

    public double Opacity => IsAfterEnd ? 0.4 : 1;
}

/// <summary>Detalhe do ciclo: fases com os programas, calendário de semanas, observações e ações.</summary>
public sealed partial class CycleDetailViewModel(AppServices services, CycleService cycles, ProgramService programs)
    : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string SummaryText { get; set; } = "";
    [ObservableProperty] public partial string PeriodText { get; set; } = "";
    [ObservableProperty] public partial string WorkoutsText { get; set; } = "";
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool CanResume { get; set; }
    [ObservableProperty] public partial bool IsSample { get; set; }
    [ObservableProperty] public partial IReadOnlyList<PhaseSegment> Segments { get; set; } = [];
    [ObservableProperty] public partial double? Marker { get; set; }

    public ObservableCollection<CyclePhaseItem> Phases { get; } = [];
    public ObservableCollection<CycleWeekItem> Weeks { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        var detail = await cycles.GetDetailAsync(_id);
        var s = detail.Summary;
        Name = s.Name;
        StatusText = CycleText.Status(s.Status);
        SummaryText = CycleText.Summary(s);
        PeriodText = $"{CycleText.Period(s.StartDate, s.EffectiveEnd)} · {CycleText.Weeks(s.TotalWeeks)}";
        WorkoutsText = $"{CycleText.Workouts(detail.Workouts)} no período";
        Notes = s.Notes;
        IsActive = s.Status == CycleStatus.Active;
        CanResume = s.Status == CycleStatus.EndedEarly;
        IsSample = s.IsSample;
        Segments = PhaseSegment.From(s.Phases);
        Marker = CycleCardItem.CycleMarker(s);
        Phases.Clear();
        foreach (var phase in detail.Phases) Phases.Add(new CyclePhaseItem(this, phase));
        Weeks.Clear();
        foreach (var week in detail.Weeks) Weeks.Add(CycleWeekItem.From(week));
    }

    internal Task ActivateProgramAsync(CyclePhaseItem phase) => RunAsync(async () =>
    {
        if (phase.ProgramId is not { } id) return;
        if (!await Dialogs.ConfirmAsync("Ativar programa?",
                $"\"{phase.ProgramName}\" passa a ser o programa ativo. O programa ativo atual fica inativo (nada é apagado).", "Ativar"))
            return;
        await programs.ActivateAsync(id);
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Programa ativado");
        await LoadAsync();
    });

    internal Task OpenProgramAsync(CyclePhaseItem phase) => phase.ProgramId is { } id
        ? Navigation.GoToAsync(nameof(ProgramDetailPage), Params(("id", id)))
        : Task.CompletedTask;

    [RelayCommand]
    private Task Edit() => Navigation.GoToAsync(nameof(CycleEditPage), Params(("id", _id)));

    [RelayCommand]
    private Task End() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Encerrar o ciclo hoje?",
                "O ciclo termina hoje, antes do fim planejado. As semanas seguintes ficam livres para outro ciclo. Dá para retomar depois.",
                "Encerrar"))
            return;
        await cycles.EndAsync(_id);
        await Dialogs.ToastAsync("Ciclo encerrado");
        await LoadAsync();
    });

    [RelayCommand]
    private Task Resume() => RunAsync(async () =>
    {
        await cycles.ResumeAsync(_id);
        await Dialogs.ToastAsync("Ciclo retomado: segue o plano original");
        await LoadAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Excluir ciclo?",
                $"\"{Name}\" e as fases dele serão excluídos definitivamente. Programas, fichas e treinos não mudam.", "Excluir"))
            return;
        await cycles.DeleteAsync(_id);
        await Dialogs.ToastAsync("Ciclo excluído");
        await Navigation.GoBackAsync();
    });
}

/// <summary>Fase em edição: tipo, semanas, programa e observações.</summary>
public sealed partial class CyclePhaseEditItem : ObservableObject
{
    private readonly CycleEditViewModel _owner;

    public CyclePhaseEditItem(CycleEditViewModel owner, CyclePhaseKind kind, int weeks, int programIndex, string? notes)
    {
        _owner = owner;
        KindIndex = Math.Max(0, Array.IndexOf(CycleEditViewModel.Kinds, kind));
        WeeksText = weeks.ToString();
        ProgramIndex = programIndex;
        Notes = notes;
    }

    public IReadOnlyList<string> KindNames => CycleEditViewModel.KindNames;
    public IReadOnlyList<string> ProgramNames => _owner.ProgramNames;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial int KindIndex { get; set; }
    [ObservableProperty] public partial string WeeksText { get; set; } = "";
    [ObservableProperty] public partial int ProgramIndex { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string PeriodText { get; set; } = "";
    [ObservableProperty] public partial Color Color { get; set; } = Colors.Transparent;

    public CyclePhaseKind Kind => CycleEditViewModel.Kinds[Math.Clamp(KindIndex, 0, CycleEditViewModel.Kinds.Length - 1)];
    public int? Weeks => NumberParser.ParseInt(WeeksText);

    partial void OnKindIndexChanged(int value) => _owner.Refresh();
    partial void OnWeeksTextChanged(string value) => _owner.Refresh();

    [RelayCommand] private void MoveUp() => _owner.Move(this, -1);
    [RelayCommand] private void MoveDown() => _owner.Move(this, 1);
    [RelayCommand] private void Remove() => _owner.Remove(this);
}

/// <summary>Criação e edição de ciclo: nome, início, observações e fases em sequência.</summary>
public sealed partial class CycleEditViewModel(AppServices services, CycleService cycles, ProgramService programs)
    : BaseViewModel(services), IQueryAttributable
{
    internal static readonly CyclePhaseKind[] Kinds = Enum.GetValues<CyclePhaseKind>();
    internal static readonly IReadOnlyList<string> KindNames = Kinds.Select(CycleText.PhaseName).ToList();

    private Guid _id;
    private bool _loaded;
    private List<Guid?> _programIds = [null];

    [ObservableProperty] public partial string PageTitle { get; set; } = "Novo ciclo";
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial DateTime? StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string TotalText { get; set; } = "";
    [ObservableProperty] public partial bool CanAddPhase { get; set; } = true;
    [ObservableProperty] public partial IReadOnlyList<string> ProgramNames { get; set; } = ["Sem programa"];

    public ObservableCollection<CyclePhaseEditItem> Phases { get; } = [];

    public string Explanation => CycleText.Explanation;

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        var cycle = _id == Guid.Empty ? null : await cycles.GetAsync(_id);
        var all = await programs.ListAsync(null);
        var used = cycle?.Phases.Select(p => p.ProgramId).OfType<Guid>().ToHashSet() ?? [];
        // Programas arquivados só aparecem se já estiverem associados a este ciclo.
        var options = all.Where(p => p.Status != ProgramStatus.Archived || used.Contains(p.Id))
            .OrderBy(p => p.Status == ProgramStatus.Active ? 0 : p.Status == ProgramStatus.Inactive ? 1 : 2).ThenBy(p => p.Name).ToList();
        _programIds = [null, .. options.Select(p => (Guid?)p.Id)];
        ProgramNames = ["Sem programa", .. options.Select(p => p.Status switch
        {
            ProgramStatus.Active => $"{p.Name} (ativo)",
            ProgramStatus.Archived => $"{p.Name} (arquivado)",
            _ => p.Name
        })];

        if (cycle is null)
        {
            var active = options.FirstOrDefault(p => p.Status == ProgramStatus.Active);
            Phases.Add(new CyclePhaseEditItem(this, CyclePhaseKind.Hypertrophy, 4, active is null ? 0 : _programIds.IndexOf(active.Id), null));
        }
        else
        {
            PageTitle = "Editar ciclo";
            Name = cycle.Name;
            StartDate = cycle.StartDate.ToDateTime(TimeOnly.MinValue);
            Notes = cycle.Notes;
            foreach (var phase in cycle.OrderedPhases)
                Phases.Add(new CyclePhaseEditItem(this, phase.Kind, phase.Weeks, Math.Max(0, _programIds.IndexOf(phase.ProgramId)), phase.Notes));
        }
        Refresh();
    }

    partial void OnStartDateChanged(DateTime? value) => Refresh();

    /// <summary>Recalcula títulos, datas de cada fase e o total.</summary>
    internal void Refresh()
    {
        var start = DateOnly.FromDateTime(StartDate ?? DateTime.Today);
        var day = start;
        var total = 0;
        var valid = true;
        for (var i = 0; i < Phases.Count; i++)
        {
            var phase = Phases[i];
            phase.Title = $"Fase {i + 1}";
            phase.Description = CycleText.PhaseDescription(phase.Kind);
            phase.Color = Palette.Phase(phase.Kind);
            if (phase.Weeks is { } weeks and >= 1 and <= Domain.Entities.TrainingCyclePhase.MaxWeeks)
            {
                var end = day.AddDays(weeks * 7 - 1);
                phase.PeriodText = CycleText.Period(day, end);
                day = end.AddDays(1);
                total += weeks;
            }
            else
            {
                phase.PeriodText = $"Informe de 1 a {Domain.Entities.TrainingCyclePhase.MaxWeeks} semanas";
                valid = false;
            }
        }
        TotalText = !valid
            ? "Confira as semanas de cada fase."
            : total > CyclePlanner.MaxTotalWeeks
                ? $"{CycleText.Weeks(total)}: o máximo é {CyclePlanner.MaxTotalWeeks}."
                : $"{CycleText.Weeks(total)} · {CycleText.Period(start, day.AddDays(-1))}";
        CanAddPhase = Phases.Count < CyclePlanner.MaxPhases;
    }

    [RelayCommand]
    private void AddPhase()
    {
        if (Phases.Count >= CyclePlanner.MaxPhases) return;
        var last = Phases.LastOrDefault();
        var kind = last is null ? CyclePhaseKind.Hypertrophy : Kinds[(Array.IndexOf(Kinds, last.Kind) + 1) % Kinds.Length];
        var weeks = kind is CyclePhaseKind.Deload or CyclePhaseKind.Recovery ? 1 : 4;
        Phases.Add(new CyclePhaseEditItem(this, kind, weeks, last?.ProgramIndex ?? 0, null));
        Refresh();
    }

    internal void Move(CyclePhaseEditItem phase, int delta)
    {
        var index = Phases.IndexOf(phase);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Phases.Count) return;
        Phases.Move(index, target);
        Refresh();
    }

    internal void Remove(CyclePhaseEditItem phase)
    {
        if (Phases.Count <= 1)
        {
            _ = Dialogs.ToastAsync("O ciclo precisa de pelo menos uma fase.");
            return;
        }
        Phases.Remove(phase);
        Refresh();
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var bad = Phases.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Weeks is null);
        if (bad.p is not null)
        {
            await Dialogs.AlertAsync("Semanas", $"Fase {bad.i + 1}: informe o número de semanas.");
            return;
        }
        var input = new CycleInput(Name, DateOnly.FromDateTime(StartDate ?? DateTime.Today), Notes,
            Phases.Select(p => new CyclePhaseInput(p.Kind, p.Weeks!.Value,
                _programIds[Math.Clamp(p.ProgramIndex, 0, _programIds.Count - 1)], p.Notes)).ToList());
        if (_id == Guid.Empty)
        {
            var id = await cycles.CreateAsync(input);
            await Dialogs.ToastAsync("Ciclo criado");
            await Navigation.GoToAsync($"../{nameof(CycleDetailPage)}", Params(("id", id)));
        }
        else
        {
            await cycles.UpdateAsync(_id, input);
            await Dialogs.ToastAsync("Ciclo atualizado");
            await Navigation.GoBackAsync();
        }
    });
}
