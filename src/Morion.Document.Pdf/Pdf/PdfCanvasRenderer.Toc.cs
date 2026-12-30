using System;
using System.Collections.Generic;
using System.Globalization;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

internal static partial class PdfCanvasRenderer
{
    [ThreadStatic]
    private static IReadOnlyList<PdfBookmarkItem>? t_measuredHeadings;

    private static List<PdfBookmarkItem> MeasureHeadingPagesForToc(
        PdfDocumentBuilder doc,
        PdfFontFamilyRegistry fontRegistry)
    {
        PdfStructureTreeBuilder? prevStructTree = t_activeStructTree;
        t_activeStructTree = null;
        t_activeFontRegistry = fontRegistry;
        var dryHeadings = new List<PdfBookmarkItem>();
        var canvases = new List<PdfPageCanvas>();

        try
        {
            if (doc.ComposeAction is not null)
            {
                PdfLayoutEngine.RenderComposedDocument(doc, canvases, fontRegistry);
            }

            IReadOnlyList<PdfPageBuilder> sourcePages = doc.Pages;
            if (sourcePages.Count == 0 && canvases.Count == 0)
            {
                canvases.Add(StartNewCanvas(doc.DefaultPageSize, doc.DefaultMargins, doc.DefaultBackgroundOptions, doc.DefaultWatermarkOptions, isFlow: true));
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
                canvases.Add(canvas);
                RenderPositionedItems(canvas, page, canvases.Count - 1);

                double cursorY = canvas.BodyTopY;
                double maxY = canvas.BodyBottomY;
                double contentW = Math.Max(72.0, size.WidthPt - margins.LeftPt - margins.RightPt);
                if (doc.WritingDirectionValue is PdfWritingDirection.VerticalRightToLeft or PdfWritingDirection.VerticalLeftToRight)
                {
                    RenderVerticalPageBlocks(
                        canvases, ref canvas, size, margins, bg, wm, page.Blocks,
                        doc.WritingDirectionValue, collectHeadingBookmarks: true, dryHeadings);
                }
                else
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

                        cursorY = RenderFlowBlock(canvases, ref canvas, size, margins, bg, wm, block, cursorY, maxY, contentW, collectHeadingBookmarks: true, dryHeadings);
                    }
                }
            }
        }
        finally
        {
            for (int i = 0; i < canvases.Count; i++)
                canvases[i].ReturnPooledStream();
            t_activeFontRegistry = null;
            t_activeStructTree = prevStructTree;
        }

        return dryHeadings;
    }

    private static double RenderTocFlowBlock(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas c,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        PdfTocBlock toc,
        double cursorY,
        double maxY,
        double contentW)
    {
        double left = margins.LeftPt;
        List<PdfTocRenderEntry> entries = ResolvePdfTocRenderEntries(toc);

        double pad = 10.0;
        double titleH = string.IsNullOrWhiteSpace(toc.Title) ? 0.0 : 22.0;
        if (cursorY + pad + titleH + 18.0 > maxY && cursorY > c.BodyTopY + 1.0)
        {
            c = PushNewPage(canvases, size, margins, bg, wm);
            cursorY = c.BodyTopY;
        }

        double blockStartY = cursorY;
        cursorY += 4.0;
        bool pushedToc = t_activeStructTree is not null;
        if (pushedToc) t_activeStructTree!.PushElement("TOC", pageIndex: c.PageIndex);
        try
        {
            if (!string.IsNullOrWhiteSpace(toc.Title))
            {
                if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "H2");
                PdfWriterEngine.DrawAlignedLineTopDown(
                    c.Stream, c.HeightPt, toc.Title, left, contentW,
                    cursorY + 13.0, 14.0, PdfFontFamily.Bold, DocumentFluentPalette.TextPrimary, TextAlignment.Left);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                cursorY += 20.0;
            }

            if (entries.Count == 0)
            {
                const double emptyH = 15.0;
                if (cursorY + emptyH > maxY && cursorY > c.BodyTopY + 1.0)
                {
                    c = PushNewPage(canvases, size, margins, bg, wm);
                    cursorY = c.BodyTopY;
                }
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                PdfWriterEngine.DrawAlignedLineTopDown(
                    c.Stream, c.HeightPt, "—", left + 4.0, contentW - 8.0,
                    cursorY + 10.0, 9.5, PdfFontFamily.Sans, DocumentFluentPalette.TextMuted, TextAlignment.Left);
                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                return cursorY + emptyH + 6.0;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                PdfTocRenderEntry entry = entries[i];
                int lvl = Math.Clamp(entry.HeadingLevel, 1, 6);
                double indent = (lvl - 1) * 14.0;
                double fontSize = lvl == 1 ? 10.5 : 9.8;
                PdfFontFamily font = lvl == 1 ? PdfFontFamily.Bold : PdfFontFamily.Sans;
                double rowH = 16.0;

                if (cursorY + rowH > maxY && cursorY > c.BodyTopY + 1.0)
                {
                    c = PushNewPage(canvases, size, margins, bg, wm);
                    cursorY = c.BodyTopY;
                }

                double titleX = left + Math.Min(indent, contentW * 0.45);
                string pgStr = Math.Max(1, entry.PageNumber).ToString(CultureInfo.InvariantCulture);
                double pgW = toc.ShowPageNumbers ? PdfWriterEngine.MeasureTextWidthPt(pgStr, fontSize, font) + 8.0 : 0.0;
                double availTitleW = Math.Max(40.0, left + contentW - titleX - pgW - 6.0);
                List<string> titleLines = PdfWriterEngine.WrapText(entry.Title, availTitleW, fontSize, font);
                string displayTitle = titleLines.Count > 0 ? titleLines[0] : entry.Title;
                double actualTitleW = Math.Min(availTitleW, PdfWriterEngine.MeasureTextWidthPt(displayTitle, fontSize, font));

                double baseline = cursorY + 11.5;
                if (t_activeStructTree is not null) t_activeStructTree.PushElement("TOCI", pageIndex: c.PageIndex);
                try
                {
                    if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "P");
                    PdfWriterEngine.DrawAlignedLineTopDown(
                        c.Stream, c.HeightPt, displayTitle, titleX, availTitleW + 4.0,
                        baseline, fontSize, font, DocumentFluentPalette.TextPrimary, TextAlignment.Left);
                    if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);

                    if (toc.ShowPageNumbers)
                    {
                        if (toc.UseDottedLeader)
                        {
                            double dotsStart = titleX + actualTitleW + 6.0;
                            double dotsEnd = left + contentW - pgW - 2.0;
                            if (dotsEnd > dotsStart + 8.0)
                            {
                                double pdfLineY = c.HeightPt - (baseline - 1.5);
                                if (t_activeStructTree is not null) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                                c.Stream.Append(CultureInfo.InvariantCulture,
                                    $"q {PdfWriterEngine.FormatColorOp(DocumentFluentPalette.StrokeSubtle, true)} 0.6 w [ 1.4 2.6 ] 0 d {PdfWriterEngine.FormatNum(dotsStart)} {PdfWriterEngine.FormatNum(pdfLineY)} m {PdfWriterEngine.FormatNum(dotsEnd)} {PdfWriterEngine.FormatNum(pdfLineY)} l S Q\n");
                                if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                            }
                        }

                        if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "Span");
                        PdfWriterEngine.DrawAlignedLineTopDown(
                            c.Stream, c.HeightPt, pgStr, left + contentW - pgW, pgW,
                            baseline, fontSize, font, DocumentFluentPalette.TextSecondary, TextAlignment.Right);
                        if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                    }

                    if (entry.PageNumber > 0)
                    {
                        var linkRect = new PdfRect(
                            titleX,
                            Math.Max(0.0, c.HeightPt - (cursorY + rowH)),
                            left + contentW,
                            Math.Min(c.HeightPt, c.HeightPt - cursorY)).Normalized();
                        c.LinkAnnotations.Add(new PdfLinkAnnotation(canvases.Count - 1, linkRect, Uri: null, TargetPage1Based: entry.PageNumber));
                    }

                    cursorY += rowH;

                    if (toc.DisplayMode == WordTocDisplayMode.StaticContent && !string.IsNullOrWhiteSpace(entry.SummaryContent))
                    {
                        double sumX = titleX + 10.0;
                        double sumW = Math.Max(48.0, left + contentW - sumX - 10.0);
                        List<string> sumLines = PdfWriterEngine.WrapText(entry.SummaryContent, sumW, 8.8, PdfFontFamily.Sans);
                        foreach (string sl in sumLines)
                        {
                            const double slH = 12.0;
                            if (cursorY + slH > maxY && cursorY > c.BodyTopY + 1.0)
                            {
                                c = PushNewPage(canvases, size, margins, bg, wm);
                                cursorY = c.BodyTopY;
                            }

                            if (t_activeStructTree is not null) t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "P");
                            PdfWriterEngine.DrawAlignedLineTopDown(
                                c.Stream, c.HeightPt, sl, sumX, sumW,
                                cursorY + 8.5, 8.8, PdfFontFamily.Sans, DocumentFluentPalette.TextSecondary, TextAlignment.Left);
                            if (t_activeStructTree is not null) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
                            cursorY += slH;
                        }

                        cursorY += 2.0;
                    }
                }
                finally
                {
                    if (t_activeStructTree is not null) t_activeStructTree.PopElement();
                }
            }
        }
        finally
        {
            if (pushedToc) t_activeStructTree!.PopElement();
        }

        _ = blockStartY;
        return cursorY + 8.0;
    }

    private static List<PdfTocRenderEntry> ResolvePdfTocRenderEntries(PdfTocBlock toc)
    {
        if (toc.DisplayMode == WordTocDisplayMode.StaticContent)
        {
            var result = new List<PdfTocRenderEntry>(toc.StaticEntries.Count);
            foreach (PdfTocRenderEntry e in toc.StaticEntries)
            {
                int pageNum = e.PageNumber;
                if (t_measuredHeadings is { Count: > 0 } measured)
                {
                    for (int h = 0; h < measured.Count; h++)
                    {
                        if (string.Equals(measured[h].Title, e.Title.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            pageNum = measured[h].PageNumber1Based;
                            break;
                        }
                    }
                }
                result.Add(e with { PageNumber = Math.Max(1, pageNum) });
            }
            return result;
        }

        var indexList = new List<PdfTocRenderEntry>();
        int maxLvl = Math.Clamp(toc.MaxLevel, 1, 6);
        if (t_measuredHeadings is { Count: > 0 } headings)
        {
            foreach (PdfBookmarkItem b in headings)
            {
                if (b.Level <= maxLvl)
                {
                    indexList.Add(new PdfTocRenderEntry(b.Level, b.Title, b.PageNumber1Based));
                }
            }
        }
        else if (toc.StaticEntries.Count > 0)
        {
            foreach (PdfTocRenderEntry e in toc.StaticEntries)
            {
                if (e.HeadingLevel <= maxLvl)
                {
                    indexList.Add(e);
                }
            }
        }

        return indexList;
    }
}
