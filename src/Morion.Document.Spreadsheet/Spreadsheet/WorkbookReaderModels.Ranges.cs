using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetReadData
{
    /// <summary>Gets the maximum populated 1-based row index in this worksheet, or <c>0</c> if empty.</summary>
    public int MaxRow1Based => Rows.Count == 0 ? 0 : Rows[^1].RowNumber;

    /// <summary>Gets the maximum populated 1-based column index across all rows in this worksheet, or <c>0</c> if empty.</summary>
    public int MaxColumn1Based
    {
        get
        {
            int max = 0;
            for (int i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].MaxColumn1Based > max)
                {
                    max = Rows[i].MaxColumn1Based;
                }
            }

            return max;
        }
    }

    /// <summary>
    /// Reads a rectangular A1 notation slice (single cell, <c>A1:D10</c>, <c>A:C</c>, or <c>2:10</c>) from this worksheet.
    /// Full-column and full-row spans are automatically clamped to populated sheet bounds.
    /// </summary>
    public SpreadsheetRangeReadData ReadRange(string a1Range)
    {
        A1Range parsed = A1Range.Parse(a1Range);
        return ReadRange(parsed);
    }

    /// <summary>
    /// Reads a rectangular <see cref="A1Range"/> slice from this worksheet.
    /// Full-column and full-row spans are automatically clamped to populated sheet bounds.
    /// </summary>
    public SpreadsheetRangeReadData ReadRange(A1Range range)
    {
        int maxRowBound = Math.Max(1, MaxRow1Based);
        int maxColBound = Math.Max(1, MaxColumn1Based);

        A1Range clamped = range.Kind switch
        {
            A1RangeKind.FullColumn => new A1Range(
                new A1CellAddress(1, Math.Clamp(range.Start.Column, 1, A1CellAddress.MaxColumn)),
                new A1CellAddress(maxRowBound, Math.Clamp(range.End.Column, 1, A1CellAddress.MaxColumn)),
                Name),
            A1RangeKind.FullRow => new A1Range(
                new A1CellAddress(Math.Clamp(range.Start.Row, 1, A1CellAddress.MaxRow), 1),
                new A1CellAddress(Math.Clamp(range.End.Row, 1, A1CellAddress.MaxRow), maxColBound),
                Name),
            _ => new A1Range(range.Start, range.End, Name)
        };

        int rowCount = clamped.RowCount;
        int colCount = clamped.ColumnCount;
        if ((long)rowCount * colCount > 250_000)
        {
            throw new InvalidOperationException(
                $"Requested range '{range.ToA1String()}' resolves to {rowCount}x{colCount} cells, exceeding the 250,000-cell DOM slice limit.");
        }

        var grid = new SpreadsheetCellData[rowCount, colCount];
        var rows = new IReadOnlyList<SpreadsheetCellData>[rowCount];

        for (int r = 0; r < rowCount; r++)
        {
            int actualRow = clamped.Start.Row + r;
            var rowCells = new SpreadsheetCellData[colCount];
            for (int c = 0; c < colCount; c++)
            {
                int actualCol = clamped.Start.Column + c;
                SpreadsheetCellData cell = GetCell(actualRow, actualCol) ?? SpreadsheetCellData.Empty(actualRow, actualCol);
                grid[r, c] = cell;
                rowCells[c] = cell;
            }

            rows[r] = rowCells;
        }

        return new SpreadsheetRangeReadData(Name, range.WithSheet(Name), clamped, rows, grid);
    }

    /// <summary>Reads one or more comma- or space-separated A1 ranges from this worksheet.</summary>
    public IReadOnlyList<SpreadsheetRangeReadData> ReadRanges(string a1MultiRange)
    {
        A1MultiRange multi = A1MultiRange.Parse(a1MultiRange);
        var slices = new SpreadsheetRangeReadData[multi.Ranges.Count];
        for (int i = 0; i < multi.Ranges.Count; i++)
        {
            slices[i] = ReadRange(multi.Ranges[i]);
        }

        return slices;
    }
}

public sealed partial class WorkbookReadData
{
    /// <summary>
    /// Reads an A1 cell or range slice (supporting sheet prefixes such as <c>'Q1 Sales'!B2:E10</c>) from this workbook.
    /// When <paramref name="a1Range"/> omits a sheet prefix, <paramref name="defaultSheetName"/> (or the first sheet) is targeted.
    /// </summary>
    public SpreadsheetRangeReadData ReadRange(string a1Range, string? defaultSheetName = null) =>
        ReadRange(A1Range.Parse(a1Range), defaultSheetName);

    /// <summary>Reads an <see cref="A1Range"/> slice from the resolved target worksheet.</summary>
    public SpreadsheetRangeReadData ReadRange(A1Range range, string? defaultSheetName = null)
    {
        string targetSheet = !string.IsNullOrWhiteSpace(range.SheetName)
            ? range.SheetName!
            : !string.IsNullOrWhiteSpace(defaultSheetName)
                ? defaultSheetName!
                : Sheets.Count > 0
                    ? Sheets[0].Name
                    : throw new InvalidOperationException("Workbook contains no worksheets.");

        return GetSheet(targetSheet).ReadRange(range);
    }

    /// <summary>Reads all areas in a multi-range union expression across their respective or default worksheets.</summary>
    public IReadOnlyList<SpreadsheetRangeReadData> ReadRanges(string a1MultiRange, string? defaultSheetName = null)
    {
        A1MultiRange multi = A1MultiRange.Parse(a1MultiRange);
        var slices = new SpreadsheetRangeReadData[multi.Ranges.Count];
        for (int i = 0; i < multi.Ranges.Count; i++)
        {
            slices[i] = ReadRange(multi.Ranges[i], defaultSheetName);
        }

        return slices;
    }
}
