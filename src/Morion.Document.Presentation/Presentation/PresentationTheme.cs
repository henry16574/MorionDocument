using System;
using System.Collections.Generic;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

/// <summary>
/// Fluent builder for PresentationML theme colors and fonts.
/// </summary>
public sealed class PresentationThemeBuilder
{
    internal OoxmlTheme? SourceTheme { get; set; }
    /// <summary>Gets or sets the primary color hex.</summary>
    public string PrimaryColorHex { get; private set; } = DocumentFluentPalette.BrandPrimary;
    /// <summary>Gets or sets the accent color hex.</summary>
    public string AccentColorHex { get; private set; } = DocumentFluentPalette.BrandAccent;
    /// <summary>Gets or sets the background color hex.</summary>
    public string BackgroundColorHex { get; private set; } = DocumentFluentPalette.SurfaceCanvas;
    /// <summary>Gets or sets the heading font name.</summary>
    public string HeadingFontName { get; private set; } = "Segoe UI";
    /// <summary>Gets or sets the body font name.</summary>
    public string BodyFontName { get; private set; } = "Segoe UI";
    /// <summary>Gets or sets the east asia font name.</summary>
    public string EastAsiaFontName { get; private set; } = "Microsoft JhengHei";
    internal DrawingThemeObjectDefaultsOptions? ObjectDefaultsOptions { get; private set; }
    internal List<DrawingThemeExtraColorScheme>? ExtraColorSchemes { get; private set; }

