using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

internal static class PdfFlowContainersRenderer
{
    private readonly record struct AtomicMultiColUnit(
        PdfLayoutNode Node,
        double HeightPt,
        List<PdfLayoutRichTextRenderer.WrappedRichLine>? RichLines,
        double RichSpaceAfterPt,
        bool IsPageBreak,
        bool IsSpacer);

    public static double MeasureMultiColumnHeight(
        PdfMultiColumnNode mc,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        int cols = Math.Max(1, mc.Columns);
        double gutter = double.IsFinite(mc.SpacingPt) ? Math.Max(0.0, mc.SpacingPt) : 0.0;
        double colW = Math.Max(20.0, (availWidthPt - gutter * (cols - 1)) / cols);
        List<AtomicMultiColUnit> units = MeasureAtomicMultiColumnUnits(mc, colW, ctx, pageIndex);
        return ComputeBalancedColumnHeight(units, cols);
    }

    public static void RenderAtomicMultiColumn(
        PdfMultiColumnNode mc,
        double xPt,
        double yTopPt,
        double availWidthPt,
        double boxHeightPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        int cols = Math.Max(1, mc.Columns);
        double gutter = double.IsFinite(mc.SpacingPt) ? Math.Max(0.0, mc.SpacingPt) : 0.0;
        double colW = Math.Max(20.0, (availWidthPt - gutter * (cols - 1)) / cols);

        List<AtomicMultiColUnit> units = MeasureAtomicMultiColumnUnits(mc, colW, ctx, pageIndex);
        if (units.Count == 0) return;

        double balancedH = ComputeBalancedColumnHeight(units, cols);
        double colLimit = boxHeightPt > 0.5 ? Math.Min(boxHeightPt, balancedH) : balancedH;

        int col = 0;
        int maxColUsed = 0;
        double curY = 0.0;
        double maxColBottomOffset = 0.0;

        for (int u = 0; u < units.Count; u++)
        {
            AtomicMultiColUnit unit = units[u];
            if (unit.IsPageBreak)
            {
                if (col + 1 < cols)
                {
                    col++;
                    curY = 0.0;
                }
                continue;
            }

            if (unit.IsSpacer)
            {
                if (curY > 0.0)
                    curY += unit.HeightPt;
                continue;
            }

            if (unit.RichLines is { } lines && unit.Node is PdfRichTextNode rt)
            {
                TextAlignment effAlign = PdfLayoutRichTextRenderer.ResolveEffectiveAlignment(rt.Builder, ctx.IsRightToLeft);
                int lineIdx = 0;
                while (lineIdx < lines.Count)
                {
                    int start = lineIdx;
                    double used = 0.0;
                    double remH = Math.Max(0.0, colLimit - curY);
                    bool atColTop = curY <= 0.5;
                    bool isLastCol = col + 1 >= cols;

                    while (lineIdx < lines.Count && (used + lines[lineIdx].LineHeightPt <= remH + 0.05 || (lineIdx == start && (atColTop || isLastCol))))
                    {
                        used += lines[lineIdx].LineHeightPt;
                        lineIdx++;
                    }

                    if (lineIdx == start)
                    {
                        col++;
                        curY = 0.0;
                        continue;
                    }

                    double colX = xPt + col * (colW + gutter);
                    if (ctx.IsDryRun)
                    {
                        if (rt.HasInlineElements)
                            PdfLayoutEngine.TraverseInlineElementsForDryRun(lines, start, lineIdx - start, colX, yTopPt + curY, ctx, pageIndex);
                    }
                    else
                    {
                        PdfLayoutEngine.DrawRichTextLines(rt, ctx, pageIndex, colX, colW, yTopPt + curY, lines, start, lineIdx - start, effAlign);
                    }

                    curY += used;
                    if (col > maxColUsed) maxColUsed = col;
                    if (curY > maxColBottomOffset) maxColBottomOffset = curY;

                    if (lineIdx < lines.Count && col + 1 < cols)
                    {
                        col++;
                        curY = 0.0;
                    }
                }

                curY += unit.RichSpaceAfterPt;
                if (curY > maxColBottomOffset) maxColBottomOffset = curY;
                continue;
            }

            if (curY > 0.5 && curY + unit.HeightPt > colLimit + 0.05 && col + 1 < cols)
            {
                col++;
                curY = 0.0;
            }

            double itemColX = xPt + col * (colW + gutter);
            PdfLayoutEngine.RenderAtomic(unit.Node, itemColX, yTopPt + curY, colW, unit.HeightPt, ctx, pageIndex);
            curY += unit.HeightPt;
            if (col > maxColUsed) maxColUsed = col;
            if (curY > maxColBottomOffset) maxColBottomOffset = curY;
        }

        DrawBandGuttersAt(mc, xPt, colW, gutter, Math.Min(cols - 1, maxColUsed), yTopPt, yTopPt + maxColBottomOffset, ctx, pageIndex);
    }

