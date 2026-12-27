using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Multi-span rich text measurer, line-wrapper, and PDF content-stream renderer supporting
/// mixed font families, bold/italic/monospace, superscript/subscript, overline, wavy/double/dashed/dotted
/// decorations, letter/word spacing, full justification, ClampLines truncation, soft hyphens, and section links.
/// </summary>
internal static class PdfLayoutRichTextRenderer
{
    internal readonly record struct ResolvedSpanStyle(
        string? FontFamily,
        double FontSizePt,
        bool Bold,
        bool Italic,
        bool Monospace,
        bool Underline,
        bool Strikethrough,
        bool Overline,
        bool Superscript,
        bool Subscript,
        PdfTextDecorationStyle DecorationStyle,
        string? DecorationColorHex,
        double? DecorationThicknessPt,
        double LetterSpacingPt,
        double WordSpacingPt,
        string ColorHex,
        string? BackgroundHex,
        string? HyperlinkUri,
        int? InternalLinkPage1Based,
        string? SectionLinkName,
        bool EnableKerning = true,
        bool EnableLigatures = false,
        IReadOnlyList<string>? FallbackFamilies = null,
        PdfTextDirection Direction = PdfTextDirection.Auto,
        PdfLayoutNode? InlineElement = null,
        double InlineWidthPt = 0.0,
        double InlineHeightPt = 0.0,
        PdfOpenTypeFeatures OpenTypeFeatures = PdfOpenTypeFeatures.None);

    internal readonly record struct RichLineSegment(string Text, double WidthPt, int SpaceCount, ResolvedSpanStyle Style);

    internal sealed class WrappedRichLine
    {
        public List<RichLineSegment> Segments { get; } = [];
        public double TotalWidthPt { get; set; }
        public double MaxFontSizePt { get; set; }
        public double LineHeightPt { get; set; }
        public bool EndedByHardBreak { get; set; }
    }

