using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents a single row of cells read from an Excel worksheet with O(1) column access
/// by 0-based index, 1-based column number, Excel column letter, or header name.
/// </summary>
public sealed class SpreadsheetRowData
{
    private readonly SpreadsheetCellData[] _cells;
    private readonly bool _isDenseFromCol1;
    private readonly FrozenDictionary<string, int>? _headerColumns;

    /// <summary>
    /// Initializes a new instance of <see cref="SpreadsheetRowData"/>.
    /// </summary>
    internal SpreadsheetRowData(
        int rowNumber,
        SpreadsheetCellData[] cells,
        bool isDenseFromCol1,
        FrozenDictionary<string, int>? headerColumns = null)
    {
        RowNumber = rowNumber;
        _cells = cells;
        _isDenseFromCol1 = isDenseFromCol1;
        _headerColumns = headerColumns;
    }

    /// <summary>Gets the 1-based Excel row number.</summary>
    public int RowNumber { get; }

    /// <summary>Gets the number of non-omitted cells present in this row.</summary>
    public int CellCount => _cells.Length;

    /// <summary>Gets the highest 1-based column index present in this row, or <c>0</c> if empty.</summary>
    public int MaxColumn1Based => _cells.Length == 0 ? 0 : _cells[^1].Column1Based;

    /// <summary>Gets the cells present in this row, ordered by ascending column index.</summary>
    public IReadOnlyList<SpreadsheetCellData> Cells => _cells;

    /// <summary>
    /// Gets the cell at the specified 0-based column index (column 0 corresponds to column <c>A</c>).
    /// Returns an empty cell placeholder when the column is absent.
    /// </summary>
    public SpreadsheetCellData this[int zeroBasedColumnIndex]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(zeroBasedColumnIndex);
            return GetCell(zeroBasedColumnIndex + 1);
        }
    }

    /// <summary>
    /// Gets the cell identified by a header name (when header mapping is active) or by an Excel column letter such as <c>"B"</c>.
    /// </summary>
    public SpreadsheetCellData this[string columnOrHeader]
    {
        get
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(columnOrHeader);
            if (_headerColumns is not null)
            {
                FrozenDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lookup =
                    _headerColumns.GetAlternateLookup<ReadOnlySpan<char>>();
                if (lookup.TryGetValue(columnOrHeader.AsSpan().Trim(), out int headerCol))
                {
                    return GetCell(headerCol);
                }
            }

            if (TryParseColumnLetter(columnOrHeader.AsSpan().Trim(), out int col1Based))
            {
                return GetCell(col1Based);
            }

            throw new KeyNotFoundException($"Column or header '{columnOrHeader}' was not found in row {RowNumber}.");
        }
    }

    /// <summary>
    /// Gets the cell at the specified 1-based column number, returning an empty placeholder if omitted.
    /// </summary>
    public SpreadsheetCellData GetCell(int col1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        if (_cells.Length == 0)
        {
            return SpreadsheetCellData.Empty(RowNumber, col1Based);
        }

        if (_isDenseFromCol1)
        {
            return col1Based <= _cells.Length
                ? _cells[col1Based - 1]
                : SpreadsheetCellData.Empty(RowNumber, col1Based);
        }

        int lo = 0;
        int hi = _cells.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int midCol = _cells[mid].Column1Based;
            if (midCol == col1Based)
            {
                return _cells[mid];
            }

            if (midCol < col1Based)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return SpreadsheetCellData.Empty(RowNumber, col1Based);
    }

    /// <summary>
    /// Gets the cell at the specified Excel column letter (for example, <c>"A"</c> or <c>"AA"</c>).
    /// </summary>
    public SpreadsheetCellData GetCellByColumn(string columnLetter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnLetter);
        if (!TryParseColumnLetter(columnLetter.AsSpan().Trim(), out int col1Based))
        {
            throw new ArgumentException($"Invalid Excel column letter '{columnLetter}'.", nameof(columnLetter));
        }

        return GetCell(col1Based);
    }

    /// <summary>
    /// Gets the cell associated with <paramref name="headerName"/> (case-insensitive).
    /// </summary>
    public SpreadsheetCellData GetCellByHeader(string headerName)
    {
        if (TryGetCellByHeader(headerName, out SpreadsheetCellData cell))
        {
            return cell;
        }

        throw new KeyNotFoundException($"Header '{headerName}' was not found for row {RowNumber}.");
    }

    /// <summary>
    /// Attempts to retrieve the cell associated with <paramref name="headerName"/> (case-insensitive).
    /// </summary>
    public bool TryGetCellByHeader(string headerName, out SpreadsheetCellData cell)
    {
        if (_headerColumns is not null && !string.IsNullOrWhiteSpace(headerName))
        {
            FrozenDictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lookup =
                _headerColumns.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(headerName.AsSpan().Trim(), out int col1Based))
            {
                cell = GetCell(col1Based);
                return true;
            }
        }

        cell = SpreadsheetCellData.Empty(RowNumber, 1);
        return false;
    }

    /// <summary>Gets the string value at the specified 0-based column index.</summary>
    public string GetString(int zeroBasedColumnIndex) => this[zeroBasedColumnIndex].AsString();

    /// <summary>Gets the string value for the specified header name or column letter.</summary>
    public string GetString(string columnOrHeader) => this[columnOrHeader].AsString();

    /// <summary>Attempts to read a <see cref="double"/> for the specified header name or column letter.</summary>
    public bool TryGetDouble(string columnOrHeader, out double value) => this[columnOrHeader].TryGetDouble(out value);

    /// <summary>Attempts to read a <see cref="decimal"/> for the specified header name or column letter.</summary>
    public bool TryGetDecimal(string columnOrHeader, out decimal value) => this[columnOrHeader].TryGetDecimal(out value);

    /// <summary>Attempts to read a <see cref="long"/> for the specified header name or column letter.</summary>
    public bool TryGetInt64(string columnOrHeader, out long value) => this[columnOrHeader].TryGetInt64(out value);

    /// <summary>Attempts to read a <see cref="bool"/> for the specified header name or column letter.</summary>
    public bool TryGetBoolean(string columnOrHeader, out bool value) => this[columnOrHeader].TryGetBoolean(out value);

    /// <summary>Attempts to read a <see cref="DateTime"/> for the specified header name or column letter.</summary>
    public bool TryGetDateTime(string columnOrHeader, out DateTime value) => this[columnOrHeader].TryGetDateTime(out value);

    internal SpreadsheetRowData WithHeaders(FrozenDictionary<string, int>? headers) =>
        ReferenceEquals(_headerColumns, headers)
            ? this
            : new SpreadsheetRowData(RowNumber, _cells, _isDenseFromCol1, headers);

    internal static bool TryParseColumnLetter(ReadOnlySpan<char> span, out int col1Based)
    {
        col1Based = 0;
        if (span.IsEmpty || span.Length > 3)
        {
            return false;
        }

        int acc = 0;
        for (int i = 0; i < span.Length; i++)
        {
            char c = char.ToUpperInvariant(span[i]);
            if (c < 'A' || c > 'Z')
            {
                return false;
            }

            acc = (acc * 26) + (c - 'A' + 1);
        }

        if (acc is < 1 or > 16384)
        {
            return false;
        }

        col1Based = acc;
        return true;
    }
}

