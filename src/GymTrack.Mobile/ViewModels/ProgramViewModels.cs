using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

public sealed record ProgramCardItem(Guid Id, string Name, string Details, string Stats, string StatusText, bool IsActive, bool IsArchived, bool IsSample)
{
    public static ProgramCardItem From(ProgramSummary p)
    {
        var dates = (p.StartDate, p.EndDate) switch
        {
            ({ } s, { } e) => $" · {Labels.Date(s)} a {Labels.Date(e)}",
            ({ } s, null) => $" · desde {Labels.Date(s)}",
            _ => ""
        };
        var last = p.LastSessionDate is { } l ? $" · último em {Labels.Date(l)}" : "";
        return new ProgramCardItem(p.Id, p.Name, $"{Labels.Goal(p.Goal)}{dates}",
            $"{p.TemplateCount} ficha{(p.TemplateCount == 1 ? "" : "s")} · {p.SessionCount} treino{(p.SessionCount == 1 ? "" : "s")}{last}",
            Labels.Status(p.Status), p.Status == ProgramStatus.Active, p.Status == ProgramStatus.Archived, p.IsSample);
    }
}

public sealed partial class ProgramsViewModel(AppServices services, ProgramService programs, CycleService cycles) : BaseViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private IReadOnlyList<ProgramSummary> _all = [];

    /// <summary>Atalho para a periodização: o ciclo em andamento (ou o próximo planejado), se houver.</summary>
    [ObservableProperty] public partial string CycleSummaryText { get; set; } = NoCycleText;

    private const string NoCycleText = "Organize o treino em fases: adaptação, hipertrofia, força, deload…";

    private ObservableCollection<ChipItem>? _filters;

    public ObservableCollection<ChipItem> Filters => _filters ??= ChipItem.Create(SelectFilterCommand,
        ("Todos", 0, true), ("Ativo", (int)ProgramStatus.Active, false), ("Inativos", (int)ProgramStatus.Inactive, false), ("Arquivados", (int)ProgramStatus.Archived, false));

    public ObservableCollection<ProgramCardItem> Programs { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; } = "";

    protected override async Task LoadAsync()
    {
        _all = await programs.ListAsync(null);
        Apply();
        var list = await cycles.ListAsync();
        var cycle = list.FirstOrDefault(c => c.Status == Domain.Services.CycleStatus.Active)
                    ?? list.Where(c => c.Status == Domain.Services.CycleStatus.Planned).OrderBy(c => c.StartDate).FirstOrDefault();
        CycleSummaryText = cycle is null ? NoCycleText : $"{cycle.Name} · {CycleText.Summary(cycle)}";
    }

    [RelayCommand]
    private Task OpenCycles() => Navigation.GoToAsync(nameof(CyclesPage));

    [RelayCommand]
    private void SelectFilter(ChipItem chip)
    {
        ChipItem.SelectOnly(Filters, chip);
        Apply();
    }

    private void Apply()
    {
        var filter = Filters.First(f => f.IsSelected).Value;
        Programs.Clear();
        foreach (var p in _all.Where(p => filter == 0 || (int)p.Status == filter))
            Programs.Add(ProgramCardItem.From(p));
        IsEmpty = Programs.Count == 0;
        EmptyText = _all.Count == 0
            ? "Você ainda não tem programas. Crie o primeiro, por exemplo \"Hipertrofia — Dezembro de 2026\"."
            : "Nenhum programa neste filtro.";
    }

    [RelayCommand]
    private Task Create() => Navigation.GoToAsync(nameof(ProgramEditPage));

    [RelayCommand]
    private Task Open(ProgramCardItem item) => Navigation.GoToAsync(nameof(ProgramDetailPage), Params(("id", item.Id)));
}

public sealed partial class ProgramTemplateItem(WorkoutTemplate t, bool canStart) : ObservableObject
{
    public Guid Id { get; } = t.Id;
    public string Name { get; } = t.Name;
    public bool IsArchived { get; } = t.IsArchived;
    public bool CanStart { get; } = canStart && !t.IsArchived && (t.CurrentVersion?.Exercises.Count ?? 0) > 0;
    public string Subtitle { get; } = Describe(t);
    public string MuscleText { get; } = string.Join(" · ", (t.CurrentVersion?.OrderedExercises ?? [])
        .Where(e => e.Exercise is not null).Select(e => e.Exercise!.PrimaryMuscleGroupId).Distinct().Select(MuscleGroup.NameOf));
    public string DaysText { get; } = Labels.Days(t.ScheduledDays);
    public bool HasDays => DaysText.Length > 0;

