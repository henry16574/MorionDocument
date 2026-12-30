using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Morion.Document.Pdf;

internal static partial class PdfPageLayoutExtractor
{
    private sealed class DocFontMetadataCache
    {
        public readonly Lock SyncLock = new();
        public readonly Dictionary<PdfDict, FontMetadata> ByFontDict = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<PdfDict, Dictionary<string, FontMetadata>> ByFontTable = new(ReferenceEqualityComparer.Instance);
    }

    private static readonly ConditionalWeakTable<PdfReaderDocument, DocFontMetadataCache> FontMetadataCaches = new();
    private static readonly Dictionary<string, FontMetadata> EmptyFontMetaMap = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (double? FillAlpha, double? StrokeAlpha)> EmptyExtGStateMap = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> EmptyOcgPropsMap = new(StringComparer.Ordinal);
    private static void PopulateFromFallbackWordAndImageApi(ExtractionContext ctx)
    {
        foreach (PdfExtractedWord word in ctx.Page.GetWords())
        {
            if (string.IsNullOrWhiteSpace(word.Text)) continue;
            double top = Math.Max(0.0, ctx.Page.HeightPt - word.BoundingBox.Top);
            double bottom = Math.Max(top + word.FontSizePt * 0.8, ctx.Page.HeightPt - word.BoundingBox.Bottom);
            double baseline = Math.Max(top + word.FontSizePt * 0.7, ctx.Page.HeightPt - word.BoundingBox.Bottom);
            ctx.Runs.Add(new PdfLayoutTextRun(
                word.Text,
                word.BoundingBox.Left,
                top,
                word.BoundingBox.Right,
                bottom,
                baseline,
                word.FontSizePt,
                IsBold: false,
                IsItalic: false,
                IsMonospace: false,
                ColorHex: "242424",
                FontName: "Helvetica",
                Opacity: 1.0,
                RotationDegrees: 0.0,
                DrawOrder: ++ctx.DrawOrder));
        }

        foreach (PdfExtractedImage img in ctx.Page.GetImages())
        {
            if (!TryEncodeImageForOoxml(img, out byte[] encoded, out OoxmlImageInfo info)) continue;
            bool hasExplicit = img.BoundingBox.Width > 1.0 && img.BoundingBox.Height > 1.0;
            double top = hasExplicit ? Math.Max(0.0, ctx.Page.HeightPt - img.BoundingBox.Top) : 0.0;
            ctx.Images.Add(new PdfLayoutImage(
                encoded,
                info,
                hasExplicit ? img.BoundingBox.Left : 0.0,
                top,
                hasExplicit ? img.BoundingBox.Width : Math.Min(ctx.Page.WidthPt * 0.8, info.WidthPx * 0.75),
                hasExplicit ? img.BoundingBox.Height : Math.Min(ctx.Page.HeightPt * 0.6, info.HeightPx * 0.75),
                hasExplicit,
                1.0,
                ++ctx.DrawOrder));
        }
    }

    private static void ExtractBackgroundElements(
        double pageW,
        double pageH,
        List<PdfLayoutRect> rects,
        List<PdfLayoutImage> images,
        List<PdfLayoutTextRun> runs,
        out string? bgColorHex,
        out string? bgGradEndHex,
        out double bgGradAngle,
        out PdfLayoutImage? bgImage)
    {
        bgColorHex = null;
        bgGradEndHex = null;
        bgGradAngle = 0.0;
        bgImage = null;

        int firstTextOrder = runs.Count > 0 ? runs[0].DrawOrder : int.MaxValue;

        for (int i = 0; i < images.Count; i++)
        {
            PdfLayoutImage img = images[i];
            if (img.DrawOrder < firstTextOrder &&
                img.LeftPt <= 4.0 && img.TopPt <= 4.0 &&
                img.WidthPt >= pageW * 0.92 && img.HeightPt >= pageH * 0.85)
            {
                bgImage = img;
                images.RemoveAt(i);
                break;
            }
        }

        if (TryCollapseGradientBands(pageW, pageH, rects, firstTextOrder, out string? gStart, out string? gEnd, out double gAngle))
        {
            bgColorHex = gStart;
            bgGradEndHex = gEnd;
            bgGradAngle = gAngle;
            return;
        }

        for (int i = rects.Count - 1; i >= 0; i--)
        {
            PdfLayoutRect r = rects[i];
            if (r.DrawOrder < firstTextOrder &&
                r.FillColorHex is not null && r.StrokeColorHex is null &&
                r.LeftPt <= 4.0 && r.TopPt <= 4.0 &&
                r.WidthPt >= pageW * 0.94 && r.HeightPt >= pageH * 0.85)
            {
                bgColorHex ??= r.FillColorHex;
                rects.RemoveAt(i);
            }
        }
    }

