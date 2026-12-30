using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Pdf;

internal static partial class PdfCanvasRenderer
{
    private readonly record struct RichLineSegment(
        string Text,
        double WidthPt,
        double FontSizePt,
        PdfFontFamily Font,
        string ColorHex,
        bool IsItalic,
        bool IsUnderline,
        bool IsStrikethrough);

    private static double RenderRichParagraphBlock(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas c,
        PdfParagraphBlock p,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        double left,
        double contentW,
        double cursorY,
        double maxY)
    {
        TextAlignment effectiveAlign = ResolveEffectivePdfAlignment(p.Alignment, p.HasExplicitAlignment, t_activeWritingDirection, p.IsRightToLeft);
        double indL = Math.Min(p.LeftIndentPt, contentW * 0.45);
        double indR = Math.Min(p.RightIndentPt, Math.Max(0.0, contentW - indL - 48.0));
        double paraW = Math.Max(48.0, contentW - indL - indR);
        double firstLineOffset = effectiveAlign == TextAlignment.Left
            ? Math.Clamp(p.FirstLineIndentPt, -indL, paraW * 0.35)
            : 0.0;

        List<(List<RichLineSegment> Segments, double TotalWidthPt, double MaxFontPt)> wrappedLines =
            WrapRichParagraphRuns(p.RichRuns!, paraW, Math.Max(24.0, paraW - Math.Max(0.0, firstLineOffset)), p.FontSizePt);

        if (p.SpaceBeforePt > 0.0 && cursorY > c.BodyTopY + 1.0)
            cursorY += p.SpaceBeforePt;

        double totalHeight = 0.0;
        for (int i = 0; i < wrappedLines.Count; i++)
            totalHeight += Math.Max(p.FontSizePt, wrappedLines[i].MaxFontPt) * p.LineHeightMultiplier;

        double blockH = totalHeight + (p.KeepWithNext ? 28.0 : 0.0);
        if ((p.KeepLinesTogether || p.KeepWithNext) &&
            cursorY + blockH > maxY &&
            cursorY > c.BodyTopY + 1.0 &&
            totalHeight <= maxY - c.BodyTopY)
        {
            c = PushNewPage(canvases, size, margins, bg, wm);
            cursorY = c.BodyTopY;
        }

        bool inMcid = false;
        if (t_activeStructTree is not null && wrappedLines.Count > 0)
        {
            t_activeStructTree.BeginLeafMcid(c.Stream, c.PageIndex, "P");
            inMcid = true;
        }

        for (int li = 0; li < wrappedLines.Count; li++)
        {
            (List<RichLineSegment> segs, double lineWidthPt, double maxFs) = wrappedLines[li];
            double effFs = Math.Max(p.FontSizePt, maxFs);
            double lh = effFs * p.LineHeightMultiplier;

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

            double offset = li == 0 ? firstLineOffset : 0.0;
            double lineX = left + indL + offset;
            double boxW = Math.Max(24.0, paraW - Math.Max(0.0, offset));
            double penX = effectiveAlign switch
            {
                TextAlignment.Center => lineX + Math.Max(0.0, (boxW - lineWidthPt) * 0.5),
                TextAlignment.Right => lineX + Math.Max(0.0, boxW - lineWidthPt),
                _ => lineX
            };
            double baselineY = cursorY + effFs * 0.85;

            for (int si = 0; si < segs.Count; si++)
            {
                RichLineSegment seg = segs[si];
                PdfWriterEngine.DrawStyledRunTopDown(
                    c.Stream,
                    c.HeightPt,
                    seg.Text,
                    penX,
                    baselineY,
                    seg.FontSizePt,
                    seg.Font,
                    seg.ColorHex,
                    seg.IsItalic,
                    seg.IsUnderline,
                    seg.IsStrikethrough);
                penX += seg.WidthPt;
            }

            cursorY += lh;
        }

        if (inMcid) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
        return cursorY + p.SpaceAfterPt;
    }

