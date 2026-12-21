using System.Collections.ObjectModel;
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

namespace GymTrack.Desktop.ViewModels;

/// <summary>Registro de peso numa lista (Evolução › Corpo e histórico de peso).</summary>
public sealed record WeightEntryItem(Guid Id, string Day, string Month, string Weight, string Details, string Change, bool IsSample)
{
    public bool HasChange => Change.Length > 0;

    public System.Windows.Input.ICommand? TapCommand { get; init; }

    /// <param name="previousKg">Peso do registro anterior, para mostrar a variação (nulo = sem variação).</param>
    public static WeightEntryItem From(BodyEntry e, decimal? previousKg, WeightUnit unit, System.Windows.Input.ICommand? tap)
    {
        var details = new List<string> { e.Time.ToString("HH:mm", Labels.Culture) };
        if (e.BodyFatPercent is { } fat) details.Add($"Gordura {Labels.Percent(fat)}");
        if (e.MuscleMassKg is { } muscle) details.Add($"Músculo {Labels.Weight(muscle, unit)}");
        if (e.Source != DataSource.Manual) details.Add(e.Origin ?? Labels.Source(e.Source));
        if (e.Notes is { } notes) details.Add(notes);
        return new WeightEntryItem(
            e.Id,
            e.Date.Day.ToString("00"),
            e.Date.ToString("MMM", Labels.Culture).TrimEnd('.').ToUpperInvariant(),
            e.WeightKg is { } kg ? Labels.Weight(kg, unit) : "—",
            string.Join(" · ", details),
            e.WeightKg is { } now && previousKg is { } before ? Labels.SignedWeight(now - before, unit) : "",
            e.IsSample) { TapCommand = tap };
    }
}

public sealed class WeightGroup(string title, IEnumerable<WeightEntryItem> items) : ObservableCollection<WeightEntryItem>(items)
{
    public string Title { get; } = title;
}

