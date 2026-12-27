using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Fluent inline text span descriptor supporting independent font family, weight, style, color,
/// highlight background, underline, strikethrough, and clickable external or internal hyperlinks.
/// </summary>
public sealed class PdfTextSpanBuilder
{
    internal PdfTextSpanBuilder(string text)
    {
        Content = text ?? string.Empty;
    }

    internal string Content { get; }
    internal bool? IsBold { get; private set; }
    internal bool? IsItalic { get; private set; }
    internal bool IsUnderline { get; private set; }
    internal bool IsStrikethrough { get; private set; }
    internal bool IsOverline { get; private set; }
    internal bool IsSuperscript { get; private set; }
    internal bool IsSubscript { get; private set; }
    internal bool IsMonospace { get; private set; }
    internal PdfTextDecorationStyle DecorationStyleValue { get; private set; } = PdfTextDecorationStyle.Solid;
    internal string? DecorationColorHex { get; private set; }
    internal double? DecorationThicknessPt { get; private set; }
    internal double LetterSpacingPtValue { get; private set; }
    internal double WordSpacingPtValue { get; private set; }
    internal string? TextColorHex { get; private set; }
    internal string? BackgroundColorHex { get; private set; }
    internal double? FontSizePtValue { get; private set; }
    internal string? FontFamilyName { get; private set; }
    internal string? HyperlinkUri { get; private set; }
    internal int? InternalLinkPage1Based { get; private set; }
    internal string? SectionLinkName { get; private set; }
    internal bool? EnableKerningValue { get; private set; }
    internal bool? EnableLigaturesValue { get; private set; }
    internal PdfOpenTypeFeatures OpenTypeFeaturesValue { get; private set; } = PdfOpenTypeFeatures.None;
    internal Dictionary<string, bool>? FontFeatures { get; private set; }
    internal List<string>? FallbackFontFamilies { get; private set; }
    internal PdfTextDirection? TextDirectionValue { get; private set; }
    internal PdfLayoutNode? InlineElementNode { get; private set; }
    internal double? InlineElementWidthPt { get; private set; }
    internal double? InlineElementHeightPt { get; private set; }

    internal void SetInlineElement(PdfLayoutNode node, double? widthPt, double? heightPt)
    {
        InlineElementNode = node;
        InlineElementWidthPt = widthPt;
        InlineElementHeightPt = heightPt;
    }

    /// <summary>Marks this span as bold (or non-bold).</summary>
    public PdfTextSpanBuilder Bold(bool bold = true) { IsBold = bold; return this; }

    /// <summary>Marks this span as italic (or upright).</summary>
    public PdfTextSpanBuilder Italic(bool italic = true) { IsItalic = italic; return this; }

    /// <summary>Adds an underline decoration beneath this text span.</summary>
    public PdfTextSpanBuilder Underline(bool underline = true) { IsUnderline = underline; return this; }

    /// <summary>Adds a strikethrough line across this text span.</summary>
    public PdfTextSpanBuilder Strikethrough(bool strikethrough = true) { IsStrikethrough = strikethrough; return this; }

    /// <summary>Adds an overline stroke above this text span.</summary>
    public PdfTextSpanBuilder Overline(bool overline = true) { IsOverline = overline; return this; }

    /// <summary>Renders this span as raised superscript text.</summary>
    public PdfTextSpanBuilder Superscript(bool superscript = true)
    {
        IsSuperscript = superscript;
        if (superscript) IsSubscript = false;
        return this;
    }

    /// <summary>Renders this span as lowered subscript text.</summary>
    public PdfTextSpanBuilder Subscript(bool subscript = true)
    {
        IsSubscript = subscript;
        if (subscript) IsSuperscript = false;
        return this;
    }

    /// <summary>Selects the line pattern style for underline, strikethrough, and overline decorations.</summary>
    public PdfTextSpanBuilder DecorationStyle(PdfTextDecorationStyle style) { DecorationStyleValue = style; return this; }

