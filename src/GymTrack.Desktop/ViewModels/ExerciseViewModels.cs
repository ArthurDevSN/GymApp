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

/// <summary>Lista filtrável de exercícios (base da biblioteca e do seletor).</summary>
public abstract partial class ExerciseListViewModelBase(AppServices services, ExerciseService exercises) : BaseViewModel(services)
{
    private const int AllGroups = 0;
    private readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(250));
    private ObservableCollection<ChipItem>? _muscleChips;
    protected IReadOnlyList<Exercise> All { get; set; } = [];
    protected ExerciseService ExerciseService { get; } = exercises;

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial string CountText { get; set; } = "";
    [ObservableProperty] public partial bool FavoritesOnly { get; set; }
    [ObservableProperty] public partial bool CustomOnly { get; set; }
    [ObservableProperty] public partial bool ShowArchived { get; set; }
    [ObservableProperty] public partial EquipmentType? Equipment { get; set; }
    [ObservableProperty] public partial string EquipmentText { get; set; } = "Equipamento";

    public ObservableCollection<ExerciseListItem> Items { get; } = [];

    public ObservableCollection<ChipItem> MuscleChips => _muscleChips ??= ChipItem.Create(SelectMuscleCommand,
        new[] { ("Todos", AllGroups, true) }.Concat(MuscleGroup.Defaults.Select(g => (g.Name, g.Id, false))).ToArray());

    protected override async Task LoadAsync()
    {
        All = await ExerciseService.SearchAsync(new ExerciseFilter(IncludeArchived: true));
        Apply();
    }

    partial void OnSearchTextChanged(string value) => _searchDebounce.Run(() =>
    {
        Apply();
        return Task.CompletedTask;
    });

    partial void OnFavoritesOnlyChanged(bool value) => Apply();
    partial void OnCustomOnlyChanged(bool value) => Apply();
    partial void OnShowArchivedChanged(bool value) => Apply();

    [RelayCommand]
    private void SelectMuscle(ChipItem chip)
    {
        ChipItem.SelectOnly(MuscleChips, chip);
        Apply();
    }

    [RelayCommand]
    private async Task ChooseEquipment()
    {
        var options = new List<string> { "Todos os equipamentos" };
        options.AddRange(Enum.GetValues<EquipmentType>().Select(Labels.Equipment));
        var choice = await Dialogs.ChooseAsync("Filtrar por equipamento", options);
        if (choice is null) return;
        Equipment = choice == options[0] ? null : Enum.GetValues<EquipmentType>().First(e => Labels.Equipment(e) == choice);
        EquipmentText = Equipment is null ? "Equipamento" : choice;
        Apply();
    }

    [RelayCommand]
    private void ToggleFavoritesFilter() => FavoritesOnly = !FavoritesOnly;

    [RelayCommand]
    private void ToggleCustomFilter() => CustomOnly = !CustomOnly;

    [RelayCommand]
    private void ToggleArchivedFilter() => ShowArchived = !ShowArchived;

    protected void Apply()
    {
        var group = MuscleChips.FirstOrDefault(c => c.IsSelected)?.Value ?? AllGroups;
        var filtered = All.Where(e =>
                (ShowArchived ? e.IsArchived : !e.IsArchived)
                && (group == AllGroups || e.PrimaryMuscleGroupId == group)
                && (Equipment is null || e.Equipment == Equipment)
                && (!FavoritesOnly || e.IsFavorite)
                && (!CustomOnly || e.IsCustom)
                && SearchNormalizer.Matches($"{e.Name} {e.NameEn}", SearchText))
            .ToList();
        var selected = Items.Where(i => i.IsSelected).Select(i => i.Id).ToHashSet();
        Items.Clear();
        foreach (var e in filtered)
            Items.Add(new ExerciseListItem(e) { IsSelected = selected.Contains(e.Id) || IsPreselected(e.Id) });
        CountText = filtered.Count == 1 ? "1 exercício" : $"{filtered.Count} exercícios";
    }

    protected virtual bool IsPreselected(Guid id) => false;
}

