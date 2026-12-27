using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

public static partial class PdfToWordConverter
{
    private static void EmitBorderlessTable(
        WordDocumentBuilder word,
        List<TextRow> rows,
        double[] colStarts,
        double bodyFontPt)
    {
        int colCount = colStarts.Length;
        bool firstIsHeader = rows[0].Segments.TrueForAll(static s => s.IsBold);

        word.AddTable(tbl =>
        {
            tbl.Style(WordTablePreset.FluentCard);
            for (int r = 0; r < rows.Count; r++)
            {
                string[] cellTexts = new string[colCount];
                Array.Fill(cellTexts, string.Empty);

                foreach (PdfLayoutLine seg in rows[r].Segments)
                {
                    int ci = FindNearestCluster(colStarts, seg.LeftPt);
                    cellTexts[ci] = string.IsNullOrEmpty(cellTexts[ci])
                        ? seg.Text
                        : $"{cellTexts[ci]} {seg.Text}";
                }

                bool isHdr = firstIsHeader && r == 0;
                Action<WordTableRowBuilder> buildRow = row =>
                {
                    for (int c = 0; c < colCount; c++)
                    {
                        string val = OoxmlXmlSecurity.StripInvalidXmlChars(cellTexts[c]);
                        row.AddCell(val, cb =>
                        {
                            cb.FontSize(Math.Clamp(bodyFontPt - 0.5, 8.0, 11.0));
                            if (isHdr) cb.Bold();
                        });
                    }
                };

                if (isHdr) tbl.AddHeaderRow(buildRow);
                else tbl.AddRow(buildRow);
            }
        });
    }

    private readonly record struct WordRunStyleKey(bool IsBold, bool IsItalic, double FontSizePt, string? ColorHex);

