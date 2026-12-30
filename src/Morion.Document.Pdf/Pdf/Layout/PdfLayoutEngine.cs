using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Equations;
using Morion.Document.Media;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Constraint-based two-phase (Measure + Paginated Draw) composable PDF layout engine supporting
/// <c>Column</c>, <c>Row</c>, <c>Grid</c>, <c>Layers</c>, styling decorations, dynamic <c>{PageNumber}</c>/<c>{TotalPages}</c>
/// headers &amp; footers, and pagination guards (<c>KeepTogether</c>, <c>EnsureSpace</c>, <c>ShowOnce</c>, <c>PageBreak</c>).
/// </summary>
internal static partial class PdfLayoutEngine
{
    internal sealed class LayoutContext
    {
        public required PdfDocumentBuilder Document { get; init; }
        public required PdfFontFamilyRegistry FontRegistry { get; init; }
        public required List<PdfPageCanvas> Canvases { get; init; }
        public required PdfPageCanvas CurrentCanvas { get; set; }
        public required PdfPageSize PageSize { get; init; }
        public required PdfMargins Margins { get; init; }
        public required double FirstPageHeaderReservePt { get; init; }
        public required double OtherPageHeaderReservePt { get; init; }
        public required double FirstPageFooterReservePt { get; init; }
        public required double OtherPageFooterReservePt { get; init; }
        public double CursorY { get; set; }
        public bool IsRepeatingRegion { get; set; }
        public Func<string, string>? TokenReplacer { get; set; }
        public HashSet<PdfShowOnceNode> RenderedShowOnce { get; } = [];
        public HashSet<PdfSkipOnceNode> SeenSkipOnce { get; } = [];
        public Dictionary<string, PdfSectionPageRange> SectionRanges { get; } = new(StringComparer.Ordinal);
        public int TotalPagesHint { get; set; } = 1;
        public bool IsDryRun { get; set; }
        public bool StopPagingTriggered { get; set; }
        public int ArtifactDepth { get; set; }
        public string? ActiveArtifactType { get; set; }
        public int MultiPageRowDepth { get; set; }
        public bool IsRightToLeft { get; set; }
        public PdfStructureTreeBuilder? StructTree { get; init; }
        public List<Action<PdfTextSpanBuilder>> DefaultTextStyleStack { get; } = [];
        private PdfTextSpanBuilder? _cachedDefaultSpan;
        private bool _defaultSpanDirty = true;

        public void PushDefaultTextStyle(Action<PdfTextSpanBuilder> styleAction)
        {
            DefaultTextStyleStack.Add(styleAction);
            _defaultSpanDirty = true;
        }

        public void PopDefaultTextStyle()
        {
            DefaultTextStyleStack.RemoveAt(DefaultTextStyleStack.Count - 1);
            _defaultSpanDirty = true;
        }

        public PdfTextSpanBuilder? GetCascadedDefaultSpan()
        {
            if (!_defaultSpanDirty) return _cachedDefaultSpan;
            _defaultSpanDirty = false;
            if (DefaultTextStyleStack.Count == 0)
            {
                _cachedDefaultSpan = null;
                return null;
            }

            var seed = new PdfTextSpanBuilder(string.Empty);
            for (int i = 0; i < DefaultTextStyleStack.Count; i++)
                DefaultTextStyleStack[i](seed);
            _cachedDefaultSpan = seed;
            return seed;
        }
        public List<string> ActiveOptionalLayerStack { get; } = [];
        public List<ActiveBlockDecorationFrame> ActiveBlockDecorations { get; } = [];
        public bool InBlockDecorationHook { get; set; }
        public double MaxContentBottomY { get; set; }

        internal sealed class ActiveBlockDecorationFrame(
            PdfLayoutNode? before,
            PdfLayoutNode? after,
            double xPt,
            double availWidthPt,
            double afterHeightPt)
        {
            public PdfLayoutNode? Before { get; } = before;
            public PdfLayoutNode? After { get; } = after;
            public double XPt { get; } = xPt;
            public double AvailWidthPt { get; } = availWidthPt;
            public double AfterHeightPt { get; } = afterHeightPt;
            public Dictionary<int, double> PageBeforeHeights { get; } = [];
            public Dictionary<int, double> PageAfterHeights { get; } = [];
            public HashSet<int> EmittedAfterPages { get; } = [];

            public double GetBeforeHeightForPage(int pageIndex) =>
                PageBeforeHeights.TryGetValue(pageIndex, out double h) ? h : 0.0;

            public double GetAfterHeightForPage(int pageIndex) =>
                PageAfterHeights.TryGetValue(pageIndex, out double h) ? h : 0.0;
        }

