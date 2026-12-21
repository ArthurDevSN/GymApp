using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;

namespace GymTrack.Desktop.ViewModels;

// ---------- Medidas ----------

/// <summary>Local na lista de medidas (último valor e variações). Clicar mostra o histórico dele.</summary>
public sealed partial class SiteSummaryItem(CircumferenceSite site, string value, string details) : ObservableObject
{
    public CircumferenceSite Site { get; } = site;
    public string Name { get; } = Labels.Site(site);
    public string Value { get; } = value;
    public string Details { get; } = details;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public System.Windows.Input.ICommand? TapCommand { get; init; }
}

/// <summary>Dia com medidas na lista (clicar abre para corrigir ou excluir).</summary>
public sealed record MeasurementDayItem(DateOnly Date, string Day, string Month, string Title, string Details, bool IsSample)
{
    public System.Windows.Input.ICommand? TapCommand { get; init; }
}

/// <summary>Campo de um local no registro de medidas.</summary>
public sealed partial class SiteField(CircumferenceSite site) : ObservableObject
{
    public CircumferenceSite Site { get; } = site;
    public string Name { get; } = Labels.Site(site);
    [ObservableProperty] public partial string Text { get; set; } = "";
    [ObservableProperty] public partial string Placeholder { get; set; } = "cm";
}

/// <summary>Medidas corporais: situação de cada local, histórico do local escolhido, comparação entre datas e dias registrados.</summary>
public sealed partial class MeasurementsViewModel(AppServices services, BodyCircumferenceService measurements) : BaseViewModel(services)
{
    private CircumferenceSite _selected = CircumferenceSite.Waist;
    private List<DateOnly> _days = [];
    private bool _comparing;

    public ObservableCollection<SiteSummaryItem> Sites { get; } = [];
    public ObservableCollection<MeasurementDayItem> Days { get; } = [];
    public ObservableCollection<SummaryLine> SiteHistory { get; } = [];
    public ObservableCollection<SummaryLine> ComparisonLines { get; } = [];
    public ObservableCollection<string> DayOptions { get; } = [];

    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string SelectedSiteTitle { get; set; } = "";
    [ObservableProperty] public partial bool HasSiteHistory { get; set; }
    [ObservableProperty] public partial bool HasSiteChart { get; set; }
    [ObservableProperty] public partial ISeries[] SiteSeries { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] SiteX { get; set; } = [];
    [ObservableProperty] public partial ICartesianAxis[] SiteY { get; set; } = [];
    [ObservableProperty] public partial bool CanCompare { get; set; }
    [ObservableProperty] public partial int CompareFirstIndex { get; set; } = -1;
    [ObservableProperty] public partial int CompareSecondIndex { get; set; } = -1;

    protected override async Task LoadAsync()
    {
        var overview = await measurements.GetOverviewAsync();
        HasData = overview.HasAny;
        IsEmpty = !overview.HasAny;

        Sites.Clear();
        foreach (var s in overview.Sites)
            Sites.Add(new SiteSummaryItem(s.Site, s.LatestCm is { } cm ? Labels.Centimeters(cm) : "—", BodyText.SiteDetails(s))
            {
                TapCommand = SelectSiteCommand,
                IsSelected = s.Site == _selected
            });

        Days.Clear();
        foreach (var d in overview.Days)
            Days.Add(new MeasurementDayItem(d.Date, d.Date.Day.ToString("00"), d.Date.ToString("MMM", Labels.Culture).TrimEnd('.').ToUpperInvariant(),
                Labels.Count(d.Values.Count, "medida", "medidas"), BodyText.DayDetails(d), d.IsSample) { TapCommand = OpenDayCommand });

        // Comparação: por padrão, o primeiro dia contra o mais recente.
        _comparing = true;
        _days = overview.Days.Select(d => d.Date).ToList();
        DayOptions.Clear();
        foreach (var day in _days) DayOptions.Add(Labels.Date(day));
        CanCompare = _days.Count >= 2;
        CompareFirstIndex = CanCompare ? _days.Count - 1 : -1;
        CompareSecondIndex = CanCompare ? 0 : -1;
        _comparing = false;

        await LoadSiteAsync();
        await LoadComparisonAsync();
    }

