using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf;

/// <summary>
/// A positioned, styled text run extracted from a PDF page content stream in top-down display coordinates (points).
/// </summary>
internal sealed record PdfLayoutTextRun(
    string Text,
    double LeftPt,
    double TopPt,
    double RightPt,
    double BottomPt,
    double BaselineTopDownPt,
    double FontSizePt,
    bool IsBold,
    bool IsItalic,
    bool IsMonospace,
    string ColorHex,
    string FontName,
    double Opacity,
    double RotationDegrees,
    int DrawOrder,
    int TextRenderMode = 0,
    int? OcgObjectNumber = null,
    double? OriginXPt = null)
{
    public double WidthPt => Math.Max(0.0, RightPt - LeftPt);
    public double HeightPt => Math.Max(0.0, BottomPt - TopPt);
    public double CenterXPt => (LeftPt + RightPt) * 0.5;
    public double CenterYPt => (TopPt + BottomPt) * 0.5;
    public bool IsLikelyWatermark => Opacity < 0.45 && Math.Abs(RotationDegrees) > 15.0;
}

/// <summary>
/// A horizontally contiguous text line segment on a single visual baseline in top-down display coordinates (points).
/// Separate columns or separate cards on the same baseline are emitted as distinct <see cref="PdfLayoutLine"/> items.
/// </summary>
internal sealed record PdfLayoutLine(
    IReadOnlyList<PdfLayoutTextRun> Runs,
    string Text,
    double LeftPt,
    double TopPt,
    double RightPt,
    double BottomPt,
    double BaselineTopDownPt,
    double FontSizePt,
    bool IsBold,
    bool IsItalic,
    bool IsMonospace,
    string ColorHex,
    TextAlignment Alignment,
    int ContainerRectIndex,
    int DrawOrder,
    int? OcgObjectNumber = null)
{
    public double WidthPt => Math.Max(0.0, RightPt - LeftPt);
    public double HeightPt => Math.Max(0.0, BottomPt - TopPt);
    public double CenterXPt => (LeftPt + RightPt) * 0.5;
    public double CenterYPt => (TopPt + BottomPt) * 0.5;
}

/// <summary>
/// A vector rectangle or rounded card extracted from a PDF page in top-down display coordinates (points).
/// </summary>
internal sealed record PdfLayoutRect(
    double LeftPt,
    double TopPt,
    double WidthPt,
    double HeightPt,
    string? FillColorHex,
    string? StrokeColorHex,
    double StrokeWidthPt,
    double CornerRadiusPt,
    double Opacity,
    int DrawOrder,
    int? OcgObjectNumber = null)
{
    public double RightPt => LeftPt + WidthPt;
    public double BottomPt => TopPt + HeightPt;
    public double AreaPt2 => WidthPt * HeightPt;

    public bool ContainsPoint(double xPt, double yPt, double tolerancePt = 2.0) =>
        xPt >= LeftPt - tolerancePt && xPt <= RightPt + tolerancePt &&
        yPt >= TopPt - tolerancePt && yPt <= BottomPt + tolerancePt;
}

/// <summary>
/// A vector line, divider rule, or connector extracted from a PDF page in top-down display coordinates (points).
/// </summary>
internal sealed record PdfLayoutRule(
    double X1Pt,
    double Y1Pt,
    double X2Pt,
    double Y2Pt,
    string ColorHex,
    double WidthPt,
    bool HasArrowHead,
    int DrawOrder,
    int? OcgObjectNumber = null)
{
    public double LengthPt => double.Hypot(X2Pt - X1Pt, Y2Pt - Y1Pt);
    public bool IsHorizontal => Math.Abs(Y2Pt - Y1Pt) <= Math.Max(2.0, WidthPt);
    public bool IsVertical => Math.Abs(X2Pt - X1Pt) <= Math.Max(2.0, WidthPt);
    public double TopPt => Math.Min(Y1Pt, Y2Pt);
    public double LeftPt => Math.Min(X1Pt, X2Pt);
}