    private static void EmitParagraphBlocks(
        List<PdfLayoutLine> lines,
        double bodyFontPt,
        PdfToWordOptions options,
        List<FlowItem> items,
        ref int seq)
    {
        if (lines.Count == 0) return;

        int i = 0;
        var pendingNumberedItems = new List<string>();
        double pendingNumberedTopPt = 0.0;
        double pendingNumberedLastBottomPt = 0.0;

        void FlushPendingNumbered(ref int s)
        {
            if (pendingNumberedItems.Count == 0) return;
            List<string> snapshot = [.. pendingNumberedItems];
            double numTop = pendingNumberedTopPt;
            items.Add(new FlowItem(numTop, ++s, w => w.AddNumberedList(snapshot)));
            pendingNumberedItems.Clear();
        }

        while (i < lines.Count)
        {
            PdfLayoutLine first = lines[i];
            int firstHeadingLevel = options.DetectHeadings ? InferHeadingLevel(first, bodyFontPt) : 0;
            bool firstIsBullet = BulletPrefixRegex().IsMatch(first.Text);
            bool firstIsNumbered = !firstIsBullet && NumberedPrefixRegex().IsMatch(first.Text);

            var group = new List<PdfLayoutLine> { first };
            int combinedLen = first.Text.Length;
            i++;

            while (i < lines.Count)
            {
                PdfLayoutLine prev = group[^1];
                PdfLayoutLine next = lines[i];

                if (firstHeadingLevel > 0)
                {
                    int nextHeadingLevel = options.DetectHeadings ? InferHeadingLevel(next, bodyFontPt) : 0;
                    double hGap = next.TopPt - prev.BottomPt;
                    double maxHeadingGap = Math.Max(6.0, prev.FontSizePt * 0.65);
                    bool canMergeHeading =
                        nextHeadingLevel == firstHeadingLevel &&
                        Math.Abs(next.FontSizePt - first.FontSizePt) <= 1.0 &&
                        next.Alignment == first.Alignment &&
                        AreHorizontalPositionsCompatible(first, next) &&
                        !BulletPrefixRegex().IsMatch(next.Text) &&
                        !NumberedPrefixRegex().IsMatch(next.Text) &&
                        hGap >= -prev.FontSizePt * 0.35 &&
                        hGap <= maxHeadingGap &&
                        combinedLen + next.Text.Length + 1 <= 180;

                    if (!canMergeHeading) break;

                    group.Add(next);
                    combinedLen += next.Text.Length + 1;
                    i++;
                    continue;
                }

                if (options.DetectHeadings && InferHeadingLevel(next, bodyFontPt) > 0) break;
                if (BulletPrefixRegex().IsMatch(next.Text) || NumberedPrefixRegex().IsMatch(next.Text)) break;

                double vGap = next.TopPt - prev.BottomPt;
                double maxGap = Math.Max(4.5, prev.FontSizePt * 0.72);
                bool sizeMatches = Math.Abs(next.FontSizePt - prev.FontSizePt) <= 1.25;
                bool alignMatches = next.Alignment == prev.Alignment;
                bool indentCompatible = AreHorizontalPositionsCompatible(first, next);
                bool calloutTitleBoundary =
                    prev.IsBold && !next.IsBold &&
                    Math.Abs(prev.FontSizePt - next.FontSizePt) >= 0.5 &&
                    !string.Equals(prev.ColorHex, next.ColorHex, StringComparison.OrdinalIgnoreCase);

                if (vGap > maxGap || vGap < -prev.FontSizePt * 0.4 || !sizeMatches || !alignMatches || !indentCompatible || calloutTitleBoundary)
                {
                    break;
                }

                group.Add(next);
                combinedLen += next.Text.Length + 1;
                i++;
            }

            string mergedText = JoinParagraphLines(group);
            if (string.IsNullOrWhiteSpace(mergedText)) continue;

            double topPt = first.TopPt;
            if (firstHeadingLevel > 0 && mergedText.Length <= 180 && !firstIsBullet)
            {
                FlushPendingNumbered(ref seq);
                int level = firstHeadingLevel;
                items.Add(new FlowItem(topPt, ++seq, w => w.AddHeading(mergedText, level)));
            }
            else if (firstIsBullet)
            {
                FlushPendingNumbered(ref seq);
                string stripped = BulletPrefixRegex().Replace(mergedText, string.Empty).Trim();
                if (!string.IsNullOrEmpty(stripped))
                {
                    items.Add(new FlowItem(topPt, ++seq, w => w.AddBulletList(stripped)));
                }
            }
            else if (firstIsNumbered)
            {
                string stripped = NumberedPrefixRegex().Replace(mergedText, string.Empty).Trim();
                if (!string.IsNullOrEmpty(stripped))
                {
                    if (pendingNumberedItems.Count > 0 &&
                        (topPt - pendingNumberedLastBottomPt) > Math.Max(28.0, first.FontSizePt * 2.8))
                    {
                        FlushPendingNumbered(ref seq);
                    }

                    if (pendingNumberedItems.Count == 0)
                        pendingNumberedTopPt = topPt;

                    pendingNumberedItems.Add(stripped);
                    pendingNumberedLastBottomPt = group[^1].BottomPt;
                }
            }
            else
            {
                FlushPendingNumbered(ref seq);
                PdfLayoutLine styleRef = first;
                double refBody = bodyFontPt;
                List<PdfLayoutLine> capturedGroup = group;
                items.Add(new FlowItem(topPt, ++seq, w => w.AddParagraph(p =>
                {
                    if (styleRef.Alignment != TextAlignment.Left) p.Align(styleRef.Alignment);
                    EmitParagraphRuns(p, capturedGroup, refBody);
                })));
            }
        }

        FlushPendingNumbered(ref seq);
    }

    private static bool AreHorizontalPositionsCompatible(PdfLayoutLine first, PdfLayoutLine next)
    {
        double tol = Math.Max(28.0, first.FontSizePt * 2.5);
        return first.Alignment switch
        {
            TextAlignment.Center => Math.Abs(next.CenterXPt - first.CenterXPt) <= tol,
            TextAlignment.Right => Math.Abs(next.RightPt - first.RightPt) <= tol,
            _ => Math.Abs(next.LeftPt - first.LeftPt) <= tol
        };
    }

