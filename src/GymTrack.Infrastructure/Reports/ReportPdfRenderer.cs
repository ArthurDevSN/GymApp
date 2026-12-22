using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Text;

namespace GymTrack.Infrastructure.Reports;

/// <summary>
/// PDF do relatório em A4, com a identidade do GymTrack no tema claro (texto escuro, detalhes dourados) e a fonte Inter
/// embutida. O conteúdo é o mesmo da tela (<see cref="ReportText.Document"/>); o texto é real (selecionável e
/// pesquisável) e marcado em títulos, parágrafos e figuras com descrição, na ordem de leitura.
/// </summary>
public sealed class ReportPdfRenderer(IClock clock) : IReportPdfRenderer
{
    private static readonly Lazy<(TrueTypeFont Regular, TrueTypeFont SemiBold, TrueTypeFont Bold)> Fonts =
        new(() => (LoadFont("Inter-Regular"), LoadFont("Inter-SemiBold"), LoadFont("Inter-Bold")));

    public async Task<byte[]> RenderAsync(ReportDocument document, CancellationToken ct = default)
    {
        await Background.Switch();
        ct.ThrowIfCancellationRequested();
        return new Writer(document, Fonts.Value).Write(Now());
    }

    /// <summary>Data de criação do arquivo no fuso do aparelho.</summary>
    private DateTimeOffset Now()
    {
        var utc = DateTime.SpecifyKind(clock.UtcNow, DateTimeKind.Utc);
        var minutes = Math.Clamp(Math.Round((clock.LocalNow - utc).TotalMinutes), -14 * 60, 14 * 60);
        return new DateTimeOffset(utc).ToOffset(TimeSpan.FromMinutes(minutes));
    }

    private static TrueTypeFont LoadFont(string name)
    {
        using var stream = typeof(ReportPdfRenderer).Assembly.GetManifestResourceStream($"GymTrack.Infrastructure.Fonts.{name}.ttf")
                           ?? throw new InvalidOperationException($"Fonte {name} não encontrada no app.");
        return TrueTypeFont.Load(stream);
    }

    /// <summary>Paleta do tema claro do app (Resources/Styles/Colors.xaml).</summary>
    private static class Colors
    {
        public static readonly PdfColor Primary = PdfColor.FromHex("#17140F");
        public static readonly PdfColor Secondary = PdfColor.FromHex("#5F584E");
        public static readonly PdfColor Tertiary = PdfColor.FromHex("#8C8478");
        public static readonly PdfColor AccentText = PdfColor.FromHex("#83650F");
        public static readonly PdfColor Accent = PdfColor.FromHex("#E0B23E");
        public static readonly PdfColor ChartAccent = PdfColor.FromHex("#B8860B");
        public static readonly PdfColor Border = PdfColor.FromHex("#E5E0D7");
    }

    private sealed class Writer
    {
        private const double Left = 42;
        private const double Right = PdfPage.Width - 42;
        private const double Top = 44;
        private const double Bottom = PdfPage.Height - 64;
        private const double LineHeight = 1.38;
        private const double Width = Right - Left;

        private readonly ReportDocument _document;
        private readonly PdfDocument _pdf = new();
        private readonly PdfFont _regular;
        private readonly PdfFont _semiBold;
        private readonly PdfFont _bold;
        private PdfPage _page = null!;
        private double _y;

        /// <summary>Seção em andamento: o título se repete (como decoração) quando ela continua na página seguinte.</summary>
        private string? _section;

        public Writer(ReportDocument document, (TrueTypeFont Regular, TrueTypeFont SemiBold, TrueTypeFont Bold) fonts)
        {
            _document = document;
            _regular = _pdf.AddFont(fonts.Regular);
            _semiBold = _pdf.AddFont(fonts.SemiBold);
            _bold = _pdf.AddFont(fonts.Bold);
        }

        public byte[] Write(DateTimeOffset now)
        {
            NewPage();
            Header();
            foreach (var section in _document.Sections) Section(section);
            Paragraph(ReportText.Footer, _regular, 8.5, Colors.Secondary, before: 20);
            PageFooters();
            return _pdf.Save(_document.Title, "pt-BR", now);
        }

        // ---------- Blocos ----------

        private void Header()
        {
            _page.Artifact(() => _page.Text(_semiBold, 10, Colors.AccentText, Left, _y + 10, "GymTrack"));
            _y += 22;
            Paragraph(_document.Title, _bold, 20, Colors.Primary, role: "H1", lineHeight: 1.25);
            Paragraph(_document.Dates, _regular, 10.5, Colors.Secondary, before: 2);
            if (_document.Partial is { } partial) Paragraph(partial, _semiBold, 10, Colors.AccentText, before: 2);
            Paragraph(_document.Comparison, _regular, 10, Colors.Secondary, before: 2);
            var profile = string.IsNullOrWhiteSpace(_document.ProfileName) ? _document.Generated : $"Perfil: {_document.ProfileName} · {_document.Generated}";
            Paragraph(profile, _regular, 9, Colors.Secondary, before: 2);
            _y += 6;
        }