    private async Task LoadSiteAsync()
    {
        SelectedSiteTitle = $"Histórico: {Labels.Site(_selected)}";
        var history = await measurements.GetSiteHistoryAsync(_selected);
        SiteHistory.Clear();
        foreach (var p in history)
            SiteHistory.Add(new SummaryLine(Labels.Date(p.Date),
                p.ChangeFromPrevious is { } change ? $"{Labels.Centimeters(p.ValueCm)} ({Labels.SignedCentimeters(change)})" : Labels.Centimeters(p.ValueCm)));
        HasSiteHistory = history.Count > 0;
        HasSiteChart = history.Count >= 2;
        SiteSeries = ChartFactory.Line(history.OrderBy(p => p.Date).Select(p => (p.Date.ToDateTime(TimeOnly.MinValue), (double)p.ValueCm)),
            Labels.Site(_selected), v => $"{v:0.#} cm");
        SiteX = ChartFactory.DateAxis(TimeSpan.FromDays(1), x => x.ToString("dd/MM", Labels.Culture));
        SiteY = ChartFactory.ValueAxis(v => $"{v:0.#}", null);
    }

    private async Task LoadComparisonAsync()
    {
        ComparisonLines.Clear();
        if (!CanCompare || CompareFirstIndex < 0 || CompareSecondIndex < 0 || CompareFirstIndex == CompareSecondIndex) return;
        var comparison = await measurements.CompareAsync(_days[CompareFirstIndex], _days[CompareSecondIndex]);
        foreach (var line in BodyText.Comparison(comparison)) ComparisonLines.Add(line);
    }

    partial void OnCompareFirstIndexChanged(int value)
    {
        if (!_comparing) _ = RunAsync(LoadComparisonAsync, showBusy: false);
    }

    partial void OnCompareSecondIndexChanged(int value)
    {
        if (!_comparing) _ = RunAsync(LoadComparisonAsync, showBusy: false);
    }

    [RelayCommand]
    private Task SelectSite(SiteSummaryItem item) => RunAsync(async () =>
    {
        _selected = item.Site;
        foreach (var s in Sites) s.IsSelected = s.Site == item.Site;
        await LoadSiteAsync();
    }, showBusy: false);

    [RelayCommand]
    private Task Add() => Navigation.GoToAsync(nameof(MeasurementEntryPage));

