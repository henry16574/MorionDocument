using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

internal static partial class PdfWriterEngine
{
    internal static string FormatPdfMetadataString(string text)
    {
        foreach (char c in text)
        {
            if (c < 0x20 || c > 0x7E) return "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";
        }
        return "(" + EscapePdfLiteral(text) + ")";
    }

    internal static void AppendSegmentedTextOperators(StringBuilder sb, string text, double fontSizePt, PdfFontFamily font)
    {
        if (string.IsNullOrEmpty(text)) return;
        string asciiFont = font switch { PdfFontFamily.Bold => "/F2", PdfFontFamily.Mono => "/F3", _ => "/F1" };
        PdfEmbeddedFontManager? fm = t_activeFontManager is { HasEmbeddedFont: true } active ? active : null;

        int i = 0;
        while (i < text.Length)
        {
            if (text[i] < 0x20 || text[i] == 0x7F)
            {
                i++;
                continue;
            }

            bool embedAscii = t_requireEmbeddedFonts && fm is not null && fm.CanEncodeChar(text[i]);
            if (text[i] >= 0x20 && text[i] <= 0x7E && !embedAscii)
            {
                int start = i;
                while (i < text.Length && text[i] >= 0x20 && text[i] <= 0x7E &&
                       !(t_requireEmbeddedFonts && fm is not null && fm.CanEncodeChar(text[i])))
                {
                    i++;
                }
                sb.Append(asciiFont).Append(' ');
                AppendNum(sb, fontSizePt);
                sb.Append(" Tf (");
                AppendEscapedPdfLiteral(sb, text.AsSpan(start, i - start));
                sb.Append(") Tj\n");
            }
            else if (text[i] >= 0x80 || embedAscii)
            {
                int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                    ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
                bool useEmbedded = fm is not null && fm.CanEncodeChar(cp);
                int start = i;
                while (i < text.Length)
                {
                    int curCp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                        ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
                    if (curCp < 0x20 || curCp == 0x7F) break;
                    bool curAsciiFallback = curCp <= 0x7E && !(t_requireEmbeddedFonts && fm is not null && fm.CanEncodeChar(curCp));
                    if (curAsciiFallback) break;
                    bool canEmb = fm is not null && fm.CanEncodeChar(curCp);
                    if (canEmb != useEmbedded) break;
                    i += curCp > 0xFFFF ? 2 : 1;
                }
                string segment = text[start..i];
                if (useEmbedded && fm is not null)
                {
                    sb.Append("/F5 ");
                    AppendNum(sb, fontSizePt);
                    sb.Append(" Tf <").Append(fm.EncodeToSubsetGidHex(segment)).Append("> Tj\n");
                }
                else
                {
                    sb.Append("/F4 ");
                    AppendNum(sb, fontSizePt);
                    sb.Append(" Tf <").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(segment))).Append("> Tj\n");
                }
            }
            else i++;
        }
    }

    internal static string EscapePdfLiteral(string s)
    {
        if (s.AsSpan().IndexOfAny('\\', '(', ')') < 0)
            return s;
        var sb = new StringBuilder(s.Length + 4);
        foreach (char c in s) { if (c is '\\' or '(' or ')') sb.Append('\\'); sb.Append(c); }
        return sb.ToString();
    }

    internal static void AppendEscapedPdfLiteral(StringBuilder sb, ReadOnlySpan<char> s)
    {
        if (s.IndexOfAny('\\', '(', ')') < 0)
        {
            sb.Append(s);
            return;
        }
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '\\' or '(' or ')') sb.Append('\\');
            sb.Append(c);
        }
    }

    internal static string FormatNum(double v) => (Math.Abs(v) < 0.0005 ? 0.0 : v).ToString("0.###", CultureInfo.InvariantCulture);

    internal static void AppendNum(StringBuilder sb, double v)
    {
        double norm = Math.Abs(v) < 0.0005 ? 0.0 : v;
        Span<char> buf = stackalloc char[32];
        if (norm.TryFormat(buf, out int written, "0.###", CultureInfo.InvariantCulture))
            sb.Append(buf[..written]);
        else
            sb.Append(norm.ToString("0.###", CultureInfo.InvariantCulture));
    }

    internal static string FormatColorOp(string hex, bool stroke)
    {
        if (TryParseHexRgbFast(hex, out int r, out int g, out int b))
        {
            if (r == 255 && g == 255 && b == 255) return stroke ? "1 1 1 RG" : "1 1 1 rg";
            if (r == 0 && g == 0 && b == 0) return stroke ? "0 0 0 RG" : "0 0 0 rg";
            var sb = new StringBuilder(24);
            AppendNum(sb, r / 255.0);
            sb.Append(' ');
            AppendNum(sb, g / 255.0);
            sb.Append(' ');
            AppendNum(sb, b / 255.0);
            sb.Append(stroke ? " RG" : " rg");
            return sb.ToString();
        }

        string n = DocumentColor.NormalizeHex(hex);
        _ = TryParseHexRgbFast(n, out r, out g, out b);
        return $"{FormatNum(r / 255.0)} {FormatNum(g / 255.0)} {FormatNum(b / 255.0)} {(stroke ? "RG" : "rg")}";
    }

    internal static void AppendColorOp(StringBuilder sb, string hex, bool stroke)
    {
        if (!TryParseHexRgbFast(hex, out int r, out int g, out int b))
        {
            string n = DocumentColor.NormalizeHex(hex);
            _ = TryParseHexRgbFast(n, out r, out g, out b);
        }

        if (r == 255 && g == 255 && b == 255)
        {
            sb.Append(stroke ? "1 1 1 RG" : "1 1 1 rg");
            return;
        }
        if (r == 0 && g == 0 && b == 0)
        {
            sb.Append(stroke ? "0 0 0 RG" : "0 0 0 rg");
            return;
        }

        AppendNum(sb, r / 255.0);
        sb.Append(' ');
        AppendNum(sb, g / 255.0);
        sb.Append(' ');
        AppendNum(sb, b / 255.0);
        sb.Append(stroke ? " RG" : " rg");
    }

    private static bool TryParseHexRgbFast(string? hex, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (string.IsNullOrEmpty(hex)) return false;
        int off = hex[0] == '#' ? 1 : 0;
        if (hex.Length - off != 6) return false;
        int h0 = HexVal(hex[off]), h1 = HexVal(hex[off + 1]);
        int h2 = HexVal(hex[off + 2]), h3 = HexVal(hex[off + 3]);
        int h4 = HexVal(hex[off + 4]), h5 = HexVal(hex[off + 5]);
        if ((h0 | h1 | h2 | h3 | h4 | h5) < 0) return false;
        r = (h0 << 4) | h1;
        g = (h2 << 4) | h3;
        b = (h4 << 4) | h5;
        return true;
    }

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => -1
    };

    internal static void DrawRectTopDown(StringBuilder sb, double pageH, double x, double yTop, double w, double h, string? fillHex, string? strokeHex, double strokeW, double radius)
    {
        if (fillHex is null && strokeHex is null) return;
        double y = pageH - yTop - h;
        sb.Append("q ");
        if (fillHex is not null) { AppendColorOp(sb, fillHex, false); sb.Append(' '); }
        if (strokeHex is not null) { AppendNum(sb, Math.Max(0.25, strokeW)); sb.Append(" w "); AppendColorOp(sb, strokeHex, true); sb.Append(' '); }
        if (radius <= 0.5)
        {
            AppendNum(sb, x); sb.Append(' ');
            AppendNum(sb, y); sb.Append(' ');
            AppendNum(sb, w); sb.Append(' ');
            AppendNum(sb, h); sb.Append(" re ");
        }
        else
        {
            double r = Math.Min(radius, Math.Min(w, h) * 0.45), k = r * 0.5523;
            sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(x + r)} {FormatNum(y)} m {FormatNum(x + w - r)} {FormatNum(y)} l ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x + w - r + k)} {FormatNum(y)} {FormatNum(x + w)} {FormatNum(y + r - k)} {FormatNum(x + w)} {FormatNum(y + r)} c ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x + w)} {FormatNum(y + h - r)} l ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x + w)} {FormatNum(y + h - r + k)} {FormatNum(x + w - r + k)} {FormatNum(y + h)} {FormatNum(x + w - r)} {FormatNum(y + h)} c ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x + r)} {FormatNum(y + h)} l ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x + r - k)} {FormatNum(y + h)} {FormatNum(x)} {FormatNum(y + h - r + k)} {FormatNum(x)} {FormatNum(y + h - r)} c ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x)} {FormatNum(y + r)} l ")
              .Append(CultureInfo.InvariantCulture, $"{FormatNum(x)} {FormatNum(y + r - k)} {FormatNum(x + r - k)} {FormatNum(y)} {FormatNum(x + r)} {FormatNum(y)} c ");
        }
        sb.Append(fillHex is not null && strokeHex is not null ? "B" : (fillHex is not null ? "f" : "S")).Append(" Q\n");
    }

    internal static void DrawLineTopDown(StringBuilder sb, double pageH, double x1, double y1Top, double x2, double y2Top, string hex, double widthPt)
    {
        sb.Append("q ");
        AppendNum(sb, widthPt);
        sb.Append(" w ");
        AppendColorOp(sb, hex, true);
        sb.Append(' ');
        AppendNum(sb, x1);
        sb.Append(' ');
        AppendNum(sb, pageH - y1Top);
        sb.Append(" m ");
        AppendNum(sb, x2);
        sb.Append(' ');
        AppendNum(sb, pageH - y2Top);
        sb.Append(" l S Q\n");
    }

    internal static void DrawLineWithArrowTopDown(StringBuilder sb, double pageH, double x1, double y1Top, double x2, double y2Top, string hex, double widthPt, bool endArrow)
    {
        double dx = x2 - x1;
        double dy = y2Top - y1Top;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.5) return;

        if (!endArrow)
        {
            DrawLineTopDown(sb, pageH, x1, y1Top, x2, y2Top, hex, widthPt);
            return;
        }

        double ux = dx / len;
        double uy = dy / len;
        double arrowLen = Math.Clamp(widthPt * 4.2, 5.5, Math.Min(11.0, len * 0.55));
        double arrowHalfW = arrowLen * 0.52;

        double lineEndX = x2 - ux * (arrowLen * 0.75);
        double lineEndY = y2Top - uy * (arrowLen * 0.75);
        DrawLineTopDown(sb, pageH, x1, y1Top, lineEndX, lineEndY, hex, widthPt);

        double baseX = x2 - ux * arrowLen;
        double baseY = y2Top - uy * arrowLen;
        double px = -uy * arrowHalfW;
        double py = ux * arrowHalfW;

        double tipPdfY = pageH - y2Top;
        double leftPdfY = pageH - (baseY + py);
        double rightPdfY = pageH - (baseY - py);

        sb.Append(CultureInfo.InvariantCulture,
            $"q {FormatColorOp(hex, false)} {FormatNum(x2)} {FormatNum(tipPdfY)} m {FormatNum(baseX + px)} {FormatNum(leftPdfY)} l {FormatNum(baseX - px)} {FormatNum(rightPdfY)} l h f Q\n");
    }

    private readonly record struct PositionedRichSegment(
        string Text,
        double WidthPt,
        double FontPt,
        PdfFontFamily Font,
        string ColorHex);

    private readonly record struct PositionedRichLayoutLine(
        List<PositionedRichSegment> Segments,
        double TotalWidthPt,
        double MaxFontPt,
        TextAlignment Align,
        double LineH,
        double IndentPt,
        string? BulletChar,
        string? BulletColorHex,
        string LeadColorHex,
        double ExtraAfterPt);

    internal static void RenderPositionedRichText(StringBuilder sb, double pageH, PdfPositionedRichTextItem item)
    {
        double padL = item.PadLeftPt;
        double padR = item.PadRightPt;
        double padT = item.PadTopPt;
        double padB = item.PadBottomPt;
        double innerW = Math.Max(12.0, item.WidthPt - padL - padR);

        // First pass: wrap runs into inline styled segments per visual line to compute exact vertical height
        var layoutLines = new List<PositionedRichLayoutLine>();
        double totalH = 0.0;

        for (int pi = 0; pi < item.Paragraphs.Count; pi++)
        {
            PdfRichParagraph para = item.Paragraphs[pi];
            if (para.Runs.Count == 0) continue;

            PdfRichRun leadRun = para.Runs[0];
            double defaultFs = Math.Max(4.0, leadRun.FontSizePt * item.FontScale);
            double indent = !string.IsNullOrEmpty(para.BulletChar) ? Math.Max(11.0, para.HangingIndentPt) : 0.0;
            double wrapW = Math.Max(12.0, innerW - indent);
            double lineSpacing = Math.Clamp(para.LineSpacingMultiple, 1.0, 2.2);

            List<(List<PositionedRichSegment> Segments, double TotalWidthPt, double MaxFontPt)> wrappedLines =
                WrapPositionedRichRuns(para.Runs, wrapW, item.FontScale, defaultFs);

            for (int li = 0; li < wrappedLines.Count; li++)
            {
                (List<PositionedRichSegment> segs, double lineW, double maxFs) = wrappedLines[li];
                double effFs = Math.Max(4.0, maxFs);
                double lineH = effFs * lineSpacing;
                double after = (li == wrappedLines.Count - 1 && pi < item.Paragraphs.Count - 1) ? para.SpaceAfterPt : 0.0;
                layoutLines.Add(new PositionedRichLayoutLine(
                    segs, lineW, effFs, para.Alignment, lineH, indent,
                    li == 0 ? para.BulletChar : null, para.BulletColorHex, leadRun.ColorHex, after));
                totalH += lineH + after;
            }
        }

        double startY = item.VerticalAlignment switch
        {
            VerticalAlignment.Middle => item.YPt + Math.Max(padT, (item.HeightPt - totalH) * 0.5),
            VerticalAlignment.Bottom => item.YPt + Math.Max(padT, item.HeightPt - totalH - padB),
            _ => item.YPt + padT
        };

        double curY = startY;
        double clipBottom = item.YPt + item.HeightPt + 4.0;
        foreach (PositionedRichLayoutLine line in layoutLines)
        {
            double baselineY = curY + line.MaxFontPt * 0.85;
            if (baselineY > clipBottom) break;

            if (!string.IsNullOrEmpty(line.BulletChar))
            {
                string bCol = line.BulletColorHex ?? line.LeadColorHex;
                if (line.BulletChar is "•" or "●" or "▪")
                {
                    DrawCircleTopDown(sb, pageH, item.XPt + padL + 4.0, curY + line.MaxFontPt * 0.52, Math.Clamp(line.MaxFontPt * 0.16, 1.8, 3.2), bCol, null);
                }
                else
                {
                    DrawAlignedLineTopDown(sb, pageH, line.BulletChar!, item.XPt + padL, line.IndentPt, baselineY, line.MaxFontPt, PdfFontFamily.Bold, bCol, TextAlignment.Left);
                }
            }

            if (line.Segments.Count > 0)
            {
                double boxX = item.XPt + padL + line.IndentPt;
                double boxW = Math.Max(12.0, innerW - line.IndentPt);
                double penX = line.Align switch
                {
                    TextAlignment.Center => boxX + Math.Max(0.0, (boxW - line.TotalWidthPt) * 0.5),
                    TextAlignment.Right => boxX + Math.Max(0.0, boxW - line.TotalWidthPt),
                    _ => boxX
                };

                for (int si = 0; si < line.Segments.Count; si++)
                {
                    PositionedRichSegment seg = line.Segments[si];
                    if (!string.IsNullOrEmpty(seg.Text))
                    {
                        DrawStyledRunTopDown(sb, pageH, seg.Text, penX, baselineY, seg.FontPt, seg.Font, seg.ColorHex, isItalic: false, isUnderline: false, isStrikethrough: false);
                        penX += seg.WidthPt;
                    }
                }
            }

            curY += line.LineH + line.ExtraAfterPt;
        }
    }

    private static List<(List<PositionedRichSegment> Segments, double TotalWidthPt, double MaxFontPt)> WrapPositionedRichRuns(
        IReadOnlyList<PdfRichRun> runs,
        double maxWidthPt,
        double fontScale,
        double defaultFontPt)
    {
        var lines = new List<(List<PositionedRichSegment>, double, double)>();
        var curSegments = new List<PositionedRichSegment>();
        double curW = 0.0;
        double curMaxFs = 0.0;
        double limit = Math.Max(defaultFontPt, maxWidthPt);

        void FlushLine()
        {
            if (curSegments.Count > 0)
            {
                PositionedRichSegment last = curSegments[^1];
                string trimmed = last.Text.TrimEnd(' ');
                if (trimmed.Length != last.Text.Length)
                {
                    if (trimmed.Length == 0)
                    {
                        curW = Math.Max(0.0, curW - last.WidthPt);
                        curSegments.RemoveAt(curSegments.Count - 1);
                    }
                    else
                    {
                        double newW = MeasureTextWidthPt(trimmed, last.FontPt, last.Font);
                        curW = Math.Max(0.0, curW - (last.WidthPt - newW));
                        curSegments[^1] = last with { Text = trimmed, WidthPt = newW };
                    }
                }
            }

            lines.Add((curSegments, curW, curMaxFs > 0.0 ? curMaxFs : defaultFontPt));
            curSegments = [];
            curW = 0.0;
            curMaxFs = 0.0;
        }

        var tokenBuf = new StringBuilder();
        for (int ri = 0; ri < runs.Count; ri++)
        {
            PdfRichRun run = runs[ri];
            if (string.IsNullOrEmpty(run.Text)) continue;
            double fs = Math.Max(4.0, run.FontSizePt * fontScale);
            PdfFontFamily font = run.Bold ? PdfFontFamily.Bold : PdfFontFamily.Sans;
            string text = run.Text.Replace("\t", "    ", StringComparison.Ordinal);

            int idx = 0;
            while (idx < text.Length)
            {
                if (text[idx] == '\r')
                {
                    if (idx + 1 < text.Length && text[idx + 1] == '\n') idx++;
                    FlushLine();
                    idx++;
                    continue;
                }
                if (text[idx] == '\n')
                {
                    FlushLine();
                    idx++;
                    continue;
                }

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
                    while (idx < text.Length &&
                           text[idx] is not (' ' or '\n' or '\r') &&
                           text[idx] < 0x2E80 &&
                           !char.IsHighSurrogate(text[idx]))
                    {
                        tokenBuf.Append(text[idx++]);
                    }
                }

                string piece = tokenBuf.ToString();
                double pieceW = MeasureTextWidthPt(piece, fs, font);

                if (curW > 0.0 && curW + pieceW > limit && piece.Trim().Length > 0)
                {
                    FlushLine();
                }

                if (pieceW > limit && piece.Length > 1 && !(piece.Length == 2 && char.IsSurrogatePair(piece, 0)))
                {
                    var chunk = new StringBuilder();
                    double chunkW = 0.0;
                    for (int ci = 0; ci < piece.Length; ci++)
                    {
                        bool isPair = char.IsHighSurrogate(piece[ci]) && ci + 1 < piece.Length && char.IsLowSurrogate(piece[ci + 1]);
                        double cw = isPair
                            ? MeasureCodePointWidth(char.ConvertToUtf32(piece[ci], piece[ci + 1]), fs, font)
                            : MeasureCharWidth(piece[ci], fs, font);
                        if (chunk.Length > 0 && curW + chunkW + cw > limit)
                        {
                            AppendOrCoalescePositionedSegment(curSegments, chunk.ToString(), chunkW, fs, font, run.ColorHex);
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
                        AppendOrCoalescePositionedSegment(curSegments, chunk.ToString(), chunkW, fs, font, run.ColorHex);
                        curW += chunkW;
                        if (fs > curMaxFs) curMaxFs = fs;
                    }
                    continue;
                }

                if (curW == 0.0 && piece.Trim().Length == 0)
                    continue;

                AppendOrCoalescePositionedSegment(curSegments, piece, pieceW, fs, font, run.ColorHex);
                curW += pieceW;
                if (fs > curMaxFs) curMaxFs = fs;
            }
        }

        if (curSegments.Count > 0 || lines.Count == 0)
            FlushLine();

        return lines;
    }

    private static void AppendOrCoalescePositionedSegment(
        List<PositionedRichSegment> segments,
        string text,
        double widthPt,
        double fontPt,
        PdfFontFamily font,
        string colorHex)
    {
        if (segments.Count > 0)
        {
            PositionedRichSegment prev = segments[^1];
            if (prev.Font == font &&
                Math.Abs(prev.FontPt - fontPt) < 0.05 &&
                string.Equals(prev.ColorHex, colorHex, StringComparison.OrdinalIgnoreCase))
            {
                segments[^1] = prev with { Text = prev.Text + text, WidthPt = prev.WidthPt + widthPt };
                return;
            }
        }

        segments.Add(new PositionedRichSegment(text, widthPt, fontPt, font, colorHex));
    }

    internal static void DrawCircleTopDown(StringBuilder sb, double pageH, double cx, double cyTop, double r, string? fillHex, string? strokeHex)
    {
        double cy = pageH - cyTop, k = r * 0.5523;
        sb.Append("q ");
        if (fillHex is not null) sb.Append(FormatColorOp(fillHex, false)).Append(' ');
        if (strokeHex is not null) sb.Append("0.8 w ").Append(FormatColorOp(strokeHex, true)).Append(' ');
        sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(cx + r)} {FormatNum(cy)} m {FormatNum(cx + r)} {FormatNum(cy + k)} {FormatNum(cx + k)} {FormatNum(cy + r)} {FormatNum(cx)} {FormatNum(cy + r)} c ")
          .Append(CultureInfo.InvariantCulture, $"{FormatNum(cx - k)} {FormatNum(cy + r)} {FormatNum(cx - r)} {FormatNum(cy + k)} {FormatNum(cx - r)} {FormatNum(cy)} c ")
          .Append(CultureInfo.InvariantCulture, $"{FormatNum(cx - r)} {FormatNum(cy - k)} {FormatNum(cx - k)} {FormatNum(cy - r)} {FormatNum(cx)} {FormatNum(cy - r)} c ")
          .Append(CultureInfo.InvariantCulture, $"{FormatNum(cx + k)} {FormatNum(cy - r)} {FormatNum(cx + r)} {FormatNum(cy - k)} {FormatNum(cx + r)} {FormatNum(cy)} c ")
          .Append(fillHex is not null && strokeHex is not null ? "B" : (fillHex is not null ? "f" : "S")).Append(" Q\n");
    }

    internal static void AppendPieWedge(StringBuilder sb, double cx, double cy, double r, double aStart, double aEnd, string fillHex)
    {
        sb.Append(CultureInfo.InvariantCulture, $"q {FormatColorOp(fillHex, false)}\n{FormatNum(cx)} {FormatNum(cy)} m\n{FormatNum(cx + r * Math.Cos(aStart))} {FormatNum(cy + r * Math.Sin(aStart))} l\n");
        int segs = Math.Max(1, (int)Math.Ceiling(Math.Abs(aEnd - aStart) / (Math.PI * 0.5)));
        double step = (aEnd - aStart) / segs;
        for (int s = 0; s < segs; s++)
        {
            double a0 = aStart + s * step, a1 = a0 + step, k = (4.0 / 3.0) * Math.Tan(step / 4.0);
            sb.Append(CultureInfo.InvariantCulture, $"{FormatNum(cx + r * (Math.Cos(a0) - k * Math.Sin(a0)))} {FormatNum(cy + r * (Math.Sin(a0) + k * Math.Cos(a0)))} {FormatNum(cx + r * (Math.Cos(a1) + k * Math.Sin(a1)))} {FormatNum(cy + r * (Math.Sin(a1) - k * Math.Cos(a1)))} {FormatNum(cx + r * Math.Cos(a1))} {FormatNum(cy + r * Math.Sin(a1))} c\n");
        }
        sb.Append("h f Q\n");
    }

    internal static List<string> WrapText(string text, double maxWidthPt, double fontSizePt, PdfFontFamily font)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        double limit = Math.Max(fontSizePt, maxWidthPt);
        foreach (string para in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\t", "    ", StringComparison.Ordinal).Split('\n'))
        {
            if (para.Length == 0) { result.Add(string.Empty); continue; }
            int lineStart = 0, lastBreak = -1;
            double w = 0.0;
            for (int i = 0; i < para.Length; i++)
            {
                char ch = para[i];
                bool isPair = char.IsHighSurrogate(ch) && i + 1 < para.Length && char.IsLowSurrogate(para[i + 1]);
                double cw = isPair
                    ? MeasureCodePointWidth(char.ConvertToUtf32(ch, para[i + 1]), fontSizePt, font)
                    : MeasureCharWidth(ch, fontSizePt, font);
                if (ch is ' ' or '-' || isPair || (ch >= 0x80 && !IsCjkNoLineStartChar(ch))) lastBreak = i;
                if (w + cw > limit && i > lineStart)
                {
                    int splitAt = (lastBreak > lineStart && (ch < 0x80 || para[lastBreak] == ' '))
                        ? lastBreak + (para[lastBreak] >= 0x80 ? 0 : 1)
                        : i;
                    if (splitAt <= lineStart) splitAt = i;
                    splitAt = AdjustKinsokuSplit(para, lineStart, splitAt, i, w, cw, limit, fontSizePt);
                    if (splitAt > lineStart && splitAt < para.Length && char.IsLowSurrogate(para[splitAt]) && char.IsHighSurrogate(para[splitAt - 1]))
                        splitAt = splitAt - 1 > lineStart ? splitAt - 1 : Math.Min(para.Length, splitAt + 1);
                    result.Add(para[lineStart..splitAt].TrimEnd());
                    lineStart = splitAt;
                    while (lineStart < para.Length && para[lineStart] == ' ') lineStart++;
                    i = lineStart - 1; lastBreak = -1; w = 0.0; continue;
                }
                w += cw;
                if (isPair) i++;
            }
            if (lineStart < para.Length) result.Add(para[lineStart..].TrimEnd());
        }
        return result;
    }

    private static int AdjustKinsokuSplit(
        string para, int lineStart, int splitAt, int overflowIndex,
        double widthBeforeOverflow, double overflowCharW, double limit, double fontSizePt)
    {
        // Guard 1: Prevent no-line-start punctuation (、，。；：！？）》】」』 etc.) from starting the next line
        if (splitAt < para.Length && IsCjkNoLineStartChar(para[splitAt]))
        {
            // Allow single hanging punctuation at line end (matches PowerPoint hangingPunct="1")
            if (splitAt == overflowIndex &&
                widthBeforeOverflow + overflowCharW <= limit + fontSizePt * 1.05 &&
                (splitAt + 1 >= para.Length || !IsCjkNoLineStartChar(para[splitAt + 1])))
            {
                return splitAt + 1;
            }

            int back = splitAt - 1;
            while (back > lineStart && IsCjkNoLineStartChar(para[back]))
            {
                back--;
            }

            while (back > lineStart && para[back] < 0x80 && para[back] is not (' ' or '-'))
            {
                back--;
            }

            if (back > lineStart)
            {
                splitAt = back;
            }
        }

        // Guard 2: Prevent opening brackets (（「【《 etc.) from dangling alone at line end
        while (splitAt - 1 > lineStart && IsCjkNoLineEndChar(para[splitAt - 1]))
        {
            splitAt--;
        }

        return Math.Max(lineStart + 1, splitAt);
    }

    private static bool IsCjkNoLineStartChar(char c) => c is
        '、' or '，' or '。' or '；' or '：' or '！' or '？' or
        '）' or '》' or '】' or '」' or '』' or '〉' or '〕' or '｝' or
        '．' or '％' or '…' or '—' or '～' or
        ',' or '.' or ';' or ':' or '!' or '?' or ')' or ']' or '}';

    private static bool IsCjkNoLineEndChar(char c) => c is
        '（' or '《' or '【' or '「' or '『' or '〈' or '〔' or '｛' or
        '(' or '[' or '{';

    internal static double MeasureTextWidthPt(string text, double fontSizePt, PdfFontFamily font)
    {
        double w = 0.0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                w += MeasureCodePointWidth(char.ConvertToUtf32(text[i], text[i + 1]), fontSizePt, font);
                i++;
                continue;
            }
            w += MeasureCharWidth(text[i], fontSizePt, font);
        }
        return w;
    }

    private static double MeasureCodePointWidth(int codePoint, double fontSizePt, PdfFontFamily font)
    {
        if (codePoint <= 0xFFFF) return MeasureCharWidth((char)codePoint, fontSizePt, font);
        return t_activeFontManager is { HasEmbeddedFont: true } fm && fm.CanEncodeChar(codePoint)
            ? fm.MeasureCharWidthPt(codePoint, fontSizePt)
            : fontSizePt;
    }

    internal static double MeasureCharWidth(char c, double fontSizePt, PdfFontFamily font)
    {
        if (c < 0x20 || c == 0x7F) return 0.0;
        if (c >= 0x80)
            return t_activeFontManager is { HasEmbeddedFont: true } fm && fm.CanEncodeChar(c) ? fm.MeasureCharWidthPt(c, fontSizePt) : fontSizePt;
        if (font == PdfFontFamily.Mono) return fontSizePt * 0.60;
        double f = c switch { 'i' or 'l' or 'I' or '!' or '.' or ',' or ':' or ';' or '\'' or '|' or 'j' => 0.28, 'f' or 't' or 'r' or '(' or ')' or '[' or ']' or '-' or '/' or ' ' => 0.34, 'm' or 'w' or 'M' or 'W' or '@' or '%' => 0.78, >= 'A' and <= 'Z' => 0.66, _ => 0.52 };
        return fontSizePt * (font == PdfFontFamily.Bold ? f * 1.06 : f);
    }

    internal static void DrawAlignedLineTopDown(StringBuilder sb, double pageH, string line, double xPt, double boxW, double baselineTopDownY, double fontSizePt, PdfFontFamily font, string colorHex, TextAlignment align)
    {
        if (string.IsNullOrEmpty(line)) return;
        double textW = MeasureTextWidthPt(line, fontSizePt, font);
        double x = align switch { TextAlignment.Center => xPt + Math.Max(0.0, (boxW - textW) * 0.5), TextAlignment.Right => xPt + Math.Max(0.0, boxW - textW), _ => xPt };
        sb.Append(CultureInfo.InvariantCulture, $"q {FormatColorOp(colorHex, false)}\nBT 1 0 0 1 {FormatNum(x)} {FormatNum(pageH - baselineTopDownY)} Tm\n");
        AppendSegmentedTextOperators(sb, line, fontSizePt, font);
        sb.Append("ET Q\n");
    }

    internal static void DrawStyledRunTopDown(
        StringBuilder sb,
        double pageH,
        string text,
        double xPt,
        double baselineTopDownY,
        double fontSizePt,
        PdfFontFamily font,
        string colorHex,
        bool isItalic,
        bool isUnderline,
        bool isStrikethrough)
    {
        if (string.IsNullOrEmpty(text)) return;
        string shear = isItalic ? "0.21256" : "0";
        sb.Append(CultureInfo.InvariantCulture,
            $"q {FormatColorOp(colorHex, false)}\nBT 1 0 {shear} 1 {FormatNum(xPt)} {FormatNum(pageH - baselineTopDownY)} Tm\n");
        AppendSegmentedTextOperators(sb, text, fontSizePt, font);
        sb.Append("ET Q\n");

        if (isUnderline || isStrikethrough)
        {
            double widthPt = MeasureTextWidthPt(text, fontSizePt, font);
            double thickness = Math.Max(0.45, fontSizePt * 0.06);
            if (isUnderline)
                DrawLineTopDown(sb, pageH, xPt, baselineTopDownY + fontSizePt * 0.14, xPt + widthPt, baselineTopDownY + fontSizePt * 0.14, colorHex, thickness);
            if (isStrikethrough)
                DrawLineTopDown(sb, pageH, xPt, baselineTopDownY - fontSizePt * 0.30, xPt + widthPt, baselineTopDownY - fontSizePt * 0.30, colorHex, thickness);
        }
    }

    internal static string InterpolateHex(string startHex, string endHex, double t)
    {
        int r = (int)Math.Round(Convert.ToInt32(startHex[..2], 16) + (Convert.ToInt32(endHex[..2], 16) - Convert.ToInt32(startHex[..2], 16)) * t);
        int g = (int)Math.Round(Convert.ToInt32(startHex.Substring(2, 2), 16) + (Convert.ToInt32(endHex.Substring(2, 2), 16) - Convert.ToInt32(startHex.Substring(2, 2), 16)) * t);
        int b = (int)Math.Round(Convert.ToInt32(startHex.Substring(4, 2), 16) + (Convert.ToInt32(endHex.Substring(4, 2), 16) - Convert.ToInt32(startHex.Substring(4, 2), 16)) * t);
        return string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
    }

    internal static void RenderRadialChart(StringBuilder sb, double pageH, Charts.ChartBuilder chart, double x, double y, double w, double h)
    {
        if (chart.SeriesItems.Count == 0 || chart.SeriesItems[0].Values.Count == 0) return;
        IReadOnlyList<double> vals = chart.SeriesItems[0].Values;
        double sum = 0.0;
        foreach (double v in vals)
            if (double.IsFinite(v) && v > 0.0) sum += v;
        if (sum <= 0.0) return;
        double r = Math.Min(w * 0.35, h * 0.45), cx = x + w * 0.35, cy = pageH - (y + h * 0.5), angle = Math.PI * 0.5;
        for (int i = 0; i < vals.Count; i++)
        {
            double safeVal = double.IsFinite(vals[i]) && vals[i] > 0.0 ? vals[i] : 0.0;
            double slice = (safeVal / sum) * (Math.PI * 2.0);
            if (slice <= 0.0001) continue;
            string col = chart.PaletteColors[i % chart.PaletteColors.Count];
            AppendPieWedge(sb, cx, cy, r, angle, angle - slice, col);
            angle -= slice;
            double ly = y + 12.0 + i * 14.0;
            if (ly < y + h - 8.0)
            {
                double lx = x + w * 0.62;
                DrawRectTopDown(sb, pageH, lx, ly - 6.0, 8.0, 8.0, col, null, 0, 0);
                string cat = i < chart.CategoryItems.Count ? chart.CategoryItems[i] : string.Create(CultureInfo.InvariantCulture, $"Slice {i + 1}");
                DrawAlignedLineTopDown(sb, pageH, $"{cat} ({((safeVal / sum) * 100.0).ToString("0.#", CultureInfo.InvariantCulture)}%)", lx + 12.0, w * 0.36, ly + 1.0, 8.0, PdfFontFamily.Sans, DocumentFluentPalette.TextPrimary, TextAlignment.Left);
            }
        }
        if (chart.ChartKind == Charts.ChartType.Doughnut)
            DrawCircleTopDown(sb, pageH, cx, pageH - cy, r * (chart.HoleSizePercentValue / 100.0), DocumentFluentPalette.SurfaceCard, null);
    }

    internal static byte[] AsciiBytes(string s) => Encoding.ASCII.GetBytes(s);

    internal static void WriteAscii(Stream stream, string s)
    {
        if (s.Length == 0) return;
        if (s.Length <= 256)
        {
            Span<byte> buf = stackalloc byte[256];
            int count = Encoding.ASCII.GetBytes(s.AsSpan(), buf);
            stream.Write(buf[..count]);
            return;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(s.Length);
        try
        {
            int count = Encoding.ASCII.GetBytes(s.AsSpan(), rented);
            stream.Write(rented, 0, count);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
