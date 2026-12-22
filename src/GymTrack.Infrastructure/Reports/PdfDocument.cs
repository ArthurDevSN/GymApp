using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace GymTrack.Infrastructure.Reports;

/// <summary>Cor RGB de 0 a 1 (a partir de "#RRGGBB").</summary>
internal readonly record struct PdfColor(double R, double G, double B)
{
    public static PdfColor FromHex(string hex) => new(
        Convert.ToInt32(hex.Substring(1, 2), 16) / 255d,
        Convert.ToInt32(hex.Substring(3, 2), 16) / 255d,
        Convert.ToInt32(hex.Substring(5, 2), 16) / 255d);
}

/// <summary>Fonte usada no documento: registra os glifos usados (para o subconjunto e o mapa para Unicode).</summary>
internal sealed class PdfFont(TrueTypeFont font, string resourceName)
{
    private readonly SortedDictionary<int, int> _unicodeByGlyph = [];

    public TrueTypeFont Font { get; } = font;
    public string ResourceName { get; } = resourceName;
    public IReadOnlyDictionary<int, int> UnicodeByGlyph => _unicodeByGlyph;

    /// <summary>Algum texto foi escrito com a fonte (só as usadas entram no arquivo).</summary>
    public bool IsUsed { get; private set; }

    public double Width(string text, double size) => Font.Width(text, size);

    /// <summary>Texto como cadeia hexadecimal de glifos de 2 bytes (codificação Identity-H).</summary>
    public string Encode(string text)
    {
        IsUsed = true;
        var sb = new StringBuilder("<");
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = Font.GlyphFor(rune.Value);
            if (glyph != 0) _unicodeByGlyph.TryAdd(glyph, rune.Value);
            sb.Append(glyph.ToString("X4", CultureInfo.InvariantCulture));
        }
        return sb.Append('>').ToString();
    }
}

/// <summary>Elemento da estrutura lógica (PDF marcado): título, parágrafo ou figura com texto alternativo.</summary>
internal sealed class PdfTag(string role, string? alternativeText = null)
{
    public string Role { get; } = role;
    public string? AlternativeText { get; } = alternativeText;
    internal int Page { get; set; } = -1;
    internal int Mcid { get; set; } = -1;
    internal int ObjectNumber { get; set; }
}

/// <summary>Página A4 em pontos, com origem no canto superior esquerdo (y cresce para baixo, ao contrário do PDF).</summary>
internal sealed class PdfPage
{
    public const double Width = 595.28;
    public const double Height = 841.89;

    private readonly StringBuilder _content = new();
    private readonly PdfDocument _document;

    internal PdfPage(PdfDocument document, int index)
    {
        _document = document;
        Index = index;
    }

    public int Index { get; }
    internal List<PdfTag> Marked { get; } = [];
    internal string Content => _content.ToString();

    /// <summary>Conteúdo de um elemento da estrutura (lido por leitores de tela, na ordem em que é desenhado).</summary>
    public void Tagged(PdfTag tag, Action draw)
    {
        if (tag.Page >= 0) throw new InvalidOperationException("Cada elemento marcado fica numa página só.");
        tag.Page = Index;
        tag.Mcid = Marked.Count;
        Marked.Add(tag);
        _document.Tags.Add(tag);
        _content.Append('/').Append(tag.Role).Append(" <</MCID ").Append(tag.Mcid).Append(">> BDC\n");
        draw();
        _content.Append("EMC\n");
    }

    /// <summary>Desenho decorativo (fundos, linhas, cabeçalho e rodapé), ignorado por leitores de tela.</summary>
    public void Artifact(Action draw)
    {
        _content.Append("/Artifact BMC\n");
        draw();
        _content.Append("EMC\n");
    }