/// <summary>
/// Represents an immutable structured view of a single Excel worksheet.
/// </summary>
public sealed partial class WorksheetReadData
{
    private Dictionary<(int Row, int Col), SpreadsheetCellData>? _coordLookup;
    private FrozenDictionary<string, SpreadsheetCellData>? _cellLookup;
    private readonly FormulaValue[]? _denseConstants;
    private readonly SpreadsheetCellData?[]? _denseCells;
    private readonly int _denseMaxRow;
    private readonly int _denseMaxCol;
    private readonly bool _isDate1904;

    /// <summary>
    /// Initializes a new instance of <see cref="WorksheetReadData"/>.
    /// </summary>
    internal WorksheetReadData(
        string name,
        int sheetIndex,
        string partPath,
        IReadOnlyList<SpreadsheetRowData> rows,
        IReadOnlyList<string> mergedRanges,
        Dictionary<(int Row, int Col), SpreadsheetCellData> coordLookup,
        FrozenDictionary<string, SpreadsheetCellData>? cellLookup,
        IReadOnlyDictionary<int, double>? columnWidths = null,
        IReadOnlyDictionary<int, double>? rowHeights = null,
        IReadOnlyList<SpreadsheetConditionalFormatRule>? conditionalFormats = null,
        IReadOnlySet<int>? hiddenRows = null,
        WorksheetReadExtras? extras = null)
    {
        Name = name;
        SheetIndex = sheetIndex;
        PartPath = partPath;
        Rows = rows;
        MergedRanges = mergedRanges;
        _coordLookup = coordLookup;
        _cellLookup = cellLookup;
        ColumnWidths = columnWidths ?? FrozenDictionary<int, double>.Empty;
        RowHeights = rowHeights ?? FrozenDictionary<int, double>.Empty;
        ConditionalFormats = conditionalFormats ?? Array.Empty<SpreadsheetConditionalFormatRule>();
        HiddenRows = hiddenRows ?? FrozenSet<int>.Empty;
        Visibility = extras?.Visibility ?? WorksheetVisibility.Visible;
        HiddenColumns = extras?.HiddenColumns ?? FrozenSet<int>.Empty;
        ColumnOutlineLevels = extras?.ColumnOutlineLevels ?? FrozenDictionary<int, int>.Empty;
        RowOutlineLevels = extras?.RowOutlineLevels ?? FrozenDictionary<int, int>.Empty;
        Hyperlinks = extras?.Hyperlinks ?? Array.Empty<ExcelHyperlinkReadInfo>();
        DataValidations = extras?.DataValidations ?? Array.Empty<ExcelDataValidationReadInfo>();
        AutoFilter = extras?.AutoFilter;
        SortState = extras?.SortState;
        SheetView = extras?.SheetView;
        PageSetup = extras?.PageSetup;
        Protection = extras?.Protection;
        ProtectedRanges = extras?.ProtectedRanges ?? Array.Empty<ExcelProtectedRangeReadInfo>();
        Comments = extras?.Comments ?? Array.Empty<ExcelLegacyCommentInfo>();
        ThreadedComments = extras?.ThreadedComments ?? Array.Empty<ExcelThreadedCommentInfo>();
        SparklineGroups = extras?.SparklineGroups ?? Array.Empty<ExcelSparklineGroupReadInfo>();
        Slicers = extras?.Slicers ?? Array.Empty<ExcelSlicerReadInfo>();
        Timelines = extras?.Timelines ?? Array.Empty<ExcelTimelineReadInfo>();
        Drawings = extras?.Drawings ?? Array.Empty<SpreadsheetDrawingReadItem>();
        Charts = extras?.Charts ?? Array.Empty<OoxmlChartReadData>();
        ExtendedCharts = extras?.ExtendedCharts ?? Array.Empty<ExtendedChartReadData>();
        QueryTables = extras?.QueryTables ?? Array.Empty<ExcelQueryTableReadInfo>();
        TabColorHex = extras?.TabColorHex;
        OutlineSummaryBelow = extras?.OutlineSummaryBelow;
        OutlineSummaryRight = extras?.OutlineSummaryRight;
        FitToPage = extras?.FitToPage ?? false;
        SheetFormatProperties = extras?.SheetFormatProperties;
        SheetCalcProperties = extras?.SheetCalcProperties;
        IgnoredErrors = extras?.IgnoredErrors ?? Array.Empty<ExcelIgnoredErrorReadInfo>();
        Scenarios = extras?.Scenarios;
        CustomSheetViews = extras?.CustomSheetViews ?? Array.Empty<ExcelCustomSheetViewReadInfo>();
        DataConsolidate = extras?.DataConsolidate;
        PhoneticProperties = extras?.PhoneticProperties;
        CellWatches = extras?.CellWatches ?? Array.Empty<string>();
        OleObjects = extras?.OleObjects ?? Array.Empty<ExcelOleObjectReadInfo>();
        SingleCellTables = extras?.SingleCellTables ?? Array.Empty<ExcelSingleCellTableEntryReadInfo>();
        SortMap = extras?.SortMap;
        NamedSheetViews = extras?.NamedSheetViews ?? Array.Empty<ExcelNamedSheetViewReadInfo>();
        PrinterSettingsBytes = extras?.PrinterSettingsBytes;
        SmartArtDiagrams = extras?.SmartArtDiagrams ?? Array.Empty<ExcelSmartArtReadInfo>();
        ChartUserShapes = extras?.ChartUserShapes ?? Array.Empty<ChartUserShapeModel>();
        BackgroundImageBytes = extras?.BackgroundImageBytes;
        DynamicArrayCells = extras?.DynamicArrayCells ?? Array.Empty<string>();
        RichValueCells = extras?.RichValueCells ?? FrozenDictionary<string, int>.Empty;
        HasAnyFormulaCell = true;
        HasAnySavedArrayFormulaRef = true;
    }