    public static List<WrappedRichLine> WrapRichText(
        PdfRichTextBuilder builder,
        double maxWidthPt,
        PdfFontFamilyRegistry registry,
        Func<string, string>? tokenReplacer = null,
        bool parentIsRtl = false,
        IReadOnlyList<Action<PdfTextSpanBuilder>>? defaultStyleActions = null,
        Func<PdfLayoutNode, double, (double WidthPt, double HeightPt)>? inlineElementMeasurer = null)
    {
        var lines = new List<WrappedRichLine>();
        if (builder.Spans.Count == 0) return lines;

        PdfTextSpanBuilder? cascadedDefault = BuildCascadedDefaultSpan(defaultStyleActions);
        double defaultSize = cascadedDefault?.FontSizePtValue ?? builder.DefaultFontSizePt;
        string defaultColor = cascadedDefault?.TextColorHex ?? builder.DefaultColorHex;
        string? defaultFamily = builder.DefaultFontFamilyName ?? cascadedDefault?.FontFamilyName;
        IReadOnlyList<string>? defaultFallbacks = builder.DefaultFallbackFamilies ?? cascadedDefault?.FallbackFontFamilies;
        bool defaultKerning = builder.DefaultEnableKerning && (cascadedDefault?.EnableKerningValue ?? true);
        bool defaultLigatures = builder.DefaultEnableLigatures || (cascadedDefault?.EnableLigaturesValue ?? false);

        double limit = Math.Max(12.0, maxWidthPt);
        WrappedRichLine curLine = NewLine(defaultSize, builder.LineHeightMultiplier);

        foreach (PdfTextSpanBuilder span in builder.Spans)
        {
            double baseSize = span.FontSizePtValue ?? defaultSize;
            double effectiveSize = (span.IsSuperscript || span.IsSubscript) ? Math.Max(5.5, baseSize * 0.65) : baseSize;
            IReadOnlyList<string>? fallbacks = span.FallbackFontFamilies ?? defaultFallbacks;
            bool enableKerning = span.EnableKerningValue ?? defaultKerning;
            bool enableLigatures = span.EnableLigaturesValue ?? defaultLigatures;
            bool bold = span.IsBold ?? cascadedDefault?.IsBold ?? false;
            bool italic = span.IsItalic ?? cascadedDefault?.IsItalic ?? false;
            string? fontFamily = span.FontFamilyName ?? defaultFamily;

            if (span.InlineElementNode is not null)
            {
                double maxInlineW = Math.Max(8.0, limit);
                double w = span.InlineElementWidthPt ?? 0.0;
                double h = span.InlineElementHeightPt ?? 0.0;
                if (w <= 0.0 || h <= 0.0)
                {
                    if (inlineElementMeasurer is not null)
                    {
                        (double mw, double mh) = inlineElementMeasurer(span.InlineElementNode, span.InlineElementWidthPt ?? Math.Min(120.0, maxInlineW));
                        if (w <= 0.0) w = mw;
                        if (h <= 0.0) h = mh;
                    }
                    if (w <= 0.0) w = Math.Max(16.0, baseSize * 2.0);
                    if (h <= 0.0) h = Math.Max(12.0, baseSize * builder.LineHeightMultiplier);
                }

                w = Math.Min(w, maxInlineW);
                var elemStyle = new ResolvedSpanStyle(
                    FontFamily: fontFamily, FontSizePt: effectiveSize,
                    Bold: bold, Italic: italic, Monospace: span.IsMonospace,
                    Underline: span.IsUnderline, Strikethrough: span.IsStrikethrough, Overline: span.IsOverline,
                    Superscript: span.IsSuperscript, Subscript: span.IsSubscript,
                    DecorationStyle: span.DecorationStyleValue, DecorationColorHex: span.DecorationColorHex,
                    DecorationThicknessPt: span.DecorationThicknessPt,
                    LetterSpacingPt: 0.0, WordSpacingPt: 0.0,
                    ColorHex: span.TextColorHex ?? defaultColor, BackgroundHex: span.BackgroundColorHex,
                    HyperlinkUri: span.HyperlinkUri, InternalLinkPage1Based: span.InternalLinkPage1Based,
                    SectionLinkName: span.SectionLinkName,
                    EnableKerning: enableKerning, EnableLigatures: enableLigatures, FallbackFamilies: fallbacks,
                    Direction: span.TextDirectionValue ?? builder.DirectionValue,
                    InlineElement: span.InlineElementNode, InlineWidthPt: w, InlineHeightPt: h);

                if (curLine.TotalWidthPt + w > limit && curLine.Segments.Count > 0)
                {
                    lines.Add(curLine);
                    curLine = NewLine(baseSize, builder.LineHeightMultiplier);
                }
                curLine.Segments.Add(new RichLineSegment(string.Empty, w, 0, elemStyle));
                curLine.TotalWidthPt += w;
                if (h + 2.0 > curLine.LineHeightPt)
                    curLine.LineHeightPt = h + 2.0;
                continue;
            }

            string raw = tokenReplacer is not null ? tokenReplacer(span.Content) : span.Content;
            var style = new ResolvedSpanStyle(
                FontFamily: fontFamily,
                FontSizePt: effectiveSize,
                Bold: bold,
                Italic: italic,
                Monospace: span.IsMonospace || (cascadedDefault?.IsMonospace ?? false),
                Underline: span.IsUnderline || (cascadedDefault?.IsUnderline ?? false),
                Strikethrough: span.IsStrikethrough,
                Overline: span.IsOverline,
                Superscript: span.IsSuperscript,
                Subscript: span.IsSubscript,
                DecorationStyle: span.DecorationStyleValue,
                DecorationColorHex: span.DecorationColorHex,
                DecorationThicknessPt: span.DecorationThicknessPt,
                LetterSpacingPt: span.LetterSpacingPtValue,
                WordSpacingPt: span.WordSpacingPtValue,
                ColorHex: span.TextColorHex ?? defaultColor,
                BackgroundHex: span.BackgroundColorHex,
                HyperlinkUri: span.HyperlinkUri,
                InternalLinkPage1Based: span.InternalLinkPage1Based,
                SectionLinkName: span.SectionLinkName,
                EnableKerning: enableKerning,
                EnableLigatures: enableLigatures,
                FallbackFamilies: fallbacks,
                Direction: span.TextDirectionValue ?? builder.DirectionValue,
                OpenTypeFeatures: span.OpenTypeFeaturesValue | (cascadedDefault?.OpenTypeFeaturesValue ?? PdfOpenTypeFeatures.None));

            string normalized = raw.AsSpan().IndexOfAny('\r', '\t') >= 0
                ? raw.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Replace('\r', '\n')
                     .Replace("\t", "    ", StringComparison.Ordinal)
                : raw;

            // Apply Arabic contextual shaping before token wrapping so shaped widths match rendered widths.
            if (MayContainRtlCodeUnits(normalized) && PdfBiDiAndShapingEngine.ContainsRtlCharacters(normalized))
                normalized = PdfBiDiAndShapingEngine.ShapeArabic(normalized);

            if (!normalized.Contains('\n', StringComparison.Ordinal))
            {
                if (normalized.Length > 0)
                    AppendTokensToWrappedLines(normalized, style, baseSize, builder.LineHeightMultiplier, limit, registry, lines, ref curLine);
            }
            else
            {
                string[] hardLines = normalized.Split('\n');
                for (int hi = 0; hi < hardLines.Length; hi++)
                {
                    if (hi > 0)
                    {
                        curLine.EndedByHardBreak = true;
                        lines.Add(curLine);
                        curLine = NewLine(baseSize, builder.LineHeightMultiplier);
                    }

                    string part = hardLines[hi];
                    if (part.Length == 0) continue;

                    AppendTokensToWrappedLines(part, style, baseSize, builder.LineHeightMultiplier, limit, registry, lines, ref curLine);
                }
            }
        }

        curLine.EndedByHardBreak = true;
        if (curLine.Segments.Count > 0 || lines.Count == 0)
            lines.Add(curLine);

        // Apply UAX #9 BiDi visual reordering per wrapped line when RTL is requested or detected.
        PdfTextDirection paraHint = builder.DirectionValue != PdfTextDirection.Auto
            ? builder.DirectionValue
            : (parentIsRtl ? PdfTextDirection.RightToLeft : PdfTextDirection.Auto);
        ApplyVisualBiDiPerLine(lines, paraHint);

        if (builder.ClampLinesMax is int maxLines && maxLines > 0 && lines.Count > maxLines)
        {
            lines.RemoveRange(maxLines, lines.Count - maxLines);
            WrappedRichLine last = lines[^1];
            last.EndedByHardBreak = true;
            if (!string.IsNullOrEmpty(builder.ClampLinesEllipsis) && last.Segments.Count > 0)
            {
                RichLineSegment tail = last.Segments[^1];
                double ew = MeasureSegmentWidth(builder.ClampLinesEllipsis, tail.Style, registry);
                last.Segments[^1] = tail with
                {
                    Text = tail.Text.TrimEnd() + builder.ClampLinesEllipsis,
                    WidthPt = tail.WidthPt + ew
                };
                last.TotalWidthPt += ew;
            }
        }

        return lines;
    }

