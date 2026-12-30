using System;
using System.Buffers;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

internal static class PdfComposableTableRenderer
{
    private readonly record struct PlacedCell(
        int Row,
        int Col,
        int RowSpan,
        int ColSpan,
        PdfLayoutNode Node);

    private sealed record SectionLayout(
        PlacedCell[] CellsByRow,
        int[] RowStarts,
        int RowCount,
        double[] RowHeights,
        bool HasMultiRowSpan);

    public static double MeasureFullTableHeight(
        PdfComposableTableNode tableNode,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        double[] colWidths = ResolveColumnWidths(tableNode.Builder.ColumnDefinitions, availWidthPt);
        int colCount = colWidths.Length;

        SectionLayout? hdr = MeasureSection(tableNode.Builder.HeaderSection?.Cells, colCount, colWidths, ctx, pageIndex);
        SectionLayout? body = MeasureSection(tableNode.Builder.BodyCells, colCount, colWidths, ctx, pageIndex);
        SectionLayout? ftr = MeasureSection(tableNode.Builder.FooterSection?.Cells, colCount, colWidths, ctx, pageIndex);

        double total = 0.0;
        if (hdr is not null) total += SumHeights(hdr.RowHeights);
        if (body is not null) total += SumHeights(body.RowHeights);
        if (ftr is not null) total += SumHeights(ftr.RowHeights);
        return total;
    }