    private static string Describe(WorkoutTemplate t)
    {
        var v = t.CurrentVersion;
        var count = v?.Exercises.Count ?? 0;
        var text = count == 0 ? "Sem exercícios" : $"{count} exercício{(count == 1 ? "" : "s")} · ~{v!.EstimateDurationMinutes()} min";
        if (v is { VersionNumber: > 1 }) text += $" · versão {v.VersionNumber}";
        if (t.IsArchived) text += " · arquivada";
        return text;
    }
}

public sealed partial class ProgramDetailViewModel(
    AppServices services,
    ProgramService programs,
    TemplateService templates,
    WorkoutLauncher launcher) : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;
    private TrainingProgram? _program;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string GoalText { get; set; } = "";
    [ObservableProperty] public partial string DatesText { get; set; } = "";
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool IsArchived { get; set; }
    [ObservableProperty] public partial bool IsSample { get; set; }
    [ObservableProperty] public partial bool ShowArchivedTemplates { get; set; }
    [ObservableProperty] public partial bool HasArchivedTemplates { get; set; }
    [ObservableProperty] public partial bool HasTemplates { get; set; }
    [ObservableProperty] public partial bool ShowNoTemplates { get; set; }

    public ObservableCollection<ProgramTemplateItem> Templates { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        _program = await programs.GetAsync(_id);
        if (_program is null)
        {
            await Dialogs.AlertAsync("Programa não encontrado", "Ele pode ter sido excluído.");
            await Navigation.GoBackAsync();
            return;
        }
        var p = _program;
        Name = p.Name;
        StatusText = Labels.Status(p.Status);
        GoalText = Labels.Goal(p.Goal);
        DatesText = (p.StartDate, p.EndDate) switch
        {
            ({ } s, { } e) => $"{Labels.Date(s)} a {Labels.Date(e)}",
            ({ } s, null) => $"Início em {Labels.Date(s)}",
            (null, { } e) => $"Até {Labels.Date(e)}",
            _ => "Sem datas definidas"
        };
        Description = p.Description;
        Notes = p.Notes;
        IsActive = p.IsActive;
        IsArchived = p.IsArchived;
        IsSample = p.IsSample;
        HasArchivedTemplates = p.Templates.Any(t => t.IsArchived);
        BuildTemplates();
    }

    partial void OnShowArchivedTemplatesChanged(bool value) => BuildTemplates();

    private void BuildTemplates()
    {
        if (_program is null) return;
        Templates.Clear();
        foreach (var t in _program.Templates.Where(t => ShowArchivedTemplates || !t.IsArchived).OrderBy(t => t.SortOrder))
            Templates.Add(new ProgramTemplateItem(t, _program.IsActive));
        HasTemplates = Templates.Count > 0;
        ShowNoTemplates = !HasTemplates;
    }

    [RelayCommand]
    private Task Edit() => Navigation.GoToAsync(nameof(ProgramEditPage), Params(("id", _id)));

    [RelayCommand]
    private Task OpenTemplate(ProgramTemplateItem item) => Navigation.GoToAsync(nameof(TemplateEditPage), Params(("id", item.Id)));

    [RelayCommand]
    private Task StartTemplate(ProgramTemplateItem item) => RunAsync(() => launcher.StartTemplateAsync(item.Id));

    [RelayCommand]
    private Task AddTemplate() => RunAsync(async () =>
    {
        var name = await Dialogs.PromptAsync("Nova ficha", "Nome da ficha (ex.: Treino A — Peito e tríceps)", placeholder: "Treino A");
        if (string.IsNullOrWhiteSpace(name)) return;
        var id = await templates.CreateAsync(_id, new TemplateInput(name, null, WeekDays.None));
        await Navigation.GoToAsync(nameof(TemplateEditPage), Params(("id", id)));
    });

    [RelayCommand]
    private Task MoveTemplate(ProgramTemplateItem item) => RunAsync(async () =>
    {
        var choice = await Dialogs.ChooseAsync(item.Name, ["Mover para cima", "Mover para baixo"]);
        if (choice is null) return;
        var ordered = _program!.Templates.Where(t => !t.IsArchived).OrderBy(t => t.SortOrder).Select(t => t.Id).ToList();
        var index = ordered.IndexOf(item.Id);
        var target = choice == "Mover para cima" ? index - 1 : index + 1;
        if (index < 0 || target < 0 || target >= ordered.Count) return;
        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        await templates.ReorderAsync(_id, ordered);
        await LoadAsync();
    });

    [RelayCommand]
    private Task ToggleActive() => RunAsync(async () =>
    {
        if (IsActive)
        {
            await programs.DeactivateAsync(_id);
            await Dialogs.ToastAsync("Programa desativado");
        }
        else
        {
            await programs.ActivateAsync(_id);
            await Dialogs.ToastAsync("Programa ativado");
        }
        await LoadAsync();
    });

    [RelayCommand]
    private Task Duplicate() => RunAsync(async () =>
    {
        var id = await programs.DuplicateAsync(_id);
        await Dialogs.ToastAsync("Programa duplicado");
        await Navigation.GoToAsync($"../{nameof(ProgramDetailPage)}", Params(("id", id)));
    });

    [RelayCommand]
    private Task ToggleArchive() => RunAsync(async () =>
    {
        if (IsArchived)
        {
            await programs.UnarchiveAsync(_id);
            await Dialogs.ToastAsync("Programa desarquivado");
        }
        else
        {
            if (!await Dialogs.ConfirmAsync("Arquivar programa?",
                    "O programa sairá da lista principal, mas todas as fichas, versões e sessões continuarão disponíveis no histórico.", "Arquivar"))
                return;
            await programs.ArchiveAsync(_id);
            await Dialogs.ToastAsync("Programa arquivado");
        }
        await LoadAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Excluir definitivamente?",
                "O programa, suas fichas e versões serão apagados de forma permanente. As sessões já realizadas permanecem no histórico (com o nome do programa). Prefira arquivar se quiser apenas ocultá-lo.",
                "Continuar"))
            return;
        var typed = await Dialogs.PromptAsync("Confirmação", "Digite EXCLUIR para confirmar a exclusão permanente.", placeholder: "EXCLUIR");
        if (!string.Equals(typed?.Trim(), "EXCLUIR", StringComparison.OrdinalIgnoreCase)) return;
        await programs.DeleteAsync(_id);
        await Dialogs.ToastAsync("Programa excluído");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task More() => RunAsync(async () =>
    {
        var options = new List<string> { "Editar dados", "Duplicar programa", IsArchived ? "Desarquivar" : "Arquivar", "Ver histórico deste programa" };
        var choice = await Dialogs.ChooseAsync(Name, options, destructive: "Excluir definitivamente");
        switch (choice)
        {
            case "Editar dados": await Edit(); break;
            case "Duplicar programa": await Duplicate(); break;
            case "Arquivar" or "Desarquivar": await ToggleArchive(); break;
            case "Ver histórico deste programa": await Navigation.GoToAsync("//history", Params(("programId", _id))); break;
            case "Excluir definitivamente": await Delete(); break;
        }
    });
}