/// <summary>
/// An embedded raster image extracted from a PDF page with OOXML-ready PNG/JPEG bytes and top-down placement bounds.
/// </summary>
internal sealed record PdfLayoutImage(
    byte[] EncodedBytes,
    OoxmlImageInfo ImageInfo,
    double LeftPt,
    double TopPt,
    double WidthPt,
    double HeightPt,
    bool HasExplicitPlacement,
    double Opacity,
    int DrawOrder,
    int? OcgObjectNumber = null)
{
    public double RightPt => LeftPt + WidthPt;
    public double BottomPt => TopPt + HeightPt;
}

/// <summary>
/// An arbitrary vector path (cubic Beziers, polygons, circles, SVG outlines) extracted in top-down display coordinates (points).
/// </summary>
internal sealed record PdfLayoutPath(
    IReadOnlyList<PdfPathSegment> Segments,
    string? FillColorHex,
    string? StrokeColorHex,
    double StrokeWidthPt,
    bool EvenOddFill,
    double FillOpacity,
    double StrokeOpacity,
    int DrawOrder,
    int? OcgObjectNumber = null);

/// <summary>
/// Complete top-down visual layout snapshot extracted from a single <see cref="PdfReaderPage"/>.
/// </summary>
internal sealed record PdfPageLayout(
    int PageNumber,
    double WidthPt,
    double HeightPt,
    string? BackgroundColorHex,
    string? BackgroundGradientEndHex,
    double BackgroundGradientAngle,
    PdfLayoutImage? BackgroundImage,
    IReadOnlyList<PdfLayoutTextRun> TextRuns,
    IReadOnlyList<PdfLayoutLine> Lines,
    IReadOnlyList<PdfLayoutRect> Rectangles,
    IReadOnlyList<PdfLayoutRule> Rules,
    IReadOnlyList<PdfLayoutImage> Images,
    IReadOnlyList<PdfLayoutPath>? Paths = null);

/// <summary>
/// A detected tabular grid backed by contiguous PDF cell rectangles.
/// </summary>
internal sealed record PdfDetectedGridTable(
    double LeftPt,
    double TopPt,
    double RightPt,
    double BottomPt,
    double[] ColumnEdgesPt,
    double[] RowEdgesPt,
    PdfDetectedGridCell[,] Cells,
    bool FirstRowIsHeader)
{
    public int RowCount => Cells.GetLength(0);
    public int ColumnCount => Cells.GetLength(1);
}

/// <summary>
/// Single logical cell inside a <see cref="PdfDetectedGridTable"/>.
/// </summary>
internal sealed record PdfDetectedGridCell(
    string Text,
    string? FillColorHex,
    string? TextColorHex,
    bool IsBold,
    TextAlignment Alignment,
    int ColSpan = 1,
    int RowSpan = 1,
    bool IsMergedContinuation = false);

/// <summary>
/// Shared geometry, CJK text, and grid-table detection helpers used across PDF-to-Word,
/// PDF-to-PowerPoint, and PDF-to-Excel reverse converters.
/// </summary>
internal static class PdfLayoutGeometryHelper
{
    public static bool IsWideCjkChar(char c) =>
        (c >= 0x1100 && c <= 0x11FF) ||
        (c >= 0x2E80 && c <= 0x9FFF) ||
        (c >= 0xAC00 && c <= 0xD7AF) ||
        (c >= 0xF900 && c <= 0xFAFF) ||
        (c >= 0xFE10 && c <= 0xFE6F) ||
        (c >= 0xFF00 && c <= 0xFF60);

    public static double EstimateExcelDisplayWidth(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return 0.0;
        double maxLine = 0.0;
        double current = 0.0;
        foreach (char c in text)
        {
            if (c == '\n')
            {
                if (current > maxLine) maxLine = current;
                current = 0.0;
                continue;
            }

            if (c == '\r') continue;
            current += IsWideCjkChar(c) ? 2.05 : 1.05;
        }

        return Math.Max(maxLine, current);
    }

