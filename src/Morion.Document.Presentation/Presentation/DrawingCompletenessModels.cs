using System;
using System.Collections.Generic;

namespace Morion.Document.Presentation;

/// <summary>DrawingML picture tile flip modes (<c>a:tile/@flip</c>).</summary>
public enum DrawingTileFlipMode
{
    /// <summary>Do not flip tiles (<c>none</c>).</summary>
    None = 0,
    /// <summary>Flip tiles horizontally (<c>x</c>).</summary>
    Horizontal = 1,
    /// <summary>Flip tiles vertically (<c>y</c>).</summary>
    Vertical = 2,
    /// <summary>Flip tiles both horizontally and vertically (<c>xy</c>).</summary>
    HorizontalAndVertical = 3
}

/// <summary>DrawingML 9-point rectangle alignment anchors (<c>a:tile/@algn</c>, <c>a:reflection/@algn</c>).</summary>
public enum DrawingRectangleAlignment
{
    /// <summary>Top-left (<c>tl</c>).</summary>
    TopLeft = 0,
    /// <summary>Top-center (<c>t</c>).</summary>
    Top = 1,
    /// <summary>Top-right (<c>tr</c>).</summary>
    TopRight = 2,
    /// <summary>Middle-left (<c>l</c>).</summary>
    Left = 3,
    /// <summary>Center (<c>ctr</c>).</summary>
    Center = 4,
    /// <summary>Middle-right (<c>r</c>).</summary>
    Right = 5,
    /// <summary>Bottom-left (<c>bl</c>).</summary>
    BottomLeft = 6,
    /// <summary>Bottom-center (<c>b</c>).</summary>
    Bottom = 7,
    /// <summary>Bottom-right (<c>br</c>).</summary>
    BottomRight = 8
}

/// <summary>
/// Fluent builder for picture tiling (<c>a:tile</c>) inside <c>p:blipFill</c> or <c>a:blipFill</c>.
/// </summary>
public sealed class DrawingPictureTileOptions
{
    internal long OffsetXEmu { get; private set; }
    internal long OffsetYEmu { get; private set; }
    internal double ScaleXPercentValue { get; private set; } = 100.0;
    internal double ScaleYPercentValue { get; private set; } = 100.0;
    internal DrawingTileFlipMode FlipValue { get; private set; } = DrawingTileFlipMode.None;
    internal DrawingRectangleAlignment AlignmentValue { get; private set; } = DrawingRectangleAlignment.TopLeft;

    /// <summary>Sets horizontal and vertical tile offsets in inches (<c>tx</c>, <c>ty</c>).</summary>
    public DrawingPictureTileOptions OffsetInches(double xInches, double yInches)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        OffsetXEmu = OoxmlUnits.InchesToEmu(xInches);
        OffsetYEmu = OoxmlUnits.InchesToEmu(yInches);
        return this;
    }

    /// <summary>Sets horizontal and vertical tile scale percentages (<c>sx</c>, <c>sy</c>).</summary>
    public DrawingPictureTileOptions ScalePercent(double scaleXPercent, double scaleYPercent)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(scaleXPercent);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(scaleYPercent);
        ScaleXPercentValue = scaleXPercent;
        ScaleYPercentValue = scaleYPercent;
        return this;
    }

    /// <summary>Sets the tile mirror flip mode (<c>flip</c>).</summary>
    public DrawingPictureTileOptions Flip(DrawingTileFlipMode mode) { FlipValue = mode; return this; }

    /// <summary>Sets the tile alignment anchor (<c>algn</c>).</summary>
    public DrawingPictureTileOptions Alignment(DrawingRectangleAlignment align) { AlignmentValue = align; return this; }
}