    /// <summary>Overrides the color used for text line decorations (underline/strikethrough/overline).</summary>
    public PdfTextSpanBuilder DecorationColor(string hex) { DecorationColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets the stroke thickness (in PDF points) for text line decorations.</summary>
    public PdfTextSpanBuilder DecorationThickness(double thicknessPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        DecorationThicknessPt = thicknessPt;
        return this;
    }

    /// <summary>Sets extra character spacing (<c>Tc</c> in PDF points) between glyphs in this span.</summary>
    public PdfTextSpanBuilder LetterSpacing(double pt) { LetterSpacingPtValue = pt; return this; }

    /// <summary>Sets extra word spacing (<c>Tw</c> in PDF points) applied to ASCII space characters.</summary>
    public PdfTextSpanBuilder WordSpacing(double pt) { WordSpacingPtValue = pt; return this; }

    /// <summary>Renders this span using a monospace typeface.</summary>
    public PdfTextSpanBuilder Monospace(bool mono = true) { IsMonospace = mono; return this; }

    /// <summary>Sets the foreground text color as a 3-, 6-, or 8-digit hex string.</summary>
    public PdfTextSpanBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets a highlight background fill color behind this inline text span.</summary>
    public PdfTextSpanBuilder BackgroundColor(string hex) { BackgroundColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets the font size of this span in PDF points.</summary>
    public PdfTextSpanBuilder FontSize(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt);
        FontSizePtValue = pt;
        return this;
    }

    /// <summary>Selects a registered TrueType font family name for this span.</summary>
    public PdfTextSpanBuilder FontFamily(string familyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        FontFamilyName = familyName.Trim();
        return this;
    }

    /// <summary>Makes this text span a clickable external PDF URI link annotation (<c>/S /URI</c>).</summary>
    public PdfTextSpanBuilder Hyperlink(string uri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        HyperlinkUri = uri.Trim();
        InternalLinkPage1Based = null;
        if (TextColorHex is null) TextColorHex = DocumentFluentPalette.BrandPrimary;
        IsUnderline = true;
        return this;
    }

    /// <summary>Makes this text span a clickable internal PDF page-jump link (<c>/GoTo</c> / <c>/Dest</c>).</summary>
    public PdfTextSpanBuilder InternalLink(int targetPage1Based)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetPage1Based);
        InternalLinkPage1Based = targetPage1Based;
        HyperlinkUri = null;
        SectionLinkName = null;
        if (TextColorHex is null) TextColorHex = DocumentFluentPalette.BrandPrimary;
        IsUnderline = true;
        return this;
    }

    /// <summary>Makes this text span a clickable internal link jumping to the named <c>Section</c>.</summary>
    public PdfTextSpanBuilder SectionLink(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        SectionLinkName = sectionName.Trim();
        HyperlinkUri = null;
        InternalLinkPage1Based = null;
        if (TextColorHex is null) TextColorHex = DocumentFluentPalette.BrandPrimary;
        IsUnderline = true;
        return this;
    }

    /// <summary>Enables or disables TrueType <c>kern</c> / OpenType <c>GPOS</c> kerning pair adjustment on this span.</summary>
    public PdfTextSpanBuilder EnableKerning(bool enable = true) { EnableKerningValue = enable; return this; }

    /// <summary>Enables or disables standard Latin typographic ligatures (<c>ff</c>, <c>fi</c>, <c>fl</c>, <c>ffi</c>, <c>ffl</c>).</summary>
    public PdfTextSpanBuilder EnableLigatures(bool enable = true) { EnableLigaturesValue = enable; return this; }

    /// <summary>Configures a typographic OpenType feature tag (such as <c>"kern"</c>, <c>"liga"</c>, <c>"tnum"</c>, <c>"smcp"</c>, <c>"onum"</c>, <c>"zero"</c>, or <c>"mark"</c>) on this span.</summary>
    public PdfTextSpanBuilder FontFeature(string tag, bool enabled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        FontFeatures ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string clean = tag.Trim();
        FontFeatures[clean] = enabled;
        if (string.Equals(clean, "kern", StringComparison.OrdinalIgnoreCase)) EnableKerningValue = enabled;
        if (string.Equals(clean, "liga", StringComparison.OrdinalIgnoreCase)) EnableLigaturesValue = enabled;
        PdfOpenTypeFeatures flag = clean.ToLowerInvariant() switch
        {
            "tnum" => PdfOpenTypeFeatures.TabularNumbers,
            "smcp" => PdfOpenTypeFeatures.SmallCaps,
            "onum" => PdfOpenTypeFeatures.OldstyleFigures,
            "zero" => PdfOpenTypeFeatures.SlashedZero,
            "mark" => PdfOpenTypeFeatures.MarkPositioning,
            _ => PdfOpenTypeFeatures.None
        };
        if (flag != PdfOpenTypeFeatures.None)
            OpenTypeFeaturesValue = enabled ? (OpenTypeFeaturesValue | flag) : (OpenTypeFeaturesValue & ~flag);
        return this;
    }

    /// <summary>Sets OpenType <c>GSUB</c>/<c>GPOS</c> typography features on this text span.</summary>
    public PdfTextSpanBuilder OpenTypeFeatures(PdfOpenTypeFeatures features) { OpenTypeFeaturesValue = features; return this; }

    /// <summary>Specifies ordered fallback font family names used when a glyph is missing from the primary typeface.</summary>
    public PdfTextSpanBuilder FontFallback(params string[] familyNames)
    {
        if (familyNames is not { Length: > 0 }) return this;
        FallbackFontFamilies ??= [];
        foreach (string f in familyNames)
        {
            if (!string.IsNullOrWhiteSpace(f))
                FallbackFontFamilies.Add(f.Trim());
        }
        return this;
    }

    /// <summary>Sets explicit BiDi text directionality for this text span.</summary>
    public PdfTextSpanBuilder Direction(PdfTextDirection direction) { TextDirectionValue = direction; return this; }
}