    private static List<(List<RichLineSegment> Segments, double TotalWidthPt, double MaxFontPt)> WrapRichParagraphRuns(
        List<PdfParagraphRun> runs,
        double lineMaxW,
        double firstLineMaxW,
        double defaultFontPt)
    {
        var lines = new List<(List<RichLineSegment>, double, double)>();
        var curSegments = new List<RichLineSegment>();
        double curW = 0.0;
        double curMaxFs = defaultFontPt;
        double activeMaxW = firstLineMaxW;

        void FlushLine()
        {
            lines.Add((curSegments, curW, curMaxFs));
            curSegments = [];
            curW = 0.0;
            curMaxFs = defaultFontPt;
            activeMaxW = lineMaxW;
        }

        var tokenBuf = new StringBuilder();
        foreach (PdfParagraphRun run in runs)
        {
            PdfFontFamily font = run.IsMonospace ? PdfFontFamily.Mono : (run.IsBold ? PdfFontFamily.Bold : PdfFontFamily.Sans);
            double fs = run.FontSizePt > 1.0 ? run.FontSizePt : defaultFontPt;
            string text = run.Text;
            int idx = 0;
            while (idx < text.Length)
            {
                if (text[idx] == '\r') { idx++; continue; }
                if (text[idx] == '\n')
                {
                    FlushLine();
                    idx++;
                    continue;
                }

                // Collect either a single CJK/surrogate-pair glyph, a whitespace run, or a non-whitespace Latin word
                tokenBuf.Clear();
                char first = text[idx];
                if (first == ' ')
                {
                    while (idx < text.Length && text[idx] == ' ') tokenBuf.Append(text[idx++]);
                }
                else if (char.IsHighSurrogate(first) && idx + 1 < text.Length && char.IsLowSurrogate(text[idx + 1]))
                {
                    tokenBuf.Append(text[idx++]);
                    tokenBuf.Append(text[idx++]);
                }
                else if (first >= 0x2E80)
                {
                    tokenBuf.Append(text[idx++]);
                }
                else
                {
                    while (idx < text.Length && text[idx] is not (' ' or '\n' or '\r') && text[idx] < 0x2E80 && !char.IsHighSurrogate(text[idx]))
                        tokenBuf.Append(text[idx++]);
                }

                string piece = tokenBuf.ToString();
                double pieceW = PdfWriterEngine.MeasureTextWidthPt(piece, fs, font);

                if (curW > 0.0 && curW + pieceW > activeMaxW && piece.Trim().Length > 0)
                {
                    FlushLine();
                }

                // Split overly wide single token character-by-character if needed (preserving UTF-16 surrogate pairs)
                if (pieceW > activeMaxW && piece.Length > 1 && !(piece.Length == 2 && char.IsSurrogatePair(piece, 0)))
                {
                    var chunk = new StringBuilder();
                    double chunkW = 0.0;
                    for (int ci = 0; ci < piece.Length; ci++)
                    {
                        bool isPair = char.IsHighSurrogate(piece[ci]) && ci + 1 < piece.Length && char.IsLowSurrogate(piece[ci + 1]);
                        double cw = isPair
                            ? PdfWriterEngine.MeasureTextWidthPt(piece.Substring(ci, 2), fs, font)
                            : PdfWriterEngine.MeasureCharWidth(piece[ci], fs, font);
                        if (chunk.Length > 0 && curW + chunkW + cw > activeMaxW)
                        {
                            AppendOrCoalesceSegment(curSegments, chunk.ToString(), chunkW, fs, font, run);
                            curW += chunkW;
                            if (fs > curMaxFs) curMaxFs = fs;
                            FlushLine();
                            chunk.Clear();
                            chunkW = 0.0;
                        }
                        chunk.Append(piece[ci]);
                        if (isPair)
                        {
                            ci++;
                            chunk.Append(piece[ci]);
                        }
                        chunkW += cw;
                    }
                    if (chunk.Length > 0)
                    {
                        AppendOrCoalesceSegment(curSegments, chunk.ToString(), chunkW, fs, font, run);
                        curW += chunkW;
                        if (fs > curMaxFs) curMaxFs = fs;
                    }
                    continue;
                }

                if (curW == 0.0 && piece.Trim().Length == 0)
                    continue;

                AppendOrCoalesceSegment(curSegments, piece, pieceW, fs, font, run);
                curW += pieceW;
                if (fs > curMaxFs) curMaxFs = fs;
            }
        }

        if (curSegments.Count > 0 || lines.Count == 0)
            lines.Add((curSegments, curW, curMaxFs));

        return lines;
    }

    private static void AppendOrCoalesceSegment(
        List<RichLineSegment> segments,
        string text,
        double widthPt,
        double fontSizePt,
        PdfFontFamily font,
        PdfParagraphRun run)
    {
        if (segments.Count > 0)
        {
            RichLineSegment prev = segments[^1];
            if (prev.Font == font &&
                Math.Abs(prev.FontSizePt - fontSizePt) < 0.05 &&
                string.Equals(prev.ColorHex, run.ColorHex, StringComparison.OrdinalIgnoreCase) &&
                prev.IsItalic == run.IsItalic &&
                prev.IsUnderline == run.IsUnderline &&
                prev.IsStrikethrough == run.IsStrikethrough)
            {
                segments[^1] = prev with { Text = prev.Text + text, WidthPt = prev.WidthPt + widthPt };
                return;
            }
        }

        segments.Add(new RichLineSegment(
            text, widthPt, fontSizePt, font, run.ColorHex,
            run.IsItalic, run.IsUnderline, run.IsStrikethrough));
    }
}