    public static void RenderMultiColumn(
        PdfMultiColumnNode mc,
        double xPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx)
    {
        int cols = Math.Max(1, mc.Columns);
        double gutter = double.IsFinite(mc.SpacingPt) ? Math.Max(0.0, mc.SpacingPt) : 0.0;
        double colW = Math.Max(20.0, (availWidthPt - gutter * (cols - 1)) / cols);

        List<PdfLayoutNode> items = FlattenColumnItems(mc.Content, colW, ctx);
        int idx = 0;
        int col = 0;
        double bandTopY = ctx.CursorY;
        double lowestYOnBand = bandTopY;

        while (idx < items.Count)
        {
            if (ctx.StopPagingTriggered) break;

            double colX = xPt + col * (colW + gutter);
            double availColH = ctx.Document.ContinuousPageMode
                ? 1_000_000_000.0
                : Math.Max(0.0, ctx.BodyBottomY - ctx.CursorY);
            PdfLayoutNode item = items[idx];

            if (item is PdfPageBreakNode)
            {
                idx++;
                AdvanceColumnOrPage(mc, xPt, colW, gutter, cols, ref col, ref bandTopY, ref lowestYOnBand, ctx);
                continue;
            }

            if (item is PdfRichTextNode rt)
            {
                PdfTextSpanBuilder? defaultSpan = ctx.GetCascadedDefaultSpan();
                int wrappedPageIdx = ctx.CurrentPageIndex;
                List<PdfLayoutRichTextRenderer.WrappedRichLine> lines =
                    PdfLayoutEngine.WrapRichTextLinesForPage(rt, colW, ctx, wrappedPageIdx, defaultSpan);
                TextAlignment effAlign = PdfLayoutRichTextRenderer.ResolveEffectiveAlignment(rt.Builder, ctx.IsRightToLeft);
                int lineIdx = 0;
                while (lineIdx < lines.Count)
                {
                    if (ctx.StopPagingTriggered) break;
                    if (rt.HasDynamicTokens && ctx.CurrentPageIndex != wrappedPageIdx)
                    {
                        wrappedPageIdx = ctx.CurrentPageIndex;
                        lines = PdfLayoutEngine.WrapRichTextLinesForPage(rt, colW, ctx, wrappedPageIdx, defaultSpan);
                        if (lineIdx >= lines.Count) break;
                    }

                    int start = lineIdx;
                    double used = 0.0;
                    double remH = ctx.Document.ContinuousPageMode
                        ? 1_000_000_000.0
                        : Math.Max(0.0, ctx.BodyBottomY - ctx.CursorY);
                    while (lineIdx < lines.Count && (used + lines[lineIdx].LineHeightPt <= remH || (lineIdx == start && ctx.CursorY <= bandTopY + 1.0)))
                    {
                        used += lines[lineIdx].LineHeightPt;
                        lineIdx++;
                    }

                    if (lineIdx == start)
                    {
                        int beforeCol = col;
                        int beforePage = ctx.CurrentPageIndex;
                        double beforeY = ctx.CursorY;
                        AdvanceColumnOrPage(mc, xPt, colW, gutter, cols, ref col, ref bandTopY, ref lowestYOnBand, ctx);
                        colX = xPt + col * (colW + gutter);
                        if (col == beforeCol && ctx.CurrentPageIndex == beforePage && Math.Abs(ctx.CursorY - beforeY) < 0.01)
                        {
                            lineIdx = start + 1;
                            used = lines[start].LineHeightPt;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    int curPageIdx = ctx.CurrentPageIndex;
                    if (ctx.IsDryRun)
                    {
                        if (rt.HasInlineElements)
                            PdfLayoutEngine.TraverseInlineElementsForDryRun(lines, start, lineIdx - start, colX, ctx.CursorY, ctx, curPageIdx);
                    }
                    else
                    {
                        PdfLayoutEngine.DrawRichTextLines(rt, ctx, curPageIdx, colX, colW, ctx.CursorY, lines, start, lineIdx - start, effAlign);
                    }

                    ctx.CursorY += used;
                    if (ctx.CursorY > lowestYOnBand) lowestYOnBand = ctx.CursorY;
                    ctx.TrackCursorY(ctx.CursorY);

                    if (lineIdx < lines.Count)
                    {
                        AdvanceColumnOrPage(mc, xPt, colW, gutter, cols, ref col, ref bandTopY, ref lowestYOnBand, ctx);
                        colX = xPt + col * (colW + gutter);
                    }
                }

                ctx.CursorY = Math.Min(ctx.BodyBottomY, ctx.CursorY + rt.Builder.SpaceAfterPt);
                if (ctx.CursorY > lowestYOnBand) lowestYOnBand = ctx.CursorY;
                idx++;
                continue;
            }

            double h = PdfLayoutEngine.MeasureHeight(item, colW, ctx, ctx.CurrentPageIndex);
            if (h > availColH + 0.5 && ctx.CursorY > bandTopY + 1.0)
            {
                AdvanceColumnOrPage(mc, xPt, colW, gutter, cols, ref col, ref bandTopY, ref lowestYOnBand, ctx);
                continue;
            }

            PdfLayoutEngine.RenderAtomic(item, colX, ctx.CursorY, colW, h, ctx, ctx.CurrentPageIndex);

            ctx.CursorY += h;
            if (ctx.CursorY > lowestYOnBand) lowestYOnBand = ctx.CursorY;
            ctx.TrackCursorY(ctx.CursorY);
            idx++;
        }

        DrawBandGutters(mc, xPt, colW, gutter, Math.Min(cols - 1, col), bandTopY, lowestYOnBand, ctx);
        ctx.CursorY = Math.Min(ctx.BodyBottomY, lowestYOnBand);
        ctx.TrackCursorY(ctx.CursorY);
    }

    private static List<AtomicMultiColUnit> MeasureAtomicMultiColumnUnits(
        PdfMultiColumnNode mc,
        double colW,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        List<PdfLayoutNode> items = FlattenColumnItems(mc.Content, colW, ctx);
        var units = new List<AtomicMultiColUnit>(items.Count);
        PdfTextSpanBuilder? defaultSpan = ctx.GetCascadedDefaultSpan();

        for (int i = 0; i < items.Count; i++)
        {
            PdfLayoutNode item = items[i];
            if (item is PdfPageBreakNode)
            {
                units.Add(new AtomicMultiColUnit(item, 0.0, null, 0.0, IsPageBreak: true, IsSpacer: false));
            }
            else if (item is PdfSpacerNode sp)
            {
                units.Add(new AtomicMultiColUnit(item, sp.HeightPt, null, 0.0, IsPageBreak: false, IsSpacer: true));
            }
            else if (item is PdfRichTextNode rt)
            {
                List<PdfLayoutRichTextRenderer.WrappedRichLine> lines =
                    PdfLayoutEngine.WrapRichTextLinesForPage(rt, colW, ctx, pageIndex, defaultSpan);
                double h = PdfLayoutRichTextRenderer.MeasureTotalHeight(lines, rt.Builder.SpaceAfterPt);
                units.Add(new AtomicMultiColUnit(item, h, lines, rt.Builder.SpaceAfterPt, IsPageBreak: false, IsSpacer: false));
            }
            else
            {
                double h = PdfLayoutEngine.MeasureHeight(item, colW, ctx, pageIndex);
                units.Add(new AtomicMultiColUnit(item, h, null, 0.0, IsPageBreak: false, IsSpacer: false));
            }
        }

        return units;
    }

    private static double ComputeBalancedColumnHeight(List<AtomicMultiColUnit> units, int cols)
    {
        double totalH = 0.0;
        double maxIndivisibleH = 0.0;

        for (int i = 0; i < units.Count; i++)
        {
            AtomicMultiColUnit u = units[i];
            if (u.IsPageBreak) continue;
            totalH += u.HeightPt;
            if (u.IsSpacer) continue;

            if (u.RichLines is { } lines)
            {
                for (int li = 0; li < lines.Count; li++)
                {
                    if (lines[li].LineHeightPt > maxIndivisibleH)
                        maxIndivisibleH = lines[li].LineHeightPt;
                }
            }
            else if (u.HeightPt > maxIndivisibleH)
            {
                maxIndivisibleH = u.HeightPt;
            }
        }

        if (totalH <= 0.0) return 0.0;
        if (cols <= 1) return totalH;
        if (!CanPackIntoColumns(units, cols, totalH, out _)) return totalH;

        double lo = maxIndivisibleH;
        double hi = totalH;
        for (int iter = 0; iter < 18; iter++)
        {
            double mid = (lo + hi) * 0.5;
            if (CanPackIntoColumns(units, cols, mid, out _))
                hi = mid;
            else
                lo = mid;
        }

        CanPackIntoColumns(units, cols, hi + 0.05, out double exactMaxH);
        return Math.Max(maxIndivisibleH, exactMaxH);
    }

    private static bool CanPackIntoColumns(
        List<AtomicMultiColUnit> units,
        int cols,
        double colHeightLimit,
        out double maxUsedColH)
    {
        int col = 0;
        double curY = 0.0;
        maxUsedColH = 0.0;

        for (int u = 0; u < units.Count; u++)
        {
            AtomicMultiColUnit unit = units[u];
            if (unit.IsPageBreak)
            {
                if (curY > maxUsedColH) maxUsedColH = curY;
                col++;
                curY = 0.0;
                if (col >= cols) return false;
                continue;
            }

            if (unit.IsSpacer)
            {
                if (curY > 0.0)
                    curY += unit.HeightPt;
                continue;
            }

            if (unit.RichLines is { } lines)
            {
                for (int li = 0; li < lines.Count; li++)
                {
                    double lh = lines[li].LineHeightPt;
                    if (curY > 0.0 && curY + lh > colHeightLimit + 0.05)
                    {
                        if (curY > maxUsedColH) maxUsedColH = curY;
                        col++;
                        curY = 0.0;
                        if (col >= cols) return false;
                    }
                    curY += lh;
                }
                curY += unit.RichSpaceAfterPt;
                if (curY > maxUsedColH) maxUsedColH = curY;
                continue;
            }

            if (curY > 0.0 && curY + unit.HeightPt > colHeightLimit + 0.05)
            {
                if (curY > maxUsedColH) maxUsedColH = curY;
                col++;
                curY = 0.0;
                if (col >= cols) return false;
            }
            curY += unit.HeightPt;
            if (curY > maxUsedColH) maxUsedColH = curY;
        }

        return col < cols && maxUsedColH <= colHeightLimit + 0.05;
    }

    private static void AdvanceColumnOrPage(
        PdfMultiColumnNode mc,
        double xPt,
        double colW,
        double gutter,
        int cols,
        ref int col,
        ref double bandTopY,
        ref double lowestYOnBand,
        PdfLayoutEngine.LayoutContext ctx)
    {
        if (col + 1 < cols)
        {
            col++;
            ctx.CursorY = bandTopY;
        }
        else
        {
            DrawBandGutters(mc, xPt, colW, gutter, cols - 1, bandTopY, lowestYOnBand, ctx);
            ctx.AdvancePage();
            col = 0;
            bandTopY = ctx.CursorY;
            lowestYOnBand = bandTopY;
        }
    }

    private static void DrawBandGutters(
        PdfMultiColumnNode mc,
        double xPt,
        double colW,
        double gutter,
        int spacerCount,
        double topY,
        double bottomY,
        PdfLayoutEngine.LayoutContext ctx) =>
        DrawBandGuttersAt(mc, xPt, colW, gutter, spacerCount, topY, bottomY, ctx, ctx.CurrentPageIndex);

    private static void DrawBandGuttersAt(
        PdfMultiColumnNode mc,
        double xPt,
        double colW,
        double gutter,
        int spacerCount,
        double topY,
        double bottomY,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        if (mc.Spacer is null || spacerCount <= 0 || bottomY <= topY + 2.0) return;
        double spanH = bottomY - topY;
        double spacerW = Math.Max(4.0, gutter);
        for (int g = 0; g < spacerCount; g++)
        {
            double gx = xPt + (g + 1) * colW + g * gutter;
            PdfLayoutEngine.RenderAtomic(mc.Spacer, gx, topY, spacerW, spanH, ctx, pageIndex);
        }
    }

    private static List<PdfLayoutNode> FlattenColumnItems(PdfLayoutNode root, double colW, PdfLayoutEngine.LayoutContext ctx)
    {
        var list = new List<PdfLayoutNode>();
        if (root is PdfColumnNode col)
        {
            for (int i = 0; i < col.Items.Count; i++)
            {
                if (i > 0 && col.SpacingPt > 0.0)
                    list.Add(new PdfSpacerNode(col.SpacingPt));
                list.Add(col.Items[i]);
            }
        }
        else
        {
            list.Add(root);
        }
        return list;
    }

    public static double MeasureInlinedHeight(
        PdfInlinedNode node,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        List<InlinedRow> rows = BuildInlinedRows(node, availWidthPt, ctx, pageIndex);
        double total = 0.0;
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) total += node.VerticalSpacingPt;
            total += rows[i].RowHeight;
        }
        return total;
    }

