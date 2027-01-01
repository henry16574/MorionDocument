using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfLayoutEngine
{
    private static readonly ConditionalWeakTable<PdfLazyNode, PdfLayoutNode> LazyNodeCache = new();

    private static PdfLayoutNode MaterializeLazyNode(PdfLazyNode lazy) =>
        LazyNodeCache.GetValue(lazy, static node =>
        {
            var container = new PdfLayoutContainer();
            node.Factory(container);
            return container.BuildNode();
        });

    internal static double MeasureSemanticAndVectorHeight(PdfLayoutNode node, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        switch (node)
        {
            case PdfSemanticTagNode sem:
                return MeasureHeight(sem.Child, availWidthPt, ctx, pageIndex);
            case PdfRtlScopeNode rtl:
            {
                bool prev = ctx.IsRightToLeft;
                ctx.IsRightToLeft = rtl.IsRightToLeft;
                try { return MeasureHeight(rtl.Child, availWidthPt, ctx, pageIndex); }
                finally { ctx.IsRightToLeft = prev; }
            }
            case PdfDefaultTextStyleNode dts:
            {
                ctx.PushDefaultTextStyle(dts.Configure);
                try { return MeasureHeight(dts.Child, availWidthPt, ctx, pageIndex); }
                finally { ctx.PopDefaultTextStyle(); }
            }
            case PdfLazyNode lazy:
                return MeasureHeight(MaterializeLazyNode(lazy), availWidthPt, ctx, pageIndex);
            case PdfVectorCanvasNode vc:
                return vc.HeightPt;
            case PdfGradientLineNode gl:
                return gl.IsVertical ? 24.0 : gl.ThicknessPt + 6.0;
            case PdfOptionalLayerNode ocl:
                return MeasureHeight(ocl.Child, availWidthPt, ctx, pageIndex);
            default:
                return 0.0;
        }
    }

    internal static bool TryRenderSemanticAndVectorFlow(PdfLayoutNode node, double xPt, double availWidthPt, LayoutContext ctx)
    {
        switch (node)
        {
            case PdfSemanticTagNode sem:
                if (sem.TagSpec.IsArtifact || ctx.StructTree is null || ctx.IsDryRun)
                {
                    string? prevArtifactType = ctx.ActiveArtifactType;
                    if (sem.TagSpec.IsArtifact)
                    {
                        ctx.ArtifactDepth++;
                        ctx.ActiveArtifactType = sem.TagSpec.ArtifactType ?? prevArtifactType;
                    }
                    try { RenderFlow(sem.Child, xPt, availWidthPt, ctx); }
                    finally
                    {
                        if (sem.TagSpec.IsArtifact)
                        {
                            ctx.ArtifactDepth--;
                            ctx.ActiveArtifactType = prevArtifactType;
                        }
                    }
                }
                else
                {
                    ctx.StructTree.PushElement(
                        sem.TagSpec.Role,
                        sem.TagSpec.AltText,
                        sem.TagSpec.ActualText,
                        sem.TagSpec.Language ?? ctx.Document.DocumentLanguageTag,
                        ctx.CurrentPageIndex);
                    try { RenderFlow(sem.Child, xPt, availWidthPt, ctx); }
                    finally { ctx.StructTree.PopElement(); }
                }
                return true;

            case PdfRtlScopeNode rtl:
            {
                bool prev = ctx.IsRightToLeft;
                ctx.IsRightToLeft = rtl.IsRightToLeft;
                try { RenderFlow(rtl.Child, xPt, availWidthPt, ctx); }
                finally { ctx.IsRightToLeft = prev; }
                return true;
            }

            case PdfDefaultTextStyleNode dts:
                ctx.PushDefaultTextStyle(dts.Configure);
                try { RenderFlow(dts.Child, xPt, availWidthPt, ctx); }
                finally { ctx.PopDefaultTextStyle(); }
                return true;

            case PdfLazyNode lazy:
                RenderFlow(MaterializeLazyNode(lazy), xPt, availWidthPt, ctx);
                return true;

            case PdfVectorCanvasNode vc:
            {
                if (vc.HeightPt > ctx.RemainingHeight && !ctx.IsAtPageTop) ctx.AdvancePage();
                TryRenderSemanticAndVectorAtomic(vc, xPt, ctx.CursorY, availWidthPt, vc.HeightPt, ctx, ctx.CurrentPageIndex);
                ctx.CursorY += vc.HeightPt;
                ctx.TrackCursorY(ctx.CursorY);
                return true;
            }

            case PdfGradientLineNode gl:
            {
                double h = gl.IsVertical ? 24.0 : gl.ThicknessPt + 6.0;
                if (h > ctx.RemainingHeight && !ctx.IsAtPageTop) ctx.AdvancePage();
                TryRenderSemanticAndVectorAtomic(gl, xPt, ctx.CursorY, availWidthPt, h, ctx, ctx.CurrentPageIndex);
                ctx.CursorY += h;
                ctx.TrackCursorY(ctx.CursorY);
                return true;
            }

            case PdfOptionalLayerNode ocl:
            {
                string? res = ctx.EnterOptionalLayer(ocl.LayerId);
                try { RenderFlow(ocl.Child, xPt, availWidthPt, ctx); }
                finally { ctx.ExitOptionalLayer(res); }
                return true;
            }

            default:
                return false;
        }
    }

    internal static bool TryRenderSemanticAndVectorAtomic(
        PdfLayoutNode node,
        double xPt,
        double yTopPt,
        double availWidthPt,
        double boxHeightPt,
        LayoutContext ctx,
        int pageIndex)
    {
        switch (node)
        {
            case PdfSemanticTagNode sem:
                if (sem.TagSpec.IsArtifact || ctx.StructTree is null || ctx.IsDryRun)
                {
                    string? prevArtifactType = ctx.ActiveArtifactType;
                    if (sem.TagSpec.IsArtifact)
                    {
                        ctx.ArtifactDepth++;
                        ctx.ActiveArtifactType = sem.TagSpec.ArtifactType ?? prevArtifactType;
                    }
                    try { RenderAtomic(sem.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex); }
                    finally
                    {
                        if (sem.TagSpec.IsArtifact)
                        {
                            ctx.ArtifactDepth--;
                            ctx.ActiveArtifactType = prevArtifactType;
                        }
                    }
                }
                else
                {
                    ctx.StructTree.PushElement(
                        sem.TagSpec.Role,
                        sem.TagSpec.AltText,
                        sem.TagSpec.ActualText,
                        sem.TagSpec.Language ?? ctx.Document.DocumentLanguageTag,
                        pageIndex);
                    try { RenderAtomic(sem.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex); }
                    finally { ctx.StructTree.PopElement(); }
                }
                return true;

            case PdfRtlScopeNode rtl:
            {
                bool prev = ctx.IsRightToLeft;
                ctx.IsRightToLeft = rtl.IsRightToLeft;
                try { RenderAtomic(rtl.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex); }
                finally { ctx.IsRightToLeft = prev; }
                return true;
            }

            case PdfDefaultTextStyleNode dts:
                ctx.PushDefaultTextStyle(dts.Configure);
                try { RenderAtomic(dts.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex); }
                finally { ctx.PopDefaultTextStyle(); }
                return true;

            case PdfOptionalLayerNode ocl:
            {
                string? res = ctx.EnterOptionalLayer(ocl.LayerId);
                try { RenderAtomic(ocl.Child, xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex); }
                finally { ctx.ExitOptionalLayer(res); }
                return true;
            }

            case PdfLazyNode lazy:
                RenderAtomic(MaterializeLazyNode(lazy), xPt, yTopPt, availWidthPt, boxHeightPt, ctx, pageIndex);
                return true;

            case PdfVectorCanvasNode vc:
                if (!ctx.IsDryRun)
                {
                    PdfPageCanvas canvas = ctx.CurrentCanvas;
                    double drawW = Math.Min(availWidthPt, vc.WidthPt);
                    var vectorCanvas = new PdfVectorCanvas(
                        xPt, yTopPt, drawW, vc.HeightPt, canvas.HeightPt,
                        canvas.RegisterOpacity, ctx.FontRegistry);
                    vc.Draw(vectorCanvas);
                    string finalized = vectorCanvas.FinalizeStream();
                    BeginImageTaggedScopeIfNeeded(ctx, pageIndex, "Vector graphic");
                    try
                    {
                        canvas.Stream.Append(finalized);
                    }
                    finally
                    {
                        EndMarkedContentIfNeeded(ctx);
                    }
                }
                return true;

            case PdfGradientLineNode gl:
                if (!ctx.IsDryRun)
                {
                    if (ctx.StructTree is not null) PdfStructureTreeBuilder.BeginArtifact(ctx.CurrentCanvas.Stream, "Layout");
                    RenderGradientLine(ctx.CurrentCanvas, xPt, yTopPt, availWidthPt, Math.Max(4.0, boxHeightPt), gl);
                    if (ctx.StructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(ctx.CurrentCanvas.Stream);
                }
                return true;

            default:
                return false;
        }
    }

    internal static (double WidthPt, double HeightPt) MeasureInlineElementBox(
        PdfLayoutNode elementNode,
        double maxWidthPt,
        LayoutContext ctx,
        int pageIndex)
    {
        double targetW = Math.Max(12.0, maxWidthPt);
        if (elementNode is PdfDecorationNode dec && dec.FixedWidthPt.HasValue)
            targetW = Math.Min(targetW, dec.FixedWidthPt.Value);
        else if (elementNode is PdfVectorCanvasNode vc)
            targetW = Math.Min(targetW, vc.WidthPt);
        else
        {
            double nat = MeasureNaturalChildWidth(elementNode, targetW, ctx);
            if (nat > 0.0) targetW = Math.Min(targetW, nat);
        }

        double h = MeasureHeight(elementNode, targetW, ctx, pageIndex);
        return (targetW, Math.Max(10.0, h));
    }

    internal static void RenderRowMultiPageOrRtlFlow(PdfRowNode row, double xPt, double availWidthPt, LayoutContext ctx)
    {
        if (row.Items.Count == 0) return;

        double[] widths = ComputeRowItemWidthsWithAuto(row, availWidthPt, ctx);
        double[] xs = ComputeRowItemPositions(row, widths, xPt, availWidthPt, ctx.IsRightToLeft);
        double rowH = 0.0;
        for (int i = 0; i < row.Items.Count; i++)
            rowH = Math.Max(rowH, MeasureHeight(row.Items[i].Child, widths[i], ctx, ctx.CurrentPageIndex));

        if (rowH <= ctx.RemainingHeight + 0.5)
        {
            RenderRowPositionedAtomic(row, xs, widths, ctx.CursorY, rowH, ctx, ctx.CurrentPageIndex);
            ctx.CursorY += rowH;
            ctx.TrackCursorY(ctx.CursorY);
            return;
        }

        if (rowH <= ctx.FullPageBodyHeight + 0.5)
        {
            if (!ctx.IsAtPageTop) ctx.AdvancePage();
            RenderRowPositionedAtomic(row, xs, widths, ctx.CursorY, rowH, ctx, ctx.CurrentPageIndex);
            ctx.CursorY += rowH;
            ctx.TrackCursorY(ctx.CursorY);
            return;
        }

        // Tall multi-page row continuation: flow each column independently across shared pages.
        int startPageIndex = ctx.CurrentPageIndex;
        double startY = ctx.CursorY;
        int furthestPageIndex = startPageIndex;
        double furthestBottomY = startY;
        bool layersOpenOnCurrent = true;

        ctx.MultiPageRowDepth++;
        try
        {
            for (int i = 0; i < row.Items.Count; i++)
            {
                if (i > 0)
                {
                    if (layersOpenOnCurrent)
                    {
                        ctx.CloseActiveOptionalLayers();
                        layersOpenOnCurrent = false;
                    }
                    ctx.CurrentCanvas = ctx.Canvases[startPageIndex];
                    ctx.OpenActiveOptionalLayers();
                    layersOpenOnCurrent = true;
                }

                ctx.CursorY = startY;
                RenderFlow(row.Items[i].Child, xs[i], widths[i], ctx);

                if (ctx.CurrentPageIndex > furthestPageIndex)
                {
                    furthestPageIndex = ctx.CurrentPageIndex;
                    furthestBottomY = ctx.CursorY;
                }
                else if (ctx.CurrentPageIndex == furthestPageIndex && ctx.CursorY > furthestBottomY)
                {
                    furthestBottomY = ctx.CursorY;
                }
            }
        }
        finally
        {
            ctx.MultiPageRowDepth--;
            if (ctx.CurrentPageIndex != furthestPageIndex)
            {
                if (layersOpenOnCurrent)
                {
                    ctx.CloseActiveOptionalLayers();
                    layersOpenOnCurrent = false;
                }
                ctx.CurrentCanvas = ctx.Canvases[furthestPageIndex];
            }
            if (!layersOpenOnCurrent)
            {
                ctx.OpenActiveOptionalLayers();
            }
        }

        ctx.CursorY = furthestBottomY;
        ctx.TrackCursorY(ctx.CursorY);
    }

    internal static void RenderRowWithRtlAtomic(PdfRowNode row, double xPt, double yTopPt, double availWidthPt, double boxHeightPt, LayoutContext ctx, int pageIndex)
    {
        if (row.Items.Count == 0) return;
        double[] widths = ComputeRowItemWidthsWithAuto(row, availWidthPt, ctx);
        double[] xs = ComputeRowItemPositions(row, widths, xPt, availWidthPt, ctx.IsRightToLeft);
        RenderRowPositionedAtomic(row, xs, widths, yTopPt, boxHeightPt, ctx, pageIndex);
    }

    internal static void DrawRadialGradientBox(
        PdfPageCanvas canvas, double x, double yTop, double w, double h,
        double tl, double tr, double br, double bl, PdfGradientSpec grad)
    {
        double cx = x + w * 0.5;
        double cy = canvas.HeightPt - yTop - h * 0.5;
        double rEnd = Math.Max(2.0, double.Hypot(w * 0.5, h * 0.5));
        IReadOnlyList<(double Offset, string Hex)> stops = grad.Stops is { Count: >= 2 }
            ? grad.Stops
            : [(0.0, grad.StartHex), (1.0, grad.EndHex)];
        string shDict = PdfWriterEngine.BuildRadialGradientShadingDict(
            cx, cy, 0.0, cx, cy, rEnd, stops);
        string shName = canvas.RegisterShading(shDict);
        canvas.Stream.Append("q ");
        PdfWriterEngine.AppendRoundedRectPathTopDown(canvas.Stream, canvas.HeightPt, x, yTop, w, h, tl, tr, br, bl);
        canvas.Stream.Append(CultureInfo.InvariantCulture, $"W n {shName} sh Q\n");
    }

    internal static void DrawDebugPointerOverlay(
        PdfPageCanvas canvas, double boxX, double yTopPt, double boxW, string label, string? colorHex)
    {
        string hex = colorHex ?? "2563EB";
        double arm = 5.0;
        PdfWriterEngine.DrawLineTopDown(canvas.Stream, canvas.HeightPt, boxX - arm, yTopPt, boxX + arm, yTopPt, hex, 1.0);
        PdfWriterEngine.DrawLineTopDown(canvas.Stream, canvas.HeightPt, boxX, yTopPt - arm, boxX, yTopPt + arm, hex, 1.0);
        double badgeW = Math.Min(Math.Max(32.0, boxW), Math.Max(32.0, label.Length * 4.5 + 10.0));
        PdfWriterEngine.DrawRectTopDown(canvas.Stream, canvas.HeightPt, boxX + 2.0, yTopPt + 2.0, badgeW, 11.0, hex, null, 0.0, 2.0);
        PdfWriterEngine.DrawAlignedLineTopDown(
            canvas.Stream, canvas.HeightPt, label, boxX + 4.5, badgeW - 3.0, yTopPt + 10.0,
            6.8, PdfFontFamily.Bold, "FFFFFF", TextAlignment.Left);
    }

    internal static void BeginRichTextTaggedScopeIfNeeded(LayoutContext ctx, int pageIndex, string textSnippet)
    {
        if (ctx.StructTree is null || ctx.IsDryRun) return;
        PdfPageCanvas canvas = ctx.CurrentCanvas;
        if (ctx.ArtifactDepth > 0)
        {
            PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, ctx.ActiveArtifactType);
        }
        else
        {
            ctx.StructTree.BeginLeafMcid(canvas.Stream, pageIndex, "P", actualText: null, language: ctx.Document.DocumentLanguageTag);
        }
    }

    internal static void EndMarkedContentIfNeeded(LayoutContext ctx)
    {
        if (ctx.StructTree is null || ctx.IsDryRun) return;
        PdfStructureTreeBuilder.EndMarkedContent(ctx.CurrentCanvas.Stream);
    }

    internal static void BeginImageTaggedScopeIfNeeded(LayoutContext ctx, int pageIndex, string? altText)
    {
        if (ctx.StructTree is null || ctx.IsDryRun) return;
        PdfPageCanvas canvas = ctx.CurrentCanvas;
        if (ctx.ArtifactDepth > 0)
            PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, ctx.ActiveArtifactType);
        else
            ctx.StructTree.BeginLeafMcid(canvas.Stream, pageIndex, "Figure", altText: altText ?? "Embedded visual figure");
    }

    private static void RenderRowPositionedAtomic(
        PdfRowNode row, double[] xs, double[] widths, double yTopPt, double boxHeightPt, LayoutContext ctx, int pageIndex)
    {
        for (int i = 0; i < row.Items.Count; i++)
            RenderAtomic(row.Items[i].Child, xs[i], yTopPt, widths[i], boxHeightPt, ctx, pageIndex);
    }

    private static double[] ComputeRowItemPositions(PdfRowNode row, double[] widths, double xPt, double availWidthPt, bool rtl)
    {
        var xs = new double[widths.Length];
        if (!rtl)
        {
            double curX = xPt;
            for (int i = 0; i < widths.Length; i++)
            {
                if (i > 0) curX += row.SpacingPt;
                xs[i] = curX;
                curX += widths[i];
            }
        }
        else
        {
            double curRight = xPt + availWidthPt;
            for (int i = 0; i < widths.Length; i++)
            {
                if (i > 0) curRight -= row.SpacingPt;
                xs[i] = curRight - widths[i];
                curRight = xs[i];
            }
        }
        return xs;
    }

    private static void RenderGradientLine(PdfPageCanvas canvas, double xPt, double yTopPt, double availWidthPt, double boxHeightPt, PdfGradientLineNode gl)
    {
        if (gl.IsVertical)
        {
            double lw = Math.Max(0.5, gl.ThicknessPt);
            double lx = xPt + Math.Max(0.0, (availWidthPt - lw) * 0.5);
            double cyBottom = canvas.HeightPt - yTopPt - boxHeightPt;
            double cyTop = canvas.HeightPt - yTopPt;
            string sh = PdfWriterEngine.BuildLinearGradientShadingDict(
                lx, cyTop, lx, cyBottom, [(0.0, gl.StartHex), (1.0, gl.EndHex)]);
            string shName = canvas.RegisterShading(sh);
            canvas.Stream.Append(CultureInfo.InvariantCulture,
                $"q {PdfWriterEngine.FormatNum(lx)} {PdfWriterEngine.FormatNum(cyBottom)} {PdfWriterEngine.FormatNum(lw)} {PdfWriterEngine.FormatNum(boxHeightPt)} re W n {shName} sh Q\n");
        }
        else
        {
            double ly = canvas.HeightPt - (yTopPt + gl.ThicknessPt + 3.0);
            double th = Math.Max(0.5, gl.ThicknessPt);
            string sh = PdfWriterEngine.BuildLinearGradientShadingDict(
                xPt, ly, xPt + availWidthPt, ly, [(0.0, gl.StartHex), (1.0, gl.EndHex)]);
            string shName = canvas.RegisterShading(sh);
            canvas.Stream.Append(CultureInfo.InvariantCulture,
                $"q {PdfWriterEngine.FormatNum(xPt)} {PdfWriterEngine.FormatNum(ly)} {PdfWriterEngine.FormatNum(availWidthPt)} {PdfWriterEngine.FormatNum(th)} re W n {shName} sh Q\n");
        }
    }
}
