using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

internal static class PdfFlowContainersRenderer
{
    public static double MeasureMultiColumnHeight(
        PdfMultiColumnNode mc,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx,
        int pageIndex)
    {
        int cols = Math.Max(1, mc.Columns);
        double colW = Math.Max(20.0, (availWidthPt - mc.SpacingPt * (cols - 1)) / cols);
        double total = PdfLayoutEngine.MeasureHeight(mc.Content, colW, ctx, pageIndex);
        return cols > 1 ? total / cols : total;
    }

    public static void RenderMultiColumn(
        PdfMultiColumnNode mc,
        double xPt,
        double availWidthPt,
        PdfLayoutEngine.LayoutContext ctx)
    {
        int cols = Math.Max(1, mc.Columns);
        double gutter = mc.SpacingPt;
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
            double availColH = Math.Max(0.0, ctx.BodyBottomY - ctx.CursorY);
            PdfLayoutNode item = items[idx];

            if (item is PdfPageBreakNode)
            {
                idx++;
                AdvanceColumnOrPage(mc, xPt, colW, gutter, cols, ref col, ref bandTopY, ref lowestYOnBand, ctx);
                continue;
            }

            if (item is PdfRichTextNode rt)
            {
                List<PdfLayoutRichTextRenderer.WrappedRichLine> lines =
                    PdfLayoutRichTextRenderer.WrapRichText(rt.Builder, colW, ctx.FontRegistry, ctx.TokenReplacer);
                int lineIdx = 0;
                while (lineIdx < lines.Count)
                {
                    if (ctx.StopPagingTriggered) break;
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

                    if (!ctx.IsDryRun)
                    {
                        PdfLayoutRichTextRenderer.DrawLines(
                            ctx.CurrentCanvas.Stream, ctx.CurrentCanvas.HeightPt, ctx.CurrentPageIndex,
                            colX, colW, ctx.CursorY, lines, start, lineIdx - start,
                            rt.Builder.Alignment, ctx.FontRegistry, ctx.CurrentCanvas.LinkAnnotations, ctx.ResolveSectionPage);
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

            if (!ctx.IsDryRun)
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
        PdfLayoutEngine.LayoutContext ctx)
    {
        if (mc.Spacer is null || ctx.IsDryRun || spacerCount <= 0 || bottomY <= topY + 2.0) return;
        double spanH = bottomY - topY;
        double spacerW = Math.Max(4.0, gutter);
        for (int g = 0; g < spacerCount; g++)
        {
            double gx = xPt + (g + 1) * colW + g * gutter;
            PdfLayoutEngine.RenderAtomic(mc.Spacer, gx, topY, spacerW, spanH, ctx, ctx.CurrentPageIndex);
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
        if (ctx.IsDryRun || row.Items.Count == 0) return;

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
