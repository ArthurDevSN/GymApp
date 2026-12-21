using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.Views;

namespace GymTrack.Desktop.ViewModels;

// ---------- Itens das listas ----------

/// <summary>Atividade física numa lista (Evolução › Atividade, tela do dia).</summary>
public sealed record ActivitySessionRow(Guid Id, string Title, string Details, string Meta, string Icon, string? Warning)
{
    public bool HasWarning => Warning is not null;

    public static ActivitySessionRow From(ActivitySessionItem s) => new(
        s.Id,
        ActivityText.Title(s),
        ActivityText.SessionDetails(s),
        $"{Labels.Date(s.Date)} {Labels.Time(s.StartedAt)} · {ActivityText.SourceLabel(s.Source, s.Origin)}{(s.IsSample ? " · exemplo" : "")}",
        ActivityIcons.Of(s.Kind),
        s.OverlappingWorkout is { } workout ? ActivityText.Overlap(workout) : null);
}

/// <summary>Um dia de atividade: passos em destaque e as demais métricas com a fonte usada.</summary>
public sealed record ActivityDayRow(DateOnly Date, string Day, string Month, string Main, string Details, string Source)
{
    public bool HasDetails => Details.Length > 0;

    public static ActivityDayRow From(ActivityDay day)
    {
        var steps = day.Get(DailyMetric.Steps);
        var others = day.Values.Where(v => v.Metric != DailyMetric.Steps).Select(v => ActivityText.Value(v.Metric, v.Value)).ToList();
        var sources = day.Values.Select(v => ActivityText.SourceLabel(v.Source, v.Origin)).Distinct().ToList();
        return new ActivityDayRow(
            day.Date,
            day.Date.Day.ToString("00", CultureInfo.InvariantCulture),
            day.Date.ToString("MMM", Labels.Culture).TrimEnd('.').ToUpperInvariant(),
            steps is null ? "Sem passos" : ActivityText.Steps(steps.Value),
            string.Join(" · ", others),
            string.Join(" · ", sources) + (day.IsSample ? " · exemplo" : ""));
    }
}

/// <summary>Valor de uma fonte num dia ("vale" marca o usado).</summary>
public sealed record ActivitySourceRow(string Metric, string Value, string Source, bool IsUsed);

/// <summary>Linha do registro de importações.</summary>
public sealed record ImportLogRow(string Title, string Details, string? Message, bool IsFailure)
{
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public string Icon => IsFailure ? Icons.Alert : Icons.CheckCircle;

    public static ImportLogRow From(ImportLogItem item) =>
        new(ActivityText.LogTitle(item), ActivityText.LogDetails(item), item.Message, item.Status != ImportStatus.Succeeded);
}

/// <summary>Ícone de cada tipo de atividade física (glifos do subconjunto da fonte de ícones).</summary>
public static class ActivityIcons
{
    public static string Of(ActivityKind kind) => kind switch
    {
        ActivityKind.Walking or ActivityKind.Hiking => Icons.Walk,
        ActivityKind.Running => Icons.Run,
        ActivityKind.StrengthTraining => Icons.WeightLifter,
        ActivityKind.Swimming => Icons.Water,
        ActivityKind.Hiit => Icons.Lightning,
        ActivityKind.Yoga or ActivityKind.Pilates or ActivityKind.Stretching or ActivityKind.Dancing => Icons.Human,
        _ => Icons.Heart
    };
}

// ---------- Tela do dia ----------