    public static TextAlignment ResolveEffectiveAlignment(PdfRichTextBuilder builder, bool parentIsRtl)
    {
        bool rtl = builder.DirectionValue == PdfTextDirection.RightToLeft ||
                   (builder.DirectionValue == PdfTextDirection.Auto && parentIsRtl);
        if (builder.AlignStartFlag == true)
            return rtl ? TextAlignment.Right : TextAlignment.Left;
        if (builder.AlignEndFlag == true)
            return rtl ? TextAlignment.Left : TextAlignment.Right;
        if (rtl && builder.Alignment == TextAlignment.Left)
            return TextAlignment.Right;
        return builder.Alignment;
    }

    public static double MeasureTotalHeight(List<WrappedRichLine> lines, double spaceAfterPt)
    {
        double h = 0.0;
        for (int i = 0; i < lines.Count; i++) h += lines[i].LineHeightPt;
        return h + spaceAfterPt;
    }

    public static double DrawLines(
        StringBuilder stream,
        double pageHeightPt,
        int pageIndex,
        double boxX,
        double boxWidthPt,
        double startYTop,
        IReadOnlyList<WrappedRichLine> lines,
        int startIndex,
        int count,
        TextAlignment alignment,
        PdfFontFamilyRegistry registry,
        List<PdfLinkAnnotation> pageLinks,
        Func<string, int?>? sectionPageResolver = null,
        Action<PdfLayoutNode, double, double, double, double>? inlineElementRenderer = null)
    {
        double curY = startYTop;
        int end = Math.Min(lines.Count, startIndex + count);

        for (int li = startIndex; li < end; li++)
        {
            WrappedRichLine line = lines[li];
            bool isLastOverall = li == lines.Count - 1;
            int totalSpaces = CountSpaces(line);
            double extraPerSpace = (alignment == TextAlignment.Justify && !line.EndedByHardBreak && !isLastOverall && totalSpaces > 0)
                ? Math.Max(0.0, (boxWidthPt - line.TotalWidthPt) / totalSpaces)
                : 0.0;

            double lineStartX = alignment switch
            {
                TextAlignment.Center => boxX + Math.Max(0.0, (boxWidthPt - line.TotalWidthPt) * 0.5),
                TextAlignment.Right => boxX + Math.Max(0.0, boxWidthPt - line.TotalWidthPt),
                _ => boxX
            };

            double lineBaseYTop = curY + line.MaxFontSizePt * 0.85;
            double penX = lineStartX;

            for (int si = 0; si < line.Segments.Count; si++)
            {
                RichLineSegment seg = line.Segments[si];
                ResolvedSpanStyle st = seg.Style;
                if (st.InlineElement is not null)
                {
                    double elemY = curY + Math.Max(0.0, (line.LineHeightPt - st.InlineHeightPt) * 0.5);
                    inlineElementRenderer?.Invoke(st.InlineElement, penX, elemY, st.InlineWidthPt, st.InlineHeightPt);

                    int? elemTargetInternal = st.InternalLinkPage1Based;
                    if (!elemTargetInternal.HasValue && st.SectionLinkName is not null && sectionPageResolver is not null)
                        elemTargetInternal = sectionPageResolver(st.SectionLinkName);
                    if ((st.HyperlinkUri is not null || elemTargetInternal.HasValue) &&
                        st.InlineWidthPt > 0.5 && st.InlineHeightPt > 0.5)
                    {
                        PdfRect elemLinkRect = PdfRect.FromTopDown(penX, elemY, st.InlineWidthPt, st.InlineHeightPt, pageHeightPt);
                        pageLinks.Add(new PdfLinkAnnotation(pageIndex, elemLinkRect, st.HyperlinkUri, elemTargetInternal));
                    }

                    penX += st.InlineWidthPt;
                    continue;
                }

                if (seg.Text.Length == 0) continue;

                double baselineShift = st.Superscript ? -st.FontSizePt * 0.55 : (st.Subscript ? st.FontSizePt * 0.28 : 0.0);
                double baselineYTop = lineBaseYTop + baselineShift;
                double segTopY = baselineYTop - st.FontSizePt * 0.85;
                double segHeight = st.FontSizePt * 1.15;
                double segDrawWidth = seg.WidthPt + seg.SpaceCount * extraPerSpace;

                if (st.BackgroundHex is not null && segDrawWidth > 0.0)
                {
                    PdfWriterEngine.DrawRectTopDown(
                        stream, pageHeightPt, penX - 1.0, segTopY, segDrawWidth + 2.0, segHeight,
                        st.BackgroundHex, null, 0.0, 1.5);
                }

                double effTw = st.WordSpacingPt + extraPerSpace;
                stream.Append("q ");
                PdfWriterEngine.AppendColorOp(stream, st.ColorHex, false);
                stream.Append("\nBT ");
                if (Math.Abs(st.LetterSpacingPt) > 0.001)
                {
                    PdfWriterEngine.AppendNum(stream, st.LetterSpacingPt);
                    stream.Append(" Tc ");
                }
                if (Math.Abs(effTw) > 0.001)
                {
                    PdfWriterEngine.AppendNum(stream, effTw);
                    stream.Append(" Tw ");
                }
                stream.Append("1 0 0 1 ");
                PdfWriterEngine.AppendNum(stream, penX);
                stream.Append(' ');
                PdfWriterEngine.AppendNum(stream, pageHeightPt - baselineYTop);
                stream.Append(" Tm\n");
                registry.AppendStyledTextOperators(
                    stream, seg.Text, st.FontSizePt, st.FontFamily, st.Bold, st.Italic, st.Monospace,
                    st.EnableKerning, st.EnableLigatures, st.FallbackFamilies, st.OpenTypeFeatures);
                if (Math.Abs(st.LetterSpacingPt) > 0.001) stream.Append(" 0 Tc");
                if (Math.Abs(effTw) > 0.001) stream.Append(" 0 Tw");
                stream.Append("\nET Q\n");

                string decHex = st.DecorationColorHex ?? st.ColorHex;
                double decThickness = st.DecorationThicknessPt ?? Math.Max(0.45, st.FontSizePt * 0.06);

                if (st.Underline && segDrawWidth > 0.5)
                    DrawDecorationStroke(stream, pageHeightPt, penX, baselineYTop + Math.Max(1.0, st.FontSizePt * 0.14), segDrawWidth, decHex, decThickness, st.DecorationStyle);

                if (st.Strikethrough && segDrawWidth > 0.5)
                    DrawDecorationStroke(stream, pageHeightPt, penX, baselineYTop - st.FontSizePt * 0.30, segDrawWidth, decHex, decThickness, st.DecorationStyle);

                if (st.Overline && segDrawWidth > 0.5)
                    DrawDecorationStroke(stream, pageHeightPt, penX, baselineYTop - st.FontSizePt * 0.88, segDrawWidth, decHex, decThickness, st.DecorationStyle);

                int? targetInternal = st.InternalLinkPage1Based;
                if (!targetInternal.HasValue && st.SectionLinkName is not null && sectionPageResolver is not null)
                    targetInternal = sectionPageResolver(st.SectionLinkName);

                if ((st.HyperlinkUri is not null || targetInternal.HasValue) && segDrawWidth > 0.5)
                {
                    PdfRect linkRect = PdfRect.FromTopDown(penX, segTopY, segDrawWidth, segHeight, pageHeightPt);
                    pageLinks.Add(new PdfLinkAnnotation(pageIndex, linkRect, st.HyperlinkUri, targetInternal));
                }

                penX += segDrawWidth;
            }

            curY += line.LineHeightPt;
        }

        return curY;
    }