/// <summary>
/// Fluent builder for DrawingML image color transforms emitted inside <c>a:blip</c>:
/// <c>a:biLevel</c>, <c>a:grayscl</c>, <c>a:lum</c>, <c>a:duotone</c>, and <c>a:clrChange</c>.
/// </summary>
public sealed class DrawingImageColorTransforms
{
    internal double? BiLevelThresholdPercentValue { get; private set; }
    internal bool GrayscaleValue { get; private set; }
    internal double? BrightnessPercentValue { get; private set; }
    internal double? ContrastPercentValue { get; private set; }
    internal string? DuotoneColor1Hex { get; private set; }
    internal string? DuotoneColor2Hex { get; private set; }
    internal string? ColorChangeFromHex { get; private set; }
    internal string? ColorChangeToHex { get; private set; }
    internal bool ColorChangeUseAlpha { get; private set; }

    internal bool HasAnyTransform =>
        BiLevelThresholdPercentValue.HasValue ||
        GrayscaleValue ||
        BrightnessPercentValue.HasValue ||
        ContrastPercentValue.HasValue ||
        (!string.IsNullOrEmpty(DuotoneColor1Hex) && !string.IsNullOrEmpty(DuotoneColor2Hex)) ||
        (!string.IsNullOrEmpty(ColorChangeFromHex) && !string.IsNullOrEmpty(ColorChangeToHex));

    /// <summary>Applies a black-and-white bi-level threshold (<c>a:biLevel/@thresh</c>, 0..100%).</summary>
    public DrawingImageColorTransforms BiLevel(double thresholdPercent = 50.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(thresholdPercent);
        BiLevelThresholdPercentValue = Math.Clamp(thresholdPercent, 0.0, 100.0);
        return this;
    }

    /// <summary>Applies grayscale conversion (<c>a:grayscl</c>).</summary>
    public DrawingImageColorTransforms Grayscale(bool enabled = true) { GrayscaleValue = enabled; return this; }

    /// <summary>Applies brightness and contrast adjustments (<c>a:lum/@bright</c>, <c>@contrast</c>, -100..100%).</summary>
    public DrawingImageColorTransforms Luminance(double brightnessPercent, double contrastPercent)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(brightnessPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(contrastPercent);
        BrightnessPercentValue = Math.Clamp(brightnessPercent, -100.0, 100.0);
        ContrastPercentValue = Math.Clamp(contrastPercent, -100.0, 100.0);
        return this;
    }

    /// <summary>Applies a two-color duotone tint (<c>a:duotone</c>).</summary>
    public DrawingImageColorTransforms Duotone(string darkColorHex, string lightColorHex)
    {
        DuotoneColor1Hex = DocumentColor.NormalizeHex(darkColorHex);
        DuotoneColor2Hex = DocumentColor.NormalizeHex(lightColorHex);
        return this;
    }

    /// <summary>Replaces one color with another (<c>a:clrChange</c>).</summary>
    public DrawingImageColorTransforms ColorChange(string fromColorHex, string toColorHex, bool useAlpha = false)
    {
        ColorChangeFromHex = DocumentColor.NormalizeHex(fromColorHex);
        ColorChangeToHex = DocumentColor.NormalizeHex(toColorHex);
        ColorChangeUseAlpha = useAlpha;
        return this;
    }
}