    public static void RenderFlowTable(
        PdfComposableTableNode tableNode,
        double xPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx)
    {
        bool emitStruct = ctx.StructTree is not null && !ctx.IsDryRun && ctx.ArtifactDepth == 0;
        if (emitStruct)
            ctx.StructTree!.PushElement("Table", pageIndex: ctx.CurrentPageIndex);

        try
        {
            double[] colWidths = ResolveColumnWidths(tableNode.Builder.ColumnDefinitions, availWidthPt);
            int colCount = colWidths.Length;
            double[] colOffsets = ComputeColumnOffsets(xPt, colWidths, ctx.IsRightToLeft);

            SectionLayout? hdr = MeasureSection(tableNode.Builder.HeaderSection?.Cells, colCount, colWidths, ctx, ctx.CurrentPageIndex);
            SectionLayout? body = MeasureSection(tableNode.Builder.BodyCells, colCount, colWidths, ctx, ctx.CurrentPageIndex);
            SectionLayout? ftr = MeasureSection(tableNode.Builder.FooterSection?.Cells, colCount, colWidths, ctx, ctx.CurrentPageIndex);
            bool hdrNeedsPerPageRemeasure = hdr is not null && SectionNeedsPerPageRemeasure(tableNode.Builder.HeaderSection?.Cells);
            bool ftrNeedsPerPageRemeasure = ftr is not null && SectionNeedsPerPageRemeasure(tableNode.Builder.FooterSection?.Cells);

            double hdrH = hdr is not null ? SumHeights(hdr.RowHeights) : 0.0;
            double ftrH = ftr is not null ? SumHeights(ftr.RowHeights) : 0.0;

            if (body is null || body.RowCount == 0)
            {
                double need = hdrH + ftrH;
                if (need > ctx.RemainingHeight && !ctx.IsAtPageTop) ctx.AdvancePage();
                if (hdr is not null) RenderSectionBand(hdr, colOffsets, colWidths, 0, hdr.RowCount, ctx, isHeader: true);
                if (ftr is not null) RenderSectionBand(ftr, colOffsets, colWidths, 0, ftr.RowCount, ctx, isHeader: false);
                return;
            }

            // Compute non-overlapping row-span pagination groups in O(Rows) when multi-row spans exist.
            List<(int StartRow, int EndRowExclusive)>? groups = body.HasMultiRowSpan ? ComputeRowSpanGroups(body) : null;
            int totalGroups = groups?.Count ?? body.RowCount;
            int gIdx = 0;

            while (gIdx < totalGroups)
            {
                if (ctx.StopPagingTriggered) break;

                // Ensure header + first group + footer can start on current page
                int firstStart = groups is not null ? groups[gIdx].StartRow : gIdx;
                int firstEnd = groups is not null ? groups[gIdx].EndRowExclusive : gIdx + 1;
                double firstGroupH = SumRange(body.RowHeights, firstStart, firstEnd);
                if (hdrH + firstGroupH + ftrH > ctx.RemainingHeight && !ctx.IsAtPageTop)
                {
                    ctx.AdvancePage();
                    if (ctx.StopPagingTriggered) break;
                }

                if (hdr is not null)
                {
                    SectionLayout pageHdr = hdrNeedsPerPageRemeasure
                        ? (MeasureSection(tableNode.Builder.HeaderSection?.Cells, colCount, colWidths, ctx, ctx.CurrentPageIndex) ?? hdr)
                        : hdr;
                    RenderSectionBand(pageHdr, colOffsets, colWidths, 0, pageHdr.RowCount, ctx, isHeader: true);
                }

                bool renderedGroupOnPage = false;
                while (gIdx < totalGroups)
                {
                    int sRow = groups is not null ? groups[gIdx].StartRow : gIdx;
                    int eRow = groups is not null ? groups[gIdx].EndRowExclusive : gIdx + 1;
                    double gH = SumRange(body.RowHeights, sRow, eRow);
                    double reserveAfter = ftrH;

                    if (renderedGroupOnPage && gH + reserveAfter > ctx.RemainingHeight + 0.5)
                        break;

                    bool isLastGroupOnPage = gIdx + 1 >= totalGroups;
                    if (!isLastGroupOnPage)
                    {
                        int nextStart = groups is not null ? groups[gIdx + 1].StartRow : gIdx + 1;
                        int nextEnd = groups is not null ? groups[gIdx + 1].EndRowExclusive : gIdx + 2;
                        double nextGH = SumRange(body.RowHeights, nextStart, nextEnd);
                        double remAfterThis = ctx.RemainingHeight - gH;
                        if (nextGH + reserveAfter > remAfterThis + 0.5 || remAfterThis <= reserveAfter + 4.0)
                            isLastGroupOnPage = true;
                    }

                    if (tableNode.Builder.ExtendLastCellsToBottom && !ctx.Document.ContinuousPageMode && isLastGroupOnPage && eRow > sRow)
                    {
                        double extraSpace = ctx.RemainingHeight - gH - ftrH;
                        if (extraSpace > 0.5)
                            body.RowHeights[eRow - 1] += extraSpace;
                    }

                    RenderSectionBand(body, colOffsets, colWidths, sRow, eRow, ctx, isHeader: false);
                    renderedGroupOnPage = true;
                    gIdx++;

                    if (gIdx < totalGroups && ctx.RemainingHeight <= reserveAfter + 4.0)
                        break;
                }

                if (ftr is not null)
                {
                    SectionLayout pageFtr = ftrNeedsPerPageRemeasure
                        ? (MeasureSection(tableNode.Builder.FooterSection?.Cells, colCount, colWidths, ctx, ctx.CurrentPageIndex) ?? ftr)
                        : ftr;
                    RenderSectionBand(pageFtr, colOffsets, colWidths, 0, pageFtr.RowCount, ctx, isHeader: false);
                }

                if (gIdx < totalGroups)
                    ctx.AdvancePage();
            }
        }
        finally
        {
            if (emitStruct)
                ctx.StructTree!.PopElement();
        }
    }

