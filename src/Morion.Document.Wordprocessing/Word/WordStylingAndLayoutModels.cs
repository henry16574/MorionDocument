using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Word;

/// <summary>
/// Line style values for WordprocessingML paragraph, table, cell, and page borders (<c>ST_Border</c>).
/// </summary>
public enum WordBorderStyle
{
    /// <summary>No border (<c>none</c>).</summary>
    None = 0,

    /// <summary>Single solid line (<c>single</c>).</summary>
    Single = 1,

    /// <summary>Double line (<c>double</c>).</summary>
    Double = 2,

    /// <summary>Thick solid line (<c>thick</c>).</summary>
    Thick = 3,

    /// <summary>Dotted line (<c>dotted</c>).</summary>
    Dotted = 4,

    /// <summary>Dashed line (<c>dashed</c>).</summary>
    Dashed = 5,

    /// <summary>Dot-dash line (<c>dotDash</c>).</summary>
    DotDash = 6,

    /// <summary>Dot-dot-dash line (<c>dotDotDash</c>).</summary>
    DotDotDash = 7,

    /// <summary>Wavy line (<c>wave</c>).</summary>
    Wave = 8,

    /// <summary>Triple line (<c>triple</c>).</summary>
    Triple = 9
}

/// <summary>
/// Represents a single configured WordprocessingML border edge.
/// </summary>
/// <param name="Style">Border line style.</param>
/// <param name="ColorHex">Normalized 6-digit RGB hex color (without <c>'#'</c>) or <c>"auto"</c>.</param>
/// <param name="WidthPt">Border width in points (converted to eighth-points).</param>
/// <param name="SpacePt">Optional border spacing offset in points.</param>
public sealed record WordBorderEdge(
    WordBorderStyle Style,
    string ColorHex,
    double WidthPt = 0.5,
    int SpacePt = 0);

/// <summary>
/// Run underline pattern values (<c>w:u/@w:val</c>).
/// </summary>
public enum WordUnderlineStyle
{
    /// <summary>No underline (<c>none</c>).</summary>
    None = 0,

    /// <summary>Single line (<c>single</c>).</summary>
    Single = 1,

    /// <summary>Double line (<c>double</c>).</summary>
    Double = 2,

    /// <summary>Thick line (<c>thick</c>).</summary>
    Thick = 3,

    /// <summary>Dotted line (<c>dotted</c>).</summary>
    Dotted = 4,

    /// <summary>Dashed line (<c>dash</c>).</summary>
    Dash = 5,

    /// <summary>Dot-dash line (<c>dotDash</c>).</summary>
    DotDash = 6,

    /// <summary>Dot-dot-dash line (<c>dotDotDash</c>).</summary>
    DotDotDash = 7,

    /// <summary>Wavy line (<c>wave</c>).</summary>
    Wave = 8,

    /// <summary>Words only (<c>words</c>).</summary>
    Words = 9
}

/// <summary>
/// Alignment of a custom paragraph tab stop (<c>w:tab/@w:val</c>).
/// </summary>
public enum WordTabAlignment
{
    /// <summary>Left-aligned tab stop (<c>left</c>).</summary>
    Left = 0,

    /// <summary>Center-aligned tab stop (<c>center</c>).</summary>
    Center = 1,

    /// <summary>Right-aligned tab stop (<c>right</c>).</summary>
    Right = 2,

    /// <summary>Decimal-aligned tab stop (<c>decimal</c>).</summary>
    Decimal = 3,

    /// <summary>Vertical bar tab stop (<c>bar</c>).</summary>
    Bar = 4,

    /// <summary>Clears an inherited tab stop (<c>clear</c>).</summary>
    Clear = 5
}

/// <summary>
/// Leader fill character of a custom paragraph tab stop (<c>w:tab/@w:leader</c>).
/// </summary>
public enum WordTabStopLeader
{
    /// <summary>No leader character (<c>none</c>).</summary>
    None = 0,

    /// <summary>Dotted leader (<c>dot</c>).</summary>
    Dot = 1,

    /// <summary>Hyphen leader (<c>hyphen</c>).</summary>
    Hyphen = 2,

    /// <summary>Underscore leader (<c>underscore</c>).</summary>
    Underscore = 3,

    /// <summary>Heavy line leader (<c>heavy</c>).</summary>
    Heavy = 4,

    /// <summary>Middle dot leader (<c>middleDot</c>).</summary>
    MiddleDot = 5
}