/// <summary>
/// Fluent multi-span rich text paragraph builder for composable PDF layout containers.
/// </summary>
public sealed class PdfRichTextBuilder
{
    internal List<PdfTextSpanBuilder> Spans { get; } = [];
    internal TextAlignment Alignment { get; private set; } = TextAlignment.Left;
    internal double DefaultFontSizePt { get; private set; } = 10.5;
    internal string DefaultColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string? DefaultFontFamilyName { get; private set; }
    internal double LineHeightMultiplier { get; private set; } = 1.32;
    internal double SpaceAfterPt { get; private set; }
    internal int? ClampLinesMax { get; private set; }
    internal string ClampLinesEllipsis { get; private set; } = "...";
    internal PdfTextDirection DirectionValue { get; private set; } = PdfTextDirection.Auto;
    internal bool DefaultEnableKerning { get; private set; } = true;
    internal bool DefaultEnableLigatures { get; private set; }
    internal List<string>? DefaultFallbackFamilies { get; private set; }
    internal bool? AlignStartFlag { get; private set; }
    internal bool? AlignEndFlag { get; private set; }

    /// <summary>Sets default horizontal alignment from the active writing direction start edge.</summary>
    public PdfRichTextBuilder AlignStart() { AlignStartFlag = true; AlignEndFlag = false; return this; }

    /// <summary>Sets default horizontal alignment toward the active writing direction end edge.</summary>
    public PdfRichTextBuilder AlignEnd() { AlignStartFlag = false; AlignEndFlag = true; return this; }

    /// <summary>Configures paragraph text direction to flow Right-to-Left (Arabic/Hebrew BiDi).</summary>
    public PdfRichTextBuilder ContentFromRightToLeft(bool rtl = true) { DirectionValue = rtl ? PdfTextDirection.RightToLeft : PdfTextDirection.LeftToRight; return this; }

