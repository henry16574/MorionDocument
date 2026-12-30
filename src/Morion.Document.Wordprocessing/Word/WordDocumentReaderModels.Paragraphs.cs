using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Morion.Document.Word;

/// <summary>
/// Cold-path extended run metadata allocated only when rare formatting properties are present.
/// </summary>
internal sealed class WordReadRunExtras
{
    public string? CharacterStyleId { get; init; }
    public string? HighlightColor { get; init; }
    public string? UnderlineStyle { get; init; }
    public string? ShadingFillHex { get; init; }
    public string? Language { get; init; }
    public double? KerningPt { get; init; }
    public double? PositionPt { get; init; }
    public int? CharacterScalePercent { get; init; }
    public string? EmphasisMark { get; init; }
}

/// <summary>
/// Cold-path extended paragraph metadata allocated only when rare layout/numbering/field properties are present.
/// </summary>
internal sealed class WordReadParagraphExtras
{
    public int? OutOfRangeHeadingLevel { get; init; }
    public TextAlignment? OutOfRangeAlignment { get; init; }
    public int? NumberingId { get; init; }
    public int? NumberingLevel { get; init; }
    public string? NumberingFormat { get; init; }
    public string? NumberingLevelText { get; init; }
    public double? SpaceBeforePt { get; init; }
    public double? SpaceAfterPt { get; init; }
    public double? LineSpacingMultiple { get; init; }
    public double? LeftIndentPt { get; init; }
    public double? RightIndentPt { get; init; }
    public double? FirstLineIndentPt { get; init; }
    public double? HangingIndentPt { get; init; }
    public string? ShadingFillHex { get; init; }
    public WordReadBorders? Borders { get; init; }
    public IReadOnlyList<WordReadTabStop>? TabStops { get; init; }
    public IReadOnlyList<WordReadField>? Fields { get; init; }
    public string? VerticalTextAlignment { get; init; }
}

/// <summary>
/// Represents a formatted text run (<c>w:r</c>) within a Word paragraph.
/// </summary>
public sealed class WordReadRun
{
    private const uint FlagBold = 1u << 0;
    private const uint FlagItalic = 1u << 1;
    private const uint FlagUnderline = 1u << 2;
    private const uint FlagStrikethrough = 1u << 3;
    private const uint FlagSubscript = 1u << 4;
    private const uint FlagSuperscript = 1u << 5;
    private const uint FlagAllCaps = 1u << 6;
    private const uint FlagSmallCaps = 1u << 7;
    private const uint FlagDoubleStrikethrough = 1u << 8;
    private const uint FlagVanish = 1u << 9;
    private const uint FlagRightToLeft = 1u << 10;
    private const uint FlagHasGlow = 1u << 11;
    private const uint FlagHasShadow = 1u << 12;
    private const uint FlagHasReflection = 1u << 13;
    private const uint FlagEmboss = 1u << 14;
    private const uint FlagImprint = 1u << 15;
    private const uint FlagOutline = 1u << 16;
    private const uint FlagTextShadow = 1u << 17;
    private const uint FlagSpecVanish = 1u << 18;
    private const uint FlagNoProof = 1u << 19;
    private const uint FlagHasFontSize = 1u << 20;

    private readonly double _fontSizePt;
    private readonly uint _flags;
    private readonly WordReadRunExtras? _extras;