    private static void DrawDecorationStroke(
        StringBuilder stream,
        double pageH,
        double xStart,
        double yTop,
        double widthPt,
        string hex,
        double thicknessPt,
        PdfTextDecorationStyle style)
    {
        double xEnd = xStart + widthPt;
        switch (style)
        {
            case PdfTextDecorationStyle.Dashed:
                PdfWriterEngine.DrawDashedLineTopDown(stream, pageH, xStart, yTop, xEnd, yTop, hex, thicknessPt, 3.0, 2.0);
                break;
            case PdfTextDecorationStyle.Dotted:
                PdfWriterEngine.DrawDashedLineTopDown(stream, pageH, xStart, yTop, xEnd, yTop, hex, thicknessPt, Math.Max(0.6, thicknessPt), 1.6);
                break;
            case PdfTextDecorationStyle.Double:
                PdfWriterEngine.DrawLineTopDown(stream, pageH, xStart, yTop - 0.8, xEnd, yTop - 0.8, hex, thicknessPt);
                PdfWriterEngine.DrawLineTopDown(stream, pageH, xStart, yTop + 0.9, xEnd, yTop + 0.9, hex, thicknessPt);
                break;
            case PdfTextDecorationStyle.Wavy:
            {
                double pdfY = pageH - yTop;
                const double halfWave = 2.2;
                double amp = Math.Max(0.85, thicknessPt * 1.45);
                stream.Append(CultureInfo.InvariantCulture,
                    $"q {PdfWriterEngine.FormatNum(thicknessPt)} w {PdfWriterEngine.FormatColorOp(hex, true)} {PdfWriterEngine.FormatNum(xStart)} {PdfWriterEngine.FormatNum(pdfY)} m ");
                double cx = xStart;
                bool up = true;
                while (cx + halfWave <= xEnd + 0.2)
                {
                    double nx = Math.Min(xEnd, cx + halfWave);
                    double mx = (cx + nx) * 0.5;
                    double cy = pdfY + (up ? amp : -amp);
                    stream.Append(CultureInfo.InvariantCulture,
                        $"{PdfWriterEngine.FormatNum(mx)} {PdfWriterEngine.FormatNum(cy)} {PdfWriterEngine.FormatNum(nx)} {PdfWriterEngine.FormatNum(pdfY)} v ");
                    cx = nx;
                    up = !up;
                }
                stream.Append("S Q\n");
                break;
            }
            default:
                PdfWriterEngine.DrawLineTopDown(stream, pageH, xStart, yTop, xEnd, yTop, hex, thicknessPt);
                break;
        }
    }

