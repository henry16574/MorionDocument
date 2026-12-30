using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Morion.Document.Presentation;

/// <summary>
/// Deterministic CJK-aware typography measurement, rounded-corner geometry, and auto-fit helpers
/// for PresentationML (<c>.pptx</c>) authoring and layout auditing.
/// </summary>
internal static class PresentationTypographyHelper
{
    internal const double DefaultRoundRectCornerRadiusPt = 8.0;
    internal const double MinimumReadableFontSizePt = 12.0;

    internal readonly record struct AutoFitPlan(
        double EffectiveFontSizePt,
        int? FontScalePermille,
        int? LineSpaceReductionPermille,
        int EstimatedLines,
        double EstimatedHeightInches);

    /// <summary>
    /// Computes ECMA-376 <c>roundRect</c> <c>adj</c> guide value (<c>0..50000</c>) from physical corner radius in points.
    /// Prevents PowerPoint's default <c>adj=16667</c> from producing giant bathtub corners on large cards.
    /// </summary>
    public static int ComputeRoundRectAdj(double widthInches, double heightInches, double cornerRadiusPt)
    {
        if (double.IsNaN(cornerRadiusPt) || cornerRadiusPt <= 0.0 ||
            !double.IsFinite(widthInches) || !double.IsFinite(heightInches))
        {
            return 0;
        }

        if (double.IsPositiveInfinity(cornerRadiusPt))
        {
            return 50000;
        }

        double minDimInches = Math.Max(0.01, Math.Min(widthInches, heightInches));
        double radiusInches = cornerRadiusPt / 72.0;
        double scaled = Math.Clamp((radiusInches / minDimInches) * 100000.0, 0.0, 50000.0);
        return (int)Math.Round(scaled);
    }

