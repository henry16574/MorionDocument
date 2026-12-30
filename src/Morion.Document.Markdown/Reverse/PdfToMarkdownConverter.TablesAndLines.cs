using System;
using System.Collections.Generic;
using System.Text;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Markdown.Reverse;

internal static partial class PdfToMarkdownConverter
{
    private static List<DetectedTable> DetectGridTables(
        PdfPageRenderScene scene,
        List<PdfRenderTextRun> activeRuns,
        List<PdfPageLinkBox>? pageLinks,
        bool[] consumedRuns)
    {
        var tables = new List<DetectedTable>();
        if (scene.Rectangles.Count < 4) return tables;

        var cellRects = new List<PdfRenderRect>(scene.Rectangles.Count);
        double maxRectHeight = 0.0;
        for (int i = 0; i < scene.Rectangles.Count; i++)
        {
            PdfRenderRect r = scene.Rectangles[i];
            if (r.CornerRadiusPt > 2.5) continue;
            if (r.WidthPt < 16.0 || r.HeightPt < 10.0) continue;
            if (r.WidthPt >= scene.WidthPt * 0.96 && r.HeightPt >= scene.HeightPt * 0.85) continue;
            if (r.StrokeColorHex is null && r.FillColorHex is null) continue;
            cellRects.Add(r);
            if (r.HeightPt > maxRectHeight) maxRectHeight = r.HeightPt;
        }
        if (cellRects.Count < 4) return tables;

        // Sort cellRects by TopPt ascending so adjacency BFS only inspects vertical neighbors within [a.Top - maxH - 3, a.Bottom + 3]
        cellRects.Sort(static (a, b) =>
        {
            int cmp = a.TopPt.CompareTo(b.TopPt);
            return cmp != 0 ? cmp : a.LeftPt.CompareTo(b.LeftPt);
        });

        int n = cellRects.Count;
        bool[] visited = new bool[n];
        var queue = new Queue<int>();
        var group = new List<PdfRenderRect>(32);

        for (int i = 0; i < n; i++)
        {
            if (visited[i]) continue;
            group.Clear();
            queue.Clear();
            visited[i] = true;
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                PdfRenderRect a = cellRects[cur];
                group.Add(a);

                double minTop = a.TopPt - maxRectHeight - 3.0;
                double maxTop = a.TopPt + a.HeightPt + 3.0;
                int jStart = LowerBoundRectTop(cellRects, minTop);
                for (int j = jStart; j < n; j++)
                {
                    PdfRenderRect b = cellRects[j];
                    if (b.TopPt > maxTop) break;
                    if (visited[j]) continue;
                    if (RectsTouch(a, b))
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            if (group.Count < 4) continue;
            double[] xEdges = ClusterHorizontalEdges(group);
            double[] yEdges = ClusterVerticalEdges(group);
            int colCount = xEdges.Length - 1;
            int rowCount = yEdges.Length - 1;
            if (colCount < 2 || rowCount < 2 || colCount > 24 || rowCount > 200) continue;

            double minTableX = xEdges[0] - 2.0;
            double maxTableX = xEdges[^1] + 2.0;
            double minTableY = yEdges[0] - 2.0;
            double maxTableY = yEdges[^1] + 2.0;

            var gridRuns = new List<PdfRenderTextRun>?[rowCount * colCount];
            var matchedRunIndices = new List<int>(16);
            for (int ri = 0; ri < activeRuns.Count; ri++)
            {
                if (consumedRuns[ri]) continue;
                PdfRenderTextRun run = activeRuns[ri];
                double cx = (run.LeftPt + run.RightPt) * 0.5;
                if (cx < minTableX || cx > maxTableX) continue;
                double cy = (run.TopPt + run.BottomPt) * 0.5;
                if (cy < minTableY || cy > maxTableY) continue;

                int cIdx = FindInterval(xEdges, cx);
                if (cIdx < 0) continue;
                int rIdx = FindInterval(yEdges, cy);
                if (rIdx < 0) continue;

                int slot = rIdx * colCount + cIdx;
                (gridRuns[slot] ??= new List<PdfRenderTextRun>(2)).Add(run);
                matchedRunIndices.Add(ri);
            }

            if (matchedRunIndices.Count < 2) continue;

            bool hasPageLinks = pageLinks is { Count: > 0 };
            var mdRows = new List<List<string>>(rowCount);
            for (int r = 0; r < rowCount; r++)
            {
                var rowCells = new List<string>(colCount);
                bool anyCellText = false;
                int rowBase = r * colCount;
                for (int c = 0; c < colCount; c++)
                {
                    List<PdfRenderTextRun>? cellList = gridRuns[rowBase + c];
                    string text;
                    if (cellList is null)
                    {
                        text = string.Empty;
                    }
                    else if (hasPageLinks && HasAnyMatchingLink(cellList, pageLinks!))
                    {
                        if (cellList.Count > 1) SortRunsReadingOrder(cellList);
                        text = JoinRunsFormatted(cellList, pageLinks, suppressStyleMarkers: r == 0);
                    }
                    else if (cellList.Count == 1)
                    {
                        text = cellList[0].Text.Trim();
                    }
                    else
                    {
                        text = JoinRunsPlain(cellList);
                    }

                    if (!string.IsNullOrWhiteSpace(text)) anyCellText = true;
                    rowCells.Add(SanitizeTableCell(text));
                }
                if (anyCellText) mdRows.Add(rowCells);
            }

            if (mdRows.Count >= 2)
            {
                for (int k = 0; k < matchedRunIndices.Count; k++)
                {
                    consumedRuns[matchedRunIndices[k]] = true;
                }

                tables.Add(new DetectedTable(xEdges[0], xEdges[^1], yEdges[0], yEdges[^1], mdRows));
            }
        }

        return tables;
    }

    private static bool HasAnyMatchingLink(List<PdfRenderTextRun> runs, List<PdfPageLinkBox> pageLinks)
    {
        for (int i = 0; i < runs.Count; i++)
        {
            if (FindMatchingLinkUri(runs[i], pageLinks) is not null)
                return true;
        }
        return false;
    }

    private static int LowerBoundRectTop(List<PdfRenderRect> sortedByTop, double minTop)
    {
        int lo = 0, hi = sortedByTop.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (sortedByTop[mid].TopPt < minTop) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static bool RectsTouch(PdfRenderRect a, PdfRenderRect b)
    {
        const double tol = 3.0;
        double aR = a.LeftPt + a.WidthPt;
        double aB = a.TopPt + a.HeightPt;
        double bR = b.LeftPt + b.WidthPt;
        double bB = b.TopPt + b.HeightPt;
        bool hOverlap = Math.Min(aR, bR) >= Math.Max(a.LeftPt, b.LeftPt) - tol;
        bool vOverlap = Math.Min(aB, bB) >= Math.Max(a.TopPt, b.TopPt) - tol;
        if (!hOverlap || !vOverlap) return false;
        return Math.Abs(aR - b.LeftPt) <= tol || Math.Abs(bR - a.LeftPt) <= tol ||
               Math.Abs(aB - b.TopPt) <= tol || Math.Abs(bB - a.TopPt) <= tol;
    }

    private static double[] ClusterHorizontalEdges(List<PdfRenderRect> group)
    {
        int len = group.Count * 2;
        Span<double> raw = len <= 256 ? stackalloc double[len] : new double[len];
        for (int i = 0; i < group.Count; i++)
        {
            PdfRenderRect r = group[i];
            raw[i * 2] = r.LeftPt;
            raw[i * 2 + 1] = r.LeftPt + r.WidthPt;
        }
        return ClusterSortedSpan(raw);
    }

    private static double[] ClusterVerticalEdges(List<PdfRenderRect> group)
    {
        int len = group.Count * 2;
        Span<double> raw = len <= 256 ? stackalloc double[len] : new double[len];
        for (int i = 0; i < group.Count; i++)
        {
            PdfRenderRect r = group[i];
            raw[i * 2] = r.TopPt;
            raw[i * 2 + 1] = r.TopPt + r.HeightPt;
        }
        return ClusterSortedSpan(raw);
    }

    private static double[] ClusterSortedSpan(Span<double> values)
    {
        if (values.IsEmpty) return [];
        values.Sort();
        int count = 1;
        for (int i = 1; i < values.Length; i++)
        {
            double v = values[i];
            if (v - values[count - 1] > 3.0)
                values[count++] = v;
        }
        return values[..count].ToArray();
    }

    private static int FindInterval(double[] edges, double coord)
    {
        int segCount = edges.Length - 1;
        if (segCount <= 0) return -1;

        int lo = 0, hi = segCount - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (edges[mid + 1] + 2.0 < coord) lo = mid + 1;
            else hi = mid;
        }

        for (int i = lo; i < segCount; i++)
        {
            if (edges[i] - 2.0 > coord) break;
            if (coord <= edges[i + 1] + 2.0) return i;
        }
        return -1;
    }

    private static List<VisualLine> AssembleVisualLines(
        List<PdfRenderTextRun> runs,
        double pageWidthPt,
        List<PdfPageLinkBox>? pageLinks,
        out bool isTwoColumn)
    {
        isTwoColumn = false;
        if (runs.Count == 0) return [];

        double midX = pageWidthPt * 0.5;
        bool hasLeftCol = false;
        bool hasRightCol = false;
        bool crossesMid = false;
        for (int i = 0; i < runs.Count; i++)
        {
            PdfRenderTextRun r = runs[i];
            if (r.RightPt < midX - 8.0) hasLeftCol = true;
            else if (r.LeftPt > midX + 8.0) hasRightCol = true;
            else if (r.RightPt - r.LeftPt > pageWidthPt * 0.35) crossesMid = true;
        }

        if (hasLeftCol && hasRightCol && !crossesMid)
        {
            var leftRuns = new List<PdfRenderTextRun>(runs.Count / 2 + 4);
            var rightRuns = new List<PdfRenderTextRun>(runs.Count / 2 + 4);
            for (int i = 0; i < runs.Count; i++)
            {
                PdfRenderTextRun r = runs[i];
                if ((r.LeftPt + r.RightPt) * 0.5 < midX) leftRuns.Add(r);
                else rightRuns.Add(r);
            }

            if (leftRuns.Count >= 3 && rightRuns.Count >= 3)
            {
                isTwoColumn = true;
                List<VisualLine> leftLines = AssembleSingleColumnLines(leftRuns, pageLinks, columnIndex: 0);
                List<VisualLine> rightLines = AssembleSingleColumnLines(rightRuns, pageLinks, columnIndex: 1);
                leftLines.AddRange(rightLines);
                return leftLines;
            }
        }

        return AssembleSingleColumnLines(runs, pageLinks, columnIndex: 0);
    }

    private static List<VisualLine> AssembleSingleColumnLines(
        List<PdfRenderTextRun> runs,
        List<PdfPageLinkBox>? pageLinks,
        int columnIndex)
    {
        runs.Sort(static (a, b) =>
        {
            int cmp = a.BaselineTopDownPt.CompareTo(b.BaselineTopDownPt);
            return cmp != 0 ? cmp : a.LeftPt.CompareTo(b.LeftPt);
        });

        var groups = new List<List<PdfRenderTextRun>>(Math.Max(4, runs.Count / 2));
        for (int ri = 0; ri < runs.Count; ri++)
        {
            PdfRenderTextRun r = runs[ri];
            double tol = Math.Max(2.5, r.FontSizePt * 0.38);
            List<PdfRenderTextRun>? match = null;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                double diff = r.BaselineTopDownPt - groups[i][0].BaselineTopDownPt;
                if (diff > tol) break;
                if (Math.Abs(diff) <= tol)
                {
                    match = groups[i];
                    break;
                }
            }

            if (match is null) groups.Add([r]);
            else match.Add(r);
        }

        bool hasLinks = pageLinks is { Count: > 0 };
        var result = new List<VisualLine>(groups.Count);
        for (int gi = 0; gi < groups.Count; gi++)
        {
            List<PdfRenderTextRun> grp = groups[gi];
            if (grp.Count > 1)
                grp.Sort(static (a, b) => a.LeftPt.CompareTo(b.LeftPt));

            string plain = grp.Count == 1 ? grp[0].Text.Trim() : JoinRunsPlainPresorted(grp);
            if (string.IsNullOrWhiteSpace(plain)) continue;

            string formatted;
            if (grp.Count == 1 && !hasLinks && !grp[0].IsBold && !grp[0].IsItalic && !grp[0].IsMonospace)
            {
                formatted = plain;
            }
            else
            {
                formatted = JoinRunsFormatted(grp, pageLinks);
            }

            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            double baselineSum = 0.0, fsSum = 0.0;
            for (int k = 0; k < grp.Count; k++)
            {
                PdfRenderTextRun r = grp[k];
                if (r.LeftPt < left) left = r.LeftPt;
                if (r.TopPt < top) top = r.TopPt;
                if (r.RightPt > right) right = r.RightPt;
                if (r.BottomPt > bottom) bottom = r.BottomPt;
                baselineSum += r.BaselineTopDownPt;
                fsSum += r.FontSizePt;
            }
            double invCount = 1.0 / grp.Count;
            result.Add(new VisualLine(grp, plain, formatted, left, top, right, bottom, baselineSum * invCount, fsSum * invCount, columnIndex));
        }

        result.Sort(static (a, b) => a.BaselinePt.CompareTo(b.BaselinePt));
        return result;
    }