    private static void EmitParagraphRuns(WordParagraphBuilder paragraph, List<PdfLayoutLine> group, double bodyFontPt)
    {
        bool allLinesBold = group.TrueForAll(static l => l.IsBold);
        var chunks = new List<(string Text, WordRunStyleKey Style)>();
        var buffer = new StringBuilder();
        WordRunStyleKey currentStyle = default;
        bool hasCurrentStyle = false;
        char lastEmittedChar = '\0';
        char prevLastEmittedChar = '\0';

        void FlushBuffer()
        {
            if (buffer.Length == 0 || !hasCurrentStyle) return;
            chunks.Add((buffer.ToString(), currentStyle));
            buffer.Clear();
        }

        void AppendStyled(string text, WordRunStyleKey style)
        {
            if (text.Length == 0) return;
            if (!hasCurrentStyle)
            {
                currentStyle = style;
                hasCurrentStyle = true;
            }
            else if (style != currentStyle)
            {
                FlushBuffer();
                currentStyle = style;
            }

            buffer.Append(text);
            if (text.Length >= 2)
            {
                prevLastEmittedChar = text[^2];
                lastEmittedChar = text[^1];
            }
            else
            {
                prevLastEmittedChar = lastEmittedChar;
                lastEmittedChar = text[0];
            }
        }

        for (int li = 0; li < group.Count; li++)
        {
            PdfLayoutLine line = group[li];
            string cleanLine = OoxmlXmlSecurity.StripInvalidXmlChars(line.Text).Trim();
            if (cleanLine.Length == 0) continue;

            if (lastEmittedChar != '\0')
            {
                char nextStart = cleanLine[0];
                if (lastEmittedChar == '-' && char.IsLetter(prevLastEmittedChar) && char.IsLetter(nextStart))
                {
                    if (buffer.Length > 0 && buffer[^1] == '-')
                    {
                        buffer.Length--;
                        lastEmittedChar = prevLastEmittedChar;
                    }
                    else if (chunks.Count > 0 && chunks[^1].Text.EndsWith('-'))
                    {
                        (string prevText, WordRunStyleKey prevStyle) = chunks[^1];
                        chunks[^1] = (prevText[..^1], prevStyle);
                        lastEmittedChar = prevLastEmittedChar;
                    }
                }
                else if (!char.IsWhiteSpace(lastEmittedChar) && !char.IsWhiteSpace(nextStart) &&
                         !(PdfLayoutGeometryHelper.IsWideCjkChar(lastEmittedChar) && PdfLayoutGeometryHelper.IsWideCjkChar(nextStart)))
                {
                    if (hasCurrentStyle)
                    {
                        buffer.Append(' ');
                        prevLastEmittedChar = lastEmittedChar;
                        lastEmittedChar = ' ';
                    }
                }
            }

            if (line.Runs.Count == 0)
            {
                AppendStyled(cleanLine, BuildRunStyleKey(line.IsBold, line.IsItalic, line.FontSizePt, line.ColorHex, bodyFontPt));
                continue;
            }

            bool forceLineBold = allLinesBold && !HasAnyNonBoldLatinRun(line.Runs);
            PdfLayoutTextRun? prevRun = null;
            for (int ri = 0; ri < line.Runs.Count; ri++)
            {
                PdfLayoutTextRun run = line.Runs[ri];
                string clean = OoxmlXmlSecurity.StripInvalidXmlChars(run.Text);
                if (clean.Length == 0) continue;

                if (prevRun is null)
                {
                    clean = clean.TrimStart();
                    if (clean.Length == 0) continue;
                }
                else if (lastEmittedChar != '\0')
                {
                    char currStart = clean[0];
                    double minFs = Math.Max(4.0, Math.Min(prevRun.FontSizePt, run.FontSizePt));
                    double gap = run.LeftPt - prevRun.RightPt;

                    if (char.IsWhiteSpace(lastEmittedChar) && char.IsWhiteSpace(currStart))
                    {
                        clean = clean.TrimStart();
                        if (clean.Length == 0) continue;
                    }
                    else if (!char.IsWhiteSpace(lastEmittedChar) && !char.IsWhiteSpace(currStart))
                    {
                        bool bothCjk = PdfLayoutGeometryHelper.IsWideCjkChar(lastEmittedChar) && PdfLayoutGeometryHelper.IsWideCjkChar(currStart);
                        double spaceThreshold = bothCjk ? minFs * 0.45 : Math.Max(1.5, minFs * 0.18);
                        if (gap > spaceThreshold && hasCurrentStyle)
                        {
                            buffer.Append(' ');
                            prevLastEmittedChar = lastEmittedChar;
                            lastEmittedChar = ' ';
                        }
                    }
                }

                WordRunStyleKey runStyle = BuildRunStyleKey(
                    forceLineBold || run.IsBold,
                    run.IsItalic,
                    run.FontSizePt,
                    run.ColorHex,
                    bodyFontPt);
                AppendStyled(clean, runStyle);
                prevRun = run;
            }

            // Trim trailing spaces at end of visual line before joining next line
            while (buffer.Length > 0 && buffer[^1] == ' ')
            {
                buffer.Length--;
            }

            if (buffer.Length > 0)
            {
                lastEmittedChar = buffer[^1];
                prevLastEmittedChar = buffer.Length >= 2
                    ? buffer[^2]
                    : (chunks.Count > 0 ? chunks[^1].Text[^1] : '\0');
            }
            else if (chunks.Count > 0)
            {
                string tail = chunks[^1].Text;
                lastEmittedChar = tail[^1];
                prevLastEmittedChar = tail.Length >= 2 ? tail[^2] : '\0';
            }
            else
            {
                lastEmittedChar = '\0';
                prevLastEmittedChar = '\0';
            }
        }

        FlushBuffer();

        for (int ci = 0; ci < chunks.Count; ci++)
        {
            (string text, WordRunStyleKey style) = chunks[ci];
            if (ci == 0) text = text.TrimStart();
            if (ci == chunks.Count - 1) text = text.TrimEnd();
            if (text.Length == 0) continue;

            paragraph.AddRun(text, r =>
            {
                if (style.IsBold) r.Bold();
                if (style.IsItalic) r.Italic();
                if (style.FontSizePt > 0.0) r.FontSize(style.FontSizePt);
                if (!string.IsNullOrEmpty(style.ColorHex)) r.Color(style.ColorHex);
            });
        }
    }

