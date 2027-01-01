using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Visibility state of an Excel worksheet (<c>sheet/@state</c>).
/// </summary>
public enum WorksheetVisibility
{
    /// <summary>Standard visible worksheet tab.</summary>
    Visible = 0,

    /// <summary>Hidden worksheet tab (<c>state="hidden"</c>).</summary>
    Hidden = 1,

    /// <summary>Very hidden worksheet tab (<c>state="veryHidden"</c>), hidden from Excel UI unhide dialog.</summary>
    VeryHidden = 2
}

/// <summary>
/// Represents an OpenXML SpreadsheetML color specification supporting ARGB/RGB hex, theme + tint, indexed palette, or automatic color.
/// </summary>
/// <param name="RgbHex">Normalized <c>#RRGGBB</c> hex color when <c>rgb</c> is present, or <see langword="null"/>.</param>
/// <param name="Theme">Zero-based theme color slot index (<c>theme</c> attribute), if specified.</param>
/// <param name="Tint">Optional theme color tint adjustment (<c>-1.0..1.0</c>).</param>
/// <param name="Indexed">Optional legacy indexed color slot (<c>indexed</c> attribute).</param>
/// <param name="Auto"><see langword="true"/> when <c>auto="1"</c> is set.</param>
public sealed record ExcelColorInfo(
    string? RgbHex,
    int? Theme = null,
    double? Tint = null,
    int? Indexed = null,
    bool Auto = false);

/// <summary>
/// Represents a parsed font definition from <c>xl/styles.xml</c> <c>&lt;fonts&gt;</c>.
/// </summary>
public sealed record ExcelFontStyleInfo(
    string? Name,
    double? SizePt,
    bool Bold,
    bool Italic,
    string? Underline,
    bool Strike,
    string? VerticalAlign,
    ExcelColorInfo? Color,
    string? Scheme = null);

/// <summary>
/// Represents a parsed color stop inside a SpreadsheetML <c>&lt;gradientFill&gt;</c>.
/// </summary>
/// <param name="Position">Normalized stop position (<c>0.0..1.0</c>).</param>
/// <param name="Color">Resolved stop color.</param>
public sealed record ExcelGradientStopReadInfo(double Position, ExcelColorInfo? Color);

/// <summary>
/// Represents a parsed SpreadsheetML <c>&lt;gradientFill&gt;</c> definition.
/// </summary>
public sealed record ExcelGradientFillReadInfo(
    string Type,
    double? Degree,
    double? Left,
    double? Right,
    double? Top,
    double? Bottom,
    IReadOnlyList<ExcelGradientStopReadInfo> Stops);

/// <summary>
/// Represents a parsed fill definition from <c>xl/styles.xml</c> <c>&lt;fills&gt;</c>.
/// </summary>
public sealed record ExcelFillStyleInfo(
    string? PatternType,
    ExcelColorInfo? ForegroundColor,
    ExcelColorInfo? BackgroundColor,
    ExcelGradientFillReadInfo? Gradient = null);

/// <summary>
/// Represents a single parsed border edge from <c>xl/styles.xml</c> <c>&lt;borders&gt;</c>.
/// </summary>
public sealed record ExcelBorderEdgeInfo(
    string? Style,
    ExcelColorInfo? Color);

/// <summary>
/// Represents parsed four-edge and diagonal border styling from <c>xl/styles.xml</c> <c>&lt;borders&gt;</c>.
/// </summary>
public sealed record ExcelBorderStyleInfo(
    ExcelBorderEdgeInfo? Left,
    ExcelBorderEdgeInfo? Right,
    ExcelBorderEdgeInfo? Top,
    ExcelBorderEdgeInfo? Bottom,
    ExcelBorderEdgeInfo? Diagonal = null,
    bool DiagonalUp = false,
    bool DiagonalDown = false);

/// <summary>
/// Represents parsed cell alignment properties from <c>xl/styles.xml</c> <c>&lt;xf&gt;&lt;alignment/&gt;</c>.
/// </summary>
public sealed record ExcelAlignmentStyleInfo(
    string? Horizontal,
    string? Vertical,
    bool WrapText,
    int? TextRotation = null,
    int? Indent = null,
    bool ShrinkToFit = false,
    int? ReadingOrder = null);