    public static void RenderAtomicTable(
        PdfComposableTableNode tableNode,
        double xPt,
        double yTopPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        bool emitStruct = ctx.StructTree is not null && !ctx.IsDryRun && ctx.ArtifactDepth == 0;
        if (emitStruct)
            ctx.StructTree!.PushElement("Table", pageIndex: pageIndex);

        try
        {
            double[] colWidths = ResolveColumnWidths(tableNode.Builder.ColumnDefinitions, availWidthPt);
            int colCount = colWidths.Length;
            double[] colOffsets = ComputeColumnOffsets(xPt, colWidths, ctx.IsRightToLeft);

            SectionLayout? hdr = MeasureSection(tableNode.Builder.HeaderSection?.Cells, colCount, colWidths, ctx, pageIndex);
            SectionLayout? body = MeasureSection(tableNode.Builder.BodyCells, colCount, colWidths, ctx, pageIndex);
            SectionLayout? ftr = MeasureSection(tableNode.Builder.FooterSection?.Cells, colCount, colWidths, ctx, pageIndex);

            double curY = yTopPt;
            if (hdr is not null) curY = RenderSectionAt(hdr, colOffsets, colWidths, 0, hdr.RowCount, curY, ctx, pageIndex, isHeader: true);
            if (body is not null) curY = RenderSectionAt(body, colOffsets, colWidths, 0, body.RowCount, curY, ctx, pageIndex, isHeader: false);
            if (ftr is not null) RenderSectionAt(ftr, colOffsets, colWidths, 0, ftr.RowCount, curY, ctx, pageIndex, isHeader: false);
        }
        finally
        {
            if (emitStruct)
                ctx.StructTree!.PopElement();
        }
    }

    private static double[] ResolveColumnWidths(IReadOnlyList<PdfTableColumnDefinition> defs, double availWidthPt)
    {
        if (defs.Count == 0) return [Math.Max(12.0, availWidthPt)];
        double fixedSum = 0.0, relSum = 0.0;
        for (int i = 0; i < defs.Count; i++)
        {
            if (defs[i].IsRelative) relSum += Math.Max(0.001, defs[i].Value);
            else fixedSum += defs[i].Value;
        }

        double rem = Math.Max(0.0, availWidthPt - fixedSum);
        var widths = new double[defs.Count];
        for (int i = 0; i < defs.Count; i++)
        {
            widths[i] = defs[i].IsRelative
                ? (relSum > 0.0 ? rem * (Math.Max(0.001, defs[i].Value) / relSum) : 8.0)
                : Math.Min(availWidthPt, defs[i].Value);
            widths[i] = Math.Max(8.0, widths[i]);
        }
        return widths;
    }

    private static double[] ComputeColumnOffsets(double xPt, double[] widths, bool rtl = false)
    {
        var offsets = new double[widths.Length];
        if (!rtl)
        {
            double cur = xPt;
            for (int i = 0; i < widths.Length; i++)
            {
                offsets[i] = cur;
                cur += widths[i];
            }
        }
        else
        {
            double totalW = 0.0;
            for (int i = 0; i < widths.Length; i++) totalW += widths[i];
            double curRight = xPt + totalW;
            for (int i = 0; i < widths.Length; i++)
            {
                offsets[i] = curRight - widths[i];
                curRight = offsets[i];
            }
        }
        return offsets;
    }