/// <summary>Registrar ou corrigir um peso, com gordura e composição corporal opcionais, observações, data e hora.</summary>
public sealed partial class WeightEntryViewModel(AppServices services, BodyMeasurementService body)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private Guid? _id;
    private bool _loaded;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate { get; } = DateTime.Today;

    [ObservableProperty] public partial string PageTitle { get; set; } = "Registrar peso";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanDelete))] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial bool IsSample { get; set; }

    /// <summary>Registro importado: não é editado aqui (veja <see cref="BodyText.ImportedEntryNotice"/>).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit))] public partial bool IsImported { get; set; }

    /// <summary>Sincronizado com a plataforma de saúde do celular: também não é excluído aqui (voltaria na próxima atualização).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanDelete))] public partial bool IsPlatform { get; set; }

    [ObservableProperty] public partial string ImportedNotice { get; set; } = "";
    public bool CanEdit => !IsImported;
    public bool CanDelete => IsEditing && !IsPlatform;
    [ObservableProperty] public partial string WeightLabel { get; set; } = "PESO";
    [ObservableProperty] public partial string WeightPlaceholder { get; set; } = "Ex.: 72,5";
    [ObservableProperty] public partial string WeightText { get; set; } = "";
    [ObservableProperty] public partial string BodyFatText { get; set; } = "";
    [ObservableProperty] public partial string LeanMassText { get; set; } = "";
    [ObservableProperty] public partial string FatMassText { get; set; } = "";
    [ObservableProperty] public partial string MuscleMassText { get; set; } = "";
    [ObservableProperty] public partial string MassUnitLabel { get; set; } = "KG";
    [ObservableProperty] public partial bool ShowComposition { get; set; }
    [ObservableProperty] public partial string NotesText { get; set; } = "";
    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial TimeSpan? Time { get; set; } = Now();

    private static TimeSpan Now() => new(DateTime.Now.Hour, DateTime.Now.Minute, 0);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _id = id == Guid.Empty ? null : id;
        IsEditing = _id is not null;
        PageTitle = IsEditing ? "Editar registro" : "Registrar peso";
    }

    protected override async Task LoadAsync()
    {
        WeightLabel = $"PESO ({UnitSymbol.ToUpperInvariant()})";
        MassUnitLabel = UnitSymbol;
        // Os campos digitados não são descartados quando a tela reaparece.
        if (_loaded) return;
        _loaded = true;
        if (_id is not { } id)
        {
            if (await body.GetLatestWeightAsync() is { WeightKg: { } last })
                WeightPlaceholder = $"Último: {NumberParser.FormatWeight(last, Unit)}";
            return;
        }
        var entry = await body.GetEntryAsync(id) ?? throw new NotFoundException("Registro de peso não encontrado.");
        WeightText = NumberParser.FormatWeight(entry.WeightKg, Unit);
        BodyFatText = NumberParser.Format(entry.BodyFatPercent);
        LeanMassText = NumberParser.FormatWeight(entry.LeanMassKg, Unit);
        FatMassText = NumberParser.FormatWeight(entry.FatMassKg, Unit);
        MuscleMassText = NumberParser.FormatWeight(entry.MuscleMassKg, Unit);
        ShowComposition = entry.LeanMassKg is not null || entry.FatMassKg is not null || entry.MuscleMassKg is not null;
        NotesText = entry.Notes ?? "";
        Date = entry.Date.ToDateTime(TimeOnly.MinValue);
        Time = entry.Time.ToTimeSpan();
        IsSample = entry.IsSample;
        IsImported = entry.Source != DataSource.Manual;
        IsPlatform = BodyMeasurementService.IsPlatform(entry.Source);
        ImportedNotice = IsImported ? BodyText.ImportedEntryNotice(entry.Source, entry.Origin) : "";
        if (IsImported) PageTitle = "Registro importado";
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        if (IsImported) return;
        var weight = NumberParser.WeightToKg(WeightText, Unit);
        if (weight is null && !string.IsNullOrWhiteSpace(WeightText))
            throw new ValidationException([$"Informe o peso em {UnitSymbol} (ex.: 72,5)."]);
        decimal? fat = null;
        if (!string.IsNullOrWhiteSpace(BodyFatText))
            fat = NumberParser.ParseDecimal(BodyFatText) ?? throw new ValidationException(["Informe a gordura corporal em % (ex.: 18,5)."]);
        // No computador a data pode ser apagada no campo (no celular o seletor sempre tem uma data).
        if (Date is not { } date) throw new ValidationException(["Informe a data da pesagem."]);
        if (Time is not { } time) throw new ValidationException(["Informe a hora da pesagem."]);
        decimal? Mass(string text, string name) => string.IsNullOrWhiteSpace(text)
            ? null
            : NumberParser.WeightToKg(text, Unit) ?? throw new ValidationException([$"Informe a {name} em {UnitSymbol} (ex.: 62,5)."]);
        var input = new BodyEntryInput(DateOnly.FromDateTime(date), TimeOnly.FromTimeSpan(time), weight, fat,
            NotesText, Mass(LeanMassText, "massa magra"), Mass(FatMassText, "massa de gordura"), Mass(MuscleMassText, "massa muscular"));
        await body.SaveEntryAsync(_id, input);
        Services.Haptics.Success();
        await Dialogs.ToastAsync(IsEditing ? "Registro salvo" : "Peso registrado");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private void ToggleComposition() => ShowComposition = !ShowComposition;

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (_id is not { } id || IsPlatform) return;
        if (!await Dialogs.ConfirmAsync("Excluir registro?", "O registro de peso será apagado deste perfil.", "Excluir")) return;
        await body.DeleteEntryAsync(id);
        await Dialogs.ToastAsync("Registro excluído");
        await Navigation.GoBackAsync();
    });
}

/// <summary>Todos os registros de peso do perfil, por mês, com a variação em relação ao registro anterior.</summary>
public sealed partial class WeightHistoryViewModel(AppServices services, BodyMeasurementService body) : BaseViewModel(services)
{
    public ObservableCollection<WeightGroup> Groups { get; } = [];

    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool HasEntries { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    protected override async Task LoadAsync()
    {
        var entries = await body.ListEntriesAsync();
        var unit = Unit;
        var items = new WeightEntryItem[entries.Count];
        decimal? previous = null;
        for (var i = entries.Count - 1; i >= 0; i--) // do mais antigo para o mais recente
        {
            items[i] = WeightEntryItem.From(entries[i], previous, unit, OpenCommand);
            if (entries[i].WeightKg is { } kg) previous = kg;
        }

        Groups.Clear();
        foreach (var month in entries.Select((e, i) => (e.Date, Item: items[i])).GroupBy(x => (x.Date.Year, x.Date.Month)))
            Groups.Add(new WeightGroup(Labels.MonthYear(new DateOnly(month.Key.Year, month.Key.Month, 1)), month.Select(x => x.Item)));
        HasEntries = entries.Count > 0;
        IsEmpty = !HasEntries;
        Summary = HasEntries
            ? $"{Labels.Count(entries.Count, "registro", "registros")} · clique em um registro para corrigir ou excluir."
            : "Peso e gordura corporal do perfil em uso";
    }

    [RelayCommand]
    private Task Add() => Navigation.GoToAsync(nameof(WeightEntryPage));

    [RelayCommand]
    private Task Open(WeightEntryItem item) => Navigation.GoToAsync(nameof(WeightEntryPage), Params(("id", item.Id)));
}