    private static WordRunStyleKey BuildRunStyleKey(bool isBold, bool isItalic, double fontSizePt, string? colorHex, double bodyFontPt)
    {
        double roundedSize = Math.Abs(fontSizePt - bodyFontPt) >= 0.9
            ? Math.Clamp(Math.Round(fontSizePt * 2.0) * 0.5, 7.0, 36.0)
            : 0.0;
        string? normalizedColor = !string.IsNullOrEmpty(colorHex) &&
                                  !string.Equals(colorHex, "000000", StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(colorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase)
            ? colorHex
            : null;
        return new WordRunStyleKey(isBold, isItalic, roundedSize, normalizedColor);
    }

    private static bool HasAnyNonBoldLatinRun(IReadOnlyList<PdfLayoutTextRun> runs)
    {
        for (int i = 0; i < runs.Count; i++)
        {
            PdfLayoutTextRun run = runs[i];
            if (run.IsBold) continue;
            foreach (char ch in run.Text)
            {
                if (ch < 0x80 && !char.IsWhiteSpace(ch)) return true;
            }
        }

        return false;
    }

    private static int InferHeadingLevel(PdfLayoutLine line, double bodyFontPt)
    {
        if (line.Text.Length > 120) return 0;
        if (BulletPrefixRegex().IsMatch(line.Text)) return 0;

        double diff = line.FontSizePt - bodyFontPt;
        double ratio = line.FontSizePt / Math.Max(6.0, bodyFontPt);
        if (diff < 2.5 && !line.IsBold) return 0;

        if (ratio >= 1.50 || diff >= 5.0) return 1;
        if (ratio >= 1.25 || diff >= 2.5) return 2;
        if (ratio >= 1.08 && line.IsBold) return 3;
        return 0;
    }

    private static string JoinParagraphLines(List<PdfLayoutLine> lines)
    {
        if (lines.Count == 1) return OoxmlXmlSecurity.StripInvalidXmlChars(lines[0].Text);

        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            string part = OoxmlXmlSecurity.StripInvalidXmlChars(lines[i].Text).Trim();
            if (part.Length == 0) continue;

            if (sb.Length > 0)
            {
                char prevEnd = sb[^1];
                char nextStart = part[0];
                if (prevEnd == '-' && sb.Length >= 2 && char.IsLetter(sb[^2]) && char.IsLetter(nextStart))
                {
                    sb.Length--; // Rejoin hyphenated Latin wrap cleanly
                }
                else if (!(PdfLayoutGeometryHelper.IsWideCjkChar(prevEnd) && PdfLayoutGeometryHelper.IsWideCjkChar(nextStart)))
                {
                    sb.Append(' ');
                }
            }
            sb.Append(part);
        }

        return sb.ToString().Trim();
    }

