using System;
using System.Buffers;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfLayoutRichTextRenderer
{
    private static readonly SearchValues<char> NonSingleLineChars = SearchValues.Create("\r\n\t\u00AD");

    internal readonly record struct PlainSingleLineLayout(
        string Text,
        string? FontFamily,
        string ColorHex,
        bool Bold,
        bool Italic,
        bool Monospace,
        double FontSizePt,
        bool EnableKerning,
        double WidthPt,
        double LineHeightPt);

    internal static double SanitizeMaxWidthPt(double maxWidthPt) =>
        double.IsFinite(maxWidthPt)
            ? Math.Max(12.0, maxWidthPt)
            : (double.IsPositiveInfinity(maxWidthPt) ? 1_000_000.0 : 12.0);

    public static bool TryMeasureSingleLine(
        PdfRichTextBuilder builder,
        double maxWidthPt,
        PdfFontFamilyRegistry registry,
        Func<string, string>? tokenReplacer,
        bool parentIsRtl,
        PdfTextSpanBuilder? cascadedDefault,
        out double measuredWidthPt,
        out double measuredHeightPt)
    {
        if (!TryResolvePlainSingleLine(
                builder, maxWidthPt, registry, tokenReplacer, parentIsRtl, cascadedDefault,
                out PlainSingleLineLayout resolved))
        {
            measuredWidthPt = 0.0;
            measuredHeightPt = 0.0;
            return false;
        }

        measuredWidthPt = resolved.WidthPt;
        measuredHeightPt = resolved.LineHeightPt + builder.SpaceAfterPt;
        return true;
    }

    public static bool TryDrawSingleLine(
        StringBuilder stream,
        double pageHeightPt,
        double boxX,
        double boxWidthPt,
        double startYTop,
        PdfRichTextBuilder builder,
        TextAlignment alignment,
        PdfFontFamilyRegistry registry,
        Func<string, string>? tokenReplacer,
        bool parentIsRtl,
        PdfTextSpanBuilder? cascadedDefault,
        out double nextYTop,
        double? precomputedWidthPt = null)
    {
        if (!TryResolvePlainSingleLine(
                builder, boxWidthPt, registry, tokenReplacer, parentIsRtl, cascadedDefault,
                out PlainSingleLineLayout resolved, precomputedWidthPt))
        {
            nextYTop = startYTop;
            return false;
        }

        nextYTop = DrawResolvedSingleLine(stream, pageHeightPt, boxX, boxWidthPt, startYTop, resolved, alignment, registry);
        return true;
    }

    internal static double DrawResolvedSingleLine(
        StringBuilder stream,
        double pageHeightPt,
        double boxX,
        double boxWidthPt,
        double startYTop,
        in PlainSingleLineLayout resolved,
        TextAlignment alignment,
        PdfFontFamilyRegistry registry)
    {
        if (resolved.Text.Length > 0)
        {
            double safeBoxW = SanitizeMaxWidthPt(boxWidthPt);
            double lineStartX = alignment switch
            {
                TextAlignment.Center => boxX + Math.Max(0.0, (safeBoxW - resolved.WidthPt) * 0.5),
                TextAlignment.Right => boxX + Math.Max(0.0, safeBoxW - resolved.WidthPt),
                _ => boxX
            };
            double baselineYTop = startYTop + resolved.FontSizePt * 0.85;

            stream.Append("q ");
            PdfWriterEngine.AppendColorOp(stream, resolved.ColorHex, false);
            stream.Append("\nBT 1 0 0 1 ");
            PdfWriterEngine.AppendNum(stream, lineStartX);
            stream.Append(' ');
            PdfWriterEngine.AppendNum(stream, pageHeightPt - baselineYTop);
            stream.Append(" Tm\n");
            registry.AppendStyledTextOperators(
                stream, resolved.Text, resolved.FontSizePt, resolved.FontFamily,
                resolved.Bold, resolved.Italic, resolved.Monospace,
                resolved.EnableKerning, enableLigatures: false, fallbackFamilies: null, PdfOpenTypeFeatures.None);
            stream.Append("\nET Q\n");
        }

        return startYTop + resolved.LineHeightPt;
    }

    internal static bool TryResolvePlainSingleLine(
        PdfRichTextBuilder builder,
        double maxWidthPt,
        PdfFontFamilyRegistry registry,
        Func<string, string>? tokenReplacer,
        bool parentIsRtl,
        PdfTextSpanBuilder? cascadedDefault,
        out PlainSingleLineLayout resolved,
        double? precomputedWidthPt = null)
    {
        resolved = default;

        if (parentIsRtl ||
            builder.SpanCount != 1 ||
            builder.ClampLinesMax.HasValue ||
            builder.DefaultFallbackFamilies is not null ||
            builder.DefaultEnableLigatures ||
            builder.DirectionValue != PdfTextDirection.Auto)
        {
            return false;
        }

        PdfTextSpanBuilder span = builder.GetSpan(0);
        if (!span.IsPlainSingleLineCandidate)
        {
            return false;
        }

        if (cascadedDefault is not null && !cascadedDefault.IsPlainSingleLineCandidate)
        {
            return false;
        }

        string raw = span.Content;
        if (tokenReplacer is not null && raw.Contains('{', StringComparison.Ordinal))
        {
            raw = tokenReplacer(raw);
        }

        if (raw.AsSpan().IndexOfAny(NonSingleLineChars) >= 0 || MayContainRtlCodeUnits(raw))
        {
            return false;
        }

        double limit = SanitizeMaxWidthPt(maxWidthPt);
        double fontSizePt = span.FontSizePtValue ?? (builder.HasExplicitFontSize
            ? builder.DefaultFontSizePt
            : (cascadedDefault?.FontSizePtValue ?? builder.DefaultFontSizePt));
        string colorHex = span.TextColorHex ?? (builder.HasExplicitColor
            ? builder.DefaultColorHex
            : (cascadedDefault?.TextColorHex ?? builder.DefaultColorHex));
        string? fontFamily = span.FontFamilyName ?? builder.DefaultFontFamilyName ?? cascadedDefault?.FontFamilyName;
        bool bold = span.IsBold ?? cascadedDefault?.IsBold ?? false;
        bool italic = span.IsItalic ?? cascadedDefault?.IsItalic ?? false;
        bool mono = span.IsMonospace || (cascadedDefault?.IsMonospace ?? false);
        bool enableKerning = span.EnableKerningValue ?? (builder.DefaultEnableKerning && (cascadedDefault?.EnableKerningValue ?? true));

        double widthPt = precomputedWidthPt ?? (raw.Length == 0
            ? 0.0
            : Math.Max(0.0, registry.MeasureStyledTextWidthPt(
                raw, fontSizePt, fontFamily, bold, italic, mono,
                enableKerning, enableLigatures: false, fallbackFamilies: null, PdfOpenTypeFeatures.None)));

        if (!double.IsFinite(widthPt) || widthPt > limit)
        {
            return false;
        }

        resolved = new PlainSingleLineLayout(
            raw, fontFamily, colorHex, bold, italic, mono, fontSizePt, enableKerning, widthPt,
            fontSizePt * builder.LineHeightMultiplier);
        return true;
    }
}