    public static void RenderFlowInlined(
        PdfInlinedNode node,
        double xPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx)
    {
        List<InlinedRow> rows = BuildInlinedRows(node, availWidthPt, ctx, ctx.CurrentPageIndex);
        for (int r = 0; r < rows.Count; r++)
        {
            if (ctx.StopPagingTriggered) break;
            double gap = r > 0 && !ctx.IsAtPageTop ? node.VerticalSpacingPt : 0.0;
            if (gap + rows[r].RowHeight > ctx.RemainingHeight + 0.5 && !ctx.IsAtPageTop)
            {
                ctx.AdvancePage();
                if (ctx.StopPagingTriggered) break;
                gap = 0.0;
            }
            ctx.CursorY += gap;
            RenderSingleInlinedRow(rows[r], node, xPt, availWidthPt, ctx.CursorY, ctx, ctx.CurrentPageIndex);
            ctx.CursorY += rows[r].RowHeight;
            ctx.TrackCursorY(ctx.CursorY);
        }
    }

    public static void RenderAtomicInlined(
        PdfInlinedNode node,
        double xPt,
        double yTopPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        List<InlinedRow> rows = BuildInlinedRows(node, availWidthPt, ctx, pageIndex);
        double curY = yTopPt;
        for (int r = 0; r < rows.Count; r++)
        {
            if (r > 0) curY += node.VerticalSpacingPt;
            RenderSingleInlinedRow(rows[r], node, xPt, availWidthPt, curY, ctx, pageIndex);
            curY += rows[r].RowHeight;
        }
    }