/// <summary>
/// Represents a complete resolved cell format (<c>&lt;xf&gt;</c>) from <c>xl/styles.xml</c>, combining
/// number format, font, fill, border, alignment, and cell protection metadata.
/// </summary>
public sealed record ExcelCellStyleInfo(
    int StyleIndex,
    int NumFmtId,
    string? NumberFormatCode,
    bool IsDate,
    bool IsLocked,
    bool IsHiddenFormula,
    ExcelFontStyleInfo? Font,
    ExcelFillStyleInfo? Fill,
    ExcelBorderStyleInfo? Border,
    ExcelAlignmentStyleInfo? Alignment);

/// <summary>
/// Represents a formatted text run inside a SpreadsheetML rich-text cell (<c>&lt;si&gt;&lt;r&gt;</c> or <c>&lt;is&gt;&lt;r&gt;</c>)
/// or legacy comment (<c>&lt;comment&gt;&lt;text&gt;&lt;r&gt;</c>).
/// </summary>
public sealed record ExcelRichTextRun(
    string Text,
    string? FontName = null,
    double? FontSizePt = null,
    bool Bold = false,
    bool Italic = false,
    bool Strike = false,
    string? Underline = null,
    string? ColorHex = null,
    string? VerticalAlign = null);

/// <summary>
/// Represents a parsed worksheet hyperlink (<c>&lt;hyperlink/&gt;</c>).
/// </summary>
public sealed record ExcelHyperlinkReadInfo(
    string CellRef,
    string? Url,
    string? Location,
    string? Tooltip = null,
    string? Display = null);

/// <summary>
/// Represents a parsed worksheet data validation rule (from standard <c>&lt;dataValidations&gt;</c> or <c>x14:dataValidations</c>).
/// </summary>
public sealed record ExcelDataValidationReadInfo(
    string Sqref,
    string Type,
    string? Operator,
    string? Formula1,
    string? Formula2,
    bool AllowBlank,
    bool HideDropDown,
    string? PromptTitle,
    string? PromptMessage,
    string? ErrorTitle,
    string? ErrorMessage,
    string? ErrorStyle,
    bool IsExtendedX14 = false);

/// <summary>
/// Represents a single custom filter condition inside <c>&lt;customFilters&gt;</c>.
/// </summary>
public sealed record ExcelCustomFilterCriterion(string? Operator, string? Value);

/// <summary>
/// Represents parsed column filter criteria (<c>&lt;filterColumn&gt;</c>) inside an AutoFilter.
/// </summary>
public sealed record ExcelFilterColumnReadInfo(
    int ColumnId,
    bool HiddenButton,
    bool ShowButton,
    IReadOnlyList<string> Values,
    bool IncludeBlanks,
    bool CustomAndOperator,
    IReadOnlyList<ExcelCustomFilterCriterion> CustomCriteria,
    string? DynamicFilterType,
    double? DynamicFilterValue,
    bool? Top10Top,
    bool? Top10Percent,
    double? Top10Value);

/// <summary>
/// Represents a single sort condition (<c>&lt;sortCondition&gt;</c>) inside a <c>&lt;sortState&gt;</c>.
/// </summary>
public sealed record ExcelSortConditionReadInfo(
    string Ref,
    bool Descending,
    string? SortBy = null,
    string? CustomList = null);

/// <summary>
/// Represents parsed sort state metadata (<c>&lt;sortState&gt;</c>).
/// </summary>
public sealed record ExcelSortStateReadInfo(
    string Ref,
    bool CaseSensitive,
    bool ColumnSort,
    IReadOnlyList<ExcelSortConditionReadInfo> Conditions);

/// <summary>
/// Represents parsed worksheet AutoFilter metadata (<c>&lt;autoFilter&gt;</c>), including filter columns and sort state.
/// </summary>
public sealed record ExcelAutoFilterReadInfo(
    string Ref,
    IReadOnlyList<ExcelFilterColumnReadInfo> FilterColumns,
    ExcelSortStateReadInfo? SortState = null);

/// <summary>
/// Represents parsed worksheet view metadata (<c>&lt;sheetViews&gt;&lt;sheetView&gt;</c>), including freeze/split panes.
/// </summary>
public sealed record ExcelSheetViewReadInfo(
    bool ShowGridLines,
    bool RightToLeft,
    int? ZoomScale,
    string? PaneState,
    double? XSplit,
    double? YSplit,
    string? TopLeftCell,
    string? ActivePane,
    bool TabSelected);

