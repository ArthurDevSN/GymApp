using System.Globalization;
using System.Text;
using GymTrack.Application.Models;
using GymTrack.Application.Text;

namespace GymTrack.Application.Services;

/// <summary>
/// CSV do relatório: uma linha por indicador, com o valor do período e o do trecho anterior em números (vírgula decimal,
/// ";" como separador, como os outros CSV do app) e a unidade. Campo vazio = sem registro (nunca zero inventado).
/// As primeiras linhas trazem as datas do período e do trecho comparado; depois vêm as seções e as barras dos gráficos.
/// </summary>
public static class ReportCsv
{
    public static readonly string[] Header = ["Seção", "Indicador", "Valor", "Anterior", "Unidade", "Texto"];

    public static string Build(PeriodReport report)
    {
        var document = ReportText.Document(report, allRecords: true);
        var sb = new StringBuilder();
        Row(sb, Header);
        Row(sb, ["Relatório", "Tipo", ReportText.Kind(report.Range.Period), "", "", document.Title]);
        Row(sb, ["Relatório", "Perfil", report.ProfileName, "", "", ""]);
        Row(sb, ["Período", "Início", Date(report.Range.Start), Date(report.Previous.Start), "data", ""]);
        Row(sb, ["Período", "Fim", Date(report.Range.End), Date(report.Previous.End), "data", ""]);
        Row(sb, ["Período", "Dados até", Date(report.Range.Through), Date(report.Previous.Through), "data", document.Partial ?? ""]);
        foreach (var section in document.Sections)
        {
            if (section.IsEmpty)
            {
                Row(sb, [section.Title, "Sem registro", "", "", "", section.Empty ?? ""]);
                continue;
            }
            foreach (var line in section.Lines)
                Row(sb, [section.Title, line.Label, Number(line.Number), Number(line.PreviousNumber), line.Unit,
                    line.Comparison is null ? line.Value : $"{line.Value} · {line.Comparison}"]);
            if (section.Chart is { } chart)
                foreach (var bar in chart.Bars)
                    Row(sb, [chart.Title, bar.LongLabel, Number(bar.Value), "", chart.Unit, bar.ValueText]);
        }
        return sb.ToString();
    }

    private static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", Labels.Culture);

    private static string Number(decimal? value) => value?.ToString("0.##", Labels.Culture) ?? "";

    private static void Row(StringBuilder sb, IEnumerable<string> fields) =>
        sb.AppendLine(string.Join(';', fields.Select(CsvExportService.Escape)));
}