    /// <summary>Initializes a new instance of <see cref="WordReadRun"/>.</summary>
    public WordReadRun(
        string text,
        bool bold = false,
        bool italic = false,
        bool underline = false,
        bool strikethrough = false,
        string? colorHex = null,
        double? fontSizePt = null,
        string? fontName = null,
        string? hyperlinkUri = null,
        string? characterStyleId = null,
        string? highlightColor = null,
        bool isSubscript = false,
        bool isSuperscript = false,
        bool isAllCaps = false,
        bool isSmallCaps = false,
        bool isDoubleStrikethrough = false,
        bool isVanish = false,
        bool isRightToLeft = false,
        string? underlineStyle = null,
        string? shadingFillHex = null,
        string? language = null,
        bool hasGlow = false,
        bool hasShadow = false,
        bool hasReflection = false,
        double? kerningPt = null,
        double? positionPt = null,
        int? characterScalePercent = null,
        string? emphasisMark = null,
        bool isEmboss = false,
        bool isImprint = false,
        bool isOutline = false,
        bool isTextShadow = false,
        bool isSpecVanish = false,
        bool isNoProof = false)
    {
        Text = text;
        ColorHex = colorHex;
        _fontSizePt = fontSizePt ?? 0.0;
        FontName = fontName;
        HyperlinkUri = hyperlinkUri;

        uint flags = 0;
        if (fontSizePt.HasValue) flags |= FlagHasFontSize;
        if (bold) flags |= FlagBold;
        if (italic) flags |= FlagItalic;
        if (underline) flags |= FlagUnderline;
        if (strikethrough) flags |= FlagStrikethrough;
        if (isSubscript) flags |= FlagSubscript;
        if (isSuperscript) flags |= FlagSuperscript;
        if (isAllCaps) flags |= FlagAllCaps;
        if (isSmallCaps) flags |= FlagSmallCaps;
        if (isDoubleStrikethrough) flags |= FlagDoubleStrikethrough;
        if (isVanish) flags |= FlagVanish;
        if (isRightToLeft) flags |= FlagRightToLeft;
        if (hasGlow) flags |= FlagHasGlow;
        if (hasShadow) flags |= FlagHasShadow;
        if (hasReflection) flags |= FlagHasReflection;
        if (isEmboss) flags |= FlagEmboss;
        if (isImprint) flags |= FlagImprint;
        if (isOutline) flags |= FlagOutline;
        if (isTextShadow) flags |= FlagTextShadow;
        if (isSpecVanish) flags |= FlagSpecVanish;
        if (isNoProof) flags |= FlagNoProof;
        _flags = flags;

        if (characterStyleId is not null || highlightColor is not null || underlineStyle is not null ||
            shadingFillHex is not null || language is not null || kerningPt.HasValue ||
            positionPt.HasValue || characterScalePercent.HasValue || emphasisMark is not null)
        {
            _extras = new WordReadRunExtras
            {
                CharacterStyleId = characterStyleId,
                HighlightColor = highlightColor,
                UnderlineStyle = underlineStyle,
                ShadingFillHex = shadingFillHex,
                Language = language,
                KerningPt = kerningPt,
                PositionPt = positionPt,
                CharacterScalePercent = characterScalePercent,
                EmphasisMark = emphasisMark
            };
        }
    }

    /// <summary>Gets the run text.</summary>
    public string Text { get; }

    /// <summary>Gets whether bold formatting (<c>w:b</c>) is enabled.</summary>
    public bool Bold => (_flags & FlagBold) != 0;

    /// <summary>Gets whether italic formatting (<c>w:i</c>) is enabled.</summary>
    public bool Italic => (_flags & FlagItalic) != 0;

    /// <summary>Gets whether underline formatting (<c>w:u</c>) is enabled.</summary>
    public bool Underline => (_flags & FlagUnderline) != 0;

    /// <summary>Gets whether strikethrough formatting (<c>w:strike</c>) is enabled.</summary>
    public bool Strikethrough => (_flags & FlagStrikethrough) != 0;

    /// <summary>Gets the 6-digit uppercase RGB hex text color (without leading <c>'#'</c>), if explicitly specified.</summary>
    public string? ColorHex { get; }

    /// <summary>Gets the font size in points (<c>w:sz / 2</c>), if explicitly specified.</summary>
    public double? FontSizePt => (_flags & FlagHasFontSize) != 0 ? _fontSizePt : null;