    internal WorksheetReadData(
        string name,
        int sheetIndex,
        string partPath,
        FormulaValue[]? denseConstants,
        SpreadsheetCellData?[]? denseCells,
        int denseMaxRow,
        int denseMaxCol,
        Dictionary<(int Row, int Col), SpreadsheetCellData>? sparseLookup,
        bool hasAnyFormulaCell,
        (int MinRow, int MinCol, int MaxRow, int MaxCol) usedBounds,
        bool isDate1904,
        IReadOnlySet<int>? hiddenRows)
    {
        Name = name;
        SheetIndex = sheetIndex;
        PartPath = partPath;
        Rows = Array.Empty<SpreadsheetRowData>();
        MergedRanges = Array.Empty<string>();
        _denseConstants = denseConstants;
        _denseCells = denseCells;
        _denseMaxRow = denseMaxRow;
        _denseMaxCol = denseMaxCol;
        _coordLookup = sparseLookup;
        _cellLookup = FrozenDictionary<string, SpreadsheetCellData>.Empty;
        _isDate1904 = isDate1904;
        ColumnWidths = FrozenDictionary<int, double>.Empty;
        RowHeights = FrozenDictionary<int, double>.Empty;
        ConditionalFormats = Array.Empty<SpreadsheetConditionalFormatRule>();
        HiddenRows = hiddenRows ?? FrozenSet<int>.Empty;
        Visibility = WorksheetVisibility.Visible;
        HiddenColumns = FrozenSet<int>.Empty;
        ColumnOutlineLevels = FrozenDictionary<int, int>.Empty;
        RowOutlineLevels = FrozenDictionary<int, int>.Empty;
        Hyperlinks = Array.Empty<ExcelHyperlinkReadInfo>();
        DataValidations = Array.Empty<ExcelDataValidationReadInfo>();
        ProtectedRanges = Array.Empty<ExcelProtectedRangeReadInfo>();
        Comments = Array.Empty<ExcelLegacyCommentInfo>();
        ThreadedComments = Array.Empty<ExcelThreadedCommentInfo>();
        SparklineGroups = Array.Empty<ExcelSparklineGroupReadInfo>();
        Slicers = Array.Empty<ExcelSlicerReadInfo>();
        Timelines = Array.Empty<ExcelTimelineReadInfo>();
        Drawings = Array.Empty<SpreadsheetDrawingReadItem>();
        Charts = Array.Empty<OoxmlChartReadData>();
        ExtendedCharts = Array.Empty<ExtendedChartReadData>();
        QueryTables = Array.Empty<ExcelQueryTableReadInfo>();
        IgnoredErrors = Array.Empty<ExcelIgnoredErrorReadInfo>();
        CustomSheetViews = Array.Empty<ExcelCustomSheetViewReadInfo>();
        CellWatches = Array.Empty<string>();
        OleObjects = Array.Empty<ExcelOleObjectReadInfo>();
        SingleCellTables = Array.Empty<ExcelSingleCellTableEntryReadInfo>();
        NamedSheetViews = Array.Empty<ExcelNamedSheetViewReadInfo>();
        SmartArtDiagrams = Array.Empty<ExcelSmartArtReadInfo>();
        ChartUserShapes = Array.Empty<ChartUserShapeModel>();
        DynamicArrayCells = Array.Empty<string>();
        RichValueCells = FrozenDictionary<string, int>.Empty;
        HasAnyFormulaCell = hasAnyFormulaCell;
        HasAnySavedArrayFormulaRef = false;
        PrecomputedUsedBounds = usedBounds;
    }

