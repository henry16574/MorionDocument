using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Presentation;

/// <summary>
/// Style slot for an embedded presentation font (<c>p:embeddedFont</c>).
/// </summary>
public enum SlideEmbeddedFontStyle
{
    /// <summary>Regular weight and upright style (<c>p:regular</c>).</summary>
    Regular = 0,

    /// <summary>Bold weight (<c>p:bold</c>).</summary>
    Bold = 1,

    /// <summary>Italic style (<c>p:italic</c>).</summary>
    Italic = 2,

    /// <summary>Bold italic style (<c>p:boldItalic</c>).</summary>
    BoldItalic = 3
}

/// <summary>
/// Definition of a placeholder slot (<c>p:ph</c>) authored on a custom <c>slideLayout</c> or <c>slideMaster</c>.
/// </summary>
public sealed record SlidePlaceholderDefinition(
    string PlaceholderType,
    string? PlaceholderIndex,
    string Name,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    double? DefaultFontSizePt = null,
    string? DefaultTextColorHex = null);

/// <summary>
/// Fluent builder for a custom PresentationML <c>slideLayout</c> containing named placeholder slots.
/// </summary>
public sealed class CustomSlideLayoutBuilder
{
    internal string LayoutName { get; private set; } = "Custom Layout";
    internal string LayoutTypeCode { get; private set; } = "obj";
    internal string? BackgroundColorHex { get; private set; }
    internal List<SlidePlaceholderDefinition> Placeholders { get; } = [];

    /// <summary>Sets the display name (<c>p:cSld/@name</c>) of the custom slide layout.</summary>
    public CustomSlideLayoutBuilder Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        LayoutName = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        return this;
    }

    /// <summary>Sets the ECMA-376 layout type code (<c>p:sldLayout/@type</c>, e.g., <c>title</c>, <c>obj</c>, <c>twoObj</c>, <c>blank</c>).</summary>
    public CustomSlideLayoutBuilder LayoutType(string typeCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeCode);
        LayoutTypeCode = typeCode.Trim();
        return this;
    }

    /// <summary>Sets a solid background color on this custom layout (<c>p:bg</c>).</summary>
    public CustomSlideLayoutBuilder BackgroundColor(string hex)
    {
        BackgroundColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Adds a placeholder shape (<c>p:ph</c>) to this custom layout.</summary>
    public CustomSlideLayoutBuilder AddPlaceholder(
        string placeholderType,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        string? placeholderIndex = null,
        string? name = null,
        double? defaultFontSizePt = null,
        string? defaultTextColorHex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderType);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        if (defaultFontSizePt.HasValue) PresentationTypographyHelper.ThrowIfNotFinitePositive(defaultFontSizePt.Value);

        string resolvedName = string.IsNullOrWhiteSpace(name)
            ? $"Placeholder {Placeholders.Count + 1}"
            : OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        string? normColor = string.IsNullOrWhiteSpace(defaultTextColorHex)
            ? null
            : DocumentColor.NormalizeHex(defaultTextColorHex);

        Placeholders.Add(new SlidePlaceholderDefinition(
            placeholderType.Trim(),
            string.IsNullOrWhiteSpace(placeholderIndex) ? null : placeholderIndex.Trim(),
            resolvedName,
            xInches,
            yInches,
            wInches,
            hInches,
            defaultFontSizePt,
            normColor));
        return this;
    }
}

/// <summary>
/// Fluent builder for customizing the deck's <c>slideMaster</c> background, placeholders, 9-level text styles, and custom layouts.
/// </summary>
public sealed class CustomSlideMasterBuilder
{
    internal string MasterName { get; private set; } = "Custom Master";
    internal string? BackgroundColorHex { get; private set; }
    internal double TitleFontSizePtValue { get; private set; } = 32.0;
    internal double BodyLevel1FontSizePtValue { get; private set; } = 18.0;
    internal List<SlidePlaceholderDefinition> MasterPlaceholders { get; } = [];
    internal List<CustomSlideLayoutBuilder> CustomLayouts { get; } = [];