    /// <summary>Gets the font family name (<c>w:rFonts</c>), if explicitly specified.</summary>
    public string? FontName { get; }

    /// <summary>Gets the resolved hyperlink URI (external target URL or <c>#anchor</c> bookmark target), if inside a <c>w:hyperlink</c>.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "OOXML hyperlinks may contain relative paths, #bookmark anchors, or custom schemes.")]
    public string? HyperlinkUri { get; }

    /// <summary>Gets the referenced character style identifier (<c>w:rStyle/@w:val</c>), if present.</summary>
    public string? CharacterStyleId => _extras?.CharacterStyleId;

    /// <summary>Gets the highlight color name (<c>w:highlight/@w:val</c>), if present.</summary>
    public string? HighlightColor => _extras?.HighlightColor;

    /// <summary>Gets whether the run is formatted as subscript (<c>w:vertAlign="subscript"</c>).</summary>
    public bool IsSubscript => (_flags & FlagSubscript) != 0;

    /// <summary>Gets whether the run is formatted as superscript (<c>w:vertAlign="superscript"</c>).</summary>
    public bool IsSuperscript => (_flags & FlagSuperscript) != 0;

    /// <summary>Gets whether all-caps formatting (<c>w:caps</c>) is enabled.</summary>
    public bool IsAllCaps => (_flags & FlagAllCaps) != 0;

    /// <summary>Gets whether small-caps formatting (<c>w:smallCaps</c>) is enabled.</summary>
    public bool IsSmallCaps => (_flags & FlagSmallCaps) != 0;

    /// <summary>Gets whether double strikethrough formatting (<c>w:dstrike</c>) is enabled.</summary>
    public bool IsDoubleStrikethrough => (_flags & FlagDoubleStrikethrough) != 0;

    /// <summary>Gets whether hidden/vanish text (<c>w:vanish</c>) is enabled.</summary>
    public bool IsVanish => (_flags & FlagVanish) != 0;

    /// <summary>Gets whether right-to-left run formatting (<c>w:rtl</c>) is enabled.</summary>
    public bool IsRightToLeft => (_flags & FlagRightToLeft) != 0;

    /// <summary>Gets the explicit underline pattern (<c>w:u/@w:val</c>), if specified.</summary>
    public string? UnderlineStyle => _extras?.UnderlineStyle;

    /// <summary>Gets the run background shading 6-digit RGB hex color (<c>w:shd/@w:fill</c>), if present.</summary>
    public string? ShadingFillHex => _extras?.ShadingFillHex;

    /// <summary>Gets the run proofing language tag (<c>w:lang/@w:val</c>), if present.</summary>
    public string? Language => _extras?.Language;

    /// <summary>Gets whether the run carries a Word 2010+ glow effect (<c>w14:glow</c>).</summary>
    public bool HasGlow => (_flags & FlagHasGlow) != 0;

    /// <summary>Gets whether the run carries a Word 2010+ shadow effect (<c>w14:shadow</c>).</summary>
    public bool HasShadow => (_flags & FlagHasShadow) != 0;

    /// <summary>Gets whether the run carries a Word 2010+ reflection effect (<c>w14:reflection</c>).</summary>
    public bool HasReflection => (_flags & FlagHasReflection) != 0;

    /// <summary>Gets the minimum kerning font size in points (<c>w:kern / 2.0</c>), if present.</summary>
    public double? KerningPt => _extras?.KerningPt;

    /// <summary>Gets the vertical baseline position offset in points (<c>w:position / 2.0</c>), if present.</summary>
    public double? PositionPt => _extras?.PositionPt;

    /// <summary>Gets the horizontal character scale percentage (<c>w:w/@w:val</c>), if present.</summary>
    public int? CharacterScalePercent => _extras?.CharacterScalePercent;

    /// <summary>Gets the East Asian emphasis mark (<c>w:em/@w:val</c>), if present.</summary>
    public string? EmphasisMark => _extras?.EmphasisMark;

