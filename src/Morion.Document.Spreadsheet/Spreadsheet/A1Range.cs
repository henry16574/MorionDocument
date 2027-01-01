using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Categorizes the structural shape of an <see cref="A1Range"/>.
/// </summary>
public enum A1RangeKind
{
    /// <summary>Single cell address such as <c>A1</c> or <c>$B$2</c>.</summary>
    Cell = 0,

    /// <summary>Bounded rectangular range such as <c>A1:D10</c>.</summary>
    Cells = 1,

    /// <summary>Full worksheet column span such as <c>A:C</c> or <c>$B:$B</c>.</summary>
    FullColumn = 2,

    /// <summary>Full worksheet row span such as <c>2:10</c> or <c>$1:$5</c>.</summary>
    FullRow = 3
}

/// <summary>
/// Represents a normalized immutable A1 notation cell or range reference, with optional sheet or 3D sheet-span prefix
/// (for example, <c>A1</c>, <c>$A$1:$D$10</c>, <c>'Q1 Sales'!B2:E20</c>, <c>Sheet1:Sheet3!A1:B5</c>, <c>A:C</c>, <c>2:10</c>).
/// </summary>
public readonly record struct A1Range : ISpanFormattable, ISpanParsable<A1Range>
{
    /// <summary>Initializes a rectangular cell or range reference.</summary>
    public A1Range(A1CellAddress start, A1CellAddress end, string? sheetName = null, string? endSheetName = null)
        : this(
            start.Row == end.Row &&
            start.Column == end.Column &&
            start.IsAbsoluteRow == end.IsAbsoluteRow &&
            start.IsAbsoluteColumn == end.IsAbsoluteColumn
                ? A1RangeKind.Cell
                : A1RangeKind.Cells,
            start,
            end,
            sheetName,
            endSheetName)
    {
    }

    internal A1Range(A1RangeKind kind, A1CellAddress first, A1CellAddress second, string? sheetName, string? endSheetName)
    {
        if (!string.IsNullOrEmpty(endSheetName) && string.IsNullOrEmpty(sheetName))
        {
            throw new ArgumentException("EndSheetName cannot be set when SheetName is null.", nameof(endSheetName));
        }

        int r1 = Math.Min(first.Row, second.Row);
        int r2 = Math.Max(first.Row, second.Row);
        int c1 = Math.Min(first.Column, second.Column);
        int c2 = Math.Max(first.Column, second.Column);

        bool startAbsRow = first.Row <= second.Row ? first.IsAbsoluteRow : second.IsAbsoluteRow;
        bool endAbsRow = first.Row <= second.Row ? second.IsAbsoluteRow : first.IsAbsoluteRow;
        bool startAbsCol = first.Column <= second.Column ? first.IsAbsoluteColumn : second.IsAbsoluteColumn;
        bool endAbsCol = first.Column <= second.Column ? second.IsAbsoluteColumn : first.IsAbsoluteColumn;

        if (kind == A1RangeKind.Cell &&
            (r1 != r2 || c1 != c2 || startAbsRow != endAbsRow || startAbsCol != endAbsCol))
        {
            kind = A1RangeKind.Cells;
        }

        Kind = kind;
        Start = new A1CellAddress(r1, c1, startAbsRow, startAbsCol);
        End = new A1CellAddress(r2, c2, endAbsRow, endAbsCol);
        SheetName = string.IsNullOrWhiteSpace(sheetName) ? null : sheetName;
        EndSheetName = string.IsNullOrWhiteSpace(endSheetName) ? null : endSheetName;
    }

    /// <summary>Gets the structural kind of this range.</summary>
    public A1RangeKind Kind { get; }

    /// <summary>Gets the optional worksheet name (or starting sheet for a 3D range), unquoted.</summary>
    public string? SheetName { get; }

    /// <summary>Gets the optional ending worksheet name for a 3D sheet range (for example <c>Sheet3</c> in <c>Sheet1:Sheet3!A1:B2</c>).</summary>
    public string? EndSheetName { get; }

    /// <summary>Gets the normalized top-left coordinate (<c>Start.Row &lt;= End.Row</c>, <c>Start.Column &lt;= End.Column</c>).</summary>
    public A1CellAddress Start { get; }

    /// <summary>Gets the normalized bottom-right coordinate.</summary>
    public A1CellAddress End { get; }

    /// <summary>Gets whether this range addresses a single cell.</summary>
    public bool IsSingleCell => Kind == A1RangeKind.Cell || (Start.Row == End.Row && Start.Column == End.Column && Kind == A1RangeKind.Cells);

    /// <summary>Gets whether this range carries a 3D sheet span prefix.</summary>
    public bool Is3D => !string.IsNullOrEmpty(SheetName) && !string.IsNullOrEmpty(EndSheetName);

    /// <summary>Gets the number of spanned rows.</summary>
    public int RowCount => End.Row >= Start.Row ? (End.Row - Start.Row + 1) : 0;

    /// <summary>Gets the number of spanned columns.</summary>
    public int ColumnCount => End.Column >= Start.Column ? (End.Column - Start.Column + 1) : 0;

    /// <summary>Gets the total number of cells covered by this range.</summary>
    public long CellCount => (long)RowCount * ColumnCount;

    /// <summary>Returns a copy associated with <paramref name="sheetName"/> (and optional <paramref name="endSheetName"/>).</summary>
    public A1Range WithSheet(string? sheetName, string? endSheetName = null) =>
        new(Kind, Start, End, sheetName, endSheetName);

    /// <summary>Returns a copy with any sheet prefix stripped.</summary>
    public A1Range WithoutSheet() => new(Kind, Start, End, null, null);

    /// <summary>Returns whether <paramref name="cell"/> lies inside the normalized bounds of this range.</summary>
    public bool Contains(A1CellAddress cell) =>
        cell.Row >= Start.Row && cell.Row <= End.Row &&
        cell.Column >= Start.Column && cell.Column <= End.Column;

    /// <summary>Returns whether <paramref name="other"/> lies wholly within this range (and matching sheet if both specify one).</summary>
    public bool Contains(A1Range other)
    {
        if (SheetName is not null && other.SheetName is not null &&
            !string.Equals(SheetName, other.SheetName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return other.Start.Row >= Start.Row && other.End.Row <= End.Row &&
               other.Start.Column >= Start.Column && other.End.Column <= End.Column;
    }

    /// <summary>Returns whether this range overlaps <paramref name="other"/>.</summary>
    public bool Intersects(A1Range other)
    {
        if (SheetName is not null && other.SheetName is not null &&
            !string.Equals(SheetName, other.SheetName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Start.Row <= other.End.Row && End.Row >= other.Start.Row &&
               Start.Column <= other.End.Column && End.Column >= other.Start.Column;
    }

    /// <summary>Computes the overlapping sub-range between this range and <paramref name="other"/>.</summary>
    public bool TryIntersect(A1Range other, out A1Range intersection)
    {
        if (!Intersects(other))
        {
            intersection = default;
            return false;
        }

        int r1 = Math.Max(Start.Row, other.Start.Row);
        int r2 = Math.Min(End.Row, other.End.Row);
        int c1 = Math.Max(Start.Column, other.Start.Column);
        int c2 = Math.Min(End.Column, other.End.Column);
        intersection = new A1Range(new A1CellAddress(r1, c1), new A1CellAddress(r2, c2), SheetName ?? other.SheetName);
        return true;
    }

    /// <summary>Returns the bounding range enclosing both this range and <paramref name="cell"/>.</summary>
    public A1Range ExpandToInclude(A1CellAddress cell) =>
        new(
            new A1CellAddress(Math.Min(Start.Row, cell.Row), Math.Min(Start.Column, cell.Column), Start.IsAbsoluteRow, Start.IsAbsoluteColumn),
            new A1CellAddress(Math.Max(End.Row, cell.Row), Math.Max(End.Column, cell.Column), End.IsAbsoluteRow, End.IsAbsoluteColumn),
            SheetName,
            EndSheetName);

    /// <summary>Returns the bounding range enclosing both this range and <paramref name="other"/>.</summary>
    public A1Range ExpandToInclude(A1Range other) =>
        new(
            new A1CellAddress(Math.Min(Start.Row, other.Start.Row), Math.Min(Start.Column, other.Start.Column), Start.IsAbsoluteRow, Start.IsAbsoluteColumn),
            new A1CellAddress(Math.Max(End.Row, other.End.Row), Math.Max(End.Column, other.End.Column), End.IsAbsoluteRow, End.IsAbsoluteColumn),
            SheetName ?? other.SheetName,
            EndSheetName ?? other.EndSheetName);

    /// <summary>Shifts both endpoints by <paramref name="rowDelta"/> and <paramref name="colDelta"/>.</summary>
    public A1Range Offset(int rowDelta, int colDelta) =>
        new(Kind, Start.Offset(rowDelta, colDelta), End.Offset(rowDelta, colDelta), SheetName, EndSheetName);

    /// <summary>Attempts to shift both endpoints without throwing on bounds overflow.</summary>
    public bool TryOffset(int rowDelta, int colDelta, out A1Range shifted)
    {
        if (!Start.TryOffset(rowDelta, colDelta, out A1CellAddress s) ||
            !End.TryOffset(rowDelta, colDelta, out A1CellAddress e))
        {
            shifted = default;
            return false;
        }

        shifted = new A1Range(Kind, s, e, SheetName, EndSheetName);
        return true;
    }

    /// <summary>Resizes this range anchored at <see cref="Start"/> to <paramref name="rowCount"/> × <paramref name="columnCount"/>.</summary>
    public A1Range Resize(int rowCount, int columnCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rowCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columnCount, 1);
        A1CellAddress newEnd = new(
            Start.Row + rowCount - 1,
            Start.Column + columnCount - 1,
            End.IsAbsoluteRow,
            End.IsAbsoluteColumn);
        return new A1Range(Start, newEnd, SheetName, EndSheetName);
    }

    /// <summary>Clamps full-row/full-column or oversized ranges to <paramref name="maxRow"/> × <paramref name="maxColumn"/>.</summary>
    public A1Range ClampToBounds(int maxRow, int maxColumn)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRow, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColumn, 1);

        int r1 = Math.Clamp(Start.Row, 1, maxRow);
        int c1 = Math.Clamp(Start.Column, 1, maxColumn);
        int r2 = Math.Clamp(End.Row, r1, maxRow);
        int c2 = Math.Clamp(End.Column, c1, maxColumn);
        return new A1Range(
            new A1CellAddress(r1, c1, Start.IsAbsoluteRow, Start.IsAbsoluteColumn),
            new A1CellAddress(r2, c2, End.IsAbsoluteRow, End.IsAbsoluteColumn),
            SheetName,
            EndSheetName);
    }

    /// <summary>Enumerates all cells in row-major order, guarded by <paramref name="maxCells"/> (default 250,000).</summary>
    public IEnumerable<A1CellAddress> EnumerateCells(int maxCells = 250_000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCells, 1);
        if (CellCount > maxCells)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Range '{ToA1String()}' contains {CellCount} cells, exceeding safety limit {maxCells}."));
        }

        for (int r = Start.Row; r <= End.Row; r++)
        {
            for (int c = Start.Column; c <= End.Column; c++)
            {
                yield return new A1CellAddress(r, c);
            }
        }
    }

    /// <summary>Formats this range in canonical A1 notation.</summary>
    public string ToA1String(bool includeAbsoluteMarkers = true, bool includeSheet = true)
    {
        if (Start.Row < 1 || Start.Column < 1)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        if (includeSheet && !string.IsNullOrEmpty(SheetName))
        {
            sb.Append(A1Notation.FormatSheetPrefix(SheetName, EndSheetName));
        }

        switch (Kind)
        {
            case A1RangeKind.FullColumn:
                if (includeAbsoluteMarkers && Start.IsAbsoluteColumn) sb.Append('$');
                sb.Append(Start.ColumnName).Append(':');
                if (includeAbsoluteMarkers && End.IsAbsoluteColumn) sb.Append('$');
                sb.Append(End.ColumnName);
                break;

            case A1RangeKind.FullRow:
                if (includeAbsoluteMarkers && Start.IsAbsoluteRow) sb.Append('$');
                sb.Append(Start.Row.ToString(CultureInfo.InvariantCulture)).Append(':');
                if (includeAbsoluteMarkers && End.IsAbsoluteRow) sb.Append('$');
                sb.Append(End.Row.ToString(CultureInfo.InvariantCulture));
                break;

            case A1RangeKind.Cell:
                sb.Append(Start.ToA1String(includeAbsoluteMarkers));
                break;

            default:
                sb.Append(Start.ToA1String(includeAbsoluteMarkers));
                if (Start.Row != End.Row || Start.Column != End.Column ||
                    (includeAbsoluteMarkers && (Start.IsAbsoluteRow != End.IsAbsoluteRow || Start.IsAbsoluteColumn != End.IsAbsoluteColumn)))
                {
                    sb.Append(':').Append(End.ToA1String(includeAbsoluteMarkers));
                }
                break;
        }

        return sb.ToString();
    }

    /// <summary>Converts this range to R1C1 notation relative to <paramref name="anchor"/>.</summary>
    public string ToR1C1(A1CellAddress? anchor = null, bool includeSheet = true)
    {
        if (Start.Row < 1 || Start.Column < 1)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        if (includeSheet && !string.IsNullOrEmpty(SheetName))
        {
            sb.Append(A1Notation.FormatSheetPrefix(SheetName, EndSheetName));
        }

        A1CellAddress origin = anchor ?? A1CellAddress.Origin;
        switch (Kind)
        {
            case A1RangeKind.FullColumn:
                AppendR1C1Axis(sb, 'C', Start.Column, Start.IsAbsoluteColumn, origin.Column);
                if (Start.Column != End.Column || Start.IsAbsoluteColumn != End.IsAbsoluteColumn)
                {
                    sb.Append(':');
                    AppendR1C1Axis(sb, 'C', End.Column, End.IsAbsoluteColumn, origin.Column);
                }
                break;

            case A1RangeKind.FullRow:
                AppendR1C1Axis(sb, 'R', Start.Row, Start.IsAbsoluteRow, origin.Row);
                if (Start.Row != End.Row || Start.IsAbsoluteRow != End.IsAbsoluteRow)
                {
                    sb.Append(':');
                    AppendR1C1Axis(sb, 'R', End.Row, End.IsAbsoluteRow, origin.Row);
                }
                break;

            case A1RangeKind.Cell:
                sb.Append(Start.ToR1C1(origin));
                break;

            default:
                sb.Append(Start.ToR1C1(origin));
                if (Start.Row != End.Row || Start.Column != End.Column ||
                    Start.IsAbsoluteRow != End.IsAbsoluteRow || Start.IsAbsoluteColumn != End.IsAbsoluteColumn)
                {
                    sb.Append(':').Append(End.ToR1C1(origin));
                }
                break;
        }

        return sb.ToString();
    }

    private static void AppendR1C1Axis(StringBuilder sb, char axis, int coord, bool isAbsolute, int originCoord)
    {
        sb.Append(axis);
        if (isAbsolute)
        {
            sb.Append(coord.ToString(CultureInfo.InvariantCulture));
        }
        else if (coord != originCoord)
        {
            sb.Append('[').Append((coord - originCoord).ToString(CultureInfo.InvariantCulture)).Append(']');
        }
    }

    /// <summary>Parses an A1 cell or range string (supporting optional sheet and 3D prefixes).</summary>
    public static A1Range Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses an A1 cell or range span.</summary>
    public static A1Range Parse(ReadOnlySpan<char> s)
    {
        if (!TryParse(s, out A1Range result))
        {
            throw new FormatException($"Invalid A1 range reference '{s}'.");
        }

        return result;
    }

    static A1Range IParsable<A1Range>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static A1Range ISpanParsable<A1Range>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <summary>Attempts to parse an A1 cell or range string.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out A1Range result)
    {
        if (s is null)
        {
            result = default;
            return false;
        }

        return TryParse(s.AsSpan(), out result);
    }

    static bool IParsable<A1Range>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out A1Range result) =>
        TryParse(s, out result);

    static bool ISpanParsable<A1Range>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out A1Range result) =>
        TryParse(s, out result);

    /// <summary>Attempts to parse an A1 cell or range span.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out A1Range result)
    {
        result = default;
        ReadOnlySpan<char> span = s.Trim();
        if (span.IsEmpty)
        {
            return false;
        }

        string? sheetName = null;
        string? endSheetName = null;
        if (!TrySplitSheetPrefix(span, out sheetName, out endSheetName, out ReadOnlySpan<char> body))
        {
            return false;
        }

        int colonIdx = body.IndexOf(':');
        if (colonIdx < 0)
        {
            if (!A1CellAddress.TryParse(body, out A1CellAddress single))
            {
                return false;
            }

            result = new A1Range(A1RangeKind.Cell, single, single, sheetName, endSheetName);
            return true;
        }

        ReadOnlySpan<char> left = body[..colonIdx].Trim();
        ReadOnlySpan<char> right = body[(colonIdx + 1)..].Trim();
        if (left.IsEmpty || right.IsEmpty || right.Contains(':'))
        {
            return false;
        }

        if (A1CellAddress.TryParse(left, out A1CellAddress startCell) &&
            A1CellAddress.TryParse(right, out A1CellAddress endCell))
        {
            A1RangeKind kind = startCell.Row == endCell.Row &&
                               startCell.Column == endCell.Column &&
                               startCell.IsAbsoluteRow == endCell.IsAbsoluteRow &&
                               startCell.IsAbsoluteColumn == endCell.IsAbsoluteColumn
                ? A1RangeKind.Cell
                : A1RangeKind.Cells;
            result = new A1Range(kind, startCell, endCell, sheetName, endSheetName);
            return true;
        }

        if (TryParseColumnToken(left, out int col1, out bool absCol1) &&
            TryParseColumnToken(right, out int col2, out bool absCol2))
        {
            result = new A1Range(
                A1RangeKind.FullColumn,
                new A1CellAddress(1, col1, false, absCol1),
                new A1CellAddress(A1CellAddress.MaxRow, col2, false, absCol2),
                sheetName,
                endSheetName);
            return true;
        }

        if (TryParseRowToken(left, out int row1, out bool absRow1) &&
            TryParseRowToken(right, out int row2, out bool absRow2))
        {
            result = new A1Range(
                A1RangeKind.FullRow,
                new A1CellAddress(row1, 1, absRow1, false),
                new A1CellAddress(row2, A1CellAddress.MaxColumn, absRow2, false),
                sheetName,
                endSheetName);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        charsWritten = 0;
        if (Start.Row < 1 || Start.Column < 1)
        {
            return true;
        }

        bool includeAbs = !format.Equals("R", StringComparison.OrdinalIgnoreCase);
        bool includeSheet = !format.Equals("N", StringComparison.OrdinalIgnoreCase);
        int pos = 0;

        if (includeSheet && !string.IsNullOrEmpty(SheetName))
        {
            if (!A1Notation.TryWriteSheetPrefix(SheetName, EndSheetName, destination, out int prefixLen))
            {
                return false;
            }

            pos += prefixLen;
        }

        ReadOnlySpan<char> cellFormat = includeAbs ? "G" : "R";
        switch (Kind)
        {
            case A1RangeKind.FullColumn:
                if (includeAbs && Start.IsAbsoluteColumn)
                {
                    if (pos >= destination.Length) return false;
                    destination[pos++] = '$';
                }

                if (!A1Notation.TryWriteColumnName(Start.Column, destination[pos..], out int c1Len)) return false;
                pos += c1Len;

                if (pos >= destination.Length) return false;
                destination[pos++] = ':';

                if (includeAbs && End.IsAbsoluteColumn)
                {
                    if (pos >= destination.Length) return false;
                    destination[pos++] = '$';
                }

                if (!A1Notation.TryWriteColumnName(End.Column, destination[pos..], out int c2Len)) return false;
                pos += c2Len;
                break;

            case A1RangeKind.FullRow:
                if (includeAbs && Start.IsAbsoluteRow)
                {
                    if (pos >= destination.Length) return false;
                    destination[pos++] = '$';
                }

                if (!Start.Row.TryFormat(destination[pos..], out int r1Len, default, CultureInfo.InvariantCulture)) return false;
                pos += r1Len;

                if (pos >= destination.Length) return false;
                destination[pos++] = ':';

                if (includeAbs && End.IsAbsoluteRow)
                {
                    if (pos >= destination.Length) return false;
                    destination[pos++] = '$';
                }

                if (!End.Row.TryFormat(destination[pos..], out int r2Len, default, CultureInfo.InvariantCulture)) return false;
                pos += r2Len;
                break;

            case A1RangeKind.Cell:
                if (!Start.TryFormat(destination[pos..], out int singleLen, cellFormat, CultureInfo.InvariantCulture)) return false;
                pos += singleLen;
                break;

            default:
                if (!Start.TryFormat(destination[pos..], out int startLen, cellFormat, CultureInfo.InvariantCulture)) return false;
                pos += startLen;

                if (Start.Row != End.Row || Start.Column != End.Column ||
                    (includeAbs && (Start.IsAbsoluteRow != End.IsAbsoluteRow || Start.IsAbsoluteColumn != End.IsAbsoluteColumn)))
                {
                    if (pos >= destination.Length) return false;
                    destination[pos++] = ':';

                    if (!End.TryFormat(destination[pos..], out int endLen, cellFormat, CultureInfo.InvariantCulture)) return false;
                    pos += endLen;
                }

                break;
        }

        charsWritten = pos;
        return true;
    }

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider) =>
        ToA1String(
            includeAbsoluteMarkers: format is null || !format.Equals("R", StringComparison.OrdinalIgnoreCase),
            includeSheet: format is null || !format.Equals("N", StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public override string ToString() => ToA1String();

    internal static bool TrySplitSheetPrefix(
        ReadOnlySpan<char> span,
        out string? sheetName,
        out string? endSheetName,
        out ReadOnlySpan<char> body)
    {
        sheetName = null;
        endSheetName = null;
        body = span;

        bool inQuote = false;
        int bangIdx = -1;
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] == '\'')
            {
                if (inQuote && i + 1 < span.Length && span[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                inQuote = !inQuote;
                continue;
            }

            if (!inQuote && span[i] == '!')
            {
                bangIdx = i;
                break;
            }
        }

        if (inQuote)
        {
            return false;
        }

        if (bangIdx < 0)
        {
            return true;
        }

        ReadOnlySpan<char> prefix = span[..bangIdx].Trim();
        body = span[(bangIdx + 1)..].Trim();
        if (prefix.IsEmpty || body.IsEmpty)
        {
            return false;
        }

        int unquotedColonIdx = -1;
        bool prefixQuote = false;
        for (int i = 0; i < prefix.Length; i++)
        {
            if (prefix[i] == '\'')
            {
                if (prefixQuote && i + 1 < prefix.Length && prefix[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                prefixQuote = !prefixQuote;
                continue;
            }

            if (!prefixQuote && prefix[i] == ':')
            {
                if (unquotedColonIdx >= 0)
                {
                    return false;
                }

                unquotedColonIdx = i;
            }
        }

        if (prefixQuote)
        {
            return false;
        }

        if (unquotedColonIdx >= 0)
        {
            ReadOnlySpan<char> leftPart = prefix[..unquotedColonIdx].Trim();
            ReadOnlySpan<char> rightPart = prefix[(unquotedColonIdx + 1)..].Trim();
            if (!TryParseSingleSheetToken(leftPart, allowEmbeddedColon: false, out string leftSheet) ||
                !TryParseSingleSheetToken(rightPart, allowEmbeddedColon: false, out string rightSheet))
            {
                return false;
            }

            sheetName = leftSheet;
            endSheetName = rightSheet;
            return true;
        }

        if (!TryParseSingleSheetToken(prefix, allowEmbeddedColon: prefix[0] == '\'', out string singleOrCombined))
        {
            return false;
        }

        if (prefix[0] == '\'')
        {
            int searchStart = 0;
            int openBracket = singleOrCombined.IndexOf('[');
            if (openBracket >= 0)
            {
                int closeBracket = singleOrCombined.IndexOf(']', openBracket + 1);
                if (closeBracket > openBracket)
                {
                    searchStart = closeBracket + 1;
                }
            }

            int colon = singleOrCombined.IndexOf(':', searchStart);
            if (colon >= 0)
            {
                if (colon == searchStart || colon == singleOrCombined.Length - 1 || singleOrCombined.IndexOf(':', colon + 1) >= 0)
                {
                    return false;
                }

                string s1 = singleOrCombined[..colon];
                string s2 = singleOrCombined[(colon + 1)..];
                if (s1.Length == 0 || s2.Length == 0)
                {
                    return false;
                }

                sheetName = s1;
                endSheetName = s2;
                return true;
            }
        }

        sheetName = singleOrCombined;
        return true;
    }

    private static bool TryParseSingleSheetToken(ReadOnlySpan<char> token, bool allowEmbeddedColon, out string name)
    {
        name = string.Empty;
        if (token.IsEmpty)
        {
            return false;
        }

        if (token[0] == '\'')
        {
            if (token.Length < 2 || token[^1] != '\'')
            {
                return false;
            }

            ReadOnlySpan<char> inner = token[1..^1];
            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\'')
                {
                    if (i + 1 >= inner.Length || inner[i + 1] != '\'')
                    {
                        return false;
                    }

                    i++;
                }
                else if (!allowEmbeddedColon && inner[i] == ':')
                {
                    return false;
                }
            }

            string unquoted = UnquoteSheetToken(inner);
            if (unquoted.Length == 0)
            {
                return false;
            }

            name = unquoted;
            return true;
        }

        for (int i = 0; i < token.Length; i++)
        {
            if (token[i] is '\'' or ':' or '!')
            {
                return false;
            }
        }

        string trimmed = token.Trim().ToString();
        if (trimmed.Length == 0)
        {
            return false;
        }

        name = trimmed;
        return true;
    }

    private static string UnquoteSheetToken(ReadOnlySpan<char> inner) =>
        inner.Contains('\'') ? inner.ToString().Replace("''", "'", StringComparison.Ordinal) : inner.ToString();

    private static bool TryParseColumnToken(ReadOnlySpan<char> token, out int col1Based, out bool isAbsolute)
    {
        isAbsolute = false;
        col1Based = 0;
        if (token.IsEmpty) return false;
        if (token[0] == '$')
        {
            isAbsolute = true;
            token = token[1..];
        }

        return A1Notation.TryColumnNameToIndex(token, out col1Based);
    }

    private static bool TryParseRowToken(ReadOnlySpan<char> token, out int row1Based, out bool isAbsolute)
    {
        isAbsolute = false;
        row1Based = 0;
        if (token.IsEmpty) return false;
        if (token[0] == '$')
        {
            isAbsolute = true;
            token = token[1..];
        }

        if (token.IsEmpty || token[0] is < '1' or > '9')
        {
            return false;
        }

        return int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out row1Based)
            && row1Based is >= 1 and <= A1CellAddress.MaxRow;
    }
}
