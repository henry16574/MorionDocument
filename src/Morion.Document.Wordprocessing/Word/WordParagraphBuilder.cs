using System;
using System.Collections.Generic;
using Morion.Document.Equations;

namespace Morion.Document.Word;

internal enum WordRunKind
{
    Text = 0,
    LineBreak = 1,
    FieldPage = 2,
    FieldNumPages = 3,
    CrossReference = 4,
    ExternalHyperlink = 5,
    InternalLink = 6,
    FootnoteReference = 7,
    CommentRange = 8,
    Equation = 9,
    Tab = 10,
    EndnoteReference = 11,
    GenericField = 12,
    EditableRangeStart = 13,
    EditableRangeEnd = 14,
    LegacyFormField = 15,
    RichFootnoteReference = 16,
    RichEndnoteReference = 17,
    RichCommentRange = 18,
    SmartTag = 19
}

/// <summary>
/// Fluent builder for formatting a Word text run (<c>w:r</c>).
/// </summary>
public sealed partial class WordRunBuilder
{
    internal WordRunBuilder(string text, WordRunKind kind = WordRunKind.Text)
    {
        Text = text;
        Kind = kind;
    }

    internal string Text { get; }
    internal WordRunKind Kind { get; }
    internal bool IsBold { get; private set; }
    internal bool IsItalic { get; private set; }
    internal bool IsUnderline { get; private set; }
    internal WordUnderlineStyle? UnderlineStyleValue { get; private set; }
    internal bool IsStrikethrough { get; private set; }
    internal bool IsDoubleStrikethrough { get; private set; }
    internal bool IsAllCaps { get; private set; }
    internal bool IsSmallCaps { get; private set; }
    internal bool IsVanish { get; private set; }
    internal bool IsRightToLeft { get; private set; }
    internal bool IsSubscript { get; private set; }
    internal bool IsSuperscript { get; private set; }
    internal double? FontSizePt { get; private set; }
    internal string? AsciiFont { get; private set; }
    internal string? EastAsiaFont { get; private set; }
    internal string? ColorHex { get; private set; }
    internal string? ShadingFillHex { get; private set; }
    internal string? LanguageLatin { get; private set; }
    internal string? LanguageEastAsia { get; private set; }
    internal string? LanguageBidi { get; private set; }
    internal WordHighlightColor HighlightValue { get; private set; } = WordHighlightColor.None;
    internal string? CharacterStyleId { get; set; }
    internal string? BookmarkName { get; set; }
    internal WordCrossReferenceKind CrossRefKind { get; set; }
    internal string? HyperlinkTarget { get; set; }
    internal string? FootnoteText { get; set; }
    internal string? EndnoteText { get; set; }
    internal string? FieldInstruction { get; set; }
    internal int PermId { get; set; }
    internal WordRangePermissionGroup PermEditorGroup { get; set; } = WordRangePermissionGroup.Everyone;
    internal string? PermEditor { get; set; }
    internal string? CommentText { get; set; }
    internal string? CommentAuthor { get; set; }
    internal string? CommentInitials { get; set; }
    internal DateTime? CommentDateUtc { get; set; }
    internal MathEquationOptions? EquationOptions { get; set; }
    internal WordRunTextEffects? TextEffectsValue { get; set; }
    internal WordLegacyFormFieldDefinition? LegacyFormField { get; set; }
    internal IReadOnlyList<WordParagraphBuilder>? RichNoteParagraphs { get; set; }
    internal WordThreadedCommentOptions? ThreadedCommentOptions { get; set; }
    internal int? ExplicitCommentId { get; set; }

    /// <summary>Performs the bold operation.</summary>
    public WordRunBuilder Bold(bool bold = true) { IsBold = bold; return this; }
    /// <summary>Performs the italic operation.</summary>
    public WordRunBuilder Italic(bool italic = true) { IsItalic = italic; return this; }
    /// <summary>Performs the underline operation.</summary>
    public WordRunBuilder Underline(bool underline = true)
    {
        IsUnderline = underline;
        UnderlineStyleValue = underline ? WordUnderlineStyle.Single : null;
        return this;
    }