    private static SectionLayout? MeasureSection(
        IReadOnlyList<PdfComposableTableCellBuilder>? cells,
        int colCount,
        double[] colWidths,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        if (cells is null || cells.Count == 0) return null;

        bool simpleAutoGrid = true;
        for (int i = 0; i < cells.Count; i++)
        {
            PdfComposableTableCellBuilder cb = cells[i];
            if (cb.RowSpanValue != 1 || cb.ExplicitRow.HasValue || cb.ExplicitColumn.HasValue)
            {
                simpleAutoGrid = false;
                break;
            }
        }

        var placed = new PlacedCell[cells.Count];
        int maxRow = 0;
        bool hasMultiRowSpan = false;

        if (simpleAutoGrid)
        {
            int autoRow = 0;
            int autoCol = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                PdfComposableTableCellBuilder cell = cells[i];
                int spanC = (int)Math.Clamp(cell.ColumnSpanValue, 1u, (uint)colCount);
                if (autoCol + spanC > colCount)
                {
                    autoCol = 0;
                    autoRow++;
                }
                int r = autoRow;
                int c = autoCol;
                autoCol += spanC;
                if (autoCol >= colCount)
                {
                    autoCol = 0;
                    autoRow++;
                }
                if (r + 1 > maxRow) maxRow = r + 1;
                placed[i] = new PlacedCell(r, c, 1, spanC, cell.GetOrBuildNode());
            }
        }
        else
        {
            var occupied = new HashSet<(int R, int C)>();
            int autoRow = 0;
            int autoCol = 0;

            for (int i = 0; i < cells.Count; i++)
            {
                PdfComposableTableCellBuilder cell = cells[i];
                int spanC = (int)Math.Clamp(cell.ColumnSpanValue, 1u, (uint)colCount);
                int spanR = (int)Math.Clamp(cell.RowSpanValue, 1u, PdfComposableTableCellBuilder.MaxTableRowSpan);
                if (spanR > 1) hasMultiRowSpan = true;

                int r, c;
                if (cell.ExplicitRow.HasValue && cell.ExplicitColumn.HasValue)
                {
                    r = (int)Math.Clamp(cell.ExplicitRow.Value, 1u, PdfComposableTableCellBuilder.MaxTableRowIndex) - 1;
                    c = (int)Math.Clamp(cell.ExplicitColumn.Value - 1u, 0u, (uint)(colCount - spanC));
                }
                else if (cell.ExplicitRow.HasValue)
                {
                    r = (int)Math.Clamp(cell.ExplicitRow.Value, 1u, PdfComposableTableCellBuilder.MaxTableRowIndex) - 1;
                    c = FindFirstFreeColumnInRow(occupied, r, spanR, spanC, colCount);
                }
                else if (cell.ExplicitColumn.HasValue)
                {
                    c = (int)Math.Clamp(cell.ExplicitColumn.Value - 1u, 0u, (uint)(colCount - spanC));
                    r = autoRow;
                    while (!CanPlace(occupied, r, c, spanR, spanC, colCount)) r++;
                }
                else
                {
                    while (!CanPlace(occupied, autoRow, autoCol, spanR, spanC, colCount))
                    {
                        autoCol++;
                        if (autoCol + spanC > colCount)
                        {
                            autoCol = 0;
                            autoRow++;
                        }
                    }
                    r = autoRow;
                    c = autoCol;
                    autoCol += spanC;
                    if (autoCol >= colCount)
                    {
                        autoCol = 0;
                        autoRow++;
                    }
                }

                for (int rr = r; rr < r + spanR; rr++)
                    for (int cc = c; cc < c + spanC; cc++)
                        occupied.Add((rr, cc));

                if (r + spanR > maxRow) maxRow = r + spanR;
                placed[i] = new PlacedCell(r, c, spanR, spanC, cell.GetOrBuildNode());
            }
        }

        if (maxRow == 0) return null;

        var rowHeights = new double[maxRow];
        Array.Fill(rowHeights, 18.0);

        double[]? multiSpanHeights = hasMultiRowSpan ? new double[placed.Length] : null;
        for (int i = 0; i < placed.Length; i++)
        {
            PlacedCell pc = placed[i];
            double spanW = pc.ColSpan == 1 ? colWidths[pc.Col] : SumRange(colWidths, pc.Col, pc.Col + pc.ColSpan);
            double h = Math.Max(14.0, PdfLayoutEngine.MeasureHeight(pc.Node, spanW, ctx, pageIndex));
            if (pc.RowSpan == 1)
            {
                if (h > rowHeights[pc.Row]) rowHeights[pc.Row] = h;
            }
            else if (multiSpanHeights is not null)
            {
                multiSpanHeights[i] = h;
            }
        }

        if (multiSpanHeights is not null)
        {
            for (int i = 0; i < placed.Length; i++)
            {
                PlacedCell pc = placed[i];
                if (pc.RowSpan <= 1) continue;
                double covered = SumRange(rowHeights, pc.Row, pc.Row + pc.RowSpan);
                if (multiSpanHeights[i] > covered)
                    rowHeights[pc.Row + pc.RowSpan - 1] += multiSpanHeights[i] - covered;
            }
        }

        // Index cells by row in O(Cells + Rows) so rendering row r visits ONLY cells starting on row r
        var rowStarts = new int[maxRow + 1];
        if (simpleAutoGrid)
        {
            for (int i = 0; i < placed.Length; i++)
                rowStarts[placed[i].Row + 1]++;
            for (int r = 1; r <= maxRow; r++)
                rowStarts[r] += rowStarts[r - 1];
            return new SectionLayout(placed, rowStarts, maxRow, rowHeights, HasMultiRowSpan: false);
        }

