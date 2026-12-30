using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Markdown.Core.Rendering;

namespace Morion.Document.Markdown.Reverse;

/// <summary>純託管零反射 PDF <c>/Subtype /Link</c> (<c>/S /URI</c>) 超連結標註座標萃取器。</summary>
internal static partial class PdfToMarkdownConverter
{
    internal readonly record struct PdfPageLinkBox(
        double LeftPt,
        double TopPt,
        double RightPt,
        double BottomPt,
        string Uri);

    [GeneratedRegex(@"(?:^|[\r\n])\s*(?<id>\d+)\s+\d+\s+obj\b", RegexOptions.CultureInvariant)]
    private static partial Regex IndirectObjHeaderRegex();

    [GeneratedRegex(@"/Type\s*/Page(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PageTypeTokenRegex();

    [GeneratedRegex(@"/Type\s*/Catalog(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogTypeTokenRegex();

    [GeneratedRegex(@"/Type\s*/Pages(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PagesTreeTokenRegex();

    [GeneratedRegex(@"/Type\s*/ObjStm(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex ObjStmTokenRegex();

    [GeneratedRegex(@"/Subtype\s*/Link(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex LinkSubtypeRegex();

    [GeneratedRegex(@"/Pages\s+(?<id>\d+)\s+\d+\s+R\b", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogPagesRefRegex();

    [GeneratedRegex(@"/Kids\s*\[(?<kids>[^\]]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex PagesKidsArrayRegex();

    [GeneratedRegex(@"(?<id>\d+)\s+\d+\s+R\b", RegexOptions.CultureInvariant)]
    private static partial Regex IndirectRefRegex();

    [GeneratedRegex(@"/Rect\s*\[\s*(?<x1>[+\-]?\d+(?:\.\d+)?)\s+(?<y1>[+\-]?\d+(?:\.\d+)?)\s+(?<x2>[+\-]?\d+(?:\.\d+)?)\s+(?<y2>[+\-]?\d+(?:\.\d+)?)\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex AnnotRectRegex();

    [GeneratedRegex(@"/N\s+(?<n>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ObjStmCountRegex();

    [GeneratedRegex(@"/First\s+(?<first>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ObjStmFirstRegex();

    private const int MaxDecompressedObjStmBytes = 8 * 1024 * 1024;

    private static string? FindMatchingLinkUri(PdfRenderTextRun run, List<PdfPageLinkBox>? pageLinks)
    {
        if (pageLinks is null || pageLinks.Count == 0)
        {
            return null;
        }

        double cx = (run.LeftPt + run.RightPt) * 0.5;
        double cy = (run.TopPt + run.BottomPt) * 0.5;
        for (int i = 0; i < pageLinks.Count; i++)
        {
            PdfPageLinkBox box = pageLinks[i];
            if (cx >= box.LeftPt - 2.5 && cx <= box.RightPt + 2.5 &&
                cy >= box.TopPt - 2.5 && cy <= box.BottomPt + 2.5)
            {
                return box.Uri;
            }
        }

        return null;
    }

    private static Dictionary<int, List<PdfPageLinkBox>> ExtractPageLinkAnnotations(
        PdfReaderDocument doc,
        byte[] pdfBytes,
        IReadOnlyList<PdfPageRenderScene> scenes)
    {
        var result = new Dictionary<int, List<PdfPageLinkBox>>();
        IReadOnlyList<PdfReaderPage> pages = doc.Pages;
        if (pdfBytes.Length < 32 || pages.Count == 0)
        {
            return result;
        }

        for (int pIdx = 0; pIdx < pages.Count; pIdx++)
        {
            PdfReaderPage page = pages[pIdx];
            IReadOnlyList<PdfLinkAnnotationDefinition> links = page.GetLinkAnnotations();
            if (links.Count == 0) continue;

            double pageHeightPt = pIdx < scenes.Count && scenes[pIdx].HeightPt > 0
                ? scenes[pIdx].HeightPt
                : page.HeightPt;
            if (pageHeightPt <= 0)
                pageHeightPt = 792.0;

            List<PdfPageLinkBox>? boxes = null;
            for (int i = 0; i < links.Count; i++)
            {
                string? uri = links[i].Uri;
                if (string.IsNullOrWhiteSpace(uri) || MarkdownHtmlRenderer.IsDangerousUrl(uri))
                    continue;

                PdfRect r = links[i].Rect;
                double left = Math.Min(r.Left, r.Right);
                double right = Math.Max(r.Left, r.Right);
                double topY = pageHeightPt - r.Top;
                double bottomY = pageHeightPt - r.Bottom;
                boxes ??= new List<PdfPageLinkBox>(links.Count);
                boxes.Add(new PdfPageLinkBox(left, Math.Min(topY, bottomY), right, Math.Max(topY, bottomY), uri));
            }

            if (boxes is { Count: > 0 })
            {
                result[page.PageNumber] = boxes;
            }
        }

        // Only run raw stream fallback when synthetic xref-less PDFs failed structured xref parsing
        if (result.Count == 0 && !doc.HasValidXref && pdfBytes.AsSpan().IndexOf("/URI"u8) >= 0)
        {
            return ExtractPageLinkAnnotations(pdfBytes, pages, scenes);
        }

        return result;
    }

    private static Dictionary<int, List<PdfPageLinkBox>> ExtractPageLinkAnnotations(
        byte[] pdfBytes,
        IReadOnlyList<PdfReaderPage> pages,
        IReadOnlyList<PdfPageRenderScene> scenes)
    {
        var result = new Dictionary<int, List<PdfPageLinkBox>>();
        if (pdfBytes.Length < 32 || pages.Count == 0)
        {
            return result;
        }

        try
        {
            string latin1 = Encoding.Latin1.GetString(pdfBytes);
            Dictionary<int, string> objectBodies = ParsePdfObjects(pdfBytes, latin1);
            if (objectBodies.Count == 0)
            {
                return result;
            }

            List<int> orderedPageIds = ResolvePageObjectOrder(objectBodies);
            int count = Math.Min(pages.Count, orderedPageIds.Count);
            for (int pIdx = 0; pIdx < count; pIdx++)
            {
                int pageObjId = orderedPageIds[pIdx];
                if (!objectBodies.TryGetValue(pageObjId, out string? pageBody))
                {
                    continue;
                }

                double pageHeightPt = pIdx < scenes.Count && scenes[pIdx].HeightPt > 0
                    ? scenes[pIdx].HeightPt
                    : pages[pIdx].HeightPt;
                if (pageHeightPt <= 0)
                {
                    pageHeightPt = 792.0;
                }

                List<PdfPageLinkBox> boxes = ParsePageLinks(pageBody, pageHeightPt, objectBodies);
                if (boxes.Count > 0)
                {
                    result[pages[pIdx].PageNumber] = boxes;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Encrypted or non-standard raw streams gracefully fall back without aborting text/table extraction.
        }

        return result;
    }

    private static Dictionary<int, string> ParsePdfObjects(byte[] pdfBytes, string latin1)
    {
        var objects = new Dictionary<int, string>();
        MatchCollection matches = IndirectObjHeaderRegex().Matches(latin1);
        for (int i = 0; i < matches.Count; i++)
        {
            Match m = matches[i];
            if (!int.TryParse(m.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                continue;
            }

            int bodyStart = m.Index + m.Length;
            int searchLimit = i + 1 < matches.Count ? matches[i + 1].Index : latin1.Length;
            int endObjIdx = latin1.IndexOf("endobj", bodyStart, searchLimit - bodyStart, StringComparison.Ordinal);
            if (endObjIdx < 0)
            {
                endObjIdx = searchLimit;
            }

            string rawBody = latin1[bodyStart..endObjIdx];
            int streamIdx = rawBody.IndexOf("stream", StringComparison.Ordinal);
            string dictPart = streamIdx >= 0 ? rawBody[..streamIdx] : rawBody;
            objects[id] = dictPart;

            if (streamIdx >= 0 && ObjStmTokenRegex().IsMatch(dictPart))
            {
                TryUnpackObjectStream(pdfBytes, latin1, bodyStart + streamIdx, endObjIdx, dictPart, objects);
            }
        }

        return objects;
    }

    private static void TryUnpackObjectStream(
        byte[] pdfBytes,
        string latin1,
        int streamKeywordPos,
        int endObjPos,
        string dictPart,
        Dictionary<int, string> objects)
    {
        Match nMatch = ObjStmCountRegex().Match(dictPart);
        Match fMatch = ObjStmFirstRegex().Match(dictPart);
        if (!nMatch.Success || !fMatch.Success ||
            !int.TryParse(nMatch.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ||
            !int.TryParse(fMatch.Groups["first"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int firstOffset) ||
            count <= 0 || count > 50000 || firstOffset < 0)
        {
            return;
        }

        int dataStart = streamKeywordPos + 6;
        if (dataStart < endObjPos && latin1[dataStart] == '\r') dataStart++;
        if (dataStart < endObjPos && latin1[dataStart] == '\n') dataStart++;

        int endStreamIdx = latin1.IndexOf("endstream", dataStart, endObjPos - dataStart, StringComparison.Ordinal);
        if (endStreamIdx <= dataStart)
        {
            return;
        }

        int dataLen = endStreamIdx - dataStart;
        while (dataLen > 0 && pdfBytes[dataStart + dataLen - 1] is (byte)'\r' or (byte)'\n')
        {
            dataLen--;
        }

        if (dataLen <= 2)
        {
            return;
        }

        byte[] decompressed;
        using (var src = new MemoryStream(pdfBytes, dataStart, dataLen, writable: false))
        using (var zlib = new ZLibStream(src, CompressionMode.Decompress))
        using (var dst = new MemoryStream())
        {
            byte[] buf = new byte[8192];
            int total = 0;
            int read;
            while ((read = zlib.Read(buf, 0, buf.Length)) > 0)
            {
                total += read;
                if (total > MaxDecompressedObjStmBytes)
                {
                    return;
                }
                dst.Write(buf, 0, read);
            }
            decompressed = dst.ToArray();
        }

        if (firstOffset > decompressed.Length)
        {
            return;
        }

        string unpacked = Encoding.Latin1.GetString(decompressed);
        ReadOnlySpan<char> headerSpan = unpacked.AsSpan(0, firstOffset);
        var entries = new List<(int Id, int RelOffset)>(count);
        int pos = 0;
        while (pos < headerSpan.Length && entries.Count < count)
        {
            while (pos < headerSpan.Length && char.IsWhiteSpace(headerSpan[pos])) pos++;
            int idStart = pos;
            while (pos < headerSpan.Length && char.IsAsciiDigit(headerSpan[pos])) pos++;
            if (pos == idStart) break;
            if (!int.TryParse(headerSpan[idStart..pos], NumberStyles.Integer, CultureInfo.InvariantCulture, out int objId)) break;

            while (pos < headerSpan.Length && char.IsWhiteSpace(headerSpan[pos])) pos++;
            int offStart = pos;
            while (pos < headerSpan.Length && char.IsAsciiDigit(headerSpan[pos])) pos++;
            if (pos == offStart) break;
            if (!int.TryParse(headerSpan[offStart..pos], NumberStyles.Integer, CultureInfo.InvariantCulture, out int relOff)) break;

            entries.Add((objId, relOff));
        }

        for (int i = 0; i < entries.Count; i++)
        {
            int start = firstOffset + entries[i].RelOffset;
            int end = i + 1 < entries.Count ? firstOffset + entries[i + 1].RelOffset : unpacked.Length;
            if (start >= 0 && start < unpacked.Length && end >= start && end <= unpacked.Length)
            {
                objects.TryAdd(entries[i].Id, unpacked[start..end]);
            }
        }
    }

    private static List<int> ResolvePageObjectOrder(Dictionary<int, string> objectBodies)
    {
        var ordered = new List<int>();
        int rootPagesId = -1;
        foreach (KeyValuePair<int, string> kvp in objectBodies)
        {
            if (CatalogTypeTokenRegex().IsMatch(kvp.Value))
            {
                Match pm = CatalogPagesRefRegex().Match(kvp.Value);
                if (pm.Success && int.TryParse(pm.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid))
                {
                    rootPagesId = pid;
                    break;
                }
            }
        }

        if (rootPagesId > 0)
        {
            var visited = new HashSet<int>();
            WalkPagesTree(rootPagesId, objectBodies, visited, ordered);
            if (ordered.Count > 0)
            {
                return ordered;
            }
        }

        foreach (KeyValuePair<int, string> kvp in objectBodies)
        {
            if (PageTypeTokenRegex().IsMatch(kvp.Value))
            {
                ordered.Add(kvp.Key);
            }
        }
        ordered.Sort();
        return ordered;
    }

    private static void WalkPagesTree(
        int nodeId,
        Dictionary<int, string> objectBodies,
        HashSet<int> visited,
        List<int> orderedPages)
    {
        if (!visited.Add(nodeId) || !objectBodies.TryGetValue(nodeId, out string? body))
        {
            return;
        }

        if (PageTypeTokenRegex().IsMatch(body))
        {
            orderedPages.Add(nodeId);
            return;
        }

        if (!PagesTreeTokenRegex().IsMatch(body))
        {
            return;
        }

        Match kidsMatch = PagesKidsArrayRegex().Match(body);
        if (!kidsMatch.Success)
        {
            return;
        }

        foreach (Match rm in IndirectRefRegex().Matches(kidsMatch.Groups["kids"].Value))
        {
            if (int.TryParse(rm.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int childId))
            {
                WalkPagesTree(childId, objectBodies, visited, orderedPages);
            }
        }
    }

    private static List<PdfPageLinkBox> ParsePageLinks(
        string pageBody,
        double pageHeightPt,
        Dictionary<int, string> objectBodies)
    {
        var boxes = new List<PdfPageLinkBox>();
        int annotsIdx = pageBody.IndexOf("/Annots", StringComparison.Ordinal);
        if (annotsIdx < 0)
        {
            return boxes;
        }

        string tail = pageBody[(annotsIdx + 7)..].TrimStart();
        string annotsContent;
        if (tail.StartsWith('['))
        {
            annotsContent = ExtractBalancedBracketContent(tail);
        }
        else
        {
            Match indirectArr = IndirectRefRegex().Match(tail);
            if (!indirectArr.Success ||
                !int.TryParse(indirectArr.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int arrId) ||
                !objectBodies.TryGetValue(arrId, out string? resolvedArr))
            {
                return boxes;
            }
            annotsContent = resolvedArr;
        }

        foreach (Match rm in IndirectRefRegex().Matches(annotsContent))
        {
            if (int.TryParse(rm.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int annotId) &&
                objectBodies.TryGetValue(annotId, out string? annotDict))
            {
                TryAddLinkBox(annotDict, pageHeightPt, objectBodies, boxes);
            }
        }

        if (annotsContent.Contains("/Subtype", StringComparison.Ordinal))
        {
            TryAddLinkBox(annotsContent, pageHeightPt, objectBodies, boxes);
        }

        return boxes;
    }

    private static string ExtractBalancedBracketContent(string text)
    {
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return text[1..i];
                }
            }
        }

        return text;
    }

    private static void TryAddLinkBox(
        string annotDict,
        double pageHeightPt,
        Dictionary<int, string> objectBodies,
        List<PdfPageLinkBox> boxes)
    {
        if (!LinkSubtypeRegex().IsMatch(annotDict))
        {
            return;
        }

        Match rectMatch = AnnotRectRegex().Match(annotDict);
        if (!rectMatch.Success ||
            !double.TryParse(rectMatch.Groups["x1"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x1) ||
            !double.TryParse(rectMatch.Groups["y1"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double y1) ||
            !double.TryParse(rectMatch.Groups["x2"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x2) ||
            !double.TryParse(rectMatch.Groups["y2"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double y2))
        {
            return;
        }

        string actionSearchSource = annotDict;
        int actionKeyIdx = annotDict.IndexOf("/A", StringComparison.Ordinal);
        if (actionKeyIdx >= 0 && !annotDict.Contains("/URI", StringComparison.Ordinal))
        {
            Match actionRef = IndirectRefRegex().Match(annotDict[(actionKeyIdx + 2)..]);
            if (actionRef.Success &&
                int.TryParse(actionRef.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int actionId) &&
                objectBodies.TryGetValue(actionId, out string? actionDict))
            {
                actionSearchSource = actionDict;
            }
        }

        string? uri = ExtractUriValue(actionSearchSource);
        if (string.IsNullOrWhiteSpace(uri) || MarkdownHtmlRenderer.IsDangerousUrl(uri))
        {
            return;
        }

        double left = Math.Min(x1, x2);
        double right = Math.Max(x1, x2);
        double bottomPdf = Math.Min(y1, y2);
        double topPdf = Math.Max(y1, y2);
        double topPt = pageHeightPt - topPdf;
        double bottomPt = pageHeightPt - bottomPdf;

        boxes.Add(new PdfPageLinkBox(left, topPt, right, bottomPt, uri));
    }

    private static string? ExtractUriValue(string dictText)
    {
        int searchFrom = 0;
        while (searchFrom < dictText.Length)
        {
            int idx = dictText.IndexOf("/URI", searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                return null;
            }

            int pos = idx + 4;
            if (pos < dictText.Length && char.IsAsciiLetterOrDigit(dictText[pos]))
            {
                searchFrom = pos;
                continue;
            }

            while (pos < dictText.Length && char.IsWhiteSpace(dictText[pos]))
            {
                pos++;
            }

            if (pos >= dictText.Length)
            {
                return null;
            }

            if (dictText[pos] == '(')
            {
                return DecodePdfLiteralString(dictText, pos);
            }

            if (dictText[pos] == '<' && (pos + 1 >= dictText.Length || dictText[pos + 1] != '<'))
            {
                return DecodePdfHexString(dictText, pos);
            }

            searchFrom = pos;
        }

        return null;
    }

    private static string DecodePdfLiteralString(string text, int openParenIndex)
    {
        var bytes = new List<byte>(64);
        int depth = 1;
        int i = openParenIndex + 1;
        while (i < text.Length && depth > 0)
        {
            char c = text[i];
            if (c == '\\')
            {
                i++;
                if (i >= text.Length) break;
                char esc = text[i];
                if (esc is >= '0' and <= '7')
                {
                    int oct = esc - '0';
                    int digits = 1;
                    while (digits < 3 && i + 1 < text.Length && text[i + 1] is >= '0' and <= '7')
                    {
                        i++;
                        oct = (oct * 8) + (text[i] - '0');
                        digits++;
                    }
                    bytes.Add((byte)(oct & 0xFF));
                }
                else
                {
                    switch (esc)
                    {
                        case 'n': bytes.Add((byte)'\n'); break;
                        case 'r': bytes.Add((byte)'\r'); break;
                        case 't': bytes.Add((byte)'\t'); break;
                        case 'b': bytes.Add((byte)'\b'); break;
                        case 'f': bytes.Add((byte)'\f'); break;
                        case '\r':
                            if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                            break;
                        case '\n':
                            break;
                        default:
                            bytes.Add((byte)esc);
                            break;
                    }
                }
            }
            else if (c == '(')
            {
                depth++;
                bytes.Add((byte)'(');
            }
            else if (c == ')')
            {
                depth--;
                if (depth > 0) bytes.Add((byte)')');
            }
            else
            {
                bytes.Add((byte)c);
            }
            i++;
        }

        return DecodePdfStringBytes(bytes.ToArray());
    }

    private static string DecodePdfHexString(string text, int openAngleIndex)
    {
        var bytes = new List<byte>(32);
        int hi = -1;
        for (int i = openAngleIndex + 1; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '>') break;
            if (char.IsWhiteSpace(c)) continue;
            int nibble = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'F' => c - 'A' + 10,
                >= 'a' and <= 'f' => c - 'a' + 10,
                _ => -1
            };
            if (nibble < 0) break;
            if (hi < 0) hi = nibble;
            else
            {
                bytes.Add((byte)((hi << 4) | nibble));
                hi = -1;
            }
        }

        if (hi >= 0)
        {
            bytes.Add((byte)(hi << 4));
        }

        return DecodePdfStringBytes(bytes.ToArray());
    }

    private static string DecodePdfStringBytes(byte[] raw)
    {
        if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
        }

        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
        }

        return Encoding.UTF8.GetString(raw);
    }
}