    public static string JoinLineRuns(ReadOnlySpan<PdfLayoutTextRun> runs)
    {
        if (runs.IsEmpty) return string.Empty;
        if (runs.Length == 1) return OoxmlXmlSecurity.StripInvalidXmlChars(runs[0].Text).Trim();

        var sb = new StringBuilder(runs.Length * 12);
        PdfLayoutTextRun? prev = null;
        for (int i = 0; i < runs.Length; i++)
        {
            PdfLayoutTextRun curr = runs[i];
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(curr.Text);
            if (clean.Length == 0) continue;

            if (prev is not null && sb.Length > 0)
            {
                char prevEnd = sb[^1];
                char currStart = clean[0];
                double minFs = Math.Max(4.0, Math.Min(prev.FontSizePt, curr.FontSizePt));
                double gap = curr.LeftPt - prev.RightPt;

                if (char.IsWhiteSpace(prevEnd) && char.IsWhiteSpace(currStart))
                {
                    clean = clean.TrimStart();
                }
                else if (!char.IsWhiteSpace(prevEnd) && !char.IsWhiteSpace(currStart))
                {
                    bool bothCjk = IsWideCjkChar(prevEnd) && IsWideCjkChar(currStart);
                    double spaceThreshold = bothCjk ? minFs * 0.45 : Math.Max(1.5, minFs * 0.18);
                    if (gap > spaceThreshold)
                    {
                        sb.Append(' ');
                    }
                }
            }

            sb.Append(clean);
            prev = curr;
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Detects rectangular cell grids formed by contiguous stroked or filled PDF rectangles
    /// (such as Word/Excel tables exported to PDF) and assigns matching text lines into cells.
    /// </summary>
    public static List<PdfDetectedGridTable> DetectGridTables(
        PdfPageLayout layout,
        HashSet<int> consumedLineIndices)
    {
        var result = new List<PdfDetectedGridTable>();
        if (layout.Rectangles.Count < 4) return result;

        // Candidate table cells: axis-aligned, non-rounded, opaque structural cells (excluding semi-transparent DataBars/overlays)
        var rawCandidates = new List<PdfLayoutRect>(layout.Rectangles.Count);
        for (int i = 0; i < layout.Rectangles.Count; i++)
        {
            PdfLayoutRect r = layout.Rectangles[i];
            if (r.CornerRadiusPt > 2.5) continue;
            if (r.WidthPt < 14.0 || r.HeightPt < 10.0) continue;
            if (r.WidthPt >= layout.WidthPt * 0.96 && r.HeightPt >= layout.HeightPt * 0.88) continue;
            if (r.StrokeColorHex is null && r.FillColorHex is null) continue;
            if (r.StrokeColorHex is null && r.Opacity < 0.75) continue;
            rawCandidates.Add(r);
        }

        if (rawCandidates.Count < 4) return result;

        // Remove borderless interior partial-cell overlays strictly contained inside a larger host cell (e.g., DataBars, progress fills)
        var afterOverlayFilter = new List<PdfLayoutRect>(rawCandidates.Count);
        ReadOnlySpan<PdfLayoutRect> rawSpan = CollectionsMarshal.AsSpan(rawCandidates);
        for (int i = 0; i < rawSpan.Length; i++)
        {
            PdfLayoutRect inner = rawSpan[i];
            bool isBorderlessOverlay = false;
            if (inner.StrokeColorHex is null)
            {
                for (int j = 0; j < rawSpan.Length; j++)
                {
                    if (i == j) continue;
                    PdfLayoutRect outer = rawSpan[j];
                    if (outer.AreaPt2 <= inner.AreaPt2 * 1.08) continue;
                    if (inner.LeftPt >= outer.LeftPt - 1.0 && inner.RightPt <= outer.RightPt + 1.0 &&
                        inner.TopPt >= outer.TopPt - 1.0 && inner.BottomPt <= outer.BottomPt + 1.0)
                    {
                        isBorderlessOverlay = true;
                        break;
                    }
                }
            }

            if (!isBorderlessOverlay)
            {
                afterOverlayFilter.Add(inner);
            }
        }

        // Remove giant outer container/table-frame boxes that enclose 2+ smaller constituent cell rectangles
        var candidates = new List<PdfLayoutRect>(afterOverlayFilter.Count);
        ReadOnlySpan<PdfLayoutRect> filteredSpan = CollectionsMarshal.AsSpan(afterOverlayFilter);
        for (int i = 0; i < filteredSpan.Length; i++)
        {
            PdfLayoutRect outer = filteredSpan[i];
            int enclosedCount = 0;
            for (int j = 0; j < filteredSpan.Length; j++)
            {
                if (i == j) continue;
                PdfLayoutRect inner = filteredSpan[j];
                if (inner.AreaPt2 >= outer.AreaPt2 * 0.85) continue;
                if (inner.LeftPt >= outer.LeftPt - 1.5 && inner.RightPt <= outer.RightPt + 1.5 &&
                    inner.TopPt >= outer.TopPt - 1.5 && inner.BottomPt <= outer.BottomPt + 1.5)
                {
                    enclosedCount++;
                    if (enclosedCount >= 2) break;
                }
            }

            if (enclosedCount < 2)
            {
                candidates.Add(outer);
            }
        }

        if (candidates.Count < 4) return result;

        // Connected components of rectangles that share an edge (touching within 3pt)
        int n = candidates.Count;
        bool[] visited = new bool[n];
        ReadOnlySpan<PdfLayoutRect> candSpan = CollectionsMarshal.AsSpan(candidates);

        for (int i = 0; i < n; i++)
        {
            if (visited[i]) continue;
            var group = new List<PdfLayoutRect>();
            var queue = new Queue<int>();
            visited[i] = true;
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                PdfLayoutRect a = candSpan[cur];
                group.Add(a);

                for (int j = 0; j < n; j++)
                {
                    if (visited[j]) continue;
                    if (RectanglesShareGridBoundary(a, candSpan[j]))
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            if (group.Count < 4) continue;
            PdfDetectedGridTable? table = TryBuildGridTableFromGroup(group, layout, consumedLineIndices);
            if (table is not null)
            {
                result.Add(table);
            }
        }

        result.Sort((a, b) => a.TopPt.CompareTo(b.TopPt));
        return result;
    }

    private static bool RectanglesShareGridBoundary(PdfLayoutRect a, PdfLayoutRect b)
    {
        const double edgeTol = 3.0;
        bool touchesHorizontalEdge =
            (Math.Abs(a.BottomPt - b.TopPt) <= edgeTol || Math.Abs(b.BottomPt - a.TopPt) <= edgeTol) &&
            Math.Min(a.RightPt, b.RightPt) - Math.Max(a.LeftPt, b.LeftPt) >= 6.0;
        if (touchesHorizontalEdge) return true;

        bool touchesVerticalEdge =
            (Math.Abs(a.RightPt - b.LeftPt) <= edgeTol || Math.Abs(b.RightPt - a.LeftPt) <= edgeTol) &&
            Math.Min(a.BottomPt, b.BottomPt) - Math.Max(a.TopPt, b.TopPt) >= 6.0;
        return touchesVerticalEdge;
    }

    private static PdfDetectedGridTable? TryBuildGridTableFromGroup(
        List<PdfLayoutRect> group,
        PdfPageLayout layout,
        HashSet<int> consumedLineIndices)
    {
        // Prefer bordered cells when building structural grid lines so borderless overlays cannot invent phantom columns
        var structural = new List<PdfLayoutRect>(group.Count);
        foreach (PdfLayoutRect r in group)
        {
            if (r.StrokeColorHex is not null) structural.Add(r);
        }
        List<PdfLayoutRect> edgeSource = structural.Count >= 4 ? structural : group;

        var rawXs = new List<double>(edgeSource.Count * 2);
        var rawYs = new List<double>(edgeSource.Count * 2);
        foreach (PdfLayoutRect r in edgeSource)
        {
            rawXs.Add(r.LeftPt);
            rawXs.Add(r.RightPt);
            rawYs.Add(r.TopPt);
            rawYs.Add(r.BottomPt);
        }

        double[] colEdges = ClusterSortedCoordinates(rawXs, 3.5);
        double[] rowEdges = ClusterSortedCoordinates(rawYs, 3.5);
        int colCount = colEdges.Length - 1;
        int rowCount = rowEdges.Length - 1;
        if (colCount < 2 || rowCount < 2) return null;

        // Assign non-overlapping cell spans (larger/earlier rects claim their rectangular span)
        bool[,] covered = new bool[rowCount, colCount];
        PdfLayoutRect?[,] rectGrid = new PdfLayoutRect?[rowCount, colCount];
        int[,] originRow = new int[rowCount, colCount];
        int[,] originCol = new int[rowCount, colCount];
        int[,] colSpans = new int[rowCount, colCount];
        int[,] rowSpans = new int[rowCount, colCount];
        for (int r = 0; r < rowCount; r++)
        {
            for (int c = 0; c < colCount; c++)
            {
                originRow[r, c] = r;
                originCol[r, c] = c;
                colSpans[r, c] = 1;
                rowSpans[r, c] = 1;
            }
        }

        int coveredSlots = 0;
        foreach (PdfLayoutRect r in edgeSource)
        {
            int c0 = FindNearestEdgeIndex(colEdges, r.LeftPt);
            int c1 = FindNearestEdgeIndex(colEdges, r.RightPt);
            int r0 = FindNearestEdgeIndex(rowEdges, r.TopPt);
            int r1 = FindNearestEdgeIndex(rowEdges, r.BottomPt);
            if (c1 <= c0 || r1 <= r0 || r0 >= rowCount || c0 >= colCount) continue;
            c1 = Math.Min(c1, colCount);
            r1 = Math.Min(r1, rowCount);

            bool anyAlreadyClaimed = false;
            for (int rr = r0; rr < r1 && !anyAlreadyClaimed; rr++)
            {
                for (int cc = c0; cc < c1; cc++)
                {
                    if (covered[rr, cc]) { anyAlreadyClaimed = true; break; }
                }
            }
            if (anyAlreadyClaimed) continue;

            colSpans[r0, c0] = c1 - c0;
            rowSpans[r0, c0] = r1 - r0;
            for (int rr = r0; rr < r1; rr++)
            {
                for (int cc = c0; cc < c1; cc++)
                {
                    covered[rr, cc] = true;
                    coveredSlots++;
                    rectGrid[rr, cc] = r;
                    originRow[rr, cc] = r0;
                    originCol[rr, cc] = c0;
                }
            }
        }

        if (coveredSlots < Math.Ceiling(rowCount * colCount * 0.55)) return null;

        // Gather text lines inside each grid slot, routing lines in merged continuation slots to their span origin
        var cellLines = new List<PdfLayoutLine>[rowCount, colCount];
        var matchedLineIndices = new List<int>();
        for (int i = 0; i < layout.Lines.Count; i++)
        {
            if (consumedLineIndices.Contains(i)) continue;
            PdfLayoutLine line = layout.Lines[i];
            if (line.CenterXPt < colEdges[0] - 2.0 || line.CenterXPt > colEdges[^1] + 2.0 ||
                line.CenterYPt < rowEdges[0] - 2.0 || line.CenterYPt > rowEdges[^1] + 2.0)
            {
                continue;
            }

            int rIdx = FindIntervalIndex(rowEdges, line.CenterYPt);
            int cIdx = FindIntervalIndex(colEdges, line.CenterXPt);
            if (rIdx < 0 || cIdx < 0) continue;

            int targetR = originRow[rIdx, cIdx];
            int targetC = originCol[rIdx, cIdx];
            cellLines[targetR, targetC] ??= [];
            cellLines[targetR, targetC].Add(line);
            matchedLineIndices.Add(i);
        }

        if (matchedLineIndices.Count < 2) return null;

        var cells = new PdfDetectedGridCell[rowCount, colCount];
        int headerBoldCount = 0;
        int headerNonEmpty = 0;
        string? row0Fill = null;
        string? row1Fill = null;

        for (int r = 0; r < rowCount; r++)
        {
            for (int c = 0; c < colCount; c++)
            {
                bool isContinuation = originRow[r, c] != r || originCol[r, c] != c;
                PdfLayoutRect? rect = rectGrid[r, c];
                List<PdfLayoutLine>? lines = isContinuation ? null : cellLines[r, c];
                string text = string.Empty;
                string? textHex = null;
                bool isBold = false;
                TextAlignment align = TextAlignment.Left;

                if (lines is { Count: > 0 })
                {
                    lines.Sort(static (a, b) =>
                    {
                        int cmpY = a.BaselineTopDownPt.CompareTo(b.BaselineTopDownPt);
                        return Math.Abs(a.BaselineTopDownPt - b.BaselineTopDownPt) <= 3.0
                            ? a.LeftPt.CompareTo(b.LeftPt)
                            : cmpY;
                    });
                    text = JoinCellLines(lines);
                    textHex = lines[0].ColorHex;
                    isBold = lines[0].IsBold;
                    align = lines[0].Alignment;
                }

                string? fillHex = rect?.FillColorHex;
                if (r == 0 && !isContinuation)
                {
                    row0Fill ??= fillHex;
                    if (!string.IsNullOrEmpty(text))
                    {
                        headerNonEmpty++;
                        if (isBold) headerBoldCount++;
                    }
                }
                else if (r == 1 && !isContinuation)
                {
                    row1Fill ??= fillHex;
                }

                cells[r, c] = new PdfDetectedGridCell(
                    text,
                    fillHex,
                    textHex,
                    isBold,
                    align,
                    ColSpan: isContinuation ? 1 : colSpans[r, c],
                    RowSpan: isContinuation ? 1 : rowSpans[r, c],
                    IsMergedContinuation: isContinuation);
            }
        }

        foreach (int idx in matchedLineIndices) consumedLineIndices.Add(idx);

        bool distinctHeaderFill = row0Fill is not null &&
            !string.Equals(row0Fill, row1Fill, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(row0Fill, "FFFFFF", StringComparison.OrdinalIgnoreCase);
        bool firstRowHeader = distinctHeaderFill || (headerNonEmpty > 0 && headerBoldCount >= (headerNonEmpty + 1) / 2);

        return new PdfDetectedGridTable(
            colEdges[0],
            rowEdges[0],
            colEdges[^1],
            rowEdges[^1],
            colEdges,
            rowEdges,
            cells,
            firstRowHeader);
    }

    private static string JoinCellLines(List<PdfLayoutLine> lines)
    {
        if (lines.Count == 1) return lines[0].Text;
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                bool sameRow = Math.Abs(lines[i].BaselineTopDownPt - lines[i - 1].BaselineTopDownPt) <= 3.0;
                sb.Append(sameRow ? ' ' : '\n');
            }
            sb.Append(lines[i].Text);
        }
        return sb.ToString().Trim();
    }

    public static double[] ClusterSortedCoordinates(List<double> coords, double tolerancePt)
    {
        if (coords.Count == 0) return [];
        coords.Sort();
        var merged = new List<double>();
        double sum = coords[0];
        int count = 1;
        double last = coords[0];

        for (int i = 1; i < coords.Count; i++)
        {
            double v = coords[i];
            if (v - last <= tolerancePt)
            {
                sum += v;
                count++;
                last = v;
            }
            else
            {
                merged.Add(sum / count);
                sum = v;
                count = 1;
                last = v;
            }
        }

        merged.Add(sum / count);
        return merged.ToArray();
    }

    private static int FindNearestEdgeIndex(double[] edges, double value)
    {
        int best = 0;
        double bestDist = Math.Abs(edges[0] - value);
        for (int i = 1; i < edges.Length; i++)
        {
            double d = Math.Abs(edges[i] - value);
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return best;
    }

    private static int FindIntervalIndex(double[] edges, double value)
    {
        for (int i = 0; i < edges.Length - 1; i++)
        {
            if (value >= edges[i] - 2.0 && value <= edges[i + 1] + 2.0)
            {
                return i;
            }
        }
        return -1;
    }

    public static void CopyMetadata(PdfReaderDocument source, DocumentMetadata target, PdfReverseConversionOptions options)
    {
        string? title = !string.IsNullOrWhiteSpace(options.TitleOverride) ? options.TitleOverride : source.Metadata.Title;
        string? author = !string.IsNullOrWhiteSpace(options.AuthorOverride) ? options.AuthorOverride : source.Metadata.Author;
        if (!string.IsNullOrWhiteSpace(title)) target.Title(OoxmlXmlSecurity.StripInvalidXmlChars(title));
        if (!string.IsNullOrWhiteSpace(author)) target.Author(OoxmlXmlSecurity.StripInvalidXmlChars(author));
        if (!string.IsNullOrWhiteSpace(source.Metadata.Subject)) target.Subject(OoxmlXmlSecurity.StripInvalidXmlChars(source.Metadata.Subject));
        if (!string.IsNullOrWhiteSpace(source.Metadata.Keywords)) target.Keywords(OoxmlXmlSecurity.StripInvalidXmlChars(source.Metadata.Keywords));
    }
}