    private static bool TryCollapseGradientBands(
        double pageW,
        double pageH,
        List<PdfLayoutRect> rects,
        int firstTextOrder,
        out string? startHex,
        out string? endHex,
        out double angleDeg)
    {
        startHex = null;
        endHex = null;
        angleDeg = 0.0;
        if (rects.Count < 8) return false;

        var horizBands = new List<int>();
        var vertBands = new List<int>();
        for (int i = 0; i < rects.Count; i++)
        {
            PdfLayoutRect r = rects[i];
            if (r.DrawOrder >= firstTextOrder) break;
            if (r.FillColorHex is null || r.StrokeColorHex is not null || r.CornerRadiusPt > 0.5) continue;

            if (r.TopPt <= 3.0 && r.HeightPt >= pageH * 0.85 && r.WidthPt <= pageW * 0.25)
                horizBands.Add(i);
            else if (r.LeftPt <= 3.0 && r.WidthPt >= pageW * 0.94 && r.HeightPt <= pageH * 0.25)
                vertBands.Add(i);
        }

        if (horizBands.Count >= 8 && IsContiguousSpan(rects, horizBands, horizontal: true, pageW))
        {
            startHex = rects[horizBands[0]].FillColorHex;
            endHex = rects[horizBands[^1]].FillColorHex;
            angleDeg = 0.0;
            RemoveIndicesDescending(rects, horizBands);
            return true;
        }

        if (vertBands.Count >= 8 && IsContiguousSpan(rects, vertBands, horizontal: false, pageH))
        {
            startHex = rects[vertBands[0]].FillColorHex;
            endHex = rects[vertBands[^1]].FillColorHex;
            angleDeg = 90.0;
            RemoveIndicesDescending(rects, vertBands);
            return true;
        }

        return false;
    }

    private static bool IsContiguousSpan(List<PdfLayoutRect> rects, List<int> indices, bool horizontal, double totalExtent)
    {
        double start = horizontal ? rects[indices[0]].LeftPt : rects[indices[0]].TopPt;
        double coveredEnd = horizontal ? rects[indices[0]].RightPt : rects[indices[0]].BottomPt;
        if (start > 4.0) return false;

        for (int i = 1; i < indices.Count; i++)
        {
            PdfLayoutRect r = rects[indices[i]];
            double s = horizontal ? r.LeftPt : r.TopPt;
            double e = horizontal ? r.RightPt : r.BottomPt;
            if (s > coveredEnd + 2.5) return false;
            if (e > coveredEnd) coveredEnd = e;
        }

        return coveredEnd >= totalExtent * 0.90;
    }

    private static void RemoveIndicesDescending(List<PdfLayoutRect> rects, List<int> indices)
    {
        for (int i = indices.Count - 1; i >= 0; i--)
        {
            rects.RemoveAt(indices[i]);
        }
    }

    private static List<PdfLayoutLine> BuildVisualLines(
        List<PdfLayoutTextRun> runs,
        List<PdfLayoutRect> rects,
        double pageW)
    {
        var result = new List<PdfLayoutLine>();
        if (runs.Count == 0) return result;

        var activeRuns = new List<PdfLayoutTextRun>(runs.Count);
        foreach (PdfLayoutTextRun r in CollectionsMarshal.AsSpan(runs))
        {
            if (r.IsLikelyWatermark) continue;
            if (string.IsNullOrWhiteSpace(OoxmlXmlSecurity.StripInvalidXmlChars(r.Text))) continue;
            activeRuns.Add(r);
        }

        if (activeRuns.Count == 0) return result;

        var baselineGroups = new List<List<PdfLayoutTextRun>>();
        foreach (PdfLayoutTextRun r in CollectionsMarshal.AsSpan(activeRuns))
        {
            double tol = Math.Max(2.2, r.FontSizePt * 0.35);
            List<PdfLayoutTextRun>? match = null;
            for (int i = baselineGroups.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(baselineGroups[i][0].BaselineTopDownPt - r.BaselineTopDownPt) <= tol)
                {
                    match = baselineGroups[i];
                    break;
                }
            }

            if (match is null) baselineGroups.Add([r]);
            else match.Add(r);
        }