    /// <summary>Sets the primary theme accent1 color.</summary>
    public PresentationThemeBuilder PrimaryColor(string hex) { PrimaryColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets the secondary theme accent2 color.</summary>
    public PresentationThemeBuilder AccentColor(string hex) { AccentColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets the default slide canvas background color.</summary>
    public PresentationThemeBuilder BackgroundColor(string hex) { BackgroundColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets the major heading Latin font.</summary>
    public PresentationThemeBuilder HeadingFont(string font) { HeadingFontName = font; return this; }
    /// <summary>Sets the minor body Latin font.</summary>
    public PresentationThemeBuilder BodyFont(string font) { BodyFontName = font; return this; }
    /// <summary>Sets the East Asian typeface.</summary>
    public PresentationThemeBuilder EastAsiaFont(string font) { EastAsiaFontName = font; return this; }

    /// <summary>Configures <c>a:objectDefaults</c> (<c>a:spDef</c>, <c>a:lnDef</c>, <c>a:txDef</c>) on <c>ThemePart</c>.</summary>
    public PresentationThemeBuilder ObjectDefaults(Action<DrawingThemeObjectDefaultsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ObjectDefaultsOptions ??= new DrawingThemeObjectDefaultsOptions();
        configure(ObjectDefaultsOptions);
        return this;
    }

    /// <summary>Adds an extra color scheme (<c>a:extraClrSchemeLst/a:extraClrScheme</c>) on <c>ThemePart</c>.</summary>
    public PresentationThemeBuilder AddExtraColorScheme(Action<DrawingThemeExtraColorScheme> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var scheme = new DrawingThemeExtraColorScheme();
        configure(scheme);
        (ExtraColorSchemes ??= []).Add(scheme);
        return this;
    }
}

/// <summary>
/// Fluent builder for slide text boxes.
/// </summary>
public sealed class SlideTextBoxBuilder
{
    internal double FontSizePtValue { get; private set; } = 16.0;
    internal bool IsBold { get; private set; }
    internal bool IsItalic { get; private set; }
    internal bool IsStrikethrough { get; private set; }
    internal bool IsDoubleStrikethrough { get; private set; }
    internal int? BaselinePermilleValue { get; private set; }
    internal string TextColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string? FillColorHex { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 1.0;
    internal double? CornerRadiusPtValue { get; private set; }
    internal TextAlignment Alignment { get; private set; } = TextAlignment.Left;
    internal VerticalAlignment VAlignment { get; private set; } = VerticalAlignment.Top;
    internal SlideVerticalTextDirection VerticalTextDirection { get; private set; } = SlideVerticalTextDirection.Horizontal;
    internal bool IsRightToLeft { get; private set; }
    internal int OutlineLevel { get; private set; }
    internal string? FontFamilyName { get; private set; }
    internal string? LanguageCode { get; private set; }
    internal double? LineSpacingMultiple { get; private set; }
    internal double? SpaceAfterPtValue { get; private set; }
    internal double HorizontalPaddingInches { get; private set; } = 0.08;
    internal double VerticalPaddingInches { get; private set; } = 0.05;
    internal bool AutoFitEnabled { get; private set; } = true;
    internal SlideTextAutoFitMode? AutoFitModeOverride { get; private set; }
    internal bool HasExplicitColor { get; private set; }
    internal double RotationDegrees { get; private set; }
    internal bool FlipHorizontalValue { get; private set; }
    internal bool FlipVerticalValue { get; private set; }
    internal string? AltTextValue { get; private set; }
    internal string? WordArtWarpPresetValue { get; private set; }
    internal SlideHyperlinkTarget? LinkTarget { get; private set; }
    internal SlideHyperlinkTarget? HoverLinkTarget { get; private set; }
    internal DrawingTextBodyLayoutOptions? BodyLayoutOptions { get; private set; }
    internal List<DrawingTabStop>? TabStops { get; private set; }
    internal DrawingRunExtraFormatting? RunExtraFormatting { get; private set; }
    internal DrawingElementLocksOptions? LocksOptions { get; private set; }
    internal DrawingExtendedEffectsOptions? ExtendedEffectsOptions { get; private set; }

    internal bool HasAdvancedFeatures =>
        IsStrikethrough ||
        BaselinePermilleValue.HasValue ||
        VerticalTextDirection != SlideVerticalTextDirection.Horizontal ||
        IsRightToLeft ||
        OutlineLevel > 0 ||
        AutoFitModeOverride.HasValue ||
        Math.Abs(RotationDegrees) > 1e-6 ||
        FlipHorizontalValue ||
        FlipVerticalValue ||
        !string.IsNullOrEmpty(AltTextValue) ||
        !string.IsNullOrEmpty(WordArtWarpPresetValue) ||
        HoverLinkTarget is not null ||
        LinkTarget is { ShowJumpAction: not null } or { Tooltip: not null } ||
        BodyLayoutOptions is { HasAny: true } ||
        TabStops is { Count: > 0 } ||
        RunExtraFormatting is { HasAny: true } ||
        LocksOptions is { HasAny: true } ||
        ExtendedEffectsOptions is { HasAny: true };

    /// <summary>Applies a WordArt text warp preset (<c>a:prstTxWarp/@prst</c>, e.g., <c>textArchUp</c>, <c>textWave1</c>, <c>textInflate</c>).</summary>
    public SlideTextBoxBuilder WordArtWarp(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        WordArtWarpPresetValue = OoxmlXmlSecurity.StripInvalidXmlChars(presetName.Trim());
        return this;
    }

    /// <summary>Sets the text font size in points.</summary>
    public SlideTextBoxBuilder FontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); FontSizePtValue = pt; return this; }
    /// <summary>Sets bold styling.</summary>
    public SlideTextBoxBuilder Bold(bool bold = true) { IsBold = bold; return this; }
    /// <summary>Sets italic styling.</summary>
    public SlideTextBoxBuilder Italic(bool italic = true) { IsItalic = italic; return this; }
    /// <summary>Sets single or double strikethrough (<c>strike="sngStrike"|"dblStrike"</c>).</summary>
    public SlideTextBoxBuilder Strikethrough(bool strike = true, bool doubleStrike = false) { IsStrikethrough = strike; IsDoubleStrikethrough = strike && doubleStrike; return this; }
    /// <summary>Sets superscript baseline shift (<c>baseline="30000"</c>).</summary>
    public SlideTextBoxBuilder Superscript(bool enable = true) { BaselinePermilleValue = enable ? 30000 : null; return this; }
    /// <summary>Sets subscript baseline shift (<c>baseline="-25000"</c>).</summary>
    public SlideTextBoxBuilder Subscript(bool enable = true) { BaselinePermilleValue = enable ? -25000 : null; return this; }
    /// <summary>Sets explicit baseline shift in 1/1000 of a percent.</summary>
    public SlideTextBoxBuilder Baseline(int permille) { BaselinePermilleValue = Math.Clamp(permille, -100000, 100000); return this; }
    /// <summary>Sets text color.</summary>
    public SlideTextBoxBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); HasExplicitColor = true; return this; }
    /// <summary>Sets solid background fill color.</summary>
    public SlideTextBoxBuilder Fill(string hex) { FillColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets border color and width.</summary>
    public SlideTextBoxBuilder Border(string hex, double widthPt = 1.0) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(widthPt); BorderColorHex = DocumentColor.NormalizeHex(hex); BorderWidthPtValue = widthPt; return this; }
    /// <summary>Sets corner radius in points.</summary>
    public SlideTextBoxBuilder CornerRadiusPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinite(pt); CornerRadiusPtValue = Math.Max(0.0, pt); return this; }
    /// <summary>Sets horizontal text alignment.</summary>
    public SlideTextBoxBuilder Align(TextAlignment align) { Alignment = align; return this; }
    /// <summary>Sets vertical text alignment.</summary>
    public SlideTextBoxBuilder VerticalAlign(VerticalAlignment align) { VAlignment = align; return this; }
    /// <summary>Sets vertical text flow direction (<c>a:bodyPr/@vert</c>).</summary>
    public SlideTextBoxBuilder VerticalText(SlideVerticalTextDirection direction) { VerticalTextDirection = direction; return this; }
    /// <summary>Sets right-to-left paragraph direction (<c>a:pPr/@rtl="1"</c>).</summary>
    public SlideTextBoxBuilder RightToLeft(bool rtl = true) { IsRightToLeft = rtl; return this; }
    /// <summary>Sets paragraph outline indentation level (<c>0..8</c>).</summary>
    public SlideTextBoxBuilder Level(int level0To8)
    {
        if (level0To8 is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(level0To8));
        OutlineLevel = level0To8;
        return this;
    }

    /// <summary>Sets font family name.</summary>
    public SlideTextBoxBuilder FontFamily(string font) { FontFamilyName = font; return this; }
    /// <summary>Sets language tag.</summary>
    public SlideTextBoxBuilder Language(string lang) { LanguageCode = lang; return this; }
    /// <summary>Sets line spacing multiple.</summary>
    public SlideTextBoxBuilder LineSpacing(double multiple) { PresentationTypographyHelper.ThrowIfNotFinitePositive(multiple); LineSpacingMultiple = multiple; return this; }
    /// <summary>Sets space after paragraph in points.</summary>
    public SlideTextBoxBuilder SpaceAfterPt(double pt) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(pt); SpaceAfterPtValue = pt; return this; }
    /// <summary>Sets text box horizontal and vertical padding in inches.</summary>
    public SlideTextBoxBuilder PaddingInches(double horizontal, double vertical)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(horizontal);
        PresentationTypographyHelper.ThrowIfNotFinite(vertical);
        HorizontalPaddingInches = Math.Max(0.0, horizontal);
        VerticalPaddingInches = Math.Max(0.0, vertical);
        return this;
    }

    /// <summary>Enables or disables normal autofit.</summary>
    public SlideTextBoxBuilder AutoFit(bool enable = true) { AutoFitEnabled = enable; AutoFitModeOverride = null; return this; }
    /// <summary>Sets explicit autofit mode (<c>normAutofit</c>, <c>spAutoFit</c>, <c>noAutofit</c>).</summary>
    public SlideTextBoxBuilder AutoFitMode(SlideTextAutoFitMode mode) { AutoFitModeOverride = mode; AutoFitEnabled = mode == SlideTextAutoFitMode.Normal; return this; }
    /// <summary>Sets clockwise rotation in degrees.</summary>
    public SlideTextBoxBuilder Rotation(double degrees) { PresentationTypographyHelper.ThrowIfNotFinite(degrees); RotationDegrees = degrees; return this; }
    /// <summary>Sets horizontal flip.</summary>
    public SlideTextBoxBuilder FlipHorizontal(bool flip = true) { FlipHorizontalValue = flip; return this; }
    /// <summary>Sets vertical flip.</summary>
    public SlideTextBoxBuilder FlipVertical(bool flip = true) { FlipVerticalValue = flip; return this; }
    /// <summary>Sets accessibility alternative text (<c>p:cNvPr/@descr</c>).</summary>
    public SlideTextBoxBuilder AltText(string description) { AltTextValue = description; return this; }

    /// <summary>Attaches an external click hyperlink.</summary>
    public SlideTextBoxBuilder Hyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        LinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches an internal slide jump click hyperlink.</summary>
    public SlideTextBoxBuilder LinkToSlide(int targetSlide1Based, string? tooltip = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetSlide1Based, 1);
        LinkTarget = new SlideHyperlinkTarget(
            null,
            targetSlide1Based,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a built-in slide show navigation click action (<c>ppaction://hlinkshowjump</c>).</summary>
    public SlideTextBoxBuilder ClickAction(SlideShowJumpAction action, string? tooltip = null)
    {
        LinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover hyperlink (<c>a:hlinkHover</c>).</summary>
    public SlideTextBoxBuilder HoverHyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        HoverLinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover slide show jump action (<c>a:hlinkHover</c>).</summary>
    public SlideTextBoxBuilder HoverAction(SlideShowJumpAction action, string? tooltip = null)
    {
        HoverLinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Configures text body columns, text rotation, <c>fromWordArt</c>, and <c>upright</c> (<c>a:bodyPr</c>).</summary>
    public SlideTextBoxBuilder TextBodyLayout(Action<DrawingTextBodyLayoutOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        BodyLayoutOptions ??= new DrawingTextBodyLayoutOptions();
        configure(BodyLayoutOptions);
        return this;
    }

    /// <summary>Adds a paragraph tab stop (<c>a:tabLst/a:tab</c>).</summary>
    public SlideTextBoxBuilder AddTabStop(double positionInches, DrawingTabAlignment alignment = DrawingTabAlignment.Left)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(positionInches);
        (TabStops ??= []).Add(new DrawingTabStop(positionInches, alignment));
        return this;
    }

    /// <summary>Sets run highlight color (<c>a:highlight</c>).</summary>
    public SlideTextBoxBuilder Highlight(string hex) { (RunExtraFormatting ??= new DrawingRunExtraFormatting()).HighlightColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets run capitalization (<c>a:rPr/@cap</c>).</summary>
    public SlideTextBoxBuilder Caps(DrawingTextCaps caps) { (RunExtraFormatting ??= new DrawingRunExtraFormatting()).Capitalization = caps; return this; }

    /// <summary>Sets run character spacing in points (<c>a:rPr/@spc</c>).</summary>
    public SlideTextBoxBuilder CharacterSpacingPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinite(pt); (RunExtraFormatting ??= new DrawingRunExtraFormatting()).CharacterSpacingPt = pt; return this; }

    /// <summary>Sets custom underline line color and optional width (<c>a:uLn</c>).</summary>
    public SlideTextBoxBuilder UnderlineLine(string colorHex, double? widthPt = null)
    {
        DrawingRunExtraFormatting fmt = RunExtraFormatting ??= new DrawingRunExtraFormatting();
        fmt.UnderlineLineColorHex = DocumentColor.NormalizeHex(colorHex);
        if (widthPt.HasValue) { PresentationTypographyHelper.ThrowIfNotFinite(widthPt.Value); fmt.UnderlineLineWidthPt = Math.Max(0.25, widthPt.Value); }
        return this;
    }

    /// <summary>Sets custom underline fill color (<c>a:uFill</c>).</summary>
    public SlideTextBoxBuilder UnderlineFill(string colorHex) { (RunExtraFormatting ??= new DrawingRunExtraFormatting()).UnderlineFillColorHex = DocumentColor.NormalizeHex(colorHex); return this; }

    /// <summary>Configures shape lock flags (<c>a:spLocks</c>).</summary>
    public SlideTextBoxBuilder Locks(Action<DrawingElementLocksOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LocksOptions ??= new DrawingElementLocksOptions();
        configure(LocksOptions);
        return this;
    }

    /// <summary>Configures extended shape effects (<c>a:innerShdw</c>, <c>a:prstShdw</c>, <c>a:reflection</c>).</summary>
    public SlideTextBoxBuilder ExtendedEffects(Action<DrawingExtendedEffectsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ExtendedEffectsOptions ??= new DrawingExtendedEffectsOptions();
        configure(ExtendedEffectsOptions);
        return this;
    }

    internal void ApplyThemeDefaults(OoxmlTheme theme)
    {
        if (!HasExplicitColor) TextColorHex = theme.Colors.TextPrimary;
    }
}

/// <summary>
/// Fluent builder for bulleted or numbered lists on a slide.
/// </summary>
public sealed class SlideBulletsBuilder
{
    internal double FontSizePtValue { get; private set; } = 16.0;
    internal string TextColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string BulletChar { get; private set; } = "\u2022";
    internal string? BulletColorHex { get; private set; }
    internal string? AutoNumberScheme { get; private set; }
    internal int AutoNumberStartAt { get; private set; } = 1;
    internal IReadOnlyList<int>? ItemLevels { get; private set; }
    internal bool IsRightToLeft { get; private set; }
    internal double SpaceAfterPtValue { get; private set; } = 8.0;
    internal double LineSpacingMultiple { get; private set; } = 1.24;
    internal string? FillColorHex { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 1.0;
    internal double? CornerRadiusPtValue { get; private set; }
    internal double HorizontalPaddingInches { get; private set; } = 0.10;
    internal double VerticalPaddingInches { get; private set; } = 0.06;
    internal bool AutoFitEnabled { get; private set; } = true;
    internal SlideTextAutoFitMode? AutoFitModeOverride { get; private set; }

    internal bool HasAdvancedFeatures =>
        !string.IsNullOrEmpty(AutoNumberScheme) ||
        ItemLevels is { Count: > 0 } ||
        IsRightToLeft ||
        AutoFitModeOverride.HasValue;

    /// <summary>Sets font size in points.</summary>
    public SlideBulletsBuilder FontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); FontSizePtValue = pt; return this; }
    /// <summary>Sets item text color.</summary>
    public SlideBulletsBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets character bullet glyph (<c>a:buChar</c>).</summary>
    public SlideBulletsBuilder Bullet(string bulletChar) { BulletChar = string.IsNullOrEmpty(bulletChar) ? "\u2022" : bulletChar; AutoNumberScheme = null; return this; }
    /// <summary>Switches the list to numbered bullets (<c>a:buAutoNum</c>).</summary>
    public SlideBulletsBuilder Numbered(string scheme = "arabicPeriod", int startAt = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentOutOfRangeException.ThrowIfLessThan(startAt, 1);
        AutoNumberScheme = scheme.Trim();
        AutoNumberStartAt = startAt;
        return this;
    }

    /// <summary>Sets per-item outline indentation levels (<c>0..8</c>).</summary>
    public SlideBulletsBuilder Levels(params int[] levels0To8)
    {
        ArgumentNullException.ThrowIfNull(levels0To8);
        foreach (int lvl in levels0To8)
        {
            if (lvl is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(levels0To8), lvl, "Outline level must be 0..8.");
        }

        ItemLevels = levels0To8.Length == 0 ? null : [.. levels0To8];
        return this;
    }

    /// <summary>Enables right-to-left paragraph order.</summary>
    public SlideBulletsBuilder RightToLeft(bool rtl = true) { IsRightToLeft = rtl; return this; }
    /// <summary>Sets bullet color.</summary>
    public SlideBulletsBuilder BulletColor(string hex) { BulletColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets space after each item in points.</summary>
    public SlideBulletsBuilder SpaceAfterPt(double pt) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(pt); SpaceAfterPtValue = pt; return this; }
    /// <summary>Sets line spacing multiple.</summary>
    public SlideBulletsBuilder LineSpacing(double multiple) { PresentationTypographyHelper.ThrowIfNotFinite(multiple); LineSpacingMultiple = Math.Max(1.0, multiple); return this; }
    /// <summary>Sets background fill color.</summary>
    public SlideBulletsBuilder Fill(string hex) { FillColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets border color and width.</summary>
    public SlideBulletsBuilder Border(string hex, double widthPt = 1.0) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(widthPt); BorderColorHex = DocumentColor.NormalizeHex(hex); BorderWidthPtValue = widthPt; return this; }
    /// <summary>Sets corner radius in points.</summary>
    public SlideBulletsBuilder CornerRadiusPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinite(pt); CornerRadiusPtValue = Math.Max(0.0, pt); return this; }
    /// <summary>Sets internal padding in inches.</summary>
    public SlideBulletsBuilder PaddingInches(double horizontal, double vertical)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(horizontal);
        PresentationTypographyHelper.ThrowIfNotFinite(vertical);
        HorizontalPaddingInches = Math.Max(0.0, horizontal);
        VerticalPaddingInches = Math.Max(0.0, vertical);
        return this;
    }

    /// <summary>Enables or disables automatic shrink-to-fit.</summary>
    public SlideBulletsBuilder AutoFit(bool enable = true) { AutoFitEnabled = enable; AutoFitModeOverride = null; return this; }
    /// <summary>Sets explicit DrawingML autofit mode.</summary>
    public SlideBulletsBuilder AutoFitMode(SlideTextAutoFitMode mode) { AutoFitModeOverride = mode; AutoFitEnabled = mode == SlideTextAutoFitMode.Normal; return this; }

    internal void ApplyThemeDefaults(OoxmlTheme theme) => TextColorHex = theme.Colors.TextPrimary;
}

