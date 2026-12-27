using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents an immutable rectangular range slice read from a worksheet using A1 notation
/// (for example, <c>"A1:D10"</c>, <c>"'Q1 Sales'!$B$2:$E$8"</c>, <c>"A:C"</c>, or <c>"2:5"</c>).
/// </summary>
public sealed class SpreadsheetRangeReadData
{
    private readonly SpreadsheetCellData[,] _grid;

    internal SpreadsheetRangeReadData(
        string sheetName,
        A1Range requestedRange,
        A1Range resolvedRange,
        IReadOnlyList<IReadOnlyList<SpreadsheetCellData>> rows,
        SpreadsheetCellData[,] grid)
    {
        SheetName = sheetName;
        RequestedRange = requestedRange;
        ResolvedRange = resolvedRange;
        Rows = rows;
        _grid = grid;
    }

    /// <summary>Gets the worksheet tab name from which this range was read.</summary>
    public string SheetName { get; }

    /// <summary>Gets the original parsed <see cref="A1Range"/> before bounds clamping.</summary>
    public A1Range RequestedRange { get; }

    /// <summary>Gets the resolved, bounds-clamped <see cref="A1Range"/>.</summary>
    public A1Range ResolvedRange { get; }

    /// <summary>Gets the number of rows in the sliced grid.</summary>
    public int RowCount => _grid.GetLength(0);

    /// <summary>Gets the number of columns in the sliced grid.</summary>
    public int ColumnCount => _grid.GetLength(1);

    /// <summary>Gets all sliced rows in top-to-bottom, left-to-right order (empty cells materialized as <see cref="SpreadsheetCellData.Empty"/>).</summary>
    public IReadOnlyList<IReadOnlyList<SpreadsheetCellData>> Rows { get; }

    /// <summary>Gets the cell at 0-based relative offsets within the sliced range.</summary>
    public SpreadsheetCellData GetCell(int relativeRow0Based, int relativeColumn0Based)
    {
        if ((uint)relativeRow0Based >= (uint)RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(relativeRow0Based));
        }

        if ((uint)relativeColumn0Based >= (uint)ColumnCount)
        {
            throw new ArgumentOutOfRangeException(nameof(relativeColumn0Based));
        }

        return _grid[relativeRow0Based, relativeColumn0Based];
    }

    /// <summary>
    /// Looks up a cell by absolute worksheet A1 coordinate (for example <c>"B3"</c>) within this slice,
    /// returning <see langword="null"/> if outside <see cref="ResolvedRange"/>.
    /// </summary>
    public SpreadsheetCellData? GetCellByA1(string a1Address)
    {
        if (!A1CellAddress.TryParse(a1Address, out A1CellAddress cell) || !ResolvedRange.Contains(cell))
        {
            return null;
        }

        return _grid[cell.Row - ResolvedRange.Start.Row, cell.Column - ResolvedRange.Start.Column];
    }
}
