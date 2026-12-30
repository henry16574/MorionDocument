using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Shared pure-managed serializer for <see cref="PdfObject"/> trees and PDF streams,
/// used across PDF merging, splitting, encryption, and digital signature pipelines.
/// </summary>
internal static class PdfObjectSerializer
{
    public static byte[] SerializeObjectBytes(PdfObject obj)
    {
        var sb = new StringBuilder(128);
        WritePdfObject(sb, obj);
        return PdfWriterEngine.AsciiBytes(sb.ToString());
    }

    public static void WritePdfObject(StringBuilder sb, PdfObject obj)
    {
        switch (obj)
        {
            case PdfNull:
                sb.Append("null");
                break;
            case PdfBool b:
                sb.Append(b.Value ? "true" : "false");
                break;
            case PdfNumber n:
                sb.Append(n.IsInteger
                    ? n.AsLong.ToString(CultureInfo.InvariantCulture)
                    : FormatPdfReal(n.Value));
                break;
            case PdfName nm:
                sb.Append(PdfAcroFormWriter.FormatPdfName(nm.Name));
                break;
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
                for (int i = 0; i < a.Items.Count; i++)
                {
                    sb.Append(' ');
                    WritePdfObject(sb, a.Items[i]);
                }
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
            case PdfStream stm:
                WritePdfObject(sb, stm.Dict);
                break;
        }
    }

    private static string FormatPdfReal(double value) =>
        (!double.IsFinite(value) || value == 0.0)
            ? "0"
            : value.ToString("0.############", CultureInfo.InvariantCulture);

    public static byte[] SerializeStream(PdfDict dict, byte[] rawData)
    {
        var entries = new Dictionary<string, PdfObject>(dict.Entries, StringComparer.Ordinal)
        {
            ["Length"] = new PdfNumber(rawData.Length, IsInteger: true)
        };
        var sb = new StringBuilder(160);
        WritePdfObject(sb, new PdfDict(entries));
        return PdfWriterEngine.BuildStreamObject(sb.ToString(), rawData);
    }

    public static byte[] SerializeStreamFromReader(PdfReaderDocument doc, PdfStream stm, Func<PdfObject, PdfObject>? transform = null)
    {
        var entries = new Dictionary<string, PdfObject>(stm.Dict.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in stm.Dict.Entries)
        {
            entries[kvp.Key] = transform is not null ? transform(kvp.Value) : kvp.Value;
        }

        byte[] data;
        if (!doc.IsEncrypted)
        {
            data = stm.RawData;
        }
        else
        {
            byte[] decoded = doc.GetStreamBytes(stm);
            if (TryFindPassThroughImageFilter(doc, stm.Dict, out string? passThroughFilter, out PdfObject? preservedParms))
            {
                data = decoded;
                entries["Filter"] = new PdfName(passThroughFilter!);
                if (preservedParms is not null)
                    entries["DecodeParms"] = transform is not null ? transform(preservedParms) : preservedParms;
                else
                    entries.Remove("DecodeParms");
            }
            else
            {
                data = PdfWriterEngine.CompressZlib(decoded);
                entries["Filter"] = new PdfName("FlateDecode");
                entries.Remove("DecodeParms");
            }
        }

        entries["Length"] = new PdfNumber(data.Length, IsInteger: true);
        var sb = new StringBuilder(160);
        WritePdfObject(sb, new PdfDict(entries));
        return PdfWriterEngine.BuildStreamObject(sb.ToString(), data);
    }

    private static bool TryFindPassThroughImageFilter(
        PdfReaderDocument doc,
        PdfDict dict,
        out string? filterName,
        out PdfObject? decodeParms)
    {
        filterName = null;
        decodeParms = null;
        if (!dict.TryGet("Filter", out PdfObject? rawFilter))
            return false;

        PdfObject? resolvedFilter = doc.Resolve(rawFilter);
        if (resolvedFilter is PdfName singleName && PdfStreamFilters.IsPassThroughImageFilter(singleName.Name))
        {
            filterName = singleName.Name;
            if (dict.TryGet("DecodeParms", out PdfObject? rawSingleParms) && rawSingleParms is not PdfNull)
                decodeParms = rawSingleParms;
            return true;
        }

        if (resolvedFilter is PdfArray filterArr)
        {
            PdfArray? parmsArr = dict.TryGet("DecodeParms", out PdfObject? rawParms) ? doc.ResolveArray(rawParms) : null;
            for (int i = 0; i < filterArr.Items.Count; i++)
            {
                if (doc.Resolve(filterArr.Items[i]) is PdfName fn && PdfStreamFilters.IsPassThroughImageFilter(fn.Name))
                {
                    filterName = fn.Name;
                    if (parmsArr is not null && i < parmsArr.Items.Count && parmsArr.Items[i] is not PdfNull)
                        decodeParms = parmsArr.Items[i];
                    return true;
                }
            }
        }

        return false;
    }

    public static PdfString CreatePdfTextString(string value)
    {
        foreach (char c in value)
        {
            if (c < 0x20 || c > 0x7E)
            {
                byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(value);
                byte[] withBom = new byte[utf16.Length + 2];
                withBom[0] = 0xFE;
                withBom[1] = 0xFF;
                Buffer.BlockCopy(utf16, 0, withBom, 2, utf16.Length);
                return new PdfString(withBom, IsHex: true);
            }
        }

        return new PdfString(Encoding.Latin1.GetBytes(value), IsHex: false);
    }

    public static bool NeedsHexEncoding(ReadOnlySpan<byte> raw)
    {
        foreach (byte b in raw)
        {
            if (b < 0x20 || b > 0x7E) return true;
        }
        return false;
    }

    public static List<(int Start, List<long> Offsets)> GroupContiguousOffsets(SortedDictionary<int, long> offsets)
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
            else
            {
                cur.Add(kvp.Value);
            }
            prevId = kvp.Key;
        }
        return sections;
    }
}
