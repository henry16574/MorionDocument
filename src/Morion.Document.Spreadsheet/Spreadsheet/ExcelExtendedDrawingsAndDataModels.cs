using System;
using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Anchor positioning mode for a SpreadsheetML drawing object.
/// </summary>
public enum SpreadsheetAnchorKind
{
    /// <summary>Anchored between two cell corners (<c>xdr:twoCellAnchor</c>).</summary>
    TwoCell = 0,

    /// <summary>Anchored to a top-left cell with explicit width and height (<c>xdr:oneCellAnchor</c>).</summary>
    OneCell = 1,

    /// <summary>Anchored at absolute EMU coordinates (<c>xdr:absoluteAnchor</c>).</summary>
    Absolute = 2
}

/// <summary>
/// Resize/move behavior on <c>xdr:twoCellAnchor/@editAs</c>.
/// </summary>
public enum SpreadsheetTwoCellEditAs
{
    /// <summary>Move and size with cells (<c>twoCell</c>).</summary>
    TwoCell = 0,

    /// <summary>Move but do not size with cells (<c>oneCell</c>).</summary>
    OneCell = 1,

    /// <summary>Do not move or size with cells (<c>absolute</c>).</summary>
    Absolute = 2
}

/// <summary>
/// Categorizes a parsed SpreadsheetML drawing item.
/// </summary>
public enum SpreadsheetDrawingItemKind
{
    /// <summary>AutoShape or text box (<c>xdr:sp</c>).</summary>
    Shape = 0,

    /// <summary>Connector line or arrow (<c>xdr:cxnSp</c>).</summary>
    Connector = 1,

    /// <summary>Grouped drawing container (<c>xdr:grpSp</c>).</summary>
    Group = 2,

    /// <summary>Embedded picture (<c>xdr:pic</c>).</summary>
    Image = 3,

    /// <summary>Standard DrawingML chart (<c>c:chart</c>).</summary>
    Chart = 4,

    /// <summary>Office 2016+ extended chart (<c>cx:chart</c>).</summary>
    ExtendedChart = 5,

    /// <summary>DrawingML SmartArt diagram (<c>dgm:relIds</c>).</summary>
    SmartArt = 6
}

/// <summary>
/// Describes the anchor positioning (<c>twoCellAnchor</c>, <c>oneCellAnchor</c>, or <c>absoluteAnchor</c>)
/// of a SpreadsheetML drawing object, including sub-cell EMU offsets and <c>editAs</c> behavior.
/// </summary>
public sealed class SpreadsheetDrawingAnchor
{
    /// <summary>Gets or sets the anchor kind.</summary>
    public SpreadsheetAnchorKind Kind { get; set; } = SpreadsheetAnchorKind.TwoCell;

    /// <summary>Gets or sets the 1-based starting column (used by TwoCell and OneCell anchors).</summary>
    public int FromCol1Based { get; set; } = 1;

    /// <summary>Gets or sets the 1-based starting row (used by TwoCell and OneCell anchors).</summary>
    public int FromRow1Based { get; set; } = 1;

    /// <summary>Gets or sets the horizontal offset inside the starting cell in EMU (<c>xdr:colOff</c>).</summary>
    public long FromColOffEmu { get; set; }

    /// <summary>Gets or sets the vertical offset inside the starting cell in EMU (<c>xdr:rowOff</c>).</summary>
    public long FromRowOffEmu { get; set; }

    /// <summary>Gets or sets the 1-based ending column (used by TwoCell anchors).</summary>
    public int ToCol1Based { get; set; } = 5;

    /// <summary>Gets or sets the 1-based ending row (used by TwoCell anchors).</summary>
    public int ToRow1Based { get; set; } = 10;

    /// <summary>Gets or sets the horizontal offset inside the ending cell in EMU (<c>xdr:colOff</c>).</summary>
    public long ToColOffEmu { get; set; }

    /// <summary>Gets or sets the vertical offset inside the ending cell in EMU (<c>xdr:rowOff</c>).</summary>
    public long ToRowOffEmu { get; set; }

    /// <summary>Gets or sets the resize/move mode on <c>xdr:twoCellAnchor/@editAs</c>.</summary>
    public SpreadsheetTwoCellEditAs? EditAs { get; set; }