/// <summary>
/// Fluent builder for geometric shapes (<c>p:sp</c>) on a slide, supporting all 187 ECMA-376 presets,
/// custom vector geometry (<c>a:custGeom</c>), rotation/flip, gradient/image/pattern fills,
/// line dash/cap/join/arrowheads, effects (<c>a:effectLst</c>), actions, and alt-text.
/// </summary>
public sealed class SlideShapeBuilder
{
    internal string FillColorHex { get; private set; } = DocumentFluentPalette.BrandPrimary;
    internal bool ExplicitNoFill { get; private set; }
    internal SlideGradientFillSpec? GradientFillSpec { get; private set; }
    internal SlidePatternFillSpec? PatternFillSpec { get; private set; }
    internal byte[]? ImageFillBytes { get; private set; }
    internal DrawingPictureTileOptions? ImageFillTileOptions { get; private set; }
    internal DrawingImageColorTransforms? ImageFillColorTransforms { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 1.0;
    internal SlideShapeLineSpec? LineSpec { get; private set; }
    internal DrawingExtendedEffectsOptions? ExtendedEffectsOptions { get; private set; }
    internal DrawingElementLocksOptions? LocksOptions { get; private set; }
    internal DrawingTextBodyLayoutOptions? BodyLayoutOptions { get; private set; }
    internal double CornerRadiusPtValue { get; private set; } = PresentationTypographyHelper.DefaultRoundRectCornerRadiusPt;
    internal string? CustomPresetNameValue { get; private set; }
    internal SlideCustomGeometryBuilder? CustomGeometryBuilder { get; private set; }
    internal double RotationDegrees { get; private set; }
    internal bool FlipHorizontalValue { get; private set; }
    internal bool FlipVerticalValue { get; private set; }
    internal DocumentImageEffectOptions? ShapeEffects { get; private set; }
    internal SlideShape3DOptions? ThreeDOptions { get; private set; }
    internal string? WordArtWarpPresetValue { get; private set; }
    internal string? AltTextValue { get; private set; }
    internal string? TextValue { get; private set; }
    internal string TextColorHex { get; private set; } = DocumentFluentPalette.TextOnBrand;
    internal double FontSizePtValue { get; private set; } = 14.0;
    internal bool IsBold { get; private set; }
    internal TextAlignment TextAlign { get; private set; } = TextAlignment.Center;
    internal bool AutoFitEnabled { get; private set; } = true;
    internal SlideTextAutoFitMode? AutoFitModeOverride { get; private set; }
    internal SlideHyperlinkTarget? LinkTarget { get; private set; }
    internal SlideHyperlinkTarget? HoverLinkTarget { get; private set; }

    internal bool HasAdvancedFeatures =>
        ExplicitNoFill ||
        GradientFillSpec is not null ||
        PatternFillSpec is not null ||
        ImageFillBytes is not null ||
        LineSpec is not null ||
        !string.IsNullOrEmpty(CustomPresetNameValue) ||
        CustomGeometryBuilder is not null ||
        Math.Abs(RotationDegrees) > 1e-6 ||
        FlipHorizontalValue ||
        FlipVerticalValue ||
        ShapeEffects is { HasAnyEffect: true } ||
        ThreeDOptions is not null ||
        !string.IsNullOrEmpty(WordArtWarpPresetValue) ||
        !string.IsNullOrEmpty(AltTextValue) ||
        AutoFitModeOverride.HasValue ||
        HoverLinkTarget is not null ||
        LinkTarget is { ShowJumpAction: not null } or { Tooltip: not null } ||
        ExtendedEffectsOptions is { HasAny: true } ||
        LocksOptions is { HasAny: true } ||
        BodyLayoutOptions is { HasAny: true } ||
        ImageFillTileOptions is not null ||
        ImageFillColorTransforms is { HasAnyTransform: true };

    /// <summary>Configures 3D scene camera/lighting (<c>a:scene3d</c>) and 3D bevel/extrusion (<c>a:sp3d</c>).</summary>
    public SlideShapeBuilder ThreeD(Action<SlideShape3DOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ThreeDOptions ??= new SlideShape3DOptions();
        configure(ThreeDOptions);
        return this;
    }

    /// <summary>Applies a WordArt text warp preset (<c>a:prstTxWarp/@prst</c>) to the shape's text body.</summary>
    public SlideShapeBuilder WordArtWarp(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        WordArtWarpPresetValue = OoxmlXmlSecurity.StripInvalidXmlChars(presetName.Trim());
        return this;
    }

    /// <summary>Sets solid shape fill color.</summary>
    public SlideShapeBuilder Fill(string hex)
    {
        FillColorHex = DocumentColor.NormalizeHex(hex);
        ExplicitNoFill = false;
        GradientFillSpec = null;
        PatternFillSpec = null;
        ImageFillBytes = null;
        return this;
    }

    /// <summary>Sets transparent fill (<c>a:noFill</c>).</summary>
    public SlideShapeBuilder NoFill()
    {
        ExplicitNoFill = true;
        GradientFillSpec = null;
        PatternFillSpec = null;
        ImageFillBytes = null;
        return this;
    }

    /// <summary>Sets a two-stop linear gradient fill (<c>a:gradFill</c>).</summary>
    public SlideShapeBuilder GradientFill(string startHex, string endHex, double angleDegrees = 90.0)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(angleDegrees);
        GradientFillSpec = new SlideGradientFillSpec(
            [(0.0, DocumentColor.NormalizeHex(startHex)), (100.0, DocumentColor.NormalizeHex(endHex))],
            angleDegrees);
        ExplicitNoFill = false;
        PatternFillSpec = null;
        ImageFillBytes = null;
        return this;
    }