        public string? EnterOptionalLayer(string layerId)
        {
            if (IsDryRun) return null;
            IReadOnlyList<PdfOptionalLayerDefinition> layers = Document.OptionalLayers;
            for (int i = 0; i < layers.Count; i++)
            {
                if (string.Equals(layers[i].Id, layerId, StringComparison.Ordinal))
                {
                    string resName = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/OC{i + 1}");
                    ActiveOptionalLayerStack.Add(resName);
                    CurrentCanvas.Stream.Append("/OC ").Append(resName).Append(" BDC\n");
                    return resName;
                }
            }
            return null;
        }

        public void ExitOptionalLayer(string? resName)
        {
            if (IsDryRun || resName is null || ActiveOptionalLayerStack.Count == 0) return;
            CurrentCanvas.Stream.Append("EMC\n");
            ActiveOptionalLayerStack.RemoveAt(ActiveOptionalLayerStack.Count - 1);
        }

        public void CloseActiveOptionalLayers()
        {
            if (IsDryRun || ActiveOptionalLayerStack.Count == 0) return;
            for (int i = ActiveOptionalLayerStack.Count - 1; i >= 0; i--)
                CurrentCanvas.Stream.Append("EMC\n");
        }

        public void OpenActiveOptionalLayers()
        {
            if (IsDryRun || ActiveOptionalLayerStack.Count == 0) return;
            for (int i = 0; i < ActiveOptionalLayerStack.Count; i++)
                CurrentCanvas.Stream.Append("/OC ").Append(ActiveOptionalLayerStack[i]).Append(" BDC\n");
        }

        public int CurrentPageIndex
        {
            get
            {
                int idx = Canvases.IndexOf(CurrentCanvas);
                return idx >= 0 ? idx : Math.Max(0, Canvases.Count - 1);
            }
        }

        public double BodyTopY => CurrentCanvas.BodyTopY;
        public double BodyBottomY => CurrentCanvas.BodyBottomY;
        public double FullPageBodyHeight => Math.Max(40.0, BodyBottomY - BodyTopY);
        public double ActiveBlockHeaderReservePt
        {
            get
            {
                int curPage = CurrentPageIndex;
                double sum = 0.0;
                for (int i = 0; i < ActiveBlockDecorations.Count; i++)
                    sum += ActiveBlockDecorations[i].GetBeforeHeightForPage(curPage);
                return sum;
            }
        }
        public double ActiveBlockFooterReservePt
        {
            get
            {
                int curPage = CurrentPageIndex;
                double sum = 0.0;
                for (int i = 0; i < ActiveBlockDecorations.Count; i++)
                    sum += ActiveBlockDecorations[i].GetAfterHeightForPage(curPage);
                return sum;
            }
        }
        public double RemainingHeight => Document.ContinuousPageMode
            ? 1_000_000_000.0
            : Math.Max(0.0, BodyBottomY - ActiveBlockFooterReservePt - CursorY);
        public bool IsAtPageTop => CursorY <= BodyTopY + ActiveBlockHeaderReservePt + 1.0;

        public void TrackCursorY(double yPt)
        {
            if (yPt > MaxContentBottomY)
                MaxContentBottomY = yPt;
        }

        public void RecordSectionAppearance(string sectionName)
        {
            int page1 = CurrentPageIndex + 1;
            if (SectionRanges.TryGetValue(sectionName, out PdfSectionPageRange existing))
            {
                SectionRanges[sectionName] = existing with
                {
                    StartPageNumber = Math.Min(existing.StartPageNumber, page1),
                    EndPageNumber = Math.Max(existing.EndPageNumber, page1)
                };
            }
            else
            {
                SectionRanges[sectionName] = new PdfSectionPageRange(sectionName, page1, page1);
            }
        }

