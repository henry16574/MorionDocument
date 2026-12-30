using System;
using System.Collections.Generic;
using Morion.Document.Media;

namespace Morion.Document.Presentation;

/// <summary>
/// Per-edge border configuration for a table cell in PresentationML.
/// </summary>
public sealed record SlideTableCellBorder(
    string? ColorHex,
    double WidthPt = 1.0,
    bool IsNone = false,
    DrawingLineDashStyle DashStyle = DrawingLineDashStyle.Solid);

/// <summary>
/// Fluent builder for configuring per-cell fill, borders, alignment, and rich text inside a PresentationML table.
/// </summary>
public sealed class SlideTableCellBuilder
{
    internal string? TextValue { get; private set; }
    internal string? FillColorHex { get; private set; }
    internal bool ExplicitNoFill { get; private set; }
    internal string? TextColorHex { get; private set; }
    internal double? FontSizePtValue { get; private set; }
    internal bool? BoldOverride { get; private set; }
    internal bool? ItalicOverride { get; private set; }
    internal TextAlignment? AlignmentOverride { get; private set; }
    internal VerticalAlignment? VerticalAlignmentOverride { get; private set; }
    internal SlideTableCellBorder? LeftBorder { get; private set; }
    internal SlideTableCellBorder? RightBorder { get; private set; }
    internal SlideTableCellBorder? TopBorder { get; private set; }
    internal SlideTableCellBorder? BottomBorder { get; private set; }
    internal SlideTableCellBorder? DiagonalDownBorder { get; private set; }
    internal SlideTableCellBorder? DiagonalUpBorder { get; private set; }
    internal List<SlideRichParagraphBuilder>? RichParagraphs { get; private set; }

    /// <summary>Sets plain text for this cell.</summary>
    public SlideTableCellBuilder Text(string text) { TextValue = text ?? string.Empty; return this; }

    /// <summary>Sets a solid fill color for this cell.</summary>
    public SlideTableCellBuilder Fill(string hex) { FillColorHex = DocumentColor.NormalizeHex(hex); ExplicitNoFill = false; return this; }

    /// <summary>Clears the background fill for this cell (<c>a:noFill</c>).</summary>
    public SlideTableCellBuilder NoFill() { FillColorHex = null; ExplicitNoFill = true; return this; }