/// <summary>
/// Represents a single custom tab stop (<c>w:tab</c>) inside a paragraph's <c>w:tabs</c> collection.
/// </summary>
/// <param name="PositionPt">Horizontal tab position in points from the left margin.</param>
/// <param name="Alignment">Tab alignment behavior.</param>
/// <param name="Leader">Optional leader character preceding the tab stop.</param>
public sealed record WordTabStopDefinition(
    double PositionPt,
    WordTabAlignment Alignment = WordTabAlignment.Left,
    WordTabStopLeader Leader = WordTabStopLeader.None);

/// <summary>
/// Specifies which pages in a section display page borders (<c>w:pgBorders/@w:display</c>).
/// </summary>
public enum WordPageBorderDisplay
{
    /// <summary>Display borders on all pages in the section (<c>allPages</c>).</summary>
    AllPages = 0,

    /// <summary>Display borders on the first page only (<c>firstPage</c>).</summary>
    FirstPage = 1,

    /// <summary>Display borders on all pages except the first (<c>notFirstPage</c>).</summary>
    NotFirstPage = 2
}

/// <summary>
/// Specifies the reference frame for page border offsets (<c>w:pgBorders/@w:offsetFrom</c>).
/// </summary>
public enum WordPageBorderOffsetFrom
{
    /// <summary>Measured from the text margin (<c>text</c>).</summary>
    Text = 0,

    /// <summary>Measured from the edge of the page (<c>page</c>).</summary>
    Page = 1
}

/// <summary>
/// Specifies the Z-order of page borders relative to document text (<c>w:pgBorders/@w:zOrder</c>).
/// </summary>
public enum WordPageBorderZOrder
{
    /// <summary>Displayed in front of document text (<c>front</c>).</summary>
    Front = 0,

    /// <summary>Displayed behind document text (<c>back</c>).</summary>
    Back = 1
}

/// <summary>
/// Configures section page borders (<c>w:sectPr/w:pgBorders</c>).
/// </summary>
public sealed class WordPageBordersOptions
{
    /// <summary>Gets or sets which pages display the borders.</summary>
    public WordPageBorderDisplay Display { get; set; } = WordPageBorderDisplay.AllPages;

    /// <summary>Gets or sets the border offset reference frame.</summary>
    public WordPageBorderOffsetFrom OffsetFrom { get; set; } = WordPageBorderOffsetFrom.Page;

    /// <summary>Gets or sets the Z-order relative to text.</summary>
    public WordPageBorderZOrder ZOrder { get; set; } = WordPageBorderZOrder.Front;

    /// <summary>Gets or sets the top page border edge.</summary>
    public WordBorderEdge? Top
    {
        get;
        set
        {
            ValidateBorderEdge(value, nameof(value));
            field = value;
        }
    }

    /// <summary>Gets or sets the left page border edge.</summary>
    public WordBorderEdge? Left
    {
        get;
        set
        {
            ValidateBorderEdge(value, nameof(value));
            field = value;
        }
    }

    /// <summary>Gets or sets the bottom page border edge.</summary>
    public WordBorderEdge? Bottom
    {
        get;
        set
        {
            ValidateBorderEdge(value, nameof(value));
            field = value;
        }
    }

    /// <summary>Gets or sets the right page border edge.</summary>
    public WordBorderEdge? Right
    {
        get;
        set
        {
            ValidateBorderEdge(value, nameof(value));
            field = value;
        }
    }

    /// <summary>Applies the same border settings to all four edges.</summary>
    public WordPageBordersOptions AllEdges(
        string colorHex,
        double widthPt = 1.0,
        WordBorderStyle style = WordBorderStyle.Single,
        int spacePt = 24)
    {
        if (!double.IsFinite(widthPt) || widthPt < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(widthPt), widthPt, "Border width must be a non-negative finite number.");
        }

        var edge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt, Math.Clamp(spacePt, 0, 31));
        Top = edge;
        Left = edge;
        Bottom = edge;
        Right = edge;
        return this;
    }

    private static void ValidateBorderEdge(WordBorderEdge? edge, string paramName)
    {
        if (edge is not null && (!double.IsFinite(edge.WidthPt) || edge.WidthPt < 0.0))
        {
            throw new ArgumentOutOfRangeException(paramName, edge.WidthPt, "Border width must be a non-negative finite number.");
        }
    }

    internal WordPageBordersOptions Clone() => new()
    {
        Display = Display,
        OffsetFrom = OffsetFrom,
        ZOrder = ZOrder,
        Top = Top,
        Left = Left,
        Bottom = Bottom,
        Right = Right
    };
}