    public void Text(PdfFont font, double size, PdfColor color, double x, double baseline, string text)
    {
        if (text.Length == 0) return;
        _content.Append("BT\n").Append(Fill(color)).Append('/').Append(font.ResourceName).Append(' ').Append(N(size)).Append(" Tf\n")
            .Append(N(x)).Append(' ').Append(N(Height - baseline)).Append(" Td\n").Append(font.Encode(text)).Append(" Tj\nET\n");
    }

    public void Rectangle(double x, double top, double width, double height, PdfColor color, double radius = 0)
    {
        var (bottom, right) = (Height - top - height, x + width);
        var y = bottom;
        _content.Append(Fill(color));
        if (radius <= 0)
        {
            _content.Append($"{N(x)} {N(y)} {N(width)} {N(height)} re f\n");
            return;
        }
        var r = Math.Min(radius, Math.Min(width, height) / 2);
        var k = r * 0.5523;
        var t = y + height;
        _content.Append($"{N(x + r)} {N(y)} m {N(right - r)} {N(y)} l {N(right - r + k)} {N(y)} {N(right)} {N(y + r - k)} {N(right)} {N(y + r)} c ")
            .Append($"{N(right)} {N(t - r)} l {N(right)} {N(t - r + k)} {N(right - r + k)} {N(t)} {N(right - r)} {N(t)} c ")
            .Append($"{N(x + r)} {N(t)} l {N(x + r - k)} {N(t)} {N(x)} {N(t - r + k)} {N(x)} {N(t - r)} c ")
            .Append($"{N(x)} {N(y + r)} l {N(x)} {N(y + r - k)} {N(x + r - k)} {N(y)} {N(x + r)} {N(y)} c h f\n");
    }

    public void Line(double x1, double y1, double x2, double y2, PdfColor color, double width) =>
        _content.Append($"{N(color.R)} {N(color.G)} {N(color.B)} RG {N(width)} w {N(x1)} {N(Height - y1)} m {N(x2)} {N(Height - y2)} l S\n");

    private static string Fill(PdfColor c) => $"{N(c.R)} {N(c.G)} {N(c.B)} rg\n";