    /// <summary>Gets whether embossed formatting (<c>w:emboss</c>) is enabled.</summary>
    public bool IsEmboss => (_flags & FlagEmboss) != 0;

    /// <summary>Gets whether imprinted/engraved formatting (<c>w:imprint</c>) is enabled.</summary>
    public bool IsImprint => (_flags & FlagImprint) != 0;

    /// <summary>Gets whether outline character formatting (<c>w:outline</c>) is enabled.</summary>
    public bool IsOutline => (_flags & FlagOutline) != 0;

    /// <summary>Gets whether classic WordprocessingML shadow formatting (<c>w:shadow</c>) is enabled.</summary>
    public bool IsTextShadow => (_flags & FlagTextShadow) != 0;

    /// <summary>Gets whether special hidden formatting (<c>w:specVanish</c>) is enabled.</summary>
    public bool IsSpecVanish => (_flags & FlagSpecVanish) != 0;

    /// <summary>Gets whether proofing is skipped (<c>w:noProof</c>).</summary>
    public bool IsNoProof => (_flags & FlagNoProof) != 0;
}

/// <summary>
/// Represents a parsed Word paragraph (<c>w:p</c>) with style metadata, heading level, alignment, and formatted runs.
/// </summary>
public sealed class WordReadParagraph
{
    private const ulong FlagRtl = 1UL << 0;
    private const ulong FlagKeepNext = 1UL << 1;
    private const ulong FlagKeepLines = 1UL << 2;
    private const ulong FlagPageBreakBefore = 1UL << 3;
    private const ulong FlagContextualSpacing = 1UL << 4;
    private const ulong FlagMirrorIndents = 1UL << 5;
    private const ulong FlagSuppressAutoHyphens = 1UL << 6;
    private const ulong FlagSuppressLineNumbers = 1UL << 7;

    private const int ShiftWidowControl = 8;
    private const int ShiftSnapToGrid = 10;
    private const int ShiftKinsoku = 12;
    private const int ShiftOverflowPunct = 14;
    private const int ShiftTopLinePunct = 16;
    private const int ShiftAutoSpaceDe = 18;
    private const int ShiftAutoSpaceDn = 20;
    private const int ShiftAlignment = 22;
    private const int ShiftHeadingLevel = 25;

    private readonly ulong _packedFlags;
    private readonly WordReadParagraphExtras? _extras;