    private sealed class LeftOrderComparer : IComparer<PdfRenderTextRun>
    {
        public static LeftOrderComparer Instance { get; } = new();

        public int Compare(PdfRenderTextRun? x, PdfRenderTextRun? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            int cmp = x.LeftPt.CompareTo(y.LeftPt);
            return cmp != 0 ? cmp : x.BaselineTopDownPt.CompareTo(y.BaselineTopDownPt);
        }
    }

    internal static void SortRunsReadingOrder(List<PdfRenderTextRun> runs)
    {
        if (runs.Count <= 1)
        {
            return;
        }

        // 先依基線嚴格遞移排序，再將 3pt 容差內同列片段依 LeftPt 局部排序，徹底避免非遞移比較子擲出 ArgumentException。
        runs.Sort(static (a, b) =>
        {
            int cmp = a.BaselineTopDownPt.CompareTo(b.BaselineTopDownPt);
            return cmp != 0 ? cmp : a.LeftPt.CompareTo(b.LeftPt);
        });

        int lineStart = 0;
        while (lineStart < runs.Count)
        {
            double anchorBaseline = runs[lineStart].BaselineTopDownPt;
            int lineEnd = lineStart + 1;
            while (lineEnd < runs.Count && runs[lineEnd].BaselineTopDownPt - anchorBaseline <= 3.0)
            {
                lineEnd++;
            }

            if (lineEnd - lineStart > 1)
            {
                runs.Sort(lineStart, lineEnd - lineStart, LeftOrderComparer.Instance);
            }

            lineStart = lineEnd;
        }
    }

