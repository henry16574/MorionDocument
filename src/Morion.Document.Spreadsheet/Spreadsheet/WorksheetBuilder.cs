using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Spreadsheet;

internal sealed record WorksheetImageModel(
    byte[] Bytes,
    OoxmlImageInfo Info,
    int FromCol1Based,
    int FromRow1Based,
    int WidthPx,
    int HeightPx,
    DocumentImageEffectOptions? Effects = null);

internal enum CompactCellValueKind : byte
{
    Empty = 0,
    Text = 1,
    Double = 2,
    Int64 = 3,
    ExactNumericText = 4,
    Boolean = 5,
    Date = 6
}

internal enum CompactCellStyleKind : byte
{
    Header = 1,
    DataRow = 2
}

internal readonly struct CompactWorksheetCell
{
    public readonly int Row;
    public readonly ushort Col;
    public readonly CompactCellValueKind ValueKind;
    public readonly CompactCellStyleKind StyleKind;
    public readonly long NumericBits;
    public readonly string? Text;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CompactWorksheetCell(
        int row,
        ushort col,
        CompactCellValueKind valueKind,
        CompactCellStyleKind styleKind,
        long numericBits,
        string? text)
    {
        Row = row;
        Col = col;
        ValueKind = valueKind;
        StyleKind = styleKind;
        NumericBits = numericBits;
        Text = text;
    }

    public int EstimateDisplayLength() => ValueKind switch
    {
        CompactCellValueKind.Text => Text?.Length ?? 0,
        CompactCellValueKind.Int64 => SpreadsheetCellBuilder.CountInt64Chars(NumericBits),
        CompactCellValueKind.ExactNumericText => Text?.Length ?? 10,
        CompactCellValueKind.Double or CompactCellValueKind.Date => 10,
        CompactCellValueKind.Boolean => 5,
        _ => 0
    };
}

/// <summary>
/// Fluent builder for an Excel worksheet (<c>xl/worksheets/sheetN.xml</c>).
/// </summary>
public sealed partial class WorksheetBuilder
{
    internal const int CompactChunkCapacity = 1024;

    private int _nextRow = 1;
    private List<CompactWorksheetCell[]>? _compactChunks;
    private int _compactCount;
    private int _compactMinRow = int.MaxValue;
    private int _compactMinCol = int.MaxValue;
    private int _compactMaxRow;
    private int _compactMaxCol;
    private string? _compactHeaderFillHex;
    private string? _compactHeaderFontHex;
    private string? _compactHeaderBorderHex;
    private string? _compactDataBorderHex;
    private Dictionary<(int Row, int Col), SpreadsheetCellBuilder>? _cells;

    internal WorksheetBuilder(string name)
    {
        Name = name;
    }

    internal string Name { get; }
    internal OoxmlTheme? AppliedTheme { get; set; }
    internal int FrozenRows { get; private set; }
    internal int FrozenCols { get; private set; }
    internal string? AutoFilterRange { get; private set; }
    internal bool AutoFitRequested { get; private set; }
    internal double AutoFitPadding { get; private set; } = 2.5;
    internal double AutoFitMinWidth { get; private set; } = 8.0;
    internal double AutoFitMaxWidth { get; private set; } = 50.0;
    internal SpreadsheetPageSetup PageSetupConfig { get; } = new();
    internal string? TabColorHex { get; set; }
    internal DocumentBackgroundOptions? BackgroundImageOptions { get; set; }
    internal DocumentWatermarkOptions? WatermarkOptions { get; set; }

