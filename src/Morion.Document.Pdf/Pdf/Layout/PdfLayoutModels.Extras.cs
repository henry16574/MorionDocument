using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static class PdfLayoutValidation
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNotFinite(double value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value))
            ThrowOutOfRange(value, paramName);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegativeOrNonFinite(double value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || value < 0.0)
            ThrowOutOfRange(value, paramName);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegativeOrZeroOrNonFinite(double value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value > 0.0))
            ThrowOutOfRange(value, paramName);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfOutOfUnitRange(double value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || value < 0.0 || value > 1.0)
            ThrowOutOfRange(value, paramName);
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowOutOfRange(double value, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, "Value must be a finite number within the valid layout range.");
}

/// <summary>
/// Cold-path extended decoration fields split off <see cref="PdfDecorationNode"/> so common
/// table/card cells (padding, background, uniform or bottom border, alignment) stay compact.
/// </summary>
internal sealed class PdfDecorationExtras
{
    public double? BorderTopPt { get; set; }
    public string? BorderTopHex { get; set; }
    public double? BorderRightPt { get; set; }
    public string? BorderRightHex { get; set; }
    public double? BorderLeftPt { get; set; }
    public string? BorderLeftHex { get; set; }
    public double? BorderDashLengthPt { get; set; }
    public double? BorderGapLengthPt { get; set; }
    public PdfGradientSpec? BackgroundGradient { get; set; }
    public PdfBoxShadowSpec? Shadow { get; set; }
    public double? CornerTopLeftPt { get; set; }
    public double? CornerTopRightPt { get; set; }
    public double? CornerBottomRightPt { get; set; }
    public double? CornerBottomLeftPt { get; set; }
    public double? FixedWidthPt { get; set; }
    public double? FixedHeightPt { get; set; }
    public double? MinWidthPt { get; set; }
    public double? MinHeightPt { get; set; }
    public double? MaxWidthPt { get; set; }
    public double? MaxHeightPt { get; set; }
    public double? AspectRatioValue { get; set; }
    public double? OpacityValue { get; set; }
    public PdfTransformSpec? Transform { get; set; }
    public bool? ConditionalVisible { get; set; }
    public string? DebugLabel { get; set; }
    public string? DebugColorHex { get; set; }
    public string? DebugPointerLabel { get; set; }
    public string? DebugPointerColorHex { get; set; }
    public bool ExtendHorizontalFlag { get; set; }
    public bool ExtendVerticalFlag { get; set; }
    public bool ShrinkFlag { get; set; }
    public bool UnconstrainedFlag { get; set; }
    public bool ClipToBoundsFlag { get; set; }
    public bool BackgroundGradientIsRadial { get; set; }
    public bool AlignStartFlag { get; set; }
    public bool AlignEndFlag { get; set; }
}

/// <summary>
/// Cold-path extended span fields split off <see cref="PdfTextSpanBuilder"/> so plain
/// table/body text spans allocate only a minimal hot object.
/// </summary>
internal sealed class PdfTextSpanExtras
{
    public bool IsStrikethrough { get; set; }
    public bool IsOverline { get; set; }
    public bool IsSuperscript { get; set; }
    public bool IsSubscript { get; set; }
    public PdfTextDecorationStyle DecorationStyleValue { get; set; } = PdfTextDecorationStyle.Solid;
    public string? DecorationColorHex { get; set; }
    public double? DecorationThicknessPt { get; set; }
    public double LetterSpacingPtValue { get; set; }
    public double WordSpacingPtValue { get; set; }
    public string? BackgroundColorHex { get; set; }
    public string? FontFamilyName { get; set; }
    public string? HyperlinkUri { get; set; }
    public int? InternalLinkPage1Based { get; set; }
    public string? SectionLinkName { get; set; }
    public bool? EnableKerningValue { get; set; }
    public bool? EnableLigaturesValue { get; set; }
    public PdfOpenTypeFeatures OpenTypeFeaturesValue { get; set; } = PdfOpenTypeFeatures.None;
    public Dictionary<string, bool>? FontFeatures { get; set; }
    public List<string>? FallbackFontFamilies { get; set; }
    public PdfTextDirection? TextDirectionValue { get; set; }
    public PdfLayoutNode? InlineElementNode { get; set; }
    public double? InlineElementWidthPt { get; set; }
    public double? InlineElementHeightPt { get; set; }

    public bool HasNonPlainSingleLineExtras =>
        IsStrikethrough || IsOverline || IsSuperscript || IsSubscript ||
        DecorationStyleValue != PdfTextDecorationStyle.Solid ||
        DecorationColorHex is not null ||
        DecorationThicknessPt.HasValue ||
        LetterSpacingPtValue != 0.0 ||
        WordSpacingPtValue != 0.0 ||
        BackgroundColorHex is not null ||
        HyperlinkUri is not null ||
        InternalLinkPage1Based.HasValue ||
        SectionLinkName is not null ||
        EnableLigaturesValue == true ||
        OpenTypeFeaturesValue != PdfOpenTypeFeatures.None ||
        FallbackFamiliesCount > 0 ||
        (TextDirectionValue.HasValue && TextDirectionValue.Value != PdfTextDirection.Auto) ||
        InlineElementNode is not null;

    private int FallbackFamiliesCount => FallbackFontFamilies?.Count ?? 0;
}