/// <summary>
/// Um dia de atividade: os valores digitados (editáveis) e os das outras fontes, com a indicação de qual vale.
/// Digitar um valor não altera os importados; deixar o campo vazio volta a valer o das outras fontes.
/// </summary>
public sealed partial class ActivityDayViewModel(AppServices services, ActivityService activity)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private bool _loaded;
    private bool _loadingDay;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate { get; } = DateTime.Today;

    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string DayTitle { get; set; } = "";
    [ObservableProperty] public partial string StepsText { get; set; } = "";
    [ObservableProperty] public partial string DistanceText { get; set; } = "";
    [ObservableProperty] public partial string EnergyText { get; set; } = "";
    [ObservableProperty] public partial string RestingHeartRateText { get; set; } = "";
    [ObservableProperty] public partial string AverageHeartRateText { get; set; } = "";
    [ObservableProperty] public partial string StepsPlaceholder { get; set; } = "Ex.: 8500";
    [ObservableProperty] public partial string DistancePlaceholder { get; set; } = "Ex.: 6,2";
    [ObservableProperty] public partial string EnergyPlaceholder { get; set; } = "Ex.: 350";
    [ObservableProperty] public partial string RestingHeartRatePlaceholder { get; set; } = "Ex.: 62";
    [ObservableProperty] public partial string AverageHeartRatePlaceholder { get; set; } = "Ex.: 78";
    [ObservableProperty] public partial bool HasSources { get; set; }
    [ObservableProperty] public partial bool HasSessions { get; set; }
    [ObservableProperty] public partial bool HasSampleValues { get; set; }

    public ObservableCollection<ActivitySourceRow> Sources { get; } = [];
    public ObservableCollection<ActivitySessionRow> Sessions { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("date", out var raw) && DateOnly.TryParseExact(raw?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            Date = date.ToDateTime(TimeOnly.MinValue);
    }

    protected override async Task LoadAsync()
    {
        // Os campos digitados não são descartados quando a tela reaparece; as listas são atualizadas.
        var keepFields = _loaded;
        _loaded = true;
        if (Date is { } date) await LoadDayAsync(DateOnly.FromDateTime(date), keepFields);
    }

    private async Task LoadDayAsync(DateOnly date, bool keepFields)
    {
        var day = await activity.GetDayAsync(date);
        DayTitle = Labels.DateLong(day.Date);
        if (!keepFields)
        {
            StepsText = Format(day.Manual(DailyMetric.Steps));
            DistanceText = day.Manual(DailyMetric.Distance) is { } meters ? NumberParser.Format(meters / 1000m) : "";
            EnergyText = Format(day.Manual(DailyMetric.ActiveEnergy));
            RestingHeartRateText = Format(day.Manual(DailyMetric.RestingHeartRate));
            AverageHeartRateText = Format(day.Manual(DailyMetric.AverageHeartRate));
        }

        // Sem valor digitado, o campo mostra o valor que está valendo (de outra fonte).
        string Imported(DailyMetric metric, string example) =>
            day.Values.FirstOrDefault(v => v.Metric == metric && v.Source != DataSource.Manual && v.IsUsed) is { } used
                ? $"Importado: {ImportedValue(used)}"
                : example;
        StepsPlaceholder = Imported(DailyMetric.Steps, "Ex.: 8500");
        DistancePlaceholder = Imported(DailyMetric.Distance, "Ex.: 6,2");
        EnergyPlaceholder = Imported(DailyMetric.ActiveEnergy, "Ex.: 350");
        RestingHeartRatePlaceholder = Imported(DailyMetric.RestingHeartRate, "Ex.: 62");
        AverageHeartRatePlaceholder = Imported(DailyMetric.AverageHeartRate, "Ex.: 78");

        Sources.Clear();
        foreach (var v in day.Values.Where(v => v.Source != DataSource.Manual))
            Sources.Add(new ActivitySourceRow(ActivityText.MetricName(v.Metric), ActivityText.Value(v.Metric, v.Value),
                ActivityText.SourceLabel(v.Source, v.Origin) + (v.IsSample ? " · exemplo" : ""), v.IsUsed));
        HasSources = Sources.Count > 0;
        HasSampleValues = day.Values.Any(v => v.Source == DataSource.Manual && v.IsSample);

        Sessions.Clear();
        foreach (var s in day.Sessions) Sessions.Add(ActivitySessionRow.From(s));
        HasSessions = Sessions.Count > 0;
    }

    private static string Format(decimal? value) => value is { } v ? NumberParser.Format(v) : "";

    private static string ImportedValue(ActivitySourceValue v) => v.Metric switch
    {
        DailyMetric.Distance => NumberParser.Format(Math.Round(v.Value / 1000m, 2)),
        _ => NumberParser.Format(v.Value)
    };

    partial void OnDateChanged(DateTime? value)
    {
        // Outro dia escolhido: mostra os valores dele. No computador a data pode ser apagada no campo; sem data, nada muda.
        if (!_loaded || _loadingDay || value is not { } date) return;
        _loadingDay = true;
        _ = RunAsync(async () =>
        {
            try
            {
                await LoadDayAsync(DateOnly.FromDateTime(date), keepFields: false);
            }
            finally
            {
                _loadingDay = false;
            }
        });
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        if (Date is not { } date) throw new ValidationException(["Informe a data do dia."]);
        var errors = new List<string>();
        int? Int(string text, string name)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = NumberParser.ParseInt(text);
            if (value is null) errors.Add($"{name}: digite só números inteiros.");
            return value;
        }
        decimal? Dec(string text, string name)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = NumberParser.ParseDecimal(text);
            if (value is null) errors.Add($"{name}: digite só números (ex.: 6,2).");
            return value;
        }
        var input = new ActivityDayInput(
            DateOnly.FromDateTime(date),
            Int(StepsText, "Passos"),
            Dec(DistanceText, "Distância"),
            Int(EnergyText, "Energia ativa"),
            Int(RestingHeartRateText, "FC de repouso"),
            Int(AverageHeartRateText, "FC média"));
        if (errors.Count > 0) throw new ValidationException(errors);
        await activity.SaveDayAsync(input);
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Atividade do dia salva");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task NewSession()
    {
        var day = DateOnly.FromDateTime(Date ?? DateTime.Today);
        return Navigation.GoToAsync(nameof(ActivitySessionPage), Params(("date", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
    }

    [RelayCommand]
    private Task OpenSession(ActivitySessionRow row) => Navigation.GoToAsync(nameof(ActivitySessionPage), Params(("id", row.Id)));
}

// ---------- Atividade física ----------

/// <summary>
/// Registrar ou corrigir uma atividade física digitada. As importadas aparecem só para consulta: elas acompanham a
/// plataforma de origem e são corrigidas ou apagadas por lá.
/// </summary>
public sealed partial class ActivitySessionViewModel(AppServices services, ActivityService activity)
    : BaseViewModel(services), IQueryAttributable, ISaveable
{
    private Guid? _id;
    private bool _loaded;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate { get; } = DateTime.Today;
    public IReadOnlyList<string> KindNames { get; } = ActivityText.KindChoices.Select(ActivityText.KindName).ToList();

    [ObservableProperty] public partial string PageTitle { get; set; } = "Nova atividade";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanDelete))] public partial bool IsEditing { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanDelete))] public partial bool IsReadOnly { get; set; }
    public bool CanEdit => !IsReadOnly;
    public bool CanDelete => IsEditing && !IsReadOnly;
    [ObservableProperty] public partial bool IsSample { get; set; }
    [ObservableProperty] public partial int KindIndex { get; set; }
    [ObservableProperty] public partial DateTime? Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial TimeSpan? Time { get; set; } = new(DateTime.Now.Hour, DateTime.Now.Minute, 0);
    [ObservableProperty] public partial string DurationText { get; set; } = "";
    [ObservableProperty] public partial string TitleText { get; set; } = "";
    [ObservableProperty] public partial string DistanceText { get; set; } = "";
    [ObservableProperty] public partial string EnergyText { get; set; } = "";
    [ObservableProperty] public partial string StepsText { get; set; } = "";
    [ObservableProperty] public partial string HeartRateText { get; set; } = "";
    [ObservableProperty] public partial string NotesText { get; set; } = "";

    // Atividade importada (só consulta)
    [ObservableProperty] public partial string ReadOnlyTitle { get; set; } = "";
    [ObservableProperty] public partial string ReadOnlyDetails { get; set; } = "";
    [ObservableProperty] public partial string ReadOnlyWhen { get; set; } = "";
    [ObservableProperty] public partial string ReadOnlyNotice { get; set; } = "";
    [ObservableProperty] public partial string ReadOnlyNotes { get; set; } = "";
    [ObservableProperty] public partial bool HasReadOnlyNotes { get; set; }
    [ObservableProperty] public partial string OverlapWarning { get; set; } = "";
    [ObservableProperty] public partial bool HasOverlap { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var id = GetGuid(query, "id");
        _id = id == Guid.Empty ? null : id;
        IsEditing = _id is not null;
        PageTitle = IsEditing ? "Atividade física" : "Nova atividade";
        if (query.TryGetValue("date", out var raw) && DateOnly.TryParseExact(raw?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            Date = date.ToDateTime(TimeOnly.MinValue);
    }

    protected override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        if (_id is not { } id) return;
        var s = await activity.GetSessionAsync(id) ?? throw new NotFoundException("Atividade não encontrada.");
        IsSample = s.IsSample;
        HasOverlap = s.OverlappingWorkout is not null;
        OverlapWarning = s.OverlappingWorkout is { } workout ? ActivityText.Overlap(workout) : "";
        if (!s.IsEditable)
        {
            IsReadOnly = true;
            ReadOnlyTitle = ActivityText.Title(s);
            ReadOnlyDetails = ActivityText.SessionDetails(s);
            ReadOnlyWhen = $"{Labels.DateLong(s.Date)} · {Labels.Time(s.StartedAt)} às {Labels.Time(s.EndedAt)}";
            ReadOnlyNotice = $"Importada ({ActivityText.SourceLabel(s.Source, s.Origin)}). Ela acompanha o que está lá: para corrigi-la ou " +
                             "apagá-la, use o app de origem; a próxima atualização no celular traz a mudança.";
            ReadOnlyNotes = s.Notes ?? "";
            HasReadOnlyNotes = !string.IsNullOrWhiteSpace(s.Notes);
            return;
        }
        var index = ActivityText.KindChoices.ToList().IndexOf(s.Kind);
        KindIndex = index < 0 ? ActivityText.KindChoices.Count - 1 : index;
        var local = s.StartedAt.ToLocalTime();
        Date = s.Date.ToDateTime(TimeOnly.MinValue);
        Time = new TimeSpan(local.Hour, local.Minute, 0);
        DurationText = ((int)Math.Round(s.Duration.TotalMinutes)).ToString(CultureInfo.InvariantCulture);
        TitleText = s.Title ?? "";
        DistanceText = s.DistanceMeters is { } m ? NumberParser.Format(Math.Round(m / 1000m, 2)) : "";
        EnergyText = s.ActiveEnergyKcal is { } kcal ? NumberParser.Format(kcal) : "";
        StepsText = s.Steps?.ToString(CultureInfo.InvariantCulture) ?? "";
        HeartRateText = s.AverageHeartRate?.ToString(CultureInfo.InvariantCulture) ?? "";
        NotesText = s.Notes ?? "";
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        if (IsReadOnly) return;
        // No computador a data e a hora podem ser apagadas no campo (no celular os seletores sempre têm um valor).
        if (Date is not { } date) throw new ValidationException(["Informe a data da atividade."]);
        if (Time is not { } time) throw new ValidationException(["Informe a hora de início."]);
        var errors = new List<string>();
        int? Int(string text, string name)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = NumberParser.ParseInt(text);
            if (value is null) errors.Add($"{name}: digite só números inteiros.");
            return value;
        }
        decimal? Dec(string text, string name)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = NumberParser.ParseDecimal(text);
            if (value is null) errors.Add($"{name}: digite só números (ex.: 5,2).");
            return value;
        }
        var duration = Int(DurationText, "Duração");
        if (duration is null && string.IsNullOrWhiteSpace(DurationText)) errors.Add("Informe a duração em minutos.");
        var kind = KindIndex >= 0 && KindIndex < ActivityText.KindChoices.Count ? ActivityText.KindChoices[KindIndex] : ActivityKind.Other;
        var input = new ActivitySessionInput(
            kind,
            DateOnly.FromDateTime(date),
            TimeOnly.FromTimeSpan(time),
            duration ?? 0,
            TitleText,
            Dec(DistanceText, "Distância"),
            Int(EnergyText, "Energia ativa"),
            Int(StepsText, "Passos"),
            Int(HeartRateText, "FC média"),
            NotesText);
        if (errors.Count > 0) throw new ValidationException(errors);
        await activity.SaveSessionAsync(_id, input);
        Services.Haptics.Success();
        await Dialogs.ToastAsync(IsEditing ? "Atividade salva" : "Atividade registrada");
        await Navigation.GoBackAsync();
    });

    [RelayCommand]
    private Task Delete() => RunAsync(async () =>
    {
        if (_id is not { } id || IsReadOnly) return;
        if (!await Dialogs.ConfirmAsync("Excluir atividade?", "A atividade física será apagada deste perfil.", "Excluir")) return;
        await activity.DeleteSessionAsync(id);
        await Dialogs.ToastAsync("Atividade excluída");
        await Navigation.GoBackAsync();
    });
}