    private static void AppendTokensToWrappedLines(
        string text,
        ResolvedSpanStyle style,
        double nominalLineFontSizePt,
        double lineHeightMult,
        double maxWidthPt,
        PdfFontFamilyRegistry registry,
        List<WrappedRichLine> lines,
        ref WrappedRichLine curLine)
    {
        int i = 0;
        bool prevTokenWasSoftHyphen = false;
        while (i < text.Length)
        {
            int tokenStart = i;
            char ch = text[i];
            bool hasSoftHyphen = false;

            if (ch == ' ')
            {
                while (i < text.Length && text[i] == ' ') i++;
            }
            else if (IsArabicWordChar(ch))
            {
                while (i < text.Length && IsArabicWordChar(text[i])) i++;
            }
            else if (ch >= 0x80 && ch != '\u00AD')
            {
                i += char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                while (i < text.Length)
                {
                    int nextCp = SafeReadCodePoint(text, i, out int nextLen);
                    if (!Fonts.PdfComplexScriptShaper.IsCombiningClusterMark(nextCp))
                        break;
                    i += nextLen;
                }
            }
            else
            {
                while (i < text.Length && text[i] != ' ' && (text[i] < 0x80 || text[i] == '\u00AD'))
                {
                    if (text[i] == '\u00AD') { hasSoftHyphen = true; i++; break; }
                    if (text[i] == '-' && i > tokenStart) { i++; break; }
                    i++;
                }
            }

            string rawToken = text[tokenStart..i];
            string cleanToken = hasSoftHyphen ? rawToken.Replace("\u00AD", string.Empty, StringComparison.Ordinal) : rawToken;
            string breakToken = hasSoftHyphen ? cleanToken + "-" : cleanToken;

            double tokenW = MeasureSegmentWidth(cleanToken, style, registry);
            double breakW = hasSoftHyphen ? MeasureSegmentWidth(breakToken, style, registry) : tokenW;

            if (curLine.TotalWidthPt + breakW > maxWidthPt && curLine.Segments.Count > 0)
            {
                if (cleanToken.Trim().Length == 0) continue;
                if (curLine.Segments.Count > 0 && curLine.Segments[^1].Text.Length > 0 && curLine.Segments[^1].Style.Equals(style) && prevTokenWasSoftHyphen)
                {
                    // Append visible hyphen to the previous soft-hyphenated chunk where the line actually broke
                    double hyphenW = MeasureSegmentWidth("-", style, registry);
                    var prevSeg = curLine.Segments[^1];
                    curLine.Segments[^1] = prevSeg with { Text = prevSeg.Text + "-", WidthPt = prevSeg.WidthPt + hyphenW };
                    curLine.TotalWidthPt += hyphenW;
                }
                lines.Add(curLine);
                curLine = NewLine(nominalLineFontSizePt, lineHeightMult);
            }
            prevTokenWasSoftHyphen = hasSoftHyphen;

            // If a soft-hyphenated chunk only fit by adding '-' OR fits cleanly without '-', emit cleanToken inline
            // unless we actually wrapped right after this chunk. Let's look ahead for next soft hyphen wrap cleanly:
            if (tokenW > maxWidthPt && cleanToken.Length > 1)
            {
                int ci = 0;
                while (ci < cleanToken.Length)
                {
                    int segStart = ci;
                    double segW = 0.0;
                    while (ci < cleanToken.Length)
                    {
                        int clusterEnd = ci;
                        double clusterW = 0.0;
                        do
                        {
                            int cp = SafeReadCodePoint(cleanToken, clusterEnd, out int cLen);
                            clusterW += registry.MeasureStyledCharWidthPt(cp, style.FontSizePt, style.FontFamily, style.Bold, style.Italic, style.Monospace, style.FallbackFamilies) + style.LetterSpacingPt;
                            clusterEnd += cLen;
                        }
                        while (clusterEnd < cleanToken.Length &&
                               Fonts.PdfComplexScriptShaper.IsCombiningClusterMark(SafeReadCodePoint(cleanToken, clusterEnd, out _)));

                        if (segW + clusterW > maxWidthPt && ci > segStart) break;
                        segW += clusterW;
                        ci = clusterEnd;
                    }
                    AddSegment(curLine, cleanToken[segStart..ci], segW, style, nominalLineFontSizePt, lineHeightMult);
                    if (ci < cleanToken.Length)
                    {
                        lines.Add(curLine);
                        curLine = NewLine(nominalLineFontSizePt, lineHeightMult);
                    }
                }
            }
            else
            {
                AddSegment(curLine, cleanToken, tokenW, style, nominalLineFontSizePt, lineHeightMult);
            }
        }
    }