    private readonly record struct MeasuredInlinedItem(PdfLayoutNode Node, double WidthPt, double HeightPt);

    private sealed class InlinedRow
    {
        public List<MeasuredInlinedItem> Items { get; } = [];
        public double ItemsWidthSum { get; set; }
        public double RowHeight { get; set; }
    }

    private static List<InlinedRow> BuildInlinedRows(
        PdfInlinedNode node,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        var rows = new List<InlinedRow>();
        if (node.Items.Count == 0) return rows;

        var cur = new InlinedRow();
        foreach (PdfLayoutNode child in node.Items)
        {
            double intrinsicW = PdfLayoutEngine.MeasureNaturalChildWidth(child, availWidthPt, ctx);
            double itemW = intrinsicW > 0.0 ? Math.Min(availWidthPt, intrinsicW) : Math.Min(availWidthPt, 96.0);
            double itemH = Math.Max(10.0, PdfLayoutEngine.MeasureHeight(child, itemW, ctx, pageIndex));

            double needed = cur.Items.Count == 0
                ? itemW
                : cur.ItemsWidthSum + (cur.Items.Count * node.HorizontalSpacingPt) + itemW;
            if (cur.Items.Count > 0 && needed > availWidthPt + 0.5)
            {
                rows.Add(cur);
                cur = new InlinedRow();
            }

            cur.Items.Add(new MeasuredInlinedItem(child, itemW, itemH));
            cur.ItemsWidthSum += itemW;
            if (itemH > cur.RowHeight) cur.RowHeight = itemH;
        }

        if (cur.Items.Count > 0) rows.Add(cur);
        return rows;
    }