public sealed partial class ProgramEditViewModel(AppServices services, ProgramService programs) : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;
    private bool _loaded;

    public IReadOnlyList<TrainingGoal> Goals { get; } = Enum.GetValues<TrainingGoal>();
    public IReadOnlyList<string> GoalNames { get; } = Enum.GetValues<TrainingGoal>().Select(Labels.Goal).ToList();

    [ObservableProperty] public partial string PageTitle { get; set; } = "Novo programa";
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial int GoalIndex { get; set; }
    [ObservableProperty] public partial bool HasStartDate { get; set; } = true;
    [ObservableProperty] public partial DateTime? StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool HasEndDate { get; set; }
    [ObservableProperty] public partial DateTime? EndDate { get; set; } = DateTime.Today.AddMonths(2);
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool IsNew { get; set; } = true;
    [ObservableProperty] public partial bool SetActive { get; set; } = true;

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        if (_id == Guid.Empty)
        {
            SetActive = await programs.GetActiveAsync() is null;
            return;
        }
        var p = await programs.GetAsync(_id);
        if (p is null) return;
        IsNew = false;
        PageTitle = "Editar programa";
        Name = p.Name;
        Description = p.Description;
        GoalIndex = Math.Max(0, Array.IndexOf(Goals.ToArray(), p.Goal));
        HasStartDate = p.StartDate.HasValue;
        StartDate = p.StartDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        HasEndDate = p.EndDate.HasValue;
        EndDate = p.EndDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today.AddMonths(2);
        Notes = p.Notes;
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var input = new ProgramInput(
            Name,
            Description,
            Goals[Math.Clamp(GoalIndex, 0, Goals.Count - 1)],
            HasStartDate && StartDate is { } s ? DateOnly.FromDateTime(s) : null,
            HasEndDate && EndDate is { } e ? DateOnly.FromDateTime(e) : null,
            Notes);
        if (IsNew)
        {
            var id = await programs.CreateAsync(input, SetActive);
            await Dialogs.ToastAsync("Programa criado. Agora adicione as fichas.");
            await Navigation.GoToAsync($"../{nameof(ProgramDetailPage)}", Params(("id", id)));
        }
        else
        {
            await programs.UpdateAsync(_id, input);
            await Dialogs.ToastAsync("Programa atualizado");
            await Navigation.GoBackAsync();
        }
    });
}