    internal Dictionary<int, double> ColumnWidthsMap { get; } = new();
    internal Dictionary<int, string> ColumnFormatsMap { get; } = new();
    internal Dictionary<int, double> RowHeightsMap { get; } = new();
    internal Dictionary<(int Row, int Col), SpreadsheetCellBuilder> Cells => EnsureCellsDictionary();
    internal bool CanUseCompactCells => _cells is null;
    internal List<CompactWorksheetCell[]>? CompactChunks => _compactChunks;
    internal int CompactCellCount => _compactCount;
    internal (int MinRow, int MinCol, int MaxRow, int MaxCol) CompactBounds =>
        (_compactMinRow, _compactMinCol, _compactMaxRow, _compactMaxCol);
    internal string CompactHeaderFillHex => _compactHeaderFillHex ?? DocumentFluentPalette.BrandPrimary;
    internal string CompactHeaderFontHex => _compactHeaderFontHex ?? DocumentFluentPalette.TextOnBrand;
    internal string CompactHeaderBorderHex => _compactHeaderBorderHex ?? DocumentFluentPalette.BrandPrimaryDark;
    internal string CompactDataBorderHex => _compactDataBorderHex ?? DocumentFluentPalette.StrokeSubtle;

    internal List<string> MergedRanges { get; } = new();
    internal List<WorksheetImageModel> Images { get; } = new();
    internal List<WorksheetChartModel> Charts { get; } = new();
    internal List<PivotTableBuilder> PivotTables { get; } = new();
    internal List<ConditionalFormattingRuleGroup> ConditionalFormattings { get; } = new();
    internal List<DataValidationModel> DataValidations { get; } = new();
    internal List<WorksheetHyperlinkModel> Hyperlinks { get; } = new();
    internal HashSet<(int Row, int Col)> AutoHyperlinkStyledCells { get; } = new();
    internal List<ExcelTableModel> ExcelTables { get; } = new();

    /// <summary>Performs the freeze top row operation.</summary>
    public WorksheetBuilder FreezeTopRow() => FreezePanes(1, 0);

    /// <summary>Performs the freeze panes operation.</summary>
    public WorksheetBuilder FreezePanes(int frozenRows, int frozenCols)
    {
        FrozenRows = Math.Max(0, frozenRows);
        FrozenCols = Math.Max(0, frozenCols);
        return this;
    }

    /// <summary>Performs the auto filter operation.</summary>
    public WorksheetBuilder AutoFilter(string range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        AutoFilterRange = A1Range.TryParse(range, out A1Range parsed) &&
                          parsed.Kind is A1RangeKind.Cell or A1RangeKind.Cells
            ? parsed.ToA1String(includeAbsoluteMarkers: false, includeSheet: false)
            : range.Trim().ToUpperInvariant();
        return this;
    }