        public PdfPageCanvas AdvancePage()
        {
            if (Document.ContinuousPageMode)
            {
                // Continuous scroll documents stay on a single tall page; do not split across pages.
                return CurrentCanvas;
            }

            if (!InBlockDecorationHook && ActiveBlockDecorations.Count > 0)
            {
                InBlockDecorationHook = true;
                try
                {
                    int oldPageIdx = CurrentPageIndex;
                    double bottomCursor = CurrentCanvas.BodyBottomY;
                    for (int i = 0; i < ActiveBlockDecorations.Count; i++)
                    {
                        ActiveBlockDecorationFrame f = ActiveBlockDecorations[i];
                        if (f.After is not null)
                        {
                            double ah = f.PageAfterHeights.TryGetValue(oldPageIdx, out double cachedAh)
                                ? cachedAh
                                : MeasureHeight(f.After, f.AvailWidthPt, this, oldPageIdx);
                            f.PageAfterHeights[oldPageIdx] = ah;
                            double drawY = Math.Max(CurrentCanvas.BodyTopY, bottomCursor - ah);
                            if (f.EmittedAfterPages.Add(oldPageIdx))
                            {
                                RenderAtomic(f.After, f.XPt, drawY, f.AvailWidthPt, ah, this, oldPageIdx);
                            }
                            bottomCursor = drawY;
                        }
                    }
                }
                finally
                {
                    InBlockDecorationHook = false;
                }
            }

            CloseActiveOptionalLayers();

            int nextIdx = CurrentPageIndex + 1;
            PdfPageCanvas target;
            if (nextIdx < Canvases.Count)
            {
                target = Canvases[nextIdx];
                CurrentCanvas = target;
                CursorY = target.BodyTopY;
            }
            else
            {
                double hdrRes = nextIdx == 0 ? FirstPageHeaderReservePt : OtherPageHeaderReservePt;
                double ftrRes = nextIdx == 0 ? FirstPageFooterReservePt : OtherPageFooterReservePt;
                double bodyTop = Math.Max(Margins.TopPt, hdrRes);
                double bodyBottom = Math.Max(bodyTop + 40.0, Math.Min(PageSize.HeightPt - Margins.BottomPt, PageSize.HeightPt - ftrRes));

                target = PdfCanvasRenderer.StartNewCanvas(
                    PageSize, Margins, Document.DefaultBackgroundOptions, Document.DefaultWatermarkOptions,
                    isFlow: true, bodyTopY: bodyTop, bodyBottomY: bodyBottom);
                target.PageIndex = Canvases.Count;
                Canvases.Add(target);
                CurrentCanvas = target;
                CursorY = bodyTop;
            }

            OpenActiveOptionalLayers();

            if (!InBlockDecorationHook && ActiveBlockDecorations.Count > 0)
            {
                InBlockDecorationHook = true;
                try
                {
                    int newPageIdx = CurrentPageIndex;
                    for (int i = 0; i < ActiveBlockDecorations.Count; i++)
                    {
                        ActiveBlockDecorationFrame f = ActiveBlockDecorations[i];
                        if (f.Before is not null)
                        {
                            if (f.PageBeforeHeights.TryGetValue(newPageIdx, out double existingBeforeH))
                            {
                                CursorY += existingBeforeH;
                                TrackCursorY(CursorY);
                            }
                            else
                            {
                                double pageBeforeH = MeasureHeight(f.Before, f.AvailWidthPt, this, newPageIdx);
                                f.PageBeforeHeights[newPageIdx] = pageBeforeH;
                                RenderAtomic(f.Before, f.XPt, CursorY, f.AvailWidthPt, pageBeforeH, this, newPageIdx);
                                CursorY += pageBeforeH;
                                TrackCursorY(CursorY);
                            }
                        }

                        if (f.After is not null && !f.PageAfterHeights.ContainsKey(newPageIdx))
                        {
                            f.PageAfterHeights[newPageIdx] = MeasureHeight(f.After, f.AvailWidthPt, this, newPageIdx);
                        }
                    }
                }
                finally
                {
                    InBlockDecorationHook = false;
                }
            }

            return target;
        }
    }

    public static void RenderComposedDocument(
        PdfDocumentBuilder doc,
        List<PdfPageCanvas> canvases,
        PdfFontFamilyRegistry fontRegistry,
        PdfStructureTreeBuilder? structTree = null) =>
        RenderComposedDocumentCore(doc, canvases, fontRegistry, structTree);

