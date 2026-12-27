using System;
using System.Collections.Generic;
using Morion.Document.Media;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetBuilder
{
    /// <summary>Enables AutoFilter on the specified typed <see cref="A1Range"/>.</summary>
    public WorksheetBuilder AutoFilter(A1Range range) =>
        AutoFilter(range.ToA1String(includeAbsoluteMarkers: false, includeSheet: false));

    /// <summary>Merges the specified typed <see cref="A1Range"/>.</summary>
    public WorksheetBuilder MergeCells(A1Range range) =>
        MergeCells(range.ToA1String(includeAbsoluteMarkers: false, includeSheet: false));

    /// <summary>Writes a 2D sequence of cell values anchored at <paramref name="a1Range"/> (supporting single top-left start cell or full rectangular range).</summary>
    public WorksheetBuilder SetRange(string a1Range, IEnumerable<IEnumerable<object?>> rows) =>
        SetRange(A1Range.Parse(a1Range), rows);

    /// <summary>Writes a 2D sequence of cell values starting at <see cref="A1Range.Start"/>, clipped to <paramref name="range"/> bounds when multi-cell.</summary>
    public WorksheetBuilder SetRange(A1Range range, IEnumerable<IEnumerable<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (range.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
        {
            throw new ArgumentException("SetRange requires a bounded cell or rectangular A1 range, not a full-column or full-row reference.", nameof(range));
        }

        bool bounded = !range.IsSingleCell;
        int rowOffset = 0;
        foreach (IEnumerable<object?> rowValues in rows)
        {
            int targetRow = range.Start.Row + rowOffset;
            if (bounded && targetRow > range.End.Row)
            {
                break;
            }

            if (targetRow > A1CellAddress.MaxRow)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), "Target row exceeds Excel maximum row 1048576.");
            }

            if (rowValues is not null)
            {
                int colOffset = 0;
                foreach (object? val in rowValues)
                {
                    int targetCol = range.Start.Column + colOffset;
                    if (bounded && targetCol > range.End.Column)
                    {
                        break;
                    }

                    if (targetCol > A1CellAddress.MaxColumn)
                    {
                        throw new ArgumentOutOfRangeException(nameof(rows), "Target column exceeds Excel maximum column XFD.");
                    }

                    SpreadsheetCellBuilder cell = GetOrCreateCell(targetRow, targetCol);
                    if (val is string s && s.TrimStart().StartsWith('='))
                    {
                        cell.Formula(s);
                    }
                    else
                    {
                        cell.SetObjectValue(val);
                    }

                    if (targetRow >= _nextRow)
                    {
                        _nextRow = targetRow + 1;
                    }

                    colOffset++;
                }
            }

            rowOffset++;
        }

        return this;
    }

    /// <summary>Adds an image loaded from disk anchored at an A1 cell address (such as <c>"E2"</c>).</summary>
    public WorksheetBuilder AddImage(
        string path,
        string anchorCellA1,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        A1CellAddress anchor = A1CellAddress.Parse(anchorCellA1);
        return AddImage(path, anchor.Column, anchor.Row, widthPx, heightPx, effects);
    }

    /// <summary>Adds an image from raw bytes anchored at an A1 cell address (such as <c>"E2"</c>).</summary>
    public WorksheetBuilder AddImage(
        byte[] bytes,
        string anchorCellA1,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        A1CellAddress anchor = A1CellAddress.Parse(anchorCellA1);
        return AddImage(bytes, anchor.Column, anchor.Row, widthPx, heightPx, effects);
    }
}
