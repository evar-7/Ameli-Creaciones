using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Ameli.Api.Application;

// Self-contained PDF export with an embedded Unicode TrueType font. It runs on Windows and Linux.
// Records wrap vertically, rather than squeezing or clipping wide report columns.
internal static class UnicodeReportPdf
{
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
    public static byte[] Write(string[] metadata, IReadOnlyList<ReportTable> tables)
    {
        using var resource = typeof(UnicodeReportPdf).Assembly.GetManifestResourceStream("Ameli.Api.Resources.DejaVuSans.ttf")
            ?? throw new InvalidOperationException("No se encontró la fuente de exportación.");
        using var fontBuffer = new MemoryStream(); resource.CopyTo(fontBuffer);
        var font = new Font(fontBuffer.ToArray());
        var glyphs = new Dictionary<int, (int Cid, int Glyph)>();
        string Encode(string value)
        {
            var result = new StringBuilder();
            foreach (var rune in value.EnumerateRunes())
            {
                if (!glyphs.TryGetValue(rune.Value, out var glyph))
                    glyphs[rune.Value] = glyph = (glyphs.Count + 1, font.Glyph(rune.Value));
                result.Append(glyph.Cid.ToString("X4", CultureInfo.InvariantCulture));
            }
            return result.ToString();
        }
        IEnumerable<string> Wrap(string value)
        {
            foreach (var paragraph in value.Replace("\r", "").Split('\n'))
            {
                var line = new StringBuilder(); decimal width = 0;
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var wordWidth = word.EnumerateRunes().Sum(r => (decimal)font.Width(font.Glyph(r.Value))) * 9m / 1000;
                    if (line.Length > 0 && width + wordWidth + 4 > 764) { yield return line.ToString(); line.Clear(); width = 0; }
                    foreach (var rune in word.EnumerateRunes())
                    {
                        var rw = font.Width(font.Glyph(rune.Value)) * 9m / 1000;
                        if (width + rw > 764) { yield return line.ToString(); line.Clear(); width = 0; }
                        line.Append(rune.ToString()); width += rw;
                    }
                    line.Append(' '); width += font.Width(font.Glyph(32)) * 9m / 1000;
                }
                yield return line.ToString().TrimEnd();
            }
        }
        var content = new List<(string Section, string Line)>();
        foreach (var line in metadata.Skip(2).SelectMany(Wrap)) content.Add(("Información del reporte", line));
        foreach (var table in tables)
        {
            content.Add((table.Title, "")); content.Add((table.Title, table.Title));
            if (table.Rows.Count == 0) content.Add((table.Title, "Sin registros para los filtros seleccionados."));
            foreach (var row in table.Rows)
            {
                foreach (var line in Wrap(string.Join(" | ", table.Columns.Select((col, i) => col + ": " + AnalyticsReportWriter.Format(row.ElementAtOrDefault(i))))))
                    content.Add((table.Title, line));
                content.Add((table.Title, ""));
            }
        }
        var pages = content.Chunk(32).ToArray();
        var objects = new List<byte[]>();
        void Obj(string s) => objects.Add(Ascii(s));
        byte[] Stream(byte[] value, string attributes = "")
        {
            using var output = new MemoryStream();
            output.Write(Ascii($"<< /Length {value.Length} {attributes} >>\nstream\n")); output.Write(value); output.Write(Ascii("\nendstream"));
            return output.ToArray();
        }
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj($"<< /Type /Pages /Count {pages.Length} /Kids [{string.Join(' ', Enumerable.Range(0, pages.Length).Select(i => $"{9 + i * 2} 0 R"))}] >>");
        // Font objects are filled after encoding page text so every used character has a ToUnicode mapping.
        for (var i = 0; i < 6; i++) objects.Add([]);
        for (var i = 0; i < pages.Length; i++)
        {
            var commands = new StringBuilder();
            void Text(string text, int y, int size = 9) => commands.Append($"BT /F1 {size} Tf 1 0 0 1 38 {y} Tm <{Encode(text)}> Tj ET\n");
            Text(metadata[0], 558, 13); Text(metadata[1], 540);
            Text($"{pages[i][0].Section} · Actualizado {metadata[5].Replace("Actualizado: ", "")}", 522);
            for (var row = 0; row < pages[i].Length; row++) Text(pages[i][row].Line, 496 - row * 14);
            Text($"Página {i + 1} de {pages.Length} · Ameli · Importes en CRC", 26);
            Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /Font << /F1 3 0 R >> >> /Contents {10 + i * 2} 0 R >>");
            objects.Add(Stream(Ascii(commands.ToString())));
        }
        objects[2] = Ascii("<< /Type /Font /Subtype /Type0 /BaseFont /DejaVuSans /Encoding /Identity-H /DescendantFonts [4 0 R] /ToUnicode 7 0 R >>");
        var widths = string.Join(' ', glyphs.Values.OrderBy(x => x.Cid).Select(x => font.Width(x.Glyph)));
        objects[3] = Ascii($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /DejaVuSans /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor 5 0 R /CIDToGIDMap 8 0 R /DW 600 /W [1 [{widths}]] >>");
        objects[4] = Ascii("<< /Type /FontDescriptor /FontName /DejaVuSans /Flags 32 /FontBBox [-1100 -500 2000 1400] /ItalicAngle 0 /Ascent 1000 /Descent -300 /CapHeight 730 /StemV 80 /FontFile2 6 0 R >>");
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true)) z.Write(font.Bytes);
        objects[5] = Stream(compressed.ToArray(), $"/Filter /FlateDecode /Length1 {font.Bytes.Length}");
        var cmap = new StringBuilder("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def /CMapName /AmeliUnicode def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
        foreach (var batch in glyphs.Chunk(100))
        {
            cmap.Append(batch.Length).Append(" beginbfchar\n");
            foreach (var (code, mapping) in batch)
                cmap.Append('<').Append(mapping.Cid.ToString("X4", CultureInfo.InvariantCulture)).Append("> <")
                    .Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(code)))).Append(">\n");
            cmap.Append("endbfchar\n");
        }
        cmap.Append("endcmap CMapName currentdict /CMap defineresource pop end end");
        objects[6] = Stream(Ascii(cmap.ToString()));
        var gidMap = new byte[(glyphs.Count + 1) * 2];
        foreach (var g in glyphs.Values) BinaryPrimitives.WriteUInt16BigEndian(gidMap.AsSpan(g.Cid * 2, 2), (ushort)g.Glyph);
        objects[7] = Stream(gidMap);
        using var pdf = new MemoryStream(); pdf.Write(Encoding.Latin1.GetBytes("%PDF-1.7\n%âãÏÓ\n"));
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Count; i++)
        { offsets.Add(pdf.Position); pdf.Write(Ascii($"{i + 1} 0 obj\n")); pdf.Write(objects[i]); pdf.Write(Ascii("\nendobj\n")); }
        var xref = pdf.Position;
        pdf.Write(Ascii($"xref\n0 {offsets.Count}\n0000000000 65535 f \n"));
        foreach (var offset in offsets.Skip(1)) pdf.Write(Ascii(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n"));
        pdf.Write(Ascii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return pdf.ToArray();
    }

    private sealed class Font
    {
        public byte[] Bytes { get; }
        private readonly Dictionary<string, int> tables = [];
        private readonly int cmap, units, metricCount;
        private int U16(int p) => BinaryPrimitives.ReadUInt16BigEndian(Bytes.AsSpan(p, 2));
        private int U32(int p) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(Bytes.AsSpan(p, 4)));
        public Font(byte[] data)
        {
            Bytes = data;
            for (var i = 0; i < U16(4); i++)
            { var p = 12 + i * 16; tables[Encoding.ASCII.GetString(data, p, 4)] = U32(p + 8); }
            units = U16(tables["head"] + 18); metricCount = U16(tables["hhea"] + 34);
            var map = tables["cmap"];
            for (var i = 0; i < U16(map + 2); i++)
            {
                var p = map + 4 + i * 8; var sub = map + U32(p + 4);
                if (U16(sub) == 12) { cmap = sub; break; }
                if (U16(sub) == 4) cmap = sub;
            }
            if (cmap == 0) throw new InvalidOperationException("La fuente no contiene un mapa Unicode compatible.");
        }
        public int Width(int glyph) => U16(tables["hmtx"] + Math.Min(glyph, metricCount - 1) * 4) * 1000 / units;
        public int Glyph(int code)
        {
            if (U16(cmap) == 12)
            {
                for (var i = 0; i < U32(cmap + 12); i++)
                {
                    var p = cmap + 16 + i * 12; var first = U32(p); var last = U32(p + 4);
                    if (code >= first && code <= last) return U32(p + 8) + code - first;
                }
                return 0;
            }
            var n = U16(cmap + 6) / 2;
            for (var i = 0; i < n; i++)
            {
                var end = U16(cmap + 14 + i * 2); var start = U16(cmap + 16 + n * 2 + i * 2);
                if (code < start || code > end) continue;
                var delta = U16(cmap + 16 + n * 4 + i * 2); var pos = cmap + 16 + n * 6 + i * 2; var offset = U16(pos);
                if (offset == 0) return (code + delta) & 0xffff;
                var glyph = U16(pos + offset + (code - start) * 2);
                return glyph == 0 ? 0 : (glyph + delta) & 0xffff;
            }
            return 0;
        }
    }
}