    public static void RenderComposableHeaderOrFooter(
        PdfPageCanvas canvas,
        int pageIndex,
        int totalPages,
        Action<PdfLayoutContainer> configure,
        bool isHeader,
        PdfFontFamilyRegistry fontRegistry,
        PdfDocumentBuilder? document = null)
    {
        var container = new PdfLayoutContainer();
        configure(container);
        PdfLayoutNode node = container.BuildNode();

        double left = canvas.Margins.LeftPt;
        double contentW = Math.Max(72.0, canvas.WidthPt - canvas.Margins.LeftPt - canvas.Margins.RightPt);
        int pageNum = pageIndex + 1;
        Func<string, string> tokenReplacer = s => ReplaceComposedTokens(s, pageNum, totalPages, canvas.SectionRanges);

        PdfDocumentBuilder effectiveDoc = document ?? new PdfDocumentBuilder();
        var ctx = new LayoutContext
        {
            Document = effectiveDoc,
            FontRegistry = fontRegistry,
            Canvases = [canvas],
            CurrentCanvas = canvas,
            PageSize = new PdfPageSize(canvas.WidthPt, canvas.HeightPt),
            Margins = canvas.Margins,
            FirstPageHeaderReservePt = 0,
            OtherPageHeaderReservePt = 0,
            FirstPageFooterReservePt = 0,
            OtherPageFooterReservePt = 0,
            IsRepeatingRegion = true,
            TotalPagesHint = Math.Max(1, totalPages),
            TokenReplacer = tokenReplacer
        };
        if (effectiveDoc.DefaultTextStyleAction is not null)
            ctx.PushDefaultTextStyle(effectiveDoc.DefaultTextStyleAction);
        if (canvas.SectionRanges is not null)
        {
            foreach (KeyValuePair<string, PdfSectionPageRange> kv in canvas.SectionRanges)
                ctx.SectionRanges[kv.Key] = kv.Value;
        }

        // For ShowOnce inside repeating header/footer, skip rendering on pages > 1
        double measuredH = MeasureHeight(node, contentW, ctx, pageIndex);
        if (measuredH <= 0.01) return;

        double yTop = isHeader
            ? Math.Max(12.0, Math.Min(canvas.Margins.TopPt * 0.35, canvas.BodyTopY - measuredH - 4.0))
            : Math.Min(canvas.HeightPt - measuredH - 12.0, Math.Max(canvas.BodyBottomY + 6.0, canvas.HeightPt - canvas.Margins.BottomPt * 0.65));

        RenderAtomic(node, left, Math.Max(6.0, yTop), contentW, measuredH, ctx, pageIndex);
    }

    private static double MeasureRegionReserve(
        Action<PdfLayoutContainer>? action,
        double contentW,
        double baseMarginPt,
        PdfFontFamilyRegistry fontRegistry,
        PdfDocumentBuilder doc)
    {
        if (action is null) return 0.0;
        var container = new PdfLayoutContainer();
        action(container);
        PdfLayoutNode node = container.BuildNode();

        var dummyCanvas = new PdfPageCanvas(595.28, 841.89, new PdfMargins(), null, null, true);
        try
        {
            var ctx = new LayoutContext
            {
                Document = doc,
                FontRegistry = fontRegistry,
                Canvases = [dummyCanvas],
                CurrentCanvas = dummyCanvas,
                PageSize = PdfPageSize.A4Portrait,
                Margins = new PdfMargins(),
                FirstPageHeaderReservePt = 0,
                OtherPageHeaderReservePt = 0,
                FirstPageFooterReservePt = 0,
                OtherPageFooterReservePt = 0,
                TokenReplacer = static s => PdfCanvasRenderer.ReplacePageTokens(s, 999, 999)
            };
            if (doc.DefaultTextStyleAction is not null)
                ctx.PushDefaultTextStyle(doc.DefaultTextStyleAction);

            double h = MeasureHeight(node, contentW, ctx, 0);
            if (h <= 0.01) return 0.0;
            double padTop = Math.Max(12.0, baseMarginPt * 0.35);
            return padTop + h + 8.0;
        }
        finally
        {
            dummyCanvas.ReturnPooledStream();
        }
    }