    /// <summary>Configures paragraph text direction to flow Left-to-Right.</summary>
    public PdfRichTextBuilder ContentFromLeftToRight() { DirectionValue = PdfTextDirection.LeftToRight; return this; }

    /// <summary>Sets explicit BiDi directionality for this rich text paragraph.</summary>
    public PdfRichTextBuilder Direction(PdfTextDirection direction) { DirectionValue = direction; return this; }

    /// <summary>Enables or disables default kerning for spans in this paragraph.</summary>
    public PdfRichTextBuilder EnableKerning(bool enable = true) { DefaultEnableKerning = enable; return this; }

    /// <summary>Enables or disables default Latin ligatures for spans in this paragraph.</summary>
    public PdfRichTextBuilder EnableLigatures(bool enable = true) { DefaultEnableLigatures = enable; return this; }

    /// <summary>Configures default fallback font families for glyphs missing from the primary paragraph font.</summary>
    public PdfRichTextBuilder FontFallback(params string[] familyNames)
    {
        if (familyNames is not { Length: > 0 }) return this;
        DefaultFallbackFamilies ??= [];
        foreach (string f in familyNames)
        {
            if (!string.IsNullOrWhiteSpace(f))
                DefaultFallbackFamilies.Add(f.Trim());
        }
        return this;
    }

    /// <summary>Embeds an inline composable layout element inside flowing rich text (e.g. pill badge, icon, or mini box).</summary>
    public PdfTextSpanBuilder Element(Action<PdfLayoutContainer> configure, double? widthPt = null, double? heightPt = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var container = new PdfLayoutContainer();
        configure(container);
        var span = new PdfTextSpanBuilder(string.Empty);
        span.SetInlineElement(container.BuildNode(), widthPt, heightPt);
        Spans.Add(span);
        return span;
    }

    /// <summary>Embeds an explicitly sized inline composable layout element inside flowing rich text.</summary>
    public PdfTextSpanBuilder Element(double widthPt, double heightPt, Action<PdfLayoutContainer> configure)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPt);
        return Element(configure, widthPt, heightPt);
    }

    /// <summary>Appends a styled inline text span and returns it for fluent configuration.</summary>
    public PdfTextSpanBuilder Span(string text)
    {
        var span = new PdfTextSpanBuilder(text);
        Spans.Add(span);
        return span;
    }

    /// <summary>Appends a text span followed by an explicit line break.</summary>
    public PdfTextSpanBuilder Line(string text)
    {
        var span = new PdfTextSpanBuilder((text ?? string.Empty) + "\n");
        Spans.Add(span);
        return span;
    }

    /// <summary>Sets horizontal text alignment for the paragraph.</summary>
    public PdfRichTextBuilder Align(TextAlignment alignment) { Alignment = alignment; return this; }

    /// <summary>Aligns paragraph text to the left edge.</summary>
    public PdfRichTextBuilder AlignLeft() { Alignment = TextAlignment.Left; return this; }

    /// <summary>Centers paragraph text horizontally.</summary>
    public PdfRichTextBuilder AlignCenter() { Alignment = TextAlignment.Center; return this; }

    /// <summary>Aligns paragraph text to the right edge.</summary>
    public PdfRichTextBuilder AlignRight() { Alignment = TextAlignment.Right; return this; }

    /// <summary>Justifies wrapped paragraph lines across the full available width.</summary>
    public PdfRichTextBuilder Justify() { Alignment = TextAlignment.Justify; return this; }

    /// <summary>Truncates paragraph output to at most <paramref name="maxLines"/> lines, appending <paramref name="ellipsis"/>.</summary>
    public PdfRichTextBuilder ClampLines(int maxLines, string ellipsis = "...")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLines);
        ClampLinesMax = maxLines;
        ClampLinesEllipsis = ellipsis ?? "...";
        return this;
    }

    /// <summary>Appends a dynamic current page number token span (<c>{PageNumber}</c>).</summary>
    public PdfTextSpanBuilder CurrentPageNumber() => Span("{PageNumber}");

    /// <summary>Appends a dynamic total pages token span (<c>{TotalPages}</c>).</summary>
    public PdfTextSpanBuilder TotalPages() => Span("{TotalPages}");

    /// <summary>Appends the resolved 1-based start page number of the named section.</summary>
    public PdfTextSpanBuilder BeginPageNumberOfSection(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return Span($"{{SectionStart:{sectionName.Trim()}}}");
    }

    /// <summary>Appends the resolved 1-based end page number of the named section.</summary>
    public PdfTextSpanBuilder EndPageNumberOfSection(string sectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return Span($"{{SectionEnd:{sectionName.Trim()}}}");
    }

    /// <summary>Sets the default font size in points for spans that do not specify one.</summary>
    public PdfRichTextBuilder FontSize(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt);
        DefaultFontSizePt = pt;
        return this;
    }

    /// <summary>Sets the default font family name for spans that do not specify one.</summary>
    public PdfRichTextBuilder FontFamily(string familyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        DefaultFontFamilyName = familyName.Trim();
        return this;
    }

    /// <summary>Sets the default foreground hex color for spans that do not specify one.</summary>
    public PdfRichTextBuilder Color(string hex)
    {
        DefaultColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Sets the line-height multiplier relative to line font size.</summary>
    public PdfRichTextBuilder LineHeight(double multiplier)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(multiplier);
        LineHeightMultiplier = multiplier;
        return this;
    }

    /// <summary>Sets extra vertical spacing after this rich text block in PDF points.</summary>
    public PdfRichTextBuilder SpaceAfter(double pt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pt);
        SpaceAfterPt = pt;
        return this;
    }
}

