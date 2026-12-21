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
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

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
    public static ActivityDayRow From(ActivityDay day)
    {
        var steps = day.Get(DailyMetric.Steps);
        var others = day.Values.Where(v => v.Metric != DailyMetric.Steps).Select(v => ActivityText.Value(v.Metric, v.Value)).ToList();
        var sources = day.Values.Select(v => ActivityText.SourceLabel(v.Source, v.Origin)).Distinct().ToList();
        return new ActivityDayRow(
            day.Date,
            day.Date.Day.ToString(CultureInfo.InvariantCulture),
            Labels.Capitalize(day.Date.ToString("MMM", Labels.Culture).TrimEnd('.')),
            steps is null ? "Sem passos" : ActivityText.Steps(steps.Value),
            string.Join(" · ", others),
            string.Join(" · ", sources) + (day.IsSample ? " · exemplo" : ""));
    }
}

/// <summary>Valor de uma fonte num dia ("vale" marca o usado).</summary>
public sealed record ActivitySourceRow(string Metric, string Value, string Source, bool IsUsed);

/// <summary>Categoria de dados da plataforma de saúde, com a escolha de quem usa o app.</summary>
public sealed partial class HealthCategoryOption(HealthDataCategory category, bool isChecked, string status) : ObservableObject
{
    public HealthDataCategory Category { get; } = category;
    public string Name { get; } = ActivityText.CategoryName(category);
    [ObservableProperty] public partial bool IsChecked { get; set; } = isChecked;
    [ObservableProperty] public partial string Status { get; set; } = status;
    public bool HasStatus => !string.IsNullOrEmpty(Status);
}

/// <summary>Linha do registro de importações.</summary>
public sealed record ImportLogRow(string Title, string Details, string? Message, bool IsFailure)
{
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public string Icon => IsFailure ? Icons.Alert : Icons.CheckCircle;

    public static ImportLogRow From(ImportLogItem item) =>
        new(ActivityText.LogTitle(item), ActivityText.LogDetails(item), item.Message, item.Status != ImportStatus.Succeeded);
}

public sealed record PrivacySection(string Heading, string Body);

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

/// <summary>Os dados de atividade mudaram (sincronização em segundo plano): telas abertas recarregam.</summary>
public sealed record ActivityDataChangedMessage;

// ---------- Tela do dia ----------