/// <summary>
/// Represents parsed worksheet page setup, print options, margins, headers/footers, and manual page breaks.
/// </summary>
public sealed record ExcelPageSetupReadInfo(
    string? Orientation,
    int? PaperSize,
    int? Scale,
    int? FitToWidth,
    int? FitToHeight,
    double? MarginLeft,
    double? MarginRight,
    double? MarginTop,
    double? MarginBottom,
    double? MarginHeader,
    double? MarginFooter,
    bool PrintGridLines,
    bool PrintHeadings,
    bool HorizontalCentered,
    bool VerticalCentered,
    string? OddHeader,
    string? OddFooter,
    string? EvenHeader,
    string? EvenFooter,
    string? FirstHeader,
    string? FirstFooter,
    bool DifferentOddEven,
    bool DifferentFirst,
    IReadOnlyList<int> RowBreaks,
    IReadOnlyList<int> ColumnBreaks,
    string? PageOrder = null,
    bool BlackAndWhite = false,
    bool Draft = false,
    string? CellComments = null,
    string? PrintErrors = null,
    int? Copies = null,
    int? FirstPageNumber = null,
    byte[]? PrinterSettingsBytes = null);

/// <summary>
/// Represents a legacy Excel cell note/comment (<c>xl/comments*.xml</c> + <c>xl/drawings/vmlDrawing*.vml</c>).
/// </summary>
public sealed record ExcelLegacyCommentInfo(
    string CellRef,
    string Author,
    string Text,
    IReadOnlyList<ExcelRichTextRun>? RichTextRuns = null);

/// <summary>
/// Represents an Excel 365 modern threaded comment (<c>xl/threadedComments/threadedComment*.xml</c> + <c>xl/persons/person.xml</c>).
/// </summary>
public sealed record ExcelThreadedCommentInfo(
    string Id,
    string CellRef,
    string PersonId,
    string AuthorDisplayName,
    string Text,
    DateTime? TimestampUtc = null,
    string? ParentId = null,
    bool IsDone = false);

/// <summary>
/// Represents parsed worksheet protection metadata (<c>&lt;sheetProtection&gt;</c>).
/// </summary>
public sealed record ExcelSheetProtectionReadInfo(
    bool IsProtected,
    bool ProtectObjects,
    bool ProtectScenarios,
    bool AllowFormatCells,
    bool AllowFormatColumns,
    bool AllowFormatRows,
    bool AllowInsertColumns,
    bool AllowInsertRows,
    bool AllowInsertHyperlinks,
    bool AllowDeleteColumns,
    bool AllowDeleteRows,
    bool AllowSelectLockedCells,
    bool AllowSelectUnlockedCells,
    bool AllowSort,
    bool AllowAutoFilter,
    bool AllowPivotTables,
    string? AlgorithmName = null,
    string? HashValue = null,
    string? SaltValue = null,
    int? SpinCount = null,
    string? LegacyPasswordHash = null);

/// <summary>
/// Represents parsed workbook protection metadata (<c>&lt;workbookProtection&gt;</c>).
/// </summary>
public sealed record ExcelWorkbookProtectionReadInfo(
    bool LockStructure,
    bool LockWindows,
    bool LockRevision,
    string? AlgorithmName = null,
    string? HashValue = null,
    string? SaltValue = null,
    int? SpinCount = null);

/// <summary>
/// Represents a parsed worksheet protected range (<c>&lt;protectedRanges&gt;&lt;protectedRange/&gt;</c>).
/// </summary>
public sealed record ExcelProtectedRangeReadInfo(
    string Name,
    string Sqref,
    string? AlgorithmName = null,
    string? HashValue = null,
    string? SaltValue = null,
    int? SpinCount = null);

/// <summary>
/// Configures worksheet headers and footers across odd, even, and first pages (<c>&lt;headerFooter&gt;</c>).
/// </summary>
public sealed class ExcelHeaderFooterOptions
{
    /// <summary>Gets or sets the default / odd-page header text (supports Excel codes like <c>&amp;C</c>, <c>&amp;P</c>, <c>&amp;N</c>, <c>&amp;D</c>).</summary>
    public string? OddHeader { get; set; }

    /// <summary>Gets or sets the default / odd-page footer text.</summary>
    public string? OddFooter { get; set; }

    /// <summary>Gets or sets the even-page header text (automatically enables <c>differentOddEven="1"</c>).</summary>
    public string? EvenHeader { get; set; }

    /// <summary>Gets or sets the even-page footer text (automatically enables <c>differentOddEven="1"</c>).</summary>
    public string? EvenFooter { get; set; }

    /// <summary>Gets or sets the first-page header text (automatically enables <c>differentFirst="1"</c>).</summary>
    public string? FirstHeader { get; set; }