    internal static double MeasureHeight(PdfLayoutNode node, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        switch (node)
        {
            case PdfEmptyNode or PdfPageBreakNode:
                return 0.0;
            case PdfSpacerNode sp:
                return sp.HeightPt;
            case PdfHorizontalLineNode hl:
                return hl.ThicknessPt + 6.0;
            case PdfShowOnceNode so:
                if (ctx.RenderedShowOnce.Contains(so) || (ctx.IsRepeatingRegion && pageIndex > 0))
                    return 0.0;
                return MeasureHeight(so.Child, availWidthPt, ctx, pageIndex);
            case PdfKeepTogetherNode kt:
                return MeasureHeight(kt.Child, availWidthPt, ctx, pageIndex);
            case PdfEnsureSpaceNode es:
                return MeasureHeight(es.Child, availWidthPt, ctx, pageIndex);
            case PdfRichTextNode rt:
                return MeasureRichTextHeight(rt, availWidthPt, ctx, pageIndex);
            case PdfImageNode img:
            {
                (_, double dh) = ComputeImageDrawSize(img, availWidthPt, ctx.FullPageBodyHeight);
                return dh;
            }
            case PdfSvgNode svg:
            {
                (_, double dh) = ComputeScaledBox(svg.WidthPt, svg.HeightPt, availWidthPt, ctx.FullPageBodyHeight);
                return dh;
            }
            case PdfChartNode ch:
            {
                (_, double dh) = ComputeScaledBox(ch.WidthPt, ch.HeightPt, availWidthPt, ctx.FullPageBodyHeight);
                return dh;
            }
            case PdfEquationNode eq:
            {
                MathRowNode ast = MathLatexParser.Parse(eq.Latex);
                (double _, double asc, double desc) = PdfMathVectorRenderer.Measure(ast, eq.Options.FontSizePt, ctx.FontRegistry);
                return Math.Max(22.0, asc + desc + 12.0);
            }
            case PdfTableNode tbl:
                return PdfCanvasRenderer.MeasureFullTableHeight(tbl.Table, availWidthPt);
            case PdfDecorationNode dec:
                return MeasureExtendedDecorationHeight(dec, availWidthPt, ctx, pageIndex);
            case PdfColumnNode col:
            {
                double sum = 0.0;
                int visible = 0;
                foreach (PdfLayoutNode item in col.Items)
                {
                    if (item is PdfShowOnceNode so && (ctx.RenderedShowOnce.Contains(so) || (ctx.IsRepeatingRegion && pageIndex > 0)))
                        continue;
                    double h = MeasureHeight(item, availWidthPt, ctx, pageIndex);
                    if (visible > 0) sum += col.SpacingPt;
                    sum += h;
                    visible++;
                }
                return sum;
            }
            case PdfRowNode row:
                return MeasureRowWithAutoItemsHeight(row, availWidthPt, ctx, pageIndex);
            case PdfGridNode grid:
                return MeasureGridWithSpansHeight(grid, availWidthPt, ctx, pageIndex);
            case PdfLayersNode layers:
            {
                if (layers.Primary is not null)
                    return MeasureHeight(layers.Primary, availWidthPt, ctx, pageIndex);
                double maxH = 0.0;
                foreach (PdfLayoutNode u in layers.Underlays) maxH = Math.Max(maxH, MeasureHeight(u, availWidthPt, ctx, pageIndex));
                foreach (PdfLayoutNode o in layers.Overlays) maxH = Math.Max(maxH, MeasureHeight(o, availWidthPt, ctx, pageIndex));
                return maxH;
            }
            default:
                return MeasureExtendedHeight(node, availWidthPt, ctx, pageIndex);
        }
    }

    internal static void RenderFlow(PdfLayoutNode node, double xPt, double availWidthPt, LayoutContext ctx)
    {
        if (ctx.StopPagingTriggered) return;
        switch (node)
        {
            case PdfEmptyNode:
                return;
            case PdfPageBreakNode:
                ctx.AdvancePage();
                return;
            case PdfSpacerNode sp:
                ctx.CursorY = Math.Min(ctx.BodyBottomY, ctx.CursorY + sp.HeightPt);
                ctx.TrackCursorY(ctx.CursorY);
                return;
            case PdfShowOnceNode so:
                if (ctx.IsRepeatingRegion && ctx.CurrentPageIndex > 0) return;
                if (!ctx.RenderedShowOnce.Add(so)) return;
                RenderFlow(so.Child, xPt, availWidthPt, ctx);
                return;
            case PdfEnsureSpaceNode es:
                if (ctx.RemainingHeight < es.MinHeightPt && !ctx.IsAtPageTop)
                    ctx.AdvancePage();
                RenderFlow(es.Child, xPt, availWidthPt, ctx);
                return;
            case PdfKeepTogetherNode kt:
            {
                double needed = MeasureHeight(kt.Child, availWidthPt, ctx, ctx.CurrentPageIndex);
                if (needed > ctx.RemainingHeight && !ctx.IsAtPageTop)
                    ctx.AdvancePage();
                if (needed <= ctx.RemainingHeight + 0.5)
                {
                    RenderAtomic(kt.Child, xPt, ctx.CursorY, availWidthPt, needed, ctx, ctx.CurrentPageIndex);
                    ctx.CursorY += needed;
                    ctx.TrackCursorY(ctx.CursorY);
                }
                else
                {
                    RenderFlow(kt.Child, xPt, availWidthPt, ctx);
                }
                return;
            }
            case PdfColumnNode col:
            {
                bool renderedAny = false;
                for (int i = 0; i < col.Items.Count; i++)
                {
                    if (ctx.StopPagingTriggered) break;
                    PdfLayoutNode item = col.Items[i];
                    if (item is PdfShowOnceNode so && ctx.RenderedShowOnce.Contains(so)) continue;
                    if (item is PdfPageBreakNode)
                    {
                        ctx.AdvancePage();
                        renderedAny = false;
                        continue;
                    }

                    if (renderedAny && col.SpacingPt > 0.0 && !ctx.IsAtPageTop)
                    {
                        if (ctx.CursorY + col.SpacingPt < ctx.BodyBottomY)
                            ctx.CursorY += col.SpacingPt;
                    }

                    double beforeY = ctx.CursorY;
                    int beforePage = ctx.CurrentPageIndex;
                    RenderFlow(item, xPt, availWidthPt, ctx);
                    if (ctx.CurrentPageIndex != beforePage || ctx.CursorY > beforeY + 0.01)
                        renderedAny = true;
                }
                return;
            }
            case PdfDecorationNode dec:
                RenderExtendedDecorationFlow(dec, xPt, availWidthPt, ctx);
                return;
            case PdfRowNode row:
                RenderRowWithAutoItemsFlow(row, xPt, availWidthPt, ctx);
                return;
            case PdfGridNode grid:
                RenderGridWithSpansFlow(grid, xPt, availWidthPt, ctx);
                return;
            case PdfLayersNode layers:
            {
                double h = MeasureHeight(layers, availWidthPt, ctx, ctx.CurrentPageIndex);
                if (h > ctx.RemainingHeight && !ctx.IsAtPageTop)
                    ctx.AdvancePage();
                RenderAtomic(layers, xPt, ctx.CursorY, availWidthPt, h, ctx, ctx.CurrentPageIndex);
                ctx.CursorY += h;
                ctx.TrackCursorY(ctx.CursorY);
                return;
            }
            case PdfRichTextNode rt:
                RenderRichTextFlow(rt, xPt, availWidthPt, ctx);
                return;
            case PdfTableNode tbl:
            {
                PdfPageCanvas cur = ctx.CurrentCanvas;
                ctx.CursorY = PdfCanvasRenderer.RenderFlowTable(
                    ctx.Canvases, ref cur, ctx.PageSize, ctx.Margins,
                    ctx.Document.DefaultBackgroundOptions, ctx.Document.DefaultWatermarkOptions,
                    tbl.Table, ctx.CursorY, ctx.BodyBottomY, availWidthPt, leftOverridePt: xPt,
                    mergeMeta: null, advancePage: ctx.AdvancePage);
                ctx.CurrentCanvas = cur;
                ctx.TrackCursorY(ctx.CursorY);
                return;
            }
            default:
                RenderExtendedFlow(node, xPt, availWidthPt, ctx);
                return;
        }
    }