    private static void RenderSingleInlinedRow(
        InlinedRow row,
        PdfInlinedNode node,
        double xPt,
        double availWidthPt,
        double rowYTop,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        if (row.Items.Count == 0) return;

        int n = row.Items.Count;
        double baseGap = node.HorizontalSpacingPt;
        double usedWithGap = row.ItemsWidthSum + baseGap * Math.Max(0, n - 1);
        double free = Math.Max(0.0, availWidthPt - usedWithGap);

        double startX = xPt;
        double gap = baseGap;

        switch (node.Alignment)
        {
            case PdfInlinedAlignment.Center:
                startX = xPt + free * 0.5;
                break;
            case PdfInlinedAlignment.Right:
                startX = xPt + free;
                break;
            case PdfInlinedAlignment.SpaceBetween when n > 1:
                gap = Math.Max(0.0, (availWidthPt - row.ItemsWidthSum) / (n - 1));
                break;
            case PdfInlinedAlignment.SpaceAround:
                double slot = Math.Max(0.0, availWidthPt - row.ItemsWidthSum) / n;
                startX = xPt + slot * 0.5;
                gap = slot;
                break;
        }

        double curX = startX;
        foreach (MeasuredInlinedItem item in row.Items)
        {
            double itemY = node.Baseline switch
            {
                PdfInlinedBaseline.Middle => rowYTop + Math.Max(0.0, (row.RowHeight - item.HeightPt) * 0.5),
                PdfInlinedBaseline.Bottom => rowYTop + Math.Max(0.0, row.RowHeight - item.HeightPt),
                _ => rowYTop
            };
            PdfLayoutEngine.RenderAtomic(item.Node, curX, itemY, item.WidthPt, item.HeightPt, ctx, pageIndex);
            curX += item.WidthPt + gap;
        }
    }
}