    private static string JoinRunsPlain(List<PdfRenderTextRun> runs)
    {
        if (runs.Count == 1) return runs[0].Text.Trim();
        SortRunsReadingOrder(runs);
        return JoinRunsPlainPresorted(runs);
    }

    private static string JoinRunsPlainPresorted(List<PdfRenderTextRun> runs)
    {
        var sb = new StringBuilder(runs.Count * 12);
        PdfRenderTextRun? prev = null;
        for (int i = 0; i < runs.Count; i++)
        {
            PdfRenderTextRun r = runs[i];
            string t = r.Text;
            if (string.IsNullOrEmpty(t)) continue;
            if (prev is not null && sb.Length > 0 && !char.IsWhiteSpace(sb[^1]) && !char.IsWhiteSpace(t[0]))
            {
                double gap = r.LeftPt - prev.RightPt;
                if (gap > Math.Max(1.5, Math.Min(prev.FontSizePt, r.FontSizePt) * 0.18) ||
                    Math.Abs(r.BaselineTopDownPt - prev.BaselineTopDownPt) > 3.0)
                {
                    sb.Append(' ');
                }
            }
            sb.Append(t);
            prev = r;
        }
        return sb.ToString().Trim();
    }

    private static string JoinRunsFormatted(List<PdfRenderTextRun> runs, List<PdfPageLinkBox>? pageLinks, bool suppressStyleMarkers = false)
    {
        var sb = new StringBuilder(runs.Count * 16);
        PdfRenderTextRun? prev = null;
        int idx = 0;
        while (idx < runs.Count)
        {
            PdfRenderTextRun r = runs[idx];
            string raw = r.Text;
            if (string.IsNullOrEmpty(raw))
            {
                idx++;
                continue;
            }

            if (prev is not null && sb.Length > 0 && !char.IsWhiteSpace(sb[^1]) && !char.IsWhiteSpace(raw[0]))
            {
                double gap = r.LeftPt - prev.RightPt;
                if (gap > Math.Max(1.5, Math.Min(prev.FontSizePt, r.FontSizePt) * 0.18) ||
                    Math.Abs(r.BaselineTopDownPt - prev.BaselineTopDownPt) > 3.0)
                {
                    sb.Append(' ');
                }
            }

            string? linkUri = FindMatchingLinkUri(r, pageLinks);
            if (!string.IsNullOrEmpty(linkUri))
            {
                var linkGroupSb = new StringBuilder();
                PdfRenderTextRun? linkPrev = null;
                while (idx < runs.Count)
                {
                    PdfRenderTextRun cur = runs[idx];
                    if (!string.Equals(FindMatchingLinkUri(cur, pageLinks), linkUri, StringComparison.Ordinal))
                    {
                        break;
                    }

                    string curRaw = cur.Text;
                    if (!string.IsNullOrEmpty(curRaw))
                    {
                        if (linkPrev is not null && linkGroupSb.Length > 0 && !char.IsWhiteSpace(linkGroupSb[^1]) && !char.IsWhiteSpace(curRaw[0]))
                        {
                            double gap = cur.LeftPt - linkPrev.RightPt;
                            if (gap > Math.Max(1.5, Math.Min(linkPrev.FontSizePt, cur.FontSizePt) * 0.18))
                            {
                                linkGroupSb.Append(' ');
                            }
                        }
                        AppendSingleFormattedRun(linkGroupSb, cur, suppressStyleMarkers);
                        linkPrev = cur;
                    }

                    prev = cur;
                    idx++;
                }

                string label = linkGroupSb.ToString();
                WordToMarkdownConverter.SplitOuterWhitespace(label, out ReadOnlySpan<char> lead, out ReadOnlySpan<char> core, out ReadOnlySpan<char> trail);
                if (core.IsEmpty)
                {
                    sb.Append(label);
                }
                else
                {
                    sb.Append(lead)
                      .Append('[')
                      .Append(core)
                      .Append("](")
                      .Append(WordToMarkdownConverter.FormatMarkdownLinkDestination(linkUri))
                      .Append(')')
                      .Append(trail);
                }
                continue;
            }

            AppendSingleFormattedRun(sb, r, suppressStyleMarkers);
            prev = r;
            idx++;
        }

        return sb.ToString().Trim();
    }