        ReadOnlySpan<PdfLayoutRect> rectSpan = CollectionsMarshal.AsSpan(rects);
        foreach (List<PdfLayoutTextRun> group in baselineGroups)
        {
            group.Sort(static (a, b) =>
            {
                int c = a.LeftPt.CompareTo(b.LeftPt);
                return c != 0 ? c : a.DrawOrder.CompareTo(b.DrawOrder);
            });

            var deduped = new List<PdfLayoutTextRun>(group.Count);
            foreach (PdfLayoutTextRun r in CollectionsMarshal.AsSpan(group))
            {
                if (deduped.Count > 0)
                {
                    PdfLayoutTextRun prev = deduped[^1];
                    if (string.Equals(prev.Text, r.Text, StringComparison.Ordinal) &&
                        Math.Abs(prev.LeftPt - r.LeftPt) < 1.5 &&
                        Math.Abs(prev.BaselineTopDownPt - r.BaselineTopDownPt) < 1.5)
                    {
                        deduped[^1] = prev with { IsBold = true };
                        continue;
                    }
                }
                deduped.Add(r);
            }

            var currentSegment = new List<PdfLayoutTextRun>(deduped.Count);
            int currentContainer = -1;
            for (int i = 0; i < deduped.Count; i++)
            {
                PdfLayoutTextRun curr = deduped[i];
                int container = FindInnermostContainerRect(rectSpan, curr.CenterXPt, curr.CenterYPt, pageW);

                if (currentSegment.Count > 0)
                {
                    PdfLayoutTextRun prev = currentSegment[^1];
                    double maxFs = Math.Max(prev.FontSizePt, curr.FontSizePt);
                    double gap = curr.LeftPt - prev.RightPt;
                    bool splitByGap = gap > Math.Max(14.0, maxFs * 1.55);
                    bool splitByContainer = container != currentContainer &&
                        ((container >= 0 && currentContainer >= 0) ||
                         (gap > Math.Max(6.0, maxFs * 0.65)));

                    if (splitByGap || splitByContainer)
                    {
                        EmitLine(currentSegment, currentContainer, rectSpan, pageW, result);
                        currentSegment.Clear();
                    }
                }

                if (currentSegment.Count == 0) currentContainer = container;
                currentSegment.Add(curr);
            }

            if (currentSegment.Count > 0)
            {
                EmitLine(currentSegment, currentContainer, rectSpan, pageW, result);
            }
        }

        result.Sort(static (a, b) =>
        {
            if (Math.Abs(a.BaselineTopDownPt - b.BaselineTopDownPt) <= 3.0)
                return a.LeftPt.CompareTo(b.LeftPt);
            return a.BaselineTopDownPt.CompareTo(b.BaselineTopDownPt);
        });