    /// <summary>Sets a specific Word underline pattern (<c>w:u/@w:val</c>).</summary>
    public WordRunBuilder Underline(WordUnderlineStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported underline style.");
        }

        UnderlineStyleValue = style;
        IsUnderline = style != WordUnderlineStyle.None;
        return this;
    }

    /// <summary>Performs the strikethrough operation.</summary>
    public WordRunBuilder Strikethrough(bool strikethrough = true) { IsStrikethrough = strikethrough; return this; }
    /// <summary>Sets double strikethrough formatting (<c>w:dstrike</c>).</summary>
    public WordRunBuilder DoubleStrikethrough(bool doubleStrikethrough = true) { IsDoubleStrikethrough = doubleStrikethrough; return this; }
    /// <summary>Sets all-caps formatting (<c>w:caps</c>).</summary>
    public WordRunBuilder AllCaps(bool caps = true) { IsAllCaps = caps; return this; }
    /// <summary>Sets small-caps formatting (<c>w:smallCaps</c>).</summary>
    public WordRunBuilder SmallCaps(bool smallCaps = true) { IsSmallCaps = smallCaps; return this; }
    /// <summary>Marks run text as hidden/vanished (<c>w:vanish</c>).</summary>
    public WordRunBuilder Vanish(bool vanish = true) { IsVanish = vanish; return this; }
    /// <summary>Marks run text as right-to-left (<c>w:rtl</c>).</summary>
    public WordRunBuilder RightToLeft(bool rtl = true) { IsRightToLeft = rtl; return this; }
    /// <summary>Sets run-level background shading (<c>w:rPr/w:shd</c>).</summary>
    public WordRunBuilder Shading(string fillHex) { ShadingFillHex = DocumentColor.NormalizeHex(fillHex); return this; }
    /// <summary>Sets the referenced character style identifier (<c>w:rStyle</c>).</summary>
    public WordRunBuilder Style(string characterStyleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterStyleId);
        CharacterStyleId = characterStyleId.Trim();
        return this;
    }

    /// <summary>Sets run-level proofing language tags (<c>w:lang</c>).</summary>
    public WordRunBuilder Language(string? latin, string? eastAsia = null, string? bidi = null)
    {
        LanguageLatin = string.IsNullOrWhiteSpace(latin) ? null : latin.Trim();
        LanguageEastAsia = string.IsNullOrWhiteSpace(eastAsia) ? null : eastAsia.Trim();
        LanguageBidi = string.IsNullOrWhiteSpace(bidi) ? null : bidi.Trim();
        return this;
    }
    /// <summary>將文字執行設為下標（<c>w:vertAlign="subscript"</c>）。</summary>
    public WordRunBuilder Subscript(bool subscript = true) { IsSubscript = subscript; if (subscript) IsSuperscript = false; return this; }
    /// <summary>將文字執行設為上標（<c>w:vertAlign="superscript"</c>）。</summary>
    public WordRunBuilder Superscript(bool superscript = true) { IsSuperscript = superscript; if (superscript) IsSubscript = false; return this; }
    /// <summary>Performs the font size operation.</summary>
    public WordRunBuilder FontSize(double pt)
    {
        if (!double.IsFinite(pt) || !(pt > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Font size must be a positive finite number.");
        }

        FontSizePt = pt;
        return this;
    }

    /// <summary>Performs the font family operation.</summary>
    public WordRunBuilder FontFamily(string ascii, string? eastAsia = null)
    {
        AsciiFont = ascii;
        EastAsiaFont = eastAsia ?? ascii;
        return this;
    }

    /// <summary>Performs the color operation.</summary>
    public WordRunBuilder Color(string hex)
    {
        ColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>Performs the highlight operation.</summary>
    public WordRunBuilder Highlight(WordHighlightColor color)
    {
        HighlightValue = color;
        return this;
    }

    /// <summary>Applies a Word 2010+ glow typography effect (<c>w14:glow</c>) to this run.</summary>
    public WordRunBuilder Glow(double radiusPt, string colorHex, double alphaPercent = 40.0)
    {
        if (!double.IsFinite(radiusPt) || !(radiusPt > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(radiusPt), radiusPt, "Glow radius must be positive.");
        }

        if (!double.IsFinite(alphaPercent))
        {
            throw new ArgumentOutOfRangeException(nameof(alphaPercent), alphaPercent, "Glow alpha percentage must be finite.");
        }

        TextEffectsValue ??= new WordRunTextEffects();
        TextEffectsValue.Glow = new WordTextGlowEffect(radiusPt, DocumentColor.NormalizeHex(colorHex), Math.Clamp(alphaPercent, 0.0, 100.0));
        return this;
    }

    /// <summary>Applies a Word 2010+ drop-shadow typography effect (<c>w14:shadow</c>) to this run.</summary>
    public WordRunBuilder Shadow(
        double blurRadiusPt = 4.0,
        double distancePt = 3.0,
        double directionDegrees = 45.0,
        string colorHex = "000000",
        double alphaPercent = 43.0)
    {
        ValidateFinite(blurRadiusPt, nameof(blurRadiusPt));
        ValidateFinite(distancePt, nameof(distancePt));
        ValidateFinite(directionDegrees, nameof(directionDegrees));
        ValidateFinite(alphaPercent, nameof(alphaPercent));

        TextEffectsValue ??= new WordRunTextEffects();
        TextEffectsValue.Shadow = new WordTextShadowEffect(
            Math.Max(0.0, blurRadiusPt),
            Math.Max(0.0, distancePt),
            directionDegrees,
            DocumentColor.NormalizeHex(colorHex),
            Math.Clamp(alphaPercent, 0.0, 100.0));
        return this;
    }

    /// <summary>Applies a Word 2010+ reflection typography effect (<c>w14:reflection</c>) to this run.</summary>
    public WordRunBuilder Reflection(
        double blurRadiusPt = 0.5,
        double startAlphaPercent = 50.0,
        double endAlphaPercent = 0.3,
        double endPositionPercent = 55.0,
        double distancePt = 0.0)
    {
        ValidateFinite(blurRadiusPt, nameof(blurRadiusPt));
        ValidateFinite(startAlphaPercent, nameof(startAlphaPercent));
        ValidateFinite(endAlphaPercent, nameof(endAlphaPercent));
        ValidateFinite(endPositionPercent, nameof(endPositionPercent));
        ValidateFinite(distancePt, nameof(distancePt));

        TextEffectsValue ??= new WordRunTextEffects();
        TextEffectsValue.Reflection = new WordTextReflectionEffect(
            Math.Max(0.0, blurRadiusPt),
            Math.Clamp(startAlphaPercent, 0.0, 100.0),
            Math.Clamp(endAlphaPercent, 0.0, 100.0),
            Math.Clamp(endPositionPercent, 0.0, 100.0),
            Math.Max(0.0, distancePt));
        return this;
    }

    private static void ValidateFinite(double value, string paramName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be finite.");
        }
    }

    /// <summary>Attaches a preconfigured <see cref="WordRunTextEffects"/> bundle to this run.</summary>
    public WordRunBuilder WithTextEffects(WordRunTextEffects? effects)
    {
        TextEffectsValue = effects;
        return this;
    }
}