    /// <summary>Performs the column width operation.</summary>
    public WorksheetBuilder ColumnWidth(int col1Based, double width)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        ColumnWidthsMap[col1Based] = Math.Max(1.0, width);
        return this;
    }

    /// <summary>Performs the column width operation.</summary>
    public WorksheetBuilder ColumnWidth(string colLetter, double width) =>
        ColumnWidth(SpreadsheetReferenceHelper.ColumnNameToIndex(colLetter), width);

    /// <summary>Performs the column widths operation.</summary>
    public WorksheetBuilder ColumnWidths(params double[] widths)
    {
        for (int i = 0; i < widths.Length; i++)
        {
            ColumnWidth(i + 1, widths[i]);
        }
        return this;
    }

    /// <summary>Performs the auto fit columns operation.</summary>
    public WorksheetBuilder AutoFitColumns(double padding = 2.5, double minWidth = 8.0, double maxWidth = 50.0)
    {
        AutoFitRequested = true;
        AutoFitPadding = padding;
        AutoFitMinWidth = minWidth;
        AutoFitMaxWidth = maxWidth;
        return this;
    }

    /// <summary>Performs the row height operation.</summary>
    public WorksheetBuilder RowHeight(int row1Based, double heightPt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        RowHeightsMap[row1Based] = Math.Max(4.0, heightPt);
        return this;
    }

    /// <summary>Performs the column format operation.</summary>
    public WorksheetBuilder ColumnFormat(int col1Based, string numberFormat)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        ColumnFormatsMap[col1Based] = numberFormat;
        return this;
    }

    /// <summary>Performs the column format operation.</summary>
    public WorksheetBuilder ColumnFormat(string colLetter, string numberFormat) =>
        ColumnFormat(SpreadsheetReferenceHelper.ColumnNameToIndex(colLetter), numberFormat);

    /// <summary>Performs the add header row operation.</summary>
    public WorksheetBuilder AddHeaderRow(params string[] headers) =>
        AddHeaderRow(headers.AsSpan());

    /// <summary>Performs the add header row operation from a span without array allocation.</summary>
    public WorksheetBuilder AddHeaderRow(params ReadOnlySpan<string> headers)
    {
        int row = _nextRow++;
        RowHeightsMap.TryAdd(row, 24.0);
        string fillHex = SpreadsheetCellBuilder.NormalizeHexFast(AppliedTheme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary);
        string fontHex = SpreadsheetCellBuilder.NormalizeHexFast(AppliedTheme?.Colors.TextOnPrimary ?? DocumentFluentPalette.TextOnBrand);
        string borderHex = SpreadsheetCellBuilder.NormalizeHexFast(AppliedTheme?.Colors.PrimaryDark ?? DocumentFluentPalette.BrandPrimaryDark);

        if (_cells is null && headers.Length <= ushort.MaxValue && CanKeepCompactHeaderColors(fillHex, fontHex, borderHex))
        {
            _compactHeaderFillHex = fillHex;
            _compactHeaderFontHex = fontHex;
            _compactHeaderBorderHex = borderHex;
            for (int c = 0; c < headers.Length; c++)
            {
                AppendCompactCell(new CompactWorksheetCell(
                    row,
                    (ushort)(c + 1),
                    CompactCellValueKind.Text,
                    CompactCellStyleKind.Header,
                    0,
                    headers[c] ?? string.Empty));
            }
            return this;
        }

        for (int c = 0; c < headers.Length; c++)
        {
            SpreadsheetCellBuilder cell = GetOrCreateCell(row, c + 1);
            cell.Text(headers[c])
                .Bold()
                .Fill(fillHex)
                .FontColor(fontHex)
                .VAlign(VerticalAlignment.Middle);
            cell.SetBorderPreNormalized(SpreadsheetBorderStyle.Thin, borderHex);
        }

        return this;
    }

    /// <summary>Performs the add row operation.</summary>
    public WorksheetBuilder AddRow(params object?[] values)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && values.Length <= ushort.MaxValue && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            for (int c = 0; c < values.Length; c++)
            {
                AppendCompactObjectCell(row, (ushort)(c + 1), values[c]);
            }
            return this;
        }

        for (int c = 0; c < values.Length; c++)
        {
            SpreadsheetCellBuilder cell = GetOrCreateCell(row, c + 1);
            cell.SetObjectValue(values[c]);
            cell.SetBorderPreNormalized(SpreadsheetBorderStyle.Thin, borderHex);
        }

        return this;
    }

    /// <summary>Adds a strongly typed 2-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2>(T1 v1, T2 v2)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 3-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3>(T1 v1, T2 v2, T3 v3)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 4-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3, T4>(T1 v1, T2 v2, T3 v3, T4 v4)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            AppendCompactTypedCell(row, 4, v4);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        WriteTypedRichCell(row, 4, v4, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 5-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3, T4, T5>(T1 v1, T2 v2, T3 v3, T4 v4, T5 v5)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            AppendCompactTypedCell(row, 4, v4);
            AppendCompactTypedCell(row, 5, v5);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        WriteTypedRichCell(row, 4, v4, borderHex);
        WriteTypedRichCell(row, 5, v5, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 6-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3, T4, T5, T6>(T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            AppendCompactTypedCell(row, 4, v4);
            AppendCompactTypedCell(row, 5, v5);
            AppendCompactTypedCell(row, 6, v6);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        WriteTypedRichCell(row, 4, v4, borderHex);
        WriteTypedRichCell(row, 5, v5, borderHex);
        WriteTypedRichCell(row, 6, v6, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 7-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3, T4, T5, T6, T7>(T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            AppendCompactTypedCell(row, 4, v4);
            AppendCompactTypedCell(row, 5, v5);
            AppendCompactTypedCell(row, 6, v6);
            AppendCompactTypedCell(row, 7, v7);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        WriteTypedRichCell(row, 4, v4, borderHex);
        WriteTypedRichCell(row, 5, v5, borderHex);
        WriteTypedRichCell(row, 6, v6, borderHex);
        WriteTypedRichCell(row, 7, v7, borderHex);
        return this;
    }

    /// <summary>Adds a strongly typed 8-column row without value-type boxing or array allocation.</summary>
    public WorksheetBuilder AddRow<T1, T2, T3, T4, T5, T6, T7, T8>(T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8)
    {
        int row = _nextRow++;
        string borderHex = PrepareDataRowBorderHex();
        if (_cells is null && CanKeepCompactDataBorder(borderHex))
        {
            _compactDataBorderHex = borderHex;
            AppendCompactTypedCell(row, 1, v1);
            AppendCompactTypedCell(row, 2, v2);
            AppendCompactTypedCell(row, 3, v3);
            AppendCompactTypedCell(row, 4, v4);
            AppendCompactTypedCell(row, 5, v5);
            AppendCompactTypedCell(row, 6, v6);
            AppendCompactTypedCell(row, 7, v7);
            AppendCompactTypedCell(row, 8, v8);
            return this;
        }

        WriteTypedRichCell(row, 1, v1, borderHex);
        WriteTypedRichCell(row, 2, v2, borderHex);
        WriteTypedRichCell(row, 3, v3, borderHex);
        WriteTypedRichCell(row, 4, v4, borderHex);
        WriteTypedRichCell(row, 5, v5, borderHex);
        WriteTypedRichCell(row, 6, v6, borderHex);
        WriteTypedRichCell(row, 7, v7, borderHex);
        WriteTypedRichCell(row, 8, v8, borderHex);
        return this;
    }

    /// <summary>Performs the add table operation.</summary>
    public WorksheetBuilder AddTable(
        IEnumerable<string> headers,
        IEnumerable<IEnumerable<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        var headerList = new List<string>(headers);
        if (headerList.Count > 0)
        {
            AddHeaderRow(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(headerList));
        }

        foreach (IEnumerable<object?> r in rows)
        {
            if (r is object?[] arr)
            {
                AddRow(arr);
            }
            else
            {
                var rowValues = new List<object?>(r);
                AddRow(rowValues.ToArray());
            }
        }

        return this;
    }

    /// <summary>Performs the cell operation.</summary>
    public WorksheetBuilder Cell(string a1Ref, Action<SpreadsheetCellBuilder> configure)
    {
        (int row, int col) = SpreadsheetReferenceHelper.ParseCellRef(a1Ref);
        return Cell(row, col, configure);
    }

    /// <summary>Performs the cell operation.</summary>
    public WorksheetBuilder Cell(int row1Based, int col1Based, Action<SpreadsheetCellBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);

        SpreadsheetCellBuilder cell = GetOrCreateCell(row1Based, col1Based);
        configure(cell);
        if (row1Based >= _nextRow)
        {
            _nextRow = row1Based + 1;
        }

        return this;
    }

    /// <summary>Performs the merge cells operation.</summary>
    public WorksheetBuilder MergeCells(string range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        string normalized = A1Range.TryParse(range, out A1Range parsed) &&
                            parsed.Kind is A1RangeKind.Cell or A1RangeKind.Cells
            ? parsed.ToA1String(includeAbsoluteMarkers: false, includeSheet: false)
            : range.Trim().ToUpperInvariant();
        if (!MergedRanges.Contains(normalized))
        {
            MergedRanges.Add(normalized);
        }
        return this;
    }

    /// <summary>Performs the merge cells operation.</summary>
    public WorksheetBuilder MergeCells(int startRow1Based, int startCol1Based, int endRow1Based, int endCol1Based)
    {
        int r1 = Math.Min(startRow1Based, endRow1Based);
        int r2 = Math.Max(startRow1Based, endRow1Based);
        int c1 = Math.Min(startCol1Based, endCol1Based);
        int c2 = Math.Max(startCol1Based, endCol1Based);
        string range = $"{SpreadsheetReferenceHelper.ToCellRef(r1, c1)}:{SpreadsheetReferenceHelper.ToCellRef(r2, c2)}";
        if (!MergedRanges.Contains(range))
        {
            MergedRanges.Add(range);
        }
        return this;
    }

    /// <summary>Adds an image loaded from disk anchored at the specified 1-based cell.</summary>
    public WorksheetBuilder AddImage(string path, int fromCol1Based, int fromRow1Based, int widthPx = 0, int heightPx = 0) =>
        AddImage(path, fromCol1Based, fromRow1Based, widthPx, heightPx, effects: null);

    /// <summary>Adds an image loaded from disk anchored at the specified 1-based cell with optional blending effects.</summary>
    public WorksheetBuilder AddImage(
        string path,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx,
        int heightPx,
        DocumentImageEffectOptions? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return AddImage(File.ReadAllBytes(path), fromCol1Based, fromRow1Based, widthPx, heightPx, effects);
    }

    /// <summary>Adds an image from raw bytes anchored at the specified 1-based cell.</summary>
    public WorksheetBuilder AddImage(byte[] bytes, int fromCol1Based, int fromRow1Based, int widthPx = 0, int heightPx = 0) =>
        AddImage(bytes, fromCol1Based, fromRow1Based, widthPx, heightPx, effects: null);

    /// <summary>Adds an image from raw bytes anchored at the specified 1-based cell with optional blending effects.</summary>
    public WorksheetBuilder AddImage(
        byte[] bytes,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx,
        int heightPx,
        DocumentImageEffectOptions? effects)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromRow1Based, 1);

        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        Images.Add(new WorksheetImageModel(bytes, info, fromCol1Based, fromRow1Based, widthPx, heightPx, effects));
        return this;
    }

    /// <summary>Performs the page setup operation.</summary>
    public WorksheetBuilder PageSetup(Action<SpreadsheetPageSetup> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(PageSetupConfig);
        return this;
    }

    internal SpreadsheetCellBuilder GetOrCreateCell(int row, int col)
    {
        Dictionary<(int Row, int Col), SpreadsheetCellBuilder> map = EnsureCellsDictionary();
        if (!map.TryGetValue((row, col), out SpreadsheetCellBuilder? cell))
        {
            cell = new SpreadsheetCellBuilder();
            map[(row, col)] = cell;
        }
        return cell;
    }

    private string PrepareDataRowBorderHex() =>
        SpreadsheetCellBuilder.NormalizeHexFast(AppliedTheme?.Colors.StrokeSubtle ?? DocumentFluentPalette.StrokeSubtle);

    private bool CanKeepCompactHeaderColors(string fillHex, string fontHex, string borderHex) =>
        (_compactHeaderFillHex is null || string.Equals(_compactHeaderFillHex, fillHex, StringComparison.Ordinal)) &&
        (_compactHeaderFontHex is null || string.Equals(_compactHeaderFontHex, fontHex, StringComparison.Ordinal)) &&
        (_compactHeaderBorderHex is null || string.Equals(_compactHeaderBorderHex, borderHex, StringComparison.Ordinal));

    private bool CanKeepCompactDataBorder(string borderHex) =>
        _compactDataBorderHex is null || string.Equals(_compactDataBorderHex, borderHex, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendCompactCell(in CompactWorksheetCell cell)
    {
        List<CompactWorksheetCell[]> chunks = _compactChunks ??= new List<CompactWorksheetCell[]>(4);
        int chunkIdx = _compactCount >> 10;
        int offset = _compactCount & (CompactChunkCapacity - 1);
        if (chunkIdx >= chunks.Count)
        {
            chunks.Add(new CompactWorksheetCell[CompactChunkCapacity]);
        }

        chunks[chunkIdx][offset] = cell;
        _compactCount++;

        if (cell.Row < _compactMinRow) _compactMinRow = cell.Row;
        if (cell.Col < _compactMinCol) _compactMinCol = cell.Col;
        if (cell.Row > _compactMaxRow) _compactMaxRow = cell.Row;
        if (cell.Col > _compactMaxCol) _compactMaxCol = cell.Col;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendCompactTypedCell<T>(int row, ushort col, T value)
    {
        if (typeof(T) == typeof(int))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (int)(object)value!, null));
        }
        else if (typeof(T) == typeof(long))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (long)(object)value!, null));
        }
        else if (typeof(T) == typeof(double))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Double, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits((double)(object)value!), null));
        }
        else if (typeof(T) == typeof(float))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Double, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits((float)(object)value!), null));
        }
        else if (typeof(T) == typeof(string))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Text, CompactCellStyleKind.DataRow, 0, (string?)(object?)value ?? string.Empty));
        }
        else if (typeof(T) == typeof(bool))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Boolean, CompactCellStyleKind.DataRow, (bool)(object)value! ? 1L : 0L, null));
        }
        else if (typeof(T) == typeof(DateTime))
        {
            double serial = ExcelDateHelper.ToExcelSerial((DateTime)(object)value!);
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Date, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(serial), null));
        }
        else if (typeof(T) == typeof(DateTimeOffset))
        {
            double serial = ExcelDateHelper.ToExcelSerial(((DateTimeOffset)(object)value!).UtcDateTime);
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Date, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(serial), null));
        }
        else if (typeof(T) == typeof(byte))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (byte)(object)value!, null));
        }
        else if (typeof(T) == typeof(sbyte))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (sbyte)(object)value!, null));
        }
        else if (typeof(T) == typeof(short))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (short)(object)value!, null));
        }
        else if (typeof(T) == typeof(ushort))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (ushort)(object)value!, null));
        }
        else if (typeof(T) == typeof(uint))
        {
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, (uint)(object)value!, null));
        }
        else if (typeof(T) == typeof(ulong))
        {
            ulong ul = (ulong)(object)value!;
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.ExactNumericText, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(ul), ul.ToString(CultureInfo.InvariantCulture)));
        }
        else if (typeof(T) == typeof(decimal))
        {
            decimal dec = (decimal)(object)value!;
            AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.ExactNumericText, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits((double)dec), dec.ToString(CultureInfo.InvariantCulture)));
        }
        else
        {
            AppendCompactObjectCell(row, col, value);
        }
    }

    private void AppendCompactObjectCell(int row, ushort col, object? value)
    {
        switch (value)
        {
            case null:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Text, CompactCellStyleKind.DataRow, 0, string.Empty));
                break;
            case string s:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Text, CompactCellStyleKind.DataRow, 0, s));
                break;
            case int i32:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, i32, null));
                break;
            case long i64:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, i64, null));
                break;
            case double d:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Double, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(d), null));
                break;
            case float f:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Double, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(f), null));
                break;
            case bool b:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Boolean, CompactCellStyleKind.DataRow, b ? 1L : 0L, null));
                break;
            case byte u8:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, u8, null));
                break;
            case sbyte s8:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, s8, null));
                break;
            case short i16:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, i16, null));
                break;
            case ushort u16:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, u16, null));
                break;
            case uint u32:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Int64, CompactCellStyleKind.DataRow, u32, null));
                break;
            case ulong ul:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.ExactNumericText, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(ul), ul.ToString(CultureInfo.InvariantCulture)));
                break;
            case decimal dec:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.ExactNumericText, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits((double)dec), dec.ToString(CultureInfo.InvariantCulture)));
                break;
            case DateTime dt:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Date, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(ExcelDateHelper.ToExcelSerial(dt)), null));
                break;
            case DateTimeOffset dto:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Date, CompactCellStyleKind.DataRow, BitConverter.DoubleToInt64Bits(ExcelDateHelper.ToExcelSerial(dto.UtcDateTime)), null));
                break;
            default:
                AppendCompactCell(new CompactWorksheetCell(row, col, CompactCellValueKind.Text, CompactCellStyleKind.DataRow, 0, value.ToString() ?? string.Empty));
                break;
        }
    }

    private void WriteTypedRichCell<T>(int row, int col, T value, string borderHex)
    {
        SpreadsheetCellBuilder cell = GetOrCreateCell(row, col);
        if (typeof(T) == typeof(int)) cell.Integer((int)(object)value!);
        else if (typeof(T) == typeof(long)) cell.Integer((long)(object)value!);
        else if (typeof(T) == typeof(double)) cell.Number((double)(object)value!);
        else if (typeof(T) == typeof(float)) cell.Number((float)(object)value!);
        else if (typeof(T) == typeof(string)) cell.Text((string?)(object?)value);
        else if (typeof(T) == typeof(bool)) cell.Boolean((bool)(object)value!);
        else if (typeof(T) == typeof(DateTime)) cell.Date((DateTime)(object)value!);
        else if (typeof(T) == typeof(DateTimeOffset)) cell.Date(((DateTimeOffset)(object)value!).UtcDateTime);
        else cell.SetObjectValue(value);
        cell.SetBorderPreNormalized(SpreadsheetBorderStyle.Thin, borderHex);
    }

    private Dictionary<(int Row, int Col), SpreadsheetCellBuilder> EnsureCellsDictionary()
    {
        if (_cells is not null)
        {
            return _cells;
        }

        var map = new Dictionary<(int Row, int Col), SpreadsheetCellBuilder>(Math.Max(16, _compactCount));
        if (_compactChunks is not null && _compactCount > 0)
        {
            string hdrFill = CompactHeaderFillHex;
            string hdrFont = CompactHeaderFontHex;
            string hdrBorder = CompactHeaderBorderHex;
            string dataBorder = CompactDataBorderHex;

            for (int i = 0; i < _compactCount; i++)
            {
                CompactWorksheetCell c = _compactChunks[i >> 10][i & (CompactChunkCapacity - 1)];
                var cell = new SpreadsheetCellBuilder();
                switch (c.ValueKind)
                {
                    case CompactCellValueKind.Text:
                        cell.Text(c.Text);
                        break;
                    case CompactCellValueKind.Int64:
                        cell.Integer(c.NumericBits);
                        break;
                    case CompactCellValueKind.Double:
                        cell.Number(BitConverter.Int64BitsToDouble(c.NumericBits));
                        break;
                    case CompactCellValueKind.ExactNumericText:
                        cell.SetExactNumberWithText(BitConverter.Int64BitsToDouble(c.NumericBits), c.Text!);
                        break;
                    case CompactCellValueKind.Boolean:
                        cell.Boolean(c.NumericBits != 0);
                        break;
                    case CompactCellValueKind.Date:
                        double dateSerial = BitConverter.Int64BitsToDouble(c.NumericBits);
                        if (ExcelDateHelper.TryFromExcelSerial(dateSerial, isDate1904: false, out DateTime parsedDt)) cell.Date(parsedDt);
                        else { cell.Number(dateSerial); cell.NumberFormat("yyyy-mm-dd"); }
                        break;
                }

                if (c.StyleKind == CompactCellStyleKind.Header)
                {
                    cell.Bold().Fill(hdrFill).FontColor(hdrFont).VAlign(VerticalAlignment.Middle);
                    cell.SetBorderPreNormalized(SpreadsheetBorderStyle.Thin, hdrBorder);
                }
                else
                {
                    cell.SetBorderPreNormalized(SpreadsheetBorderStyle.Thin, dataBorder);
                }

                map[(c.Row, c.Col)] = cell;
            }
        }

        _compactChunks = null;
        _compactCount = 0;
        _cells = map;
        return map;
    }
}