/// <summary>
/// ECMA-376 preset shadow styles (<c>a:prstShdw/@prst</c>, <c>shdw1</c>..<c>shdw20</c>).
/// </summary>
public enum DrawingPresetShadowKind
{
    /// <summary>Top-left drop shadow (<c>shdw1</c>).</summary>
    TopLeftDropShadow = 1,
    /// <summary>Top-right drop shadow (<c>shdw2</c>).</summary>
    TopRightDropShadow = 2,
    /// <summary>Back-left perspective shadow (<c>shdw3</c>).</summary>
    BackLeftPerspectiveShadow = 3,
    /// <summary>Back-right perspective shadow (<c>shdw4</c>).</summary>
    BackRightPerspectiveShadow = 4,
    /// <summary>Bottom-left drop shadow (<c>shdw5</c>).</summary>
    BottomLeftDropShadow = 5,
    /// <summary>Bottom-right drop shadow (<c>shdw6</c>).</summary>
    BottomRightDropShadow = 6,
    /// <summary>Front-left perspective shadow (<c>shdw7</c>).</summary>
    FrontLeftPerspectiveShadow = 7,
    /// <summary>Front-right perspective shadow (<c>shdw8</c>).</summary>
    FrontRightPerspectiveShadow = 8,
    /// <summary>Top-left small drop shadow (<c>shdw9</c>).</summary>
    TopLeftSmallDropShadow = 9,
    /// <summary>Top-left large drop shadow (<c>shdw10</c>).</summary>
    TopLeftLargeDropShadow = 10,
    /// <summary>Back-left long perspective shadow (<c>shdw11</c>).</summary>
    BackLeftLongPerspectiveShadow = 11,
    /// <summary>Back-right long perspective shadow (<c>shdw12</c>).</summary>
    BackRightLongPerspectiveShadow = 12,
    /// <summary>Top-left double drop shadow (<c>shdw13</c>).</summary>
    TopLeftDoubleDropShadow = 13,
    /// <summary>Bottom-right small drop shadow (<c>shdw14</c>).</summary>
    BottomRightSmallDropShadow = 14,
    /// <summary>Front-left long perspective shadow (<c>shdw15</c>).</summary>
    FrontLeftLongPerspectiveShadow = 15,
    /// <summary>Front-right long perspective shadow (<c>shdw16</c>).</summary>
    FrontRightLongPerspectiveShadow = 16,
    /// <summary>3D outer box shadow (<c>shdw17</c>).</summary>
    ThreeDimensionalOuterBoxShadow = 17,
    /// <summary>3D inner box shadow (<c>shdw18</c>).</summary>
    ThreeDimensionalInnerBoxShadow = 18,
    /// <summary>Back-center perspective shadow (<c>shdw19</c>).</summary>
    BackCenterPerspectiveShadow = 19,
    /// <summary>Front-bottom shadow (<c>shdw20</c>).</summary>
    FrontBottomShadow = 20
}

/// <summary>
/// Fluent builder for extended DrawingML shape/picture effects (<c>a:innerShdw</c>, <c>a:prstShdw</c>, <c>a:reflection</c>).
/// </summary>
public sealed class DrawingExtendedEffectsOptions
{
    internal (double BlurPt, double DistancePt, double DirectionDeg, string ColorHex, double AlphaPct)? InnerShadowSpec { get; private set; }
    internal (DrawingPresetShadowKind Preset, double DistancePt, double DirectionDeg, string ColorHex, double AlphaPct)? PresetShadowSpec { get; private set; }
    internal (double BlurPt, double StartAlphaPct, double EndAlphaPct, double EndPosPct, double DistancePt, double DirectionDeg, DrawingRectangleAlignment Align)? ReflectionSpec { get; private set; }

    internal bool HasAny => InnerShadowSpec.HasValue || PresetShadowSpec.HasValue || ReflectionSpec.HasValue;