    private static void EmitImage(WordDocumentBuilder word, PdfLayoutImage img, double pageWidthPt, double usableWidthIn)
    {
        double targetW = img.HasExplicitPlacement
            ? Math.Clamp(img.WidthPt / 72.0, 0.35, usableWidthIn)
            : Math.Min(usableWidthIn, Math.Max(0.5, img.ImageInfo.WidthPx / 96.0));

        TextAlignment align = TextAlignment.Center;
        if (img.HasExplicitPlacement)
        {
            double centerRatio = (img.LeftPt + img.WidthPt * 0.5) / Math.Max(1.0, pageWidthPt);
            if (centerRatio < 0.38) align = TextAlignment.Left;
            else if (centerRatio > 0.62) align = TextAlignment.Right;
        }

        word.AddImage(img.EncodedBytes, opt => opt.WidthInches(targetW).Align(align));
    }

    private static PdfLayoutLine MergeRowSegmentsToLine(List<PdfLayoutLine> segments)
    {
        var sb = new StringBuilder();
        var mergedRuns = new List<PdfLayoutTextRun>(segments.Count * 2);
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        bool allBold = true;

        for (int i = 0; i < segments.Count; i++)
        {
            PdfLayoutLine s = segments[i];
            if (i > 0)
            {
                sb.Append("  ");
                double spacerL = right > double.MinValue ? right : s.LeftPt;
                bool spacerBold = segments[i - 1].IsBold && s.IsBold;
                mergedRuns.Add(new PdfLayoutTextRun(
                    "  ", spacerL, s.TopPt, Math.Max(spacerL, s.LeftPt), s.BottomPt, s.BaselineTopDownPt,
                    s.FontSizePt, spacerBold, IsItalic: false, IsMonospace: false, s.ColorHex,
                    string.Empty, 1.0, 0.0, s.DrawOrder));
            }

            sb.Append(s.Text);
            if (!s.IsBold) allBold = false;
            if (s.Runs.Count > 0)
            {
                bool promoteBold = s.IsBold && !HasAnyNonBoldLatinRun(s.Runs);
                for (int ri = 0; ri < s.Runs.Count; ri++)
                {
                    PdfLayoutTextRun r = s.Runs[ri];
                    mergedRuns.Add(promoteBold && !r.IsBold ? r with { IsBold = true } : r);
                }
            }
            else if (!string.IsNullOrEmpty(s.Text))
            {
                mergedRuns.Add(new PdfLayoutTextRun(
                    s.Text, s.LeftPt, s.TopPt, s.RightPt, s.BottomPt, s.BaselineTopDownPt,
                    s.FontSizePt, s.IsBold, s.IsItalic, s.IsMonospace, s.ColorHex,
                    string.Empty, 1.0, 0.0, s.DrawOrder));
            }

            if (s.LeftPt < left) left = s.LeftPt;
            if (s.TopPt < top) top = s.TopPt;
            if (s.RightPt > right) right = s.RightPt;
            if (s.BottomPt > bottom) bottom = s.BottomPt;
        }

        PdfLayoutLine lead = segments[0];
        return lead with
        {
            Runs = mergedRuns,
            Text = sb.ToString(),
            LeftPt = left,
            TopPt = top,
            RightPt = right,
            BottomPt = bottom,
            IsBold = allBold
        };
    }

    private static bool IsInsideAnySpan(double yPt, List<(double TopPt, double BottomPt)> spans, double tolerancePt)
    {
        foreach ((double top, double bottom) in CollectionsMarshal.AsSpan(spans))
        {
            if (yPt >= top - tolerancePt && yPt <= bottom + tolerancePt) return true;
        }
        return false;
    }

    private static int FindNearestCluster(double[] clusters, double x)
    {
        int best = 0;
        double bestDist = Math.Abs(clusters[0] - x);
        for (int i = 1; i < clusters.Length; i++)
        {
            double d = Math.Abs(clusters[i] - x);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }
}