    /// <summary>Initializes a new instance of <see cref="WordReadParagraph"/>.</summary>
    public WordReadParagraph(
        string text,
        string? styleId,
        int? headingLevel,
        TextAlignment? alignment,
        IReadOnlyList<WordReadRun> runs,
        bool isRightToLeft = false,
        int? numberingId = null,
        int? numberingLevel = null,
        string? numberingFormat = null,
        string? numberingLevelText = null,
        double? spaceBeforePt = null,
        double? spaceAfterPt = null,
        double? lineSpacingMultiple = null,
        double? leftIndentPt = null,
        double? rightIndentPt = null,
        double? firstLineIndentPt = null,
        double? hangingIndentPt = null,
        string? shadingFillHex = null,
        bool keepNext = false,
        bool keepLines = false,
        bool pageBreakBefore = false,
        bool? widowControl = null,
        WordReadBorders? borders = null,
        IReadOnlyList<WordReadTabStop>? tabStops = null,
        IReadOnlyList<WordReadField>? fields = null,
        bool contextualSpacing = false,
        bool mirrorIndents = false,
        bool suppressAutoHyphens = false,
        bool suppressLineNumbers = false,
        bool? snapToGrid = null,
        string? verticalTextAlignment = null,
        bool? kinsoku = null,
        bool? overflowPunctuation = null,
        bool? topLinePunctuation = null,
        bool? autoSpaceEastAsiaAndLatin = null,
        bool? autoSpaceEastAsiaAndNumbers = null)
    {
        Text = text;
        StyleId = styleId;
        Runs = runs;

        ulong packed = 0;
        if (isRightToLeft) packed |= FlagRtl;
        if (keepNext) packed |= FlagKeepNext;
        if (keepLines) packed |= FlagKeepLines;
        if (pageBreakBefore) packed |= FlagPageBreakBefore;
        if (contextualSpacing) packed |= FlagContextualSpacing;
        if (mirrorIndents) packed |= FlagMirrorIndents;
        if (suppressAutoHyphens) packed |= FlagSuppressAutoHyphens;
        if (suppressLineNumbers) packed |= FlagSuppressLineNumbers;

        packed |= PackTriState(widowControl, ShiftWidowControl);
        packed |= PackTriState(snapToGrid, ShiftSnapToGrid);
        packed |= PackTriState(kinsoku, ShiftKinsoku);
        packed |= PackTriState(overflowPunctuation, ShiftOverflowPunct);
        packed |= PackTriState(topLinePunctuation, ShiftTopLinePunct);
        packed |= PackTriState(autoSpaceEastAsiaAndLatin, ShiftAutoSpaceDe);
        packed |= PackTriState(autoSpaceEastAsiaAndNumbers, ShiftAutoSpaceDn);

        TextAlignment? overflowAlignment = null;
        if (alignment is { } alignVal)
        {
            int rawAlign = (int)alignVal;
            if ((uint)rawAlign <= 5u)
            {
                packed |= (ulong)(rawAlign + 1) << ShiftAlignment;
            }
            else
            {
                packed |= 0x7UL << ShiftAlignment;
                overflowAlignment = alignVal;
            }
        }

        int? overflowHeading = null;
        if (headingLevel is { } hl)
        {
            if (hl is >= 1 and <= 9)
            {
                packed |= (ulong)hl << ShiftHeadingLevel;
            }
            else
            {
                packed |= 0xFUL << ShiftHeadingLevel;
                overflowHeading = hl;
            }
        }

        _packedFlags = packed;

        bool hasTabStops = tabStops is { Count: > 0 };
        bool hasFields = fields is { Count: > 0 };
        if (overflowHeading.HasValue || overflowAlignment.HasValue || numberingId.HasValue || numberingLevel.HasValue ||
            numberingFormat is not null || numberingLevelText is not null ||
            spaceBeforePt.HasValue || spaceAfterPt.HasValue || lineSpacingMultiple.HasValue ||
            leftIndentPt.HasValue || rightIndentPt.HasValue || firstLineIndentPt.HasValue ||
            hangingIndentPt.HasValue || shadingFillHex is not null || borders is not null ||
            hasTabStops || hasFields || verticalTextAlignment is not null)
        {
            _extras = new WordReadParagraphExtras
            {
                OutOfRangeHeadingLevel = overflowHeading,
                OutOfRangeAlignment = overflowAlignment,
                NumberingId = numberingId,
                NumberingLevel = numberingLevel,
                NumberingFormat = numberingFormat,
                NumberingLevelText = numberingLevelText,
                SpaceBeforePt = spaceBeforePt,
                SpaceAfterPt = spaceAfterPt,
                LineSpacingMultiple = lineSpacingMultiple,
                LeftIndentPt = leftIndentPt,
                RightIndentPt = rightIndentPt,
                FirstLineIndentPt = firstLineIndentPt,
                HangingIndentPt = hangingIndentPt,
                ShadingFillHex = shadingFillHex,
                Borders = borders,
                TabStops = hasTabStops ? tabStops : null,
                Fields = hasFields ? fields : null,
                VerticalTextAlignment = verticalTextAlignment
            };
        }
    }

    private static ulong PackTriState(bool? value, int shift) =>
        value.HasValue ? (value.Value ? 2UL : 1UL) << shift : 0UL;