        for (int i = 0; i < placed.Length; i++)
            rowStarts[placed[i].Row + 1]++;
        for (int r = 1; r <= maxRow; r++)
            rowStarts[r] += rowStarts[r - 1];

        var writeCursor = (int[])rowStarts.Clone();
        var sortedByRow = new PlacedCell[placed.Length];
        for (int i = 0; i < placed.Length; i++)
        {
            PlacedCell pc = placed[i];
            sortedByRow[writeCursor[pc.Row]++] = pc;
        }

        return new SectionLayout(sortedByRow, rowStarts, maxRow, rowHeights, hasMultiRowSpan);
    }

    private static bool SectionNeedsPerPageRemeasure(List<PdfComposableTableCellBuilder>? cells)
    {
        if (cells is null) return false;
        for (int i = 0; i < cells.Count; i++)
        {
            if (NodeDependsOnPageIndex(cells[i].GetOrBuildNode()))
                return true;
        }
        return false;
    }

    private static bool NodeDependsOnPageIndex(PdfLayoutNode? node)
    {
        switch (node)
        {
            case null or PdfEmptyNode or PdfSpacerNode or PdfHorizontalLineNode or PdfVerticalLineNode
                or PdfImageNode or PdfSvgNode or PdfChartNode or PdfEquationNode or PdfQrCodeNode or PdfBarcodeNode:
                return false;
            case PdfDynamicNode or PdfShowOnceNode or PdfSkipOnceNode:
                return true;
            case PdfRichTextNode rt:
                for (int i = 0; i < rt.Builder.SpanCount; i++)
                {
                    PdfTextSpanBuilder sp = rt.Builder.GetSpan(i);
                    if (sp.Content.Contains('{', StringComparison.Ordinal) ||
                        (sp.InlineElementNode is not null && NodeDependsOnPageIndex(sp.InlineElementNode)))
                        return true;
                }
                return false;
            case PdfDecorationNode d: return NodeDependsOnPageIndex(d.Child);
            case PdfKeepTogetherNode k: return NodeDependsOnPageIndex(k.Child);
            case PdfEnsureSpaceNode e: return NodeDependsOnPageIndex(e.Child);
            case PdfWrapperLayoutNode w: return NodeDependsOnPageIndex(w.Child);
            case PdfColumnNode col:
                for (int i = 0; i < col.Items.Count; i++)
                    if (NodeDependsOnPageIndex(col.Items[i])) return true;
                return false;
            case PdfRowNode row:
                for (int i = 0; i < row.Items.Count; i++)
                    if (NodeDependsOnPageIndex(row.Items[i].Child)) return true;
                return false;
            case PdfGridNode grid:
                for (int i = 0; i < grid.SpanItems.Count; i++)
                    if (NodeDependsOnPageIndex(grid.SpanItems[i].Child)) return true;
                return false;
            default:
                return true;
        }
    }

    private static int FindFirstFreeColumnInRow(HashSet<(int R, int C)> occupied, int r, int spanR, int spanC, int colCount)
    {
        for (int c = 0; c <= colCount - spanC; c++)
        {
            if (CanPlace(occupied, r, c, spanR, spanC, colCount)) return c;
        }
        return 0;
    }

    private static bool CanPlace(HashSet<(int R, int C)> occupied, int r, int c, int spanR, int spanC, int colCount)
    {
        if (c < 0 || c + spanC > colCount) return false;
        for (int rr = r; rr < r + spanR; rr++)
            for (int cc = c; cc < c + spanC; cc++)
                if (occupied.Contains((rr, cc))) return false;
        return true;
    }

    private static List<(int StartRow, int EndRowExclusive)> ComputeRowSpanGroups(SectionLayout body)
    {
        var groups = new List<(int, int)>(body.RowCount);
        if (!body.HasMultiRowSpan)
        {
            for (int row = 0; row < body.RowCount; row++)
                groups.Add((row, row + 1));
            return groups;
        }

        var rowMaxEnd = new int[body.RowCount];
        for (int row = 0; row < body.RowCount; row++)
            rowMaxEnd[row] = row + 1;

        for (int i = 0; i < body.CellsByRow.Length; i++)
        {
            PlacedCell pc = body.CellsByRow[i];
            int end = Math.Min(body.RowCount, pc.Row + pc.RowSpan);
            if (end > rowMaxEnd[pc.Row])
                rowMaxEnd[pc.Row] = end;
        }

        int r = 0;
        while (r < body.RowCount)
        {
            int end = rowMaxEnd[r];
            int scan = r + 1;
            while (scan < end)
            {
                if (rowMaxEnd[scan] > end)
                    end = rowMaxEnd[scan];
                scan++;
            }
            groups.Add((r, end));
            r = end;
        }
        return groups;
    }

    private static void RenderSectionBand(
        SectionLayout sec,
        double[] colOffsets,
        double[] colWidths,
        int startRow,
        int endRowExclusive,
        PdfLayoutEngine.LayoutContext ctx,
        bool isHeader = false)
    {
        ctx.CursorY = RenderSectionAt(sec, colOffsets, colWidths, startRow, endRowExclusive, ctx.CursorY, ctx, ctx.CurrentPageIndex, isHeader);
        ctx.TrackCursorY(ctx.CursorY);
    }

    private static double RenderSectionAt(
        SectionLayout sec,
        double[] colOffsets,
        double[] colWidths,
        int startRow,
        int endRowExclusive,
        double startYTop,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex,
        bool isHeader = false)
    {
        int sliceRows = Math.Max(0, endRowExclusive - startRow);
        int needed = sliceRows + 1;
        double[]? rented = needed > 64 ? ArrayPool<double>.Shared.Rent(needed) : null;
        try
        {
            Span<double> rowTopY = rented is not null ? rented.AsSpan(0, needed) : stackalloc double[needed];
            double y = startYTop;
            for (int r = startRow; r < endRowExclusive; r++)
            {
                rowTopY[r - startRow] = y;
                y += sec.RowHeights[r];
            }
            rowTopY[sliceRows] = y;

            bool emitStruct = ctx.StructTree is not null && !ctx.IsDryRun && ctx.ArtifactDepth == 0;
            string cellRole = isHeader ? "TH" : "TD";

            for (int r = startRow; r < endRowExclusive; r++)
            {
                int cellStart = sec.RowStarts[r];
                int cellEnd = sec.RowStarts[r + 1];
                if (emitStruct) ctx.StructTree!.PushElement("TR", pageIndex: pageIndex);
                try
                {
                    for (int ci = cellStart; ci < cellEnd; ci++)
                    {
                        PlacedCell pc = sec.CellsByRow[ci];
                        int colOffsetIdx = ctx.IsRightToLeft
                            ? Math.Min(colOffsets.Length - 1, pc.Col + pc.ColSpan - 1)
                            : pc.Col;
                        double cellX = colOffsets[colOffsetIdx];
                        double spanW = pc.ColSpan == 1
                            ? colWidths[pc.Col]
                            : SumRange(colWidths, pc.Col, Math.Min(colWidths.Length, pc.Col + pc.ColSpan));
                        int clampedEnd = Math.Min(endRowExclusive, pc.Row + pc.RowSpan);
                        double cellH = Math.Max(8.0, rowTopY[clampedEnd - startRow] - rowTopY[pc.Row - startRow]);

                        if (emitStruct) ctx.StructTree!.PushElement(cellRole, pageIndex: pageIndex);
                        try
                        {
                            PdfLayoutEngine.RenderAtomic(pc.Node, cellX, rowTopY[pc.Row - startRow], spanW, cellH, ctx, pageIndex);
                        }
                        finally
                        {
                            if (emitStruct) ctx.StructTree!.PopElement();
                        }
                    }
                }
                finally
                {
                    if (emitStruct) ctx.StructTree!.PopElement();
                }
            }

            return y;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<double>.Shared.Return(rented);
        }
    }

    private static double SumHeights(double[] arr) => SumRange(arr, 0, arr.Length);

    private static double SumRange(double[] arr, int start, int endExclusive)
    {
        double s = 0.0;
        for (int i = start; i < endExclusive && i < arr.Length; i++) s += arr[i];
        return s;
    }
}
