using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

internal sealed class PdfPageCanvas(
    double widthPt,
    double heightPt,
    PdfMargins margins,
    DocumentBackgroundOptions? bg,
    DocumentWatermarkOptions? wm,
    bool isFlowPage,
    double? backgroundMaxHeightPt = null,
    double? bodyTopY = null,
    double? bodyBottomY = null,
    bool usePooledStream = false)
{
    private readonly Dictionary<int, string> _opacityCache = [];
    private StringBuilder? _stream = usePooledStream
        ? PdfStreamBuilderPool.Rent(isFlowPage ? 4096 : 1024)
        : new StringBuilder(isFlowPage ? 4096 : 1024);
    private bool _streamIsPooled = usePooledStream;
    private int _imageCounter;
    private int _gsCounter = 2;
    private int _shadingCounter;

    public double WidthPt { get; } = widthPt;
    public double HeightPt { get; } = heightPt;
    public double BackgroundHeightPt { get; } = backgroundMaxHeightPt.HasValue
        ? Math.Clamp(backgroundMaxHeightPt.Value, 1.0, heightPt)
        : heightPt;
    public PdfMargins Margins { get; } = margins;
    public double BodyTopY { get; } = bodyTopY ?? margins.TopPt;
    public double BodyBottomY { get; } = bodyBottomY ?? Math.Max(margins.TopPt + 40.0, heightPt - margins.BottomPt);
    public DocumentWatermarkOptions? Watermark { get; } = wm;
    public bool IsFlowPage { get; } = isFlowPage;
    public int PageIndex { get; set; }
    public DocumentBackgroundOptions? Background { get; } = bg;
    public StringBuilder Stream => _stream ?? throw new ObjectDisposedException(nameof(PdfPageCanvas));
    public List<PdfImageResource> Images { get; } = [];
    public List<(string Name, double Opacity)> ExtGStates { get; } = [];
    public List<PdfFormFieldDefinition> FormFields { get; } = [];
    public List<PdfLinkAnnotation> LinkAnnotations { get; } = [];
    public List<(string Name, string DictionaryBody)> Shadings { get; } = [];
    public IReadOnlyDictionary<string, PdfSectionPageRange>? SectionRanges { get; set; }

    public StringBuilder? DetachPooledStream(out string fallbackString)
    {
        StringBuilder? sb = _stream;
        _stream = null;
        if (sb is null)
        {
            fallbackString = string.Empty;
            return null;
        }

        if (_streamIsPooled)
        {
            _streamIsPooled = false;
            fallbackString = string.Empty;
            return sb;
        }

        fallbackString = sb.ToString();
        return null;
    }

    public void ReturnPooledStream()
    {
        StringBuilder? sb = _stream;
        _stream = null;
        if (sb is not null && _streamIsPooled)
        {
            _streamIsPooled = false;
            PdfStreamBuilderPool.Return(sb);
        }
    }

    public string RegisterShading(string dictionaryBody)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dictionaryBody);
        string name = string.Create(CultureInfo.InvariantCulture, $"/Sh{++_shadingCounter}");
        Shadings.Add((name, dictionaryBody));
        return name;
    }

    public string RegisterImage(byte[] bytes, OoxmlImageInfo info)
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"/Im{++_imageCounter}");
        Images.Add(new PdfImageResource(name, bytes, info));
        return name;
    }

    public bool ProhibitTransparency { get; init; }

    public string RegisterOpacity(double opacity)
    {
        if (ProhibitTransparency || !double.IsFinite(opacity)) return "/GS0";
        double clamped = Math.Clamp(opacity, 0.01, 1.0);
        if (clamped >= 0.999) return "/GS0";
        if (Math.Abs(clamped - 0.20) < 0.005) return "/GS1";
        int key = (int)Math.Round(clamped * 1000.0);
        if (_opacityCache.TryGetValue(key, out string? existing)) return existing;
        string name = string.Create(CultureInfo.InvariantCulture, $"/GS{_gsCounter++}");
        _opacityCache[key] = name;
        ExtGStates.Add((name, clamped));
        return name;
    }
}

internal static partial class PdfCanvasRenderer
{
    [ThreadStatic]
    private static PdfFontFamilyRegistry? t_activeFontRegistry;

    [ThreadStatic]
    private static PdfWritingDirection t_activeWritingDirection;

    [ThreadStatic]
    private static PdfStructureTreeBuilder? t_activeStructTree;

    [ThreadStatic]
    private static bool t_prohibitTransparency;

    public static List<RenderedPdfPage> RenderDocument(
        PdfDocumentBuilder doc,
        PdfFontFamilyRegistry fontRegistry,
        out List<PdfBookmarkItem> autoBookmarks) =>
        RenderDocument(doc, fontRegistry, out autoBookmarks, out _);