    /// <summary>Gets the worksheet tab name.</summary>
    public string Name { get; }

    /// <summary>Gets the zero-based worksheet index within the workbook.</summary>
    public int SheetIndex { get; }

    /// <summary>Gets the normalized OPC part path of the worksheet (for example, <c>xl/worksheets/sheet1.xml</c>).</summary>
    public string PartPath { get; }

    /// <summary>Gets all non-empty rows in ascending row order.</summary>
    public IReadOnlyList<SpreadsheetRowData> Rows { get; }

    /// <summary>Gets all merged cell range references (for example, <c>"A6:D6"</c>).</summary>
    public IReadOnlyList<string> MergedRanges { get; }

    /// <summary>Gets explicit column widths keyed by 1-based column index (parsed from <c>&lt;cols&gt;&lt;col/&gt;</c>).</summary>
    public IReadOnlyDictionary<int, double> ColumnWidths { get; }

    /// <summary>Gets explicit row heights in points keyed by 1-based row number (parsed from <c>&lt;row ht="..."/&gt;</c>).</summary>
    public IReadOnlyDictionary<int, double> RowHeights { get; }

    /// <summary>Gets conditional formatting rules read from <c>&lt;conditionalFormatting&gt;</c> resolved against <c>xl/styles.xml</c> <c>&lt;dxfs&gt;</c>.</summary>
    public IReadOnlyList<SpreadsheetConditionalFormatRule> ConditionalFormats { get; }

    /// <summary>Gets the 1-based row numbers marked <c>hidden="1"</c> in the worksheet XML.</summary>
    public IReadOnlySet<int> HiddenRows { get; }

    /// <summary>Gets the worksheet visibility state parsed from <c>sheet/@state</c>.</summary>
    public WorksheetVisibility Visibility { get; }

    /// <summary>Gets the 1-based column indices marked <c>hidden="1"</c> in <c>&lt;cols&gt;</c>.</summary>
    public IReadOnlySet<int> HiddenColumns { get; }

    /// <summary>Gets column outline grouping levels keyed by 1-based column index (<c>col/@outlineLevel</c>).</summary>
    public IReadOnlyDictionary<int, int> ColumnOutlineLevels { get; }

    /// <summary>Gets row outline grouping levels keyed by 1-based row index (<c>row/@outlineLevel</c>).</summary>
    public IReadOnlyDictionary<int, int> RowOutlineLevels { get; }

    /// <summary>Gets hyperlinks parsed from <c>&lt;hyperlinks&gt;</c> resolved against worksheet relationships.</summary>
    public IReadOnlyList<ExcelHyperlinkReadInfo> Hyperlinks { get; }

    /// <summary>Gets data validation rules parsed from <c>&lt;dataValidations&gt;</c> and <c>x14:dataValidations</c>.</summary>
    public IReadOnlyList<ExcelDataValidationReadInfo> DataValidations { get; }

    /// <summary>Gets parsed AutoFilter criteria and nested sort state (<c>&lt;autoFilter&gt;</c>), if present.</summary>
    public ExcelAutoFilterReadInfo? AutoFilter { get; }

    /// <summary>Gets parsed standalone worksheet sort state (<c>&lt;sortState&gt;</c>), if present.</summary>
    public ExcelSortStateReadInfo? SortState { get; }