/// <summary>
/// Um dia de atividade: os valores digitados (editáveis) e os das outras fontes, com a indicação de qual vale.
/// Digitar um valor não altera os importados; deixar o campo vazio volta a valer o das outras fontes.
/// </summary>
public sealed partial class ActivityDayViewModel(AppServices services, ActivityService activity)
    : BaseViewModel(services), IQueryAttributable
{
    private bool _loaded;
    private bool _loadingDay;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate => DateTime.Today;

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
        await LoadDayAsync(keepFields);
    }

    private DateOnly SelectedDay => DateOnly.FromDateTime(Date ?? DateTime.Today);

    private async Task LoadDayAsync(bool keepFields)
    {
        var day = await activity.GetDayAsync(SelectedDay);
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
        // Outro dia escolhido: mostra os valores dele.
        if (!_loaded || _loadingDay) return;
        _loadingDay = true;
        _ = RunAsync(async () =>
        {
            try
            {
                await LoadDayAsync(keepFields: false);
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
            SelectedDay,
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
    private Task NewSession() =>
        Navigation.GoToAsync(nameof(ActivitySessionPage), Params(("date", SelectedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));

    [RelayCommand]
    private Task OpenSession(ActivitySessionRow row) => Navigation.GoToAsync(nameof(ActivitySessionPage), Params(("id", row.Id)));
}

// ---------- Atividade física ----------

/// <summary>
/// Registrar ou corrigir uma atividade física digitada. As importadas aparecem só para consulta: elas acompanham a
/// plataforma de origem e são corrigidas ou apagadas por lá.
/// </summary>
public sealed partial class ActivitySessionViewModel(AppServices services, ActivityService activity)
    : BaseViewModel(services), IQueryAttributable
{
    private Guid? _id;
    private bool _loaded;

    public DateTime MinDate { get; } = new(1900, 1, 1);
    public DateTime MaxDate => DateTime.Today;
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
                             "apagá-la, use o app de origem; a próxima atualização traz a mudança.";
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
            DateOnly.FromDateTime(Date ?? DateTime.Today),
            TimeOnly.FromTimeSpan(Time ?? TimeSpan.Zero),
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
/// Integrações de saúde e importação: ligação do perfil com a plataforma do aparelho (permissões pedidas só aqui,
/// quando a pessoa liga ou importa o histórico), atualização, histórico, desligar e apagar o que foi importado,
/// arquivos CSV e o registro de importações.
/// </summary>
public sealed partial class HealthIntegrationViewModel(
    AppServices services,
    HealthSyncService health,
    ActivityImportService imports,
    CsvExportService csv,
    BackupFlow backups,
    HealthFlow healthFlow) : BaseViewModel(services)
{
    private HealthIntegrationStatus? _status;

    public IHealthDataProvider Provider => health.Provider;
    public string PolicyExplanation => ActivityText.PolicyExplanation;
    public string FileFormatHelp => ActivityText.FileFormatHelp;
    public string PrivacyTitle => HealthPrivacyText.Title;

    [ObservableProperty] public partial string ProviderName { get; set; } = "";
    [ObservableProperty] public partial string StateTitle { get; set; } = "";
    [ObservableProperty] public partial string StateText { get; set; } = "";
    [ObservableProperty] public partial bool IsUnavailable { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial bool CanConnect { get; set; }
    [ObservableProperty] public partial bool ShowCategories { get; set; }
    [ObservableProperty] public partial string ApplyText { get; set; } = "Ligar";
    [ObservableProperty] public partial string LastSyncText { get; set; } = "";
    [ObservableProperty] public partial bool HasRevoked { get; set; }
    [ObservableProperty] public partial string RevokedText { get; set; } = "";
    [ObservableProperty] public partial string HistoryText { get; set; } = "";
    [ObservableProperty] public partial bool CanImportHistory { get; set; }
    [ObservableProperty] public partial bool IsImporting { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial double ProgressValue { get; set; }
    [ObservableProperty] public partial bool CanManagePermissions { get; set; }
    [ObservableProperty] public partial string ImportedText { get; set; } = "";
    [ObservableProperty] public partial bool HasImported { get; set; }
    [ObservableProperty] public partial string FileDaysText { get; set; } = "";
    [ObservableProperty] public partial bool HasFileDays { get; set; }
    [ObservableProperty] public partial bool HasLogs { get; set; }
    [ObservableProperty] public partial IReadOnlyList<PrivacySection> PrivacySections { get; set; } = [];

    public ObservableCollection<HealthCategoryOption> Categories { get; } = [];
    public ObservableCollection<ImportLogRow> Logs { get; } = [];

    // Voltar de "Gerenciar permissões" mostra a situação nova.
    protected override async Task LoadAsync()
    {
        var s = await health.GetStatusAsync();
        _status = s;
        ProviderName = s.ProviderName;
        StateTitle = ActivityText.LinkStateTitle(s.State);
        StateText = ActivityText.LinkStateText(s);
        IsUnavailable = s.State == HealthLinkState.Unavailable;
        IsConnected = s.State == HealthLinkState.Connected;
        CanConnect = s.State is HealthLinkState.NotConnected or HealthLinkState.ConnectedElsewhere;
        ShowCategories = IsConnected || CanConnect;
        ApplyText = IsConnected ? "Salvar categorias" : $"Ligar o {s.ProviderName}";
        LastSyncText = IsConnected ? ActivityText.LastSync(s) : "";
        HasRevoked = IsConnected && s.RevokedCategories != HealthDataCategory.None;
        RevokedText = HasRevoked
            ? $"Sem permissão no {s.ProviderName} para {ActivityText.CategoryList(s.RevokedCategories)}. Os dados já importados continuam " +
              "no GymTrack; para voltar a importar, permita de novo em “Gerenciar permissões”."
            : "";
        HistoryText = IsConnected ? ActivityText.HistoryText(s) : "";
        CanImportHistory = IsConnected && s.SupportsHistoryAccess;
        CanManagePermissions = s.State != HealthLinkState.Unavailable;

        // A escolha de categorias é mantida ao recarregar (ex.: voltar das permissões do sistema).
        var previous = Categories.ToDictionary(c => c.Category, c => c.IsChecked);
        Categories.Clear();
        foreach (var category in ActivityText.CategoryOrder.Where(c => (s.SupportedCategories & c) != 0))
        {
            var isChecked = previous.TryGetValue(category, out var kept) ? kept
                : IsConnected ? (s.EnabledCategories & category) != 0
                : true;
            var granted = (s.GrantedCategories & category) != 0;
            var status = IsConnected && (s.EnabledCategories & category) != 0 && !granted ? "Sem permissão no sistema"
                : granted ? "Permitido no sistema" : "";
            Categories.Add(new HealthCategoryOption(category, isChecked, status));
        }

        ImportedText = $"Do {s.ProviderName}: {ActivityText.ImportedCounts(s.Imported)}";
        HasImported = s.Imported.PlatformDays + s.Imported.PlatformSessions + s.Imported.PlatformBodyRecords > 0;
        FileDaysText = $"De arquivos: {Labels.Count(s.Imported.FileDays, "dia de atividade", "dias de atividade")}.";
        HasFileDays = s.Imported.FileDays > 0;

        Logs.Clear();
        foreach (var log in s.RecentImports) Logs.Add(ImportLogRow.From(log));
        HasLogs = Logs.Count > 0;
        PrivacySections = HealthPrivacyText.Sections(s.ProviderName).Select(p => new PrivacySection(p.Heading, p.Body)).ToList();
    }

    private HealthDataCategory CheckedCategories =>
        Categories.Where(c => c.IsChecked).Aggregate(HealthDataCategory.None, (all, c) => all | c.Category);

    /// <summary>Liga (ou troca as categorias): o sistema pede as permissões; depois, a primeira leitura.</summary>
    [RelayCommand]
    private Task Apply() => RunAsync(async () =>
    {
        var categories = CheckedCategories;
        if (categories == HealthDataCategory.None) throw new ValidationException(["Escolha ao menos uma categoria de dados."]);
        await Provider.RequestAccessAsync(categories, history: false);
        var enabled = await health.ConnectAsync(categories);
        var missing = categories & ~enabled;
        var result = await health.RefreshAsync(force: true);
        healthFlow.NotifyChanged();
        var text = result is null ? "Integração ligada." : ActivityText.ResultSummary(result);
        if (missing != HealthDataCategory.None)
            text += $"\n\nSem permissão para {ActivityText.CategoryList(missing)}: essas categorias ficaram de fora.";
        await Dialogs.AlertAsync(IsConnected ? "Categorias salvas" : $"{ProviderName} ligado", text);
        await LoadAsync();
    });

    [RelayCommand]
    private Task RefreshNow() => RunAsync(async () =>
    {
        var result = await health.RefreshAsync(force: true);
        if (result is null)
        {
            await Dialogs.AlertAsync("Nada a atualizar", $"Ligue a integração com o {ProviderName} neste aparelho para atualizar.");
            return;
        }
        healthFlow.NotifyChanged();
        if (result.Status == ImportStatus.Succeeded && result.Issues.Count == 0)
            await Dialogs.ToastAsync($"Atualizado: {ActivityText.Changes(result.Added, result.Updated, result.Removed, result.Skipped)}");
        else
            await Dialogs.AlertAsync("Atualização", ActivityText.ResultSummary(result));
        await LoadAsync();
    });

    [RelayCommand]
    private Task ImportHistory() => RunAsync(async () =>
    {
        if (_status is not { State: HealthLinkState.Connected } s) return;
        var periods = ActivityText.HistoryPeriods;
        var labels = periods.Select(p => p.Label).ToArray();
        var index = Array.IndexOf(labels, await Dialogs.ChooseAsync("Importar o histórico de qual período?", labels) ?? "");
        if (index < 0) return;
        if (!s.HasHistoryAccess)
        {
            await Provider.RequestAccessAsync(HealthDataCategory.None, history: true);
            if (!await Provider.HasHistoryAccessAsync())
            {
                await Dialogs.AlertAsync("Sem acesso ao histórico",
                    $"Sem a permissão de histórico, o {ProviderName} só entrega os dados a partir de 30 dias antes da primeira permissão. " +
                    "Você pode permitir depois em “Gerenciar permissões”.");
                await LoadAsync();
                return;
            }
        }
        var from = DateOnly.FromDateTime(DateTime.Today).AddYears(-periods[index].Years);
        IsImporting = true;
        ProgressValue = 0;
        ProgressText = "Começando…";
        try
        {
            var progress = new Progress<HealthImportProgress>(p =>
            {
                ProgressValue = p.Total == 0 ? 1 : (double)p.Done / p.Total;
                ProgressText = ActivityText.HistoryProgress(p);
            });
            var result = await health.ImportHistoryAsync(from, progress);
            healthFlow.NotifyChanged();
            await Dialogs.AlertAsync("Histórico", ActivityText.ResultSummary(result));
        }
        finally
        {
            IsImporting = false;
        }
        await LoadAsync();
    });

    [RelayCommand]
    private Task ManagePermissions() => RunAsync(async () =>
    {
        if (!await Provider.OpenPermissionSettingsAsync())
            await Dialogs.AlertAsync("Permissões", $"Não foi possível abrir as permissões do {ProviderName} neste aparelho.");
    });

    [RelayCommand]
    private Task Disconnect() => RunAsync(async () =>
    {
        const string keep = "Desligar e manter os dados importados";
        const string delete = "Desligar e apagar os dados importados";
        var choice = await Dialogs.ChooseAsync($"Desligar o {ProviderName}?", [keep, delete]);
        if (choice is not (keep or delete)) return;
        if (choice == delete && !await Dialogs.ConfirmAsync("Apagar os dados importados?",
                $"Tudo o que veio do {ProviderName} para este perfil sai do GymTrack ({ActivityText.ImportedCounts(_status!.Imported)}). " +
                "Os valores digitados aqui continuam. Os dados no aparelho de origem não são alterados.", "Desligar e apagar"))
            return;
        var removed = await health.DisconnectAsync(choice == delete);
        healthFlow.NotifyChanged();
        await Dialogs.AlertAsync("Integração desligada",
            (removed > 0 ? $"{Labels.Count(removed, "registro apagado", "registros apagados")}. " : "") +
            $"As permissões continuam no sistema até você retirá-las nas configurações do {ProviderName}.");
        Categories.Clear();
        await LoadAsync();
    });

    [RelayCommand]
    private Task DeleteImported() => RunAsync(async () =>
    {
        if (_status is not { } s) return;
        if (!await Dialogs.ConfirmAsync("Apagar os dados importados?",
                $"Sai do GymTrack tudo o que veio do {s.ProviderName} para este perfil ({ActivityText.ImportedCounts(s.Imported)}). " +
                (s.State == HealthLinkState.Connected ? "Com a integração ligada, a próxima atualização traz de novo os últimos 30 dias. " : "") +
                "Os valores digitados aqui continuam.", "Apagar"))
            return;
        var removed = await health.DeleteImportedAsync();
        healthFlow.NotifyChanged();
        await Dialogs.ToastAsync(Labels.Count(removed, "registro apagado", "registros apagados"));
        await LoadAsync();
    });

    [RelayCommand]
    private Task ImportCsv() => RunAsync(async () =>
    {
        var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Selecione o arquivo CSV de atividade" });
        if (file is null) return;
        ImportResult result;
        await using (var stream = await file.OpenReadAsync())
            result = await imports.ImportCsvAsync(stream, file.FileName);
        healthFlow.NotifyChanged();
        await Dialogs.AlertAsync("Importação de arquivo", ActivityText.ResultSummary(result));
        await LoadAsync();
    });

    [RelayCommand]
    private Task ExportCsv() => RunAsync(async () =>
        await backups.ShareCsvAsync(await csv.BuildActivityCsvAsync(), "gymtrack-atividade", "Atividade diária (CSV)"));

    [RelayCommand]
    private Task DeleteFileData() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Apagar os dados de arquivos?",
                "Saem do perfil os valores diários que vieram de arquivos CSV. Os digitados e os da plataforma de saúde continuam.", "Apagar"))
            return;
        var removed = await imports.DeleteFileImportsAsync();
        healthFlow.NotifyChanged();
        await Dialogs.ToastAsync(Labels.Count(removed, "valor apagado", "valores apagados"));
        await LoadAsync();
    });
}