        return result;
    }

    private static void EmitLine(
        List<PdfLayoutTextRun> segment,
        int containerIndex,
        ReadOnlySpan<PdfLayoutRect> rects,
        double pageW,
        List<PdfLayoutLine> output)
    {
        ReadOnlySpan<PdfLayoutTextRun> span = CollectionsMarshal.AsSpan(segment);
        string text = PdfLayoutGeometryHelper.JoinLineRuns(span);
        if (string.IsNullOrWhiteSpace(text)) return;

        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        double baselineSum = 0.0, fontSizeWeighted = 0.0;
        int totalWeight = 0, boldWeight = 0, latinWeight = 0, latinBoldWeight = 0, italicWeight = 0, monoWeight = 0;
        int minDrawOrder = int.MaxValue;
        string dominantColor = span[0].ColorHex;
        int bestColorWeight = -1;

        for (int i = 0; i < span.Length; i++)
        {
            PdfLayoutTextRun r = span[i];
            if (r.LeftPt < left) left = r.LeftPt;
            if (r.TopPt < top) top = r.TopPt;
            if (r.RightPt > right) right = r.RightPt;
            if (r.BottomPt > bottom) bottom = r.BottomPt;
            if (r.DrawOrder < minDrawOrder) minDrawOrder = r.DrawOrder;

            int weight = 0;
            int latin = 0;
            foreach (char ch in r.Text)
            {
                if (!char.IsWhiteSpace(ch))
                {
                    weight++;
                    if (ch < 0x80) latin++;
                }
            }
            if (weight == 0) weight = 1;

            totalWeight += weight;
            baselineSum += r.BaselineTopDownPt * weight;
            fontSizeWeighted += r.FontSizePt * weight;
            if (r.IsBold) boldWeight += weight;
            if (latin > 0)
            {
                latinWeight += latin;
                if (r.IsBold) latinBoldWeight += latin;
            }
            if (r.IsItalic) italicWeight += weight;
            if (r.IsMonospace) monoWeight += weight;
            if (weight > bestColorWeight)
            {
                bestColorWeight = weight;
                dominantColor = r.ColorHex;
            }
        }

        double avgFont = totalWeight > 0 ? fontSizeWeighted / totalWeight : span[0].FontSizePt;
        double avgBaseline = totalWeight > 0 ? baselineSum / totalWeight : span[0].BaselineTopDownPt;
        bool allLatinBold = latinWeight > 0 && latinBoldWeight == latinWeight;
        bool isBold = (boldWeight * 2 >= totalWeight) || (allLatinBold && (avgFont > 11.5 || latinWeight * 2 >= totalWeight));
        bool isItalic = italicWeight * 2 >= totalWeight;
        bool isMono = monoWeight * 2 >= totalWeight;

        int? commonOcg = span[0].OcgObjectNumber;
        for (int i = 1; i < span.Length; i++)
        {
            if (span[i].OcgObjectNumber != commonOcg)
            {
                commonOcg = commonOcg ?? span[i].OcgObjectNumber;
                if (span[i].OcgObjectNumber is not null && span[i].OcgObjectNumber != commonOcg)
                {
                    commonOcg = null;
                    break;
                }
            }
        }

        TextAlignment align = InferLineAlignment(left, right, containerIndex, rects, pageW);
        output.Add(new PdfLayoutLine(
            [.. segment],
            text,
            left,
            top,
            right,
            bottom,
            avgBaseline,
            avgFont,
            isBold,
            isItalic,
            isMono,
            dominantColor,
            align,
            containerIndex,
            minDrawOrder,
            commonOcg));
    }

    private static TextAlignment InferLineAlignment(
        double left, double right, int containerIndex, ReadOnlySpan<PdfLayoutRect> rects, double pageW)
    {
        double lineW = right - left;
        double centerX = (left + right) * 0.5;

        if (containerIndex >= 0 && containerIndex < rects.Length)
        {
            PdfLayoutRect c = rects[containerIndex];
            if (c.WidthPt > lineW + 16.0)
            {
                double cCenter = (c.LeftPt + c.RightPt) * 0.5;
                double leftDist = left - c.LeftPt;
                double rightDist = c.RightPt - right;
                if (lineW < c.WidthPt * 0.72 &&
                    Math.Abs(centerX - cCenter) <= 6.0 &&
                    leftDist >= 16.0 &&
                    rightDist >= 16.0 &&
                    Math.Abs(leftDist - rightDist) <= 12.0)
                {
                    return TextAlignment.Center;
                }

                if (lineW < c.WidthPt * 0.78 &&
                    rightDist <= 14.0 &&
                    leftDist > rightDist + 20.0)
                {
                    return TextAlignment.Right;
                }
            }
            return TextAlignment.Left;
        }

        if (lineW < pageW * 0.65 && left > pageW * 0.16 && Math.Abs(centerX - pageW * 0.5) <= 10.0)
            return TextAlignment.Center;

        return TextAlignment.Left;
    }

    private static int FindInnermostContainerRect(ReadOnlySpan<PdfLayoutRect> rects, double xPt, double yPt, double pageW)
    {
        int bestIdx = -1;
        double bestArea = double.MaxValue;
        for (int i = 0; i < rects.Length; i++)
        {
            PdfLayoutRect r = rects[i];
            if (r.WidthPt >= pageW * 0.94 || r.HeightPt < 8.0 || r.WidthPt < 10.0) continue;
            if (!r.ContainsPoint(xPt, yPt, tolerancePt: 2.0)) continue;
            if (r.AreaPt2 < bestArea)
            {
                bestArea = r.AreaPt2;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private static Dictionary<string, FontMetadata> LoadFonts(PdfReaderDocument doc, PdfDict resources)
    {
        if (!resources.TryGet("Font", out PdfObject? rawFonts)) return EmptyFontMetaMap;
        if (doc.Resolve(rawFonts) is not PdfDict fontTable || fontTable.Entries.Count == 0) return EmptyFontMetaMap;

        DocFontMetadataCache docCache = FontMetadataCaches.GetValue(doc, static _ => new DocFontMetadataCache());
        lock (docCache.SyncLock)
        {
            if (docCache.ByFontTable.TryGetValue(fontTable, out Dictionary<string, FontMetadata>? cachedTable))
                return cachedTable;

            var map = new Dictionary<string, FontMetadata>(fontTable.Entries.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, PdfObject> kvp in fontTable.Entries)
            {
                if (doc.Resolve(kvp.Value) is not PdfDict fontDict) continue;
                if (!docCache.ByFontDict.TryGetValue(fontDict, out FontMetadata? meta))
                {
                    PdfFontDecoder decoder = doc.GetOrCreateFontDecoder(fontDict);
                    string baseFont = StripSubsetPrefix(fontDict.GetName("BaseFont") ?? "Helvetica");

                    PdfDict? descriptor = ResolveFontDescriptor(doc, fontDict);
                    int flags = descriptor?.GetInt("Flags") ?? 0;
                    int weight = descriptor?.GetInt("FontWeight") ?? 400;
                    double italicAngle = descriptor?.GetDouble("ItalicAngle") ?? 0.0;

                    ReadOnlySpan<char> fontSpan = baseFont.AsSpan();
                    bool isBold = weight >= 600 || (flags & (1 << 18)) != 0 || fontSpan.ContainsAny(BoldFontTokens);
                    bool isItalic = Math.Abs(italicAngle) > 1.0 || (flags & 64) != 0 || fontSpan.ContainsAny(ItalicFontTokens);
                    bool isMono = (flags & 1) != 0 || fontSpan.ContainsAny(MonoFontTokens);

                    meta = new FontMetadata(decoder, baseFont, isBold, isItalic, isMono);
                    docCache.ByFontDict[fontDict] = meta;
                }

                map[kvp.Key] = meta;
            }

            docCache.ByFontTable[fontTable] = map;
            return map;
        }
    }

    private static PdfDict? ResolveFontDescriptor(PdfReaderDocument doc, PdfDict fontDict)
    {
        if (fontDict.TryGet("FontDescriptor", out PdfObject? rawFd) && doc.ResolveDict(rawFd) is { } fd)
            return fd;

        if (fontDict.TryGet("DescendantFonts", out PdfObject? rawDesc) &&
            doc.ResolveArray(rawDesc) is { Count: > 0 } descArr &&
            doc.ResolveDict(descArr[0]) is { } cidFont &&
            cidFont.TryGet("FontDescriptor", out PdfObject? rawCidFd))
        {
            return doc.ResolveDict(rawCidFd);
        }

        return null;
    }

    private static string StripSubsetPrefix(string baseFont)
    {
        int plus = baseFont.IndexOf('+', StringComparison.Ordinal);
        return plus == 6 && plus + 1 < baseFont.Length ? baseFont[(plus + 1)..] : baseFont;
    }

    private static Dictionary<string, (double? FillAlpha, double? StrokeAlpha)> LoadExtGStates(PdfReaderDocument doc, PdfDict resources)
    {
        if (!resources.TryGet("ExtGState", out PdfObject? rawGs)) return EmptyExtGStateMap;
        if (doc.Resolve(rawGs) is not PdfDict gsTable || gsTable.Entries.Count == 0) return EmptyExtGStateMap;

        var map = new Dictionary<string, (double? FillAlpha, double? StrokeAlpha)>(gsTable.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in gsTable.Entries)
        {
            if (doc.Resolve(kvp.Value) is not PdfDict gsDict) continue;
            double? rawFill = gsDict.GetDouble("ca");
            double? rawStroke = gsDict.GetDouble("CA");
            double? fillA = rawFill.HasValue && double.IsFinite(rawFill.Value) ? Math.Clamp(rawFill.Value, 0.0, 1.0) : null;
            double? strokeA = rawStroke.HasValue && double.IsFinite(rawStroke.Value) ? Math.Clamp(rawStroke.Value, 0.0, 1.0) : null;
            map[kvp.Key] = (fillA, strokeA);
        }

        return map;
    }

    private static Dictionary<string, int> LoadOcgProperties(PdfReaderDocument doc, PdfDict resources)
    {
        if (!resources.TryGet("Properties", out PdfObject? rawProps)) return EmptyOcgPropsMap;
        if (doc.ResolveDict(rawProps) is not { } propsDict || propsDict.Entries.Count == 0) return EmptyOcgPropsMap;

        var map = new Dictionary<string, int>(propsDict.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in propsDict.Entries)
        {
            if (kvp.Value is PdfIndirectRef rf)
            {
                map[kvp.Key] = rf.ObjectNumber;
            }
        }

        return map;
    }

    private static byte[] ReadPageContentBytes(PdfReaderDocument doc, PdfDict pageDict)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents)) return [];
        PdfObject? resolved = doc.Resolve(rawContents);
        if (resolved is PdfStream single) return doc.GetStreamBytes(single);

        if (resolved is PdfArray arr)
        {
            var chunks = new List<byte[]>(arr.Count);
            int total = 0;
            foreach (PdfObject item in arr.Items)
            {
                if (doc.Resolve(item) is PdfStream part)
                {
                    byte[] decoded = doc.GetStreamBytes(part);
                    if (decoded.Length > 0) { chunks.Add(decoded); total += decoded.Length + 1; }
                }
            }

            if (total == 0) return [];
            byte[] merged = new byte[total];
            int offset = 0;
            foreach (byte[] chunk in chunks)
            {
                Buffer.BlockCopy(chunk, 0, merged, offset, chunk.Length);
                offset += chunk.Length;
                merged[offset++] = (byte)'\n';
            }
            return merged;
        }

        return [];
    }

    private static (double X, double Y) TransformPdfPointToTopDown(PdfReaderPage page, Matrix2D ctm, double x, double y)
    {
        (double px, double py) = ctm.TransformPoint(x, y);
        return PdfPointToDisplay(page, px, py);
    }

    private static (double X, double Y) PdfPointToDisplay(PdfReaderPage page, double pdfX, double pdfY)
    {
        PdfRect crop = page.CropBox;
        return page.RotationDegrees switch
        {
            90 => (pdfY - crop.Bottom, pdfX - crop.Left),
            180 => (crop.Right - pdfX, pdfY - crop.Bottom),
            270 => (crop.Top - pdfY, crop.Right - pdfX),
            _ => (pdfX - crop.Left, crop.Top - pdfY)
        };
    }

    private static (double Left, double Top, double Width, double Height) TransformPdfRectToTopDown(
        PdfReaderPage page, Matrix2D ctm, double x, double y, double w, double h)
    {
        (double x0, double y0) = TransformPdfPointToTopDown(page, ctm, x, y);
        (double x1, double y1) = TransformPdfPointToTopDown(page, ctm, x + w, y);
        (double x2, double y2) = TransformPdfPointToTopDown(page, ctm, x, y + h);
        (double x3, double y3) = TransformPdfPointToTopDown(page, ctm, x + w, y + h);

        double minX = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
        double maxX = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
        double minY = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
        double maxY = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));
        return (minX, minY, maxX - minX, maxY - minY);
    }

    private static void ComputePointsBounds(
        List<(double X, double Y, bool IsCurveEnd)> pts,
        out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = double.MaxValue; minY = double.MaxValue;
        maxX = double.MinValue; maxY = double.MinValue;
        foreach ((double x, double y, _) in CollectionsMarshal.AsSpan(pts))
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
    }

    private static (double X, double Y) FindFurthestPoint(List<(double X, double Y, bool IsCurveEnd)> pts, double refX, double refY)
    {
        (double X, double Y) best = (pts[0].X, pts[0].Y);
        double bestDist = -1.0;
        foreach ((double x, double y, _) in CollectionsMarshal.AsSpan(pts))
        {
            double d = double.Hypot(x - refX, y - refY);
            if (d > bestDist) { bestDist = d; best = (x, y); }
        }
        return best;
    }

    private static double EstimateCornerRadius(
        List<(double X, double Y, bool IsCurveEnd)> pts,
        double minX, double maxX, double w, double h)
    {
        double bestRadius = 0.0;
        foreach ((double x, double _, bool isCurve) in CollectionsMarshal.AsSpan(pts))
        {
            if (isCurve) continue;
            double dxLeft = x - minX;
            double dxRight = maxX - x;
            if (dxLeft > 0.5 && dxLeft < w * 0.45) bestRadius = Math.Max(bestRadius, dxLeft);
            else if (dxRight > 0.5 && dxRight < w * 0.45) bestRadius = Math.Max(bestRadius, dxRight);
        }
        return Math.Clamp(bestRadius > 0.5 ? bestRadius : Math.Min(6.0, Math.Min(w, h) * 0.2), 1.0, Math.Min(w, h) * 0.45);
    }

    private static bool ArePointsAxisAlignedBox(
        List<(double X, double Y, bool IsCurveEnd)> pts,
        double minX, double minY, double maxX, double maxY)
    {
        const double tol = 1.5;
        foreach ((double x, double y, _) in CollectionsMarshal.AsSpan(pts))
        {
            bool onX = Math.Abs(x - minX) <= tol || Math.Abs(x - maxX) <= tol;
            bool onY = Math.Abs(y - minY) <= tol || Math.Abs(y - maxY) <= tol;
            if (!onX || !onY) return false;
        }
        return true;
    }

    private static bool TryParseColorFromOperands(List<PdfObject> operands, out string hex)
    {
        int numCount = 0;
        Span<double> vals = stackalloc double[4];
        foreach (PdfObject o in operands)
        {
            if (o is PdfNumber n && numCount < 4) vals[numCount++] = n.Value;
        }

        if (numCount == 3) { hex = FormatRgbHex(vals[0], vals[1], vals[2]); return true; }
        if (numCount == 1) { hex = FormatGrayHex(vals[0]); return true; }
        if (numCount == 4) { hex = FormatCmykHex(vals[0], vals[1], vals[2], vals[3]); return true; }
        hex = string.Empty;
        return false;
    }

    private static string FormatGrayHex(double g) => FormatRgbHex(g, g, g);

    private static string FormatCmykHex(double c, double m, double y, double k) =>
        FormatRgbHex((1.0 - c) * (1.0 - k), (1.0 - m) * (1.0 - k), (1.0 - y) * (1.0 - k));

    private static string FormatRgbHex(double r, double g, double b)
    {
        int ri = Math.Clamp((int)Math.Round(Math.Clamp(r, 0.0, 1.0) * 255.0), 0, 255);
        int gi = Math.Clamp((int)Math.Round(Math.Clamp(g, 0.0, 1.0) * 255.0), 0, 255);
        int bi = Math.Clamp((int)Math.Round(Math.Clamp(b, 0.0, 1.0) * 255.0), 0, 255);
        if (ri == 0 && gi == 0 && bi == 0) return "000000";
        if (ri == 255 && gi == 255 && bi == 255) return "FFFFFF";

        const string hexDigits = "0123456789ABCDEF";
        Span<char> chars = stackalloc char[6];
        chars[0] = hexDigits[ri >> 4];
        chars[1] = hexDigits[ri & 0xF];
        chars[2] = hexDigits[gi >> 4];
        chars[3] = hexDigits[gi & 0xF];
        chars[4] = hexDigits[bi >> 4];
        chars[5] = hexDigits[bi & 0xF];
        return new string(chars);
    }

    private static string ResolveColorSpaceName(PdfReaderDocument doc, PdfDict imgDict)
    {
        if (!imgDict.TryGet("ColorSpace", out PdfObject? rawCs)) return "DeviceRGB";
        PdfObject? cs = doc.Resolve(rawCs);
        if (cs is PdfName n) return n.Name;
        if (cs is PdfArray arr && arr.Count > 0 && doc.Resolve(arr[0]) is PdfName kind)
        {
            if (kind.Name == "ICCBased" && arr.Count > 1 && doc.Resolve(arr[1]) is PdfStream icc)
            {
                return (icc.Dict.GetInt("N") ?? 3) switch { 1 => "DeviceGray", 4 => "DeviceCMYK", _ => "DeviceRGB" };
            }
            return kind.Name;
        }
        return "DeviceRGB";
    }

    private static string? ResolvePrimaryFilterName(PdfReaderDocument doc, PdfDict dict)
    {
        if (!dict.TryGet("Filter", out PdfObject? rawF)) return null;
        PdfObject? f = doc.Resolve(rawF);
        if (f is PdfName n) return n.Name;
        if (f is PdfArray arr && arr.Count > 0 && doc.Resolve(arr[^1]) is PdfName last) return last.Name;
        return null;
    }

    private static double Num(IReadOnlyList<PdfObject> list, int index) =>
        index >= 0 && index < list.Count && list[index] is PdfNumber n ? n.Value : 0.0;
}