public sealed partial class ExercisesViewModel(AppServices services, ExerciseService exercises) : ExerciseListViewModelBase(services, exercises)
{
    [RelayCommand]
    private Task Open(ExerciseListItem item) => Navigation.GoToAsync(nameof(ExerciseDetailPage), Params(("id", item.Id)));

    [RelayCommand]
    private Task Create() => Navigation.GoToAsync(nameof(ExerciseEditPage));

    [RelayCommand]
    private Task ToggleFavorite(ExerciseListItem item) => RunAsync(async () =>
    {
        item.IsFavorite = await ExerciseService.ToggleFavoriteAsync(item.Id);
        Services.Haptics.Tap();
        All = await ExerciseService.SearchAsync(new ExerciseFilter(IncludeArchived: true));
    }, showBusy: false);
}

/// <summary>Seletor de exercícios (múltipla seleção) usado nas fichas e durante o treino.</summary>
public sealed partial class ExercisePickerViewModel(AppServices services, ExerciseService exercises)
    : ExerciseListViewModelBase(services, exercises), IQueryAttributable
{
    private Action<IReadOnlyList<Guid>>? _onSelected;
    private readonly List<Guid> _selectionOrder = [];

    [ObservableProperty] public partial string PageTitle { get; set; } = "Escolher exercícios";
    [ObservableProperty] public partial string ConfirmText { get; set; } = "Selecione exercícios";
    [ObservableProperty] public partial bool HasSelection { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("onSelected", out var cb) && cb is Action<IReadOnlyList<Guid>> callback) _onSelected = callback;
        if (query.TryGetValue("title", out var title) && title is string t) PageTitle = t;
    }

    protected override bool IsPreselected(Guid id) => _selectionOrder.Contains(id);

    [RelayCommand]
    private void Toggle(ExerciseListItem item)
    {
        item.IsSelected = !item.IsSelected;
        if (item.IsSelected) _selectionOrder.Add(item.Id);
        else _selectionOrder.Remove(item.Id);
        Services.Haptics.Tap();
        HasSelection = _selectionOrder.Count > 0;
        ConfirmText = _selectionOrder.Count switch
        {
            0 => "Selecione exercícios",
            1 => "Adicionar 1 exercício",
            var n => $"Adicionar {n} exercícios"
        };
    }

    [RelayCommand]
    private async Task Confirm()
    {
        var selected = _selectionOrder.ToList();
        await Navigation.GoBackAsync();
        _onSelected?.Invoke(selected);
    }

    [RelayCommand]
    private Task CreateCustom() => Navigation.GoToAsync(nameof(ExerciseEditPage));
}

public sealed record InfoLine(string Title, string Value);