    /// <summary>Gets or sets the first-page footer text (automatically enables <c>differentFirst="1"</c>).</summary>
    public string? FirstFooter { get; set; }

    /// <summary>Gets or sets whether odd and even pages use distinct headers and footers.</summary>
    public bool DifferentOddEven { get; set; }

    /// <summary>Gets or sets whether the first page uses a distinct header and footer.</summary>
    public bool DifferentFirst { get; set; }

    internal bool HasAnyContent =>
        !string.IsNullOrEmpty(OddHeader) ||
        !string.IsNullOrEmpty(OddFooter) ||
        !string.IsNullOrEmpty(EvenHeader) ||
        !string.IsNullOrEmpty(EvenFooter) ||
        !string.IsNullOrEmpty(FirstHeader) ||
        !string.IsNullOrEmpty(FirstFooter);
}

/// <summary>
/// Complete set of all 13 ECMA-376 SpreadsheetML border line styles (<c>ST_BorderStyle</c>) plus <see cref="None"/>.
/// </summary>
public enum ExcelBorderStyle
{
    /// <summary>No border line (<c>none</c>).</summary>
    None = 0,
    /// <summary>Thin solid line (<c>thin</c>).</summary>
    Thin = 1,
    /// <summary>Medium solid line (<c>medium</c>).</summary>
    Medium = 2,
    /// <summary>Thick solid line (<c>thick</c>).</summary>
    Thick = 3,
    /// <summary>Dashed line (<c>dashed</c>).</summary>
    Dashed = 4,
    /// <summary>Double line (<c>double</c>).</summary>
    Double = 5,
    /// <summary>Dotted line (<c>dotted</c>).</summary>
    Dotted = 6,
    /// <summary>Hairline border (<c>hair</c>).</summary>
    Hair = 7,
    /// <summary>Medium dashed line (<c>mediumDashed</c>).</summary>
    MediumDashed = 8,
    /// <summary>Dash-dot line (<c>dashDot</c>).</summary>
    DashDot = 9,
    /// <summary>Medium dash-dot line (<c>mediumDashDot</c>).</summary>
    MediumDashDot = 10,
    /// <summary>Dash-dot-dot line (<c>dashDotDot</c>).</summary>
    DashDotDot = 11,
    /// <summary>Medium dash-dot-dot line (<c>mediumDashDotDot</c>).</summary>
    MediumDashDotDot = 12,
    /// <summary>Slanted dash-dot line (<c>slantDashDot</c>).</summary>
    SlantDashDot = 13
}

/// <summary>
/// Complete set of ECMA-376 SpreadsheetML pattern fill types (<c>ST_PatternType</c>).
/// </summary>
public enum ExcelPatternFillType
{
    /// <summary>No pattern fill (<c>none</c>).</summary>
    None = 0,
    /// <summary>Solid foreground fill (<c>solid</c>).</summary>
    Solid = 1,
    /// <summary>50% medium gray pattern (<c>mediumGray</c>).</summary>
    MediumGray = 2,
    /// <summary>75% dark gray pattern (<c>darkGray</c>).</summary>
    DarkGray = 3,
    /// <summary>25% light gray pattern (<c>lightGray</c>).</summary>
    LightGray = 4,
    /// <summary>Dark horizontal stripes (<c>darkHorizontal</c>).</summary>
    DarkHorizontal = 5,
    /// <summary>Dark vertical stripes (<c>darkVertical</c>).</summary>
    DarkVertical = 6,
    /// <summary>Dark downward diagonal stripes (<c>darkDown</c>).</summary>
    DarkDown = 7,
    /// <summary>Dark upward diagonal stripes (<c>darkUp</c>).</summary>
    DarkUp = 8,
    /// <summary>Dark grid pattern (<c>darkGrid</c>).</summary>
    DarkGrid = 9,
    /// <summary>Dark trellis pattern (<c>darkTrellis</c>).</summary>
    DarkTrellis = 10,
    /// <summary>Light horizontal stripes (<c>lightHorizontal</c>).</summary>
    LightHorizontal = 11,
    /// <summary>Light vertical stripes (<c>lightVertical</c>).</summary>
    LightVertical = 12,
    /// <summary>Light downward diagonal stripes (<c>lightDown</c>).</summary>
    LightDown = 13,
    /// <summary>Light upward diagonal stripes (<c>lightUp</c>).</summary>
    LightUp = 14,
    /// <summary>Light grid pattern (<c>lightGrid</c>).</summary>
    LightGrid = 15,
    /// <summary>Light trellis pattern (<c>lightTrellis</c>).</summary>
    LightTrellis = 16,
    /// <summary>12.5% gray pattern (<c>gray125</c>).</summary>
    Gray125 = 17,
    /// <summary>6.25% gray pattern (<c>gray0625</c>).</summary>
    Gray0625 = 18
}

