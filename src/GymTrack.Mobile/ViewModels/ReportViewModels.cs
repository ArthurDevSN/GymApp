using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Seção do relatório na tela. As linhas vêm prontas de <see cref="ReportText.Document"/> (as mesmas do PDF e do CSV).</summary>
public sealed class ReportSectionItem
{
    public ReportSectionItem(ReportSection section)
    {
        Title = section.Title;
        Icon = IconFor(section.Kind);
        Note = section.Note;
        Lines = section.Lines;
        Empty = section.Empty;
        if (section.Chart is { } chart && chart.Max > 0)
        {
            ChartTitle = chart.Title;
            ChartDescription = chart.Description;
            Series = ChartFactory.Columns(chart.Bars.Select(b => (double)(b.Value ?? 0)), chart.Title,
                v => Labels.Count((int)Math.Round(v), "treino", "treinos"));
            XAxes = ChartFactory.LabelAxis(chart.Bars.Select(b => b.Label).ToList());
            YAxes = ChartFactory.ValueAxis(v => v.ToString("0", CultureInfo.InvariantCulture));
        }
    }

    public string Title { get; }
    public string Icon { get; }
    public string? Note { get; }
    public bool HasNote => Note is not null;
    public IReadOnlyList<ReportLine> Lines { get; }
    public string? Empty { get; }
    public bool IsEmpty => Lines.Count == 0;
    public string? ChartTitle { get; }
    public string? ChartDescription { get; }
    public bool HasChart => Series.Length > 0;
    public ISeries[] Series { get; } = [];
    public ICartesianAxis[] XAxes { get; } = [];
    public ICartesianAxis[] YAxes { get; } = [];

    private static string IconFor(ReportSectionKind kind) => kind switch
    {
        ReportSectionKind.Training => Icons.Dumbbell,
        ReportSectionKind.MuscleGroups => Icons.ArmFlex,
        ReportSectionKind.Records => Icons.Trophy,
        ReportSectionKind.Strength => Icons.TrendUp,
        ReportSectionKind.Activity => Icons.Steps,
        ReportSectionKind.Nutrition => Icons.Food,
        ReportSectionKind.Water => Icons.Water,
        ReportSectionKind.Body => Icons.Scale,
        ReportSectionKind.Goals => Icons.Target,
        _ => Icons.Report
    };
}

/// <summary>
/// Relatórios semanal, mensal e anual do perfil em uso, com navegação entre períodos e exportação em PDF e CSV.
/// Aceita os parâmetros "period" (week, month ou year) e "date" (yyyy-MM-dd, um dia do período).
/// </summary>
public sealed partial class ReportsViewModel(AppServices services, ReportService reports, IReportPdfRenderer pdf, BackupFlow backups)
    : BaseViewModel(services), IQueryAttributable
{
    private ReportPeriod _period = ReportPeriod.Week;
    private DateOnly? _day;
    private PeriodReport? _report;
    private string? _signature;
    private ObservableCollection<ChipItem>? _periods;

    public ObservableCollection<ChipItem> Periods => _periods ??= ChipItem.Create(SelectPeriodCommand,
        [.. ReportText.Periods.Select(p => (ReportText.PeriodName(p), (int)p, p == _period))]);

    public ObservableCollection<ReportSectionItem> Sections { get; } = [];

    public string Intro => ReportText.Intro;
    public string NoDataText => ReportText.NoData;
    public string Footer => ReportText.Footer;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Dates { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPartial))] public partial string? Partial { get; set; }
    [ObservableProperty] public partial string Comparison { get; set; } = "";
    [ObservableProperty] public partial bool CanGoBack { get; set; }
    [ObservableProperty] public partial bool CanGoForward { get; set; }
    [ObservableProperty] public partial bool ShowNoData { get; set; }

    /// <summary>Alguma seção com conteúdo (neste período ou no anterior): mostra as seções e a exportação.</summary>
    [ObservableProperty] public partial bool HasContent { get; set; }

    public bool HasPartial => Partial is not null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("period", out var p) && Enum.TryParse<ReportPeriod>(p?.ToString(), ignoreCase: true, out var period)
            && Enum.IsDefined(period))
            _period = period;
        if (query.TryGetValue("date", out var d)
            && DateOnly.TryParseExact(d?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            _day = day;
        if (_periods is not null)
            foreach (var chip in _periods) chip.IsSelected = chip.Value == (int)_period;
    }

    protected override async Task LoadAsync()
    {
        var report = await reports.BuildAsync(_period, _day);
        _report = report;
        var document = ReportText.Document(report);
        Title = ReportText.Title(report.Range);
        Dates = document.Dates;
        Partial = document.Partial;
        Comparison = document.Comparison;
        CanGoBack = report.CanGoBack;
        CanGoForward = report.CanGoForward;
        ShowNoData = !report.HasData;
        HasContent = document.Sections.Any(s => !s.IsEmpty);

        // Mesmo conteúdo: mantém a lista (e a rolagem) ao voltar para a tela.
        var signature = string.Join("\n", document.Sections.SelectMany(s =>
            s.Lines.Select(l => l.Description).Prepend(s.Title).Append(s.Empty ?? "").Append(s.Chart?.Description ?? "")));
        signature = $"{document.Title}\n{document.Partial}\n{signature}";
        if (signature == _signature) return;
        _signature = signature;
        Sections.Clear();
        foreach (var section in document.Sections) Sections.Add(new ReportSectionItem(section));
    }

    [RelayCommand]
    private Task SelectPeriod(ChipItem chip)
    {
        ChipItem.SelectOnly(Periods, chip);
        var period = (ReportPeriod)chip.Value;
        if (period == _period) return Task.CompletedTask;
        // Fica no mesmo trecho do calendário: do mês de março para a semana que contém o último dia com dados dele.
        _day = _report?.Range.Through;
        _period = period;
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private Task Previous()
    {
        if (_report is not { CanGoBack: true } report) return Task.CompletedTask;
        _day = report.Range.Start.AddDays(-1);
        return RunAsync(LoadAsync);
    }

    [RelayCommand]
    private Task Next()
    {
        if (_report is not { CanGoForward: true } report) return Task.CompletedTask;
        _day = report.Range.End.AddDays(1);
        return RunAsync(LoadAsync);
    }

    /// <summary>PDF gerado no aparelho, com todos os recordes do período.</summary>
    [RelayCommand]
    private Task ExportPdf() => RunAsync(async () =>
    {
        if (_report is not { } report) return;
        var file = await pdf.RenderAsync(ReportText.Document(report, allRecords: true));
        await backups.SharePdfAsync(file, ReportText.FileName(report.Range), $"{ReportText.DocumentTitle(report.Range)} (PDF)");
    });

    [RelayCommand]
    private Task ExportCsv() => RunAsync(async () =>
    {
        if (_report is not { } report) return;
        await backups.ShareCsvAsync(ReportCsv.Build(report), ReportText.FileName(report.Range), $"{ReportText.DocumentTitle(report.Range)} (CSV)");
    });
}
