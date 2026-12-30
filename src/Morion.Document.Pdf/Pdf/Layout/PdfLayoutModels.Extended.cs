using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

/// <summary>Stroke pattern style for text decorations (underline, strikethrough, overline).</summary>
public enum PdfTextDecorationStyle
{
    /// <summary>Represents the solid member.</summary>
    Solid = 0,
    /// <summary>Represents the dashed member.</summary>
    Dashed = 1,
    /// <summary>Represents the dotted member.</summary>
    Dotted = 2,
    /// <summary>Represents the double member.</summary>
    Double = 3,
    /// <summary>Represents the wavy member.</summary>
    Wavy = 4
}

/// <summary>Horizontal distribution mode for items inside an <c>Inlined</c> wrapping container.</summary>
public enum PdfInlinedAlignment
{
    /// <summary>Represents the left member.</summary>
    Left = 0,
    /// <summary>Represents the center member.</summary>
    Center = 1,
    /// <summary>Represents the right member.</summary>
    Right = 2,
    /// <summary>Represents the space around member.</summary>
    SpaceAround = 3,
    /// <summary>Represents the space between member.</summary>
    SpaceBetween = 4
}

/// <summary>Vertical baseline alignment for items of varying heights within the same <c>Inlined</c> row.</summary>
public enum PdfInlinedBaseline
{
    /// <summary>Represents the top member.</summary>
    Top = 0,
    /// <summary>Represents the middle member.</summary>
    Middle = 1,
    /// <summary>Represents the bottom member.</summary>
    Bottom = 2
}

internal enum PdfVerticalAlign : byte
{
    Top = 0,
    Middle = 1,
    Bottom = 2
}

internal sealed record PdfGradientSpec(
    string StartHex,
    string EndHex,
    double AngleDegrees,
    IReadOnlyList<(double Offset, string Hex)>? Stops = null);

internal sealed record PdfBoxShadowSpec(double BlurPt, double OffsetXPt, double OffsetYPt, string ColorHex, double Opacity);

internal sealed class PdfTransformSpec
{
    public double TranslateXPt { get; set; }
    public double TranslateYPt { get; set; }
    public double RotateDegrees { get; set; }
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }

    public bool HasAny =>
        Math.Abs(TranslateXPt) > 0.001 ||
        Math.Abs(TranslateYPt) > 0.001 ||
        Math.Abs(RotateDegrees) > 0.001 ||
        Math.Abs(ScaleX - 1.0) > 0.001 ||
        Math.Abs(ScaleY - 1.0) > 0.001 ||
        FlipHorizontal ||
        FlipVertical;
}

internal sealed class PdfSkipOnceNode(PdfLayoutNode child) : PdfLayoutNode
{
    public PdfLayoutNode Child { get; set; } = child;
}

internal sealed class PdfStopPagingNode(PdfLayoutNode child) : PdfLayoutNode
{
    public PdfLayoutNode Child { get; set; } = child;
}

internal sealed class PdfVerticalLineNode(double thicknessPt, string colorHex, double? dashLengthPt = null, double? gapLengthPt = null) : PdfLayoutNode
{
    public double ThicknessPt { get; } = thicknessPt;
    public string ColorHex { get; } = colorHex;
    public double? DashLengthPt { get; } = dashLengthPt;
    public double? GapLengthPt { get; } = gapLengthPt;
}

internal sealed class PdfSectionNode(string name, PdfLayoutNode child) : PdfLayoutNode
{
    public string Name { get; } = name;
    public PdfLayoutNode Child { get; set; } = child;
}

internal sealed class PdfSectionLinkNode(string sectionName, PdfLayoutNode child) : PdfLayoutNode
{
    public string SectionName { get; } = sectionName;
    public PdfLayoutNode Child { get; set; } = child;
}

internal sealed class PdfBlockDecorationNode(PdfLayoutNode? before, PdfLayoutNode content, PdfLayoutNode? after) : PdfLayoutNode
{
    public PdfLayoutNode? Before { get; } = before;
    public PdfLayoutNode Content { get; } = content;
    public PdfLayoutNode? After { get; } = after;
}

internal sealed class PdfDynamicNode(IPdfDynamicComponent component) : PdfLayoutNode
{
    public IPdfDynamicComponent Component { get; } = component;
}

internal sealed class PdfComposableTableNode(PdfComposableTableBuilder builder) : PdfLayoutNode
{
    public PdfComposableTableBuilder Builder { get; } = builder;
}

internal sealed class PdfMultiColumnNode(int columns, double spacingPt, PdfLayoutNode? spacer, PdfLayoutNode content) : PdfLayoutNode
{
    public int Columns { get; } = columns;
    public double SpacingPt { get; } = spacingPt;
    public PdfLayoutNode? Spacer { get; } = spacer;
    public PdfLayoutNode Content { get; } = content;
}

internal sealed class PdfInlinedNode(
    double horizontalSpacingPt,
    double verticalSpacingPt,
    PdfInlinedAlignment alignment,
    PdfInlinedBaseline baseline,
    IReadOnlyList<PdfLayoutNode> items) : PdfLayoutNode
{
    public double HorizontalSpacingPt { get; } = horizontalSpacingPt;
    public double VerticalSpacingPt { get; } = verticalSpacingPt;
    public PdfInlinedAlignment Alignment { get; } = alignment;
    public PdfInlinedBaseline Baseline { get; } = baseline;
    public IReadOnlyList<PdfLayoutNode> Items { get; } = items;
}

internal sealed class PdfQrCodeNode(
    string payload,
    double sizePt,
    PdfQrErrorCorrectionLevel errorCorrection,
    string foregroundHex,
    string? backgroundHex,
    int quietZoneModules) : PdfLayoutNode
{
    public string Payload { get; } = payload;
    public double SizePt { get; } = sizePt;
    public PdfQrErrorCorrectionLevel ErrorCorrection { get; } = errorCorrection;
    public string ForegroundHex { get; } = foregroundHex;
    public string? BackgroundHex { get; } = backgroundHex;
    public int QuietZoneModules { get; } = quietZoneModules;
}

internal sealed class PdfBarcodeNode(
    string payload,
    PdfBarcodeSymbology symbology,
    double widthPt,
    double heightPt,
    bool showLabel,
    string foregroundHex,
    string? backgroundHex) : PdfLayoutNode
{
    public string Payload { get; } = payload;
    public PdfBarcodeSymbology Symbology { get; } = symbology;
    public double WidthPt { get; } = widthPt;
    public double HeightPt { get; } = heightPt;
    public bool ShowLabel { get; } = showLabel;
    public string ForegroundHex { get; } = foregroundHex;
    public string? BackgroundHex { get; } = backgroundHex;
}
