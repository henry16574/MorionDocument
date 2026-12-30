using System;
using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Presentation;

/// <summary>
/// Slide transition speed presets mapped to ECMA-376 <c>spd</c> attribute.
/// </summary>
public enum SlideTransitionSpeed
{
    /// <summary>Slow transition speed (<c>slow</c>).</summary>
    Slow = 0,
    /// <summary>Medium transition speed (<c>med</c>).</summary>
    Medium = 1,
    /// <summary>Fast transition speed (<c>fast</c>).</summary>
    Fast = 2
}

internal sealed record SlideTransitionModel(
    SlideTransitionKind Kind,
    SlideTransitionSpeed Speed,
    int? AdvanceAfterMs,
    SlideTransitionDirection Direction = SlideTransitionDirection.Default,
    bool? AdvanceOnClick = null,
    int? WheelSpokes = null,
    int? DurationMs = null,
    string? Pattern = null,
    bool? IsContent = null,
    bool? IsInverted = null,
    bool? HasBounce = null,
    bool? ThroughBlack = null,
    bool? InvertX = null,
    bool? InvertY = null);

internal sealed record SlideHyperlinkTarget(
    string? ExternalUrl,
    int? TargetSlide1Based,
    SlideShowJumpAction? ShowJumpAction = null,
    string? Tooltip = null);

internal sealed record SlideChartModel(
    ChartBuilder Chart,
    double XInches,
    double YInches,
    double WInches,
    double HInches,
    bool EmbedWorkbook = true) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideRichTextModel(
    SlideRichTextBuilder RichText,
    double XInches,
    double YInches,
    double WInches,
    double HInches) : SlideElementModel(XInches, YInches, WInches, HInches);

internal sealed record SlideConnectorModel(
    double X1Inches,
    double Y1Inches,
    double X2Inches,
    double Y2Inches,
    string ColorHex,
    double WidthPt,
    bool EndArrow,
    SlideConnectorBuilder? Advanced = null) : SlideElementModel(
        Math.Min(X1Inches, X2Inches),
        Math.Min(Y1Inches, Y2Inches),
        Math.Abs(X2Inches - X1Inches),
        Math.Abs(Y2Inches - Y1Inches));

/// <summary>
/// Fluent builder for an individual formatted run (<c>a:r</c>) or dynamic field (<c>a:fld</c>) inside a rich text box.
/// </summary>
public sealed class SlideRichRunBuilder
{
    internal SlideRichRunBuilder(string text, string? fieldType = null)
    {
        Text = text;
        FieldType = fieldType;
    }

    internal string Text { get; }
    internal string? FieldType { get; }
    internal double? FontSizePtValue { get; private set; }
    internal bool IsBold { get; private set; }
    internal bool IsItalic { get; private set; }
    internal bool? UnderlineOverride { get; private set; }
    internal bool IsStrikethrough { get; private set; }
    internal bool IsDoubleStrikethrough { get; private set; }
    internal int? BaselinePermilleValue { get; private set; }
    internal string? TextColorHex { get; private set; }
    internal string? FontFamilyName { get; private set; }
    internal SlideHyperlinkTarget? LinkTarget { get; private set; }
    internal SlideHyperlinkTarget? HoverLinkTarget { get; private set; }
    internal DrawingRunExtraFormatting? ExtraFormatting { get; private set; }