/// <summary>
/// Fluent builder for SpreadsheetML (<c>.xlsx</c>) workbooks.
/// </summary>
public sealed partial class WorkbookBuilder
{
    private const string SpreadsheetTemplateMainContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml";

    private readonly HashSet<string> _usedSheetNames = new(StringComparer.OrdinalIgnoreCase);

    internal DocumentMetadata Metadata { get; } = new();
    internal OoxmlTheme? Theme { get; private set; }
    internal string DefaultFontName { get; private set; } = "Microsoft JhengHei";
    internal double DefaultFontSizePt { get; private set; } = 11.0;
    internal List<WorksheetBuilder> Sheets { get; } = new();
    internal List<NamedRangeModel> NamedRanges { get; } = new();

    /// <summary>Performs the with theme operation.</summary>
    public WorkbookBuilder WithTheme(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        Theme = theme;
        DefaultFontName = theme.Typography.EastAsiaFont;
        DefaultFontSizePt = theme.Typography.ExcelFontSizePt > 0 ? theme.Typography.ExcelFontSizePt : 11.0;
        foreach (WorksheetBuilder ws in Sheets)
        {
            ws.AppliedTheme ??= theme;
        }
        return this;
    }

    /// <summary>Performs the with theme operation.</summary>
    public WorkbookBuilder WithTheme(string presetNameOrFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetNameOrFilePath);
        OoxmlTheme theme = OoxmlThemePresets.TryGetByName(presetNameOrFilePath, out OoxmlTheme? preset)
            ? preset
            : File.Exists(presetNameOrFilePath)
                ? OoxmlTheme.Load(presetNameOrFilePath)
                : OoxmlTheme.FromPreset(presetNameOrFilePath);
        return WithTheme(theme);
    }

    /// <summary>Performs the with metadata operation.</summary>
    public WorkbookBuilder WithMetadata(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Metadata);
        return this;
    }

    /// <summary>Performs the with default font operation.</summary>
    public WorkbookBuilder WithDefaultFont(string fontName, double fontSizePt = 11.0)
    {
        DefaultFontName = string.IsNullOrWhiteSpace(fontName) ? "Microsoft JhengHei" : fontName;
        DefaultFontSizePt = fontSizePt > 0 ? fontSizePt : 11.0;
        return this;
    }

    /// <summary>Performs the add sheet operation.</summary>
    public WorkbookBuilder AddSheet(string name, Action<WorksheetBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(name, _usedSheetNames, Sheets.Count + 1);
        var ws = new WorksheetBuilder(safeName) { AppliedTheme = Theme };
        configure(ws);
        Sheets.Add(ws);
        return this;
    }

    /// <summary>Performs the add named range operation.</summary>
    public WorkbookBuilder AddNamedRange(string name, string formula, string? localSheetName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(formula);
        string cleanFormula = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula);
        if (string.IsNullOrEmpty(cleanFormula))
        {
            throw new ArgumentException("Named range formula cannot be empty.", nameof(formula));
        }

        NamedRanges.Add(new NamedRangeModel(
            OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim()),
            cleanFormula,
            string.IsNullOrWhiteSpace(localSheetName) ? null : localSheetName.Trim()));
        return this;
    }

    /// <summary>Performs the to bytes operation.</summary>
    public byte[] ToBytes()
    {
        EnsureAtLeastOneSheet();
        return SpreadsheetXmlWriter.BuildPackage(this);
    }

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes()
    {
        EnsureAtLeastOneSheet();
        return SpreadsheetXmlWriter.BuildPackage(this, SpreadsheetTemplateMainContentType);
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream fs = File.Create(path);
        SaveAsTemplate(fs);
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        if (string.Equals(Path.GetExtension(path), ".xltx", StringComparison.OrdinalIgnoreCase))
        {
            SaveAsTemplate(path);
            return;
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream fs = File.Create(path);
        Save(fs);
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    private void EnsureAtLeastOneSheet()
    {
        if (Sheets.Count == 0 && ChartSheets.Count == 0)
        {
            AddSheet("Sheet1", _ => { });
        }
    }
}
