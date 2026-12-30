using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

public static partial class PdfAcroFormFiller
{
    private static string EmitUpdateFontResources(
        PdfEmbeddedFontManager fontMgr, SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        int f1Id = nextId++, f2Id = nextId++, f3Id = nextId++, f4Id = nextId++, f4CidId = nextId++, f4DescId = nextId++, f4ToUniId = nextId++;
        objects[f1Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        objects[f2Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        objects[f3Id] = PdfWriterEngine.AsciiBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
        byte[] f4Cmap = PdfWriterEngine.CompressZlib(PdfEmbeddedFontManager.BuildUniCnsToUnicodeCMap());
        objects[f4ToUniId] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {f4Cmap.Length} >>"), f4Cmap);
        objects[f4Id] = PdfWriterEngine.AsciiBytes(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /Font /Subtype /Type0 /BaseFont /MSung-Light /Encoding /UniCNS-UTF16-H /DescendantFonts [ {f4CidId} 0 R ] /ToUnicode {f4ToUniId} 0 R >>"));
        objects[f4CidId] = PdfWriterEngine.AsciiBytes(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /Font /Subtype /CIDFontType0 /BaseFont /MSung-Light /CIDSystemInfo << /Registry (Adobe) /Ordering (CNS1) /Supplement 0 >> /FontDescriptor {f4DescId} 0 R /DW 1000 >>"));
        objects[f4DescId] = PdfWriterEngine.AsciiBytes(
            "<< /Type /FontDescriptor /FontName /MSung-Light /Flags 4 /FontBBox [-250 -250 1000 900] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 700 /StemV 80 >>");

        int? f5Id = null;
        if (fontMgr.HasEmbeddedFont && fontMgr.HasUsedGlyphs)
        {
            f5Id = nextId++;
            PdfWriterEngine.EmitEmbeddedFontObjects(fontMgr, f5Id.Value, objects, ref nextId);
        }

        return PdfAcroFormWriter.BuildFontResourceDict(f1Id, f2Id, f3Id, f4Id, f5Id);
    }

    private static bool TryResolveValue(PdfFormFieldDefinition field, IReadOnlyDictionary<string, string?> values, out string? value)
    {
        if (values.TryGetValue(field.FullName, out value)) return true;
        if (!string.Equals(field.Name, field.FullName, StringComparison.Ordinal) && values.TryGetValue(field.Name, out value)) return true;
        value = null;
        return false;
    }

    private static void AddOverlay(Dictionary<int, List<(PdfRect, string)>> map, int pageIndex, PdfRect rect, string content)
    {
        if (!map.TryGetValue(pageIndex, out List<(PdfRect, string)>? list))
        {
            list = [];
            map[pageIndex] = list;
        }
        list.Add((rect, content));
    }

    private static void UpdateDictObject(
        PdfReaderDocument doc, int objNum, SortedDictionary<int, byte[]> updates, Action<Dictionary<string, PdfObject>> mutate)
    {
        PdfDict existing = doc.ResolveObject(objNum) as PdfDict ?? PdfDict.Empty;
        var dict = new Dictionary<string, PdfObject>(existing.Entries, StringComparer.Ordinal);
        mutate(dict);
        updates[objNum] = SerializeObjectBytes(new PdfDict(dict));
    }

    private static PdfString CreatePdfString(string value)
    {
        foreach (char c in value)
        {
            if (c < 0x20 || c > 0x7E)
            {
                byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(value);
                byte[] withBom = new byte[utf16.Length + 2];
                withBom[0] = 0xFE; withBom[1] = 0xFF;
                Buffer.BlockCopy(utf16, 0, withBom, 2, utf16.Length);
                return new PdfString(withBom, IsHex: true);
            }
        }
        return new PdfString(Encoding.Latin1.GetBytes(value), IsHex: false);
    }

    private static byte[] SerializeStream(PdfReaderDocument doc, PdfStream stm) =>
        PdfObjectSerializer.SerializeStreamFromReader(doc, stm);

    private static byte[] SerializeObjectBytes(PdfObject obj)
    {
        var sb = new StringBuilder();
        WritePdfObject(sb, obj);
        return PdfWriterEngine.AsciiBytes(sb.ToString());
    }

    private static void WritePdfObject(StringBuilder sb, PdfObject obj)
    {
        switch (obj)
        {
            case PdfNull: sb.Append("null"); break;
            case PdfBool b: sb.Append(b.Value ? "true" : "false"); break;
            case PdfNumber n:
                sb.Append(n.IsInteger
                    ? n.AsLong.ToString(CultureInfo.InvariantCulture)
                    : FormatPdfReal(n.Value));
                break;
            case PdfName nm: sb.Append(PdfAcroFormWriter.FormatPdfName(nm.Name)); break;
            case PdfString s:
                if (s.IsHex || NeedsHexEncoding(s.RawBytes))
                    sb.Append('<').Append(Convert.ToHexString(s.RawBytes)).Append('>');
                else
                    sb.Append('(').Append(PdfWriterEngine.EscapePdfLiteral(Encoding.Latin1.GetString(s.RawBytes))).Append(')');
                break;
            case PdfIndirectRef r:
                sb.Append(CultureInfo.InvariantCulture, $"{r.ObjectNumber} {r.GenerationNumber} R");
                break;
            case PdfArray a:
                sb.Append('[');
                foreach (PdfObject item in a.Items) { sb.Append(' '); WritePdfObject(sb, item); }
                sb.Append(" ]");
                break;
            case PdfDict d:
                sb.Append("<<");
                foreach (KeyValuePair<string, PdfObject> kvp in d.Entries)
                {
                    sb.Append(' ').Append(PdfAcroFormWriter.FormatPdfName(kvp.Key)).Append(' ');
                    WritePdfObject(sb, kvp.Value);
                }
                sb.Append(" >>");
                break;
        }
    }

    private static string FormatPdfReal(double value)
    {
        if (!double.IsFinite(value) || value == 0.0) return "0";
        return value.ToString("0.############", CultureInfo.InvariantCulture);
    }

    private static bool NeedsHexEncoding(byte[] raw)
    {
        foreach (byte b in raw)
            if (b < 0x20 || b > 0x7E) return true;
        return false;
    }

    private static List<(int Start, List<long> Offsets)> GroupContiguous(SortedDictionary<int, long> offsets)
    {
        var sections = new List<(int Start, List<long> Offsets)>();
        int prevId = -2;
        List<long>? cur = null;
        foreach (KeyValuePair<int, long> kvp in offsets)
        {
            if (cur is null || kvp.Key != prevId + 1)
            {
                cur = [kvp.Value];
                sections.Add((kvp.Key, cur));
            }
            else cur.Add(kvp.Value);
            prevId = kvp.Key;
        }
        return sections;
    }
}