/// <summary>
/// Internal horizontal alignment options for container styling wrappers.
/// </summary>
internal enum PdfHorizontalAlign
{
    Stretch = 0,
    Left = 1,
    Center = 2,
    Right = 3
}

/// <summary>Base AST node for composable constraint-based PDF layout elements.</summary>
internal abstract class PdfLayoutNode;

internal sealed class PdfEmptyNode : PdfLayoutNode
{
    public static readonly PdfEmptyNode Instance = new();
}

internal sealed class PdfDecorationNode : PdfLayoutNode
{
    public double PadTopPt { get; set; }
    public double PadRightPt { get; set; }
    public double PadBottomPt { get; set; }
    public double PadLeftPt { get; set; }
    public double BorderThicknessPt { get; set; }
    public string? BorderColorHex { get; set; }
    public double? BorderTopPt { get; set; }
    public string? BorderTopHex { get; set; }
    public double? BorderRightPt { get; set; }
    public string? BorderRightHex { get; set; }
    public double? BorderBottomPt { get; set; }
    public string? BorderBottomHex { get; set; }
    public double? BorderLeftPt { get; set; }
    public string? BorderLeftHex { get; set; }
    public double? BorderDashLengthPt { get; set; }
    public double? BorderGapLengthPt { get; set; }
    public string? BackgroundHex { get; set; }
    public PdfGradientSpec? BackgroundGradient { get; set; }
    public PdfBoxShadowSpec? Shadow { get; set; }
    public double CornerRadiusPt { get; set; }
    public double? CornerTopLeftPt { get; set; }
    public double? CornerTopRightPt { get; set; }
    public double? CornerBottomRightPt { get; set; }
    public double? CornerBottomLeftPt { get; set; }
    public PdfHorizontalAlign HorizontalAlign { get; set; }
    public PdfVerticalAlign VerticalAlign { get; set; }
    public double? FixedWidthPt { get; set; }
    public double? FixedHeightPt { get; set; }
    public double? MinWidthPt { get; set; }
    public double? MinHeightPt { get; set; }
    public double? MaxWidthPt { get; set; }
    public double? MaxHeightPt { get; set; }
    public double? AspectRatioValue { get; set; }
    public bool ExtendHorizontalFlag { get; set; }
    public bool ExtendVerticalFlag { get; set; }
    public bool ShrinkFlag { get; set; }
    public bool UnconstrainedFlag { get; set; }
    public bool ClipToBoundsFlag { get; set; }
    public double? OpacityValue { get; set; }
    public PdfTransformSpec? Transform { get; set; }
    public bool? ConditionalVisible { get; set; }
    public string? DebugLabel { get; set; }
    public string? DebugColorHex { get; set; }
    public bool BackgroundGradientIsRadial { get; set; }
    public string? DebugPointerLabel { get; set; }
    public string? DebugPointerColorHex { get; set; }
    public bool AlignStartFlag { get; set; }
    public bool AlignEndFlag { get; set; }
    public PdfLayoutNode Child { get; set; } = PdfEmptyNode.Instance;
}