    /// <summary>Configures an inner shadow (<c>a:innerShdw</c>).</summary>
    public DrawingExtendedEffectsOptions InnerShadow(
        double blurRadiusPt = 5.0,
        double distancePt = 3.0,
        double directionDegrees = 45.0,
        string colorHex = "000000",
        double alphaPercent = 50.0)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(blurRadiusPt);
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(distancePt);
        PresentationTypographyHelper.ThrowIfNotFinite(directionDegrees);
        PresentationTypographyHelper.ThrowIfNotFinite(alphaPercent);
        InnerShadowSpec = (blurRadiusPt, distancePt, directionDegrees, DocumentColor.NormalizeHex(colorHex), Math.Clamp(alphaPercent, 0.0, 100.0));
        return this;
    }

    /// <summary>Configures a preset shadow (<c>a:prstShdw</c>).</summary>
    public DrawingExtendedEffectsOptions PresetShadow(
        DrawingPresetShadowKind preset = DrawingPresetShadowKind.TopLeftDropShadow,
        double distancePt = 3.0,
        double directionDegrees = 45.0,
        string colorHex = "000000",
        double alphaPercent = 50.0)
    {
        if (!Enum.IsDefined(preset)) throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported preset shadow kind.");
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(distancePt);
        PresentationTypographyHelper.ThrowIfNotFinite(directionDegrees);
        PresentationTypographyHelper.ThrowIfNotFinite(alphaPercent);
        PresetShadowSpec = (preset, distancePt, directionDegrees, DocumentColor.NormalizeHex(colorHex), Math.Clamp(alphaPercent, 0.0, 100.0));
        return this;
    }

    /// <summary>Configures a reflection effect (<c>a:reflection</c>).</summary>
    public DrawingExtendedEffectsOptions Reflection(
        double blurRadiusPt = 0.5,
        double startAlphaPercent = 50.0,
        double endAlphaPercent = 0.3,
        double endPosPercent = 55.0,
        double distancePt = 0.0,
        double directionDegrees = 90.0,
        DrawingRectangleAlignment alignment = DrawingRectangleAlignment.BottomLeft)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(blurRadiusPt);
        PresentationTypographyHelper.ThrowIfNotFinite(startAlphaPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(endAlphaPercent);
        PresentationTypographyHelper.ThrowIfNotFinite(endPosPercent);
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(distancePt);
        PresentationTypographyHelper.ThrowIfNotFinite(directionDegrees);
        ReflectionSpec = (
            blurRadiusPt,
            Math.Clamp(startAlphaPercent, 0.0, 100.0),
            Math.Clamp(endAlphaPercent, 0.0, 100.0),
            Math.Clamp(endPosPercent, 0.0, 100.0),
            distancePt,
            directionDegrees,
            alignment);
        return this;
    }
}

/// <summary>DrawingML compound line styles mapped to <c>a:ln/@cmpd</c>.</summary>
public enum DrawingCompoundLineKind
{
    /// <summary>Single line (<c>sng</c>).</summary>
    Single = 0,
    /// <summary>Double equal-width lines (<c>dbl</c>).</summary>
    Double = 1,
    /// <summary>Thick outer, thin inner (<c>thickThin</c>).</summary>
    ThickThin = 2,
    /// <summary>Thin outer, thick inner (<c>thinThick</c>).</summary>
    ThinThick = 3,
    /// <summary>Triple line (<c>tri</c>).</summary>
    Triple = 4
}

/// <summary>Custom dash stop (<c>a:custDash/a:ds</c>) defined in percentage of line width.</summary>
public sealed record DrawingCustomDashStop(double DashLengthPercent, double SpaceLengthPercent);

/// <summary>
/// Fluent builder for DrawingML element locks (<c>a:spLocks</c>, <c>a:picLocks</c>, <c>a:grpSpLocks</c>, <c>a:graphicFrameLocks</c>).
/// </summary>
public sealed class DrawingElementLocksOptions
{
    internal bool NoGroupValue { get; private set; }
    internal bool NoUngroupValue { get; private set; }
    internal bool NoSelectValue { get; private set; }
    internal bool NoRotateValue { get; private set; }
    internal bool NoChangeAspectValue { get; private set; }
    internal bool NoMoveValue { get; private set; }
    internal bool NoResizeValue { get; private set; }
    internal bool NoEditPointsValue { get; private set; }
    internal bool NoAdjustHandlesValue { get; private set; }
    internal bool NoChangeArrowheadsValue { get; private set; }
    internal bool NoChangeShapeTypeValue { get; private set; }
    internal bool NoTextEditValue { get; private set; }
    internal bool NoCropValue { get; private set; }
    internal bool NoDrilldownValue { get; private set; }