public sealed partial class ExerciseDetailViewModel(
    AppServices services,
    ExerciseService exercises,
    SessionService sessions,
    PersonalRecordService records,
    FileDialogService files) : BaseViewModel(services), IQueryAttributable
{
    private Guid _id;
    private Exercise? _exercise;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? NameEn { get; set; }
    [ObservableProperty] public partial Bitmap? Image { get; set; }

    /// <summary>GIF da ilustração (início e fim do movimento), quando houver; senão a tela mostra <see cref="Image"/>.</summary>
    [ObservableProperty] public partial GifAnimation? Animation { get; set; }

    [ObservableProperty] public partial string ImageCaption { get; set; } = "";
    [ObservableProperty] public partial bool IsPlaceholder { get; set; }
    [ObservableProperty] public partial string GroupText { get; set; } = "";
    [ObservableProperty] public partial string? SecondaryText { get; set; }
    [ObservableProperty] public partial string EquipmentText { get; set; } = "";
    [ObservableProperty] public partial string TypeText { get; set; } = "";
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Instructions { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string RestText { get; set; } = "";
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsCustom { get; set; }
    [ObservableProperty] public partial bool IsArchived { get; set; }
    [ObservableProperty] public partial string? LastText { get; set; }
    [ObservableProperty] public partial string FavoriteIcon { get; set; } = Icons.StarOutline;

    public ObservableCollection<InfoLine> Records { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        _exercise = await exercises.GetAsync(_id);
        if (_exercise is null)
        {
            await Navigation.GoBackAsync();
            return;
        }
        var e = _exercise;
        var unit = Unit;
        Name = e.Name;
        NameEn = e.NameEn;
        var media = e.PrimaryMedia;
        Image = MediaImage.Large(media?.Path, e.PrimaryMuscleGroupId);
        Animation = MediaImage.Animation(media?.Path);
        IsPlaceholder = media is null || media.Source == MediaSource.Placeholder;
        ImageCaption = media?.Source switch
        {
            MediaSource.UserImported => "Imagem escolhida por você",
            MediaSource.Bundled => string.Join(" · ", new[] { media.License, media.Attribution }.Where(s => !string.IsNullOrWhiteSpace(s))),
            _ => "Imagem ilustrativa pendente (placeholder). Clique em \"Alterar imagem\" para usar uma foto sua."
        };
        GroupText = MuscleGroup.NameOf(e.PrimaryMuscleGroupId);
        var secondary = e.SecondaryMuscleGroupIds.Select(MuscleGroup.NameOf).ToList();
        SecondaryText = secondary.Count == 0 ? null : string.Join(", ", secondary);
        EquipmentText = Labels.Equipment(e.Equipment);
        TypeText = Labels.ExerciseKind(e.Type) + (e.IsUnilateral ? " · unilateral (registre por lado)" : "");
        Description = e.Description;
        Instructions = e.Instructions;
        Notes = e.Notes;
        RestText = e.DefaultRestSeconds is { } r ? Labels.Duration(r) : $"Padrão do app ({Labels.Duration(Services.Settings.Current.DefaultRestSeconds)})";
        IsFavorite = e.IsFavorite;
        FavoriteIcon = IsFavorite ? Icons.Star : Icons.StarOutline;
        IsCustom = e.IsCustom;
        IsArchived = e.IsArchived;

        var last = await sessions.GetLastPerformanceAsync(_id);
        LastText = last is null
            ? null
            : $"{Labels.Date(last.Date)} · {last.SessionName}\n" + string.Join("  ·  ", last.Sets.Select(s =>
                Labels.SetSummary(e.Type, s.WeightKg, s.Reps, s.DurationSeconds, s.DistanceMeters, unit)));

        Records.Clear();
        foreach (var pr in (await records.GetForExerciseAsync(_id))
                     .Where(p => p.RecordType != RecordType.MaxRepsAtWeight)
                     .OrderBy(p => p.RecordType))
        {
            Records.Add(new InfoLine(Labels.Record(pr.RecordType, pr.WeightKg, unit),
                $"{Labels.RecordValue(pr.RecordType, pr.Value, unit)} · {Labels.Date(pr.SessionDate)}"));
        }
    }

    [RelayCommand]
    private Task ToggleFavorite() => RunAsync(async () =>
    {
        IsFavorite = await exercises.ToggleFavoriteAsync(_id);
        FavoriteIcon = IsFavorite ? Icons.Star : Icons.StarOutline;
        Services.Haptics.Tap();
    }, showBusy: false);

    [RelayCommand]
    private Task Edit() => Navigation.GoToAsync(nameof(ExerciseEditPage), Params(("id", _id)));

    [RelayCommand]
    private Task Zoom() => Navigation.GoToAsync(nameof(ImageViewerPage), Params(
        ("path", _exercise?.PrimaryMedia?.Path ?? ""), ("group", _exercise?.PrimaryMuscleGroupId ?? 0), ("title", Name), ("caption", ZoomCaption())));

    /// <summary>Na ampliação, imagens da biblioteca mostram também a fonte (as licenças CC pedem o link do original).</summary>
    private string ZoomCaption() => _exercise?.PrimaryMedia is { Source: MediaSource.Bundled, SourceUrl: { Length: > 0 } url }
        ? $"{ImageCaption}\nFonte: {url}"
        : ImageCaption;

    [RelayCommand]
    private Task Progress() => Navigation.GoToAsync(nameof(ExerciseProgressPage), Params(("id", _id)));

    [RelayCommand]
    private Task ChangeImage() => RunAsync(async () =>
    {
        var options = new List<string> { "Escolher imagem do computador" };
        if (_exercise?.PrimaryMedia?.Source == MediaSource.UserImported) options.Add("Restaurar imagem original");
        var choice = await Dialogs.ChooseAsync("Imagem do exercício", options);
        if (choice == "Escolher imagem do computador")
        {
            var picked = await files.PickImageAsync();
            if (picked is not { } image) return;
            await using (image.Content)
                await exercises.SetImageAsync(_id, image.Content, image.Extension);
            await Dialogs.ToastAsync("Imagem atualizada. Treinos antigos mantêm a imagem da época.");
        }
        else if (choice == "Restaurar imagem original")
        {
            await exercises.ResetImageAsync(_id);
        }
        else return;
        await LoadAsync();
    });

    [RelayCommand]
    private Task More() => RunAsync(async () =>
    {
        var options = new List<string> { "Editar", "Duplicar como personalizado", "Ver evolução" };
        if (IsArchived) options.Add("Restaurar exercício");
        var choice = await Dialogs.ChooseAsync(Name, options, destructive: IsArchived || !IsCustom ? null : "Excluir exercício");
        switch (choice)
        {
            case "Editar": await Edit(); break;
            case "Ver evolução": await Progress(); break;
            case "Duplicar como personalizado":
                var copy = await exercises.DuplicateAsCustomAsync(_id);
                await Navigation.GoToAsync($"../{nameof(ExerciseEditPage)}", Params(("id", copy)));
                break;
            case "Restaurar exercício":
                await exercises.RestoreAsync(_id);
                await LoadAsync();
                break;
            case "Excluir exercício":
                if (!await Dialogs.ConfirmAsync("Excluir exercício?",
                        "Se ele já foi usado em fichas ou treinos, será apenas arquivado para preservar o histórico.", "Excluir"))
                    return;
                var deleted = await exercises.DeleteOrArchiveAsync(_id);
                await Dialogs.ToastAsync(deleted ? "Exercício excluído" : "Exercício arquivado (usado no histórico)");
                await Navigation.GoBackAsync();
                break;
        }
    });
}

public sealed partial class ExerciseEditViewModel(AppServices services, ExerciseService exercises, FileDialogService files)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private Guid _id;
    private bool _loaded;
    private (Stream Content, string Extension)? _pendingImage;
    private ObservableCollection<ChipItem>? _secondary;

    public IReadOnlyList<string> MuscleNames { get; } = MuscleGroup.Defaults.Select(g => g.Name).ToList();
    public IReadOnlyList<string> EquipmentNames { get; } = Enum.GetValues<EquipmentType>().Select(Labels.Equipment).ToList();
    public IReadOnlyList<string> TypeNames { get; } = Enum.GetValues<ExerciseType>().Select(Labels.ExerciseKind).ToList();

    [ObservableProperty] public partial string PageTitle { get; set; } = "Novo exercício";
    [ObservableProperty] public partial bool IsNew { get; set; } = true;
    [ObservableProperty] public partial bool CanEditAll { get; set; } = true;
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? NameEn { get; set; }
    [ObservableProperty] public partial int PrimaryIndex { get; set; }
    [ObservableProperty] public partial int EquipmentIndex { get; set; }
    [ObservableProperty] public partial int TypeIndex { get; set; }
    [ObservableProperty] public partial bool IsUnilateral { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Instructions { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string RestText { get; set; } = "";
    [ObservableProperty] public partial Bitmap? Image { get; set; }
    [ObservableProperty] public partial string ImageHint { get; set; } = "Sem imagem própria: será usado um placeholder identificado.";

    public ObservableCollection<ChipItem> SecondaryChips => _secondary ??= ChipItem.Create(ToggleSecondaryCommand,
        MuscleGroup.Defaults.Select(g => (g.Name, g.Id, false)).ToArray());

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        if (_id == Guid.Empty)
        {
            Image = MediaImage.From(null, MuscleGroup.Defaults[PrimaryIndex].Id);
            return;
        }
        var e = await exercises.GetAsync(_id);
        if (e is null) return;
        IsNew = false;
        CanEditAll = e.IsCustom;
        PageTitle = e.IsCustom ? "Editar exercício" : "Observações do exercício";
        Name = e.Name;
        NameEn = e.NameEn;
        PrimaryIndex = Math.Max(0, MuscleGroup.Defaults.ToList().FindIndex(g => g.Id == e.PrimaryMuscleGroupId));
        EquipmentIndex = Math.Max(0, Array.IndexOf(Enum.GetValues<EquipmentType>(), e.Equipment));
        TypeIndex = Math.Max(0, Array.IndexOf(Enum.GetValues<ExerciseType>(), e.Type));
        IsUnilateral = e.IsUnilateral;
        Description = e.Description;
        Instructions = e.Instructions;
        Notes = e.Notes;
        RestText = e.DefaultRestSeconds?.ToString() ?? "";
        foreach (var chip in SecondaryChips) chip.IsSelected = e.SecondaryMuscleGroupIds.Contains(chip.Value);
        Image = MediaImage.From(e.PrimaryMedia?.Path, e.PrimaryMuscleGroupId);
        ImageHint = e.PrimaryMedia?.Source == MediaSource.UserImported ? "Imagem escolhida por você." : ImageHint;
    }

    partial void OnPrimaryIndexChanged(int value)
    {
        if (_pendingImage is null && IsNew && value >= 0 && value < MuscleGroup.Defaults.Count)
            Image = MediaImage.From(null, MuscleGroup.Defaults[value].Id);
    }

    [RelayCommand]
    private void ToggleSecondary(ChipItem chip) => chip.IsSelected = !chip.IsSelected;

    [RelayCommand]
    private Task PickImage() => RunAsync(async () =>
    {
        var picked = await files.PickImageAsync();
        if (picked is not { } image) return;
        if (_pendingImage is { } old) await old.Content.DisposeAsync();
        _pendingImage = image;
        var bytes = ((MemoryStream)image.Content).ToArray();
        Image = Bitmap.DecodeToWidth(new MemoryStream(bytes), 600);
        ImageHint = "Nova imagem selecionada (será salva ao confirmar).";
    });

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var input = new ExerciseInput(
            Name,
            NameEn,
            MuscleGroup.Defaults[Math.Clamp(PrimaryIndex, 0, MuscleGroup.Defaults.Count - 1)].Id,
            SecondaryChips.Where(c => c.IsSelected).Select(c => c.Value).ToList(),
            Enum.GetValues<EquipmentType>()[Math.Clamp(EquipmentIndex, 0, EquipmentNames.Count - 1)],
            Enum.GetValues<ExerciseType>()[Math.Clamp(TypeIndex, 0, TypeNames.Count - 1)],
            IsUnilateral,
            Description,
            Instructions,
            Notes,
            NumberParser.ParseSeconds(RestText));
        var id = _id;
        if (IsNew) id = await exercises.CreateCustomAsync(input);
        else await exercises.UpdateAsync(_id, input);

        if (_pendingImage is { } image)
        {
            image.Content.Position = 0;
            await exercises.SetImageAsync(id, image.Content, image.Extension);
            await image.Content.DisposeAsync();
            _pendingImage = null;
        }
        await Dialogs.ToastAsync(IsNew ? "Exercício criado" : "Exercício salvo");
        await Navigation.GoBackAsync();
    });
}