    internal static string N(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// Escritor de PDF 1.7 mínimo e sem dependências: páginas A4, fontes TrueType embutidas em subconjunto (CIDFontType2,
/// Identity-H, com mapa para Unicode, o que deixa o texto selecionável e pesquisável), compressão Flate e estrutura
/// marcada (títulos, parágrafos e figuras com texto alternativo) com o idioma do documento.
/// </summary>
internal sealed class PdfDocument
{
    private readonly List<PdfPage> _pages = [];
    private readonly List<PdfFont> _fonts = [];

    internal List<PdfTag> Tags { get; } = [];

    public IReadOnlyList<PdfPage> Pages => _pages;

    public PdfFont AddFont(TrueTypeFont font)
    {
        var added = new PdfFont(font, $"F{_fonts.Count + 1}");
        _fonts.Add(added);
        return added;
    }

    public PdfPage AddPage()
    {
        var page = new PdfPage(this, _pages.Count);
        _pages.Add(page);
        return page;
    }

    public byte[] Save(string title, string language, DateTimeOffset created)
    {
        if (_pages.Count == 0) AddPage();
        var objects = new List<byte[]?> { null }; // objeto 0 não existe
        int Reserve() { objects.Add(null); return objects.Count - 1; }
        void Set(int number, string body) => objects[number] = Encoding.ASCII.GetBytes(body);
        void SetStream(int number, string dictionary, byte[] data) => objects[number] = StreamObject(dictionary, data);

        var catalog = Reserve();
        var pagesRoot = Reserve();
        var info = Reserve();
        var structRoot = Reserve();
        var parentTree = Reserve();
        var documentTag = Reserve();
        foreach (var tag in Tags) tag.ObjectNumber = Reserve();

        // Fontes: Type0 → CIDFontType2 → descritor → arquivo da fonte (subconjunto) e mapa para Unicode.
        var prefix = SubsetPrefix(title, created, _fonts.Count);
        var fontObjects = new List<(PdfFont Font, int Number)>();
        foreach (var (font, index) in _fonts.Select((f, i) => (f, i)))
        {
            if (!font.IsUsed) continue;
            var (type0, cid, descriptor, file, toUnicode) = (Reserve(), Reserve(), Reserve(), Reserve(), Reserve());
            var name = $"{prefix[index]}+{font.Font.PostScriptName}";
            var ttf = font.Font;
            double Scale(double units) => units * 1000d / ttf.UnitsPerEm;
            var subset = ttf.Subset(font.UnicodeByGlyph.Keys);
            SetStream(file, $"/Length1 {subset.Length}", subset);
            SetStream(toUnicode, "", Encoding.ASCII.GetBytes(ToUnicodeMap(font.UnicodeByGlyph)));
            var bbox = ttf.BoundingBox;
            Set(descriptor,
                $"<< /Type /FontDescriptor /FontName /{name} /Flags 32 /FontBBox [{N(Scale(bbox.XMin))} {N(Scale(bbox.YMin))} {N(Scale(bbox.XMax))} {N(Scale(bbox.YMax))}] " +
                $"/ItalicAngle 0 /Ascent {N(Scale(ttf.Ascent))} /Descent {N(Scale(ttf.Descent))} /CapHeight {N(Scale(ttf.CapHeight))} " +
                $"/StemV {(ttf.WeightClass >= 600 ? 140 : 80)} /FontWeight {ttf.WeightClass} /FontFile2 {file} 0 R >>");
            var widths = string.Join(' ', font.UnicodeByGlyph.Keys.Select(g => $"{g} [{N(Scale(ttf.Advance(g)))}]"));
            Set(cid,
                $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
                $"/FontDescriptor {descriptor} 0 R /DW {N(Scale(ttf.Advance(0)))} /W [{widths}] /CIDToGIDMap /Identity >>");
            Set(type0, $"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{cid} 0 R] /ToUnicode {toUnicode} 0 R >>");
            fontObjects.Add((font, type0));
        }
        var fontResources = string.Join(' ', fontObjects.Select(f => $"/{f.Font.ResourceName} {f.Number} 0 R"));

        var pageNumbers = new List<int>();
        foreach (var page in _pages)
        {
            var (pageObject, content) = (Reserve(), Reserve());
            pageNumbers.Add(pageObject);
            SetStream(content, "", Encoding.ASCII.GetBytes(page.Content));
            Set(pageObject,
                $"<< /Type /Page /Parent {pagesRoot} 0 R /MediaBox [0 0 {N(PdfPage.Width)} {N(PdfPage.Height)}] " +
                $"/Resources << /Font << {fontResources} >> >> /Contents {content} 0 R /StructParents {page.Index} /Tabs /S >>");
        }

        // Estrutura lógica: Documento → elementos na ordem de leitura; árvore de pais por página (MCID → elemento).
        foreach (var tag in Tags)
        {
            var alt = tag.AlternativeText is { } text ? $" /Alt {TextString(text)}" : "";
            Set(tag.ObjectNumber, $"<< /Type /StructElem /S /{tag.Role} /P {documentTag} 0 R /Pg {pageNumbers[tag.Page]} 0 R /K {tag.Mcid}{alt} >>");
        }
        Set(documentTag, $"<< /Type /StructElem /S /Document /P {structRoot} 0 R /K [{string.Join(' ', Tags.Select(t => $"{t.ObjectNumber} 0 R"))}] >>");
        var nums = string.Join(' ', _pages.Select(p => $"{p.Index} [{string.Join(' ', p.Marked.Select(t => $"{t.ObjectNumber} 0 R"))}]"));
        Set(parentTree, $"<< /Nums [{nums}] >>");
        Set(structRoot, $"<< /Type /StructTreeRoot /K {documentTag} 0 R /ParentTree {parentTree} 0 R /ParentTreeNextKey {_pages.Count} >>");

        Set(pagesRoot, $"<< /Type /Pages /Kids [{string.Join(' ', pageNumbers.Select(n => $"{n} 0 R"))}] /Count {_pages.Count} >>");
        Set(info, $"<< /Title {TextString(title)} /Creator (GymTrack) /Producer (GymTrack) /CreationDate {TextString(PdfDate(created))} >>");
        Set(catalog,
            $"<< /Type /Catalog /Pages {pagesRoot} 0 R /Lang {TextString(language)} /MarkInfo << /Marked true >> " +
            $"/StructTreeRoot {structRoot} 0 R /ViewerPreferences << /DisplayDocTitle true >> >>");

        return Serialize(objects, catalog, info, title, created);
    }

    private static byte[] Serialize(List<byte[]?> objects, int catalog, int info, string title, DateTimeOffset created)
    {
        var output = new MemoryStream();
        void Write(string text) => output.Write(Encoding.ASCII.GetBytes(text));
        Write("%PDF-1.7\n");
        output.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]); // marca de arquivo binário
        var offsets = new long[objects.Count];
        for (var i = 1; i < objects.Count; i++)
        {
            offsets[i] = output.Length;
            Write($"{i} 0 obj\n");
            output.Write(objects[i] ?? throw new InvalidOperationException($"Objeto {i} do PDF sem conteúdo."));
            Write("\nendobj\n");
        }
        var xref = output.Length;
        var sb = new StringBuilder($"xref\n0 {objects.Count}\n0000000000 65535 f \n");
        for (var i = 1; i < objects.Count; i++) sb.Append(offsets[i].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{title}|{created:O}|{objects.Count}"))[..16]);
        sb.Append($"trailer\n<< /Size {objects.Count} /Root {catalog} 0 R /Info {info} 0 R /ID [<{id}> <{id}>] >>\nstartxref\n{xref}\n%%EOF\n");
        Write(sb.ToString());
        return output.ToArray();
    }

    private static byte[] StreamObject(string dictionary, byte[] data)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data);
        var head = Encoding.ASCII.GetBytes($"<< /Length {compressed.Length} /Filter /FlateDecode {dictionary} >>\nstream\n");
        var tail = Encoding.ASCII.GetBytes("\nendstream");
        return [.. head, .. compressed.ToArray(), .. tail];
    }

    /// <summary>Mapa de glifo (CID) para Unicode, que permite copiar, pesquisar e ler em voz alta o texto do PDF.</summary>
    private static string ToUnicodeMap(IReadOnlyDictionary<int, int> unicodeByGlyph)
    {
        var sb = new StringBuilder(
            "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
            "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n" +
            "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach (var chunk in unicodeByGlyph.Chunk(100))
        {
            sb.Append(chunk.Length).Append(" beginbfchar\n");
            foreach (var (glyph, codepoint) in chunk)
                sb.Append('<').Append(glyph.ToString("X4", CultureInfo.InvariantCulture)).Append("> <")
                    .Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(codepoint)))).Append(">\n");
            sb.Append("endbfchar\n");
        }
        return sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
    }

    /// <summary>Cadeia de texto do PDF em UTF-16BE (aceita acentos em título, idioma e textos alternativos).</summary>
    internal static string TextString(string text) =>
        $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>";

    private static string PdfDate(DateTimeOffset value)
    {
        var offset = value.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return $"D:{value.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'";
    }

    /// <summary>Prefixos de seis letras dos subconjuntos (exigidos pela especificação), um por fonte.</summary>
    private static string[] SubsetPrefix(string title, DateTimeOffset created, int count)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{title}|{created:O}"));
        return Enumerable.Range(0, count)
            .Select(f => new string(Enumerable.Range(0, 6).Select(i => (char)('A' + hash[(f * 6 + i) % hash.Length] % 26)).ToArray()))
            .ToArray();
    }

    private static string N(double value) => PdfPage.N(value);
}