internal sealed class PdfColumnNode : PdfLayoutNode
{
    public double SpacingPt { get; set; }
    public List<PdfLayoutNode> Items { get; } = [];
}

internal sealed record PdfRowItemNode(bool IsRelative, double SizeOrWeight, PdfLayoutNode Child, bool IsAuto = false);

internal sealed class PdfRowNode : PdfLayoutNode
{
    public double SpacingPt { get; set; }
    public List<PdfRowItemNode> Items { get; } = [];
}

internal sealed record PdfGridItemNode(int ColumnSpan, PdfLayoutNode Child);

internal sealed class PdfGridNode : PdfLayoutNode
{
    public int Columns { get; set; } = 2;
    public double SpacingPt { get; set; } = 8.0;
    public double? HorizontalSpacingPt { get; set; }
    public double? VerticalSpacingPt { get; set; }
    public List<PdfLayoutNode> Items { get; } = [];
    public List<PdfGridItemNode> SpanItems { get; } = [];
}

internal sealed class PdfLayersNode : PdfLayoutNode
{
    public PdfLayoutNode? Primary { get; set; }
    public List<PdfLayoutNode> Underlays { get; } = [];
    public List<PdfLayoutNode> Overlays { get; } = [];
}

internal sealed class PdfKeepTogetherNode(PdfLayoutNode child) : PdfLayoutNode
{
    public PdfLayoutNode Child { get; } = child;
}

internal sealed class PdfEnsureSpaceNode(double minHeightPt, PdfLayoutNode child) : PdfLayoutNode
{
    public double MinHeightPt { get; } = minHeightPt;
    public PdfLayoutNode Child { get; } = child;
}

internal sealed class PdfShowOnceNode(PdfLayoutNode child) : PdfLayoutNode
{
    public PdfLayoutNode Child { get; } = child;
}

internal sealed class PdfPageBreakNode : PdfLayoutNode
{
    public static readonly PdfPageBreakNode Instance = new();
}

internal sealed class PdfRichTextNode(PdfRichTextBuilder builder) : PdfLayoutNode
{
    private readonly bool _canCacheStaticWrap = CanCacheStaticWrap(builder);
    private List<PdfLayoutRichTextRenderer.WrappedRichLine>? _cachedLines;
    private PdfFontFamilyRegistry? _cachedRegistry;
    private Action<PdfTextSpanBuilder>? _cachedPrimaryStyleAction;
    private int _cachedStyleStackCount = -1;
    private double _cachedWidthPt = -1.0;
    private bool _cachedRtl;

    public PdfRichTextBuilder Builder { get; } = builder;