    internal bool HasAny =>
        NoGroupValue || NoUngroupValue || NoSelectValue || NoRotateValue || NoChangeAspectValue ||
        NoMoveValue || NoResizeValue || NoEditPointsValue || NoAdjustHandlesValue || NoChangeArrowheadsValue ||
        NoChangeShapeTypeValue || NoTextEditValue || NoCropValue || NoDrilldownValue;

    /// <summary>Disallows grouping (<c>noGrp="1"</c>).</summary>
    public DrawingElementLocksOptions NoGroup(bool value = true) { NoGroupValue = value; return this; }
    /// <summary>Disallows ungrouping on group shapes (<c>noUngrp="1"</c>).</summary>
    public DrawingElementLocksOptions NoUngroup(bool value = true) { NoUngroupValue = value; return this; }
    /// <summary>Disallows selecting (<c>noSelect="1"</c>).</summary>
    public DrawingElementLocksOptions NoSelect(bool value = true) { NoSelectValue = value; return this; }
    /// <summary>Disallows rotation (<c>noRot="1"</c>).</summary>
    public DrawingElementLocksOptions NoRotate(bool value = true) { NoRotateValue = value; return this; }
    /// <summary>Locks aspect ratio (<c>noChangeAspect="1"</c>).</summary>
    public DrawingElementLocksOptions NoChangeAspect(bool value = true) { NoChangeAspectValue = value; return this; }
    /// <summary>Disallows moving (<c>noMove="1"</c>).</summary>
    public DrawingElementLocksOptions NoMove(bool value = true) { NoMoveValue = value; return this; }
    /// <summary>Disallows resizing (<c>noResize="1"</c>).</summary>
    public DrawingElementLocksOptions NoResize(bool value = true) { NoResizeValue = value; return this; }
    /// <summary>Disallows editing shape vertices (<c>noEditPoints="1"</c>).</summary>
    public DrawingElementLocksOptions NoEditPoints(bool value = true) { NoEditPointsValue = value; return this; }
    /// <summary>Disallows dragging adjustment handles (<c>noAdjustHandles="1"</c>).</summary>
    public DrawingElementLocksOptions NoAdjustHandles(bool value = true) { NoAdjustHandlesValue = value; return this; }
    /// <summary>Disallows changing arrowheads (<c>noChangeArrowheads="1"</c>).</summary>
    public DrawingElementLocksOptions NoChangeArrowheads(bool value = true) { NoChangeArrowheadsValue = value; return this; }
    /// <summary>Disallows changing geometry preset (<c>noChangeShapeType="1"</c>).</summary>
    public DrawingElementLocksOptions NoChangeShapeType(bool value = true) { NoChangeShapeTypeValue = value; return this; }
    /// <summary>Disallows text editing on shapes (<c>noTextEdit="1"</c>).</summary>
    public DrawingElementLocksOptions NoTextEdit(bool value = true) { NoTextEditValue = value; return this; }
    /// <summary>Disallows cropping on pictures (<c>noCrop="1"</c>).</summary>
    public DrawingElementLocksOptions NoCrop(bool value = true) { NoCropValue = value; return this; }
    /// <summary>Disallows drilling down into graphic frames (<c>noDrilldown="1"</c>).</summary>
    public DrawingElementLocksOptions NoDrilldown(bool value = true) { NoDrilldownValue = value; return this; }
}

/// <summary>
/// Fluent builder for extended DrawingML text body properties on <c>a:bodyPr</c>:
/// <c>numCol</c>, <c>spcCol</c>, <c>rot</c>, <c>fromWordArt</c>, and <c>upright</c>.
/// </summary>
public sealed class DrawingTextBodyLayoutOptions
{
    internal int? ColumnCountValue { get; private set; }
    internal double? ColumnSpacingInchesValue { get; private set; }
    internal double? TextRotationDegreesValue { get; private set; }
    internal bool? FromWordArtValue { get; private set; }
    internal bool? UprightValue { get; private set; }