/// <summary>
/// Configures multi-column text layout within a section (<c>w:sectPr/w:cols</c>).
/// </summary>
public sealed class WordColumnsOptions
{
    /// <summary>Gets or sets the number of columns (minimum <c>1</c>).</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets the spacing between columns in inches (default <c>0.5</c>).</summary>
    public double SpaceInches { get; set; } = 0.5;

    /// <summary>Gets or sets whether a vertical separator line is drawn between columns (<c>w:sep</c>).</summary>
    public bool Separator { get; set; }

    /// <summary>Gets or sets whether all columns share equal width (<c>w:equalWidth</c>).</summary>
    public bool EqualWidth { get; set; } = true;

    /// <summary>Gets or sets explicit per-column widths in inches when <see cref="EqualWidth"/> is <see langword="false"/>.</summary>
    public double[]? ColumnWidthsInches { get; set; }

    internal WordColumnsOptions Clone() => new()
    {
        Count = Count,
        SpaceInches = SpaceInches,
        Separator = Separator,
        EqualWidth = EqualWidth,
        ColumnWidthsInches = ColumnWidthsInches is null ? null : (double[])ColumnWidthsInches.Clone()
    };
}

/// <summary>
/// Page numbering format values (<c>w:pgNumType/@w:fmt</c>).
/// </summary>
public enum WordPageNumberingFormat
{
    /// <summary>Arabic numerals: 1, 2, 3 (<c>decimal</c>).</summary>
    Decimal = 0,

    /// <summary>Uppercase Roman numerals: I, II, III (<c>upperRoman</c>).</summary>
    UpperRoman = 1,

    /// <summary>Lowercase Roman numerals: i, ii, iii (<c>lowerRoman</c>).</summary>
    LowerRoman = 2,

    /// <summary>Uppercase letters: A, B, C (<c>upperLetter</c>).</summary>
    UpperLetter = 3,

    /// <summary>Lowercase letters: a, b, c (<c>lowerLetter</c>).</summary>
    LowerLetter = 4
}

/// <summary>
/// Configures section page numbering start value and format (<c>w:sectPr/w:pgNumType</c>).
/// </summary>
public sealed class WordPageNumberingOptions
{
    /// <summary>Gets or sets the optional starting page number (<c>w:start</c>).</summary>
    public int? Start { get; set; }

    /// <summary>Gets or sets the page number format (<c>w:fmt</c>).</summary>
    public WordPageNumberingFormat Format { get; set; } = WordPageNumberingFormat.Decimal;

    internal WordPageNumberingOptions Clone() => new()
    {
        Start = Start,
        Format = Format
    };
}

/// <summary>
/// Vertical alignment of text on a section's pages (<c>w:sectPr/w:vAlign</c>).
/// </summary>
public enum WordSectionVerticalAlignment
{
    /// <summary>Align content to top of page (<c>top</c>).</summary>
    Top = 0,

    /// <summary>Center content vertically on page (<c>center</c>).</summary>
    Center = 1,

    /// <summary>Justify content vertically between top and bottom margins (<c>both</c>).</summary>
    Both = 2,

    /// <summary>Align content to bottom of page (<c>bottom</c>).</summary>
    Bottom = 3
}

/// <summary>
/// Specifies the type of a custom style definition (<c>w:style/@w:type</c>).
/// </summary>
public enum WordCustomStyleType
{
    /// <summary>Paragraph style (<c>paragraph</c>).</summary>
    Paragraph = 0,

    /// <summary>Character run style (<c>character</c>).</summary>
    Character = 1,

    /// <summary>Table style (<c>table</c>).</summary>
    Table = 2
}

/// <summary>
/// Conditional formatting region inside a custom table style (<c>w:tblStylePr/@w:type</c>).
/// </summary>
public enum WordTableStyleRegion
{
    /// <summary>Whole table (<c>wholeTable</c>).</summary>
    WholeTable = 0,

    /// <summary>First header row (<c>firstRow</c>).</summary>
    FirstRow = 1,

    /// <summary>Last total row (<c>lastRow</c>).</summary>
    LastRow = 2,

    /// <summary>First column (<c>firstCol</c>).</summary>
    FirstCol = 3,

    /// <summary>Last column (<c>lastCol</c>).</summary>
    LastCol = 4,

    /// <summary>Odd vertical column band (<c>band1Vert</c>).</summary>
    Band1Vert = 5,

    /// <summary>Even vertical column band (<c>band2Vert</c>).</summary>
    Band2Vert = 6,

    /// <summary>Odd horizontal row band (<c>band1Horz</c>).</summary>
    Band1Horz = 7,