    public List<PdfLayoutRichTextRenderer.WrappedRichLine> GetWrappedLines(
        double availWidthPt,
        PdfFontFamilyRegistry registry,
        Func<string, string>? tokenReplacer,
        bool isRightToLeft,
        IReadOnlyList<Action<PdfTextSpanBuilder>>? defaultStyleActions,
        Func<PdfLayoutNode, double, (double WidthPt, double HeightPt)>? inlineElementMeasurer)
    {
        int styleCount = defaultStyleActions?.Count ?? 0;
        if (_canCacheStaticWrap && styleCount <= 1)
        {
            Action<PdfTextSpanBuilder>? style0 = styleCount == 1 ? defaultStyleActions![0] : null;
            if (_cachedLines is not null &&
                ReferenceEquals(_cachedRegistry, registry) &&
                _cachedStyleStackCount == styleCount &&
                ReferenceEquals(_cachedPrimaryStyleAction, style0) &&
                _cachedRtl == isRightToLeft &&
                Math.Abs(_cachedWidthPt - availWidthPt) < 1e-6)
            {
                return _cachedLines;
            }

            List<PdfLayoutRichTextRenderer.WrappedRichLine> computed =
                PdfLayoutRichTextRenderer.WrapRichText(
                    Builder, availWidthPt, registry, tokenReplacer: null,
                    isRightToLeft, defaultStyleActions, inlineElementMeasurer: null);
            _cachedRegistry = registry;
            _cachedStyleStackCount = styleCount;
            _cachedPrimaryStyleAction = style0;
            _cachedRtl = isRightToLeft;
            _cachedWidthPt = availWidthPt;
            _cachedLines = computed;
            return computed;
        }

        return PdfLayoutRichTextRenderer.WrapRichText(
            Builder, availWidthPt, registry, tokenReplacer,
            isRightToLeft, defaultStyleActions, inlineElementMeasurer);
    }

    private static bool CanCacheStaticWrap(PdfRichTextBuilder b)
    {
        for (int i = 0; i < b.Spans.Count; i++)
        {
            PdfTextSpanBuilder sp = b.Spans[i];
            if (sp.InlineElementNode is not null || sp.Content.Contains('{', StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}

internal sealed class PdfImageNode(byte[] imageBytes, OoxmlImageInfo imageInfo, double? maxWidthPt, double? maxHeightPt, double opacity = 1.0) : PdfLayoutNode
{
    public byte[] ImageBytes { get; } = imageBytes;
    public OoxmlImageInfo ImageInfo { get; } = imageInfo;
    public double? MaxWidthPt { get; } = maxWidthPt;
    public double? MaxHeightPt { get; } = maxHeightPt;
    public double Opacity { get; } = opacity;
}

internal sealed class PdfSvgNode(string svgXml, double widthPt, double heightPt) : PdfLayoutNode
{
    public string SvgXml { get; } = svgXml;
    public double WidthPt { get; } = widthPt;
    public double HeightPt { get; } = heightPt;
}

internal sealed class PdfTableNode(PdfTableBuilder table) : PdfLayoutNode
{
    public PdfTableBuilder Table { get; } = table;
}

internal sealed class PdfChartNode(ChartBuilder chart, double widthPt, double heightPt) : PdfLayoutNode
{
    public ChartBuilder Chart { get; } = chart;
    public double WidthPt { get; } = widthPt;
    public double HeightPt { get; } = heightPt;
}

internal sealed class PdfHorizontalLineNode(double thicknessPt, string colorHex, double? dashLengthPt = null, double? gapLengthPt = null) : PdfLayoutNode
{
    public double ThicknessPt { get; } = thicknessPt;
    public string ColorHex { get; } = colorHex;
    public double? DashLengthPt { get; } = dashLengthPt;
    public double? GapLengthPt { get; } = gapLengthPt;
}

internal sealed class PdfSpacerNode(double heightPt) : PdfLayoutNode
{
    public double HeightPt { get; } = heightPt;
}

internal sealed class PdfEquationNode(string latex, MathEquationOptions options) : PdfLayoutNode
{
    public string Latex { get; } = latex;
    public MathEquationOptions Options { get; } = options;
}