    /// <summary>Sets a multi-stop linear gradient fill (<c>a:gradFill</c>).</summary>
    public SlideShapeBuilder GradientFill(IReadOnlyList<(double PositionPercent, string ColorHex)> stops, double angleDegrees = 90.0)
    {
        ArgumentNullException.ThrowIfNull(stops);
        PresentationTypographyHelper.ThrowIfNotFinite(angleDegrees);
        if (stops.Count < 2) throw new ArgumentException("At least two gradient stops are required.", nameof(stops));
        var normalized = new List<(double, string)>(stops.Count);
        foreach ((double pos, string hex) in stops)
        {
            PresentationTypographyHelper.ThrowIfNotFinite(pos);
            normalized.Add((Math.Clamp(pos, 0.0, 100.0), DocumentColor.NormalizeHex(hex)));
        }

        GradientFillSpec = new SlideGradientFillSpec(normalized, angleDegrees);
        ExplicitNoFill = false;
        PatternFillSpec = null;
        ImageFillBytes = null;
        return this;
    }

    /// <summary>Sets a DrawingML pattern fill (<c>a:pattFill</c>, e.g., <c>pct20</c>, <c>dnDiag</c>, <c>cross</c>).</summary>
    public SlideShapeBuilder PatternFill(string presetPattern, string foregroundHex, string backgroundHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetPattern);
        PatternFillSpec = new SlidePatternFillSpec(
            presetPattern.Trim(),
            DocumentColor.NormalizeHex(foregroundHex),
            DocumentColor.NormalizeHex(backgroundHex));
        ExplicitNoFill = false;
        GradientFillSpec = null;
        ImageFillBytes = null;
        return this;
    }

    /// <summary>Sets a stretched or tiled image fill (<c>a:blipFill</c>) inside the shape.</summary>
    public SlideShapeBuilder ImageFill(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        _ = OoxmlImageHelper.Inspect(imageBytes);
        ImageFillBytes = imageBytes;
        ExplicitNoFill = false;
        GradientFillSpec = null;
        PatternFillSpec = null;
        return this;
    }

    /// <summary>Sets an image fill (<c>a:blipFill</c>) inside the shape with tiling (<c>a:tile</c>) and/or color transforms.</summary>
    public SlideShapeBuilder ImageFill(
        byte[] imageBytes,
        Action<DrawingPictureTileOptions>? configureTile,
        Action<DrawingImageColorTransforms>? configureColorTransforms = null)
    {
        ImageFill(imageBytes);
        if (configureTile is not null)
        {
            ImageFillTileOptions = new DrawingPictureTileOptions();
            configureTile(ImageFillTileOptions);
        }

        if (configureColorTransforms is not null)
        {
            ImageFillColorTransforms = new DrawingImageColorTransforms();
            configureColorTransforms(ImageFillColorTransforms);
        }

        return this;
    }

    /// <summary>Sets shape outline border color and width.</summary>
    public SlideShapeBuilder Border(string hex, double widthPt = 1.0)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(widthPt);
        BorderColorHex = DocumentColor.NormalizeHex(hex);
        BorderWidthPtValue = widthPt;
        return this;
    }

    /// <summary>Configures advanced stroke dash, cap, join, compound line, custom dash, and arrow endings on <c>a:ln</c>.</summary>
    public SlideShapeBuilder LineStyle(
        DrawingLineDashStyle dash = DrawingLineDashStyle.Solid,
        DrawingLineCapStyle cap = DrawingLineCapStyle.Flat,
        DrawingLineJoinStyle join = DrawingLineJoinStyle.Round,
        DrawingArrowHeadKind headArrow = DrawingArrowHeadKind.None,
        DrawingArrowHeadKind tailArrow = DrawingArrowHeadKind.None,
        DrawingArrowSize arrowWidth = DrawingArrowSize.Medium,
        DrawingArrowSize arrowLength = DrawingArrowSize.Medium,
        DrawingCompoundLineKind? compound = null,
        IReadOnlyList<DrawingCustomDashStop>? customDash = null)
    {
        LineSpec = new SlideShapeLineSpec(
            dash, cap, join,
            headArrow, arrowWidth, arrowLength,
            tailArrow, arrowWidth, arrowLength,
            compound,
            customDash is { Count: > 0 } ? [.. customDash] : null);
        return this;
    }

    /// <summary>Configures extended shape effects (<c>a:innerShdw</c>, <c>a:prstShdw</c>, <c>a:reflection</c>).</summary>
    public SlideShapeBuilder ExtendedEffects(Action<DrawingExtendedEffectsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ExtendedEffectsOptions ??= new DrawingExtendedEffectsOptions();
        configure(ExtendedEffectsOptions);
        return this;
    }

    /// <summary>Configures shape lock flags (<c>a:spLocks</c>).</summary>
    public SlideShapeBuilder Locks(Action<DrawingElementLocksOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LocksOptions ??= new DrawingElementLocksOptions();
        configure(LocksOptions);
        return this;
    }

    /// <summary>Configures text body columns, text rotation, <c>fromWordArt</c>, and <c>upright</c> (<c>a:bodyPr</c>).</summary>
    public SlideShapeBuilder TextBodyLayout(Action<DrawingTextBodyLayoutOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        BodyLayoutOptions ??= new DrawingTextBodyLayoutOptions();
        configure(BodyLayoutOptions);
        return this;
    }

    /// <summary>Selects any of the 187 ECMA-376 <c>ST_ShapeType</c> preset geometry identifiers.</summary>
    public SlideShapeBuilder CustomPresetName(string ecmaPresetName)
    {
        CustomPresetNameValue = DrawingPresetGeometryCatalog.NormalizePreset(ecmaPresetName);
        CustomGeometryBuilder = null;
        return this;
    }

    /// <summary>Defines a custom DrawingML vector path (<c>a:custGeom</c>) replacing <c>a:prstGeom</c>.</summary>
    public SlideShapeBuilder CustomGeometry(Action<SlideCustomGeometryBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var geom = new SlideCustomGeometryBuilder();
        configure(geom);
        if (geom.Commands.Count == 0)
        {
            throw new ArgumentException("Custom geometry must contain at least one path command.", nameof(configure));
        }

        CustomGeometryBuilder = geom;
        return this;
    }

    /// <summary>Sets rounded rectangle corner radius in points.</summary>
    public SlideShapeBuilder CornerRadiusPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinite(pt); CornerRadiusPtValue = Math.Max(0.0, pt); return this; }
    /// <summary>Sets clockwise rotation in degrees (<c>a:xfrm/@rot</c>).</summary>
    public SlideShapeBuilder Rotation(double degrees) { PresentationTypographyHelper.ThrowIfNotFinite(degrees); RotationDegrees = degrees; return this; }
    /// <summary>Sets horizontal flip (<c>a:xfrm/@flipH</c>).</summary>
    public SlideShapeBuilder FlipHorizontal(bool flip = true) { FlipHorizontalValue = flip; return this; }
    /// <summary>Sets vertical flip (<c>a:xfrm/@flipV</c>).</summary>
    public SlideShapeBuilder FlipVertical(bool flip = true) { FlipVerticalValue = flip; return this; }
    /// <summary>Attaches DrawingML effects (<c>a:effectLst</c>: blur, glow, drop shadow, soft edge).</summary>
    public SlideShapeBuilder Effects(DocumentImageEffectOptions? effects) { ShapeEffects = effects; return this; }
    /// <summary>Sets accessibility alternative text (<c>p:cNvPr/@descr</c>).</summary>
    public SlideShapeBuilder AltText(string description) { AltTextValue = description; return this; }
    /// <summary>Sets text alignment inside the shape.</summary>
    public SlideShapeBuilder Align(TextAlignment align) { TextAlign = align; return this; }
    /// <summary>Enables or disables automatic text shrinking.</summary>
    public SlideShapeBuilder AutoFit(bool enable = true) { AutoFitEnabled = enable; AutoFitModeOverride = null; return this; }
    /// <summary>Sets explicit autofit mode (<c>normAutofit</c>, <c>spAutoFit</c>, <c>noAutofit</c>).</summary>
    public SlideShapeBuilder AutoFitMode(SlideTextAutoFitMode mode) { AutoFitModeOverride = mode; AutoFitEnabled = mode == SlideTextAutoFitMode.Normal; return this; }

    /// <summary>Sets label text inside the shape.</summary>
    public SlideShapeBuilder Text(string text, string? colorHex = null, double fontSizePt = 14.0, bool bold = false)
    {
        PresentationTypographyHelper.ThrowIfNotFinitePositive(fontSizePt);
        TextValue = text;
        if (!string.IsNullOrEmpty(colorHex)) TextColorHex = DocumentColor.NormalizeHex(colorHex);
        FontSizePtValue = fontSizePt;
        IsBold = bold;
        return this;
    }

    /// <summary>Attaches an external click hyperlink (<c>a:hlinkClick</c>).</summary>
    public SlideShapeBuilder Hyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        LinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches an internal slide jump click action.</summary>
    public SlideShapeBuilder LinkToSlide(int targetSlide1Based, string? tooltip = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetSlide1Based, 1);
        LinkTarget = new SlideHyperlinkTarget(
            null,
            targetSlide1Based,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a slide show jump click action (<c>ppaction://hlinkshowjump</c>).</summary>
    public SlideShapeBuilder ClickAction(SlideShowJumpAction action, string? tooltip = null)
    {
        LinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover hyperlink (<c>a:hlinkHover</c>).</summary>
    public SlideShapeBuilder HoverHyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        HoverLinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover slide show jump action (<c>a:hlinkHover</c>).</summary>
    public SlideShapeBuilder HoverAction(SlideShowJumpAction action, string? tooltip = null)
    {
        HoverLinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    internal void ApplyThemeDefaults(OoxmlTheme theme)
    {
        FillColorHex = theme.Colors.Primary;
        TextColorHex = theme.Colors.TextOnPrimary;
    }
}

/// <summary>
/// Fluent builder for a native PresentationML table (<c>a:tbl</c>), supporting merged cells
/// (<c>gridSpan</c>/<c>rowSpan</c>/<c>hMerge</c>/<c>vMerge</c>), per-cell borders/fills/alignment/rich-text,
/// row heights, and <c>a:tableStyleId</c> references.
/// </summary>
public sealed class SlideTableBuilder
{
    internal List<string[]> Rows { get; } = new();
    internal bool FirstRowIsHeader { get; private set; }
    internal bool LastRowFlag { get; private set; }
    internal bool FirstColFlag { get; private set; }
    internal bool LastColFlag { get; private set; }
    internal bool BandRowFlag { get; private set; } = true;
    internal bool BandColFlag { get; private set; }
    internal string? TableStyleGuid { get; private set; }
    internal string HeaderFillHex { get; private set; } = DocumentFluentPalette.BrandPrimary;
    internal string HeaderTextHex { get; private set; } = DocumentFluentPalette.TextOnBrand;
    internal string AlternateRowFillHex { get; private set; } = DocumentFluentPalette.SurfaceSubtle;
    internal string BodyFillHex { get; private set; } = DocumentFluentPalette.SurfaceCard;
    internal string TextColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string BorderColorHex { get; private set; } = DocumentFluentPalette.StrokeSubtle;
    internal double FontSizePtValue { get; private set; } = 14.0;
    internal IReadOnlyList<double>? ColumnWidthPercents { get; private set; }
    internal int? HighlightColumnIndex { get; private set; }
    internal string HighlightColumnFillHex { get; private set; } = DocumentFluentPalette.BrandPrimaryTint;
    internal List<SlideTableMergeRange>? MergeRanges { get; private set; }
    internal Dictionary<(int Row, int Col), SlideTableCellBuilder>? CellOverrides { get; private set; }
    internal Dictionary<int, double>? RowHeightsInches { get; private set; }
    internal DrawingElementLocksOptions? LocksOptions { get; private set; }

    internal bool HasAdvancedFeatures =>
        MergeRanges is { Count: > 0 } ||
        CellOverrides is { Count: > 0 } ||
        RowHeightsInches is { Count: > 0 } ||
        !string.IsNullOrEmpty(TableStyleGuid) ||
        LastRowFlag || FirstColFlag || LastColFlag || BandColFlag || !BandRowFlag ||
        LocksOptions is { HasAny: true };

    /// <summary>Prepends a header row.</summary>
    public SlideTableBuilder AddHeaderRow(params string[] cells)
    {
        FirstRowIsHeader = true;
        Rows.Insert(0, cells);
        return this;
    }

    /// <summary>Appends a body row.</summary>
    public SlideTableBuilder AddRow(params string[] cells)
    {
        Rows.Add(cells);
        return this;
    }

    /// <summary>Merges a rectangular block of cells starting at 0-based (<paramref name="startRow"/>, <paramref name="startCol"/>).</summary>
    public SlideTableBuilder MergeCells(int startRow, int startCol, int rowSpan, int colSpan)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startRow);
        ArgumentOutOfRangeException.ThrowIfNegative(startCol);
        ArgumentOutOfRangeException.ThrowIfLessThan(rowSpan, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(colSpan, 1);
        if (rowSpan == 1 && colSpan == 1) return this;

        var candidate = new SlideTableMergeRange(startRow, startCol, rowSpan, colSpan);
        List<SlideTableMergeRange> list = MergeRanges ??= new List<SlideTableMergeRange>();
        foreach (SlideTableMergeRange existing in list)
        {
            bool rowsOverlap = candidate.StartRow < existing.StartRow + existing.RowSpan &&
                               existing.StartRow < candidate.StartRow + candidate.RowSpan;
            bool colsOverlap = candidate.StartCol < existing.StartCol + existing.ColSpan &&
                               existing.StartCol < candidate.StartCol + candidate.ColSpan;
            if (rowsOverlap && colsOverlap)
            {
                throw new InvalidOperationException(
                    $"Table merge range ({startRow},{startCol},{rowSpan}x{colSpan}) overlaps existing merge ({existing.StartRow},{existing.StartCol},{existing.RowSpan}x{existing.ColSpan}).");
            }
        }

        list.Add(candidate);
        return this;
    }

    /// <summary>Configures per-cell fill, borders, alignment, font styling, or rich text at 0-based (<paramref name="row"/>, <paramref name="col"/>).</summary>
    public SlideTableBuilder ConfigureCell(int row, int col, Action<SlideTableCellBuilder> configure)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(col);
        ArgumentNullException.ThrowIfNull(configure);
        Dictionary<(int, int), SlideTableCellBuilder> map = CellOverrides ??= new Dictionary<(int, int), SlideTableCellBuilder>();
        if (!map.TryGetValue((row, col), out SlideTableCellBuilder? builder))
        {
            builder = new SlideTableCellBuilder();
            map[(row, col)] = builder;
        }

        configure(builder);
        return this;
    }

    /// <summary>Sets an explicit height in inches for 0-based <paramref name="rowIndex"/>.</summary>
    public SlideTableBuilder RowHeight(int rowIndex, double heightInches)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(heightInches);
        (RowHeightsInches ??= new Dictionary<int, double>())[rowIndex] = heightInches;
        return this;
    }

    /// <summary>Sets the referenced DrawingML table style GUID (<c>a:tableStyleId</c>).</summary>
    public SlideTableBuilder TableStyleId(string styleGuid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleGuid);
        string sanitized = OoxmlXmlSecurity.StripInvalidXmlChars(styleGuid).Trim();
        TableStyleGuid = sanitized.Length > 0 ? sanitized : null;
        return this;
    }

    /// <summary>Configures table style band/emphasis flags (<c>lastRow</c>, <c>firstCol</c>, <c>lastCol</c>, <c>bandRow</c>, <c>bandCol</c>).</summary>
    public SlideTableBuilder StyleFlags(bool? lastRow = null, bool? firstCol = null, bool? lastCol = null, bool? bandRow = null, bool? bandCol = null)
    {
        if (lastRow.HasValue) LastRowFlag = lastRow.Value;
        if (firstCol.HasValue) FirstColFlag = firstCol.Value;
        if (lastCol.HasValue) LastColFlag = lastCol.Value;
        if (bandRow.HasValue) BandRowFlag = bandRow.Value;
        if (bandCol.HasValue) BandColFlag = bandCol.Value;
        return this;
    }

    /// <summary>Configures lock flags (<c>a:graphicFrameLocks</c>) on the table graphic frame.</summary>
    public SlideTableBuilder Locks(Action<DrawingElementLocksOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LocksOptions ??= new DrawingElementLocksOptions();
        configure(LocksOptions);
        return this;
    }

    /// <summary>Sets header row fill color.</summary>
    public SlideTableBuilder HeaderFill(string hex) { HeaderFillHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets header row text color.</summary>
    public SlideTableBuilder HeaderTextColor(string hex) { HeaderTextHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets default font size in points.</summary>
    public SlideTableBuilder FontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); FontSizePtValue = pt; return this; }
    /// <summary>Sets default grid border color.</summary>
    public SlideTableBuilder BorderColor(string hex) { BorderColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets relative column width percentages.</summary>
    public SlideTableBuilder ColumnWidthsPercent(params double[] percents)
    {
        ArgumentNullException.ThrowIfNull(percents);
        foreach (double p in percents) PresentationTypographyHelper.ThrowIfNotFinite(p);
        ColumnWidthPercents = percents.Length == 0 ? null : [.. percents];
        return this;
    }

    /// <summary>Highlights a 0-based column index with an optional fill color.</summary>
    public SlideTableBuilder HighlightColumn(int columnIndex0Based, string? fillHex = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columnIndex0Based);
        HighlightColumnIndex = columnIndex0Based;
        if (!string.IsNullOrWhiteSpace(fillHex))
        {
            HighlightColumnFillHex = DocumentColor.NormalizeHex(fillHex);
        }

        return this;
    }

    internal void ApplyThemeDefaults(OoxmlTheme theme)
    {
        HeaderFillHex = theme.Colors.Primary;
        HeaderTextHex = DocumentColor.PickContrastingTextColor(theme.Colors.Primary, "1F1F1F", "FFFFFF");
        AlternateRowFillHex = theme.Colors.Subtle;
        BodyFillHex = theme.Colors.Card;
        TextColorHex = theme.Colors.TextPrimary;
        BorderColorHex = theme.Colors.StrokeSubtle;
        HighlightColumnFillHex = theme.Colors.PrimaryTint;
    }
}