    internal static void ThrowIfNotFinite(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a finite number.");
        }
    }

    internal static void ThrowIfNotFinitePositive(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || value <= 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a finite positive number.");
        }
    }

    internal static void ThrowIfNotFiniteNonNegative(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a finite non-negative number.");
        }
    }

    /// <summary>
    /// Converts a <c>roundRect</c> <c>adj</c> value back into physical corner radius in points for PDF/HTML rendering.
    /// </summary>
    public static double RoundRectAdjToRadiusPt(int adjValue, double widthPt, double heightPt)
    {
        int clamped = Math.Clamp(adjValue, 0, 50000);
        return Math.Min(widthPt, heightPt) * (clamped / 100000.0);
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="text"/> contains CJK ideographs, kana, hangul, or fullwidth punctuation.
    /// </summary>
    public static bool ContainsCjk(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (char c in text)
        {
            if (IsWideCjkChar(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves the DrawingML <c>lang</c> attribute (<c>zh-TW</c> when CJK text is present, otherwise <paramref name="fallback"/>).
    /// </summary>
    public static string ResolveLanguageTag(string? text, string? explicitLanguage = null, string fallback = "en-US")
    {
        if (!string.IsNullOrWhiteSpace(explicitLanguage))
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(explicitLanguage).Trim();
            if (clean.Length > 0)
            {
                return clean;
            }
        }

        return ContainsCjk(text) ? "zh-TW" : fallback;
    }

    /// <summary>
    /// Determines whether a character occupies approximately 1.0 em fullwidth advance (CJK / fullwidth).
    /// </summary>
    public static bool IsWideCjkChar(char c) =>
        (c >= 0x3000 && c <= 0x30FF) ||
        (c >= 0x3400 && c <= 0x4DBF) ||
        (c >= 0x4E00 && c <= 0x9FFF) ||
        (c >= 0xAC00 && c <= 0xD7AF) ||
        (c >= 0xF900 && c <= 0xFAFF) ||
        (c >= 0xFF00 && c <= 0xFFEF);

    /// <summary>
    /// Estimates visual width of a single line in inches using deterministic CJK/Latin metrics.
    /// </summary>
    public static double EstimateLineWidthInches(string text, double fontSizePt, bool isBold = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0.0;
        }

        double boldFactor = isBold ? 1.06 : 1.0;
        double emUnits = 0.0;
        foreach (char c in text)
        {
            if (c < 0x20) continue;
            if (IsWideCjkChar(c))
            {
                emUnits += 1.02;
            }
            else if (c is 'i' or 'l' or 'I' or '!' or '.' or ',' or ':' or ';' or '\'' or '|' or 'j')
            {
                emUnits += 0.30;
            }
            else if (c is 'f' or 't' or 'r' or '(' or ')' or '[' or ']' or '-' or '/' or ' ')
            {
                emUnits += 0.36;
            }
            else if (c is 'm' or 'w' or 'M' or 'W' or '@' or '%' or '&')
            {
                emUnits += 0.80;
            }
            else if (c >= 'A' && c <= 'Z')
            {
                emUnits += 0.68;
            }
            else
            {
                emUnits += 0.54;
            }
        }

        return (emUnits * fontSizePt * boldFactor) / 72.0;
    }

    /// <summary>
    /// Estimates total wrapped line count across newline-delimited paragraphs inside <paramref name="usableWidthInches"/>.
    /// </summary>
    public static int EstimateWrappedLineCount(
        IEnumerable<string> paragraphs,
        double usableWidthInches,
        double fontSizePt,
        bool isBold = false)
    {
        if (paragraphs is IReadOnlyList<string> list)
        {
            return EstimateWrappedLineCountList(list, usableWidthInches, fontSizePt, isBold);
        }

        double safeW = Math.Max(0.35, usableWidthInches);
        int total = 0;
        foreach (string rawPara in paragraphs)
        {
            string para = rawPara ?? string.Empty;
            if (para.Length == 0)
            {
                total += 1;
                continue;
            }

            double width = EstimateLineWidthInches(para, fontSizePt, isBold) * 1.06;
            total += Math.Max(1, (int)Math.Ceiling(width / safeW));
        }

        return Math.Max(1, total);
    }

    internal static int EstimateWrappedLineCountList(
        IReadOnlyList<string> paragraphs,
        double usableWidthInches,
        double fontSizePt,
        bool isBold = false)
    {
        double safeW = Math.Max(0.35, usableWidthInches);
        int total = 0;
        int count = paragraphs.Count;
        for (int i = 0; i < count; i++)
        {
            string para = paragraphs[i] ?? string.Empty;
            if (para.Length == 0)
            {
                total += 1;
                continue;
            }

            double width = EstimateLineWidthInches(para, fontSizePt, isBold) * 1.06;
            total += Math.Max(1, (int)Math.Ceiling(width / safeW));
        }

        return Math.Max(1, total);
    }

    internal static int EstimateSingleLineWrappedCount(
        string line,
        double usableWidthInches,
        double fontSizePt,
        bool isBold = false)
    {
        if (string.IsNullOrEmpty(line))
        {
            return 1;
        }

        double safeW = Math.Max(0.35, usableWidthInches);
        double width = EstimateLineWidthInches(line, fontSizePt, isBold) * 1.06;
        return Math.Max(1, (int)Math.Ceiling(width / safeW));
    }

    /// <summary>
    /// Estimates total required height in inches for newline-delimited text in a box.
    /// </summary>
    public static double EstimateTextHeightInches(
        string text,
        double boxWidthInches,
        double fontSizePt,
        double lineSpacing = 1.24,
        double spaceAfterPt = 0.0,
        bool isBold = false,
        double horizontalPaddingInches = 0.16,
        double verticalPaddingInches = 0.10)
    {
        string safeText = text ?? string.Empty;
        if (safeText.AsSpan().IndexOfAny('\r', '\n') < 0)
        {
            double usableW = Math.Max(0.35, boxWidthInches - horizontalPaddingInches);
            int lines = EstimateSingleLineWrappedCount(safeText, usableW, fontSizePt, isBold);
            double lineHeightIn = (fontSizePt * Math.Max(1.0, lineSpacing)) / 72.0;
            return (lines * lineHeightIn) + verticalPaddingInches;
        }

        string[] paragraphs = safeText
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
        return EstimateParagraphsHeightInches(
            paragraphs,
            boxWidthInches,
            fontSizePt,
            lineSpacing,
            spaceAfterPt,
            isBold,
            horizontalPaddingInches,
            verticalPaddingInches);
    }

    /// <summary>
    /// Estimates total required height in inches for a sequence of paragraphs (such as bullets).
    /// </summary>
    public static double EstimateParagraphsHeightInches(
        IReadOnlyList<string> paragraphs,
        double boxWidthInches,
        double fontSizePt,
        double lineSpacing = 1.24,
        double spaceAfterPt = 0.0,
        bool isBold = false,
        double horizontalPaddingInches = 0.16,
        double verticalPaddingInches = 0.10)
    {
        if (paragraphs.Count == 0)
        {
            return verticalPaddingInches;
        }

        double usableW = Math.Max(0.35, boxWidthInches - horizontalPaddingInches);
        int lines = EstimateWrappedLineCountList(paragraphs, usableW, fontSizePt, isBold);
        double lineHeightIn = (fontSizePt * Math.Max(1.0, lineSpacing)) / 72.0;
        double spacingIn = (Math.Max(0, paragraphs.Count - 1) * Math.Max(0.0, spaceAfterPt)) / 72.0;
        return (lines * lineHeightIn) + spacingIn + verticalPaddingInches;
    }

    /// <summary>
    /// Computes an appropriate badge width in inches so badge labels never clip or awkwardly wrap.
    /// </summary>
    public static double EstimateBadgeWidthInches(
        string text,
        double fontSizePt = 12.0,
        double minWidthInches = 0.90,
        double maxWidthInches = 4.40)
    {
        double textW = EstimateLineWidthInches(text ?? string.Empty, fontSizePt, isBold: true);
        return Math.Clamp(textW + 0.36, minWidthInches, maxWidthInches);
    }

    /// <summary>
    /// Computes an OOXML <c>a:normAutofit</c> plan (and optional font-size step-down within <paramref name="minFontSizePt"/>)
    /// when estimated text height exceeds the container height.
    /// </summary>
    public static AutoFitPlan ComputeAutoFit(
        IReadOnlyList<string> paragraphs,
        double boxWidthInches,
        double boxHeightInches,
        double requestedFontSizePt,
        double lineSpacing = 1.24,
        double spaceAfterPt = 0.0,
        bool isBold = false,
        double horizontalPaddingInches = 0.16,
        double verticalPaddingInches = 0.10,
        double minFontSizePt = MinimumReadableFontSizePt)
    {
        double targetFont = requestedFontSizePt;
        if (paragraphs.Count == 0)
        {
            return ComputeAutoFitFromEstimate(targetFont, boxHeightInches, 0, verticalPaddingInches, minFontSizePt);
        }

        double usableW = Math.Max(0.35, boxWidthInches - horizontalPaddingInches);
        int lines = EstimateWrappedLineCountList(paragraphs, usableW, targetFont, isBold);
        double lineHeightIn = (targetFont * Math.Max(1.0, lineSpacing)) / 72.0;
        double spacingIn = ((paragraphs.Count - 1) * Math.Max(0.0, spaceAfterPt)) / 72.0;
        double estH = (lines * lineHeightIn) + spacingIn + verticalPaddingInches;
        return ComputeAutoFitFromEstimate(targetFont, boxHeightInches, lines, estH, minFontSizePt);
    }

    internal static AutoFitPlan ComputeAutoFitSingleLine(
        string line,
        double boxWidthInches,
        double boxHeightInches,
        double requestedFontSizePt,
        double lineSpacing = 1.24,
        bool isBold = false,
        double horizontalPaddingInches = 0.16,
        double verticalPaddingInches = 0.10,
        double minFontSizePt = MinimumReadableFontSizePt)
    {
        double usableW = Math.Max(0.35, boxWidthInches - horizontalPaddingInches);
        int lines = EstimateSingleLineWrappedCount(line, usableW, requestedFontSizePt, isBold);
        double lineHeightIn = (requestedFontSizePt * Math.Max(1.0, lineSpacing)) / 72.0;
        double estH = (lines * lineHeightIn) + verticalPaddingInches;
        return ComputeAutoFitFromEstimate(requestedFontSizePt, boxHeightInches, lines, estH, minFontSizePt);
    }

    private static AutoFitPlan ComputeAutoFitFromEstimate(
        double targetFont,
        double boxHeightInches,
        int lines,
        double estH,
        double minFontSizePt)
    {
        double safeBoxH = Math.Max(0.20, boxHeightInches);
        if (estH <= safeBoxH)
        {
            return new AutoFitPlan(targetFont, null, null, lines, estH);
        }

        double ratio = safeBoxH / estH;
        int fontScale = Math.Clamp((int)Math.Floor(Math.Sqrt(ratio) * 98000.0), 65000, 95000);
        int lnSpcReduction = ratio < 0.85 ? 15000 : 10000;
        double effectiveFont = Math.Max(minFontSizePt, Math.Round(targetFont * (fontScale / 100000.0) * 2.0) / 2.0);
        return new AutoFitPlan(effectiveFont, fontScale, lnSpcReduction, lines, estH);
    }
}