    private static double MeasureSegmentWidth(string text, ResolvedSpanStyle style, PdfFontFamilyRegistry registry)
    {
        if (text.Length == 0) return 0.0;
        double baseW = registry.MeasureStyledTextWidthPt(
            text, style.FontSizePt, style.FontFamily, style.Bold, style.Italic, style.Monospace,
            style.EnableKerning, style.EnableLigatures, style.FallbackFamilies, style.OpenTypeFeatures);
        int spaces = 0;
        for (int i = 0; i < text.Length; i++) if (text[i] == ' ') spaces++;
        return Math.Max(0.0, baseW + Math.Max(0, text.Length - 1) * style.LetterSpacingPt + spaces * style.WordSpacingPt);
    }

    private static bool IsArabicWordChar(char ch) =>
        ch is (>= '\u0600' and <= '\u06FF') or (>= '\uFE70' and <= '\uFEFC');

    private static PdfTextSpanBuilder? BuildCascadedDefaultSpan(IReadOnlyList<Action<PdfTextSpanBuilder>>? actions)
    {
        if (actions is not { Count: > 0 }) return null;
        var seed = new PdfTextSpanBuilder(string.Empty);
        for (int i = 0; i < actions.Count; i++) actions[i](seed);
        return seed;
    }

    private static bool MayContainRtlCodeUnits(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if ((ch >= '\u0590' && ch <= '\u08FF') || (ch >= '\uFB1D' && ch <= '\uFEFF') || char.IsHighSurrogate(ch))
                return true;
        }
        return false;
    }

    private static void ApplyVisualBiDiPerLine(List<WrappedRichLine> lines, PdfTextDirection paraHint)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            WrappedRichLine line = lines[i];
            if (line.Segments.Count == 0) continue;

            if (paraHint != PdfTextDirection.RightToLeft)
            {
                bool anyPossibleRtl = false;
                for (int s = 0; s < line.Segments.Count; s++)
                {
                    RichLineSegment seg = line.Segments[s];
                    if (seg.Style.Direction == PdfTextDirection.RightToLeft || MayContainRtlCodeUnits(seg.Text))
                    {
                        anyPossibleRtl = true;
                        break;
                    }
                }
                if (!anyPossibleRtl) continue;
            }

            PdfTextDirection lineDir = paraHint;
            if (lineDir == PdfTextDirection.Auto)
            {
                foreach (RichLineSegment seg in line.Segments)
                {
                    if (seg.Style.Direction != PdfTextDirection.Auto) { lineDir = seg.Style.Direction; break; }
                    if (!MayContainRtlCodeUnits(seg.Text)) continue;
                    PdfTextDirection detected = PdfBiDiAndShapingEngine.ResolveBaseDirection(seg.Text, PdfTextDirection.Auto);
                    if (detected == PdfTextDirection.RightToLeft || PdfBiDiAndShapingEngine.ContainsRtlCharacters(seg.Text))
                    {
                        lineDir = PdfTextDirection.RightToLeft;
                        break;
                    }
                }
            }

            if (lineDir != PdfTextDirection.RightToLeft)
            {
                for (int s = 0; s < line.Segments.Count; s++)
                {
                    RichLineSegment seg = line.Segments[s];
                    if (seg.Style.InlineElement is null && MayContainRtlCodeUnits(seg.Text) && PdfBiDiAndShapingEngine.ContainsRtlCharacters(seg.Text))
                        line.Segments[s] = seg with { Text = PdfBiDiAndShapingEngine.ReorderVisualLine(seg.Text, PdfTextDirection.LeftToRight) };
                }
                continue;
            }

            for (int s = 0; s < line.Segments.Count; s++)
            {
                RichLineSegment seg = line.Segments[s];
                if (seg.Style.InlineElement is null && seg.Text.Length > 0)
                    line.Segments[s] = seg with { Text = PdfBiDiAndShapingEngine.ReorderVisualLine(seg.Text, PdfTextDirection.RightToLeft) };
            }
            if (line.Segments.Count > 1)
                line.Segments.Reverse();
        }
    }

    private static int CountSpaces(WrappedRichLine line)
    {
        int total = 0;
        for (int s = 0; s < line.Segments.Count; s++) total += line.Segments[s].SpaceCount;
        return total;
    }

    private static void AddSegment(
        WrappedRichLine line, string text, double widthPt, ResolvedSpanStyle style, double nominalSize, double lineHeightMult)
    {
        int spaces = 0;
        for (int i = 0; i < text.Length; i++) if (text[i] == ' ') spaces++;

        if (line.Segments.Count > 0 && line.Segments[^1].Style.Equals(style))
        {
            RichLineSegment prev = line.Segments[^1];
            line.Segments[^1] = prev with
            {
                Text = prev.Text + text,
                WidthPt = prev.WidthPt + widthPt,
                SpaceCount = prev.SpaceCount + spaces
            };
        }
        else
        {
            line.Segments.Add(new RichLineSegment(text, widthPt, spaces, style));
        }

        line.TotalWidthPt += widthPt;
        double cmpSize = (style.Superscript || style.Subscript) ? nominalSize : style.FontSizePt;
        if (cmpSize > line.MaxFontSizePt)
        {
            line.MaxFontSizePt = cmpSize;
            line.LineHeightPt = cmpSize * lineHeightMult;
        }
    }

    private static WrappedRichLine NewLine(double fontSizePt, double lineHeightMult) => new()
    {
        MaxFontSizePt = fontSizePt,
        LineHeightPt = fontSizePt * lineHeightMult
    };

    private static int SafeReadCodePoint(string text, int index, out int charLen)
    {
        char ch = text[index];
        if (char.IsHighSurrogate(ch) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            charLen = 2;
            return char.ConvertToUtf32(ch, text[index + 1]);
        }

        charLen = 1;
        return ch;
    }
}