    internal bool HasAny =>
        ColumnCountValue.HasValue || ColumnSpacingInchesValue.HasValue ||
        TextRotationDegreesValue.HasValue || FromWordArtValue.HasValue || UprightValue.HasValue;

    /// <summary>Sets the number of text columns (<c>a:bodyPr/@numCol</c>, 1..16) and optional column spacing in inches (<c>@spcCol</c>).</summary>
    public DrawingTextBodyLayoutOptions Columns(int columnCount, double? spacingInches = null)
    {
        if (columnCount is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(columnCount), columnCount, "Column count must be between 1 and 16.");
        if (spacingInches.HasValue) PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(spacingInches.Value);
        ColumnCountValue = columnCount;
        ColumnSpacingInchesValue = spacingInches;
        return this;
    }

    /// <summary>Sets text body rotation in degrees independent of shape rotation (<c>a:bodyPr/@rot</c>).</summary>
    public DrawingTextBodyLayoutOptions TextRotation(double degrees)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(degrees);
        TextRotationDegreesValue = degrees;
        return this;
    }

    /// <summary>Marks text as originating from WordArt (<c>a:bodyPr/@fromWordArt</c>).</summary>
    public DrawingTextBodyLayoutOptions FromWordArt(bool enable = true) { FromWordArtValue = enable; return this; }

    /// <summary>Keeps text upright regardless of shape rotation (<c>a:bodyPr/@upright</c>).</summary>
    public DrawingTextBodyLayoutOptions Upright(bool enable = true) { UprightValue = enable; return this; }
}

/// <summary>DrawingML paragraph tab stop alignment (<c>a:tab/@algn</c>).</summary>
public enum DrawingTabAlignment
{
    /// <summary>Left-aligned tab (<c>l</c>).</summary>
    Left = 0,
    /// <summary>Center-aligned tab (<c>ctr</c>).</summary>
    Center = 1,
    /// <summary>Right-aligned tab (<c>r</c>).</summary>
    Right = 2,
    /// <summary>Decimal-aligned tab (<c>dec</c>).</summary>
    Decimal = 3
}

/// <summary>DrawingML paragraph tab stop (<c>a:tabLst/a:tab</c>).</summary>
public sealed record DrawingTabStop(double PositionInches, DrawingTabAlignment Alignment = DrawingTabAlignment.Left);

/// <summary>DrawingML run capitalization styles (<c>a:rPr/@cap</c>).</summary>
public enum DrawingTextCaps
{
    /// <summary>Normal mixed case (<c>none</c>).</summary>
    None = 0,
    /// <summary>Small caps (<c>small</c>).</summary>
    Small = 1,
    /// <summary>All caps (<c>all</c>).</summary>
    All = 2
}

/// <summary>
/// Extra run formatting properties on <c>a:rPr</c>: <c>a:highlight</c>, <c>cap</c>, <c>spc</c>, <c>a:uLn</c>, and <c>a:uFill</c>.
/// </summary>
public sealed class DrawingRunExtraFormatting
{
    internal string? HighlightColorHex { get; set; }
    internal DrawingTextCaps? Capitalization { get; set; }
    internal double? CharacterSpacingPt { get; set; }
    internal string? UnderlineLineColorHex { get; set; }
    internal double? UnderlineLineWidthPt { get; set; }
    internal string? UnderlineFillColorHex { get; set; }

    internal bool HasAny =>
        !string.IsNullOrEmpty(HighlightColorHex) ||
        Capitalization.HasValue ||
        CharacterSpacingPt.HasValue ||
        !string.IsNullOrEmpty(UnderlineLineColorHex) ||
        !string.IsNullOrEmpty(UnderlineFillColorHex);
}