        private void Section(ReportSection section)
        {
            // Título junto com a primeira linha (nada de título sozinho no pé da página).
            _section = null;
            EnsureSpace(18 + 24 + 34);
            _y += 18;
            var top = _y;
            _page.Artifact(() => _page.Rectangle(Left, top + 1, 3.5, 16, Colors.Accent, 1.5));
            Text(new PdfTag("H2"), _semiBold, 13.5, Colors.Primary, section.Title, Left + 11, Width - 11, 1.25);
            _y += 4;
            Divider();
            _section = section.Title;

            if (section.IsEmpty && section.Empty is { } empty) Paragraph(empty, _regular, 10, Colors.Secondary, before: 6);
            foreach (var line in section.Lines) Row(line);
            if (section.Chart is { } chart && chart.Max > 0) Chart(chart);
            if (section.Note is { } note) Paragraph(note, _regular, 8.5, Colors.Secondary, before: 8);
            _section = null;
        }

        /// <summary>Linha: rótulo à esquerda, valor à direita e a comparação embaixo do rótulo.</summary>
        private void Row(ReportLine line)
        {
            const double labelSize = 10, valueSize = 10, comparisonSize = 8.5, padding = 6;
            var labelWidth = Width * 0.56;
            var valueWidth = Width * 0.40;
            var labels = PdfTextLayout.Wrap(_regular, labelSize, line.Label, labelWidth);
            var values = PdfTextLayout.Wrap(_semiBold, valueSize, line.Value, valueWidth);
            var comparisons = line.Comparison is { } c ? PdfTextLayout.Wrap(_regular, comparisonSize, c, labelWidth) : [];
            var main = Math.Max(labels.Count, values.Count) * labelSize * LineHeight;
            var height = padding + main + comparisons.Count * comparisonSize * LineHeight + padding;
            EnsureSpace(height);

            var top = _y + padding;
            _page.Tagged(new PdfTag("P"), () =>
            {
                for (var i = 0; i < labels.Count; i++)
                    _page.Text(_regular, labelSize, Colors.Primary, Left, Baseline(top + i * labelSize * LineHeight, labelSize), labels[i]);
                for (var i = 0; i < values.Count; i++)
                    _page.Text(_semiBold, valueSize, Colors.Primary, Right - _semiBold.Width(values[i], valueSize),
                        Baseline(top + i * valueSize * LineHeight, valueSize), values[i]);
                for (var i = 0; i < comparisons.Count; i++)
                    _page.Text(_regular, comparisonSize, Colors.Secondary, Left,
                        Baseline(top + main + i * comparisonSize * LineHeight, comparisonSize), comparisons[i]);
            });
            _y += height;
            Divider();
        }

        /// <summary>Gráfico de barras como figura com descrição (os valores também estão no texto alternativo).</summary>
        private void Chart(ReportChart chart)
        {
            const double titleHeight = 18, barsHeight = 78, labelsHeight = 16;
            EnsureSpace(10 + titleHeight + barsHeight + labelsHeight + 6);
            _y += 10;
            var top = _y;
            var areaBottom = top + titleHeight + barsHeight;
            var slot = Width / chart.Bars.Count;
            var barWidth = Math.Min(slot * 0.55, 30);
            var max = (double)chart.Max;
            _page.Tagged(new PdfTag("Figure", chart.Description), () =>
            {
                _page.Text(_semiBold, 9, Colors.Secondary, Left, Baseline(top, 9), chart.Title);
                _page.Rectangle(Left, areaBottom, Width, 0.75, Colors.Border);
                for (var i = 0; i < chart.Bars.Count; i++)
                {
                    var bar = chart.Bars[i];
                    var center = Left + slot * (i + 0.5);
                    if (bar.Value is { } value)
                    {
                        var height = max <= 0 ? 0 : (double)value / max * (barsHeight - 16);
                        if (value > 0)
                            _page.Rectangle(center - barWidth / 2, areaBottom - Math.Max(height, 2), barWidth, Math.Max(height, 2), Colors.ChartAccent, 2);
                        var number = value.ToString("0.##", Labels.Culture);
                        _page.Text(_regular, 8, Colors.Secondary, center - _regular.Width(number, 8) / 2, areaBottom - Math.Max(height, 2) - 4, number);
                    }
                    var label = bar.Label;
                    _page.Text(_regular, 8, bar.Value is null ? Colors.Tertiary : Colors.Secondary, center - _regular.Width(label, 8) / 2,
                        areaBottom + 11, label);
                }
            });
            _y = areaBottom + labelsHeight;
        }