    [RelayCommand]
    private Task OpenDay(MeasurementDayItem item) =>
        Navigation.GoToAsync(nameof(MeasurementEntryPage), Params(("date", item.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
}

/// <summary>Registrar ou corrigir as medidas de um dia (só os locais medidos precisam ser preenchidos).</summary>
public sealed partial class MeasurementEntryViewModel(AppServices services, BodyCircumferenceService measurements)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private DateOnly? _original;
    private bool _loaded;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate { get; } = DateTime.Today;
    public ObservableCollection<SiteField> Fields { get; } = new(BodyCircumferenceService.Sites.Select(s => new SiteField(s)));

    [ObservableProperty] public partial string PageTitle { get; set; } = "Registrar medidas";
    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial bool IsSample { get; set; }
    [ObservableProperty] public partial bool HasImported { get; set; }
    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _original = query.TryGetValue("date", out var raw) && DateOnly.TryParseExact(raw?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date : null;
        IsEditing = _original is not null;
        PageTitle = IsEditing ? "Editar medidas" : "Registrar medidas";
    }

    protected override async Task LoadAsync()
    {
        // Os campos digitados não são descartados quando a tela reaparece.
        if (_loaded) return;
        _loaded = true;
        var overview = await measurements.GetOverviewAsync();
        foreach (var field in Fields)
            if (overview.Sites.FirstOrDefault(s => s.Site == field.Site)?.LatestCm is { } last)
                field.Placeholder = $"Último: {NumberParser.Format(last)}";
        if (_original is not { } day) return;
        var values = await measurements.GetDayAsync(day) ?? throw new NotFoundException("Medidas não encontradas.");
        Date = day.ToDateTime(TimeOnly.MinValue);
        IsSample = values.IsSample;
        HasImported = values.HasImported;
        foreach (var field in Fields)
            field.Text = values.Values.TryGetValue(field.Site, out var cm) ? NumberParser.Format(cm) : "";
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var errors = new List<string>();
        var inputs = new List<CircumferenceInput>();
        foreach (var field in Fields)
        {
            var value = NumberParser.ParseDecimal(field.Text);
            if (value is null && !string.IsNullOrWhiteSpace(field.Text)) errors.Add($"{field.Name}: digite só números (ex.: 82,5).");
            inputs.Add(new CircumferenceInput(field.Site, value));
        }
        // No computador a data pode ser apagada no campo (no celular o seletor sempre tem uma data).
        if (Date is null) errors.Insert(0, "Informe a data das medidas.");
        if (errors.Count > 0) throw new ValidationException(errors);
        await measurements.SaveDayAsync(DateOnly.FromDateTime(Date!.Value), inputs, _original);
        Services.Haptics.Success();
        await Dialogs.ToastAsync(IsEditing ? "Medidas salvas" : "Medidas registradas");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (_original is not { } day) return;
        if (!await Dialogs.ConfirmAsync("Excluir medidas?", $"Todas as medidas de {Labels.Date(day)} serão apagadas deste perfil.", "Excluir")) return;
        await measurements.DeleteDayAsync(day);
        await Dialogs.ToastAsync("Medidas excluídas");
        await Navigation.GoBackAsync();
    });
}

// ---------- Fotos de evolução ----------

/// <summary>Miniatura de uma foto de evolução na linha do tempo.</summary>
public sealed record PhotoTileItem(Guid Id, Bitmap? Image, string Date, string Category)
{
    public bool HasImage => Image is not null;
    public System.Windows.Input.ICommand? TapCommand { get; init; }
}

public sealed class PhotoMonthGroup(string title, IEnumerable<PhotoTileItem> items) : ObservableCollection<PhotoTileItem>(items)
{
    public string Title { get; } = title;
}

/// <summary>Linha do tempo das fotos de evolução, por mês, com filtro por ângulo.</summary>
public sealed partial class ProgressPhotosViewModel(AppServices services, ProgressPhotoService photos, FileDialogService files) : BaseViewModel(services)
{
    private ObservableCollection<ChipItem>? _filters;
    private PhotoCategory? _filter;

    public ObservableCollection<ChipItem> Filters => _filters ??= ChipItem.Create(SelectFilterCommand,
        ("Todas", 0, true), ("Frente", (int)PhotoCategory.Front, false), ("Lado", (int)PhotoCategory.Side, false), ("Costas", (int)PhotoCategory.Back, false));

    public ObservableCollection<PhotoMonthGroup> Groups { get; } = [];