    /// <summary>Gets parsed worksheet view settings (gridlines, RTL, zoom, freeze/split panes), if present.</summary>
    public ExcelSheetViewReadInfo? SheetView { get; }

    /// <summary>Gets parsed page setup, margins, print options, headers/footers, and manual breaks, if present.</summary>
    public ExcelPageSetupReadInfo? PageSetup { get; }

    /// <summary>Gets parsed worksheet protection settings (<c>&lt;sheetProtection&gt;</c>), if present.</summary>
    public ExcelSheetProtectionReadInfo? Protection { get; }

    /// <summary>Gets parsed worksheet protected ranges (<c>&lt;protectedRanges&gt;</c>).</summary>
    public IReadOnlyList<ExcelProtectedRangeReadInfo> ProtectedRanges { get; }

    /// <summary>Gets legacy cell comments/notes parsed from <c>xl/comments*.xml</c>.</summary>
    public IReadOnlyList<ExcelLegacyCommentInfo> Comments { get; }

    /// <summary>Gets Excel 365 threaded comments parsed from <c>xl/threadedComments/*.xml</c> and <c>xl/persons/person.xml</c>.</summary>
    public IReadOnlyList<ExcelThreadedCommentInfo> ThreadedComments { get; }

    /// <summary>Gets Office 2010+ sparkline groups parsed from worksheet <c>x14:sparklineGroups</c>.</summary>
    public IReadOnlyList<ExcelSparklineGroupReadInfo> SparklineGroups { get; }

    /// <summary>Gets slicers linked to this worksheet joined with their backing slicer caches.</summary>
    public IReadOnlyList<ExcelSlicerReadInfo> Slicers { get; }

    /// <summary>Gets date timelines linked to this worksheet joined with their backing timeline caches.</summary>
    public IReadOnlyList<ExcelTimelineReadInfo> Timelines { get; }

    /// <summary>Gets drawing objects (shapes, connectors, groups, images, charts, extended charts) parsed from <c>xl/drawings/drawing*.xml</c>.</summary>
    public IReadOnlyList<SpreadsheetDrawingReadItem> Drawings { get; }

    /// <summary>Gets standard DrawingML charts parsed via <see cref="OoxmlChartReader"/> from this worksheet's drawing part.</summary>
    public IReadOnlyList<OoxmlChartReadData> Charts { get; }

    /// <summary>Gets Office 2016+ extended charts (<c>cx:*</c>) parsed via <see cref="ExtendedChartXmlReader"/> from this worksheet's drawing part.</summary>
    public IReadOnlyList<ExtendedChartReadData> ExtendedCharts { get; }

    /// <summary>Gets QueryTables (<c>xl/queryTables/queryTable*.xml</c>) linked to this worksheet.</summary>
    public IReadOnlyList<ExcelQueryTableReadInfo> QueryTables { get; }

    /// <summary>Gets a case-insensitive A1 address lookup table for all cells in this worksheet.</summary>
    public IReadOnlyDictionary<string, SpreadsheetCellData> CellLookup => EnsureCellLookup();

    private FrozenDictionary<string, SpreadsheetCellData> EnsureCellLookup()
    {
        FrozenDictionary<string, SpreadsheetCellData>? existing = _cellLookup;
        if (existing is not null)
        {
            return existing;
        }

        Dictionary<(int Row, int Col), SpreadsheetCellData> coords = EnsureCoordLookup();
        if (coords.Count == 0)
        {
            return _cellLookup = FrozenDictionary<string, SpreadsheetCellData>.Empty;
        }

        var map = new Dictionary<string, SpreadsheetCellData>(coords.Count, StringComparer.OrdinalIgnoreCase);
        foreach (SpreadsheetCellData cell in coords.Values)
        {
            map[cell.Address] = cell;
        }

        FrozenDictionary<string, SpreadsheetCellData> frozen = map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _cellLookup = frozen;
        return frozen;
    }

    internal IReadOnlyDictionary<(int Row, int Col), SpreadsheetCellData> CoordLookup => EnsureCoordLookup();

    internal bool HasDenseConstants => _denseConstants is not null;
    internal bool HasAnyFormulaCell { get; }
    internal bool HasAnySavedArrayFormulaRef { get; }
    internal (int MinRow, int MinCol, int MaxRow, int MaxCol)? PrecomputedUsedBounds { get; }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal FormulaValue GetDenseConstant(int row1Based, int col1Based)
    {
        FormulaValue[]? grid = _denseConstants;
        if (grid is not null &&
            (uint)(row1Based - 1) < (uint)_denseMaxRow &&
            (uint)(col1Based - 1) < (uint)_denseMaxCol)
        {
            return grid[((row1Based - 1) * _denseMaxCol) + (col1Based - 1)];
        }
        return FormulaValue.Empty;
    }