    private bool? UnpackTriState(int shift) => ((_packedFlags >> shift) & 0x3UL) switch
    {
        1UL => false,
        2UL => true,
        _ => null
    };

    /// <summary>Gets the concatenated visible text of all runs in this paragraph.</summary>
    public string Text { get; }

    /// <summary>Gets the paragraph style identifier (<c>w:pStyle/@w:val</c>), if present.</summary>
    public string? StyleId { get; }

    /// <summary>Gets the 1-based heading level (<c>1..9</c>) inferred from <c>w:outlineLvl</c> or heading style, or <see langword="null"/> for body paragraphs.</summary>
    public int? HeadingLevel
    {
        get
        {
            uint encoded = (uint)((_packedFlags >> ShiftHeadingLevel) & 0xFUL);
            if (encoded == 0) return null;
            return encoded == 15 ? _extras?.OutOfRangeHeadingLevel : (int)encoded;
        }
    }

    /// <summary>Gets the horizontal paragraph alignment (<c>w:jc</c>), if explicitly set.</summary>
    public TextAlignment? Alignment
    {
        get
        {
            uint encoded = (uint)((_packedFlags >> ShiftAlignment) & 0x7UL);
            if (encoded == 0) return null;
            return encoded == 7 ? _extras?.OutOfRangeAlignment : (TextAlignment)(encoded - 1);
        }
    }

    /// <summary>Gets the formatted runs belonging to this paragraph.</summary>
    public IReadOnlyList<WordReadRun> Runs { get; }

    /// <summary>Gets whether the paragraph specifies right-to-left bidirectional flow (<c>&lt;w:pPr&gt;&lt;w:bidi/&gt;</c>).</summary>
    public bool IsRightToLeft => (_packedFlags & FlagRtl) != 0;

    /// <summary>Gets the numbering instance identifier (<c>w:numPr/w:numId</c>), if this paragraph is a list item.</summary>
    public int? NumberingId => _extras?.NumberingId;

    /// <summary>Gets the 0-based list indentation level (<c>w:numPr/w:ilvl</c>), if present.</summary>
    public int? NumberingLevel => _extras?.NumberingLevel;

    /// <summary>Gets the resolved numbering format (<c>w:numFmt/@w:val</c>, for example <c>"bullet"</c> or <c>"decimal"</c>) from <c>word/numbering.xml</c>.</summary>
    public string? NumberingFormat => _extras?.NumberingFormat;

    /// <summary>Gets the resolved numbering level text pattern (<c>w:lvlText/@w:val</c>) from <c>word/numbering.xml</c>.</summary>
    public string? NumberingLevelText => _extras?.NumberingLevelText;

    /// <summary>Gets the paragraph spacing before in points (<c>w:spacing/@w:before / 20.0</c>).</summary>
    public double? SpaceBeforePt => _extras?.SpaceBeforePt;

    /// <summary>Gets the paragraph spacing after in points (<c>w:spacing/@w:after / 20.0</c>).</summary>
    public double? SpaceAfterPt => _extras?.SpaceAfterPt;

    /// <summary>Gets the auto line spacing multiple (<c>w:spacing/@w:line / 240.0</c>), when <c>lineRule="auto"</c>.</summary>
    public double? LineSpacingMultiple => _extras?.LineSpacingMultiple;

    /// <summary>Gets the left indentation in points (<c>w:ind/@w:left / 20.0</c>).</summary>
    public double? LeftIndentPt => _extras?.LeftIndentPt;

    /// <summary>Gets the right indentation in points (<c>w:ind/@w:right / 20.0</c>).</summary>
    public double? RightIndentPt => _extras?.RightIndentPt;

    /// <summary>Gets the first-line indentation in points (<c>w:ind/@w:firstLine / 20.0</c>).</summary>
    public double? FirstLineIndentPt => _extras?.FirstLineIndentPt;

    /// <summary>Gets the hanging indentation in points (<c>w:ind/@w:hanging / 20.0</c>).</summary>
    public double? HangingIndentPt => _extras?.HangingIndentPt;

