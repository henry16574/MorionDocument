using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

internal static partial class PdfCanvasRenderer
{
    private sealed class VerticalColumnCursor(
        double startX,
        double minX,
        double maxX,
        double topY,
        double bottomY,
        bool rightToLeftFlow)
    {
        public double X { get; set; } = startX;
        public double Y { get; set; } = topY;
        public double MinX { get; } = minX;
        public double MaxX { get; } = maxX;
        public double TopY { get; } = topY;
        public double BottomY { get; } = bottomY;
        public bool RightToLeftFlow { get; } = rightToLeftFlow;
        public double CurrentColumnWidth { get; set; }
    }

    private static TextAlignment ResolveEffectivePdfAlignment(
        TextAlignment requested,
        bool hasExplicitAlignment,
        PdfWritingDirection docDir,
        bool paraRtl)
    {
        bool isRtl = paraRtl || docDir == PdfWritingDirection.HorizontalRightToLeft;
        if (!hasExplicitAlignment && isRtl && requested == TextAlignment.Left)
        {
            return TextAlignment.Right;
        }

        return requested;
    }

    private static void RenderVerticalPageBlocks(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas canvas,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        IReadOnlyList<PdfBlock> blocks,
        PdfWritingDirection direction,
        bool collectHeadingBookmarks,
        List<PdfBookmarkItem> autoBookmarks)
    {
        bool rtlFlow = direction == PdfWritingDirection.VerticalRightToLeft;
        double contentW = Math.Max(72.0, size.WidthPt - margins.LeftPt - margins.RightPt);
        double defaultColW = 18.0;
        var cursor = new VerticalColumnCursor(
            startX: rtlFlow ? margins.LeftPt + contentW - defaultColW : margins.LeftPt,
            minX: margins.LeftPt,
            maxX: margins.LeftPt + contentW,
            topY: canvas.BodyTopY,
            bottomY: canvas.BodyBottomY,
            rightToLeftFlow: rtlFlow);

        foreach (PdfBlock block in blocks)
        {
            if (block is PdfPageBreakBlock)
            {
                canvas = PushNewPage(canvases, size, margins, bg, wm);
                cursor.X = rtlFlow ? canvas.Margins.LeftPt + contentW - defaultColW : canvas.Margins.LeftPt;
                cursor.Y = canvas.BodyTopY;
                cursor.CurrentColumnWidth = 0.0;
                continue;
            }

            switch (block)
            {
                case PdfHeadingBlock h:
                {
                    double fs = h.Level switch { 1 => 18.0, 2 => 14.5, 3 => 12.5, 4 => 11.2, _ => 10.5 };
                    if (cursor.Y > cursor.TopY + 1.0)
                    {
                        AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, fs * 1.48);
                    }
                    if (collectHeadingBookmarks && !string.IsNullOrWhiteSpace(h.Text))
                    {
                        autoBookmarks.Add(new PdfBookmarkItem(h.Text.Trim(), canvases.Count, h.Level));
                    }
                    DrawVerticalTextRuns(
                        canvases, ref canvas, size, margins, bg, wm, cursor,
                        h.Text, fs, PdfFontFamily.Bold, h.ColorHex, $"H{Math.Clamp(h.Level, 1, 6)}");
                    AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, fs * 1.55);
                    break;
                }
                case PdfParagraphItemBlock pb:
                {
                    PdfParagraphBlock p = pb.Paragraph;
                    PdfFontFamily font = p.IsMonospace ? PdfFontFamily.Mono : (p.IsBold ? PdfFontFamily.Bold : PdfFontFamily.Sans);
                    double colStep = Math.Max(14.0, p.FontSizePt * Math.Clamp(p.LineHeightMultiplier, 1.15, 1.8));
                    if (cursor.Y > cursor.TopY + 1.0)
                    {
                        AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colStep);
                    }
                    string paraText = p.Content;
                    if (string.IsNullOrEmpty(paraText) && p.RichRuns is { Count: > 0 } richRuns)
                    {
                        var sb = new StringBuilder();
                        foreach (PdfParagraphRun run in richRuns)
                            sb.Append(run.Text);
                        paraText = sb.ToString();
                    }
                    DrawVerticalTextRuns(
                        canvases, ref canvas, size, margins, bg, wm, cursor,
                        paraText, p.FontSizePt, font, p.ColorHex, "P");
                    AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colStep);
                    break;
                }
                case PdfBulletListBlock bl:
                {
                    double colStep = Math.Max(14.0, bl.FontSizePt * 1.45);
                    if (t_activeStructTree is not null) t_activeStructTree.PushElement("L", pageIndex: canvas.PageIndex);
                    try
                    {
                        foreach (string item in bl.Items)
                        {
                            if (cursor.Y > cursor.TopY + 1.0)
                            {
                                AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colStep);
                            }
                            if (t_activeStructTree is not null) t_activeStructTree.PushElement("LI", pageIndex: canvas.PageIndex);
                            try
                            {
                                DrawVerticalTextRuns(
                                    canvases, ref canvas, size, margins, bg, wm, cursor,
                                    "• " + item, bl.FontSizePt, PdfFontFamily.Sans, DocumentFluentPalette.TextPrimary, "LBody");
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
                    AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colStep);
                    break;
                }
                default:
                {
                    // Composite blocks (StaticContent TOC, tables, images, equations) start cleanly on horizontal/block Y flow.
                    double blockY = cursor.Y > cursor.TopY + 1.0 ? cursor.TopY : cursor.Y;
                    if (cursor.Y > cursor.TopY + 1.0)
                    {
                        canvas = PushNewPage(canvases, size, margins, bg, wm);
                        blockY = canvas.BodyTopY;
                    }
                    double nextY = RenderFlowBlock(
                        canvases, ref canvas, size, margins, bg, wm, block,
                        blockY, canvas.BodyBottomY, contentW, collectHeadingBookmarks, autoBookmarks);
                    cursor.X = rtlFlow ? margins.LeftPt + contentW - defaultColW : margins.LeftPt;
                    cursor.Y = Math.Min(canvas.BodyBottomY, nextY);
                    if (cursor.Y > cursor.TopY + 12.0 && block is PdfTocBlock or PdfTableBlock)
                    {
                        canvas = PushNewPage(canvases, size, margins, bg, wm);
                        cursor.Y = canvas.BodyTopY;
                        cursor.X = rtlFlow ? margins.LeftPt + contentW - defaultColW : margins.LeftPt;
                    }
                    break;
                }
            }
        }
    }

    private static void AdvanceVerticalColumn(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas canvas,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        VerticalColumnCursor cursor,
        double columnAdvancePt)
    {
        double step = Math.Max(14.0, Math.Max(cursor.CurrentColumnWidth, columnAdvancePt));
        cursor.Y = cursor.TopY;
        cursor.CurrentColumnWidth = step;
        if (cursor.RightToLeftFlow)
        {
            cursor.X -= step;
            if (cursor.X < cursor.MinX - 0.5)
            {
                canvas = PushNewPage(canvases, size, margins, bg, wm);
                double contentW = Math.Max(72.0, size.WidthPt - margins.LeftPt - margins.RightPt);
                cursor.X = canvas.Margins.LeftPt + contentW - step;
                cursor.Y = canvas.BodyTopY;
            }
        }
        else
        {
            cursor.X += step;
            if (cursor.X + step > cursor.MaxX + 0.5)
            {
                canvas = PushNewPage(canvases, size, margins, bg, wm);
                cursor.X = canvas.Margins.LeftPt;
                cursor.Y = canvas.BodyTopY;
            }
        }
    }

    private static void DrawVerticalTextRuns(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas canvas,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        VerticalColumnCursor cursor,
        string text,
        double fontSizePt,
        PdfFontFamily font,
        string colorHex,
        string structRole = "P")
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        double colWidth = Math.Max(14.0, fontSizePt * 1.48);
        cursor.CurrentColumnWidth = Math.Max(cursor.CurrentColumnWidth, colWidth);
        int idx = 0;
        bool inMcid = false;
        PdfPageCanvas mcidCanvas = canvas;

        void EnsureMcid(PdfPageCanvas target)
        {
            if (t_activeStructTree is null) return;
            if (inMcid && ReferenceEquals(mcidCanvas, target)) return;
            if (inMcid)
            {
                PdfStructureTreeBuilder.EndMarkedContent(mcidCanvas.Stream);
                inMcid = false;
            }
            mcidCanvas = target;
            t_activeStructTree.BeginLeafMcid(target.Stream, target.PageIndex, structRole);
            inMcid = true;
        }

        void CloseMcid()
        {
            if (!inMcid) return;
            PdfStructureTreeBuilder.EndMarkedContent(mcidCanvas.Stream);
            inMcid = false;
        }

        try
        {
            while (idx < text.Length)
            {
                char ch = text[idx];
                if (ch == '\r')
                {
                    idx++;
                    continue;
                }

                if (ch == '\n')
                {
                    AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colWidth);
                    idx++;
                    continue;
                }

                bool isPair = char.IsHighSurrogate(ch) && idx + 1 < text.Length && char.IsLowSurrogate(text[idx + 1]);
                if (isPair || IsUprightVerticalChar(ch))
                {
                    string glyphText = isPair ? text.Substring(idx, 2) : ch.ToString();
                    int step = isPair ? 2 : 1;
                    double adv = fontSizePt * 1.08;
                    if (cursor.Y + adv > cursor.BottomY && cursor.Y > cursor.TopY + 0.5)
                    {
                        AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colWidth);
                    }

                    EnsureMcid(canvas);
                    double glyphW = PdfWriterEngine.MeasureTextWidthPt(glyphText, fontSizePt, font);
                    double drawX = cursor.X + Math.Max(0.0, (colWidth - glyphW) * 0.5);
                    double baselineTopDown = cursor.Y + fontSizePt * 0.86;
                    PdfWriterEngine.DrawAlignedLineTopDown(
                        canvas.Stream, canvas.HeightPt, glyphText,
                        drawX, colWidth, baselineTopDown, fontSizePt, font, colorHex, TextAlignment.Left);
                    cursor.Y += adv;
                    idx += step;
                }
                else
                {
                    int start = idx;
                    while (idx < text.Length &&
                           text[idx] is not '\r' and not '\n' &&
                           !(char.IsHighSurrogate(text[idx]) && idx + 1 < text.Length && char.IsLowSurrogate(text[idx + 1])) &&
                           !IsUprightVerticalChar(text[idx]))
                    {
                        idx++;
                    }

                    string asciiRun = text[start..idx];
                    double runWidth = PdfWriterEngine.MeasureTextWidthPt(asciiRun, fontSizePt, font);
                    if (cursor.Y + runWidth > cursor.BottomY && cursor.Y > cursor.TopY + 0.5)
                    {
                        // Split across column boundaries word/char by char if needed.
                        for (int k = 0; k < asciiRun.Length; k++)
                        {
                            string one = asciiRun[k].ToString();
                            double cw = Math.Max(fontSizePt * 0.45, PdfWriterEngine.MeasureTextWidthPt(one, fontSizePt, font));
                            if (cursor.Y + cw > cursor.BottomY && cursor.Y > cursor.TopY + 0.5)
                            {
                                AdvanceVerticalColumn(canvases, ref canvas, size, margins, bg, wm, cursor, colWidth);
                            }

                            EnsureMcid(canvas);
                            DrawRotatedVerticalSegment(canvas, one, cursor.X + colWidth * 0.35, cursor.Y, fontSizePt, font, colorHex);
                            cursor.Y += cw;
                        }
                        continue;
                    }

                    EnsureMcid(canvas);
                    DrawRotatedVerticalSegment(canvas, asciiRun, cursor.X + colWidth * 0.35, cursor.Y, fontSizePt, font, colorHex);
                    cursor.Y += Math.Max(fontSizePt * 0.45, runWidth);
                }
            }
        }
        finally
        {
            CloseMcid();
        }
    }

    private static void DrawRotatedVerticalSegment(
        PdfPageCanvas canvas,
        string text,
        double baselineX,
        double startTopDownY,
        double fontSizePt,
        PdfFontFamily font,
        string colorHex)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        double pdfY = canvas.HeightPt - startTopDownY;
        canvas.Stream.Append(CultureInfo.InvariantCulture,
            $"q {PdfWriterEngine.FormatColorOp(colorHex, false)}\nBT 0 -1 1 0 {PdfWriterEngine.FormatNum(baselineX)} {PdfWriterEngine.FormatNum(pdfY)} Tm\n");
        PdfWriterEngine.AppendSegmentedTextOperators(canvas.Stream, text, fontSizePt, font);
        canvas.Stream.Append("ET Q\n");
    }

    private static bool IsUprightVerticalChar(char ch) =>
        (ch >= 0x2E80 && !char.IsSurrogate(ch)) || ch is '\u3000';
}