    [ObservableProperty] public partial bool HasPhotos { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool CanCompare { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";

    protected override async Task LoadAsync()
    {
        var all = await photos.ListAsync();
        var list = _filter is { } category ? all.Where(p => p.Category == category).ToList() : all;
        // As miniaturas são lidas fora da interface (podem ser muitas fotos grandes).
        var tiles = await Task.Run(() => list.Select(p => new PhotoTileItem(p.Id, MediaImage.Optional(p.FilePath, 320),
            p.TakenOn.ToString("dd/MM", Labels.Culture), Labels.PhotoCategoryName(p.Category)) { TapCommand = OpenCommand }).ToList());
        Groups.Clear();
        foreach (var month in list.Zip(tiles).GroupBy(x => (x.First.TakenOn.Year, x.First.TakenOn.Month)))
            Groups.Add(new PhotoMonthGroup(Labels.MonthYear(new DateOnly(month.Key.Year, month.Key.Month, 1)), month.Select(x => x.Second)));
        HasPhotos = list.Count > 0;
        IsEmpty = all.Count == 0;
        CanCompare = all.Count >= 2;
        Summary = all.Count == 0 ? "Frente, lado e costas ao longo do tempo" : list.Count == 0
            ? "Nenhuma foto com este ângulo."
            : $"{Labels.Count(list.Count, "foto", "fotos")} · clique em uma foto para ver, corrigir ou excluir.";
    }

    [RelayCommand]
    private Task SelectFilter(ChipItem chip)
    {
        ChipItem.SelectOnly(Filters, chip);
        _filter = chip.Value == 0 ? null : (PhotoCategory)chip.Value;
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private Task Add() => RunAsync(async () =>
    {
        var picked = await files.PickImageAsync("Escolha a foto de evolução");
        if (picked is not { } image) return;
        Guid id;
        await using (image.Content)
            id = await photos.AddAsync(image.Content, image.Extension,
                new ProgressPhotoInput(DateOnly.FromDateTime(DateTime.Today), _filter ?? PhotoCategory.Front, null));
        await Dialogs.ToastAsync("Foto adicionada. Confira a data e o ângulo.");
        await Navigation.GoToAsync(nameof(ProgressPhotoPage), Params(("id", id)));
    });

    [RelayCommand]
    private Task Open(PhotoTileItem item) => Navigation.GoToAsync(nameof(ProgressPhotoPage), Params(("id", item.Id)));

    [RelayCommand]
    private Task Compare() => Navigation.GoToAsync(nameof(PhotoComparePage));
}

/// <summary>Uma foto de evolução: ver, corrigir data, ângulo e observações, excluir ou comparar.</summary>
public sealed partial class ProgressPhotoViewModel(AppServices services, ProgressPhotoService photos)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private Guid _id;
    private string? _path;
    private bool _loaded;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate { get; } = DateTime.Today;
    public string[] Categories { get; } = Labels.PhotoCategoryChoices.Select(Labels.PhotoCategoryName).ToArray();

    [ObservableProperty] public partial Bitmap? Image { get; set; }
    [ObservableProperty] public partial bool HasImage { get; set; }
    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial int CategoryIndex { get; set; }
    [ObservableProperty] public partial string NotesText { get; set; } = "";
    [ObservableProperty] public partial string WeightInfo { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query) => _id = GetGuid(query, "id");

    protected override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        var photo = await photos.GetAsync(_id) ?? throw new NotFoundException("Foto não encontrada.");
        _path = photo.FilePath;
        Image = await Task.Run(() => MediaImage.Optional(photo.FilePath, 1000));
        HasImage = Image is not null;
        Date = photo.TakenOn.ToDateTime(TimeOnly.MinValue);
        CategoryIndex = Math.Max(0, Labels.PhotoCategoryChoices.ToList().IndexOf(photo.Category));
        NotesText = photo.Notes ?? "";
        WeightInfo = $"Peso: {BodyText.PhotoWeight(photo, Unit)}";
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        // No computador a data pode ser apagada no campo (no celular o seletor sempre tem uma data).
        if (Date is not { } date) throw new ValidationException(["Informe a data da foto."]);
        await photos.UpdateAsync(_id, new ProgressPhotoInput(DateOnly.FromDateTime(date),
            Labels.PhotoCategoryChoices[Math.Clamp(CategoryIndex, 0, Categories.Length - 1)], NotesText));
        await Dialogs.ToastAsync("Foto salva");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Excluir foto?", "A foto será apagada deste perfil e do computador.", "Excluir")) return;
        await photos.DeleteAsync(_id);
        await Dialogs.ToastAsync("Foto excluída");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Compare() => Navigation.GoToAsync(nameof(PhotoComparePage), Params(("id", _id)));

    /// <summary>Abre a foto no tamanho original, no visualizador do app.</summary>
    [RelayCommand]
    private Task Zoom() => HasImage
        ? Navigation.GoToAsync(nameof(ImageViewerPage), Params(("path", _path ?? ""), ("title", "Foto de evolução"), ("caption", WeightInfo)))
        : Task.CompletedTask;
}

/// <summary>Duas fotos lado a lado, com o intervalo entre elas e o peso de cada dia.</summary>
public sealed partial class PhotoCompareViewModel(AppServices services, ProgressPhotoService photos) : BaseViewModel(services), IQueryAttributable
{
    private List<ProgressPhotoItem> _all = [];
    private Guid? _requested;
    private bool _choosing;

    public ObservableCollection<string> Options { get; } = [];
    public ObservableCollection<SummaryLine> Lines { get; } = [];

    [ObservableProperty] public partial int FirstIndex { get; set; } = -1;
    [ObservableProperty] public partial int SecondIndex { get; set; } = -1;
    [ObservableProperty] public partial Bitmap? FirstImage { get; set; }
    [ObservableProperty] public partial Bitmap? SecondImage { get; set; }
    [ObservableProperty] public partial string FirstTitle { get; set; } = "";
    [ObservableProperty] public partial string SecondTitle { get; set; } = "";
    [ObservableProperty] public partial bool HasComparison { get; set; }
    [ObservableProperty] public partial bool NotEnough { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _requested = id == Guid.Empty ? null : id;
    }

    protected override async Task LoadAsync()
    {
        var previous = (FirstIndex >= 0 && FirstIndex < _all.Count ? _all[FirstIndex].Id : (Guid?)null,
            SecondIndex >= 0 && SecondIndex < _all.Count ? _all[SecondIndex].Id : (Guid?)null);
        _all = (await photos.ListAsync()).OrderBy(p => p.TakenOn).ToList();
        _choosing = true;
        Options.Clear();
        foreach (var p in _all) Options.Add(BodyText.PhotoTitle(p));
        NotEnough = _all.Count < 2;
        var (first, second) = previous is ({ } a, { } b) ? (a, b) : DefaultPair();
        FirstIndex = _all.FindIndex(p => p.Id == first);
        SecondIndex = _all.FindIndex(p => p.Id == second);
        _choosing = false;
        await UpdateAsync();
    }

    /// <summary>A foto pedida contra a primeira do mesmo ângulo; sem pedido, a primeira e a última do ângulo com mais fotos.</summary>
    private (Guid, Guid) DefaultPair()
    {
        if (_all.Count < 2) return (Guid.Empty, Guid.Empty);
        if (_requested is { } id && _all.FirstOrDefault(p => p.Id == id) is { } requested)
        {
            var sameAngle = _all.Where(p => p.Category == requested.Category && p.Id != id).ToList();
            var other = sameAngle.FirstOrDefault() ?? _all.First(p => p.Id != id);
            return other.TakenOn <= requested.TakenOn ? (other.Id, id) : (id, other.Id);
        }
        return ProgressPhotoService.SuggestComparison(_all) ?? (_all[0].Id, _all[^1].Id);
    }

    partial void OnFirstIndexChanged(int value)
    {
        if (!_choosing) _ = RunAsync(UpdateAsync, showBusy: false);
    }

    partial void OnSecondIndexChanged(int value)
    {
        if (!_choosing) _ = RunAsync(UpdateAsync, showBusy: false);
    }

    private async Task UpdateAsync()
    {
        Lines.Clear();
        HasComparison = false;
        if (FirstIndex < 0 || SecondIndex < 0 || FirstIndex == SecondIndex) return;
        var c = await photos.CompareAsync(_all[FirstIndex].Id, _all[SecondIndex].Id);
        (FirstImage, SecondImage) = await Task.Run(() => (MediaImage.Optional(c.Before.FilePath, 900), MediaImage.Optional(c.After.FilePath, 900)));
        FirstTitle = BodyText.PhotoTitle(c.Before);
        SecondTitle = BodyText.PhotoTitle(c.After);
        foreach (var line in BodyText.PhotoComparison(c, Unit)) Lines.Add(line);
        HasComparison = true;
    }
}