    /// <summary>
    /// Looks up a cell by A1-style address (such as <c>"B2"</c> or <c>"$B$2"</c>), returning <see langword="null"/> if absent.
    /// </summary>
    public SpreadsheetCellData? GetCell(string a1Address)
    {
        if (string.IsNullOrWhiteSpace(a1Address))
        {
            return null;
        }

        ReadOnlySpan<char> trimmed = a1Address.AsSpan().Trim();
        if (WorkbookReader.TryParseCellAddress(trimmed, out int row, out int col))
        {
            return GetCell(row, col);
        }

        FrozenDictionary<string, SpreadsheetCellData>? existing = _cellLookup;
        if (existing is not null)
        {
            FrozenDictionary<string, SpreadsheetCellData>.AlternateLookup<ReadOnlySpan<char>> lookup =
                existing.GetAlternateLookup<ReadOnlySpan<char>>();
            return lookup.TryGetValue(trimmed, out SpreadsheetCellData? found) ? found : null;
        }

        return null;
    }

    /// <summary>
    /// Looks up a cell by 1-based row and column coordinates, returning <see langword="null"/> if absent.
    /// </summary>
    public SpreadsheetCellData? GetCell(int row1Based, int col1Based)
    {
        if (row1Based < 1 || col1Based < 1)
        {
            return null;
        }

        if (_denseCells is not null)
        {
            return (uint)(row1Based - 1) < (uint)_denseMaxRow && (uint)(col1Based - 1) < (uint)_denseMaxCol
                ? _denseCells[((row1Based - 1) * _denseMaxCol) + (col1Based - 1)]
                : null;
        }

        if (_denseConstants is not null)
        {
            FormulaValue v = GetDenseConstant(row1Based, col1Based);
            return v.Kind == FormulaValueKind.Empty ? null : MaterializeCellDataFromFormulaValue(row1Based, col1Based, v, _isDate1904);
        }

        return _coordLookup is not null && _coordLookup.TryGetValue((row1Based, col1Based), out SpreadsheetCellData? cell) ? cell : null;
    }

    private Dictionary<(int Row, int Col), SpreadsheetCellData> EnsureCoordLookup()
    {
        if (_coordLookup is not null)
        {
            return _coordLookup;
        }

        var map = new Dictionary<(int Row, int Col), SpreadsheetCellData>();
        if (_denseCells is not null)
        {
            for (int r = 0; r < _denseMaxRow; r++)
            {
                int rowOffset = r * _denseMaxCol;
                for (int c = 0; c < _denseMaxCol; c++)
                {
                    SpreadsheetCellData? cell = _denseCells[rowOffset + c];
                    if (cell is not null)
                    {
                        map[(r + 1, c + 1)] = cell;
                    }
                }
            }
        }
        else if (_denseConstants is not null)
        {
            for (int r = 0; r < _denseMaxRow; r++)
            {
                int rowOffset = r * _denseMaxCol;
                for (int c = 0; c < _denseMaxCol; c++)
                {
                    FormulaValue v = _denseConstants[rowOffset + c];
                    if (v.Kind != FormulaValueKind.Empty)
                    {
                        map[(r + 1, c + 1)] = MaterializeCellDataFromFormulaValue(r + 1, c + 1, v, _isDate1904);
                    }
                }
            }
        }

        _coordLookup = map;
        return map;
    }

    private static SpreadsheetCellData MaterializeCellDataFromFormulaValue(int row1Based, int col1Based, FormulaValue v, bool isDate1904) =>
        v.Kind switch
        {
            FormulaValueKind.Number => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, null, numericValue: v.NumberValue, isDate1904: isDate1904),
            FormulaValueKind.Boolean => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Boolean, v.BooleanValue ? "TRUE" : "FALSE", boolValue: v.BooleanValue, isDate1904: isDate1904),
            FormulaValueKind.Error => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Error, v.ErrorCode, isDate1904: isDate1904),
            _ => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Text, v.TextValue, isDate1904: isDate1904)
        };

    /// <summary>
    /// Projects worksheet rows into strongly typed objects using an AOT-safe zero-reflection mapper delegate.
    /// When <paramref name="hasHeaderRow"/> is <see langword="true"/>, the first row supplies header names for
    /// <see cref="SpreadsheetRowData"/> lookups and is excluded from the returned items.
    /// </summary>
    public IReadOnlyList<T> ReadRows<T>(Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        if (Rows.Count == 0)
        {
            return Array.Empty<T>();
        }

        int startIdx = 0;
        FrozenDictionary<string, int>? headers = null;
        if (hasHeaderRow)
        {
            headers = WorkbookReader.BuildHeaderMap(Rows[0]);
            startIdx = 1;
            if (Rows.Count <= 1)
            {
                return Array.Empty<T>();
            }
        }

        var result = new T[Rows.Count - startIdx];
        for (int i = startIdx; i < Rows.Count; i++)
        {
            SpreadsheetRowData row = headers is not null ? Rows[i].WithHeaders(headers) : Rows[i];
            result[i - startIdx] = mapper(row);
        }

        return result;
    }
}

/// <summary>Represents a workbook- or worksheet-scoped Excel defined name (<c>&lt;definedName&gt;</c>).</summary>
public sealed record SpreadsheetDefinedName(string Name, string Formula, int? LocalSheetId = null);