        private void Paragraph(string text, PdfFont font, double size, PdfColor color, string role = "P", double before = 0, double lineHeight = LineHeight)
        {
            var lines = PdfTextLayout.Wrap(font, size, text, Width);
            EnsureSpace(before + lines.Count * size * lineHeight);
            _y += before;
            Text(new PdfTag(role), font, size, color, text, Left, Width, lineHeight);
        }

        /// <summary>Texto quebrado em linhas dentro da largura, como um elemento da estrutura.</summary>
        private void Text(PdfTag tag, PdfFont font, double size, PdfColor color, string text, double x, double width, double lineHeight)
        {
            var lines = PdfTextLayout.Wrap(font, size, text, width);
            var top = _y;
            _page.Tagged(tag, () =>
            {
                for (var i = 0; i < lines.Count; i++)
                    _page.Text(font, size, color, x, Baseline(top + i * size * lineHeight, size, lineHeight), lines[i]);
            });
            _y += lines.Count * size * lineHeight;
        }

        private void Divider()
        {
            var y = _y;
            _page.Artifact(() => _page.Line(Left, y, Right, y, Colors.Border, 0.6));
        }

        // ---------- Páginas ----------

        private void NewPage()
        {
            _page = _pdf.AddPage();
            _page.Artifact(() => _page.Rectangle(0, 0, PdfPage.Width, 6, Colors.Accent));
            _y = Top;
            if (_section is not { } title) return;
            var page = _page;
            var continued = PdfTextLayout.Fit(_semiBold, 10, $"{title} (continuação)", Width);
            page.Artifact(() =>
            {
                page.Text(_semiBold, 10, Colors.Secondary, Left, Baseline(Top, 10), continued);
                page.Line(Left, Top + 18, Right, Top + 18, Colors.Border, 0.6);
            });
            _y = Top + 18;
        }

        private void EnsureSpace(double height)
        {
            if (_y + height > Bottom) NewPage();
        }

        /// <summary>Rodapé de cada página: o título do relatório e "Página 1 de 3" (decorativo para leitores de tela).</summary>
        private void PageFooters()
        {
            var total = _pdf.Pages.Count;
            foreach (var page in _pdf.Pages)
            {
                var number = $"Página {page.Index + 1} de {total}";
                var numberWidth = _regular.Width(number, 8);
                var title = PdfTextLayout.Fit(_regular, 8, $"GymTrack · {_document.Title}", Width - numberWidth - 16);
                page.Artifact(() =>
                {
                    page.Rectangle(Left, PdfPage.Height - 46, Width, 0.5, Colors.Border);
                    page.Text(_regular, 8, Colors.Secondary, Left, PdfPage.Height - 32, title);
                    page.Text(_regular, 8, Colors.Secondary, Right - numberWidth, PdfPage.Height - 32, number);
                });
            }
        }

        // ---------- Texto ----------

        /// <summary>Linha de base de uma linha de texto cujo topo está em <paramref name="top"/>.</summary>
        private static double Baseline(double top, double size, double lineHeight = LineHeight) => top + size * (0.8 + (lineHeight - 1) / 2);
    }
}

/// <summary>Quebra e corte de linhas pela largura real do texto na fonte.</summary>
internal static class PdfTextLayout
{
    /// <summary>Quebra o texto em linhas que cabem na largura (palavras longas demais são cortadas).</summary>
    public static List<string> Wrap(PdfFont font, double size, string text, double width)
    {
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (font.Width(candidate, size) <= width)
                {
                    line = candidate;
                    continue;
                }
                if (line.Length > 0) result.Add(line);
                line = word;
                while (line.Length > 1 && font.Width(line, size) > width)
                {
                    var cut = line.Length - 1;
                    while (cut > 1 && font.Width(line[..cut], size) > width) cut--;
                    if (char.IsHighSurrogate(line[cut - 1])) cut--;
                    if (cut <= 0) break;
                    result.Add(line[..cut]);
                    line = line[cut..];
                }
            }
            result.Add(line);
        }
        return result;
    }

    /// <summary>O texto cortado com reticências para caber numa linha.</summary>
    public static string Fit(PdfFont font, double size, string text, double width)
    {
        if (font.Width(text, size) <= width) return text;
        var cut = text.Length;
        while (cut > 1 && font.Width(text[..cut] + "…", size) > width) cut--;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "…";
    }
}