    private static void AppendSingleFormattedRun(StringBuilder sb, PdfRenderTextRun r, bool suppressStyleMarkers)
    {
        string raw = r.Text;
        string trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            sb.Append(' ');
            return;
        }

        if (raw.Length > 0 && char.IsWhiteSpace(raw[0]))
            sb.Append(' ');

        if (suppressStyleMarkers)
        {
            sb.Append(trimmed);
        }
        else if (r.IsMonospace)
        {
            sb.Append(WordToMarkdownConverter.FormatInlineCodeSpan(trimmed));
        }
        else if (r.IsBold && r.IsItalic)
        {
            sb.Append("***").Append(trimmed).Append("***");
        }
        else if (r.IsBold)
        {
            sb.Append("**").Append(trimmed).Append("**");
        }
        else if (r.IsItalic)
        {
            sb.Append('*').Append(trimmed).Append('*');
        }
        else
        {
            sb.Append(trimmed);
        }

        if (raw.Length > 0 && char.IsWhiteSpace(raw[^1]))
            sb.Append(' ');
    }

    private static double EstimateBodyFontSize(List<VisualLine> lines)
    {
        if (lines.Count == 0) return 11.0;
        Span<double> sizes = lines.Count <= 256 ? stackalloc double[lines.Count] : new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
            sizes[i] = Math.Round(lines[i].AvgFontSizePt * 2.0) * 0.5;
        sizes.Sort();
        return sizes[sizes.Length / 2];
    }

    private static int InferHeadingLevel(VisualLine line, double bodySize)
    {
        if (line.PlainText.Length > 120) return 0;
        if (line.AvgFontSizePt >= Math.Max(18.0, bodySize * 1.65)) return 1;
        if (line.AvgFontSizePt >= Math.Max(14.0, bodySize * 1.32)) return 2;
        if (line.AvgFontSizePt >= Math.Max(12.5, bodySize * 1.15))
        {
            for (int i = 0; i < line.Runs.Count; i++)
            {
                if (!line.Runs[i].IsBold) return 0;
            }
            return 3;
        }
        return 0;
    }

    private static void EmitMarkdownTable(DetectedTable tbl, StringBuilder sb)
    {
        if (tbl.Rows.Count == 0) return;
        int cols = 0;
        for (int r = 0; r < tbl.Rows.Count; r++)
        {
            if (tbl.Rows[r].Count > cols) cols = tbl.Rows[r].Count;
        }
        if (cols == 0) return;

        sb.Append('|');
        for (int c = 0; c < cols; c++) sb.Append(' ').Append(c < tbl.Rows[0].Count ? tbl.Rows[0][c] : string.Empty).Append(" |");
        sb.AppendLine();

        sb.Append('|');
        for (int c = 0; c < cols; c++) sb.Append(" --- |");
        sb.AppendLine();

        for (int r = 1; r < tbl.Rows.Count; r++)
        {
            sb.Append('|');
            for (int c = 0; c < cols; c++) sb.Append(' ').Append(c < tbl.Rows[r].Count ? tbl.Rows[r][c] : string.Empty).Append(" |");
            sb.AppendLine();
        }
        sb.AppendLine();
    }
}
