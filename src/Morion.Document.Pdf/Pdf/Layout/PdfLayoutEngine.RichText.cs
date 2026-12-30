using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfLayoutEngine
{
    private static double MeasureRichTextHeight(PdfRichTextNode rt, double availWidthPt, LayoutContext ctx, int pageIndex)
    {
        if (rt.TryGetCachedSingleLineHeight(availWidthPt, ctx.FontRegistry, ctx.IsRightToLeft, ctx.DefaultTextStyleStack, out double cachedH))
            return cachedH;

        PdfTextSpanBuilder? defaultSpan = ctx.GetCascadedDefaultSpan();
        if (!rt.HasInlineElements &&
            PdfLayoutRichTextRenderer.TryMeasureSingleLine(
                rt.Builder, availWidthPt, ctx.FontRegistry, ctx.TokenReplacer, ctx.IsRightToLeft, defaultSpan,
                out double singleW, out double singleH))
        {
            rt.StoreSingleLineCache(availWidthPt, ctx.FontRegistry, ctx.IsRightToLeft, ctx.DefaultTextStyleStack, singleW, singleH);
            return singleH;
        }

        if (rt.HasInlineElements)
            return MeasureRichTextHeightWithInlineSlow(rt, availWidthPt, ctx, pageIndex, defaultSpan);

        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines =
            rt.GetWrappedLines(
                availWidthPt, ctx.FontRegistry, ctx.TokenReplacer,
                ctx.IsRightToLeft, ctx.DefaultTextStyleStack,
                inlineElementMeasurer: null,
                cascadedDefaultSpan: defaultSpan);
        return PdfLayoutRichTextRenderer.MeasureTotalHeight(lines, rt.Builder.SpaceAfterPt);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double MeasureRichTextHeightWithInlineSlow(
        PdfRichTextNode rt, double availWidthPt, LayoutContext ctx, int pageIndex, PdfTextSpanBuilder? defaultSpan)
    {
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines =
            rt.GetWrappedLines(
                availWidthPt, ctx.FontRegistry, ctx.TokenReplacer,
                ctx.IsRightToLeft, ctx.DefaultTextStyleStack,
                (el, maxW) => MeasureInlineElementBox(el, maxW, ctx, pageIndex),
                cascadedDefaultSpan: defaultSpan);
        return PdfLayoutRichTextRenderer.MeasureTotalHeight(lines, rt.Builder.SpaceAfterPt);
    }

    private static void RenderRichTextFlow(PdfRichTextNode rt, double xPt, double availWidthPt, LayoutContext ctx)
    {
        PdfTextSpanBuilder? defaultSpan = ctx.GetCascadedDefaultSpan();
        if (!rt.HasInlineElements &&
            PdfLayoutRichTextRenderer.TryResolvePlainSingleLine(
                rt.Builder, availWidthPt, ctx.FontRegistry, ctx.TokenReplacer, ctx.IsRightToLeft, defaultSpan,
                out PdfLayoutRichTextRenderer.PlainSingleLineLayout resolved))
        {
            bool singleLineValid = true;
            if (resolved.LineHeightPt > ctx.RemainingHeight && !ctx.IsAtPageTop)
            {
                ctx.AdvancePage();
                if (rt.HasDynamicTokens)
                {
                    singleLineValid = PdfLayoutRichTextRenderer.TryResolvePlainSingleLine(
                        rt.Builder, availWidthPt, ctx.FontRegistry, ctx.TokenReplacer, ctx.IsRightToLeft, defaultSpan,
                        out resolved);
                }
            }

            if (singleLineValid)
            {
                if (!ctx.IsDryRun && resolved.Text.Length > 0)
                {
                    int pageIdx = ctx.CurrentPageIndex;
                    TextAlignment singleAlign = PdfLayoutRichTextRenderer.ResolveEffectiveAlignment(rt.Builder, ctx.IsRightToLeft);
                    BeginRichTextTaggedScopeIfNeeded(ctx, pageIdx, string.Empty);
                    try
                    {
                        PdfLayoutRichTextRenderer.DrawResolvedSingleLine(
                            ctx.CurrentCanvas.Stream, ctx.CurrentCanvas.HeightPt,
                            xPt, availWidthPt, ctx.CursorY, resolved, singleAlign, ctx.FontRegistry);
                    }
                    finally
                    {
                        EndMarkedContentIfNeeded(ctx);
                    }
                }

                ctx.CursorY = Math.Min(ctx.BodyBottomY, ctx.CursorY + resolved.LineHeightPt + rt.Builder.SpaceAfterPt);
                ctx.TrackCursorY(ctx.CursorY);
                return;
            }
        }

        int wrappedPageIdx = ctx.CurrentPageIndex;
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = WrapRichTextLinesForPage(rt, availWidthPt, ctx, wrappedPageIdx, defaultSpan);

        TextAlignment effAlign = PdfLayoutRichTextRenderer.ResolveEffectiveAlignment(rt.Builder, ctx.IsRightToLeft);
        int lineIdx = 0;
        while (lineIdx < lines.Count)
        {
            if (rt.HasDynamicTokens && ctx.CurrentPageIndex != wrappedPageIdx)
            {
                wrappedPageIdx = ctx.CurrentPageIndex;
                lines = WrapRichTextLinesForPage(rt, availWidthPt, ctx, wrappedPageIdx, defaultSpan);
                if (lineIdx >= lines.Count) break;
            }

            int start = lineIdx;
            double used = 0.0;
            while (lineIdx < lines.Count && (used + lines[lineIdx].LineHeightPt <= ctx.RemainingHeight || (lineIdx == start && ctx.IsAtPageTop)))
            {
                used += lines[lineIdx].LineHeightPt;
                lineIdx++;
            }

            if (lineIdx == start)
            {
                int beforePage = ctx.CurrentPageIndex;
                double beforeY = ctx.CursorY;
                ctx.AdvancePage();
                if (ctx.CurrentPageIndex == beforePage && Math.Abs(ctx.CursorY - beforeY) < 0.01)
                {
                    // ContinuousPageMode or non-advancing page: emit at least one line to prevent infinite loop.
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
                    TraverseInlineElementsForDryRun(lines, start, lineIdx - start, xPt, ctx.CursorY, ctx, curPageIdx);
                ctx.CursorY += used;
            }
            else
            {
                ctx.CursorY = DrawRichTextLines(rt, ctx, curPageIdx, xPt, availWidthPt, ctx.CursorY, lines, start, lineIdx - start, effAlign);
            }
            ctx.TrackCursorY(ctx.CursorY);

            if (lineIdx < lines.Count) ctx.AdvancePage();
        }

        ctx.CursorY = Math.Min(ctx.BodyBottomY, ctx.CursorY + rt.Builder.SpaceAfterPt);
        ctx.TrackCursorY(ctx.CursorY);
    }

    internal static void RenderRichTextAtomic(
        PdfRichTextNode rt,
        double xPt,
        double yTopPt,
        double availWidthPt,
        LayoutContext ctx,
        int pageIndex,
        TextAlignment? alignmentOverride = null)
    {
        if (ctx.IsDryRun)
        {
            if (rt.HasInlineElements)
            {
                for (int i = 0; i < rt.Builder.SpanCount; i++)
                {
                    PdfTextSpanBuilder sp = rt.Builder.GetSpan(i);
                    if (sp.InlineElementNode is not null)
                    {
                        RenderAtomic(
                            sp.InlineElementNode, xPt, yTopPt,
                            sp.InlineElementWidthPt ?? availWidthPt,
                            sp.InlineElementHeightPt ?? 12.0,
                            ctx, pageIndex);
                    }
                }
            }
            return;
        }

        PdfPageCanvas canvas = ctx.CurrentCanvas;
        PdfTextSpanBuilder? defaultSpan = ctx.GetCascadedDefaultSpan();
        TextAlignment effAlign = alignmentOverride ?? PdfLayoutRichTextRenderer.ResolveEffectiveAlignment(rt.Builder, ctx.IsRightToLeft);

        if (!rt.HasInlineElements)
        {
            double? cachedW = rt.TryGetCachedSingleLineWidth(availWidthPt, ctx.FontRegistry, ctx.IsRightToLeft, ctx.DefaultTextStyleStack, out double cw)
                ? cw
                : null;
            if (PdfLayoutRichTextRenderer.TryResolvePlainSingleLine(
                    rt.Builder, availWidthPt, ctx.FontRegistry, ctx.TokenReplacer, ctx.IsRightToLeft, defaultSpan,
                    out PdfLayoutRichTextRenderer.PlainSingleLineLayout resolved, cachedW))
            {
                if (resolved.Text.Length > 0)
                {
                    BeginRichTextTaggedScopeIfNeeded(ctx, pageIndex, string.Empty);
                    try
                    {
                        PdfLayoutRichTextRenderer.DrawResolvedSingleLine(
                            canvas.Stream, canvas.HeightPt, xPt, availWidthPt, yTopPt, resolved, effAlign, ctx.FontRegistry);
                    }
                    finally
                    {
                        EndMarkedContentIfNeeded(ctx);
                    }
                }
                return;
            }
        }

        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = WrapRichTextLinesForPage(rt, availWidthPt, ctx, pageIndex, defaultSpan);
        DrawRichTextLines(rt, ctx, pageIndex, xPt, availWidthPt, yTopPt, lines, 0, lines.Count, effAlign);
    }

    internal static List<PdfLayoutRichTextRenderer.WrappedRichLine> WrapRichTextLinesForPage(
        PdfRichTextNode rt,
        double availWidthPt,
        LayoutContext ctx,
        int pageIndex,
        PdfTextSpanBuilder? defaultSpan) =>
        rt.HasInlineElements
            ? GetWrappedLinesWithInlineSlow(rt, availWidthPt, ctx, pageIndex, defaultSpan)
            : rt.GetWrappedLines(
                availWidthPt, ctx.FontRegistry, ctx.TokenReplacer,
                ctx.IsRightToLeft, ctx.DefaultTextStyleStack,
                inlineElementMeasurer: null,
                cascadedDefaultSpan: defaultSpan);

    internal static double DrawRichTextLines(
        PdfRichTextNode rt,
        LayoutContext ctx,
        int pageIndex,
        double xPt,
        double availWidthPt,
        double yTopPt,
        IReadOnlyList<PdfLayoutRichTextRenderer.WrappedRichLine> lines,
        int startIndex,
        int count,
        TextAlignment effAlign)
    {
        if (rt.HasInlineElements || rt.HasSectionLinks)
            return DrawLinesWithCallbacksSlow(ctx, pageIndex, xPt, availWidthPt, yTopPt, lines, startIndex, count, effAlign);

        bool emitTagged = ctx.StructTree is not null && !ctx.IsDryRun && HasNonEmptyTextSegments(lines, startIndex, count);
        if (emitTagged) BeginRichTextTaggedScopeIfNeeded(ctx, pageIndex, string.Empty);
        try
        {
            return PdfLayoutRichTextRenderer.DrawLines(
                ctx.CurrentCanvas.Stream, ctx.CurrentCanvas.HeightPt, pageIndex,
                xPt, availWidthPt, yTopPt, lines, startIndex, count,
                effAlign, ctx.FontRegistry, ctx.CurrentCanvas.LinkAnnotations,
                sectionPageResolver: null, inlineElementRenderer: null);
        }
        finally
        {
            if (emitTagged) EndMarkedContentIfNeeded(ctx);
        }
    }

    private static bool HasNonEmptyTextSegments(
        IReadOnlyList<PdfLayoutRichTextRenderer.WrappedRichLine> lines, int startIndex, int count)
    {
        int end = Math.Min(lines.Count, startIndex + count);
        for (int li = startIndex; li < end; li++)
        {
            List<PdfLayoutRichTextRenderer.RichLineSegment> segs = lines[li].Segments;
            for (int si = 0; si < segs.Count; si++)
            {
                if (segs[si].Style.InlineElement is null && segs[si].Text.Length > 0)
                    return true;
            }
        }
        return false;
    }

    internal static void TraverseInlineElementsForDryRun(
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines,
        int startIndex,
        int count,
        double xPt,
        double startYTop,
        LayoutContext ctx,
        int pageIndex)
    {
        double curY = startYTop;
        int end = Math.Min(lines.Count, startIndex + count);
        for (int li = startIndex; li < end; li++)
        {
            PdfLayoutRichTextRenderer.WrappedRichLine line = lines[li];
            for (int si = 0; si < line.Segments.Count; si++)
            {
                PdfLayoutRichTextRenderer.ResolvedSpanStyle st = line.Segments[si].Style;
                if (st.InlineElement is not null)
                    RenderAtomic(st.InlineElement, xPt, curY, st.InlineWidthPt, st.InlineHeightPt, ctx, pageIndex);
            }
            curY += line.LineHeightPt;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<PdfLayoutRichTextRenderer.WrappedRichLine> GetWrappedLinesWithInlineSlow(
        PdfRichTextNode rt, double availWidthPt, LayoutContext ctx, int pageIndex, PdfTextSpanBuilder? defaultSpan) =>
        rt.GetWrappedLines(
            availWidthPt, ctx.FontRegistry, ctx.TokenReplacer,
            ctx.IsRightToLeft, ctx.DefaultTextStyleStack,
            (el, maxW) => MeasureInlineElementBox(el, maxW, ctx, pageIndex),
            cascadedDefaultSpan: defaultSpan);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double DrawLinesWithCallbacksSlow(
        LayoutContext ctx, int pageIndex, double xPt, double availWidthPt, double yTopPt,
        IReadOnlyList<PdfLayoutRichTextRenderer.WrappedRichLine> lines, int startIndex, int count, TextAlignment effAlign)
    {
        bool tagged = ctx.StructTree is not null && !ctx.IsDryRun;
        Action? beginTextScope = tagged ? () => BeginRichTextTaggedScopeIfNeeded(ctx, pageIndex, string.Empty) : null;
        Action? endTextScope = tagged ? () => EndMarkedContentIfNeeded(ctx) : null;
        return PdfLayoutRichTextRenderer.DrawLines(
            ctx.CurrentCanvas.Stream, ctx.CurrentCanvas.HeightPt, pageIndex,
            xPt, availWidthPt, yTopPt, lines, startIndex, count,
            effAlign, ctx.FontRegistry, ctx.CurrentCanvas.LinkAnnotations, ctx.ResolveSectionPage,
            (el, ix, iy, iw, ih) => RenderAtomic(el, ix, iy, iw, ih, ctx, pageIndex),
            beginTextScope, endTextScope);
    }
}