/// <summary>
/// Fluent builder for a Word paragraph (<c>w:p</c>).
/// </summary>
public sealed partial class WordParagraphBuilder
{
    private List<WordRunBuilder>? _runs;
    private List<string>? _bookmarkNames;
    private List<WordTabStopDefinition>? _tabStops;

    internal string? SinglePlainText { get; private set; }
    internal WordRunBuilder? SingleRun { get; private set; }
    internal bool HasSinglePlainText => _runs is null && SingleRun is null && SinglePlainText is not null;
    internal bool HasSingleRun => _runs is null && SingleRun is not null;
    internal bool HasNoRuns => _runs is null ? (SingleRun is null && SinglePlainText is null) : _runs.Count == 0;
    internal List<WordRunBuilder> Runs => _runs ??= MaterializeRuns();
    internal string? StyleId { get; set; }
    internal TextAlignment? Alignment { get; private set; }
    internal double? SpaceBeforePt { get; private set; }
    internal double? SpaceAfterPt { get; private set; }
    internal double? LineSpacingMultiple { get; private set; }
    internal double? LeftIndentPt { get; private set; }
    internal double? RightIndentPt { get; private set; }
    internal double? FirstLineIndentPtValue { get; private set; }
    internal double? HangingIndentPt { get; private set; }
    internal string? ShadingFillHex { get; private set; }
    internal WordBorderEdge? TopBorderEdge { get; private set; }
    internal string? LeftBorderColorHex { get; private set; }
    internal double LeftBorderWidthPt { get; private set; } = 3.0;
    internal WordBorderStyle LeftBorderStyle { get; private set; } = WordBorderStyle.Single;
    internal string? BottomBorderColorHex { get; private set; }
    internal double BottomBorderWidthPt { get; private set; } = 1.0;
    internal WordBorderStyle BottomBorderStyle { get; private set; } = WordBorderStyle.Single;
    internal WordBorderEdge? RightBorderEdge { get; private set; }
    internal bool KeepNextValue { get; private set; }
    internal bool KeepLinesValue { get; private set; }
    internal bool PageBreakBeforeValue { get; private set; }
    internal bool? WidowControlValue { get; private set; }
    internal bool IsRightToLeftValue { get; private set; }
    /// <summary>Gets or sets the is right to left.</summary>
    public bool IsRightToLeft => IsRightToLeftValue;
    internal int? NumberingId { get; set; }
    internal int? NumberingLevel { get; set; }
    internal int? OutlineLevel { get; set; }
    internal bool HasBookmarks => _bookmarkNames is { Count: > 0 };
    internal List<string> BookmarkNames => _bookmarkNames ??= new List<string>(1);
    internal bool HasTabStops => _tabStops is { Count: > 0 };
    internal List<WordTabStopDefinition> TabStops => _tabStops ??= new List<WordTabStopDefinition>(2);