    internal static void RenderAtomic(
        PdfLayoutNode node,
        double xPt,
        double yTopPt,
        double availWidthPt,
        double boxHeightPt,
        LayoutContext ctx,
        int pageIndex)
    {
        PdfPageCanvas canvas = ctx.CurrentCanvas;
        switch (node)
        {
            case PdfEmptyNode or PdfPageBreakNode or PdfSpacerNode:
                return;
            case PdfHorizontalLineNode hl:
                if (ctx.IsDryRun) return;
                if (ctx.StructTree is not null) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Layout");
                PdfWriterEngine.DrawDashedLineTopDown(canvas.Stream, canvas.HeightPt, xPt, yTopPt + 3.0, xPt + availWidthPt, yTopPt + 3.0, hl.ColorHex, hl.ThicknessPt, hl.DashLengthPt, hl.GapLengthPt);
                if (ctx.StructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
                return;
            case PdfShowOnceNode so:
                if (ctx.IsRepeatingRegion && pageIndex > 0) return;
                if (!ctx.IsRepeatingRegion && !ctx.RenderedShowOnce.Add(so)) return;
                RenderAtomic(so.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfKeepTogetherNode kt:
                RenderAtomic(kt.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfEnsureSpaceNode es:
                RenderAtomic(es.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfDecorationNode dec:
                RenderExtendedDecorationAtomic(dec, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfColumnNode col:
            {
                double curY = yTopPt;
                bool any = false;
                foreach (PdfLayoutNode item in col.Items)
                {
                    if (item is PdfShowOnceNode so && (ctx.RenderedShowOnce.Contains(so) || (ctx.IsRepeatingRegion && pageIndex > 0)))
                        continue;
                    double h = MeasureHeight(item, availWidthPt, ctx, pageIndex);
                    if (any && col.SpacingPt > 0.0) curY += col.SpacingPt;
                    RenderAtomic(item, xPt, curY, availWidthPt, h, ctx, pageIndex);
                    curY += h;
                    any = true;
                }
                return;
            }
            case PdfRowNode row:
                RenderRowWithAutoItemsAtomic(row, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            case PdfGridNode grid:
                RenderGridWithSpansAtomic(grid, xPt, yTopPt, availWidthPt, ctx, pageIndex);
                return;
            case PdfLayersNode layers:
            {
                foreach (PdfLayoutNode underlay in layers.Underlays)
                    RenderAtomic(underlay, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                if (layers.Primary is not null)
                    RenderAtomic(layers.Primary, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                foreach (PdfLayoutNode overlay in layers.Overlays)
                    RenderAtomic(overlay, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
            }
            case PdfRichTextNode rt:
                RenderRichTextAtomic(rt, xPt, yTopPt, availWidthPt, ctx, pageIndex, alignmentOverride: null);
                return;
            case PdfEquationNode eq:
            {
                if (ctx.IsDryRun) return;
                MathRowNode ast = MathLatexParser.Parse(eq.Latex);
                double boxH = Math.Max(22.0, boxHeightPt);
                if (!string.IsNullOrWhiteSpace(eq.Options.BackgroundHex))
                {
                    if (ctx.StructTree is not null && !ctx.IsDryRun) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Layout");
                    PdfWriterEngine.DrawRectTopDown(canvas.Stream, canvas.HeightPt, xPt, yTopPt, availWidthPt, boxH, eq.Options.BackgroundHex, null, 0.0, 4.0);
                    if (ctx.StructTree is not null && !ctx.IsDryRun) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
                }
                if (ctx.StructTree is not null && !ctx.IsDryRun)
                {
                    if (ctx.ArtifactDepth > 0) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, ctx.ActiveArtifactType);
                    else ctx.StructTree.BeginLeafMcid(canvas.Stream, pageIndex, "Formula", actualText: eq.Latex);
                }
                double boxY = canvas.HeightPt - yTopPt - boxH;
                PdfMathVectorRenderer.AppendEquationInRect(
                    canvas.Stream, ast, xPt, boxY, availWidthPt, boxH,
                    eq.Options.FontSizePt, eq.Options.ColorHex ?? DocumentFluentPalette.TextPrimary,
                    eq.Options.Alignment, eq.Options.EquationNumber, ctx.FontRegistry);
                EndMarkedContentIfNeeded(ctx);
                return;
            }
            case PdfImageNode img:
            {
                if (ctx.IsDryRun) return;
                (double dw, double dh) = ComputeImageDrawSize(img, availWidthPt, ctx.FullPageBodyHeight);
                BeginImageTaggedScopeIfNeeded(ctx, pageIndex, altText: null);
                try
                {
                    if (img.ImageInfo.Format == OoxmlImageFormat.Svg)
                    {
                        Func<double, string>? svgOpacity = ctx.Document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a
                            ? null
                            : canvas.RegisterOpacity;
                        PdfSvgVectorRenderer.RenderSvg(canvas.Stream, canvas.HeightPt, xPt, yTopPt, dw, dh, Encoding.UTF8.GetString(img.ImageBytes), svgOpacity, canvas.RegisterShading, ctx.FontRegistry);
                        return;
                    }
                    string res = canvas.RegisterImage(img.ImageBytes, img.ImageInfo);
                    string gs = img.Opacity < 0.9999 ? canvas.RegisterOpacity(img.Opacity) : "/GS0";
                    if (gs != "/GS0")
                    {
                        canvas.Stream.Append(CultureInfo.InvariantCulture,
                            $"q {gs} gs {PdfWriterEngine.FormatNum(dw)} 0 0 {PdfWriterEngine.FormatNum(dh)} {PdfWriterEngine.FormatNum(xPt)} {PdfWriterEngine.FormatNum(canvas.HeightPt - yTopPt - dh)} cm {res} Do /GS0 gs Q\n");
                    }
                    else
                    {
                        canvas.Stream.Append(CultureInfo.InvariantCulture,
                            $"q {PdfWriterEngine.FormatNum(dw)} 0 0 {PdfWriterEngine.FormatNum(dh)} {PdfWriterEngine.FormatNum(xPt)} {PdfWriterEngine.FormatNum(canvas.HeightPt - yTopPt - dh)} cm {res} Do Q\n");
                    }
                }
                finally
                {
                    EndMarkedContentIfNeeded(ctx);
                }
                return;
            }
            case PdfSvgNode svg:
            {
                if (ctx.IsDryRun) return;
                (double dw, double dh) = ComputeScaledBox(svg.WidthPt, svg.HeightPt, availWidthPt, ctx.FullPageBodyHeight);
                Func<double, string>? svgOpacity = ctx.Document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a
                    ? null
                    : canvas.RegisterOpacity;
                BeginImageTaggedScopeIfNeeded(ctx, pageIndex, "SVG graphic");
                try
                {
                    PdfSvgVectorRenderer.RenderSvg(canvas.Stream, canvas.HeightPt, xPt, yTopPt, dw, dh, svg.SvgXml, svgOpacity, canvas.RegisterShading, ctx.FontRegistry);
                }
                finally
                {
                    EndMarkedContentIfNeeded(ctx);
                }
                return;
            }
            case PdfChartNode ch:
            {
                if (ctx.IsDryRun) return;
                (double dw, double dh) = ComputeScaledBox(ch.WidthPt, ch.HeightPt, availWidthPt, ctx.FullPageBodyHeight);
                BeginImageTaggedScopeIfNeeded(ctx, pageIndex, string.IsNullOrWhiteSpace(ch.Chart.ChartTitle) ? "Chart" : ch.Chart.ChartTitle);
                try
                {
                    PdfCanvasRenderer.RenderChart(canvas, ch.Chart, xPt, yTopPt, dw, dh);
                }
                finally
                {
                    EndMarkedContentIfNeeded(ctx);
                }
                return;
            }
            case PdfTableNode tbl:
            {
                if (ctx.IsDryRun) return;
                double tableW = availWidthPt * (tbl.Table.WidthPercentValue / 100.0);
                PdfCanvasRenderer.RenderTableSlice(canvas, tbl.Table, xPt, yTopPt, tableW, 0, tbl.Table.Rows.Count);
                return;
            }
            default:
                RenderExtendedAtomic(node, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return;
        }
    }

    private static (double BoxX, double BoxW) ResolveDecorationBoxXAndWidth(
        PdfDecorationNode dec,
        double xPt,
        double availWidthPt,
        LayoutContext ctx)
    {
        double boxW = dec.MaxWidthPt.HasValue ? Math.Min(availWidthPt, dec.MaxWidthPt.Value) : availWidthPt;
        if (!dec.MaxWidthPt.HasValue && dec.HorizontalAlign != PdfHorizontalAlign.Stretch)
        {
            double intrinsic = MeasureIntrinsicWidth(dec.Child, Math.Max(8.0, availWidthPt - dec.PadLeftPt - dec.PadRightPt), ctx);
            if (intrinsic > 0.0)
                boxW = Math.Min(availWidthPt, intrinsic + dec.PadLeftPt + dec.PadRightPt);
        }

        double boxX = dec.HorizontalAlign switch
        {
            PdfHorizontalAlign.Center => xPt + Math.Max(0.0, (availWidthPt - boxW) * 0.5),
            PdfHorizontalAlign.Right => xPt + Math.Max(0.0, availWidthPt - boxW),
            _ => xPt
        };
        return (boxX, boxW);
    }

    private static double MeasureIntrinsicWidth(PdfLayoutNode child, double maxW, LayoutContext ctx) => child switch
    {
        PdfSvgNode svg => Math.Min(maxW, svg.WidthPt),
        PdfChartNode ch => Math.Min(maxW, ch.WidthPt),
        PdfImageNode img => ComputeImageDrawSize(img, maxW, ctx.FullPageBodyHeight).Width,
        PdfDecorationNode d when d.MaxWidthPt.HasValue => Math.Min(maxW, d.MaxWidthPt.Value),
        _ => 0.0
    };

    private static double[] ComputeRowItemWidths(PdfRowNode row, double availWidthPt)
    {
        int n = row.Items.Count;
        var widths = new double[n];
        double totalSpacing = row.SpacingPt * Math.Max(0, n - 1);
        double fixedSum = 0.0, weightSum = 0.0;

        for (int i = 0; i < n; i++)
        {
            if (row.Items[i].IsRelative) weightSum += Math.Max(0.001, row.Items[i].SizeOrWeight);
            else fixedSum += row.Items[i].SizeOrWeight;
        }

        double remaining = Math.Max(0.0, availWidthPt - totalSpacing - fixedSum);
        for (int i = 0; i < n; i++)
        {
            widths[i] = row.Items[i].IsRelative
                ? (weightSum > 0.0 ? remaining * (Math.Max(0.001, row.Items[i].SizeOrWeight) / weightSum) : 0.0)
                : Math.Min(availWidthPt, row.Items[i].SizeOrWeight);
            widths[i] = Math.Max(8.0, widths[i]);
        }
        return widths;
    }

    private static (double Width, double Height) ComputeImageDrawSize(PdfImageNode img, double availW, double availH)
    {
        double maxW = Math.Min(availW, img.MaxWidthPt ?? availW);
        double maxH = Math.Min(availH, img.MaxHeightPt ?? 320.0);
        double aspect = img.ImageInfo.HeightPx > 0 ? (double)img.ImageInfo.WidthPx / img.ImageInfo.HeightPx : 1.0;
        double dw = maxW, dh = dw / Math.Max(0.05, aspect);
        if (dh > maxH) { dh = maxH; dw = dh * aspect; }
        return (Math.Max(4.0, dw), Math.Max(4.0, dh));
    }

    private static (double Width, double Height) ComputeScaledBox(double reqW, double reqH, double availW, double availH)
    {
        double dw = Math.Min(availW, reqW);
        double scale = reqW > 0.0 ? dw / reqW : 1.0;
        double dh = reqH * scale;
        if (dh > availH)
        {
            dh = availH;
            dw = reqH > 0.0 ? reqW * (dh / reqH) : dw;
        }
        return (Math.Max(4.0, dw), Math.Max(4.0, dh));
    }
}