/// <summary>
/// Gradient interpolation geometry for SpreadsheetML <c>&lt;gradientFill/@type&gt;</c>.
/// </summary>
public enum ExcelGradientType
{
    /// <summary>Linear angle-based gradient (<c>linear</c>).</summary>
    Linear = 0,
    /// <summary>Rectangular path gradient (<c>path</c>).</summary>
    Path = 1
}

/// <summary>
/// Represents a single color stop inside a SpreadsheetML <c>&lt;gradientFill&gt;</c>.
/// </summary>
public readonly record struct ExcelGradientStop
{
    /// <summary>Gets the stop position between <c>0.0</c> and <c>1.0</c>.</summary>
    public double Position { get; init; }

    /// <summary>Gets the normalized ARGB hex color for this stop.</summary>
    public string ColorHex { get; init; }

    /// <summary>Initializes a new <see cref="ExcelGradientStop"/> at <paramref name="Position"/> (<c>0.0..1.0</c>) with RGB/ARGB <paramref name="ColorHex"/>.</summary>
    public ExcelGradientStop(double Position, string ColorHex)
    {
        if (!double.IsFinite(Position) || !(Position >= 0.0) || !(Position <= 1.0))
        {
            throw new ArgumentOutOfRangeException(nameof(Position), Position, "Gradient stop position must be a finite value between 0.0 and 1.0.");
        }

        this.Position = Position;
        this.ColorHex = SpreadsheetCellBuilder.NormalizeArgbHexFast(ColorHex);
    }

    /// <summary>Deconstructs this gradient stop.</summary>
    public void Deconstruct(out double Position, out string ColorHex)
    {
        Position = this.Position;
        ColorHex = this.ColorHex;
    }
}

/// <summary>
/// Configures a SpreadsheetML cell <c>&lt;gradientFill&gt;</c> (linear or path gradient with stops).
/// </summary>
public sealed class ExcelGradientFillOptions
{
    /// <summary>Gets or sets the gradient type (default: <see cref="ExcelGradientType.Linear"/>).</summary>
    public ExcelGradientType Type { get; set; } = ExcelGradientType.Linear;

    /// <summary>Gets or sets the linear gradient angle in degrees (used when <see cref="Type"/> is <see cref="ExcelGradientType.Linear"/>).</summary>
    public double Degree
    {
        get => field;
        set
        {
            DocumentNumericGuard.ThrowIfNotFinite(value);
            field = value;
        }
    } = 90.0;

    /// <summary>Gets or sets the left convergence coordinate (<c>0.0..1.0</c>) for <see cref="ExcelGradientType.Path"/> gradients.</summary>
    public double? Left
    {
        get => field;
        set
        {
            if (value.HasValue) ValidateUnitInterval(value.Value);
            field = value;
        }
    }

    /// <summary>Gets or sets the right convergence coordinate (<c>0.0..1.0</c>) for <see cref="ExcelGradientType.Path"/> gradients.</summary>
    public double? Right
    {
        get => field;
        set
        {
            if (value.HasValue) ValidateUnitInterval(value.Value);
            field = value;
        }
    }

    /// <summary>Gets or sets the top convergence coordinate (<c>0.0..1.0</c>) for <see cref="ExcelGradientType.Path"/> gradients.</summary>
    public double? Top
    {
        get => field;
        set
        {
            if (value.HasValue) ValidateUnitInterval(value.Value);
            field = value;
        }
    }

    /// <summary>Gets or sets the bottom convergence coordinate (<c>0.0..1.0</c>) for <see cref="ExcelGradientType.Path"/> gradients.</summary>
    public double? Bottom
    {
        get => field;
        set
        {
            if (value.HasValue) ValidateUnitInterval(value.Value);
            field = value;
        }
    }

    /// <summary>Gets the ordered gradient color stops.</summary>
    public List<ExcelGradientStop> Stops { get; } = new();

    /// <summary>Adds a gradient stop at <paramref name="position"/> (<c>0.0..1.0</c>) with RGB/ARGB <paramref name="colorHex"/>.</summary>
    public ExcelGradientFillOptions AddStop(double position, string colorHex)
    {
        Stops.Add(new ExcelGradientStop(position, colorHex));
        return this;
    }

