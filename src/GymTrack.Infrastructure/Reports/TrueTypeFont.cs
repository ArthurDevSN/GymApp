using System.Buffers.Binary;
using System.Text;

namespace GymTrack.Infrastructure.Reports;

/// <summary>
/// Leitura mínima de uma fonte TrueType (contornos "glyf") para embutir no PDF: métricas, mapa de caracteres e um
/// subconjunto que mantém os números dos glifos (os não usados ficam vazios), o que dispensa renumerar os componentes
/// dos glifos compostos (letras acentuadas). Só o necessário para os relatórios; não faz kerning nem ligaduras.
/// </summary>
internal sealed class TrueTypeFont
{
    private const ushort ArgsAreWords = 0x0001, HasScale = 0x0008, MoreComponents = 0x0020, HasXYScale = 0x0040, HasTwoByTwo = 0x0080;

    /// <summary>Tabelas copiadas para o subconjunto (as de layout avançado, como GSUB e GPOS, ficam de fora).</summary>
    private static readonly string[] KeptTables = ["OS/2", "cmap", "cvt ", "fpgm", "gasp", "head", "hhea", "hmtx", "maxp", "name", "prep"];

    private readonly byte[] _data;
    private readonly Dictionary<string, (int Offset, int Length)> _tables;
    private readonly int[] _glyphOffsets;
    private readonly ushort[] _advances;
    private readonly Dictionary<int, int> _glyphByCodepoint;

    private TrueTypeFont(byte[] data)
    {
        _data = data;
        var sfnt = U32(0);
        if (sfnt != 0x00010000 && sfnt != 0x74727565) throw new InvalidDataException("A fonte não é TrueType.");
        int count = U16(4);
        _tables = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            _tables[Encoding.ASCII.GetString(data, record, 4)] = ((int)U32(record + 8), (int)U32(record + 12));
        }
        foreach (var required in new[] { "head", "hhea", "maxp", "hmtx", "loca", "glyf", "cmap" })
            if (!_tables.ContainsKey(required)) throw new InvalidDataException($"A fonte não tem a tabela {required}.");

        var head = _tables["head"].Offset;
        UnitsPerEm = U16(head + 18);
        BoundingBox = (S16(head + 36), S16(head + 38), S16(head + 40), S16(head + 42));
        var longOffsets = S16(head + 50) == 1;

        var hhea = _tables["hhea"].Offset;
        Ascent = S16(hhea + 4);
        Descent = S16(hhea + 6);
        int metrics = U16(hhea + 34);
        GlyphCount = U16(_tables["maxp"].Offset + 4);

        var hmtx = _tables["hmtx"].Offset;
        _advances = new ushort[GlyphCount];
        for (var g = 0; g < GlyphCount; g++) _advances[g] = U16(hmtx + Math.Min(g, metrics - 1) * 4);

        var loca = _tables["loca"].Offset;
        _glyphOffsets = new int[GlyphCount + 1];
        for (var g = 0; g <= GlyphCount; g++)
            _glyphOffsets[g] = longOffsets ? (int)U32(loca + g * 4) : U16(loca + g * 2) * 2;