    /// <summary>Sets the run font size in points.</summary>
    public SlideRichRunBuilder FontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); FontSizePtValue = pt; return this; }
    /// <summary>Sets bold styling on this run.</summary>
    public SlideRichRunBuilder Bold(bool bold = true) { IsBold = bold; return this; }
    /// <summary>Sets italic styling on this run.</summary>
    public SlideRichRunBuilder Italic(bool italic = true) { IsItalic = italic; return this; }
    /// <summary>Sets underline styling on this run.</summary>
    public SlideRichRunBuilder Underline(bool underline = true) { UnderlineOverride = underline; return this; }
    /// <summary>Sets single or double strikethrough styling (<c>strike="sngStrike"|"dblStrike"</c>).</summary>
    public SlideRichRunBuilder Strikethrough(bool strike = true, bool doubleStrike = false)
    {
        IsStrikethrough = strike;
        IsDoubleStrikethrough = strike && doubleStrike;
        return this;
    }

    /// <summary>Sets superscript baseline shift (<c>baseline="30000"</c>).</summary>
    public SlideRichRunBuilder Superscript(bool enable = true)
    {
        BaselinePermilleValue = enable ? 30000 : null;
        return this;
    }

    /// <summary>Sets subscript baseline shift (<c>baseline="-25000"</c>).</summary>
    public SlideRichRunBuilder Subscript(bool enable = true)
    {
        BaselinePermilleValue = enable ? -25000 : null;
        return this;
    }

    /// <summary>Sets an explicit baseline shift in 1/1000 of a percent (<c>a:rPr/@baseline</c>).</summary>
    public SlideRichRunBuilder Baseline(int permille)
    {
        BaselinePermilleValue = Math.Clamp(permille, -100000, 100000);
        return this;
    }

    /// <summary>Sets the run text color hex.</summary>
    public SlideRichRunBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Sets the run Latin font family.</summary>
    public SlideRichRunBuilder FontFamily(string font) { FontFamilyName = font; return this; }

    /// <summary>Attaches an external click hyperlink (<c>a:hlinkClick</c>) with optional tooltip.</summary>
    public SlideRichRunBuilder Hyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        LinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches an internal slide jump click action (<c>ppaction://hlinksldjump</c>) with optional tooltip.</summary>
    public SlideRichRunBuilder LinkToSlide(int targetSlide1Based, string? tooltip = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetSlide1Based, 1);
        LinkTarget = new SlideHyperlinkTarget(
            null,
            targetSlide1Based,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a slide show jump click action (<c>ppaction://hlinkshowjump</c>) with optional tooltip.</summary>
    public SlideRichRunBuilder ClickAction(SlideShowJumpAction action, string? tooltip = null)
    {
        LinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover hyperlink (<c>a:hlinkHover</c>) with optional tooltip.</summary>
    public SlideRichRunBuilder HoverHyperlink(string url, string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        HoverLinkTarget = new SlideHyperlinkTarget(
            OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim()),
            null,
            null,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Attaches a mouse-over hover slide show jump action (<c>a:hlinkHover</c>) with optional tooltip.</summary>
    public SlideRichRunBuilder HoverAction(SlideShowJumpAction action, string? tooltip = null)
    {
        HoverLinkTarget = new SlideHyperlinkTarget(
            null,
            null,
            action,
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip));
        return this;
    }

    /// <summary>Sets text highlight color (<c>a:highlight</c>).</summary>
    public SlideRichRunBuilder Highlight(string hex)
    {
        (ExtraFormatting ??= new DrawingRunExtraFormatting()).HighlightColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Sets run capitalization (<c>a:rPr/@cap</c>: <c>all</c>, <c>small</c>, or <c>none</c>).</summary>
    public SlideRichRunBuilder Caps(DrawingTextCaps caps)
    {
        (ExtraFormatting ??= new DrawingRunExtraFormatting()).Capitalization = caps;
        return this;
    }

    /// <summary>Sets character spacing in points (<c>a:rPr/@spc</c>).</summary>
    public SlideRichRunBuilder CharacterSpacingPt(double pt)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(pt);
        (ExtraFormatting ??= new DrawingRunExtraFormatting()).CharacterSpacingPt = pt;
        return this;
    }

    /// <summary>Sets explicit underline stroke styling (<c>a:uLn</c>).</summary>
    public SlideRichRunBuilder UnderlineLine(string colorHex, double? widthPt = null)
    {
        if (widthPt.HasValue) PresentationTypographyHelper.ThrowIfNotFinite(widthPt.Value);
        DrawingRunExtraFormatting fmt = ExtraFormatting ??= new DrawingRunExtraFormatting();
        fmt.UnderlineLineColorHex = DocumentColor.NormalizeHex(colorHex);
        if (widthPt.HasValue) fmt.UnderlineLineWidthPt = Math.Max(0.25, widthPt.Value);
        return this;
    }

    /// <summary>Sets explicit underline fill color (<c>a:uFill</c>).</summary>
    public SlideRichRunBuilder UnderlineFill(string colorHex)
    {
        (ExtraFormatting ??= new DrawingRunExtraFormatting()).UnderlineFillColorHex = DocumentColor.NormalizeHex(colorHex);
        return this;
    }
}

/// <summary>
/// Fluent builder for a paragraph (<c>a:p</c>) inside a rich text box or table cell.
/// </summary>
public sealed class SlideRichParagraphBuilder
{
    internal List<SlideRichRunBuilder> Runs { get; } = new();
    internal TextAlignment Alignment { get; private set; } = TextAlignment.Left;
    internal double? SpaceBeforePtValue { get; private set; }
    internal double? SpaceAfterPtValue { get; private set; }
    internal double? LineSpacingMultiple { get; private set; }
    internal bool IsBullet { get; private set; }
    internal string BulletChar { get; private set; } = "\u2022";
    internal string? AutoNumberScheme { get; private set; }
    internal int AutoNumberStartAt { get; private set; } = 1;
    internal int OutlineLevel { get; private set; }
    internal bool IsRightToLeft { get; private set; }
    internal List<DrawingTabStop>? TabStops { get; private set; }

    /// <summary>Appends an unstyled text run.</summary>
    public SlideRichParagraphBuilder AddText(string text) => AddRun(text);

    /// <summary>Appends a formatted text run (<c>a:r</c>).</summary>
    public SlideRichParagraphBuilder AddRun(string text, Action<SlideRichRunBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var run = new SlideRichRunBuilder(text);
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>Appends a dynamic DrawingML field (<c>a:fld</c>) such as <c>slidenum</c>, <c>datetime</c>, or <c>footer</c>.</summary>
    public SlideRichParagraphBuilder AddField(
        string fieldType,
        string? displayText = null,
        Action<SlideRichRunBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldType);
        string fallbackText = displayText ?? fieldType switch
        {
            "slidenum" => "\u2039#\u203A",
            "datetime" or "datetime1" => "2026-01-01",
            _ => string.Empty
        };
        var fieldRun = new SlideRichRunBuilder(fallbackText, fieldType.Trim());
        configure?.Invoke(fieldRun);
        Runs.Add(fieldRun);
        return this;
    }

    /// <summary>Appends a dynamic slide number field (<c>&lt;a:fld type="slidenum"&gt;</c>).</summary>
    public SlideRichParagraphBuilder AddSlideNumberField(Action<SlideRichRunBuilder>? configure = null) =>
        AddField("slidenum", "\u2039#\u203A", configure);

    /// <summary>Appends a dynamic date/time field (<c>&lt;a:fld type="datetime"&gt;</c>).</summary>
    public SlideRichParagraphBuilder AddDateTimeField(string? previewText = null, Action<SlideRichRunBuilder>? configure = null) =>
        AddField("datetime", previewText ?? "2026-01-01", configure);

    /// <summary>Appends a dynamic footer field (<c>&lt;a:fld type="footer"&gt;</c>).</summary>
    public SlideRichParagraphBuilder AddFooterField(string? previewText = null, Action<SlideRichRunBuilder>? configure = null) =>
        AddField("footer", previewText ?? string.Empty, configure);

    /// <summary>Sets horizontal paragraph alignment.</summary>
    public SlideRichParagraphBuilder Align(TextAlignment align) { Alignment = align; return this; }
    /// <summary>Sets space before the paragraph in points.</summary>
    public SlideRichParagraphBuilder SpaceBeforePt(double pt) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(pt); SpaceBeforePtValue = pt; return this; }
    /// <summary>Sets space after the paragraph in points.</summary>
    public SlideRichParagraphBuilder SpaceAfterPt(double pt) { PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(pt); SpaceAfterPtValue = pt; return this; }
    /// <summary>Sets line spacing multiple.</summary>
    public SlideRichParagraphBuilder LineSpacing(double multiple) { PresentationTypographyHelper.ThrowIfNotFinitePositive(multiple); LineSpacingMultiple = multiple; return this; }

    /// <summary>Enables a character bullet (<c>a:buChar</c>).</summary>
    public SlideRichParagraphBuilder Bullet(string bulletChar = "\u2022")
    {
        IsBullet = true;
        AutoNumberScheme = null;
        BulletChar = string.IsNullOrEmpty(bulletChar) ? "\u2022" : bulletChar;
        return this;
    }

    /// <summary>Enables automatic numbered bullets (<c>a:buAutoNum</c>, e.g. <c>arabicPeriod</c>, <c>alphaLcPeriod</c>, <c>romanUcPeriod</c>).</summary>
    public SlideRichParagraphBuilder NumberedBullet(string scheme = "arabicPeriod", int startAt = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentOutOfRangeException.ThrowIfLessThan(startAt, 1);
        IsBullet = false;
        AutoNumberScheme = scheme.Trim();
        AutoNumberStartAt = startAt;
        return this;
    }

    /// <summary>Sets the paragraph outline indentation level (<c>lvl="0..8"</c>).</summary>
    public SlideRichParagraphBuilder Level(int level0To8)
    {
        if (level0To8 is < 0 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(level0To8), level0To8, "Paragraph outline level must be between 0 and 8.");
        }

        OutlineLevel = level0To8;
        return this;
    }

    /// <summary>Enables right-to-left paragraph reading order (<c>a:pPr/@rtl="1"</c>).</summary>
    public SlideRichParagraphBuilder RightToLeft(bool rtl = true)
    {
        IsRightToLeft = rtl;
        return this;
    }

    /// <summary>Adds a paragraph tab stop (<c>a:tabLst/a:tab</c>) at <paramref name="positionInches"/>.</summary>
    public SlideRichParagraphBuilder AddTabStop(double positionInches, DrawingTabAlignment alignment = DrawingTabAlignment.Left)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(positionInches);
        (TabStops ??= []).Add(new DrawingTabStop(positionInches, alignment));
        return this;
    }
}