    private static void ValidateUnitInterval(double value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value >= 0.0) || !(value <= 1.0))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Convergence coordinate must be a finite value between 0.0 and 1.0.");
        }
    }

    /// <summary>Creates a two-stop linear gradient between <paramref name="startHex"/> and <paramref name="endHex"/>.</summary>
    public static ExcelGradientFillOptions Linear(string startHex, string endHex, double degree = 90.0)
    {
        var g = new ExcelGradientFillOptions { Type = ExcelGradientType.Linear, Degree = degree };
        g.AddStop(0.0, startHex);
        g.AddStop(1.0, endHex);
        return g;
    }

    /// <summary>Creates a centered two-stop path gradient between <paramref name="centerHex"/> and <paramref name="edgeHex"/>.</summary>
    public static ExcelGradientFillOptions Path(
        string centerHex,
        string edgeHex,
        double left = 0.5,
        double right = 0.5,
        double top = 0.5,
        double bottom = 0.5)
    {
        var g = new ExcelGradientFillOptions
        {
            Type = ExcelGradientType.Path,
            Left = left,
            Right = right,
            Top = top,
            Bottom = bottom
        };
        g.AddStop(0.0, centerHex);
        g.AddStop(1.0, edgeHex);
        return g;
    }
}

/// <summary>
/// Font vertical text alignment (<c>font/vertAlign/@val</c>).
/// </summary>
public enum ExcelFontVerticalAlign
{
    /// <summary>Normal baseline (<c>baseline</c>).</summary>
    Baseline = 0,
    /// <summary>Superscript (<c>superscript</c>).</summary>
    Superscript = 1,
    /// <summary>Subscript (<c>subscript</c>).</summary>
    Subscript = 2
}

/// <summary>
/// Font theme scheme binding (<c>font/scheme/@val</c>).
/// </summary>
public enum ExcelFontScheme
{
    /// <summary>No theme font scheme (<c>none</c>).</summary>
    None = 0,
    /// <summary>Major / heading theme font (<c>major</c>).</summary>
    Major = 1,
    /// <summary>Minor / body theme font (<c>minor</c>).</summary>
    Minor = 2
}

/// <summary>
/// Cell text reading order (<c>alignment/@readingOrder</c>).
/// </summary>
public enum ExcelReadingOrder
{
    /// <summary>Context-dependent reading order (<c>0</c>).</summary>
    Context = 0,
    /// <summary>Left-to-right reading order (<c>1</c>).</summary>
    LeftToRight = 1,
    /// <summary>Right-to-left reading order (<c>2</c>).</summary>
    RightToLeft = 2
}

/// <summary>
/// Print page order (<c>pageSetup/@pageOrder</c>).
/// </summary>
public enum ExcelPageOrder
{
    /// <summary>Down, then over (<c>downThenOver</c>).</summary>
    DownThenOver = 0,
    /// <summary>Over, then down (<c>overThenDown</c>).</summary>
    OverThenDown = 1
}

/// <summary>
/// How cell comments are printed (<c>pageSetup/@cellComments</c>).
/// </summary>
public enum ExcelPrintCellComments
{
    /// <summary>Do not print comments (<c>none</c>).</summary>
    None = 0,
    /// <summary>Print comments as displayed on sheet (<c>asDisplayed</c>).</summary>
    AsDisplayed = 1,
    /// <summary>Print comments at end of sheet (<c>atEnd</c>).</summary>
    AtEnd = 2
}

/// <summary>
/// How cell errors are displayed when printing (<c>pageSetup/@errors</c>).
/// </summary>
public enum ExcelPrintErrors
{
    /// <summary>Print errors as displayed (<c>displayed</c>).</summary>
    Displayed = 0,
    /// <summary>Print errors as blank (<c>blank</c>).</summary>
    Blank = 1,
    /// <summary>Print errors as <c>--</c> (<c>dash</c>).</summary>
    Dash = 2,
    /// <summary>Print errors as <c>#N/A</c> (<c>NA</c>).</summary>
    NA = 3
}

/// <summary>
/// Named cell style definition emitted in <c>xl/styles.xml</c> <c>&lt;cellStyleXfs&gt;</c> and <c>&lt;cellStyles&gt;</c>.
/// </summary>
public sealed class ExcelNamedCellStyleOptions
{
    /// <summary>Gets or sets the unique style display name (for example, <c>"Heading 1"</c> or <c>"AccentCard"</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional built-in style ID (<c>builtinId</c>).</summary>
    public int? BuiltinId { get; set; }