    internal void SetSingleRun(WordRunBuilder run)
    {
        if (_runs is null && SinglePlainText is null && SingleRun is null)
        {
            SingleRun = run;
            return;
        }

        Runs.Add(run);
    }

    private List<WordRunBuilder> MaterializeRuns()
    {
        var list = new List<WordRunBuilder>(2);
        if (SinglePlainText is not null)
        {
            list.Add(new WordRunBuilder(SinglePlainText));
            SinglePlainText = null;
        }
        else if (SingleRun is not null)
        {
            list.Add(SingleRun);
            SingleRun = null;
        }

        return list;
    }

    /// <summary>Performs the add text operation.</summary>
    public WordParagraphBuilder AddText(string text)
    {
        if (_runs is null && SingleRun is null && SinglePlainText is null)
        {
            SinglePlainText = text;
            return this;
        }

        Runs.Add(new WordRunBuilder(text));
        return this;
    }

    /// <summary>Performs the add run operation.</summary>
    public WordParagraphBuilder AddRun(string text, Action<WordRunBuilder>? configure = null)
    {
        if (configure is null && _runs is null && SingleRun is null && SinglePlainText is null)
        {
            SinglePlainText = text;
            return this;
        }

        var run = new WordRunBuilder(text);
        configure?.Invoke(run);
        if (_runs is null && SingleRun is null && SinglePlainText is null)
        {
            SingleRun = run;
            return this;
        }

        Runs.Add(run);
        return this;
    }