    /// <summary>Sets the display name of the slide master.</summary>
    public CustomSlideMasterBuilder Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        MasterName = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        return this;
    }

    /// <summary>Sets a solid background fill color on the slide master.</summary>
    public CustomSlideMasterBuilder BackgroundColor(string hex)
    {
        BackgroundColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Sets the base title style font size in points (<c>p:titleStyle/a:lvl1pPr</c>).</summary>
    public CustomSlideMasterBuilder TitleFontSizePt(double pt)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(pt);
        TitleFontSizePtValue = pt;
        return this;
    }

    /// <summary>Sets the level-1 body style font size in points (<c>p:bodyStyle/a:lvl1pPr</c>); levels 2–9 scale down cleanly.</summary>
    public CustomSlideMasterBuilder BodyFontSizePt(double pt)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(pt);
        BodyLevel1FontSizePtValue = pt;
        return this;
    }

    /// <summary>Adds a master-level placeholder shape inherited by layouts and slides.</summary>
    public CustomSlideMasterBuilder AddPlaceholder(
        string placeholderType,
        double xInches,
        double yInches,
        double wInches,
        double hInches,
        string? placeholderIndex = null,
        string? name = null,
        double? defaultFontSizePt = null,
        string? defaultTextColorHex = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderType);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(wInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(hInches);
        if (defaultFontSizePt.HasValue) PresentationTypographyHelper.ThrowIfNotFinitePositive(defaultFontSizePt.Value);

        MasterPlaceholders.Add(new SlidePlaceholderDefinition(
            placeholderType.Trim(),
            string.IsNullOrWhiteSpace(placeholderIndex) ? null : placeholderIndex.Trim(),
            string.IsNullOrWhiteSpace(name) ? $"Master Placeholder {MasterPlaceholders.Count + 1}" : OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim()),
            xInches,
            yInches,
            wInches,
            hInches,
            defaultFontSizePt,
            string.IsNullOrWhiteSpace(defaultTextColorHex) ? null : DocumentColor.NormalizeHex(defaultTextColorHex)));
        return this;
    }

    /// <summary>Appends a custom slide layout under this master (accessible via 1-based layout index after the 5 standard layouts).</summary>
    public CustomSlideMasterBuilder AddLayout(Action<CustomSlideLayoutBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var layout = new CustomSlideLayoutBuilder();
        configure(layout);
        CustomLayouts.Add(layout);
        return this;
    }
}

/// <summary>
/// Fluent builder for per-slide <c>ThemeOverridePart</c> (<c>ppt/theme/themeOverrideN.xml</c> <c>a:themeOverride</c>)
/// overriding color scheme slots and/or major/minor fonts without altering the presentation master theme.
/// </summary>
public sealed class SlideThemeOverrideBuilder
{
    internal string SchemeNameValue { get; private set; } = "SlideThemeOverride";
    internal Dictionary<string, string> ColorSlots { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal string? MajorFontName { get; private set; }
    internal string? MinorFontName { get; private set; }
    internal string? EastAsiaFontName { get; private set; }

    internal bool HasColorOverrides => ColorSlots.Count > 0;
    internal bool HasFontOverrides =>
        !string.IsNullOrWhiteSpace(MajorFontName) ||
        !string.IsNullOrWhiteSpace(MinorFontName) ||
        !string.IsNullOrWhiteSpace(EastAsiaFontName);

    /// <summary>Sets the display name of the overridden color/font scheme.</summary>
    public SlideThemeOverrideBuilder Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        SchemeNameValue = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        return this;
    }

    /// <summary>Overrides a specific DrawingML theme color slot (<c>dk1</c>, <c>lt1</c>, <c>dk2</c>, <c>lt2</c>, <c>accent1</c>–<c>accent6</c>, <c>hlink</c>, <c>folHlink</c>).</summary>
    public SlideThemeOverrideBuilder Color(string slotName, string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotName);
        ColorSlots[slotName.Trim()] = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Overrides the primary accent slot (<c>accent1</c>).</summary>
    public SlideThemeOverrideBuilder PrimaryColor(string hex) => Color("accent1", hex);

    /// <summary>Overrides the secondary accent slot (<c>accent2</c>).</summary>
    public SlideThemeOverrideBuilder AccentColor(string hex) => Color("accent2", hex);

    /// <summary>Overrides the light canvas slot (<c>lt1</c> and <c>lt2</c>).</summary>
    public SlideThemeOverrideBuilder BackgroundColor(string hex)
    {
        string norm = DocumentColor.NormalizeHex(hex);
        ColorSlots["lt1"] = norm;
        ColorSlots["lt2"] = norm;
        return this;
    }

    /// <summary>Overrides the primary dark text slot (<c>dk1</c>).</summary>
    public SlideThemeOverrideBuilder TextColor(string hex) => Color("dk1", hex);