    /// <summary>Even horizontal row band (<c>band2Horz</c>).</summary>
    Band2Horz = 8,

    /// <summary>Top-right corner cell (<c>neCell</c>).</summary>
    NeCell = 9,

    /// <summary>Top-left corner cell (<c>nwCell</c>).</summary>
    NwCell = 10,

    /// <summary>Bottom-right corner cell (<c>seCell</c>).</summary>
    SeCell = 11,

    /// <summary>Bottom-left corner cell (<c>swCell</c>).</summary>
    SwCell = 12
}

/// <summary>
/// Conditional region formatting override (<c>w:tblStylePr</c>) inside a custom table style.
/// </summary>
public sealed class WordTableStyleOverrideDefinition
{
    /// <summary>Gets or sets the target table region.</summary>
    public WordTableStyleRegion Region { get; set; } = WordTableStyleRegion.FirstRow;

    /// <summary>Gets or sets optional run formatting for cells in this region.</summary>
    public WordRunBuilder? RunFormat { get; set; }

    /// <summary>Gets or sets optional paragraph formatting for cells in this region.</summary>
    public WordParagraphBuilder? ParagraphFormat { get; set; }

    /// <summary>Gets or sets optional cell background shading hex color.</summary>
    public string? CellShadingFillHex { get; set; }

    /// <summary>Gets or sets optional cell border applied to all four edges.</summary>
    public WordBorderEdge? CellBorder { get; set; }

    /// <summary>Configures run formatting for this table style region.</summary>
    public WordTableStyleOverrideDefinition WithRunFormat(Action<WordRunBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var r = new WordRunBuilder(string.Empty);
        configure(r);
        RunFormat = r;
        return this;
    }

    /// <summary>Configures paragraph formatting for this table style region.</summary>
    public WordTableStyleOverrideDefinition WithParagraphFormat(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        ParagraphFormat = p;
        return this;
    }
}

/// <summary>
/// Defines a custom paragraph, character, or table style emitted into <c>word/styles.xml</c>.
/// </summary>
public sealed class WordCustomStyleDefinition
{
    /// <summary>Initializes a new custom style definition.</summary>
    public WordCustomStyleDefinition(string styleId, string name, WordCustomStyleType type = WordCustomStyleType.Paragraph)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        StyleId = styleId.Trim();
        Name = name.Trim();
        Type = type;
    }

    /// <summary>Gets the unique style identifier (<c>w:styleId</c>).</summary>
    public string StyleId { get; }

    /// <summary>Gets the display style name (<c>w:name/@w:val</c>).</summary>
    public string Name { get; }

    /// <summary>Gets the style type (<c>w:type</c>).</summary>
    public WordCustomStyleType Type { get; }

    /// <summary>Gets or sets the base style ID (<c>w:basedOn/@w:val</c>).</summary>
    public string? BasedOn { get; set; }

    /// <summary>Gets or sets the following paragraph style ID (<c>w:next/@w:val</c>).</summary>
    public string? NextStyleId { get; set; }

    /// <summary>Gets or sets whether this style appears in the Quick Styles gallery (<c>w:qFormat</c>).</summary>
    public bool QuickFormat { get; set; } = true;

    /// <summary>Gets or sets optional paragraph formatting (<c>w:pPr</c>).</summary>
    public WordParagraphBuilder? ParagraphFormat { get; set; }

    /// <summary>Gets or sets optional run formatting (<c>w:rPr</c>).</summary>
    public WordRunBuilder? RunFormat { get; set; }

    /// <summary>Gets or sets optional default table border color hex for table styles.</summary>
    public string? TableBorderColorHex { get; set; }

    /// <summary>Gets or sets optional default table border width in points.</summary>
    public double TableBorderWidthPt { get; set; } = 0.5;

    /// <summary>Gets or sets optional default table cell shading hex for table styles.</summary>
    public string? TableShadingFillHex { get; set; }

    /// <summary>Gets conditional table style overrides (<c>w:tblStylePr</c>) for <see cref="WordCustomStyleType.Table"/> styles.</summary>
    public List<WordTableStyleOverrideDefinition> TableStyleOverrides { get; } = new();

    /// <summary>Configures paragraph formatting for this style.</summary>
    public WordCustomStyleDefinition WithParagraphFormat(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        ParagraphFormat = p;
        return this;
    }

    /// <summary>Configures run formatting for this style.</summary>
    public WordCustomStyleDefinition WithRunFormat(Action<WordRunBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var r = new WordRunBuilder(string.Empty);
        configure(r);
        RunFormat = r;
        return this;
    }

    /// <summary>Adds a conditional table style override (<c>w:tblStylePr</c>).</summary>
    public WordCustomStyleDefinition AddTableStyleOverride(
        WordTableStyleRegion region,
        Action<WordTableStyleOverrideDefinition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var ovr = new WordTableStyleOverrideDefinition { Region = region };
        configure(ovr);
        TableStyleOverrides.Add(ovr);
        return this;
    }
}