        if (_tables.TryGetValue("OS/2", out var os2))
        {
            WeightClass = U16(os2.Offset + 4);
            CapHeight = U16(os2.Offset) >= 2 && os2.Length >= 90 ? S16(os2.Offset + 88) : (short)(Ascent * 0.7);
        }
        else
        {
            WeightClass = 400;
            CapHeight = (short)(Ascent * 0.7);
        }
        PostScriptName = ReadPostScriptName() ?? "GymTrackFont";
        _glyphByCodepoint = ReadCharacterMap();
    }

    public string PostScriptName { get; }
    public int UnitsPerEm { get; }
    public int GlyphCount { get; }
    public short Ascent { get; }
    public short Descent { get; }
    public short CapHeight { get; }
    public int WeightClass { get; }
    public (short XMin, short YMin, short XMax, short YMax) BoundingBox { get; }

    public static TrueTypeFont Load(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new TrueTypeFont(memory.ToArray());
    }

    /// <summary>Glifo do caractere; 0 (.notdef) quando a fonte não o tem.</summary>
    public int GlyphFor(int codepoint) => _glyphByCodepoint.GetValueOrDefault(codepoint);

    public int Advance(int glyph) => glyph >= 0 && glyph < _advances.Length ? _advances[glyph] : 0;

    /// <summary>Largura do texto em pontos no tamanho informado.</summary>
    public double Width(string text, double size)
    {
        long units = 0;
        foreach (var rune in text.EnumerateRunes()) units += Advance(GlyphFor(rune.Value));
        return units * size / UnitsPerEm;
    }

    /// <summary>
    /// A fonte só com os glifos usados (e os componentes deles), com os mesmos números de glifo: os demais ficam vazios.
    /// O "loca" passa a ter deslocamentos longos e o "post" vira a versão 3 (sem nomes de glifos).
    /// </summary>
    public byte[] Subset(IEnumerable<int> glyphs)
    {
        var keep = new HashSet<int> { 0 };
        var pending = new Stack<int>(glyphs.Where(g => g > 0 && g < GlyphCount));
        while (pending.Count > 0)
        {
            var glyph = pending.Pop();
            if (!keep.Add(glyph)) continue;
            foreach (var component in Components(glyph))
                if (!keep.Contains(component)) pending.Push(component);
        }

        var glyf = new MemoryStream();
        var loca = new byte[(GlyphCount + 1) * 4];
        var glyfOffset = _tables["glyf"].Offset;
        for (var g = 0; g < GlyphCount; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4), (uint)glyf.Length);
            var length = _glyphOffsets[g + 1] - _glyphOffsets[g];
            if (!keep.Contains(g) || length <= 0) continue;
            glyf.Write(_data, glyfOffset + _glyphOffsets[g], length);
            while (glyf.Length % 4 != 0) glyf.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(GlyphCount * 4), (uint)glyf.Length);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["glyf"] = glyf.ToArray(),
            ["loca"] = loca,
            ["post"] = PostVersion3()
        };
        foreach (var tag in KeptTables)
            if (_tables.TryGetValue(tag, out var table)) tables[tag] = _data.AsSpan(table.Offset, table.Length).ToArray();
        var head = tables["head"];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0); // checkSumAdjustment, recalculado no fim
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1); // indexToLocFormat: longo
        return Assemble(tables);
    }

    private IEnumerable<int> Components(int glyph)
    {
        var start = _tables["glyf"].Offset + _glyphOffsets[glyph];
        if (_glyphOffsets[glyph + 1] - _glyphOffsets[glyph] < 10 || S16(start) >= 0) yield break;
        var p = start + 10;
        ushort flags;
        do
        {
            flags = U16(p);
            yield return U16(p + 2);
            p += 4 + ((flags & ArgsAreWords) != 0 ? 4 : 2);
            if ((flags & HasScale) != 0) p += 2;
            else if ((flags & HasXYScale) != 0) p += 4;
            else if ((flags & HasTwoByTwo) != 0) p += 8;
        } while ((flags & MoreComponents) != 0);
    }

    private byte[] PostVersion3()
    {
        var post = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(post, 0x00030000);
        if (_tables.TryGetValue("post", out var original) && original.Length >= 16)
            _data.AsSpan(original.Offset + 4, 12).CopyTo(post.AsSpan(4)); // inclinação, sublinhado e largura fixa
        return post;
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        var count = tables.Count;
        var power = 1;
        var log = 0;
        while (power * 2 <= count) { power *= 2; log++; }
        var output = new MemoryStream();
        var header = new byte[12 + count * 16];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), (ushort)(power * 16));
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), (ushort)(count * 16 - power * 16));
        output.Write(header);

        var headOffset = 0;
        var index = 0;
        foreach (var (tag, data) in tables)
        {
            var record = 12 + index++ * 16;
            if (tag == "head") headOffset = (int)output.Length;
            Encoding.ASCII.GetBytes(tag, header.AsSpan(record, 4));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(record + 4), Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(record + 8), (uint)output.Length);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(record + 12), (uint)data.Length);
            output.Write(data);
            while (output.Length % 4 != 0) output.WriteByte(0);
        }
        var font = output.ToArray();
        header.CopyTo(font, 0);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(font)));
        return font;
    }

    private static uint Checksum(byte[] data)
    {
        uint sum = 0;
        for (var i = 0; i < data.Length; i += 4)
        {
            uint word = 0;
            for (var j = 0; j < 4; j++) word = (word << 8) | (i + j < data.Length ? data[i + j] : 0u);
            sum = unchecked(sum + word);
        }
        return sum;
    }

    private Dictionary<int, int> ReadCharacterMap()
    {
        var cmap = _tables["cmap"].Offset;
        int count = U16(cmap + 2);
        int? format4 = null, format12 = null;
        for (var i = 0; i < count; i++)
        {
            var record = cmap + 4 + i * 8;
            var (platform, encoding) = (U16(record), U16(record + 2));
            var offset = cmap + (int)U32(record + 4);
            var format = U16(offset);
            if (format == 12 && (platform == 3 && encoding == 10 || platform == 0)) format12 ??= offset;
            else if (format == 4 && (platform == 3 && encoding == 1 || platform == 0)) format4 ??= offset;
        }
        var map = new Dictionary<int, int>();
        if (format12 is { } f12)
        {
            var groups = (int)U32(f12 + 12);
            for (var i = 0; i < groups; i++)
            {
                var group = f12 + 16 + i * 12;
                var (start, end, glyph) = (U32(group), U32(group + 4), U32(group + 8));
                for (var c = start; c <= end && c <= 0x10FFFF; c++) map[(int)c] = (int)(glyph + (c - start));
            }
        }
        else if (format4 is { } f4)
        {
            var segments = U16(f4 + 6) / 2;
            var ends = f4 + 14;
            var starts = ends + segments * 2 + 2;
            var deltas = starts + segments * 2;
            var rangeOffsets = deltas + segments * 2;
            for (var s = 0; s < segments; s++)
            {
                int start = U16(starts + s * 2), end = U16(ends + s * 2), rangeOffset = U16(rangeOffsets + s * 2);
                var delta = S16(deltas + s * 2);
                for (var c = start; c <= end && c != 0xFFFF; c++)
                {
                    int glyph;
                    if (rangeOffset == 0) glyph = (c + delta) & 0xFFFF;
                    else
                    {
                        var raw = U16(rangeOffsets + s * 2 + rangeOffset + (c - start) * 2);
                        glyph = raw == 0 ? 0 : (raw + delta) & 0xFFFF;
                    }
                    if (glyph != 0 && glyph < GlyphCount) map[c] = glyph;
                }
            }
        }
        else throw new InvalidDataException("A fonte não tem um mapa de caracteres Unicode.");
        return map;
    }

    private string? ReadPostScriptName()
    {
        if (!_tables.TryGetValue("name", out var name)) return null;
        int count = U16(name.Offset + 2), strings = name.Offset + U16(name.Offset + 4);
        for (var i = 0; i < count; i++)
        {
            var record = name.Offset + 6 + i * 12;
            int platform = U16(record), nameId = U16(record + 6), length = U16(record + 8), offset = U16(record + 10);
            if (nameId != 6) continue;
            var text = platform is 0 or 3
                ? Encoding.BigEndianUnicode.GetString(_data, strings + offset, length)
                : Encoding.ASCII.GetString(_data, strings + offset, length);
            var clean = new string(text.Where(c => c is > ' ' and < '\x7f' and not ('[' or ']' or '(' or ')' or '{' or '}' or '<' or '>' or '/' or '%')).ToArray());
            if (clean.Length > 0) return clean;
        }
        return null;
    }

    private ushort U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset));
    private short S16(int offset) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset));
    private uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset));
}