/// <summary>
/// Fluent builder for an additional theme color scheme (<c>a:extraClrSchemeLst/a:extraClrScheme</c>) on <c>ThemePart</c>.
/// </summary>
public sealed class DrawingThemeExtraColorScheme
{
    internal string NameValue { get; private set; } = "ExtraScheme";
    internal Dictionary<string, string> Slots { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sets the extra color scheme display name.</summary>
    public DrawingThemeExtraColorScheme Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        NameValue = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        return this;
    }

    /// <summary>Sets any of the 12 standard DrawingML color scheme slots (<c>dk1</c>..<c>folHlink</c>).</summary>
    public DrawingThemeExtraColorScheme Color(string slotName, string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotName);
        Slots[slotName.Trim()] = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Sets the primary accent color (<c>accent1</c>).</summary>
    public DrawingThemeExtraColorScheme PrimaryColor(string hex) => Color("accent1", hex);

    /// <summary>Sets the secondary accent color (<c>accent2</c>).</summary>
    public DrawingThemeExtraColorScheme AccentColor(string hex) => Color("accent2", hex);
}

/// <summary>
/// Fluent builder for <c>a:objectDefaults</c> (<c>a:spDef</c>, <c>a:lnDef</c>, <c>a:txDef</c>) on <c>ThemePart</c>.
/// </summary>
public sealed class DrawingThemeObjectDefaultsOptions
{
    internal string? ShapeFillHex { get; private set; }
    internal string? ShapeStrokeHex { get; private set; }
    internal double ShapeStrokeWidthPt { get; private set; } = 1.0;
    internal string? LineStrokeHex { get; private set; }
    internal double LineStrokeWidthPt { get; private set; } = 1.0;
    internal string? TextColorHex { get; private set; }
    internal double? TextFontSizePt { get; private set; }

    internal bool HasShapeDefault => !string.IsNullOrEmpty(ShapeFillHex) || !string.IsNullOrEmpty(ShapeStrokeHex);
    internal bool HasLineDefault => !string.IsNullOrEmpty(LineStrokeHex);
    internal bool HasTextDefault => !string.IsNullOrEmpty(TextColorHex) || TextFontSizePt.HasValue;
    internal bool HasAny => HasShapeDefault || HasLineDefault || HasTextDefault;

    /// <summary>Configures default shape styling (<c>a:spDef</c>).</summary>
    public DrawingThemeObjectDefaultsOptions ShapeDefault(string? fillHex = null, string? strokeHex = null, double strokeWidthPt = 1.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(strokeWidthPt);
        if (!string.IsNullOrWhiteSpace(fillHex)) ShapeFillHex = DocumentColor.NormalizeHex(fillHex);
        if (!string.IsNullOrWhiteSpace(strokeHex)) ShapeStrokeHex = DocumentColor.NormalizeHex(strokeHex);
        ShapeStrokeWidthPt = Math.Max(0.25, strokeWidthPt);
        return this;
    }

    /// <summary>Configures default line styling (<c>a:lnDef</c>).</summary>
    public DrawingThemeObjectDefaultsOptions LineDefault(string strokeHex, double strokeWidthPt = 1.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(strokeWidthPt);
        LineStrokeHex = DocumentColor.NormalizeHex(strokeHex);
        LineStrokeWidthPt = Math.Max(0.25, strokeWidthPt);
        return this;
    }

    /// <summary>Configures default text styling (<c>a:txDef</c>).</summary>
    public DrawingThemeObjectDefaultsOptions TextDefault(string? colorHex = null, double? fontSizePt = null)
    {
        if (!string.IsNullOrWhiteSpace(colorHex)) TextColorHex = DocumentColor.NormalizeHex(colorHex);
        if (fontSizePt.HasValue)
        {
            PresentationTypographyHelper.ThrowIfNotFinitePositive(fontSizePt.Value);
            TextFontSizePt = fontSizePt.Value;
        }

        return this;
    }
}