/// <summary>
/// Height sizing rule for a Word table row (<c>w:trHeight/@w:hRule</c>).
/// </summary>
public enum WordTableRowHeightRule
{
    /// <summary>Row height expands automatically (<c>auto</c>).</summary>
    Auto = 0,

    /// <summary>Row height is at least the specified value (<c>atLeast</c>).</summary>
    AtLeast = 1,

    /// <summary>Row height is fixed at the exact specified value (<c>exact</c>).</summary>
    Exact = 2
}

/// <summary>
/// Configures floating table positioning properties (<c>w:tblPr/w:tblpPr</c>).
/// </summary>
public sealed class WordTableFloatingPosition
{
    /// <summary>Gets or sets horizontal anchor (<c>"margin"</c>, <c>"page"</c>, or <c>"text"</c>).</summary>
    public string HorizontalAnchor { get; set; } = "margin";

    /// <summary>Gets or sets vertical anchor (<c>"margin"</c>, <c>"page"</c>, or <c>"text"</c>).</summary>
    public string VerticalAnchor { get; set; } = "text";

    /// <summary>Gets or sets explicit horizontal X offset in twips (<c>w:tblpX</c>).</summary>
    public int? XTwips { get; set; }

    /// <summary>Gets or sets explicit vertical Y offset in twips (<c>w:tblpY</c>).</summary>
    public int? YTwips { get; set; }

    /// <summary>Gets or sets optional relative horizontal alignment (<c>"left"</c>, <c>"center"</c>, <c>"right"</c>).</summary>
    public string? HorizontalAlignment { get; set; }

    /// <summary>Gets or sets optional relative vertical alignment (<c>"top"</c>, <c>"center"</c>, <c>"bottom"</c>).</summary>
    public string? VerticalAlignment { get; set; }

    /// <summary>Gets or sets left text wrap distance in twips (<c>w:leftFromText</c>).</summary>
    public short LeftFromTextTwips { get; set; } = 180;

    /// <summary>Gets or sets right text wrap distance in twips (<c>w:rightFromText</c>).</summary>
    public short RightFromTextTwips { get; set; } = 180;

    /// <summary>Gets or sets top text wrap distance in twips (<c>w:topFromText</c>).</summary>
    public short TopFromTextTwips { get; set; }

    /// <summary>Gets or sets bottom text wrap distance in twips (<c>w:bottomFromText</c>).</summary>
    public short BottomFromTextTwips { get; set; }
}

/// <summary>
/// Configures conditional formatting flags applied to a styled Word table (<c>w:tblPr/w:tblLook</c>).
/// </summary>
public sealed class WordTableLookOptions
{
    /// <summary>Gets or sets whether first-row conditional formatting is enabled (<c>w:firstRow</c>).</summary>
    public bool FirstRow { get; set; } = true;

    /// <summary>Gets or sets whether last-row conditional formatting is enabled (<c>w:lastRow</c>).</summary>
    public bool LastRow { get; set; }

    /// <summary>Gets or sets whether first-column conditional formatting is enabled (<c>w:firstColumn</c>).</summary>
    public bool FirstColumn { get; set; } = true;

    /// <summary>Gets or sets whether last-column conditional formatting is enabled (<c>w:lastColumn</c>).</summary>
    public bool LastColumn { get; set; }

    /// <summary>Gets or sets whether horizontal row banding is suppressed (<c>w:noHBand</c>).</summary>
    public bool NoHorizontalBand { get; set; }

    /// <summary>Gets or sets whether vertical column banding is suppressed (<c>w:noVBand</c>).</summary>
    public bool NoVerticalBand { get; set; } = true;

    internal string ComputeHexMask()
    {
        int mask = 0;
        if (FirstRow) mask |= 0x0020;
        if (LastRow) mask |= 0x0040;
        if (FirstColumn) mask |= 0x0080;
        if (LastColumn) mask |= 0x0100;
        if (NoHorizontalBand) mask |= 0x0200;
        if (NoVerticalBand) mask |= 0x0400;
        return mask.ToString("X4", CultureInfo.InvariantCulture);
    }
}