    /// <summary>Overrides the major/heading typeface (<c>a:majorFont</c>).</summary>
    public SlideThemeOverrideBuilder HeadingFont(string typeface)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeface);
        MajorFontName = OoxmlXmlSecurity.StripInvalidXmlChars(typeface.Trim());
        return this;
    }

    /// <summary>Overrides the minor/body typeface (<c>a:minorFont</c>).</summary>
    public SlideThemeOverrideBuilder BodyFont(string typeface)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeface);
        MinorFontName = OoxmlXmlSecurity.StripInvalidXmlChars(typeface.Trim());
        return this;
    }

    /// <summary>Overrides the East Asian typeface (<c>a:ea</c>) for both major and minor fonts.</summary>
    public SlideThemeOverrideBuilder EastAsiaFont(string typeface)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeface);
        EastAsiaFontName = OoxmlXmlSecurity.StripInvalidXmlChars(typeface.Trim());
        return this;
    }
}

/// <summary>
/// Fluent builder for advanced PresentationML animation options: motion paths (<c>p:animMotion</c>),
/// interactive click triggers, repeat counts, auto-reverse, rewind, duration, and delay.
/// </summary>
public sealed class SlideAnimationOptionsBuilder
{
    internal SlideAnimationTrigger TriggerValue { get; private set; } = SlideAnimationTrigger.OnClick;
    internal uint? InteractiveTriggerShapeIdValue { get; private set; }
    internal int DurationMsValue { get; private set; } = 500;
    internal int DelayMsValue { get; private set; }
    internal string? RepeatCountValue { get; private set; }
    internal bool AutoReverseValue { get; private set; }
    internal bool RewindValue { get; private set; }
    internal string? MotionPathValue { get; private set; }

    /// <summary>Sets the animation start trigger mode.</summary>
    public SlideAnimationOptionsBuilder Trigger(SlideAnimationTrigger trigger)
    {
        TriggerValue = trigger;
        return this;
    }

    /// <summary>Configures an interactive trigger so this animation plays when <paramref name="triggerShapeId"/> is clicked.</summary>
    public SlideAnimationOptionsBuilder TriggerOnShapeClick(uint triggerShapeId)
    {
        ArgumentOutOfRangeException.ThrowIfZero(triggerShapeId);
        InteractiveTriggerShapeIdValue = triggerShapeId;
        return this;
    }

    /// <summary>Sets the animation duration in milliseconds.</summary>
    public SlideAnimationOptionsBuilder DurationMs(int ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ms);
        DurationMsValue = ms;
        return this;
    }

    /// <summary>Sets the start delay in milliseconds.</summary>
    public SlideAnimationOptionsBuilder DelayMs(int ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ms);
        DelayMsValue = ms;
        return this;
    }

    /// <summary>Sets an explicit finite repeat count (e.g., <c>2</c> = <c>repeatCount="2000"</c> in PresentationML).</summary>
    public SlideAnimationOptionsBuilder RepeatCount(int count)
    {
        const int maxRepeatCount = int.MaxValue / 1000;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, maxRepeatCount);
        RepeatCountValue = checked(count * 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return this;
    }

    /// <summary>Repeats the animation indefinitely until the next click or slide end (<c>repeatCount="indefinite"</c>).</summary>
    public SlideAnimationOptionsBuilder RepeatIndefinitely()
    {
        RepeatCountValue = "indefinite";
        return this;
    }

    /// <summary>Plays the animation backward after completing forward playback (<c>autoRev="1"</c>).</summary>
    public SlideAnimationOptionsBuilder AutoReverse(bool enable = true)
    {
        AutoReverseValue = enable;
        return this;
    }

    /// <summary>Rewinds the shape to its initial state after the animation completes (<c>fill="remove"</c>).</summary>
    public SlideAnimationOptionsBuilder Rewind(bool enable = true)
    {
        RewindValue = enable;
        return this;
    }

    /// <summary>Sets a relative PresentationML motion path command string (<c>p:animMotion/@path</c>, e.g., <c>"M 0 0 L 0.25 0.15 E"</c>).</summary>
    public SlideAnimationOptionsBuilder MotionPath(string pathCommands)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathCommands);
        MotionPathValue = OoxmlXmlSecurity.StripInvalidXmlChars(pathCommands.Trim());
        return this;
    }

    /// <summary>Sets a straight-line relative motion path in slide-width/height fractions.</summary>
    public SlideAnimationOptionsBuilder MotionLine(double deltaXFraction, double deltaYFraction)
    {
        if (!double.IsFinite(deltaXFraction) || !double.IsFinite(deltaYFraction))
            throw new ArgumentOutOfRangeException(nameof(deltaXFraction), "Motion line deltas must be finite.");
        MotionPathValue = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"M 0 0 L {deltaXFraction:0.####} {deltaYFraction:0.####} E");
        return this;
    }
}