    public static List<RenderedPdfPage> RenderDocument(
        PdfDocumentBuilder doc,
        PdfFontFamilyRegistry fontRegistry,
        out List<PdfBookmarkItem> autoBookmarks,
        out PdfStructureTreeBuilder? structTree)
    {
        structTree = doc.IsTaggedPdfEffective ? new PdfStructureTreeBuilder() : null;
        bool hasTocBlock = false;
        for (int p = 0; p < doc.Pages.Count && !hasTocBlock; p++)
        {
            foreach (PdfBlock b in doc.Pages[p].Blocks)
            {
                if (b is PdfTocBlock)
                {
                    hasTocBlock = true;
                    break;
                }
            }
        }

        // Measure heading pages for TOC BEFORE activating t_activeStructTree so dry-run never corrupts the structure tree.
        List<PdfBookmarkItem>? measuredHeadings = hasTocBlock ? MeasureHeadingPagesForToc(doc, fontRegistry) : null;
        t_activeStructTree = structTree;
        t_prohibitTransparency = doc.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a;
        t_measuredHeadings = measuredHeadings;
        t_activeFontRegistry = fontRegistry;
        autoBookmarks = [];
        var canvases = new List<PdfPageCanvas>();

        try
        {

        if (doc.ComposeAction is not null)
        {
            PdfLayoutEngine.RenderComposedDocument(doc, canvases, fontRegistry, structTree);
            if (doc.AutoBookmarksFromHeadingsEnabled && doc.ComposedSectionBookmarks.Count > 0 && canvases.Count > 0 &&
                canvases[0].SectionRanges is { } ranges)
            {
                foreach ((string secName, string title, int level) in doc.ComposedSectionBookmarks)
                {
                    int page1 = ranges.TryGetValue(secName, out PdfSectionPageRange range) ? range.StartPageNumber : 1;
                    autoBookmarks.Add(new PdfBookmarkItem(title, page1, level));
                }
            }
        }

        IReadOnlyList<PdfPageBuilder> sourcePages = doc.Pages;
        if (sourcePages.Count == 0 && canvases.Count == 0)
        {
            PdfPageCanvas emptyCanvas = StartNewCanvas(doc.DefaultPageSize, doc.DefaultMargins, doc.DefaultBackgroundOptions, doc.DefaultWatermarkOptions, isFlow: true);
            emptyCanvas.PageIndex = 0;
            canvases.Add(emptyCanvas);
        }

        foreach (PdfPageBuilder page in sourcePages)
        {
            PdfPageSize size = page.PageSizeOverride ?? doc.DefaultPageSize;
            PdfMargins margins = page.MarginsOverride ?? doc.DefaultMargins;
            DocumentBackgroundOptions? bg = page.BackgroundOptions ?? doc.DefaultBackgroundOptions;
            DocumentWatermarkOptions? wm = page.WatermarkOptions ?? doc.DefaultWatermarkOptions;
            bool hasPos = page.PositionedBoxes.Count > 0 || page.PositionedLines.Count > 0 ||
                          page.PositionedTexts.Count > 0 || page.PositionedRichTexts.Count > 0 ||
                          page.PositionedImages.Count > 0 || page.PositionedCharts.Count > 0 ||
                          page.PositionedTables.Count > 0 || page.PositionedEquations.Count > 0 || page.PositionedFormFields.Count > 0;

            PdfPageCanvas canvas = StartNewCanvas(size, margins, bg, wm, page.Blocks.Count > 0 || !hasPos, page.BackgroundMaxHeightPt);
            canvas.PageIndex = canvases.Count;
            canvases.Add(canvas);
            RenderPositionedItems(canvas, page, canvases.Count - 1);

            double cursorY = canvas.BodyTopY;
            double maxY = canvas.BodyBottomY;
            double contentW = Math.Max(72.0, size.WidthPt - margins.LeftPt - margins.RightPt);
            if (doc.WritingDirectionValue is PdfWritingDirection.VerticalRightToLeft or PdfWritingDirection.VerticalLeftToRight)
            {
                RenderVerticalPageBlocks(
                    canvases, ref canvas, size, margins, bg, wm, page.Blocks,
                    doc.WritingDirectionValue, doc.AutoBookmarksFromHeadingsEnabled, autoBookmarks);
            }
            else
            {
                t_activeWritingDirection = doc.WritingDirectionValue;
                try
                {
                    foreach (PdfBlock block in page.Blocks)
                    {
                        if (block is PdfPageBreakBlock)
                        {
                            canvas = PushNewPage(canvases, size, margins, bg, wm);
                            cursorY = canvas.BodyTopY;
                            maxY = canvas.BodyBottomY;
                            continue;
                        }

                        cursorY = RenderFlowBlock(canvases, ref canvas, size, margins, bg, wm, block, cursorY, maxY, contentW, doc.AutoBookmarksFromHeadingsEnabled, autoBookmarks);
                    }
                }
                finally
                {
                    t_activeWritingDirection = PdfWritingDirection.HorizontalLeftToRight;
                }
            }
        }

        var result = new List<RenderedPdfPage>(canvases.Count);
        for (int i = 0; i < canvases.Count; i++)
        {
            PdfPageCanvas c = canvases[i];
            if (c.IsFlowPage)
            {
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Pagination");
                DrawHeaderAndFooter(c, doc, i, canvases.Count, fontRegistry);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
            }
            if (c.Watermark is not null)
            {
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Watermark");
                DrawWatermark(c, c.Watermark);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
            }
            StringBuilder? pooledSb = c.DetachPooledStream(out string fallbackContent);
            result.Add(new RenderedPdfPage(c.WidthPt, c.HeightPt, fallbackContent, c.Images, c.ExtGStates, c.FormFields, c.LinkAnnotations, c.Shadings, pooledSb));
        }

        return result;
        }
        finally
        {
            for (int i = 0; i < canvases.Count; i++)
                canvases[i].ReturnPooledStream();
            t_measuredHeadings = null;
            t_activeFontRegistry = null;
            t_activeStructTree = null;
            t_prohibitTransparency = false;
        }
    }