/// <summary>Represents Excel Table metadata (<c>xl/tables/table*.xml</c>) for structured reference resolution.</summary>
public sealed record SpreadsheetTableMetadata(
    string Name,
    string SheetName,
    string RefA1,
    IReadOnlyList<string> ColumnNames,
    bool HasHeaderRow = true,
    bool HasTotalsRow = false);

/// <summary>
/// Represents an immutable structured DOM of an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>).
/// </summary>
public sealed partial class WorkbookReadData
{
    private FrozenDictionary<string, WorksheetReadData>? _sheetsByName;

    /// <summary>Initializes a new instance of <see cref="WorkbookReadData"/>.</summary>
    internal WorkbookReadData(
        WorkbookReadMetadata metadata,
        bool isDate1904,
        IReadOnlyList<WorksheetReadData> sheets)
        : this(metadata, isDate1904, sheets, Array.Empty<SpreadsheetDefinedName>(), Array.Empty<SpreadsheetTableMetadata>())
    {
    }

    /// <summary>Initializes a new instance of <see cref="WorkbookReadData"/> with defined names and table metadata.</summary>
    internal WorkbookReadData(
        WorkbookReadMetadata metadata,
        bool isDate1904,
        IReadOnlyList<WorksheetReadData> sheets,
        IReadOnlyList<SpreadsheetDefinedName>? definedNames,
        IReadOnlyList<SpreadsheetTableMetadata>? tables,
        ExcelWorkbookProtectionReadInfo? protection = null,
        WorkbookReadExtras? extras = null)
    {
        Metadata = metadata;
        IsDate1904 = isDate1904;
        Sheets = sheets;
        DefinedNames = definedNames ?? Array.Empty<SpreadsheetDefinedName>();
        Tables = tables ?? Array.Empty<SpreadsheetTableMetadata>();
        Protection = protection;
        PivotTables = extras?.PivotTables ?? Array.Empty<ExcelPivotTableReadInfo>();
        ChartSheets = extras?.ChartSheets ?? Array.Empty<ExcelChartSheetReadInfo>();
        ExternalLinks = extras?.ExternalLinks ?? Array.Empty<ExcelExternalLinkReadInfo>();
        Connections = extras?.Connections ?? Array.Empty<ExcelConnectionReadInfo>();
        CustomProperties = extras?.CustomProperties ?? Array.Empty<DocumentCustomProperty>();
        ExtendedProperties = extras?.ExtendedProperties;
        RichData = extras?.RichData;
        XmlMaps = extras?.XmlMaps;
        VolatileDependencies = extras?.VolatileDependencies;
        ThumbnailBytes = extras?.ThumbnailBytes;
        CalcProperties = extras?.CalcProperties;
        WorkbookProperties = extras?.WorkbookProperties;
        WorkbookView = extras?.WorkbookView;
        SmartTags = extras?.SmartTags;
        NamedCellStyles = extras?.NamedCellStyles ?? Array.Empty<ExcelNamedCellStyleReadInfo>();
        CustomTableStyles = extras?.CustomTableStyles ?? Array.Empty<ExcelCustomTableStyleReadInfo>();
        DefaultTableStyle = extras?.DefaultTableStyle;
        DefaultPivotStyle = extras?.DefaultPivotStyle;

        if (sheets.Count > 8)
        {
            _sheetsByName = BuildSheetsByName(sheets);
        }
    }