    /// <summary>Gets or sets the optional outline indent level (<c>iLevel</c>).</summary>
    public int? OutlineLevel { get; set; }

    /// <summary>Gets or sets whether the named style is hidden from the style gallery.</summary>
    public bool Hidden { get; set; }

    /// <summary>Gets or sets whether a built-in style has been customized (<c>customBuiltin="1"</c>).</summary>
    public bool CustomBuiltin { get; set; }

    /// <summary>Gets or sets the optional number format code.</summary>
    public string? NumberFormatCode { get; set; }

    /// <summary>Gets or sets the optional font family name.</summary>
    public string? FontName { get; set; }

    /// <summary>Gets or sets the optional font size in points.</summary>
    public double? FontSizePt { get; set; }

    /// <summary>Gets or sets whether the style font is bold.</summary>
    public bool Bold { get; set; }

    /// <summary>Gets or sets whether the style font is italic.</summary>
    public bool Italic { get; set; }

    /// <summary>Gets or sets the optional font RGB hex color.</summary>
    public string? FontColorHex { get; set; }

    /// <summary>Gets or sets the optional font theme scheme.</summary>
    public ExcelFontScheme? FontScheme { get; set; }

    /// <summary>Gets or sets the optional solid fill RGB hex color.</summary>
    public string? FillColorHex { get; set; }

    /// <summary>Gets or sets the optional uniform border style.</summary>
    public ExcelBorderStyle BorderStyle { get; set; } = ExcelBorderStyle.None;

    /// <summary>Gets or sets the optional border RGB hex color.</summary>
    public string? BorderColorHex { get; set; }
}

/// <summary>
/// Read model representing a parsed named cell style from <c>xl/styles.xml</c> <c>&lt;cellStyles&gt;</c>.
/// </summary>
public sealed record ExcelNamedCellStyleReadInfo(
    string Name,
    int XfId,
    int? BuiltinId = null,
    int? OutlineLevel = null,
    bool Hidden = false,
    bool CustomBuiltin = false);

/// <summary>
/// ECMA-376 <c>ST_TableStyleType</c> region tokens for custom <c>&lt;tableStyleElement&gt;</c> definitions.
/// </summary>
public enum ExcelTableStyleElementType
{
    /// <summary>Whole table (<c>wholeTable</c>).</summary>
    WholeTable = 0,
    /// <summary>Header row (<c>headerRow</c>).</summary>
    HeaderRow = 1,
    /// <summary>Total row (<c>totalRow</c>).</summary>
    TotalRow = 2,
    /// <summary>First column (<c>firstColumn</c>).</summary>
    FirstColumn = 3,
    /// <summary>Last column (<c>lastColumn</c>).</summary>
    LastColumn = 4,
    /// <summary>First row stripe (<c>firstRowStripe</c>).</summary>
    FirstRowStripe = 5,
    /// <summary>Second row stripe (<c>secondRowStripe</c>).</summary>
    SecondRowStripe = 6,
    /// <summary>First column stripe (<c>firstColumnStripe</c>).</summary>
    FirstColumnStripe = 7,
    /// <summary>Second column stripe (<c>secondColumnStripe</c>).</summary>
    SecondColumnStripe = 8,
    /// <summary>First header cell (<c>firstHeaderCell</c>).</summary>
    FirstHeaderCell = 9,
    /// <summary>Last header cell (<c>lastHeaderCell</c>).</summary>
    LastHeaderCell = 10,
    /// <summary>First total cell (<c>firstTotalCell</c>).</summary>
    FirstTotalCell = 11,
    /// <summary>Last total cell (<c>lastTotalCell</c>).</summary>
    LastTotalCell = 12,
    /// <summary>First subtotal column (<c>firstSubtotalColumn</c>).</summary>
    FirstSubtotalColumn = 13,
    /// <summary>Second subtotal column (<c>secondSubtotalColumn</c>).</summary>
    SecondSubtotalColumn = 14,
    /// <summary>Third subtotal column (<c>thirdSubtotalColumn</c>).</summary>
    ThirdSubtotalColumn = 15,
    /// <summary>First subtotal row (<c>firstSubtotalRow</c>).</summary>
    FirstSubtotalRow = 16,
    /// <summary>Second subtotal row (<c>secondSubtotalRow</c>).</summary>
    SecondSubtotalRow = 17,
    /// <summary>Third subtotal row (<c>thirdSubtotalRow</c>).</summary>
    ThirdSubtotalRow = 18,
    /// <summary>Blank row (<c>blankRow</c>).</summary>
    BlankRow = 19,
    /// <summary>First column subheading (<c>firstColumnSubheading</c>).</summary>
    FirstColumnSubheading = 20,
    /// <summary>Second column subheading (<c>secondColumnSubheading</c>).</summary>
    SecondColumnSubheading = 21,
    /// <summary>Third column subheading (<c>thirdColumnSubheading</c>).</summary>
    ThirdColumnSubheading = 22,
    /// <summary>First row subheading (<c>firstRowSubheading</c>).</summary>
    FirstRowSubheading = 23,
    /// <summary>Second row subheading (<c>secondRowSubheading</c>).</summary>
    SecondRowSubheading = 24,
    /// <summary>Third row subheading (<c>thirdRowSubheading</c>).</summary>
    ThirdRowSubheading = 25,
    /// <summary>Page field labels (<c>pageFieldLabels</c>).</summary>
    PageFieldLabels = 26,
    /// <summary>Page field values (<c>pageFieldValues</c>).</summary>
    PageFieldValues = 27
}