    /// <summary>Sets the text color for this cell.</summary>
    public SlideTableCellBuilder TextColor(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets the font size in points for this cell.</summary>
    public SlideTableCellBuilder FontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); FontSizePtValue = pt; return this; }

    /// <summary>Sets bold styling for this cell.</summary>
    public SlideTableCellBuilder Bold(bool bold = true) { BoldOverride = bold; return this; }

    /// <summary>Sets italic styling for this cell.</summary>
    public SlideTableCellBuilder Italic(bool italic = true) { ItalicOverride = italic; return this; }

    /// <summary>Sets horizontal alignment for this cell.</summary>
    public SlideTableCellBuilder Align(TextAlignment alignment) { AlignmentOverride = alignment; return this; }

    /// <summary>Sets vertical alignment for this cell.</summary>
    public SlideTableCellBuilder VerticalAlign(VerticalAlignment alignment) { VerticalAlignmentOverride = alignment; return this; }

    /// <summary>Sets all four borders of this cell uniformly.</summary>
    public SlideTableCellBuilder Borders(string colorHex, double widthPt = 1.0, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        var border = new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex), Math.Max(0.25, widthPt), false, dash);
        LeftBorder = RightBorder = TopBorder = BottomBorder = border;
        return this;
    }

    /// <summary>Configures the left border of this cell.</summary>
    public SlideTableCellBuilder BorderLeft(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        LeftBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Configures the right border of this cell.</summary>
    public SlideTableCellBuilder BorderRight(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        RightBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Configures the top border of this cell.</summary>
    public SlideTableCellBuilder BorderTop(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        TopBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Configures the bottom border of this cell.</summary>
    public SlideTableCellBuilder BorderBottom(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        BottomBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Configures the top-left to bottom-right diagonal cell border (<c>a:lnTlToBr</c>).</summary>
    public SlideTableCellBuilder BorderDiagonalDown(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        DiagonalDownBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Configures the bottom-left to top-right diagonal cell border (<c>a:lnBlToTr</c>).</summary>
    public SlideTableCellBuilder BorderDiagonalUp(string? colorHex, double widthPt = 1.0, bool none = false, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(widthPt);
        DiagonalUpBorder = none
            ? new SlideTableCellBorder(null, 0.0, IsNone: true)
            : new SlideTableCellBorder(DocumentColor.NormalizeHex(colorHex, DocumentFluentPalette.StrokeSubtle), Math.Max(0.25, widthPt), false, dash);
        return this;
    }

    /// <summary>Adds a rich-formatted paragraph to this table cell.</summary>
    public SlideTableCellBuilder AddParagraph(Action<SlideRichParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var para = new SlideRichParagraphBuilder();
        configure(para);
        (RichParagraphs ??= new List<SlideRichParagraphBuilder>()).Add(para);
        return this;
    }
}

internal sealed record SlideTableMergeRange(int StartRow, int StartCol, int RowSpan, int ColSpan);

/// <summary>
/// Fluent options for configuring a slide picture (<c>p:pic</c>), including cropping (<c>a:srcRect</c>),
/// rotation/flip, border (<c>a:ln</c>), accessibility alternative text (<c>descr</c>), and visual effects.
/// </summary>
public sealed class SlideImageOptions
{
    internal double? CropLeftPercent { get; private set; }
    internal double? CropTopPercent { get; private set; }
    internal double? CropRightPercent { get; private set; }
    internal double? CropBottomPercent { get; private set; }
    internal double RotationDegrees { get; private set; }
    internal bool FlipHorizontalValue { get; private set; }
    internal bool FlipVerticalValue { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 1.0;
    internal DrawingLineDashStyle BorderDashStyle { get; private set; } = DrawingLineDashStyle.Solid;
    internal string? AltTextValue { get; private set; }
    internal DocumentImageEffectOptions? ImageEffects { get; private set; }
    internal DrawingPictureTileOptions? TileOptions { get; private set; }
    internal DrawingImageColorTransforms? ColorTransformOptions { get; private set; }
    internal DrawingExtendedEffectsOptions? ExtendedEffectsOptions { get; private set; }
    internal DrawingElementLocksOptions? LocksOptions { get; private set; }
    internal DrawingCompoundLineKind? BorderCompoundKind { get; private set; }
    internal DrawingLineCapStyle? BorderCapStyle { get; private set; }
    internal DrawingLineJoinStyle? BorderJoinStyle { get; private set; }
    internal List<DrawingCustomDashStop>? BorderCustomDashStops { get; private set; }

    /// <summary>Crops the image by percentage insets on each edge (<c>a:srcRect</c>, 0..95).</summary>
    public SlideImageOptions Crop(double leftPercent, double topPercent, double rightPercent, double bottomPercent)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(leftPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(topPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(rightPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(bottomPercent);
        CropLeftPercent = Math.Clamp(leftPercent, 0.0, 95.0);
        CropTopPercent = Math.Clamp(topPercent, 0.0, 95.0);
        CropRightPercent = Math.Clamp(rightPercent, 0.0, 95.0);
        CropBottomPercent = Math.Clamp(bottomPercent, 0.0, 95.0);
        return this;
    }

    /// <summary>Sets clockwise rotation in degrees (<c>a:xfrm/@rot</c>).</summary>
    public SlideImageOptions Rotation(double degrees) { PresentationTypographyHelper.ThrowIfNotFinite(degrees); RotationDegrees = degrees; return this; }

    /// <summary>Sets horizontal mirroring (<c>a:xfrm/@flipH</c>).</summary>
    public SlideImageOptions FlipHorizontal(bool flip = true) { FlipHorizontalValue = flip; return this; }

    /// <summary>Sets vertical mirroring (<c>a:xfrm/@flipV</c>).</summary>
    public SlideImageOptions FlipVertical(bool flip = true) { FlipVerticalValue = flip; return this; }

    /// <summary>Adds a stroke border around the picture (<c>a:ln</c>).</summary>
    public SlideImageOptions Border(string colorHex, double widthPt = 1.0, DrawingLineDashStyle dash = DrawingLineDashStyle.Solid)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(widthPt);
        BorderColorHex = DocumentColor.NormalizeHex(colorHex);
        BorderWidthPtValue = widthPt;
        BorderDashStyle = dash;
        return this;
    }

    /// <summary>Sets accessibility alternative text on <c>p:cNvPr/@descr</c>.</summary>
    public SlideImageOptions AltText(string description) { AltTextValue = description; return this; }

    /// <summary>Attaches optional visual effects and shape masking.</summary>
    public SlideImageOptions Effects(DocumentImageEffectOptions? effects) { ImageEffects = effects; return this; }

    /// <summary>Configures picture tiling (<c>a:tile</c>) instead of stretching.</summary>
    public SlideImageOptions Tile(Action<DrawingPictureTileOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        TileOptions ??= new DrawingPictureTileOptions();
        configure(TileOptions);
        return this;
    }

    /// <summary>Configures DrawingML image color transforms (<c>a:biLevel</c>, <c>a:grayscl</c>, <c>a:lum</c>, <c>a:duotone</c>, <c>a:clrChange</c>).</summary>
    public SlideImageOptions ColorTransforms(Action<DrawingImageColorTransforms> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ColorTransformOptions ??= new DrawingImageColorTransforms();
        configure(ColorTransformOptions);
        return this;
    }

    /// <summary>Configures extended picture effects (<c>a:innerShdw</c>, <c>a:prstShdw</c>, <c>a:reflection</c>).</summary>
    public SlideImageOptions ExtendedEffects(Action<DrawingExtendedEffectsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ExtendedEffectsOptions ??= new DrawingExtendedEffectsOptions();
        configure(ExtendedEffectsOptions);
        return this;
    }

    /// <summary>Configures picture lock flags (<c>a:picLocks</c>).</summary>
    public SlideImageOptions Locks(Action<DrawingElementLocksOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LocksOptions ??= new DrawingElementLocksOptions();
        configure(LocksOptions);
        return this;
    }

    /// <summary>Configures compound line type, cap, join, and optional custom dash pattern on the picture border (<c>a:ln</c>).</summary>
    public SlideImageOptions BorderLineStyle(
        DrawingCompoundLineKind? compound = null,
        DrawingLineCapStyle? cap = null,
        DrawingLineJoinStyle? join = null,
        IReadOnlyList<DrawingCustomDashStop>? customDash = null)
    {
        BorderCompoundKind = compound;
        BorderCapStyle = cap;
        BorderJoinStyle = join;
        BorderCustomDashStops = customDash is { Count: > 0 } ? [.. customDash] : null;
        return this;
    }
}

/// <summary>
/// Fluent builder for configuring connectors (<c>p:cxnSp</c>) including bent/curved presets,
/// glued connection anchors (<c>a:stCxn</c>/<c>a:endCxn</c>), line dash, and head/tail arrowheads.
/// </summary>
public sealed class SlideConnectorBuilder
{
    internal SlideConnectorPreset PresetKind { get; private set; } = SlideConnectorPreset.Straight;
    internal string? CustomPresetNameValue { get; private set; }
    internal string ColorHex { get; private set; } = DocumentFluentPalette.BrandPrimary;
    internal double WidthPtValue { get; private set; } = 1.5;
    internal DrawingLineDashStyle DashStyleValue { get; private set; } = DrawingLineDashStyle.Solid;
    internal DrawingArrowHeadKind HeadArrowKind { get; private set; } = DrawingArrowHeadKind.None;
    internal DrawingArrowSize HeadArrowWidth { get; private set; } = DrawingArrowSize.Medium;
    internal DrawingArrowSize HeadArrowLength { get; private set; } = DrawingArrowSize.Medium;
    internal DrawingArrowHeadKind TailArrowKind { get; private set; } = DrawingArrowHeadKind.Triangle;
    internal DrawingArrowSize TailArrowWidth { get; private set; } = DrawingArrowSize.Medium;
    internal DrawingArrowSize TailArrowLength { get; private set; } = DrawingArrowSize.Medium;
    internal uint? StartShapeId { get; private set; }
    internal int StartSiteIndex { get; private set; }
    internal uint? EndShapeId { get; private set; }
    internal int EndSiteIndex { get; private set; }
    internal DrawingCompoundLineKind? CompoundLineKind { get; private set; }
    internal DrawingLineCapStyle? CapStyleValue { get; private set; }
    internal DrawingLineJoinStyle? JoinStyleValue { get; private set; }
    internal List<DrawingCustomDashStop>? CustomDashStops { get; private set; }

    /// <summary>Selects the connector routing preset (Straight, Bent, Curved).</summary>
    public SlideConnectorBuilder Preset(SlideConnectorPreset preset) { PresetKind = preset; CustomPresetNameValue = null; return this; }

    /// <summary>Selects a specific ECMA-376 connector preset name such as <c>bentConnector3</c> or <c>curvedConnector3</c>.</summary>
    public SlideConnectorBuilder CustomPreset(string presetName)
    {
        CustomPresetNameValue = DrawingPresetGeometryCatalog.NormalizePreset(presetName);
        return this;
    }

    /// <summary>Sets the connector stroke color.</summary>
    public SlideConnectorBuilder Color(string hex) { ColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets the connector line width in points.</summary>
    public SlideConnectorBuilder WidthPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); WidthPtValue = pt; return this; }

    /// <summary>Sets the connector dash style (<c>a:prstDash</c>).</summary>
    public SlideConnectorBuilder DashStyle(DrawingLineDashStyle dash) { DashStyleValue = dash; return this; }

    /// <summary>Configures the start arrowhead (<c>a:headEnd</c>).</summary>
    public SlideConnectorBuilder HeadArrow(
        DrawingArrowHeadKind kind,
        DrawingArrowSize width = DrawingArrowSize.Medium,
        DrawingArrowSize length = DrawingArrowSize.Medium)
    {
        HeadArrowKind = kind;
        HeadArrowWidth = width;
        HeadArrowLength = length;
        return this;
    }

    /// <summary>Configures the end arrowhead (<c>a:tailEnd</c>).</summary>
    public SlideConnectorBuilder TailArrow(
        DrawingArrowHeadKind kind,
        DrawingArrowSize width = DrawingArrowSize.Medium,
        DrawingArrowSize length = DrawingArrowSize.Medium)
    {
        TailArrowKind = kind;
        TailArrowWidth = width;
        TailArrowLength = length;
        return this;
    }

    /// <summary>Glues the connector start point to a target shape ID and connection site index (<c>a:stCxn</c>).</summary>
    public SlideConnectorBuilder ConnectStart(uint shapeId, int connectionSiteIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfZero(shapeId);
        ArgumentOutOfRangeException.ThrowIfNegative(connectionSiteIndex);
        StartShapeId = shapeId;
        StartSiteIndex = connectionSiteIndex;
        return this;
    }

    /// <summary>Glues the connector end point to a target shape ID and connection site index (<c>a:endCxn</c>).</summary>
    public SlideConnectorBuilder ConnectEnd(uint shapeId, int connectionSiteIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfZero(shapeId);
        ArgumentOutOfRangeException.ThrowIfNegative(connectionSiteIndex);
        EndShapeId = shapeId;
        EndSiteIndex = connectionSiteIndex;
        return this;
    }

    /// <summary>Sets the connector compound line type (<c>a:ln/@cmpd</c>).</summary>
    public SlideConnectorBuilder CompoundLine(DrawingCompoundLineKind kind) { CompoundLineKind = kind; return this; }

    /// <summary>Sets the connector line cap ending (<c>a:ln/@cap</c>).</summary>
    public SlideConnectorBuilder CapStyle(DrawingLineCapStyle cap) { CapStyleValue = cap; return this; }

    /// <summary>Sets the connector line join style (<c>a:round</c>/<c>a:bevel</c>/<c>a:miter</c>).</summary>
    public SlideConnectorBuilder JoinStyle(DrawingLineJoinStyle join) { JoinStyleValue = join; return this; }

    /// <summary>Sets a custom dash pattern (<c>a:custDash</c>) on the connector stroke.</summary>
    public SlideConnectorBuilder CustomDash(params DrawingCustomDashStop[] stops)
    {
        ArgumentNullException.ThrowIfNull(stops);
        CustomDashStops = stops.Length == 0 ? null : [.. stops];
        return this;
    }

    internal string ResolvePresetName()
    {
        if (!string.IsNullOrEmpty(CustomPresetNameValue)) return CustomPresetNameValue;
        return PresetKind switch
        {
            SlideConnectorPreset.Bent => "bentConnector3",
            SlideConnectorPreset.Curved => "curvedConnector3",
            _ => "straightConnector1"
        };
    }
}

/// <summary>
/// Fluent builder for presentation slide show properties emitted to <c>ppt/presProps.xml</c> (<c>p:showPr</c>).
/// </summary>
public sealed class PresentationShowPropertiesBuilder
{
    internal PresentationShowType ShowTypeValue { get; private set; } = PresentationShowType.Present;
    internal bool LoopContinuouslyValue { get; private set; }
    internal bool ShowNarrationValue { get; private set; } = true;
    internal bool ShowAnimationValue { get; private set; } = true;
    internal bool UseTimingsValue { get; private set; } = true;
    internal int? SlideRangeStart1Based { get; private set; }
    internal int? SlideRangeEnd1Based { get; private set; }
    internal int? CustomShowIdValue { get; private set; }
    internal string? PenColorHexValue { get; private set; }

    /// <summary>Sets the slide show display mode (Present, Browse, or Kiosk).</summary>
    public PresentationShowPropertiesBuilder ShowType(PresentationShowType showType) { ShowTypeValue = showType; return this; }

    /// <summary>Configures whether the slide show loops continuously until Esc (<c>loop="1"</c>).</summary>
    public PresentationShowPropertiesBuilder LoopContinuously(bool loop = true) { LoopContinuouslyValue = loop; return this; }

    /// <summary>Configures whether recorded narration plays (<c>showNarration</c>).</summary>
    public PresentationShowPropertiesBuilder ShowNarration(bool show = true) { ShowNarrationValue = show; return this; }

    /// <summary>Configures whether slide animations play (<c>showAnimation</c>).</summary>
    public PresentationShowPropertiesBuilder ShowAnimation(bool show = true) { ShowAnimationValue = show; return this; }

    /// <summary>Configures whether slide timings advance slides automatically (<c>useTimings</c>).</summary>
    public PresentationShowPropertiesBuilder UseTimings(bool use = true) { UseTimingsValue = use; return this; }

    /// <summary>Restricts the show to a 1-based inclusive slide range (<c>p:sldRg</c>).</summary>
    public PresentationShowPropertiesBuilder SlideRange(int startSlide1Based, int endSlide1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startSlide1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endSlide1Based, startSlide1Based);
        SlideRangeStart1Based = startSlide1Based;
        SlideRangeEnd1Based = endSlide1Based;
        CustomShowIdValue = null;
        return this;
    }

    /// <summary>Restricts the show to a named custom show ID (<c>p:custShow</c>).</summary>
    public PresentationShowPropertiesBuilder CustomShowId(int id)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        CustomShowIdValue = id;
        SlideRangeStart1Based = null;
        SlideRangeEnd1Based = null;
        return this;
    }

    /// <summary>Sets the slide show laser/pen color (<c>p:penClr</c>).</summary>
    public PresentationShowPropertiesBuilder PenColor(string hex)
    {
        PenColorHexValue = DocumentColor.NormalizeHex(hex);
        return this;
    }
}

internal sealed record SlideGradientFillSpec(
    IReadOnlyList<(double PositionPercent, string ColorHex)> Stops,
    double AngleDegrees);

internal sealed record SlidePatternFillSpec(
    string PresetPattern,
    string ForegroundHex,
    string BackgroundHex);

internal sealed record SlideShapeLineSpec(
    DrawingLineDashStyle DashStyle = DrawingLineDashStyle.Solid,
    DrawingLineCapStyle CapStyle = DrawingLineCapStyle.Flat,
    DrawingLineJoinStyle JoinStyle = DrawingLineJoinStyle.Round,
    DrawingArrowHeadKind HeadArrow = DrawingArrowHeadKind.None,
    DrawingArrowSize HeadArrowWidth = DrawingArrowSize.Medium,
    DrawingArrowSize HeadArrowLength = DrawingArrowSize.Medium,
    DrawingArrowHeadKind TailArrow = DrawingArrowHeadKind.None,
    DrawingArrowSize TailArrowWidth = DrawingArrowSize.Medium,
    DrawingArrowSize TailArrowLength = DrawingArrowSize.Medium,
    DrawingCompoundLineKind? CompoundKind = null,
    IReadOnlyList<DrawingCustomDashStop>? CustomDashStops = null);

internal sealed record SlideCommentModel(
    string Author,
    string Initials,
    string Text,
    double XInches,
    double YInches,
    DateTime CreatedUtc);

internal sealed record SlideModernCommentModel(
    string Id,
    string Author,
    string Initials,
    string Text,
    DateTime CreatedUtc,
    string? ParentCommentId,
    string Status,
    double XInches,
    double YInches);

internal sealed record PresentationSectionModel(
    string Name,
    IReadOnlyList<int> SlideNumbers1Based);

internal sealed record PresentationCustomShowModel(
    string Name,
    int Id,
    IReadOnlyList<int> SlideNumbers1Based);

internal sealed record SlideTagModel(string Name, string Value);

internal sealed record SlideAnimationModel(
    uint? ExplicitTargetShapeId,
    int? TargetElementIndex,
    SlideAnimationEffect Effect,
    SlideAnimationTrigger Trigger,
    int DurationMs,
    int DelayMs,
    string? MotionPath = null,
    uint? InteractiveTriggerShapeId = null,
    string? RepeatCount = null,
    bool AutoReverse = false,
    bool Rewind = false);

internal sealed record SlideMediaModel(
    bool IsVideo,
    byte[] MediaBytes,
    string FileName,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    byte[]? PosterImageBytes) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record PresentationHandoutMasterOptions(
    string? HeaderText,
    string? FooterText);