/// <summary>
/// Fluent builder for 3D scene camera/lighting (<c>a:scene3d</c>) and 3D bevel/extrusion/material (<c>a:sp3d</c>) on a shape.
/// </summary>
public sealed class SlideShape3DOptions
{
    internal string CameraPresetValue { get; private set; } = "orthographicFront";
    internal string LightRigPresetValue { get; private set; } = "threePt";
    internal string LightDirectionValue { get; private set; } = "t";
    internal string? MaterialPresetValue { get; private set; }
    internal double? ExtrusionHeightPtValue { get; private set; }
    internal string? ExtrusionColorHexValue { get; private set; }
    internal double? ContourWidthPtValue { get; private set; }
    internal string? ContourColorHexValue { get; private set; }
    internal (string Preset, double WidthPt, double HeightPt)? TopBevelSpec { get; private set; }
    internal (string Preset, double WidthPt, double HeightPt)? BottomBevelSpec { get; private set; }

    /// <summary>Sets the 3D camera preset (<c>a:camera/@prst</c>, e.g., <c>orthographicFront</c>, <c>perspectiveFront</c>, <c>isometricTopUp</c>).</summary>
    public SlideShape3DOptions Camera(string preset)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preset);
        CameraPresetValue = preset.Trim();
        return this;
    }

    /// <summary>Sets the 3D light rig preset and direction (<c>a:lightRig/@rig</c>, <c>@dir</c>).</summary>
    public SlideShape3DOptions Lighting(string rigPreset, string direction = "t")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rigPreset);
        ArgumentException.ThrowIfNullOrWhiteSpace(direction);
        LightRigPresetValue = rigPreset.Trim();
        LightDirectionValue = direction.Trim();
        return this;
    }

    /// <summary>Sets the 3D surface material preset (<c>a:sp3d/@prstMaterial</c>, e.g., <c>plastic</c>, <c>metal</c>, <c>warmMatte</c>, <c>matte</c>).</summary>
    public SlideShape3DOptions Material(string materialPreset)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(materialPreset);
        MaterialPresetValue = materialPreset.Trim();
        return this;
    }

    /// <summary>Sets 3D extrusion depth in points and optional color (<c>a:sp3d/@extrusionH</c>, <c>a:extrusionClr</c>).</summary>
    public SlideShape3DOptions Extrusion(double heightPt, string? colorHex = null)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(heightPt);
        ExtrusionHeightPtValue = heightPt;
        ExtrusionColorHexValue = string.IsNullOrWhiteSpace(colorHex) ? null : DocumentColor.NormalizeHex(colorHex);
        return this;
    }

    /// <summary>Sets 3D contour outline width in points and optional color (<c>a:sp3d/@contourW</c>, <c>a:contourClr</c>).</summary>
    public SlideShape3DOptions Contour(double widthPt, string? colorHex = null)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(widthPt);
        ContourWidthPtValue = widthPt;
        ContourColorHexValue = string.IsNullOrWhiteSpace(colorHex) ? null : DocumentColor.NormalizeHex(colorHex);
        return this;
    }

    /// <summary>Configures the top 3D bevel (<c>a:bevelT</c>, e.g., <c>circle</c>, <c>relaxedInset</c>, <c>angle</c>, <c>convex</c>).</summary>
    public SlideShape3DOptions TopBevel(string preset = "circle", double widthPt = 6.0, double heightPt = 6.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preset);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(widthPt);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(heightPt);
        TopBevelSpec = (preset.Trim(), widthPt, heightPt);
        return this;
    }

    /// <summary>Configures the bottom 3D bevel (<c>a:bevelB</c>).</summary>
    public SlideShape3DOptions BottomBevel(string preset = "circle", double widthPt = 4.0, double heightPt = 4.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preset);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(widthPt);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(heightPt);
        BottomBevelSpec = (preset.Trim(), widthPt, heightPt);
        return this;
    }
}

internal sealed record SlidePlaceholderContentModel(
    string PlaceholderType,
    string? PlaceholderIndex,
    string? PlainText,
    SlideTextBoxBuilder? TextStyle,
    SlideRichTextBuilder? RichText) : SlideElementModel(0.0, 0.0, 0.0, 0.0);

internal sealed record SlideSmartArtModel(
    SmartArtDiagramModel Diagram,
    double XInches,
    double YInches,
    double WInches,
    double HInches) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideExtendedChartModel(
    ExtendedChartModel Chart,
    double XInches,
    double YInches,
    double WInches,
    double HInches) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideOleObjectModel(
    string Name,
    string ProgId,
    byte[] ObjectBytes,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    bool ShowAsIcon,
    byte[]? PreviewImageBytes) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideEmbeddedFontModel(
    string Typeface,
    byte[] FontBytes,
    SlideEmbeddedFontStyle Style,
    string ContentType,
    string Extension);