/// <summary>
/// Configures a single styled region (<c>&lt;tableStyleElement&gt;</c>) inside a custom <c>&lt;tableStyle&gt;</c>.
/// </summary>
public sealed class ExcelCustomTableStyleElementOptions
{
    /// <summary>Gets or sets the target table region.</summary>
    public ExcelTableStyleElementType Type { get; set; } = ExcelTableStyleElementType.HeaderRow;

    /// <summary>Gets or sets the stripe band size (optional; typically <c>1..9</c> for stripe types).</summary>
    public int? Size { get; set; }

    /// <summary>Gets or sets the differential fill RGB hex color.</summary>
    public string? FillColorHex { get; set; }

    /// <summary>Gets or sets the differential font RGB hex color.</summary>
    public string? FontColorHex { get; set; }

    /// <summary>Gets or sets whether the differential font is bold.</summary>
    public bool Bold { get; set; }

    /// <summary>Gets or sets whether the differential font is italic.</summary>
    public bool Italic { get; set; }
}

/// <summary>
/// Configures a custom Excel table / pivot style (<c>&lt;tableStyles&gt;&lt;tableStyle&gt;</c>) in <c>xl/styles.xml</c>.
/// </summary>
public sealed class ExcelCustomTableStyleOptions
{
    /// <summary>Gets or sets the unique custom table style name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets whether this style applies to Excel Tables (<c>table="1"</c>, default: <see langword="true"/>).</summary>
    public bool AppliesToTables { get; set; } = true;

    /// <summary>Gets or sets whether this style applies to PivotTables (<c>pivot="1"</c>, default: <see langword="true"/>).</summary>
    public bool AppliesToPivotTables { get; set; } = true;

    /// <summary>Gets the ordered styled region elements for this table style.</summary>
    public List<ExcelCustomTableStyleElementOptions> Elements { get; } = new();

    /// <summary>Adds a styled region element to this custom table style.</summary>
    public ExcelCustomTableStyleOptions AddElement(
        ExcelTableStyleElementType type,
        string? fillColorHex = null,
        string? fontColorHex = null,
        bool bold = false,
        bool italic = false,
        int? size = null)
    {
        Elements.Add(new ExcelCustomTableStyleElementOptions
        {
            Type = type,
            FillColorHex = fillColorHex,
            FontColorHex = fontColorHex,
            Bold = bold,
            Italic = italic,
            Size = size
        });
        return this;
    }
}

/// <summary>
/// Read model representing a parsed <c>&lt;tableStyleElement&gt;</c> inside a custom <c>&lt;tableStyle&gt;</c>.
/// </summary>
public sealed record ExcelCustomTableStyleElementReadInfo(
    string Type,
    int? Size,
    int? DxfId,
    string? FillColorHex = null,
    string? FontColorHex = null);

/// <summary>
/// Read model representing a parsed custom <c>&lt;tableStyle&gt;</c> from <c>xl/styles.xml</c>.
/// </summary>
public sealed record ExcelCustomTableStyleReadInfo(
    string Name,
    bool AppliesToTables,
    bool AppliesToPivotTables,
    IReadOnlyList<ExcelCustomTableStyleElementReadInfo> Elements);