    private static FrozenDictionary<string, WorksheetReadData> BuildSheetsByName(IReadOnlyList<WorksheetReadData> sheets)
    {
        var map = new Dictionary<string, WorksheetReadData>(sheets.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sheets.Count; i++) map.TryAdd(sheets[i].Name, sheets[i]);
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets the workbook core metadata.</summary>
    public WorkbookReadMetadata Metadata { get; }

    /// <summary>Gets a value indicating whether the workbook uses the 1904 date system (<c>workbookPr[@date1904="1"]</c>).</summary>
    public bool IsDate1904 { get; }

    /// <summary>Gets all worksheets in workbook tab order.</summary>
    public IReadOnlyList<WorksheetReadData> Sheets { get; }

    /// <summary>Gets all workbook- and sheet-scoped defined names parsed from <c>xl/workbook.xml</c>.</summary>
    public IReadOnlyList<SpreadsheetDefinedName> DefinedNames { get; }

    /// <summary>Gets all Excel tables parsed from worksheet <c>tableParts</c> relationships.</summary>
    public IReadOnlyList<SpreadsheetTableMetadata> Tables { get; }

    /// <summary>Gets parsed workbook protection settings (<c>&lt;workbookProtection&gt;</c>), if present.</summary>
    public ExcelWorkbookProtectionReadInfo? Protection { get; }

    /// <summary>Gets all PivotTables parsed from worksheet relationships joined with their backing PivotCache definitions.</summary>
    public IReadOnlyList<ExcelPivotTableReadInfo> PivotTables { get; }

    /// <summary>Gets all dedicated Chartsheets (<c>xl/chartsheets/sheet*.xml</c>) with parsed chart models.</summary>
    public IReadOnlyList<ExcelChartSheetReadInfo> ChartSheets { get; }

    /// <summary>Gets all external workbook links (<c>xl/externalLinks/externalLink*.xml</c>) with cached sheet values.</summary>
    public IReadOnlyList<ExcelExternalLinkReadInfo> ExternalLinks { get; }

    /// <summary>Gets all workbook external data connections parsed from <c>xl/connections.xml</c>.</summary>
    public IReadOnlyList<ExcelConnectionReadInfo> Connections { get; }

    /// <summary>Gets typed custom file properties parsed from <c>docProps/custom.xml</c>.</summary>
    public IReadOnlyList<DocumentCustomProperty> CustomProperties { get; }

    /// <summary>Gets extended application properties parsed from <c>docProps/app.xml</c>, when present.</summary>
    public DocumentExtendedProperties? ExtendedProperties { get; }

    /// <summary>Gets the worksheet with the specified case-insensitive tab name.</summary>
    public WorksheetReadData this[string name] => GetSheet(name);

    /// <summary>Gets the worksheet at the specified zero-based index.</summary>
    public WorksheetReadData this[int index] => Sheets[index];

    /// <summary>
    /// Gets the worksheet with the specified case-insensitive tab name, throwing <see cref="KeyNotFoundException"/> if missing.
    /// </summary>
    public WorksheetReadData GetSheet(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (TryGetSheet(name, out WorksheetReadData? sheet) && sheet is not null)
        {
            return sheet;
        }

        throw new KeyNotFoundException($"Worksheet '{name}' was not found in workbook.");
    }

    /// <summary>
    /// Attempts to look up a worksheet by case-insensitive tab name.
    /// </summary>
    public bool TryGetSheet(string name, out WorksheetReadData? sheet)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            sheet = null;
            return false;
        }

        IReadOnlyList<WorksheetReadData> sheets = Sheets;
        int count = sheets.Count;
        if (count <= 8)
        {
            for (int i = 0; i < count; i++)
            {
                if (ReferenceEquals(sheets[i].Name, name))
                {
                    sheet = sheets[i];
                    return true;
                }
            }

            ReadOnlySpan<char> trimmed = name.AsSpan().Trim();
            for (int i = 0; i < count; i++)
            {
                if (trimmed.Equals(sheets[i].Name.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    sheet = sheets[i];
                    return true;
                }
            }

            sheet = null;
            return false;
        }

        FrozenDictionary<string, WorksheetReadData> frozen = _sheetsByName ??= BuildSheetsByName(sheets);
        FrozenDictionary<string, WorksheetReadData>.AlternateLookup<ReadOnlySpan<char>> lookup =
            frozen.GetAlternateLookup<ReadOnlySpan<char>>();
        return lookup.TryGetValue(name.AsSpan().Trim(), out sheet);
    }

    /// <summary>
    /// Projects rows of the named worksheet into strongly typed objects using an AOT-safe zero-reflection mapper delegate.
    /// </summary>
    public IReadOnlyList<T> ReadRows<T>(string sheetName, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true) =>
        GetSheet(sheetName).ReadRows(mapper, hasHeaderRow);
}

internal static class ExcelDateHelper
{
    private const double MinValidSerial = 0.0;
    private const double MaxValidSerial = 2958466.0;
    private const double MaxValidSerial1904 = 2957004.0;
    private const double MaxSafeOADateSerial = 2958465.9999999;
    private const double MaxSafe1904Serial = 2957003.9999999;
    private static readonly DateTime Epoch1904 = new(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    public static bool TryFromExcelSerial(double serial, bool isDate1904, out DateTime result)
    {
        if (double.IsNaN(serial) || double.IsInfinity(serial)) { result = default; return false; }

        if (isDate1904)
        {
            if (serial < -657435.0 || serial >= MaxValidSerial1904 || serial >= MaxSafe1904Serial)
            {
                result = default;
                return false;
            }
            result = Epoch1904.AddDays(serial);
            return true;
        }

        if (serial < MinValidSerial || serial >= MaxValidSerial || serial >= MaxSafeOADateSerial)
        {
            result = default;
            return false;
        }

        // Excel 1900 date system inherits Lotus 1-2-3's fictional 1900-02-29 (serial 60):
        // serial 1..59 map to 1900-01-01..1900-02-28 (OA Date serial + 1),
        // serial 60 clamps to 1900-02-28 + time, and serial >= 61 matches DateTime.FromOADate verbatim.
        double adjusted = serial >= 1.0 && serial < 60.0 ? serial + 1.0 : serial;
        result = DateTime.FromOADate(adjusted);
        return true;
    }

    public static double ToExcelSerial(DateTime value, bool isDate1904 = false)
    {
        if (isDate1904) return (value - Epoch1904).TotalDays;
        double oa = value.ToOADate();
        return value.Year == 1900 && value.Month is 1 or 2 ? oa - 1.0 : oa;
    }
}