    internal static PdfPageCanvas StartNewCanvas(
        PdfPageSize size, PdfMargins margins, DocumentBackgroundOptions? bg, DocumentWatermarkOptions? wm,
        bool isFlow, double? backgroundMaxHeightPt = null, double? bodyTopY = null, double? bodyBottomY = null)
    {
        var canvas = new PdfPageCanvas(size.WidthPt, size.HeightPt, margins, bg, wm, isFlow, backgroundMaxHeightPt, bodyTopY, bodyBottomY, usePooledStream: true)
        {
            ProhibitTransparency = t_prohibitTransparency
        };
        if (bg is not null)
        {
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(canvas.Stream, "Background");
            DrawBackground(canvas, bg);
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(canvas.Stream);
        }
        return canvas;
    }

    internal static PdfPageCanvas PushNewPage(
        List<PdfPageCanvas> canvases, PdfPageSize size, PdfMargins margins,
        DocumentBackgroundOptions? bg, DocumentWatermarkOptions? wm)
    {
        PdfPageCanvas next = StartNewCanvas(size, margins, bg, wm, isFlow: true);
        next.PageIndex = canvases.Count;
        canvases.Add(next);
        return next;
    }

    private static void DrawBackground(PdfPageCanvas c, DocumentBackgroundOptions bg)
    {
        double bgH = c.BackgroundHeightPt;
        if (bg.ImageBytes is { } imgBytes && bg.ImageInfo is { } imgInfo)
        {
            if (imgInfo.Format == OoxmlImageFormat.Svg)
            {
                PdfSvgVectorRenderer.RenderSvg(c.Stream, c.HeightPt, 0, 0, c.WidthPt, bgH, Encoding.UTF8.GetString(imgBytes), c.RegisterOpacity, c.RegisterShading, t_activeFontRegistry);
                return;
            }
            string res = c.RegisterImage(imgBytes, imgInfo), gs = c.RegisterOpacity(bg.Opacity);
            double yPdf = c.HeightPt - bgH;
            c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs {PdfWriterEngine.FormatNum(c.WidthPt)} 0 0 {PdfWriterEngine.FormatNum(bgH)} 0 {PdfWriterEngine.FormatNum(yPdf)} cm {res} Do /GS0 gs Q\n");
            return;
        }

        if (bg.ColorHex is not null && bg.GradientEndColorHex is not null)
        {
            const int bands = 32;
            double normAngle = ((bg.GradientAngleDegrees % 360.0) + 360.0) % 360.0;
            bool horizontal = (normAngle < 45.0 || normAngle >= 315.0) || (normAngle >= 135.0 && normAngle < 225.0);
            bool reverse = normAngle >= 180.0;
            if (horizontal)
            {
                double bandW = c.WidthPt / bands;
                for (int i = 0; i < bands; i++)
                {
                    double t = i / (double)(bands - 1);
                    string hex = PdfWriterEngine.InterpolateHex(bg.ColorHex, bg.GradientEndColorHex, reverse ? 1.0 - t : t);
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, i * bandW, 0, bandW + 0.6, bgH, hex, null, 0, 0);
                }
            }
            else
            {
                double bandH = bgH / bands;
                for (int i = 0; i < bands; i++)
                {
                    double t = i / (double)(bands - 1);
                    string hex = PdfWriterEngine.InterpolateHex(bg.ColorHex, bg.GradientEndColorHex, reverse ? 1.0 - t : t);
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, 0, i * bandH, c.WidthPt, bandH + 0.6, hex, null, 0, 0);
                }
            }
            return;
        }

        if (!string.IsNullOrEmpty(bg.ColorHex))
            PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, 0, 0, c.WidthPt, bgH, bg.ColorHex, null, 0, 0);
    }

    private static void DrawWatermark(PdfPageCanvas c, DocumentWatermarkOptions wm)
    {
        string gs = c.RegisterOpacity(wm.OpacityValue);
        double cx = c.WidthPt * 0.5, cy = c.HeightPt - (c.BackgroundHeightPt * 0.5), rad = -wm.RotationDegrees * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);

        if (wm.ImageBytes is { } imgBytes && wm.ImageInfo is { } imgInfo)
        {
            string res = c.RegisterImage(imgBytes, imgInfo);
            double scale = wm.ScalePercent / 100.0;
            double ratio = Math.Min((c.WidthPt * 0.65 * scale) / imgInfo.WidthPx, (c.HeightPt * 0.65 * scale) / imgInfo.HeightPx);
            double w = imgInfo.WidthPx * ratio, h = imgInfo.HeightPx * ratio;
            c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(sin)} {PdfWriterEngine.FormatNum(-sin)} {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy)} cm {PdfWriterEngine.FormatNum(w)} 0 0 {PdfWriterEngine.FormatNum(h)} {PdfWriterEngine.FormatNum(-w * 0.5)} {PdfWriterEngine.FormatNum(-h * 0.5)} cm {res} Do /GS0 gs Q\n");
            return;
        }

        if (string.IsNullOrWhiteSpace(wm.Text)) return;
        double fs = Math.Clamp(wm.FontSizePt * (wm.ScalePercent / 100.0), 14.0, 140.0);
        double tw = PdfWriterEngine.MeasureTextWidthPt(wm.Text, fs, PdfFontFamily.Bold);
        double tx = cx - (tw * 0.5 * cos) + (fs * 0.3 * sin), ty = cy - (tw * 0.5 * sin) - (fs * 0.3 * cos);
        c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs {PdfWriterEngine.FormatColorOp(wm.ColorHex, false)}\nBT {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(sin)} {PdfWriterEngine.FormatNum(-sin)} {PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(tx)} {PdfWriterEngine.FormatNum(ty)} Tm\n");
        PdfWriterEngine.AppendSegmentedTextOperators(c.Stream, wm.Text, fs, PdfFontFamily.Bold);
        c.Stream.Append("ET /GS0 gs Q\n");
    }

    private static void DrawHeaderAndFooter(
        PdfPageCanvas c, PdfDocumentBuilder doc, int pageIndex, int totalPages, PdfFontFamilyRegistry fontRegistry)
    {
        int pageNum = pageIndex + 1;
        Action<PdfLayoutContainer>? hdrAction = pageIndex == 0 && doc.HeaderFirstPageDifferent
            ? doc.HeaderFirstPageComposeAction
            : doc.HeaderComposeAction;
        if (hdrAction is not null)
        {
            PdfLayoutEngine.RenderComposableHeaderOrFooter(c, pageIndex, totalPages, hdrAction, isHeader: true, fontRegistry, document: doc);
        }
        else if (!string.IsNullOrWhiteSpace(doc.HeaderText) && (!doc.HeaderFirstPageDifferent || pageIndex > 0))
        {
            double left = c.Margins.LeftPt, contentW = Math.Max(72.0, c.WidthPt - c.Margins.LeftPt - c.Margins.RightPt);
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, ReplacePageTokens(doc.HeaderText, pageNum, totalPages),
                left, contentW, Math.Max(16.0, c.Margins.TopPt * 0.45), 8.5, PdfFontFamily.Sans, DocumentFluentPalette.TextMuted, doc.HeaderAlignment);
        }

        Action<PdfLayoutContainer>? ftrAction = pageIndex == 0 && doc.FooterFirstPageDifferent
            ? doc.FooterFirstPageComposeAction
            : doc.FooterComposeAction;
        if (ftrAction is not null)
        {
            PdfLayoutEngine.RenderComposableHeaderOrFooter(c, pageIndex, totalPages, ftrAction, isHeader: false, fontRegistry, document: doc);
        }
        else if (!doc.FooterFirstPageDifferent || pageIndex > 0)
        {
            double left = c.Margins.LeftPt, contentW = Math.Max(72.0, c.WidthPt - c.Margins.LeftPt - c.Margins.RightPt);
            string footer = doc.FooterText ?? string.Empty;
            if (doc.FooterIncludePageNumbers && doc.FooterComposeAction is null &&
                !footer.Contains("{PageNumber}", StringComparison.Ordinal) &&
                !footer.Contains("{PAGE}", StringComparison.Ordinal))
            {
                string tag = string.Create(CultureInfo.InvariantCulture, $"{pageNum} / {totalPages}");
                footer = string.IsNullOrWhiteSpace(footer) ? tag : $"{ReplacePageTokens(footer, pageNum, totalPages)}  |  {tag}";
            }
            else if (!string.IsNullOrWhiteSpace(footer))
            {
                footer = ReplacePageTokens(footer, pageNum, totalPages);
            }

            if (!string.IsNullOrWhiteSpace(footer))
                PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, footer, left, contentW, c.HeightPt - Math.Max(22.0, c.Margins.BottomPt * 0.55),
                    8.5, PdfFontFamily.Sans, DocumentFluentPalette.TextMuted, doc.FooterAlignment);
        }
    }

    private static void RenderPositionedItems(PdfPageCanvas c, PdfPageBuilder page, int pageIndex)
    {
        foreach (PdfPositionedBoxItem box in page.PositionedBoxes)
        {
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
            string gs = c.RegisterOpacity(box.Opacity);
            if (gs != "/GS0") c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs\n");
            PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, box.XPt, box.YPt, box.WidthPt, box.HeightPt, box.FillHex, box.BorderHex, box.BorderWidthPt, box.CornerRadiusPt);
            if (gs != "/GS0") c.Stream.Append("/GS0 gs Q\n");
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }

        foreach (PdfPositionedImageItem img in page.PositionedImages)
        {
            if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, pageIndex, "Figure", altText: "Embedded image");
            if (img.ImageInfo.Format == OoxmlImageFormat.Svg)
            {
                PdfSvgVectorRenderer.RenderSvg(c.Stream, c.HeightPt, img.XPt, img.YPt, img.WidthPt, img.HeightPt, Encoding.UTF8.GetString(img.ImageBytes), c.RegisterOpacity, c.RegisterShading, t_activeFontRegistry);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                continue;
            }
            string res = c.RegisterImage(img.ImageBytes, img.ImageInfo), gs = c.RegisterOpacity(img.Opacity);
            c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs {PdfWriterEngine.FormatNum(img.WidthPt)} 0 0 {PdfWriterEngine.FormatNum(img.HeightPt)} {PdfWriterEngine.FormatNum(img.XPt)} {PdfWriterEngine.FormatNum(c.HeightPt - img.YPt - img.HeightPt)} cm {res} Do /GS0 gs Q\n");
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }

        foreach (PdfPositionedTableItem tbl in page.PositionedTables)
            RenderTableSlice(c, tbl.Table, tbl.XPt, tbl.YPt, tbl.WidthPt, 0, tbl.Table.Rows.Count, mergeMeta: null, targetTotalHeightPt: tbl.HeightPt, explicitRowHeightsPt: tbl.ExplicitRowHeightsPt);
        foreach (PdfPositionedChartItem ch in page.PositionedCharts)
        {
            if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, pageIndex, "Figure", altText: string.IsNullOrWhiteSpace(ch.Chart.ChartTitle) ? "Chart" : ch.Chart.ChartTitle);
            RenderChart(c, ch.Chart, ch.XPt, ch.YPt, ch.WidthPt, ch.HeightPt);
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }
        foreach (PdfPositionedLineItem line in page.PositionedLines)
        {
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
            PdfWriterEngine.DrawLineWithArrowTopDown(c.Stream, c.HeightPt, line.X1Pt, line.Y1Pt, line.X2Pt, line.Y2Pt, line.ColorHex, line.WidthPt, line.EndArrow);
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }
        foreach (PdfPositionedRichTextItem rtxt in page.PositionedRichTexts)
        {
            if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, pageIndex, "P");
            PdfWriterEngine.RenderPositionedRichText(c.Stream, c.HeightPt, rtxt);
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }

        foreach (PdfPositionedTextItem txt in page.PositionedTexts)
        {
            if (t_activeStructTree is not null)
            {
                if (txt.FillHex is not null || txt.BorderHex is not null)
                {
                    PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, txt.XPt, txt.YPt, txt.WidthPt, txt.HeightPt, txt.FillHex, txt.BorderHex, 0.75, 0.0);
                    PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                }
                t_activeStructTree.BeginLeafMcid(c.Stream, pageIndex, "P");
            }
            else if (txt.FillHex is not null || txt.BorderHex is not null)
            {
                PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, txt.XPt, txt.YPt, txt.WidthPt, txt.HeightPt, txt.FillHex, txt.BorderHex, 0.75, 0.0);
            }

            PdfFontFamily font = txt.Bold ? PdfFontFamily.Bold : PdfFontFamily.Sans;
            double pad = 4.0, innerW = Math.Max(12.0, txt.WidthPt - pad * 2.0), lineH = txt.FontSizePt * 1.25;
            List<string> lines = PdfWriterEngine.WrapText(txt.Text, innerW, txt.FontSizePt, font);
            double startY = txt.VerticalAlignment switch
            {
                VerticalAlignment.Middle => txt.YPt + Math.Max(pad, (txt.HeightPt - lines.Count * lineH) * 0.5),
                VerticalAlignment.Bottom => txt.YPt + Math.Max(pad, txt.HeightPt - lines.Count * lineH - pad),
                _ => txt.YPt + pad
            };
            for (int i = 0; i < lines.Count; i++)
            {
                double lineY = startY + i * lineH + txt.FontSizePt * 0.85;
                if (lineY > txt.YPt + txt.HeightPt + 2.0) break;
                PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, lines[i], txt.XPt + pad, innerW, lineY, txt.FontSizePt, font, txt.ColorHex, txt.Alignment);
            }
            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        }

        foreach (PdfPositionedFormFieldItem ff in page.PositionedFormFields)
            PdfAcroFormWriter.ResolvePositionedFormField(c.Stream, c.HeightPt, ff, pageIndex, c.FormFields, t_activeStructTree);

        foreach (PdfPositionedEquationItem eq in page.PositionedEquations)
        {
            if (t_activeFontRegistry is { } reg)
            {
                if (!string.IsNullOrWhiteSpace(eq.Options.BackgroundHex))
                {
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, eq.XPt, eq.YPt, eq.WidthPt, eq.HeightPt, eq.Options.BackgroundHex, null, 0.0, 4.0);
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                }
                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, pageIndex, "Formula", actualText: eq.Latex);
                double boxY = c.HeightPt - eq.YPt - eq.HeightPt;
                MathRowNode ast = MathLatexParser.Parse(eq.Latex);
                PdfMathVectorRenderer.AppendEquationInRect(
                    c.Stream, ast, eq.XPt, boxY, eq.WidthPt, eq.HeightPt,
                    eq.Options.FontSizePt, eq.Options.ColorHex ?? DocumentFluentPalette.TextPrimary,
                    eq.Options.Alignment, eq.Options.EquationNumber, reg);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
            }
        }
    }

    private static double RenderFlowBlock(
        List<PdfPageCanvas> canvases, ref PdfPageCanvas c, PdfPageSize size, PdfMargins margins,
        DocumentBackgroundOptions? bg, DocumentWatermarkOptions? wm, PdfBlock block,
        double cursorY, double maxY, double contentW,
        bool collectHeadingBookmarks, List<PdfBookmarkItem> autoBookmarks)
    {
        double left = margins.LeftPt;
        switch (block)
        {
            case PdfHeadingBlock h:
            {
                double fs = h.Level switch { 1 => 20.0, 2 => 15.0, 3 => 12.5, 4 => 11.2, _ => 10.5 }, lh = fs * 1.32;
                TextAlignment hAlign = h.RightToLeft || t_activeWritingDirection == PdfWritingDirection.HorizontalRightToLeft
                    ? TextAlignment.Right
                    : TextAlignment.Left;
                List<string> lines = PdfWriterEngine.WrapText(h.Text, contentW, fs, PdfFontFamily.Bold);
                // Keep heading together with at least ~32pt of following body content to prevent orphan headings
                double neededWithFollower = lines.Count * lh + (h.Level == 1 ? 12.0 : 4.0) + 32.0;
                if (cursorY + neededWithFollower > maxY && cursorY > c.BodyTopY + 1.0)
                {
                    c = PushNewPage(canvases, size, margins, bg, wm);
                    cursorY = c.BodyTopY;
                }
                if (collectHeadingBookmarks && !string.IsNullOrWhiteSpace(h.Text))
                    autoBookmarks.Add(new PdfBookmarkItem(h.Text.Trim(), canvases.Count, h.Level));

                if (t_activeStructTree is not null)
                    t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, $"H{Math.Clamp(h.Level, 1, 6)}");
                foreach (string line in lines) { PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, line, left, contentW, cursorY + fs * 0.85, fs, PdfFontFamily.Bold, h.ColorHex, hAlign); cursorY += lh; }
                if (t_activeStructTree is not null)
                    PdfStructureTreeBuilder.EndMarkedContent(c.Stream);

                if (h.Level == 1)
                {
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                    PdfWriterEngine.DrawLineTopDown(c.Stream, c.HeightPt, left, cursorY + 2.0, left + contentW, cursorY + 2.0, DocumentFluentPalette.BrandPrimary, 1.0);
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                    cursorY += 8.0;
                }
                return cursorY + 4.0;
            }
            case PdfParagraphItemBlock pb:
            {
                PdfParagraphBlock p = pb.Paragraph;
                if (p.RichRuns is { Count: > 0 })
                {
                    return RenderRichParagraphBlock(canvases, ref c, p, size, margins, bg, wm, left, contentW, cursorY, maxY);
                }

                PdfFontFamily font = p.IsMonospace ? PdfFontFamily.Mono : (p.IsBold ? PdfFontFamily.Bold : PdfFontFamily.Sans);
                TextAlignment effectiveAlign = ResolveEffectivePdfAlignment(p.Alignment, p.HasExplicitAlignment, t_activeWritingDirection, p.IsRightToLeft);
                double lh = p.FontSizePt * p.LineHeightMultiplier;
                double indL = Math.Min(p.LeftIndentPt, contentW * 0.45);
                double indR = Math.Min(p.RightIndentPt, Math.Max(0.0, contentW - indL - 48.0));
                double paraW = Math.Max(48.0, contentW - indL - indR);
                List<string> lines = PdfWriterEngine.WrapText(p.Content, paraW, p.FontSizePt, font);

                if (p.SpaceBeforePt > 0.0 && cursorY > c.BodyTopY + 1.0)
                    cursorY += p.SpaceBeforePt;

                double blockH = lines.Count * lh + (p.KeepWithNext ? 28.0 : 0.0);
                if ((p.KeepLinesTogether || p.KeepWithNext) &&
                    cursorY + blockH > maxY &&
                    cursorY > c.BodyTopY + 1.0 &&
                    lines.Count * lh <= maxY - c.BodyTopY)
                {
                    c = PushNewPage(canvases, size, margins, bg, wm);
                    cursorY = c.BodyTopY;
                }

                bool inMcid = false;
                if (t_activeStructTree is not null && lines.Count > 0)
                {
                    t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "P");
                    inMcid = true;
                }
                for (int li = 0; li < lines.Count; li++)
                {
                    if (cursorY + lh > maxY && cursorY > c.BodyTopY + 1.0)
                    {
                        if (inMcid) { PdfStructureTreeBuilder.EndMarkedContent(c.Stream); inMcid = false; }
                        c = PushNewPage(canvases, size, margins, bg, wm);
                        cursorY = c.BodyTopY;
                        if (t_activeStructTree is not null)
                        {
                            t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "P");
                            inMcid = true;
                        }
                    }

                    double firstOffset = (li == 0 && effectiveAlign == TextAlignment.Left)
                        ? Math.Clamp(p.FirstLineIndentPt, -indL, paraW * 0.35)
                        : 0.0;
                    double lineX = left + indL + firstOffset;
                    double lineW = Math.Max(24.0, paraW - Math.Max(0.0, firstOffset));
                    PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, lines[li], lineX, lineW, cursorY + p.FontSizePt * 0.85, p.FontSizePt, font, p.ColorHex, effectiveAlign);
                    cursorY += lh;
                }
                if (inMcid) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + p.SpaceAfterPt;
            }
            case PdfCalloutBlock cb:
            {
                double pad = 10.0, innerW = Math.Max(60.0, contentW - pad * 2.0 - 4.0);
                List<string> tLines = string.IsNullOrWhiteSpace(cb.Title) ? [] : PdfWriterEngine.WrapText(cb.Title, innerW, 10.5, PdfFontFamily.Bold);
                List<string> bLines = PdfWriterEngine.WrapText(cb.Text, innerW, 9.8, PdfFontFamily.Sans);
                double bh = pad * 2.0 + tLines.Count * 14.5 + bLines.Count * 13.5;
                if (cursorY + bh > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, left, cursorY, contentW, bh, cb.FillHex, DocumentFluentPalette.StrokeSubtle, 0.5, 4.0);
                PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, left, cursorY, 3.5, bh, cb.AccentHex, null, 0, 0);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);

                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "Note");
                double ty = cursorY + pad;
                foreach (string tl in tLines) { PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, tl, left + pad + 4.0, innerW, ty + 9.0, 10.5, PdfFontFamily.Bold, cb.AccentHex, TextAlignment.Left); ty += 14.5; }
                foreach (string bl in bLines) { PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, bl, left + pad + 4.0, innerW, ty + 8.5, 9.8, PdfFontFamily.Sans, DocumentFluentPalette.TextPrimary, TextAlignment.Left); ty += 13.5; }
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + bh + 8.0;
            }
            case PdfBulletListBlock bl:
            {
                double lh = bl.FontSizePt * 1.35, indent = 16.0;
                if (t_activeStructTree is not null) t_activeStructTree.PushElement("L", pageIndex: c.PageIndex);
                try
                {
                    foreach (string item in bl.Items)
                    {
                        if (t_activeStructTree is not null) t_activeStructTree.PushElement("LI", pageIndex: c.PageIndex);
                        try
                        {
                            List<string> lines = PdfWriterEngine.WrapText(item, Math.Max(40.0, contentW - indent), bl.FontSizePt, PdfFontFamily.Sans);
                            bool inBodyMcid = false;
                            for (int li = 0; li < lines.Count; li++)
                            {
                                if (cursorY + lh > maxY && cursorY > c.BodyTopY + 1.0)
                                {
                                    if (inBodyMcid) { PdfStructureTreeBuilder.EndMarkedContent(c.Stream); inBodyMcid = false; }
                                    c = PushNewPage(canvases, size, margins, bg, wm);
                                    cursorY = c.BodyTopY;
                                }
                                if (li == 0)
                                {
                                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                                    PdfWriterEngine.DrawCircleTopDown(c.Stream, c.HeightPt, left + 6.0, cursorY + bl.FontSizePt * 0.5, 2.1, DocumentFluentPalette.BrandPrimary, null);
                                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                                }
                                if (t_activeStructTree is not null && !inBodyMcid)
                                {
                                    t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "LBody");
                                    inBodyMcid = true;
                                }
                                PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, lines[li], left + indent, contentW - indent, cursorY + bl.FontSizePt * 0.85, bl.FontSizePt, PdfFontFamily.Sans, DocumentFluentPalette.TextPrimary, TextAlignment.Left);
                                cursorY += lh;
                            }
                            if (inBodyMcid) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                        }
                        finally
                        {
                            if (t_activeStructTree is not null) t_activeStructTree.PopElement();
                        }
                    }
                }
                finally
                {
                    if (t_activeStructTree is not null) t_activeStructTree.PopElement();
                }
                return cursorY + 6.0;
            }
            case PdfTableBlock tb:
                return RenderFlowTable(canvases, ref c, size, margins, bg, wm, tb.Table, cursorY, maxY, contentW, mergeMeta: tb.MergeMetadata);
            case PdfImageBlock ib:
            {
                double maxW = Math.Min(contentW, ib.MaxWidthPt ?? contentW), maxH = Math.Min(maxY - c.BodyTopY, ib.MaxHeightPt ?? 320.0);
                double aspect = ib.ImageInfo.HeightPx > 0 ? (double)ib.ImageInfo.WidthPx / ib.ImageInfo.HeightPx : 1.0;
                double dw = maxW, dh = dw / Math.Max(0.05, aspect);
                if (dh > maxH) { dh = maxH; dw = dh * aspect; }
                if (cursorY + dh > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                double x = ib.Alignment switch { TextAlignment.Center => left + (contentW - dw) * 0.5, TextAlignment.Right => left + contentW - dw, _ => left };
                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "Figure", altText: "Embedded image");
                if (ib.ImageInfo.Format == OoxmlImageFormat.Svg)
                {
                    PdfSvgVectorRenderer.RenderSvg(c.Stream, c.HeightPt, x, cursorY, dw, dh, Encoding.UTF8.GetString(ib.ImageBytes), c.RegisterOpacity, c.RegisterShading, t_activeFontRegistry);
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                    return cursorY + dh + 8.0;
                }
                string res = c.RegisterImage(ib.ImageBytes, ib.ImageInfo);
                if (ib.Opacity < 0.9999)
                {
                    string gs = c.RegisterOpacity(ib.Opacity);
                    c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs {PdfWriterEngine.FormatNum(dw)} 0 0 {PdfWriterEngine.FormatNum(dh)} {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(c.HeightPt - cursorY - dh)} cm {res} Do /GS0 gs Q\n");
                }
                else
                {
                    c.Stream.Append(CultureInfo.InvariantCulture, $"q {PdfWriterEngine.FormatNum(dw)} 0 0 {PdfWriterEngine.FormatNum(dh)} {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(c.HeightPt - cursorY - dh)} cm {res} Do Q\n");
                }
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + dh + 8.0;
            }
            case PdfChartBlock cb:
            {
                double dw = Math.Min(contentW, cb.WidthPt), dh = Math.Min(maxY - c.BodyTopY, cb.HeightPt);
                if (cursorY + dh > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "Figure", altText: string.IsNullOrWhiteSpace(cb.Chart.ChartTitle) ? "Chart" : cb.Chart.ChartTitle);
                RenderChart(c, cb.Chart, left, cursorY, dw, dh);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + dh + 10.0;
            }
            case PdfHorizontalRuleBlock hr:
                if (cursorY + 8.0 > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                PdfWriterEngine.DrawLineTopDown(c.Stream, c.HeightPt, left, cursorY + 3.0, left + contentW, cursorY + 3.0, hr.ColorHex, hr.ThicknessPt);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + 8.0;
            case PdfSpacerBlock sp: return Math.Min(maxY, cursorY + sp.HeightPt);
            case PdfFormFieldBlock fb:
            {
                double estH = fb.Field.Kind == PdfFormFieldKind.RadioGroup ? 44.0 : fb.FieldHeightPt + 10.0;
                if (cursorY + estH > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                return PdfAcroFormWriter.RenderFlowFormFieldBlock(c.Stream, c.HeightPt, left, contentW, cursorY, fb, canvases.Count - 1, c.FormFields, t_activeStructTree);
            }
            case PdfEquationBlock eq:
            {
                PdfFontFamilyRegistry reg = t_activeFontRegistry ?? PdfFontFamilyRegistry.Create(PdfEmbeddedFontManager.Create(null, false));
                MathRowNode ast = MathLatexParser.Parse(eq.Latex);
                (double _, double asc, double desc) = PdfMathVectorRenderer.Measure(ast, eq.Options.FontSizePt, reg);
                double dh = Math.Max(22.0, asc + desc + 14.0);
                if (cursorY + dh > maxY && cursorY > c.BodyTopY + 1.0) { c = PushNewPage(canvases, size, margins, bg, wm); cursorY = c.BodyTopY; }
                if (!string.IsNullOrWhiteSpace(eq.Options.BackgroundHex))
                {
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, left, cursorY, contentW, dh, eq.Options.BackgroundHex, null, 0.0, 4.0);
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                }
                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "Formula", actualText: eq.Latex);
                double boxY = c.HeightPt - cursorY - dh;
                PdfMathVectorRenderer.AppendEquationInRect(
                    c.Stream, ast, left, boxY, contentW, dh,
                    eq.Options.FontSizePt, eq.Options.ColorHex ?? DocumentFluentPalette.TextPrimary,
                    eq.Options.Alignment, eq.Options.EquationNumber, reg);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + dh + 6.0;
            }
            case PdfTocBlock toc:
                return RenderTocFlowBlock(canvases, ref c, size, margins, bg, wm, toc, cursorY, maxY, contentW);
            default: return cursorY;
        }
    }

    internal static string ReplacePageTokens(string s, int page, int total)
    {
        string p = page.ToString(CultureInfo.InvariantCulture);
        string t = total.ToString(CultureInfo.InvariantCulture);
        return s.Replace("{PageNumber}", p, StringComparison.Ordinal)
                .Replace("{TotalPages}", t, StringComparison.Ordinal)
                .Replace("{PAGE}", p, StringComparison.Ordinal)
                .Replace("{NUMPAGES}", t, StringComparison.Ordinal);
    }
}