// ---------- Integrações ----------

/// <summary>
/// Integrações no computador: o que veio da plataforma de saúde do celular (chega pelo backup), arquivos CSV e o registro
/// de importações. O computador não lê plataformas de saúde (o provedor dele é <see cref="UnavailableHealthDataProvider"/>):
/// ligar, atualizar, importar o histórico, permissões e desligar ficam na mesma tela do celular.
/// </summary>
public sealed partial class HealthIntegrationViewModel(
    AppServices services,
    HealthSyncService health,
    ActivityImportService imports,
    CsvExportService csv,
    FileDialogService files,
    BackupFlow backups) : BaseViewModel(services)
{
    private HealthIntegrationStatus? _status;

    public string PolicyExplanation => ActivityText.PolicyExplanation;
    public string FileFormatHelp => ActivityText.FileFormatHelp;

    [ObservableProperty] public partial string ProviderName { get; set; } = "";
    [ObservableProperty] public partial string PlatformText { get; set; } = "";
    [ObservableProperty] public partial string PhoneLinkText { get; set; } = "";
    [ObservableProperty] public partial bool HasPhoneLink { get; set; }
    [ObservableProperty] public partial string ImportedText { get; set; } = "";
    [ObservableProperty] public partial bool HasImported { get; set; }
    [ObservableProperty] public partial string DeleteImportedText { get; set; } = "";
    [ObservableProperty] public partial string FileDaysText { get; set; } = "";
    [ObservableProperty] public partial bool HasFileDays { get; set; }
    [ObservableProperty] public partial bool HasLogs { get; set; }

    public ObservableCollection<ImportLogRow> Logs { get; } = [];

    protected override async Task LoadAsync()
    {
        var s = await health.GetStatusAsync();
        _status = s;
        ProviderName = s.ProviderName;
        PlatformText = ActivityText.LinkStateText(s);
        // A ligação do perfil veio no backup do celular: mostra até quando os dados de lá chegaram.
        HasPhoneLink = s.ConnectedAt is not null;
        PhoneLinkText = s.ConnectedAt is null ? ""
            : $"Este perfil está ligado ao {s.ProviderName} no celular" +
              (s.LastSyncAt is { } last ? $" (última atualização lá: {Labels.Date(DateOnly.FromDateTime(last.ToLocalTime()))} {Labels.Time(last)})" : "") +
              ". Para trazer os dados mais novos, faça um backup no celular e restaure-o aqui.";
        ImportedText = $"Do {s.ProviderName}: {ActivityText.ImportedCounts(s.Imported)}";
        HasImported = s.Imported.PlatformDays + s.Imported.PlatformSessions + s.Imported.PlatformBodyRecords > 0;
        DeleteImportedText = $"Apagar os dados do {s.ProviderName}";
        FileDaysText = $"De arquivos: {Labels.Count(s.Imported.FileDays, "dia de atividade", "dias de atividade")}.";
        HasFileDays = s.Imported.FileDays > 0;

        Logs.Clear();
        foreach (var log in s.RecentImports) Logs.Add(ImportLogRow.From(log));
        HasLogs = Logs.Count > 0;
    }

    [RelayCommand]
    private Task DeleteImported() => RunAsync(async () =>
    {
        if (_status is not { } s) return;
        if (!await Dialogs.ConfirmAsync("Apagar os dados importados?",
                $"Sai do GymTrack deste computador tudo o que veio do {s.ProviderName} para este perfil ({ActivityText.ImportedCounts(s.Imported)}). " +
                "Os valores digitados continuam, e nada muda no celular.", "Apagar"))
            return;
        var removed = await health.DeleteImportedAsync();
        await Dialogs.ToastAsync(Labels.Count(removed, "registro apagado", "registros apagados"));
        await LoadAsync();
    });

    [RelayCommand]
    private Task ImportCsv() => RunAsync(async () =>
    {
        var result = await files.ReadPickedAsync("Selecione o arquivo CSV de atividade", "Planilha CSV", [".csv", ".txt"],
            (stream, name) => imports.ImportCsvAsync(stream, name));
        if (result is null) return;
        await Dialogs.AlertAsync("Importação de arquivo", ActivityText.ResultSummary(result));
        await LoadAsync();
    });

    [RelayCommand]
    private Task ExportCsv() => RunAsync(async () =>
    {
        if (await backups.SaveCsvAsync("gymtrack-atividade", "Exportar atividade (CSV)", () => csv.BuildActivityCsvAsync()))
            await Dialogs.ToastAsync("Atividade exportada em CSV", longDuration: true);
    });

    [RelayCommand]
    private Task DeleteFileData() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Apagar os dados de arquivos?",
                "Saem do perfil os valores diários que vieram de arquivos CSV. Os digitados e os da plataforma de saúde continuam.", "Apagar"))
            return;
        var removed = await imports.DeleteFileImportsAsync();
        await Dialogs.ToastAsync(Labels.Count(removed, "valor apagado", "valores apagados"));
        await LoadAsync();
    });
}