    /// <summary>Gets or sets the absolute horizontal position in EMU (<c>xdr:pos/@x</c>).</summary>
    public long PosXEmu { get; set; }

    /// <summary>Gets or sets the absolute vertical position in EMU (<c>xdr:pos/@y</c>).</summary>
    public long PosYEmu { get; set; }

    /// <summary>Gets or sets the explicit width in EMU (<c>xdr:ext/@cx</c>, used by OneCell and Absolute anchors).</summary>
    public long WidthEmu { get; set; } = 1_828_800;

    /// <summary>Gets or sets the explicit height in EMU (<c>xdr:ext/@cy</c>, used by OneCell and Absolute anchors).</summary>
    public long HeightEmu { get; set; } = 914_400;

    /// <summary>Creates a <c>twoCellAnchor</c> from A1 cell addresses with optional EMU offsets and <c>editAs</c>.</summary>
    public static SpreadsheetDrawingAnchor TwoCell(
        string fromCell,
        string toCell,
        long fromColOffEmu = 0,
        long fromRowOffEmu = 0,
        long toColOffEmu = 0,
        long toRowOffEmu = 0,
        SpreadsheetTwoCellEditAs? editAs = null)
    {
        (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(fromCell);
        (int r2, int c2) = SpreadsheetReferenceHelper.ParseCellRef(toCell);
        return new SpreadsheetDrawingAnchor
        {
            Kind = SpreadsheetAnchorKind.TwoCell,
            FromRow1Based = r1,
            FromCol1Based = c1,
            FromColOffEmu = Math.Max(0L, fromColOffEmu),
            FromRowOffEmu = Math.Max(0L, fromRowOffEmu),
            ToRow1Based = Math.Max(r1, r2),
            ToCol1Based = Math.Max(c1, c2),
            ToColOffEmu = Math.Max(0L, toColOffEmu),
            ToRowOffEmu = Math.Max(0L, toRowOffEmu),
            EditAs = editAs
        };
    }

    /// <summary>Creates a <c>oneCellAnchor</c> at <paramref name="fromCell"/> with explicit pixel dimensions and optional EMU offsets.</summary>
    public static SpreadsheetDrawingAnchor OneCell(
        string fromCell,
        int widthPx,
        int heightPx,
        long fromColOffEmu = 0,
        long fromRowOffEmu = 0)
    {
        (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(fromCell);
        return new SpreadsheetDrawingAnchor
        {
            Kind = SpreadsheetAnchorKind.OneCell,
            FromRow1Based = r1,
            FromCol1Based = c1,
            FromColOffEmu = Math.Max(0L, fromColOffEmu),
            FromRowOffEmu = Math.Max(0L, fromRowOffEmu),
            WidthEmu = OoxmlUnits.PixelsToEmu(Math.Max(1, widthPx)),
            HeightEmu = OoxmlUnits.PixelsToEmu(Math.Max(1, heightPx))
        };
    }

    /// <summary>Creates an <c>absoluteAnchor</c> positioned in EMU coordinates.</summary>
    public static SpreadsheetDrawingAnchor Absolute(long posXEmu, long posYEmu, long widthEmu, long heightEmu) =>
        new()
        {
            Kind = SpreadsheetAnchorKind.Absolute,
            PosXEmu = Math.Max(0L, posXEmu),
            PosYEmu = Math.Max(0L, posYEmu),
            WidthEmu = Math.Max(1L, widthEmu),
            HeightEmu = Math.Max(1L, heightEmu)
        };
}

/// <summary>
/// Configures a DrawingML AutoShape or text box (<c>xdr:sp</c>) on a worksheet.
/// </summary>
public sealed class SpreadsheetShapeOptions
{
    /// <summary>Gets or sets the shape display name.</summary>
    public string Name { get; set; } = "Shape";

    /// <summary>Gets or sets the DrawingML preset geometry name (for example, <c>"rect"</c>, <c>"roundRect"</c>, <c>"ellipse"</c>, <c>"rightArrow"</c>).</summary>
    public string PresetGeometry { get; set; } = "rect";

    /// <summary>Gets or sets the optional text displayed inside the shape.</summary>
    public string? Text { get; set; }

    /// <summary>Gets or sets the optional solid fill RGB hex color.</summary>
    public string? FillColorHex { get; set; } = "4472C4";

    /// <summary>Gets or sets the optional outline RGB hex color.</summary>
    public string? OutlineColorHex { get; set; } = "2F5597";

    /// <summary>Gets or sets the outline width in points (default: <c>1.0</c>).</summary>
    public double OutlineWidthPt { get; set; } = 1.0;

    /// <summary>Gets or sets the text foreground RGB hex color (default: <c>"FFFFFF"</c>).</summary>
    public string? FontColorHex { get; set; } = "FFFFFF";

    /// <summary>Gets or sets the text font size in points (default: <c>11.0</c>).</summary>
    public double FontSizePt { get; set; } = 11.0;

    /// <summary>Gets or sets whether the shape text is bold.</summary>
    public bool Bold { get; set; }

    /// <summary>Gets or sets the anchor positioning for top-level worksheet shapes.</summary>
    public SpreadsheetDrawingAnchor Anchor { get; set; } = SpreadsheetDrawingAnchor.TwoCell("B2", "E6");

    /// <summary>Gets or sets the relative horizontal offset inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupOffsetXEmu { get; set; }

    /// <summary>Gets or sets the relative vertical offset inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupOffsetYEmu { get; set; }

    /// <summary>Gets or sets the relative width inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupWidthEmu { get; set; } = 914_400;

    /// <summary>Gets or sets the relative height inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupHeightEmu { get; set; } = 457_200;
}

/// <summary>
/// Configures a DrawingML connector line or arrow (<c>xdr:cxnSp</c>) on a worksheet.
/// </summary>
public sealed class SpreadsheetConnectorOptions
{
    /// <summary>Gets or sets the connector display name.</summary>
    public string Name { get; set; } = "Connector";

    /// <summary>Gets or sets the DrawingML connector preset geometry (for example, <c>"straightConnector1"</c>, <c>"bentConnector3"</c>, <c>"curvedConnector3"</c>).</summary>
    public string PresetGeometry { get; set; } = "straightConnector1";

    /// <summary>Gets or sets the line stroke RGB hex color (default: <c>"2F5597"</c>).</summary>
    public string LineColorHex { get; set; } = "2F5597";

    /// <summary>Gets or sets the line stroke width in points (default: <c>1.5</c>).</summary>
    public double LineWidthPt { get; set; } = 1.5;

    /// <summary>Gets or sets whether an arrowhead is drawn at the connector head (<c>a:headEnd type="triangle"</c>).</summary>
    public bool HeadArrow { get; set; }

    /// <summary>Gets or sets whether an arrowhead is drawn at the connector tail (<c>a:tailEnd type="triangle"</c>).</summary>
    public bool TailArrow { get; set; } = true;

    /// <summary>Gets or sets whether the connector geometry is flipped horizontally (<c>a:xfrm/@flipH</c>).</summary>
    public bool FlipHorizontal { get; set; }

    /// <summary>Gets or sets whether the connector geometry is flipped vertically (<c>a:xfrm/@flipV</c>).</summary>
    public bool FlipVertical { get; set; }

    /// <summary>Gets or sets the anchor positioning for top-level worksheet connectors.</summary>
    public SpreadsheetDrawingAnchor Anchor { get; set; } = SpreadsheetDrawingAnchor.TwoCell("E4", "G4");

    /// <summary>Gets or sets the relative horizontal offset inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupOffsetXEmu { get; set; }

    /// <summary>Gets or sets the relative vertical offset inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupOffsetYEmu { get; set; }

    /// <summary>Gets or sets the relative width inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupWidthEmu { get; set; } = 914_400;

    /// <summary>Gets or sets the relative height inside a parent <c>xdr:grpSp</c> in EMU.</summary>
    public long GroupHeightEmu { get; set; } = 1;
}

/// <summary>
/// Configures a grouped DrawingML shape container (<c>xdr:grpSp</c>) on a worksheet.
/// </summary>
public sealed class SpreadsheetGroupOptions
{
    /// <summary>Gets or sets the group display name.</summary>
    public string Name { get; set; } = "Group";

    /// <summary>Gets or sets the anchor positioning for the group.</summary>
    public SpreadsheetDrawingAnchor Anchor { get; set; } = SpreadsheetDrawingAnchor.TwoCell("B2", "H10");

    /// <summary>Gets the child shapes belonging to this group.</summary>
    public List<SpreadsheetShapeOptions> Shapes { get; } = new();

    /// <summary>Gets the child connectors belonging to this group.</summary>
    public List<SpreadsheetConnectorOptions> Connectors { get; } = new();

    /// <summary>Gets nested child groups belonging to this group.</summary>
    public List<SpreadsheetGroupOptions> SubGroups { get; } = new();

    /// <summary>Adds a child shape to this group.</summary>
    public SpreadsheetGroupOptions AddShape(Action<SpreadsheetShapeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetShapeOptions();
        configure(opts);
        Shapes.Add(opts);
        return this;
    }

    /// <summary>Adds a child connector to this group.</summary>
    public SpreadsheetGroupOptions AddConnector(Action<SpreadsheetConnectorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetConnectorOptions();
        configure(opts);
        Connectors.Add(opts);
        return this;
    }
}

/// <summary>
/// Read model representing a parsed SpreadsheetML drawing object (shape, connector, group, picture, or chart).
/// </summary>
public sealed class SpreadsheetDrawingReadItem
{
    /// <summary>Gets the drawing object kind.</summary>
    public SpreadsheetDrawingItemKind Kind { get; init; }

    /// <summary>Gets the non-visual drawing name (<c>cNvPr/@name</c>).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the anchor kind when top-level.</summary>
    public SpreadsheetAnchorKind AnchorKind { get; init; }

    /// <summary>Gets the <c>twoCellAnchor/@editAs</c> behavior, when specified.</summary>
    public SpreadsheetTwoCellEditAs? EditAs { get; init; }

    /// <summary>Gets the 1-based starting column, when anchored to cells.</summary>
    public int? FromCol1Based { get; init; }

    /// <summary>Gets the 1-based starting row, when anchored to cells.</summary>
    public int? FromRow1Based { get; init; }

    /// <summary>Gets the starting column EMU offset (<c>xdr:colOff</c>).</summary>
    public long? FromColOffEmu { get; init; }

    /// <summary>Gets the starting row EMU offset (<c>xdr:rowOff</c>).</summary>
    public long? FromRowOffEmu { get; init; }

    /// <summary>Gets the 1-based ending column for two-cell anchors.</summary>
    public int? ToCol1Based { get; init; }

    /// <summary>Gets the 1-based ending row for two-cell anchors.</summary>
    public int? ToRow1Based { get; init; }

    /// <summary>Gets the ending column EMU offset (<c>xdr:colOff</c>).</summary>
    public long? ToColOffEmu { get; init; }

    /// <summary>Gets the ending row EMU offset (<c>xdr:rowOff</c>).</summary>
    public long? ToRowOffEmu { get; init; }

    /// <summary>Gets the absolute horizontal position in EMU for <c>absoluteAnchor</c>.</summary>
    public long? PosXEmu { get; init; }

    /// <summary>Gets the absolute vertical position in EMU for <c>absoluteAnchor</c>.</summary>
    public long? PosYEmu { get; init; }

    /// <summary>Gets the explicit width in EMU for <c>oneCellAnchor</c> or <c>absoluteAnchor</c>.</summary>
    public long? WidthEmu { get; init; }

    /// <summary>Gets the explicit height in EMU for <c>oneCellAnchor</c> or <c>absoluteAnchor</c>.</summary>
    public long? HeightEmu { get; init; }

    /// <summary>Gets the DrawingML preset geometry name (for shapes and connectors).</summary>
    public string? PresetGeometry { get; init; }

    /// <summary>Gets the concatenated plain text from <c>xdr:txBody</c>, when present.</summary>
    public string? Text { get; init; }

    /// <summary>Gets the solid fill RGB hex color, when present.</summary>
    public string? FillColorHex { get; init; }

    /// <summary>Gets the outline/line RGB hex color, when present.</summary>
    public string? LineColorHex { get; init; }

    /// <summary>Gets a value indicating whether a connector has a head arrowhead.</summary>
    public bool HasHeadArrow { get; init; }

    /// <summary>Gets a value indicating whether a connector has a tail arrowhead.</summary>
    public bool HasTailArrow { get; init; }

    /// <summary>Gets child drawing items when <see cref="Kind"/> is <see cref="SpreadsheetDrawingItemKind.Group"/>.</summary>
    public IReadOnlyList<SpreadsheetDrawingReadItem> Children { get; init; } = Array.Empty<SpreadsheetDrawingReadItem>();
}

/// <summary>
/// Configures a dedicated Excel Chartsheet (<c>xl/chartsheets/sheet*.xml</c>) hosting a DrawingML or extended chart.
/// </summary>
public sealed class ExcelChartSheetOptions
{
    /// <summary>Gets or sets the chartsheet tab name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the standard DrawingML chart hosted by this chartsheet.</summary>
    public ChartBuilder? Chart { get; set; }

    /// <summary>Gets or sets the Office 2016+ extended chart (<c>cx:*</c>) hosted by this chartsheet.</summary>
    public ExtendedChartModel? ExtendedChart { get; set; }

    /// <summary>Gets or sets an optional tab color RGB hex string.</summary>
    public string? TabColorHex { get; set; }

    /// <summary>Gets or sets the chartsheet tab visibility.</summary>
    public WorksheetVisibility Visibility { get; set; } = WorksheetVisibility.Visible;

    /// <summary>Gets or sets whether the chart automatically scales to fit the window (<c>sheetView/@zoomToFit</c>).</summary>
    public bool ZoomToFit { get; set; } = true;
}

/// <summary>
/// Read model representing a parsed Excel Chartsheet (<c>xl/chartsheets/sheet*.xml</c>).
/// </summary>
public sealed class ExcelChartSheetReadInfo
{
    /// <summary>Gets the chartsheet tab name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the 0-based workbook sheet tab index.</summary>
    public int SheetIndex { get; init; }

    /// <summary>Gets the normalized OPC part path (for example, <c>xl/chartsheets/sheet1.xml</c>).</summary>
    public string PartPath { get; init; } = string.Empty;

    /// <summary>Gets the chartsheet visibility state.</summary>
    public WorksheetVisibility Visibility { get; init; } = WorksheetVisibility.Visible;

    /// <summary>Gets the optional tab color RGB hex.</summary>
    public string? TabColorHex { get; init; }

    /// <summary>Gets the parsed standard DrawingML chart data, when hosting a <c>c:chart</c>.</summary>
    public OoxmlChartReadData? Chart { get; init; }

    /// <summary>Gets the parsed Office 2016+ extended chart data, when hosting a <c>cx:chart</c>.</summary>
    public ExtendedChartReadData? ExtendedChart { get; init; }
}

internal sealed record WorksheetExtendedChartModel(
    ExtendedChartModel Model,
    SpreadsheetDrawingAnchor Anchor,
    string? Name);

/// <summary>
/// Represents a cached cell entry stored in an <c>ExternalWorkbookPart</c> (<c>xl/externalLinks/externalLink*.xml</c>).
/// </summary>
/// <param name="CellRef">A1 cell reference (for example, <c>"A1"</c>).</param>
/// <param name="Value">Cached scalar value (<see cref="double"/>, <see cref="int"/>, <see cref="string"/>, <see cref="bool"/>, or error string).</param>
public readonly record struct ExcelExternalLinkCellValue(string CellRef, object? Value);

/// <summary>
/// Configures an external workbook link (<c>xl/externalLinks/externalLink*.xml</c>) with optional cached sheet values.
/// </summary>
public sealed class ExcelExternalLinkOptions
{
    /// <summary>Gets or sets the external workbook target path or filename (for example, <c>"Book1.xlsx"</c>).</summary>
    public string TargetPath { get; set; } = string.Empty;

    /// <summary>Gets the ordered external sheet names declared in <c>&lt;sheetNames&gt;</c>.</summary>
    public List<string> SheetNames { get; } = new();

    /// <summary>Gets cached cell values keyed by external sheet name.</summary>
    public Dictionary<string, List<ExcelExternalLinkCellValue>> CachedCellsBySheet { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets optional external defined names (<c>Name</c>, <c>RefersTo</c>, optional 0-based <c>SheetId</c>).</summary>
    public List<(string Name, string? RefersTo, int? SheetId)> DefinedNames { get; } = new();

    /// <summary>Adds an external sheet name if not already present.</summary>
    public ExcelExternalLinkOptions AddSheet(string sheetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        string clean = sheetName.Trim();
        if (!SheetNames.Exists(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase)))
        {
            SheetNames.Add(clean);
        }
        return this;
    }

    /// <summary>Adds a cached cell value for <paramref name="sheetName"/> at <paramref name="cellRef"/>.</summary>
    public ExcelExternalLinkOptions AddCachedCell(string sheetName, string cellRef, object? value)
    {
        AddSheet(sheetName);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string norm = SpreadsheetReferenceHelper.ToCellRef(r, c);
        if (!CachedCellsBySheet.TryGetValue(sheetName.Trim(), out List<ExcelExternalLinkCellValue>? list))
        {
            list = new List<ExcelExternalLinkCellValue>();
            CachedCellsBySheet[sheetName.Trim()] = list;
        }
        list.Add(new ExcelExternalLinkCellValue(norm, value));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed <c>ExternalWorkbookPart</c> (<c>xl/externalLinks/externalLink*.xml</c>).
/// </summary>
public sealed class ExcelExternalLinkReadInfo
{
    /// <summary>Gets the 1-based external reference index (matching <c>[1]Sheet1!A1</c>).</summary>
    public int Index1Based { get; init; }

    /// <summary>Gets the external workbook target path or filename from the <c>externalLinkPath</c> relationship.</summary>
    public string TargetPath { get; init; } = string.Empty;

    /// <summary>Gets the normalized OPC part path (for example, <c>xl/externalLinks/externalLink1.xml</c>).</summary>
    public string PartPath { get; init; } = string.Empty;

    /// <summary>Gets the external sheet names declared in <c>&lt;sheetNames&gt;</c>.</summary>
    public IReadOnlyList<string> SheetNames { get; init; } = Array.Empty<string>();

    /// <summary>Gets cached cell values keyed by external sheet name and A1 cell address (case-insensitive).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, SpreadsheetCellData>> CachedSheetCells { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, SpreadsheetCellData>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets external defined names declared in <c>&lt;externalBook&gt;/&lt;definedNames&gt;</c>.</summary>
    public IReadOnlyList<SpreadsheetDefinedName> DefinedNames { get; init; } = Array.Empty<SpreadsheetDefinedName>();
}

/// <summary>
/// External data connection types per ECMA-376 <c>connection/@type</c>.
/// </summary>
public enum ExcelConnectionType
{
    /// <summary>ODBC database connection (<c>1</c>).</summary>
    Odbc = 1,

    /// <summary>DAO database connection (<c>2</c>).</summary>
    Dao = 2,

    /// <summary>Web query connection (<c>4</c>).</summary>
    WebQuery = 4,

    /// <summary>OLE DB connection (<c>5</c>).</summary>
    Oledb = 5,

    /// <summary>Text/CSV file import connection (<c>6</c>).</summary>
    TextFile = 6,

    /// <summary>ADO recordset connection (<c>7</c>).</summary>
    Ado = 7
}

/// <summary>
/// Configures an external workbook data connection (<c>xl/connections.xml</c>).
/// </summary>
public sealed class ExcelConnectionOptions
{
    /// <summary>Gets or sets the unique 1-based connection ID (auto-assigned if <c>0</c>).</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the connection name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional connection description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets the external connection type.</summary>
    public ExcelConnectionType Type { get; set; } = ExcelConnectionType.WebQuery;

    /// <summary>Gets or sets the database connection string (<c>dbPr/@connection</c>).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Gets or sets the SQL/table command (<c>dbPr/@command</c>).</summary>
    public string? Command { get; set; }

    /// <summary>Gets or sets the web query URL (<c>webPr/@url</c>).</summary>
    public string? Url { get; set; }

    /// <summary>Gets or sets the text source file path (<c>textPr/@sourceFile</c>).</summary>
    public string? SourceFile { get; set; }

    /// <summary>Gets or sets whether refresh executes in the background (default: <see langword="true"/>).</summary>
    public bool Background { get; set; } = true;

    /// <summary>Gets or sets whether the connection refreshes automatically on open.</summary>
    public bool RefreshOnLoad { get; set; }

    /// <summary>Gets or sets whether retrieved data is saved with the workbook (default: <see langword="true"/>).</summary>
    public bool SaveData { get; set; } = true;
}

/// <summary>
/// Read model representing a parsed <c>&lt;connection&gt;</c> from <c>xl/connections.xml</c>.
/// </summary>
public sealed class ExcelConnectionReadInfo
{
    /// <summary>Gets the unique connection ID.</summary>
    public int Id { get; init; }

    /// <summary>Gets the connection name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the optional connection description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the connection type.</summary>
    public ExcelConnectionType Type { get; init; } = ExcelConnectionType.Odbc;

    /// <summary>Gets the database connection string, when present.</summary>
    public string? ConnectionString { get; init; }

    /// <summary>Gets the database command, when present.</summary>
    public string? Command { get; init; }

    /// <summary>Gets the web query URL, when present.</summary>
    public string? Url { get; init; }

    /// <summary>Gets the text source file path, when present.</summary>
    public string? SourceFile { get; init; }

    /// <summary>Gets a value indicating whether background refresh is enabled.</summary>
    public bool Background { get; init; }

    /// <summary>Gets a value indicating whether refresh-on-load is enabled.</summary>
    public bool RefreshOnLoad { get; init; }

    /// <summary>Gets a value indicating whether data is saved in the workbook.</summary>
    public bool SaveData { get; init; }
}

/// <summary>
/// Configures a field column in a worksheet QueryTable (<c>&lt;queryTableField&gt;</c>).
/// </summary>
/// <param name="Name">Field/column name.</param>
/// <param name="TableColumnId">Optional 1-based linked Excel Table column ID.</param>
/// <param name="DataBound">Whether the field is bound to the external query result.</param>
/// <param name="FillFormulas">Whether adjacent formulas auto-fill down on refresh.</param>
public sealed record ExcelQueryTableFieldOptions(
    string Name,
    int? TableColumnId = null,
    bool DataBound = true,
    bool FillFormulas = false);

/// <summary>
/// Configures a worksheet QueryTable (<c>xl/queryTables/queryTable*.xml</c>) bound to a workbook connection.
/// </summary>
public sealed class ExcelQueryTableOptions
{
    /// <summary>Gets or sets the query table name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the backing <c>xl/connections.xml</c> connection ID.</summary>
    public int ConnectionId { get; set; } = 1;

    /// <summary>Gets or sets whether a header row is included (default: <see langword="true"/>).</summary>
    public bool Headers { get; set; } = true;

    /// <summary>Gets or sets whether refreshes execute in the background (default: <see langword="true"/>).</summary>
    public bool BackgroundRefresh { get; set; } = true;

    /// <summary>Gets or sets whether the query refreshes when the workbook opens.</summary>
    public bool RefreshOnLoad { get; set; }

    /// <summary>Gets or sets the row insertion/deletion policy (<c>"insertDelete"</c>, <c>"insertClear"</c>, or <c>"overwriteClear"</c>).</summary>
    public string GrowShrinkType { get; set; } = "insertDelete";

    /// <summary>Gets or sets whether column widths auto-adjust on refresh (default: <see langword="true"/>).</summary>
    public bool AdjustColumnWidth { get; set; } = true;

    /// <summary>Gets or sets whether existing cell formatting is preserved on refresh (default: <see langword="true"/>).</summary>
    public bool PreserveFormatting { get; set; } = true;

    /// <summary>Gets the query table field column definitions.</summary>
    public List<ExcelQueryTableFieldOptions> Fields { get; } = new();

    /// <summary>Adds a query table field column definition.</summary>
    public ExcelQueryTableOptions AddField(string name, int? tableColumnId = null, bool dataBound = true, bool fillFormulas = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Fields.Add(new ExcelQueryTableFieldOptions(name.Trim(), tableColumnId, dataBound, fillFormulas));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed worksheet <c>QueryTablePart</c> (<c>xl/queryTables/queryTable*.xml</c>).
/// </summary>
public sealed class ExcelQueryTableReadInfo
{
    /// <summary>Gets the query table name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the linked workbook connection ID.</summary>
    public int ConnectionId { get; init; }

    /// <summary>Gets the OPC part path.</summary>
    public string PartPath { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether headers are enabled.</summary>
    public bool Headers { get; init; } = true;

    /// <summary>Gets a value indicating whether background refresh is enabled.</summary>
    public bool BackgroundRefresh { get; init; }

    /// <summary>Gets a value indicating whether refresh-on-load is enabled.</summary>
    public bool RefreshOnLoad { get; init; }

    /// <summary>Gets the grow/shrink row update strategy.</summary>
    public string? GrowShrinkType { get; init; }

    /// <summary>Gets the parsed query table field names.</summary>
    public IReadOnlyList<string> FieldNames { get; init; } = Array.Empty<string>();
}