    /// <summary>Performs the add line break operation.</summary>
    public WordParagraphBuilder AddLineBreak()
    {
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.LineBreak));
        return this;
    }

    /// <summary>Appends a literal tab character (<c>w:tab</c>) inside a run.</summary>
    public WordParagraphBuilder AddTab()
    {
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.Tab));
        return this;
    }

    /// <summary>Appends a generic WordprocessingML complex field code (<c>DATE</c>, <c>SEQ</c>, <c>STYLEREF</c>, <c>IF</c>, <c>DOCPROPERTY</c>, <c>MERGEFIELD</c>, <c>XE</c>, <c>INDEX</c>, etc.).</summary>
    public WordParagraphBuilder AddField(
        string instruction,
        string displayText = "",
        Action<WordRunBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instruction);
        string trimmed = instruction.Trim();
        var run = new WordRunBuilder(displayText ?? string.Empty, WordRunKind.GenericField)
        {
            FieldInstruction = " " + OoxmlXmlSecurity.StripInvalidXmlChars(trimmed) + " "
        };
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>Appends an endnote reference mark and registers the endnote body in <c>word/endnotes.xml</c>.</summary>
    public WordParagraphBuilder AddEndnote(string endnoteText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endnoteText);
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.EndnoteReference)
        {
            EndnoteText = OoxmlXmlSecurity.StripInvalidXmlChars(endnoteText)
        });
        return this;
    }

    /// <summary>Inserts an inline editable range permission start marker (<c>w:permStart</c>).</summary>
    public WordParagraphBuilder BeginEditableRange(
        int id,
        WordRangePermissionGroup editorGroup = WordRangePermissionGroup.Everyone,
        string? editor = null)
    {
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.EditableRangeStart)
        {
            PermId = id,
            PermEditorGroup = editorGroup,
            PermEditor = editor
        });
        return this;
    }

    /// <summary>Inserts an inline editable range permission end marker (<c>w:permEnd</c>).</summary>
    public WordParagraphBuilder EndEditableRange(int id)
    {
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.EditableRangeEnd) { PermId = id });
        return this;
    }

    /// <summary>Performs the add page number field operation.</summary>
    public WordParagraphBuilder AddPageNumberField(Action<WordRunBuilder>? configure = null)
    {
        var run = new WordRunBuilder(string.Empty, WordRunKind.FieldPage);
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>Performs the add total pages field operation.</summary>
    public WordParagraphBuilder AddTotalPagesField(Action<WordRunBuilder>? configure = null)
    {
        var run = new WordRunBuilder(string.Empty, WordRunKind.FieldNumPages);
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>Sets the paragraph style identifier (<c>w:pStyle</c>).</summary>
    public WordParagraphBuilder Style(string styleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        StyleId = styleId.Trim();
        return this;
    }

    /// <summary>Performs the align operation.</summary>
    public WordParagraphBuilder Align(TextAlignment alignment) { Alignment = alignment; return this; }
    /// <summary>Performs the spacing before pt operation.</summary>
    public WordParagraphBuilder SpacingBeforePt(double pt)
    {
        ValidateNonNegativeFinite(pt, nameof(pt));
        SpaceBeforePt = pt;
        return this;
    }
    /// <summary>Performs the spacing after pt operation.</summary>
    public WordParagraphBuilder SpacingAfterPt(double pt)
    {
        ValidateNonNegativeFinite(pt, nameof(pt));
        SpaceAfterPt = pt;
        return this;
    }
    /// <summary>Performs the line spacing operation.</summary>
    public WordParagraphBuilder LineSpacing(double multiple)
    {
        if (!double.IsFinite(multiple) || !(multiple > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(multiple), multiple, "Line spacing multiple must be a positive finite number.");
        }

        LineSpacingMultiple = multiple;
        return this;
    }
    /// <summary>Performs the indent left pt operation.</summary>
    public WordParagraphBuilder IndentLeftPt(double pt)
    {
        ValidateFinite(pt, nameof(pt));
        LeftIndentPt = pt;
        return this;
    }
    /// <summary>Sets the right paragraph indentation in points (<c>w:ind/@w:right</c>).</summary>
    public WordParagraphBuilder IndentRightPt(double pt)
    {
        ValidateFinite(pt, nameof(pt));
        RightIndentPt = pt;
        return this;
    }
    /// <summary>Sets the first-line indentation in points (<c>w:ind/@w:firstLine</c>).</summary>
    public WordParagraphBuilder FirstLineIndentPt(double pt)
    {
        ValidateNonNegativeFinite(pt, nameof(pt));
        FirstLineIndentPtValue = pt;
        return this;
    }
    /// <summary>Performs the hanging pt operation.</summary>
    public WordParagraphBuilder HangingPt(double pt)
    {
        ValidateNonNegativeFinite(pt, nameof(pt));
        HangingIndentPt = pt;
        return this;
    }
    /// <summary>Performs the shading operation.</summary>
    public WordParagraphBuilder Shading(string fillHex) { ShadingFillHex = DocumentColor.NormalizeHex(fillHex); return this; }

    /// <summary>Sets the top paragraph border (<c>w:pBdr/w:top</c>).</summary>
    public WordParagraphBuilder TopBorder(string colorHex, double widthPt = 1.0, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        TopBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt, SpacePt: 4);
        return this;
    }

    /// <summary>Performs the left border operation.</summary>
    public WordParagraphBuilder LeftBorder(string colorHex, double widthPt = 3.0) =>
        LeftBorder(colorHex, widthPt, WordBorderStyle.Single);

    /// <summary>Sets the left paragraph border with an explicit line style (<c>w:pBdr/w:left</c>).</summary>
    public WordParagraphBuilder LeftBorder(string colorHex, double widthPt, WordBorderStyle style)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        LeftBorderColorHex = DocumentColor.NormalizeHex(colorHex);
        LeftBorderWidthPt = widthPt;
        LeftBorderStyle = style;
        return this;
    }

    /// <summary>Performs the bottom border operation.</summary>
    public WordParagraphBuilder BottomBorder(string colorHex, double widthPt = 1.0) =>
        BottomBorder(colorHex, widthPt, WordBorderStyle.Single);

    /// <summary>Sets the bottom paragraph border with an explicit line style (<c>w:pBdr/w:bottom</c>).</summary>
    public WordParagraphBuilder BottomBorder(string colorHex, double widthPt, WordBorderStyle style)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        BottomBorderColorHex = DocumentColor.NormalizeHex(colorHex);
        BottomBorderWidthPt = widthPt;
        BottomBorderStyle = style;
        return this;
    }

    /// <summary>Sets the right paragraph border (<c>w:pBdr/w:right</c>).</summary>
    public WordParagraphBuilder RightBorder(string colorHex, double widthPt = 1.0, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        RightBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt, SpacePt: 8);
        return this;
    }

    private static void ValidateFinite(double value, string paramName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be finite.");
        }
    }

    private static void ValidateNonNegativeFinite(double value, string paramName)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a non-negative finite number.");
        }
    }

    /// <summary>Adds a custom tab stop (<c>w:tabs/w:tab</c>) at <paramref name="positionPt"/> points.</summary>
    public WordParagraphBuilder AddTabStop(
        double positionPt,
        WordTabAlignment alignment = WordTabAlignment.Left,
        WordTabStopLeader leader = WordTabStopLeader.None)
    {
        if (!double.IsFinite(positionPt) || positionPt < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(positionPt), positionPt, "Tab stop position must be non-negative.");
        }

        TabStops.Add(new WordTabStopDefinition(positionPt, alignment, leader));
        return this;
    }

    /// <summary>Performs the keep next operation.</summary>
    public WordParagraphBuilder KeepNext(bool keepNext = true) { KeepNextValue = keepNext; return this; }
    /// <summary>Keeps all lines of the paragraph together on the same page (<c>w:keepLines</c>).</summary>
    public WordParagraphBuilder KeepLines(bool keepLines = true) { KeepLinesValue = keepLines; return this; }
    /// <summary>Forces a page break immediately before this paragraph (<c>w:pageBreakBefore</c>).</summary>
    public WordParagraphBuilder PageBreakBefore(bool pageBreakBefore = true) { PageBreakBeforeValue = pageBreakBefore; return this; }
    /// <summary>Controls widow/orphan line prevention (<c>w:widowControl</c>).</summary>
    public WordParagraphBuilder WidowControl(bool widowControl = true) { WidowControlValue = widowControl; return this; }
    /// <summary>Performs the right to left operation.</summary>
    public WordParagraphBuilder RightToLeft(bool rightToLeft = true) { IsRightToLeftValue = rightToLeft; return this; }

    /// <summary>
    /// Attaches a named bookmark (<c>w:bookmarkStart</c>/<c>w:bookmarkEnd</c>) spanning this paragraph.
    /// </summary>
    public WordParagraphBuilder WithBookmark(string name)
    {
        string sanitized = WordAdvancedHelper.SanitizeBookmarkName(name);
        if (!BookmarkNames.Contains(sanitized, StringComparer.Ordinal))
        {
            BookmarkNames.Add(sanitized);
        }

        return this;
    }

    /// <summary>
    /// Appends a clickable cross-reference field (<c>REF</c> or <c>PAGEREF</c>) targeting a bookmark.
    /// </summary>
    public WordParagraphBuilder AddCrossReference(
        string bookmarkName,
        WordCrossReferenceKind kind = WordCrossReferenceKind.Text,
        string? fallbackText = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported cross-reference kind.");
        }

        string sanitized = WordAdvancedHelper.SanitizeBookmarkName(bookmarkName);
        string fallback = string.IsNullOrEmpty(fallbackText)
            ? (kind == WordCrossReferenceKind.PageNumber ? "1" : bookmarkName)
            : fallbackText;

        Runs.Add(new WordRunBuilder(fallback, WordRunKind.CrossReference)
        {
            BookmarkName = sanitized,
            CrossRefKind = kind
        });
        return this;
    }

    /// <summary>
    /// Appends an external clickable hyperlink (<c>w:hyperlink r:id="..."</c>).
    /// </summary>
    public WordParagraphBuilder AddHyperlink(string text, string url, Action<WordRunBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        var run = new WordRunBuilder(text, WordRunKind.ExternalHyperlink)
        {
            CharacterStyleId = "Hyperlink",
            HyperlinkTarget = OoxmlXmlSecurity.StripInvalidXmlChars(url.Trim())
        };
        run.Color(DocumentFluentPalette.BrandPrimary).Underline();
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>
    /// Appends an internal document hyperlink (<c>w:hyperlink w:anchor="..."</c>) targeting a bookmark.
    /// </summary>
    public WordParagraphBuilder AddInternalLink(string text, string bookmarkName, Action<WordRunBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        string sanitized = WordAdvancedHelper.SanitizeBookmarkName(bookmarkName);

        var run = new WordRunBuilder(text, WordRunKind.InternalLink)
        {
            CharacterStyleId = "Hyperlink",
            BookmarkName = sanitized
        };
        run.Color(DocumentFluentPalette.BrandPrimary).Underline();
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }

    /// <summary>
    /// Appends a footnote reference mark and registers the footnote body in <c>word/footnotes.xml</c>.
    /// </summary>
    public WordParagraphBuilder AddFootnote(string footnoteText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(footnoteText);
        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.FootnoteReference)
        {
            FootnoteText = OoxmlXmlSecurity.StripInvalidXmlChars(footnoteText)
        });
        return this;
    }

    /// <summary>
    /// Appends an anchored review comment (<c>w:commentRangeStart</c>/<c>End</c>/<c>commentReference</c>) registered in <c>word/comments.xml</c>.
    /// </summary>
    public WordParagraphBuilder AddComment(
        string anchorText,
        string commentText,
        string author = "Morion AIVA",
        string? initials = null,
        DateTime? dateUtc = null)
    {
        ArgumentNullException.ThrowIfNull(anchorText);
        ArgumentException.ThrowIfNullOrWhiteSpace(commentText);

        Runs.Add(new WordRunBuilder(anchorText, WordRunKind.CommentRange)
        {
            CommentText = OoxmlXmlSecurity.StripInvalidXmlChars(commentText),
            CommentAuthor = string.IsNullOrWhiteSpace(author) ? "Morion AIVA" : OoxmlXmlSecurity.StripInvalidXmlChars(author),
            CommentInitials = initials,
            CommentDateUtc = dateUtc
        });
        return this;
    }

    /// <summary>Appends an inline OMML mathematical equation (<c>&lt;m:oMath&gt;</c>) inside this paragraph.</summary>
    public WordParagraphBuilder AddEquation(string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var builder = new MathEquationOptionsBuilder().DisplayMode(MathDisplayMode.Inline);
        configure?.Invoke(builder);
        Runs.Add(new WordRunBuilder(latex.Trim(), WordRunKind.Equation)
        {
            EquationOptions = builder.Build()
        });
        return this;
    }

    /// <summary>Appends a legacy Word form field (<c>w:fldChar/w:ffData</c>: text input, check box, or drop-down list).</summary>
    public WordParagraphBuilder AddLegacyFormField(WordLegacyFormFieldDefinition field)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentException.ThrowIfNullOrWhiteSpace(field.Name);
        Runs.Add(new WordRunBuilder(field.TextValue ?? field.DefaultText ?? string.Empty, WordRunKind.LegacyFormField)
        {
            LegacyFormField = field
        });
        return this;
    }

    /// <summary>Appends a legacy Word form field configured via callback.</summary>
    public WordParagraphBuilder AddLegacyFormField(Action<WordLegacyFormFieldDefinition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var field = new WordLegacyFormFieldDefinition();
        configure(field);
        return AddLegacyFormField(field);
    }

    /// <summary>Appends a richly formatted multi-paragraph footnote reference registered in <c>word/footnotes.xml</c>.</summary>
    public WordParagraphBuilder AddRichFootnote(params Action<WordParagraphBuilder>[] footnoteParagraphs)
    {
        ArgumentNullException.ThrowIfNull(footnoteParagraphs);
        if (footnoteParagraphs.Length == 0)
        {
            throw new ArgumentException("At least one footnote paragraph is required.", nameof(footnoteParagraphs));
        }

        var list = new List<WordParagraphBuilder>(footnoteParagraphs.Length);
        for (int i = 0; i < footnoteParagraphs.Length; i++)
        {
            var p = new WordParagraphBuilder();
            footnoteParagraphs[i](p);
            list.Add(p);
        }

        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.RichFootnoteReference) { RichNoteParagraphs = list });
        return this;
    }

    /// <summary>Appends a richly formatted multi-paragraph endnote reference registered in <c>word/endnotes.xml</c>.</summary>
    public WordParagraphBuilder AddRichEndnote(params Action<WordParagraphBuilder>[] endnoteParagraphs)
    {
        ArgumentNullException.ThrowIfNull(endnoteParagraphs);
        if (endnoteParagraphs.Length == 0)
        {
            throw new ArgumentException("At least one endnote paragraph is required.", nameof(endnoteParagraphs));
        }

        var list = new List<WordParagraphBuilder>(endnoteParagraphs.Length);
        for (int i = 0; i < endnoteParagraphs.Length; i++)
        {
            var p = new WordParagraphBuilder();
            endnoteParagraphs[i](p);
            list.Add(p);
        }

        Runs.Add(new WordRunBuilder(string.Empty, WordRunKind.RichEndnoteReference) { RichNoteParagraphs = list });
        return this;
    }

    /// <summary>Appends an inline bibliography citation field (<c>CITATION &lt;Tag&gt;</c>).</summary>
    public WordParagraphBuilder AddCitation(string sourceTag, string displayText, int lcid = 1033)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTag);
        string instruction = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $" CITATION {sourceTag.Trim()} \\l {lcid} ");
        return AddField(instruction, displayText ?? $"({sourceTag.Trim()})");
    }

    /// <summary>Appends a modern threaded comment anchored to <paramref name="anchorText"/>.</summary>
    public WordParagraphBuilder AddThreadedComment(
        string anchorText,
        WordThreadedCommentOptions options,
        int? explicitCommentId = null)
    {
        ArgumentNullException.ThrowIfNull(anchorText);
        ArgumentNullException.ThrowIfNull(options);
        Runs.Add(new WordRunBuilder(anchorText, WordRunKind.RichCommentRange)
        {
            ThreadedCommentOptions = options,
            ExplicitCommentId = explicitCommentId
        });
        return this;
    }
}