/// <summary>
/// Fluent builder for a multi-paragraph, multi-run PresentationML rich text box.
/// </summary>
public sealed class SlideRichTextBuilder
{
    internal List<SlideRichParagraphBuilder> Paragraphs { get; } = new();
    internal string? FillColorHex { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 1.0;
    internal double? CornerRadiusPtValue { get; private set; }
    internal double HorizontalPaddingInches { get; private set; } = 0.10;
    internal double VerticalPaddingInches { get; private set; } = 0.06;
    internal bool AutoFitEnabled { get; private set; } = true;
    internal SlideTextAutoFitMode? AutoFitModeOverride { get; private set; }
    internal VerticalAlignment VAlignment { get; private set; } = VerticalAlignment.Top;
    internal SlideVerticalTextDirection VerticalTextDirection { get; private set; } = SlideVerticalTextDirection.Horizontal;
    internal double DefaultFontSizePtValue { get; private set; } = 14.0;
    internal string DefaultTextColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string? DefaultFontFamilyName { get; private set; }
    internal double RotationDegrees { get; private set; }
    internal bool FlipHorizontalValue { get; private set; }
    internal bool FlipVerticalValue { get; private set; }
    internal string? AltTextValue { get; private set; }
    internal string? WordArtWarpPresetValue { get; private set; }
    internal DrawingTextBodyLayoutOptions? BodyLayoutOptions { get; private set; }
    internal DrawingElementLocksOptions? LocksOptions { get; private set; }
    internal DrawingExtendedEffectsOptions? ExtendedEffectsOptions { get; private set; }

    /// <summary>Adds a configured paragraph to the rich text box.</summary>
    public SlideRichTextBuilder AddParagraph(Action<SlideRichParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new SlideRichParagraphBuilder();
        configure(p);
        Paragraphs.Add(p);
        return this;
    }

    /// <summary>Adds a text paragraph with optional configuration.</summary>
    public SlideRichTextBuilder AddParagraph(string text, Action<SlideRichParagraphBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var p = new SlideRichParagraphBuilder().AddRun(text);
        configure?.Invoke(p);
        Paragraphs.Add(p);
        return this;
    }

    /// <summary>Sets solid box background fill color.</summary>
    public SlideRichTextBuilder Fill(string hex) { FillColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets box border color and width.</summary>
    public SlideRichTextBuilder Border(string hex, double widthPt = 1.0)
    {
        PresentationTypographyHelper.ThrowIfNotFiniteNonNegative(widthPt);
        BorderColorHex = DocumentColor.NormalizeHex(hex);
        BorderWidthPtValue = widthPt;
        return this;
    }

    /// <summary>Sets rounded corner radius in points.</summary>
    public SlideRichTextBuilder CornerRadiusPt(double pt) { PresentationTypographyHelper.ThrowIfNotFinite(pt); CornerRadiusPtValue = Math.Max(0.0, pt); return this; }

    /// <summary>Sets internal text body margins in inches.</summary>
    public SlideRichTextBuilder PaddingInches(double horizontal, double vertical)
    {
        PresentationTypographyHelper.ThrowIfNotFinite(horizontal);
        PresentationTypographyHelper.ThrowIfNotFinite(vertical);
        HorizontalPaddingInches = Math.Max(0.0, horizontal);
        VerticalPaddingInches = Math.Max(0.0, vertical);
        return this;
    }

    /// <summary>Enables or disables automatic text shrinking (<c>a:normAutofit</c>).</summary>
    public SlideRichTextBuilder AutoFit(bool enable = true) { AutoFitEnabled = enable; AutoFitModeOverride = null; return this; }

    /// <summary>Sets the explicit DrawingML autofit mode (<c>normAutofit</c>, <c>spAutoFit</c>, or <c>noAutofit</c>).</summary>
    public SlideRichTextBuilder AutoFitMode(SlideTextAutoFitMode mode)
    {
        AutoFitModeOverride = mode;
        AutoFitEnabled = mode == SlideTextAutoFitMode.Normal;
        return this;
    }

    /// <summary>Sets vertical text anchoring within the text frame.</summary>
    public SlideRichTextBuilder VerticalAlign(VerticalAlignment align) { VAlignment = align; return this; }

    /// <summary>Sets vertical text flow direction (<c>a:bodyPr/@vert</c>).</summary>
    public SlideRichTextBuilder VerticalText(SlideVerticalTextDirection direction) { VerticalTextDirection = direction; return this; }

    /// <summary>Sets default font size in points for runs without explicit sizes.</summary>
    public SlideRichTextBuilder DefaultFontSize(double pt) { PresentationTypographyHelper.ThrowIfNotFinitePositive(pt); DefaultFontSizePtValue = pt; return this; }

    /// <summary>Sets default text color for runs without explicit colors.</summary>
    public SlideRichTextBuilder DefaultColor(string hex) { DefaultTextColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets default Latin font family.</summary>
    public SlideRichTextBuilder DefaultFontFamily(string font) { DefaultFontFamilyName = font; return this; }

    /// <summary>Sets clockwise rotation in degrees.</summary>
    public SlideRichTextBuilder Rotation(double degrees) { PresentationTypographyHelper.ThrowIfNotFinite(degrees); RotationDegrees = degrees; return this; }

    /// <summary>Sets horizontal flip.</summary>
    public SlideRichTextBuilder FlipHorizontal(bool flip = true) { FlipHorizontalValue = flip; return this; }

    /// <summary>Sets vertical flip.</summary>
    public SlideRichTextBuilder FlipVertical(bool flip = true) { FlipVerticalValue = flip; return this; }

    /// <summary>Sets accessibility alternative text (<c>p:cNvPr/@descr</c>).</summary>
    public SlideRichTextBuilder AltText(string description) { AltTextValue = description; return this; }

    /// <summary>Applies a WordArt text warp preset (<c>a:prstTxWarp/@prst</c>, e.g., <c>textArchUp</c>, <c>textWave1</c>).</summary>
    public SlideRichTextBuilder WordArtWarp(string presetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        WordArtWarpPresetValue = OoxmlXmlSecurity.StripInvalidXmlChars(presetName.Trim());
        return this;
    }

    /// <summary>Configures text body columns, text rotation, <c>fromWordArt</c>, and <c>upright</c> on <c>a:bodyPr</c>.</summary>
    public SlideRichTextBuilder TextBodyLayout(Action<DrawingTextBodyLayoutOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        BodyLayoutOptions ??= new DrawingTextBodyLayoutOptions();
        configure(BodyLayoutOptions);
        return this;
    }

    /// <summary>Configures shape lock flags (<c>a:spLocks</c>) on this rich text box.</summary>
    public SlideRichTextBuilder Locks(Action<DrawingElementLocksOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LocksOptions ??= new DrawingElementLocksOptions();
        configure(LocksOptions);
        return this;
    }

    /// <summary>Configures extended shape effects (<c>a:innerShdw</c>, <c>a:prstShdw</c>, <c>a:reflection</c>).</summary>
    public SlideRichTextBuilder ExtendedEffects(Action<DrawingExtendedEffectsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ExtendedEffectsOptions ??= new DrawingExtendedEffectsOptions();
        configure(ExtendedEffectsOptions);
        return this;
    }
}
