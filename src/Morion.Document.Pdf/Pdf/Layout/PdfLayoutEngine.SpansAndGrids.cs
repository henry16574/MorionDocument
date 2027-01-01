using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfLayoutEngine
{
    private static (double BoxX, double BoxW) ResolveDecorationBoxXAndWidthV2(
        PdfDecorationNode dec, double xPt, double availWidthPt, LayoutContext ctx)
    {
        double boxW = ResolveDecorationTargetWidth(dec, availWidthPt, ctx);
        PdfHorizontalAlign effAlign = dec.AlignStartFlag
            ? (ctx.IsRightToLeft ? PdfHorizontalAlign.Right : PdfHorizontalAlign.Left)
            : dec.AlignEndFlag
                ? (ctx.IsRightToLeft ? PdfHorizontalAlign.Left : PdfHorizontalAlign.Right)
                : dec.HorizontalAlign;
        double boxX = effAlign switch
        {
            PdfHorizontalAlign.Center => xPt + Math.Max(0.0, (availWidthPt - boxW) * 0.5),
            PdfHorizontalAlign.Right => xPt + Math.Max(0.0, availWidthPt - boxW),
            _ => xPt
        };
        return (boxX, boxW);
    }

    private static void DrawLinearGradientBox(
        PdfPageCanvas canvas, double x, double yTop, double w, double h,
        double tl, double tr, double br, double bl, PdfGradientSpec grad)
    {
        double rad = grad.AngleDegrees * Math.PI / 180.0;
        double cx = x + w * 0.5;
        double cy = (canvas.HeightPt - yTop - h * 0.5);
        double dx = Math.Cos(rad) * w * 0.5;
        double dy = -Math.Sin(rad) * h * 0.5;
        IReadOnlyList<(double Offset, string Hex)> stops = grad.Stops is { Count: >= 2 }
            ? grad.Stops
            : [(0.0, grad.StartHex), (1.0, grad.EndHex)];
        string shDict = PdfWriterEngine.BuildLinearGradientShadingDict(
            cx - dx, cy - dy, cx + dx, cy + dy, stops);
        string shName = canvas.RegisterShading(shDict);
        canvas.Stream.Append("q ");
        PdfWriterEngine.AppendRoundedRectPathTopDown(canvas.Stream, canvas.HeightPt, x, yTop, w, h, tl, tr, br, bl);
        canvas.Stream.Append(CultureInfo.InvariantCulture, $"W n {shName} sh Q\n");
    }

    private static void AppendPdfTransformCm(StringBuilder sb, double pageH, double cx, double cyTop, PdfTransformSpec tf)
    {
        double cyPdf = pageH - cyTop;
        double sx = tf.ScaleX * (tf.FlipHorizontal ? -1.0 : 1.0);
        double sy = tf.ScaleY * (tf.FlipVertical ? -1.0 : 1.0);
        double rad = -tf.RotateDegrees * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double a = sx * cos;
        double b = sx * sin;
        double c = -sy * sin;
        double d = sy * cos;
        double tx = cx + tf.TranslateXPt - (a * cx + c * cyPdf);
        double ty = cyPdf - tf.TranslateYPt - (b * cx + d * cyPdf);
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(a)} {PdfWriterEngine.FormatNum(b)} {PdfWriterEngine.FormatNum(c)} {PdfWriterEngine.FormatNum(d)} {PdfWriterEngine.FormatNum(tx)} {PdfWriterEngine.FormatNum(ty)} cm\n");
    }

    private static double[] ComputeRowItemWidthsWithAuto(PdfRowNode row, double availWidthPt, LayoutContext ctx)
    {
        int n = row.Items.Count;
        var widths = new double[n];
        double totalSpacing = row.SpacingPt * Math.Max(0, n - 1);
        double fixedSum = 0.0, weightSum = 0.0;

        for (int i = 0; i < n; i++)
        {
            PdfRowItemNode item = row.Items[i];
            if (item.IsAuto)
            {
                double nw = MeasureNaturalChildWidth(item.Child, Math.Max(20.0, availWidthPt - totalSpacing - fixedSum), ctx);
                double clamped = nw > 0.0 ? Math.Clamp(nw, 16.0, availWidthPt) : 64.0;
                widths[i] = clamped;
                fixedSum += clamped;
            }
            else if (item.IsRelative)
            {
                weightSum += Math.Max(0.001, item.SizeOrWeight);
            }
            else
            {
                widths[i] = Math.Min(availWidthPt, item.SizeOrWeight);
                fixedSum += widths[i];
            }
        }

        double remaining = Math.Max(0.0, availWidthPt - totalSpacing - fixedSum);
        for (int i = 0; i < n; i++)
        {
            if (row.Items[i].IsRelative)
            {
                widths[i] = weightSum > 0.0 ? remaining * (Math.Max(0.001, row.Items[i].SizeOrWeight) / weightSum) : 8.0;
            }
            widths[i] = Math.Max(8.0, widths[i]);
        }
        return widths;
    }

    private static double MeasureRowWithAutoItemsHeight(PdfRowNode row, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        if (row.Items.Count == 0) return 0.0;
        double[] widths = ComputeRowItemWidthsWithAuto(row, availWidthPt, ctx);
        double maxH = 0.0;
        for (int i = 0; i < row.Items.Count; i++)
            maxH = Math.Max(maxH, MeasureHeight(row.Items[i].Child, widths[i], ctx, pageIndex));
        return maxH;
    }

    private static void RenderRowWithAutoItemsFlow(PdfRowNode row, double xPt, double availWidthPt, LayoutContext ctx) =>
        RenderRowMultiPageOrRtlFlow(row, xPt, availWidthPt, ctx);

    private static void RenderRowWithAutoItemsAtomic(PdfRowNode row, double xPt, double yTopPt, double availWidthPt, double boxHeightPt, LayoutContext ctx, int pageIndex) =>
        RenderRowWithRtlAtomic(row, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);

    private sealed record GridRowBand(List<(int Col, int Span, PdfLayoutNode Node)> Cells, double HeightPt);

    private static List<GridRowBand> LayoutGridBands(PdfGridNode grid, double availWidthPt, LayoutContext ctx, int pageIndex, out double hGap, out double vGap, out double colUnitW)
    {
        int cols = Math.Max(1, grid.Columns);
        hGap = grid.HorizontalSpacingPt ?? grid.SpacingPt;
        vGap = grid.VerticalSpacingPt ?? grid.SpacingPt;
        colUnitW = Math.Max(12.0, (availWidthPt - hGap * (cols - 1)) / cols);

        IReadOnlyList<PdfGridItemNode> source = grid.SpanItems.Count > 0 ? grid.SpanItems : BuildFallbackGridItems(grid.Items);
        var bands = new List<GridRowBand>();
        var curCells = new List<(int Col, int Span, PdfLayoutNode Node)>();
        int curCol = 0;

        foreach (PdfGridItemNode item in source)
        {
            int span = Math.Clamp(item.ColumnSpan, 1, cols);
            if (curCol + span > cols && curCells.Count > 0)
            {
                bands.Add(new GridRowBand(curCells, MeasureGridRowHeight(curCells, colUnitW, hGap, ctx, pageIndex)));
                curCells = [];
                curCol = 0;
            }
            curCells.Add((curCol, span, item.Child));
            curCol += span;
        }
        if (curCells.Count > 0)
            bands.Add(new GridRowBand(curCells, MeasureGridRowHeight(curCells, colUnitW, hGap, ctx, pageIndex)));
        return bands;
    }

    private static List<PdfGridItemNode> BuildFallbackGridItems(List<PdfLayoutNode> items)
    {
        var list = new List<PdfGridItemNode>(items.Count);
        foreach (PdfLayoutNode n in items) list.Add(new PdfGridItemNode(1, n));
        return list;
    }

    private static double MeasureGridRowHeight(List<(int Col, int Span, PdfLayoutNode Node)> rowCells, double colUnitW, double hGap, LayoutContext ctx, int pageIndex)
    {
        double rowH = 0.0;
        foreach (var (_, span, child) in rowCells)
        {
            double w = colUnitW * span + hGap * (span - 1);
            rowH = Math.Max(rowH, MeasureHeight(child, w, ctx, pageIndex));
        }
        return rowH;
    }

    private static double MeasureGridWithSpansHeight(PdfGridNode grid, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        List<GridRowBand> bands = LayoutGridBands(grid, availWidthPt, ctx, pageIndex, out _, out double vGap, out _);
        double total = 0.0;
        for (int i = 0; i < bands.Count; i++)
        {
            if (i > 0) total += vGap;
            total += bands[i].HeightPt;
        }
        return total;
    }

    private static void RenderGridWithSpansFlow(PdfGridNode grid, double xPt, double availWidthPt, LayoutContext ctx)
    {
        List<GridRowBand> bands = LayoutGridBands(grid, availWidthPt, ctx, ctx.CurrentPageIndex, out double hGap, out double vGap, out double colUnitW);
        for (int r = 0; r < bands.Count; r++)
        {
            if (ctx.StopPagingTriggered) break;
            GridRowBand band = bands[r];
            double spacingBefore = (r > 0 && !ctx.IsAtPageTop) ? vGap : 0.0;
            if (spacingBefore + band.HeightPt > ctx.RemainingHeight + 0.5 && !ctx.IsAtPageTop)
            {
                ctx.AdvancePage();
                if (ctx.StopPagingTriggered) break;
                spacingBefore = 0.0;
            }
            ctx.CursorY += spacingBefore;
            foreach (var (col, span, child) in band.Cells)
            {
                double cellX = xPt + col * (colUnitW + hGap);
                double cellW = colUnitW * span + hGap * (span - 1);
                RenderAtomic(child, cellX, ctx.CursorY, cellW, band.HeightPt, ctx, ctx.CurrentPageIndex);
            }
            ctx.CursorY += band.HeightPt;
            ctx.TrackCursorY(ctx.CursorY);
        }
    }

    private static void RenderGridWithSpansAtomic(PdfGridNode grid, double xPt, double yTopPt, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        List<GridRowBand> bands = LayoutGridBands(grid, availWidthPt, ctx, pageIndex, out double hGap, out double vGap, out double colUnitW);
        double curY = yTopPt;
        for (int r = 0; r < bands.Count; r++)
        {
            if (r > 0) curY += vGap;
            GridRowBand band = bands[r];
            foreach (var (col, span, child) in band.Cells)
            {
                double cellX = xPt + col * (colUnitW + hGap);
                double cellW = colUnitW * span + hGap * (span - 1);
                RenderAtomic(child, cellX, curY, cellW, band.HeightPt, ctx, pageIndex);
            }
            curY += band.HeightPt;
        }
    }

    internal static double MeasureNaturalChildWidth(PdfLayoutNode child, double maxW, LayoutContext ctx)
    {
        switch (child)
        {
            case PdfSvgNode svg:
                return Math.Min(maxW, svg.WidthPt);
            case PdfChartNode ch:
                return Math.Min(maxW, ch.WidthPt);
            case PdfQrCodeNode qr:
                return Math.Min(maxW, qr.SizePt);
            case PdfBarcodeNode bc:
                return Math.Min(maxW, bc.WidthPt);
            case PdfVectorCanvasNode vc:
                return Math.Min(maxW, vc.WidthPt);
            case PdfImageNode img:
                return ComputeImageDrawSize(img, maxW, ctx.FullPageBodyHeight).Width;
            case PdfDecorationNode d when d.ConditionalVisible == false:
                return 0.0;
            case PdfDecorationNode d when d.FixedWidthPt.HasValue:
                return Math.Min(maxW, d.FixedWidthPt.Value);
            case PdfDecorationNode d when d.MaxWidthPt.HasValue:
                return Math.Min(maxW, d.MaxWidthPt.Value);
            case PdfDecorationNode d:
                return MeasureNaturalChildWidth(d.Child, Math.Max(8.0, maxW - d.PadLeftPt - d.PadRightPt), ctx) is double cw && cw > 0
                    ? Math.Min(maxW, cw + d.PadLeftPt + d.PadRightPt)
                    : 0.0;
            case PdfSectionNode sec:
                return MeasureNaturalChildWidth(sec.Child, maxW, ctx);
            case PdfSectionLinkNode lnk:
                return MeasureNaturalChildWidth(lnk.Child, maxW, ctx);
            case PdfKeepTogetherNode kt:
                return MeasureNaturalChildWidth(kt.Child, maxW, ctx);
            case PdfEnsureSpaceNode es:
                return MeasureNaturalChildWidth(es.Child, maxW, ctx);
            case PdfShowOnceNode so:
                return MeasureNaturalChildWidth(so.Child, maxW, ctx);
            case PdfSkipOnceNode sk:
                return MeasureNaturalChildWidth(sk.Child, maxW, ctx);
            case PdfStopPagingNode sp:
                return MeasureNaturalChildWidth(sp.Child, maxW, ctx);
            case PdfLazyNode lazy:
                return MeasureNaturalChildWidth(MaterializeLazyNode(lazy), maxW, ctx);
            case PdfDefaultTextStyleNode dts:
                ctx.PushDefaultTextStyle(dts.Configure);
                try { return MeasureNaturalChildWidth(dts.Child, maxW, ctx); }
                finally { ctx.PopDefaultTextStyle(); }
            case PdfRtlScopeNode rtl:
            {
                bool prev = ctx.IsRightToLeft;
                ctx.IsRightToLeft = rtl.IsRightToLeft;
                try { return MeasureNaturalChildWidth(rtl.Child, maxW, ctx); }
                finally { ctx.IsRightToLeft = prev; }
            }
            case PdfWrapperLayoutNode wrapper:
                return MeasureNaturalChildWidth(wrapper.Child, maxW, ctx);
            case PdfRichTextNode rt:
                return MeasureRichTextSingleLineWidth(rt, maxW, ctx);
            default:
                return 0.0;
        }
    }

    private static double MeasureRichTextSingleLineWidth(PdfRichTextNode rt, double maxW, LayoutContext ctx)
    {
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = rt.HasInlineElements
            ? GetWrappedLinesWithInlineSlow(rt, maxW, ctx, ctx.CurrentPageIndex, ctx.GetCascadedDefaultSpan())
            : PdfLayoutRichTextRenderer.WrapRichText(
                rt.Builder, maxW, ctx.FontRegistry, ctx.TokenReplacer,
                ctx.IsRightToLeft, ctx.DefaultTextStyleStack,
                inlineElementMeasurer: null,
                cascadedDefaultSpan: ctx.GetCascadedDefaultSpan());
        double widest = 0.0;
        foreach (PdfLayoutRichTextRenderer.WrappedRichLine line in lines)
            if (line.TotalWidthPt > widest) widest = line.TotalWidthPt;
        return Math.Min(maxW, widest + 1.0);
    }

    private static double MeasureExtendedHeight(PdfLayoutNode node, double availWidthPt, LayoutContext ctx, int pageIndex) => node switch
    {
        PdfSkipOnceNode sk => ctx.IsRepeatingRegion
            ? (pageIndex == 0 ? 0.0 : MeasureHeight(sk.Child, availWidthPt, ctx, pageIndex))
            : (ctx.SeenSkipOnce.Contains(sk) ? MeasureHeight(sk.Child, availWidthPt, ctx, pageIndex) : 0.0),
        PdfStopPagingNode sp => MeasureHeight(sp.Child, availWidthPt, ctx, pageIndex),
        PdfVerticalLineNode => 18.0,
        PdfSectionNode sec => MeasureHeight(sec.Child, availWidthPt, ctx, pageIndex),
        PdfSectionLinkNode lnk => MeasureHeight(lnk.Child, availWidthPt, ctx, pageIndex),
        PdfBlockDecorationNode bd => (bd.Before is not null ? MeasureHeight(bd.Before, availWidthPt, ctx, pageIndex) : 0.0)
                                     + MeasureHeight(bd.Content, availWidthPt, ctx, pageIndex)
                                     + (bd.After is not null ? MeasureHeight(bd.After, availWidthPt, ctx, pageIndex) : 0.0),
        PdfDynamicNode => 36.0,
        PdfComposableTableNode tbl => PdfComposableTableRenderer.MeasureFullTableHeight(tbl, availWidthPt, ctx, pageIndex),
        PdfMultiColumnNode mc => PdfFlowContainersRenderer.MeasureMultiColumnHeight(mc, availWidthPt, ctx, pageIndex),
        PdfInlinedNode inl => PdfFlowContainersRenderer.MeasureInlinedHeight(inl, availWidthPt, ctx, pageIndex),
        PdfQrCodeNode qr => qr.SizePt,
        PdfBarcodeNode bc => bc.HeightPt,
        PdfSemanticTagNode or PdfRtlScopeNode or PdfDefaultTextStyleNode or PdfLazyNode or PdfVectorCanvasNode or PdfGradientLineNode or PdfOptionalLayerNode => MeasureSemanticAndVectorHeight(node, availWidthPt, ctx, pageIndex),
        _ => 0.0
    };

    private static void RenderExtendedFlow(PdfLayoutNode node, double xPt, double availWidthPt, LayoutContext ctx)
    {
        if (TryRenderSemanticAndVectorFlow(node, xPt, availWidthPt, ctx))
            return;

        switch (node)
        {
            case PdfSkipOnceNode sk:
                if (!ctx.SeenSkipOnce.Add(sk))
                    RenderFlow(sk.Child, xPt, availWidthPt, ctx);
                return;
            case PdfStopPagingNode sp:
            {
                int startPage = ctx.CurrentPageIndex;
                double h = MeasureHeight(sp.Child, availWidthPt, ctx, startPage);
                if (h <= ctx.RemainingHeight + 0.5)
                {
                    RenderAtomic(sp.Child, xPt, ctx.CursorY, availWidthPt, h, ctx, startPage);
                    ctx.CursorY += h;
                    ctx.TrackCursorY(ctx.CursorY);
                }
                else
                {
                    ctx.StopPagingTriggered = true;
                }
                return;
            }
            case PdfSectionNode sec:
                ctx.RecordSectionAppearance(sec.Name);
                RenderFlow(sec.Child, xPt, availWidthPt, ctx);
                ctx.RecordSectionAppearance(sec.Name);
                return;
            case PdfSectionLinkNode lnk:
            {
                double h = MeasureHeight(lnk.Child, availWidthPt, ctx, ctx.CurrentPageIndex);
                if (h > ctx.RemainingHeight && !ctx.IsAtPageTop) ctx.AdvancePage();
                double linkY = ctx.CursorY;
                RenderAtomic(lnk.Child, xPt, linkY, availWidthPt, h, ctx, ctx.CurrentPageIndex);
                int? targetPage = ctx.ResolveSectionPage(lnk.SectionName);
                if (targetPage.HasValue && h > 0.5 && !ctx.IsDryRun)
                {
                    PdfRect r = PdfRect.FromTopDown(xPt, linkY, availWidthPt, h, ctx.CurrentCanvas.HeightPt);
                    ctx.CurrentCanvas.LinkAnnotations.Add(new PdfLinkAnnotation(ctx.CurrentPageIndex, r, null, targetPage.Value));
                }
                ctx.CursorY += h;
                ctx.TrackCursorY(ctx.CursorY);
                return;
            }
            case PdfBlockDecorationNode bd:
            {
                double beforeH = bd.Before is not null ? MeasureHeight(bd.Before, availWidthPt, ctx, ctx.CurrentPageIndex) : 0.0;
                double afterH = bd.After is not null ? MeasureHeight(bd.After, availWidthPt, ctx, ctx.CurrentPageIndex) : 0.0;
                if (beforeH + afterH + 16.0 > ctx.RemainingHeight && !ctx.IsAtPageTop)
                {
                    ctx.AdvancePage();
                    beforeH = bd.Before is not null ? MeasureHeight(bd.Before, availWidthPt, ctx, ctx.CurrentPageIndex) : 0.0;
                    afterH = bd.After is not null ? MeasureHeight(bd.After, availWidthPt, ctx, ctx.CurrentPageIndex) : 0.0;
                }

                int startPageIdx = ctx.CurrentPageIndex;
                var frame = new LayoutContext.ActiveBlockDecorationFrame(bd.Before, bd.After, xPt, availWidthPt, afterH);
                if (bd.After is not null)
                    frame.PageAfterHeights[startPageIdx] = afterH;

                if (bd.Before is not null)
                {
                    frame.PageBeforeHeights[startPageIdx] = beforeH;
                    RenderAtomic(bd.Before, xPt, ctx.CursorY, availWidthPt, beforeH, ctx, startPageIdx);
                    ctx.CursorY += beforeH;
                    ctx.TrackCursorY(ctx.CursorY);
                }

                ctx.ActiveBlockDecorations.Add(frame);
                try
                {
                    RenderFlow(bd.Content, xPt, availWidthPt, ctx);
                }
                finally
                {
                    if (ctx.ActiveBlockDecorations.Count > 0)
                        ctx.ActiveBlockDecorations.RemoveAt(ctx.ActiveBlockDecorations.Count - 1);
                }

                if (bd.After is not null)
                {
                    int endPageIdx = ctx.CurrentPageIndex;
                    if (frame.EmittedAfterPages.Add(endPageIdx))
                    {
                        double endAfterH = frame.PageAfterHeights.TryGetValue(endPageIdx, out double cachedAfterH)
                            ? cachedAfterH
                            : MeasureHeight(bd.After, availWidthPt, ctx, endPageIdx);
                        double targetY = Math.Min(ctx.CursorY, Math.Max(ctx.BodyTopY, ctx.BodyBottomY - ctx.ActiveBlockFooterReservePt - endAfterH));
                        RenderAtomic(bd.After, xPt, targetY, availWidthPt, endAfterH, ctx, endPageIdx);
                        ctx.CursorY = Math.Max(ctx.CursorY, targetY + endAfterH);
                        ctx.TrackCursorY(ctx.CursorY);
                    }
                }
                return;
            }
            case PdfDynamicNode dyn:
            {
                bool hasMore;
                int guard = 0;
                do
                {
                    var dCtx = new PdfDynamicContext(ctx.CurrentPageIndex + 1, ctx.TotalPagesHint, availWidthPt, ctx.RemainingHeight, ctx.SectionRanges);
                    PdfDynamicComposeResult res = dyn.Component.Compose(dCtx);
                    PdfLayoutNode built = res.Content.BuildNode();
                    RenderFlow(built, xPt, availWidthPt, ctx);
                    hasMore = res.HasMoreContent && !ctx.StopPagingTriggered;
                    if (hasMore) ctx.AdvancePage();
                } while (hasMore && ++guard < 256);
                return;
            }
            case PdfComposableTableNode tbl:
                PdfComposableTableRenderer.RenderFlowTable(tbl, xPt, availWidthPt, ctx);
                return;
            case PdfMultiColumnNode mc:
                PdfFlowContainersRenderer.RenderMultiColumn(mc, xPt, availWidthPt, ctx);
                return;
            case PdfInlinedNode inl:
                PdfFlowContainersRenderer.RenderFlowInlined(inl, xPt, availWidthPt, ctx);
                return;
            default:
            {
                double h = MeasureHeight(node, availWidthPt, ctx, ctx.CurrentPageIndex);
                if (h > ctx.RemainingHeight && !ctx.IsAtPageTop) ctx.AdvancePage();
                RenderAtomic(node, xPt, ctx.CursorY, availWidthPt, h, ctx, ctx.CurrentPageIndex);
                ctx.CursorY += h;
                ctx.TrackCursorY(ctx.CursorY);
                return;
            }
        }
    }

    private static void RenderExtendedAtomic(
        PdfLayoutNode node, double xPt, double yTopPt, double availWidthPt, double boxHeightPt, LayoutContext ctx, int pageIndex)
    {
        PdfPageCanvas canvas = ctx.CurrentCanvas;
        if (TryRenderSemanticAndVectorAtomic(node, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex))
            return;

        switch (node)
        {
            case PdfSkipOnceNode sk:
                if (ctx.IsRepeatingRegion && pageIndex == 0) return;
                if (!ctx.IsRepeatingRegion && ctx.SeenSkipOnce.Add(sk)) return;
                RenderAtomic(sk.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfStopPagingNode sp:
                RenderAtomic(sp.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfVerticalLineNode vl:
                if (!ctx.IsDryRun)
                {
                    if (ctx.StructTree is not null) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Layout");
                    double cx = xPt + availWidthPt * 0.5;
                    PdfWriterEngine.DrawDashedLineTopDown(canvas.Stream, canvas.HeightPt, cx, yTopPt, cx, yTopPt + Math.Max(4.0, boxHeightPt), vl.ColorHex, vl.ThicknessPt, vl.DashLengthPt, vl.GapLengthPt);
                    if (ctx.StructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
                }
                return;
            case PdfSectionNode sec:
                ctx.RecordSectionAppearance(sec.Name);
                RenderAtomic(sec.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                ctx.RecordSectionAppearance(sec.Name);
                return;
            case PdfSectionLinkNode lnk:
                RenderAtomic(lnk.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                if (ctx.ResolveSectionPage(lnk.SectionName) is int secTarget && boxHeightPt > 0.5 && !ctx.IsDryRun)
                {
                    PdfRect r = PdfRect.FromTopDown(xPt, yTopPt, availWidthPt, boxHeightPt, canvas.HeightPt);
                    canvas.LinkAnnotations.Add(new PdfLinkAnnotation(pageIndex, r, null, secTarget));
                }
                return;
            case PdfBlockDecorationNode bd:
            {
                double curY = yTopPt;
                if (bd.Before is not null)
                {
                    double bh = MeasureHeight(bd.Before, availWidthPt, ctx, pageIndex);
                    RenderAtomic(bd.Before, xPt, curY, availWidthPt, bh, ctx, pageIndex);
                    curY += bh;
                }
                double ch = MeasureHeight(bd.Content, availWidthPt, ctx, pageIndex);
                RenderAtomic(bd.Content, xPt, curY, availWidthPt, ch, ctx, pageIndex);
                curY += ch;
                if (bd.After is not null)
                {
                    double ah = MeasureHeight(bd.After, availWidthPt, ctx, pageIndex);
                    RenderAtomic(bd.After, xPt, curY, availWidthPt, ah, ctx, pageIndex);
                }
                return;
            }
            case PdfDynamicNode dyn:
            {
                var dCtx = new PdfDynamicContext(pageIndex + 1, ctx.TotalPagesHint, availWidthPt, boxHeightPt, ctx.SectionRanges);
                PdfLayoutNode built = dyn.Component.Compose(dCtx).Content.BuildNode();
                RenderAtomic(built, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            }
            case PdfComposableTableNode tbl:
                PdfComposableTableRenderer.RenderAtomicTable(tbl, xPt, yTopPt, availWidthPt, ctx, pageIndex);
                return;
            case PdfInlinedNode inl:
                PdfFlowContainersRenderer.RenderAtomicInlined(inl, xPt, yTopPt, availWidthPt, ctx, pageIndex);
                return;
            case PdfMultiColumnNode mc:
                PdfFlowContainersRenderer.RenderAtomicMultiColumn(mc, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfQrCodeNode qr:
                if (!ctx.IsDryRun)
                {
                    BeginImageTaggedScopeIfNeeded(ctx, pageIndex, $"QR Code: {qr.Payload}");
                    try
                    {
                        PdfQrCodeEncoder.RenderPdfVector(canvas.Stream, canvas.HeightPt, xPt, yTopPt, Math.Min(availWidthPt, qr.SizePt), qr.Payload, qr.ErrorCorrection, qr.ForegroundHex, qr.BackgroundHex, qr.QuietZoneModules);
                    }
                    finally
                    {
                        EndMarkedContentIfNeeded(ctx);
                    }
                }
                return;
            case PdfBarcodeNode bc:
                if (!ctx.IsDryRun)
                {
                    BeginImageTaggedScopeIfNeeded(ctx, pageIndex, $"Barcode: {bc.Payload}");
                    try
                    {
                        PdfBarcodeEncoder.RenderPdfVector(canvas.Stream, canvas.HeightPt, xPt, yTopPt, Math.Min(availWidthPt, bc.WidthPt), bc.HeightPt, bc.Payload, bc.Symbology, bc.ShowLabel, bc.ForegroundHex, bc.BackgroundHex);
                    }
                    finally
                    {
                        EndMarkedContentIfNeeded(ctx);
                    }
                }
                return;
        }
    }
}
