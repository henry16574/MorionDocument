using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfLayoutEngine
{
    internal static int? ResolveSectionPage(this LayoutContext ctx, string sectionName) =>
        ctx.SectionRanges.TryGetValue(sectionName, out PdfSectionPageRange range) ? range.StartPageNumber : null;

    private static void RenderComposedDocumentCore(
        PdfDocumentBuilder doc,
        List<PdfPageCanvas> canvases,
        PdfFontFamilyRegistry fontRegistry,
        PdfStructureTreeBuilder? structTree = null)
    {
        if (doc.ComposeAction is null) return;

        var rootContainer = new PdfLayoutContainer();
        doc.ComposeAction(rootContainer);
        PdfLayoutNode rootNode = rootContainer.BuildNode();

        PdfPageSize baseSize = doc.ContinuousPageMode
            ? new PdfPageSize(doc.ContinuousWidthPt, doc.ContinuousMaxHeightPt)
            : doc.DefaultPageSize;
        PdfMargins margins = doc.DefaultMargins;
        double contentW = Math.Max(72.0, baseSize.WidthPt - margins.LeftPt - margins.RightPt);

        double hdrFirst = MeasureRegionReserve(doc.HeaderFirstPageDifferent ? doc.HeaderFirstPageComposeAction : doc.HeaderComposeAction, contentW, margins.TopPt, fontRegistry);
        double hdrOther = MeasureRegionReserve(doc.HeaderComposeAction, contentW, margins.TopPt, fontRegistry);
        double ftrFirst = MeasureRegionReserve(doc.FooterFirstPageDifferent ? doc.FooterFirstPageComposeAction : doc.FooterComposeAction, contentW, margins.BottomPt, fontRegistry);
        double ftrOther = MeasureRegionReserve(doc.FooterComposeAction, contentW, margins.BottomPt, fontRegistry);

        bool needsTwoPass = doc.ContinuousPageMode || TreeNeedsTwoPass(rootNode);
        var pass1Canvases = new List<PdfPageCanvas>();
        var ctx1 = CreateContext(doc, fontRegistry, pass1Canvases, baseSize, margins, hdrFirst, hdrOther, ftrFirst, ftrOther, isDryRun: needsTwoPass, structTree: needsTwoPass ? null : structTree);
        RenderFlow(rootNode, margins.LeftPt, contentW, ctx1);

        if (!needsTwoPass)
        {
            foreach (PdfPageCanvas c in pass1Canvases)
            {
                c.SectionRanges = ctx1.SectionRanges;
                canvases.Add(c);
            }
            return;
        }

        // Pass 2: resolve section ranges, {TotalPages}, dynamic contexts, or fitted continuous page height.
        PdfPageSize finalSize = doc.ContinuousPageMode
            ? new PdfPageSize(
                doc.ContinuousWidthPt,
                Math.Clamp(Math.Max(ctx1.MaxContentBottomY, hdrFirst + 24.0) + Math.Max(margins.BottomPt, ftrFirst) + 8.0, 72.0, doc.ContinuousMaxHeightPt))
            : baseSize;

        var ctx2 = CreateContext(doc, fontRegistry, canvases, finalSize, margins, hdrFirst, hdrOther, ftrFirst, ftrOther, isDryRun: false, structTree: structTree);
        ctx2.TotalPagesHint = Math.Max(1, pass1Canvases.Count);
        foreach (KeyValuePair<string, PdfSectionPageRange> kv in ctx1.SectionRanges)
            ctx2.SectionRanges[kv.Key] = kv.Value;

        RenderFlow(rootNode, margins.LeftPt, contentW, ctx2);
        foreach (PdfPageCanvas c in canvases)
            c.SectionRanges = ctx2.SectionRanges;
    }

    private static LayoutContext CreateContext(
        PdfDocumentBuilder doc,
        PdfFontFamilyRegistry fontRegistry,
        List<PdfPageCanvas> targetCanvases,
        PdfPageSize size,
        PdfMargins margins,
        double hdrFirst,
        double hdrOther,
        double ftrFirst,
        double ftrOther,
        bool isDryRun,
        PdfStructureTreeBuilder? structTree = null)
    {
        double firstTop = Math.Max(margins.TopPt, hdrFirst);
        double firstBottom = Math.Max(firstTop + 40.0, Math.Min(size.HeightPt - margins.BottomPt, size.HeightPt - ftrFirst));
        PdfPageCanvas firstCanvas = PdfCanvasRenderer.StartNewCanvas(
            size, margins, doc.DefaultBackgroundOptions, doc.DefaultWatermarkOptions,
            isFlow: true, bodyTopY: firstTop, bodyBottomY: firstBottom);
        firstCanvas.PageIndex = 0;
        targetCanvases.Add(firstCanvas);

        LayoutContext? ctx = null;
        ctx = new LayoutContext
        {
            Document = doc,
            FontRegistry = fontRegistry,
            Canvases = targetCanvases,
            CurrentCanvas = firstCanvas,
            PageSize = size,
            Margins = margins,
            FirstPageHeaderReservePt = hdrFirst,
            OtherPageHeaderReservePt = hdrOther,
            FirstPageFooterReservePt = ftrFirst,
            OtherPageFooterReservePt = ftrOther,
            CursorY = firstTop,
            IsDryRun = isDryRun,
            StructTree = isDryRun ? null : structTree,
            TokenReplacer = s => ReplaceComposedTokens(s, (ctx?.CurrentPageIndex ?? 0) + 1, ctx?.TotalPagesHint ?? 1, ctx?.SectionRanges)
        };
        if (doc.DefaultTextStyleAction is not null)
            ctx.DefaultTextStyleStack.Add(doc.DefaultTextStyleAction);
        return ctx;
    }

    internal static string ReplaceComposedTokens(
        string text,
        int pageNumber,
        int totalPages,
        IReadOnlyDictionary<string, PdfSectionPageRange>? sectionRanges)
    {
        string replaced = PdfCanvasRenderer.ReplacePageTokens(text, pageNumber, totalPages);
        if (sectionRanges is null || !replaced.Contains("{Section", StringComparison.Ordinal))
            return replaced;

        foreach (KeyValuePair<string, PdfSectionPageRange> kv in sectionRanges)
        {
            string startToken = $"{{SectionStart:{kv.Key}}}";
            string endToken = $"{{SectionEnd:{kv.Key}}}";
            if (replaced.Contains(startToken, StringComparison.Ordinal))
                replaced = replaced.Replace(startToken, kv.Value.StartPageNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            if (replaced.Contains(endToken, StringComparison.Ordinal))
                replaced = replaced.Replace(endToken, kv.Value.EndPageNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
        return replaced;
    }

    private static bool TreeNeedsTwoPass(PdfLayoutNode? node)
    {
        switch (node)
        {
            case null or PdfEmptyNode or PdfPageBreakNode or PdfSpacerNode or PdfHorizontalLineNode or PdfVerticalLineNode
                or PdfQrCodeNode or PdfBarcodeNode or PdfImageNode or PdfSvgNode or PdfChartNode or PdfEquationNode or PdfTableNode:
                return false;
            case PdfSectionNode or PdfSectionLinkNode or PdfDynamicNode:
                return true;
            case PdfComposableTableNode tblNode:
                return ComposableTableNeedsTwoPass(tblNode);
            case PdfRichTextNode rt:
                foreach (PdfTextSpanBuilder sp in rt.Builder.Spans)
                {
                    if (sp.SectionLinkName is not null ||
                        sp.Content.Contains("{TotalPages}", StringComparison.Ordinal) ||
                        sp.Content.Contains("{Section", StringComparison.Ordinal))
                        return true;
                }
                return false;
            case PdfDecorationNode d: return TreeNeedsTwoPass(d.Child);
            case PdfKeepTogetherNode k: return TreeNeedsTwoPass(k.Child);
            case PdfEnsureSpaceNode e: return TreeNeedsTwoPass(e.Child);
            case PdfShowOnceNode s: return TreeNeedsTwoPass(s.Child);
            case PdfSkipOnceNode sk: return TreeNeedsTwoPass(sk.Child);
            case PdfStopPagingNode sp: return TreeNeedsTwoPass(sp.Child);
            case PdfBlockDecorationNode bd: return TreeNeedsTwoPass(bd.Before) || TreeNeedsTwoPass(bd.Content) || TreeNeedsTwoPass(bd.After);
            case PdfMultiColumnNode mc: return TreeNeedsTwoPass(mc.Spacer) || TreeNeedsTwoPass(mc.Content);
            case PdfInlinedNode inl:
                foreach (PdfLayoutNode i in inl.Items) if (TreeNeedsTwoPass(i)) return true;
                return false;
            case PdfColumnNode col:
                foreach (PdfLayoutNode i in col.Items) if (TreeNeedsTwoPass(i)) return true;
                return false;
            case PdfRowNode row:
                foreach (PdfRowItemNode i in row.Items) if (TreeNeedsTwoPass(i.Child)) return true;
                return false;
            case PdfGridNode grid:
                foreach (PdfGridItemNode i in grid.SpanItems) if (TreeNeedsTwoPass(i.Child)) return true;
                return false;
            case PdfLayersNode layers:
                if (TreeNeedsTwoPass(layers.Primary)) return true;
                foreach (PdfLayoutNode u in layers.Underlays) if (TreeNeedsTwoPass(u)) return true;
                foreach (PdfLayoutNode o in layers.Overlays) if (TreeNeedsTwoPass(o)) return true;
                return false;
            case PdfWrapperLayoutNode wrapper:
                return TreeNeedsTwoPass(wrapper.Child);
            default:
                return false;
        }
    }

    private static bool ComposableTableNeedsTwoPass(PdfComposableTableNode tableNode)
    {
        if (TableCellsNeedTwoPass(tableNode.Builder.HeaderSection?.Cells)) return true;
        if (TableCellsNeedTwoPass(tableNode.Builder.BodyCells)) return true;
        if (TableCellsNeedTwoPass(tableNode.Builder.FooterSection?.Cells)) return true;
        return false;
    }

    private static bool TableCellsNeedTwoPass(IReadOnlyList<PdfComposableTableCellBuilder>? cells)
    {
        if (cells is null) return false;
        for (int i = 0; i < cells.Count; i++)
        {
            if (TreeNeedsTwoPass(cells[i].GetOrBuildNode()))
                return true;
        }
        return false;
    }

    private static double MeasureExtendedDecorationHeight(PdfDecorationNode dec, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        if (dec.ConditionalVisible == false) return 0.0;
        double boxW = ResolveDecorationTargetWidth(dec, availWidthPt, ctx);
        double innerW = dec.UnconstrainedFlag
            ? Math.Max(boxW - dec.PadLeftPt - dec.PadRightPt, 100_000.0)
            : Math.Max(8.0, boxW - dec.PadLeftPt - dec.PadRightPt);

        double contentH;
        if (dec.FixedHeightPt.HasValue)
        {
            contentH = dec.FixedHeightPt.Value;
        }
        else if (dec.AspectRatioValue.HasValue)
        {
            contentH = boxW / Math.Max(0.05, dec.AspectRatioValue.Value);
        }
        else
        {
            double childH = MeasureHeight(dec.Child, innerW, ctx, pageIndex);
            contentH = childH + dec.PadTopPt + dec.PadBottomPt;
        }

        if (dec.MinHeightPt.HasValue) contentH = Math.Max(contentH, dec.MinHeightPt.Value);
        if (!dec.UnconstrainedFlag && dec.MaxHeightPt.HasValue) contentH = Math.Min(contentH, dec.MaxHeightPt.Value);
        return contentH;
    }

    private static double ResolveDecorationTargetWidth(PdfDecorationNode dec, double availWidthPt, LayoutContext ctx)
    {
        if (dec.FixedWidthPt.HasValue)
            return dec.UnconstrainedFlag ? dec.FixedWidthPt.Value : Math.Min(availWidthPt, dec.FixedWidthPt.Value);

        double w = availWidthPt;
        if (dec.MaxWidthPt.HasValue) w = Math.Min(w, dec.MaxWidthPt.Value);
        if (dec.MinWidthPt.HasValue) w = Math.Max(dec.MinWidthPt.Value, Math.Min(w, availWidthPt));
        if ((dec.ShrinkFlag || (dec.HorizontalAlign != PdfHorizontalAlign.Stretch && !dec.ExtendHorizontalFlag)) && !dec.FixedWidthPt.HasValue)
        {
            double intrinsic = MeasureNaturalChildWidth(dec.Child, Math.Max(8.0, w - dec.PadLeftPt - dec.PadRightPt), ctx);
            if (intrinsic > 0.0)
                w = Math.Max(dec.MinWidthPt ?? 0.0, Math.Min(w, intrinsic + dec.PadLeftPt + dec.PadRightPt));
        }
        return w;
    }

    private static void RenderExtendedDecorationFlow(PdfDecorationNode dec, double xPt, double availWidthPt, LayoutContext ctx)
    {
        if (dec.ConditionalVisible == false) return;

        (double boxX, double boxW) = ResolveDecorationBoxXAndWidthV2(dec, xPt, availWidthPt, ctx);
        double innerW = dec.UnconstrainedFlag
            ? Math.Max(boxW - dec.PadLeftPt - dec.PadRightPt, 100_000.0)
            : Math.Max(8.0, boxW - dec.PadLeftPt - dec.PadRightPt);
        double totalH = dec.ExtendVerticalFlag
            ? Math.Max(MeasureExtendedDecorationHeight(dec, availWidthPt, ctx, ctx.CurrentPageIndex), ctx.RemainingHeight)
            : MeasureExtendedDecorationHeight(dec, availWidthPt, ctx, ctx.CurrentPageIndex);

        bool hasVisualChrome = HasVisualChrome(dec);
        if (totalH <= ctx.RemainingHeight + 0.5 || dec.FixedHeightPt.HasValue || dec.AspectRatioValue.HasValue || dec.ExtendVerticalFlag)
        {
            RenderExtendedDecorationAtomic(dec, xPt, ctx.CursorY, availWidthPt, Math.Min(totalH, Math.Max(totalH, ctx.RemainingHeight)), ctx, ctx.CurrentPageIndex);
            ctx.CursorY += totalH;
            ctx.TrackCursorY(ctx.CursorY);
            return;
        }

        if (hasVisualChrome && totalH <= ctx.FullPageBodyHeight && !ctx.IsAtPageTop)
        {
            ctx.AdvancePage();
            RenderExtendedDecorationAtomic(dec, xPt, ctx.CursorY, availWidthPt, totalH, ctx, ctx.CurrentPageIndex);
            ctx.CursorY += totalH;
            ctx.TrackCursorY(ctx.CursorY);
            return;
        }

        ctx.CursorY += dec.PadTopPt;
        RenderFlow(dec.Child, boxX + dec.PadLeftPt, innerW, ctx);
        ctx.CursorY = Math.Min(ctx.BodyBottomY, ctx.CursorY + dec.PadBottomPt);
        ctx.TrackCursorY(ctx.CursorY);
    }

    private static void RenderExtendedDecorationAtomic(
        PdfDecorationNode dec,
        double xPt,
        double yTopPt,
        double availWidthPt,
        double boxHeightPt,
        LayoutContext ctx,
        int pageIndex)
    {
        if (dec.ConditionalVisible == false) return;

        PdfPageCanvas canvas = ctx.CurrentCanvas;
        (double boxX, double boxW) = ResolveDecorationBoxXAndWidthV2(dec, xPt, availWidthPt, ctx);
        double drawH = Math.Max(dec.MinHeightPt ?? 0.0, dec.FixedHeightPt ?? boxHeightPt);
        if (dec.MaxHeightPt.HasValue) drawH = Math.Min(drawH, dec.MaxHeightPt.Value);

        double tl = dec.CornerTopLeftPt ?? dec.CornerRadiusPt;
        double tr = dec.CornerTopRightPt ?? dec.CornerRadiusPt;
        double br = dec.CornerBottomRightPt ?? dec.CornerRadiusPt;
        double bl = dec.CornerBottomLeftPt ?? dec.CornerRadiusPt;

        if (!ctx.IsDryRun)
        {
            bool pushedOuter = false;
            if (dec.OpacityValue is < 0.999)
            {
                string gs = canvas.RegisterOpacity(dec.OpacityValue.Value);
                canvas.Stream.Append("q ").Append(gs).Append(" gs\n");
                pushedOuter = true;
            }
            if (dec.Transform is { HasAny: true } tf)
            {
                if (!pushedOuter) { canvas.Stream.Append("q\n"); pushedOuter = true; }
                AppendPdfTransformCm(canvas.Stream, canvas.HeightPt, boxX + boxW * 0.5, yTopPt + drawH * 0.5, tf);
            }
            if (dec.ClipToBoundsFlag)
            {
                if (!pushedOuter) { canvas.Stream.Append("q\n"); pushedOuter = true; }
                PdfWriterEngine.AppendRoundedRectPathTopDown(canvas.Stream, canvas.HeightPt, boxX, yTopPt, boxW, drawH, tl, tr, br, bl);
                canvas.Stream.Append("W n\n");
            }

            if (dec.Shadow is not null)
            {
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Layout");
                PdfWriterEngine.DrawBoxShadowTopDown(
                    canvas.Stream, canvas.HeightPt, boxX, yTopPt, boxW, drawH,
                    tl, tr, br, bl,
                    dec.Shadow.BlurPt, dec.Shadow.OffsetXPt, dec.Shadow.OffsetYPt,
                    dec.Shadow.ColorHex, dec.Shadow.Opacity, canvas.RegisterOpacity);
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
            }

            if (dec.BackgroundGradient is not null)
            {
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Background");
                if (dec.BackgroundGradientIsRadial)
                    DrawRadialGradientBox(canvas, boxX, yTopPt, boxW, drawH, tl, tr, br, bl, dec.BackgroundGradient);
                else
                    DrawLinearGradientBox(canvas, boxX, yTopPt, boxW, drawH, tl, tr, br, bl, dec.BackgroundGradient);
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
            }
            else if (dec.BackgroundHex is not null)
            {
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Background");
                canvas.Stream.Append("q ");
                PdfWriterEngine.AppendColorOp(canvas.Stream, dec.BackgroundHex, false);
                canvas.Stream.Append(' ');
                PdfWriterEngine.AppendRoundedRectPathTopDown(canvas.Stream, canvas.HeightPt, boxX, yTopPt, boxW, drawH, tl, tr, br, bl);
                canvas.Stream.Append("f Q\n");
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
            }

            double tW = dec.BorderTopPt ?? dec.BorderThicknessPt;
            string? tHex = dec.BorderTopHex ?? dec.BorderColorHex;
            double rW = dec.BorderRightPt ?? dec.BorderThicknessPt;
            string? rHex = dec.BorderRightHex ?? dec.BorderColorHex;
            double bW = dec.BorderBottomPt ?? dec.BorderThicknessPt;
            string? bHex = dec.BorderBottomHex ?? dec.BorderColorHex;
            double lW = dec.BorderLeftPt ?? dec.BorderThicknessPt;
            string? lHex = dec.BorderLeftHex ?? dec.BorderColorHex;

            if ((tW > 0 && tHex is not null) || (rW > 0 && rHex is not null) || (bW > 0 && bHex is not null) || (lW > 0 && lHex is not null))
            {
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Layout");
                PdfWriterEngine.DrawBorderSidesTopDown(
                    canvas.Stream, canvas.HeightPt, boxX, yTopPt, boxW, drawH,
                    tW, tHex, rW, rHex, bW, bHex, lW, lHex,
                    tl, tr, br, bl, dec.BorderDashLengthPt, dec.BorderGapLengthPt);
                if (ctx.StructTree is not null && ctx.ArtifactDepth == 0) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
            }

            double innerW = dec.UnconstrainedFlag
                ? Math.Max(boxW - dec.PadLeftPt - dec.PadRightPt, 100_000.0)
                : Math.Max(8.0, boxW - dec.PadLeftPt - dec.PadRightPt);
            double innerH = Math.Max(0.0, drawH - dec.PadTopPt - dec.PadBottomPt);
            double childOffsetY = 0.0;
            double drawChildH = innerH;
            if (dec.VerticalAlign != PdfVerticalAlign.Top)
            {
                double childNaturalH = MeasureHeight(dec.Child, innerW, ctx, pageIndex);
                childOffsetY = dec.VerticalAlign switch
                {
                    PdfVerticalAlign.Middle => Math.Max(0.0, (innerH - childNaturalH) * 0.5),
                    PdfVerticalAlign.Bottom => Math.Max(0.0, innerH - childNaturalH),
                    _ => 0.0
                };
                drawChildH = Math.Min(innerH, childNaturalH);
            }

            if (dec.HorizontalAlign != PdfHorizontalAlign.Stretch && dec.Child is PdfRichTextNode rtNode)
            {
                TextAlignment overrideAlign = dec.HorizontalAlign switch
                {
                    PdfHorizontalAlign.Center => TextAlignment.Center,
                    PdfHorizontalAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
                RenderRichTextAtomic(rtNode, boxX + dec.PadLeftPt, yTopPt + dec.PadTopPt + childOffsetY, innerW, ctx, pageIndex, overrideAlign);
            }
            else
            {
                RenderAtomic(dec.Child, boxX + dec.PadLeftPt, yTopPt + dec.PadTopPt + childOffsetY, innerW, drawChildH, ctx, pageIndex);
            }

            if (dec.DebugLabel is not null)
            {
                string dHex = dec.DebugColorHex ?? "EF4444";
                PdfWriterEngine.DrawBorderSidesTopDown(canvas.Stream, canvas.HeightPt, boxX, yTopPt, boxW, drawH, 0.75, dHex, 0.75, dHex, 0.75, dHex, 0.75, dHex, 0, 0, 0, 0, 3.0, 2.0);
                double badgeW = Math.Min(boxW, Math.Max(28.0, dec.DebugLabel.Length * 4.5 + 8.0));
                PdfWriterEngine.DrawRectTopDown(canvas.Stream, canvas.HeightPt, boxX, yTopPt, badgeW, 11.0, dHex, null, 0.0, 0.0);
                PdfWriterEngine.DrawAlignedLineTopDown(canvas.Stream, canvas.HeightPt, dec.DebugLabel, boxX + 3.0, badgeW, yTopPt + 8.5, 6.8, PdfFontFamily.Bold, "FFFFFF", TextAlignment.Left);
            }

            if (dec.DebugPointerLabel is not null)
                DrawDebugPointerOverlay(canvas, boxX, yTopPt, boxW, dec.DebugPointerLabel, dec.DebugPointerColorHex);

            if (pushedOuter)
                canvas.Stream.Append("/GS0 gs Q\n");
        }
    }

    private static bool HasVisualChrome(PdfDecorationNode dec) =>
        dec.BackgroundHex is not null ||
        dec.BackgroundGradient is not null ||
        dec.Shadow is not null ||
        dec.BorderColorHex is not null ||
        dec.BorderTopHex is not null ||
        dec.BorderRightHex is not null ||
        dec.BorderBottomHex is not null ||
        dec.BorderLeftHex is not null ||
        dec.DebugLabel is not null ||
        dec.DebugPointerLabel is not null;

}