    /// <summary>Gets the paragraph shading 6-digit RGB hex color (<c>w:shd/@w:fill</c>), if present.</summary>
    public string? ShadingFillHex => _extras?.ShadingFillHex;

    /// <summary>Gets whether <c>w:keepNext</c> is enabled.</summary>
    public bool KeepNext => (_packedFlags & FlagKeepNext) != 0;

    /// <summary>Gets whether <c>w:keepLines</c> is enabled.</summary>
    public bool KeepLines => (_packedFlags & FlagKeepLines) != 0;

    /// <summary>Gets whether <c>w:pageBreakBefore</c> is enabled.</summary>
    public bool PageBreakBefore => (_packedFlags & FlagPageBreakBefore) != 0;

    /// <summary>Gets the explicit <c>w:widowControl</c> flag, if specified.</summary>
    public bool? WidowControl => UnpackTriState(ShiftWidowControl);

    /// <summary>Gets parsed paragraph borders (<c>w:pBdr</c>), if present.</summary>
    public WordReadBorders? Borders => _extras?.Borders;

    /// <summary>Gets custom tab stops (<c>w:tabs/w:tab</c>) defined on this paragraph.</summary>
    public IReadOnlyList<WordReadTabStop> TabStops => _extras?.TabStops ?? Array.Empty<WordReadTabStop>();

    /// <summary>Gets fields (<c>w:fldChar</c>/<c>w:instrText</c> or <c>w:fldSimple</c>) present inside this paragraph.</summary>
    public IReadOnlyList<WordReadField> Fields => _extras?.Fields ?? Array.Empty<WordReadField>();

    /// <summary>Gets whether <c>w:contextualSpacing</c> is enabled.</summary>
    public bool ContextualSpacing => (_packedFlags & FlagContextualSpacing) != 0;

    /// <summary>Gets whether <c>w:mirrorIndents</c> is enabled.</summary>
    public bool MirrorIndents => (_packedFlags & FlagMirrorIndents) != 0;

    /// <summary>Gets whether <c>w:suppressAutoHyphens</c> is enabled.</summary>
    public bool SuppressAutoHyphens => (_packedFlags & FlagSuppressAutoHyphens) != 0;

    /// <summary>Gets whether <c>w:suppressLineNumbers</c> is enabled.</summary>
    public bool SuppressLineNumbers => (_packedFlags & FlagSuppressLineNumbers) != 0;

    /// <summary>Gets the explicit <c>w:snapToGrid</c> flag, if specified.</summary>
    public bool? SnapToGrid => UnpackTriState(ShiftSnapToGrid);

    /// <summary>Gets the vertical line character alignment (<c>w:textAlignment/@w:val</c>), if specified.</summary>
    public string? VerticalTextAlignment => _extras?.VerticalTextAlignment;

    /// <summary>Gets the explicit <c>w:kinsoku</c> flag, if specified.</summary>
    public bool? Kinsoku => UnpackTriState(ShiftKinsoku);

    /// <summary>Gets the explicit <c>w:overflowPunct</c> flag, if specified.</summary>
    public bool? OverflowPunctuation => UnpackTriState(ShiftOverflowPunct);

    /// <summary>Gets the explicit <c>w:topLinePunct</c> flag, if specified.</summary>
    public bool? TopLinePunctuation => UnpackTriState(ShiftTopLinePunct);

    /// <summary>Gets the explicit <c>w:autoSpaceDE</c> flag, if specified.</summary>
    public bool? AutoSpaceEastAsiaAndLatin => UnpackTriState(ShiftAutoSpaceDe);

    /// <summary>Gets the explicit <c>w:autoSpaceDN</c> flag, if specified.</summary>
    public bool? AutoSpaceEastAsiaAndNumbers => UnpackTriState(ShiftAutoSpaceDn);
}
