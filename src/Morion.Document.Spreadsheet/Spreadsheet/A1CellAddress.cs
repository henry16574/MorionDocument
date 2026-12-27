using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents an immutable Excel A1-style cell coordinate with optional row/column absolute (<c>$</c>) anchors
/// (for example, <c>"A1"</c>, <c>"$B$2"</c>, <c>"C$5"</c>, or <c>"$XFD1048576"</c>).
/// </summary>
public readonly record struct A1CellAddress : IComparable<A1CellAddress>, ISpanFormattable, ISpanParsable<A1CellAddress>
{
    /// <summary>Maximum valid 1-based Excel worksheet row index (<c>1,048,576</c>).</summary>
    public const int MaxRow = 1_048_576;

    /// <summary>Maximum valid 1-based Excel worksheet column index (<c>16,384</c> / <c>XFD</c>).</summary>
    public const int MaxColumn = 16_384;

    /// <summary>Canonical origin cell <c>A1</c>.</summary>
    public static readonly A1CellAddress Origin = new(1, 1);

    /// <summary>
    /// Initializes a new instance of <see cref="A1CellAddress"/>.
    /// </summary>
    /// <param name="row">1-based row index within <c>[1, 1048576]</c>.</param>
    /// <param name="column">1-based column index within <c>[1, 16384]</c>.</param>
    /// <param name="isAbsoluteRow">Whether the row carries a <c>$</c> absolute anchor.</param>
    /// <param name="isAbsoluteColumn">Whether the column carries a <c>$</c> absolute anchor.</param>
    public A1CellAddress(int row, int column, bool isAbsoluteRow = false, bool isAbsoluteColumn = false)
    {
        if (row is < 1 or > MaxRow)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be between 1 and {MaxRow}.");
        }

        if (column is < 1 or > MaxColumn)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, $"Column must be between 1 and {MaxColumn}.");
        }

        Row = row;
        Column = column;
        IsAbsoluteRow = isAbsoluteRow;
        IsAbsoluteColumn = isAbsoluteColumn;
    }

    /// <summary>Gets the 1-based row number (<c>1..1,048,576</c>).</summary>
    public int Row { get; }

    /// <summary>Gets the 1-based column number (<c>1..16,384</c>).</summary>
    public int Column { get; }

    /// <summary>Gets whether the row coordinate is absolute (e.g. <c>A$1</c> or <c>$A$1</c>).</summary>
    public bool IsAbsoluteRow { get; }

    /// <summary>Gets whether the column coordinate is absolute (e.g. <c>$A1</c> or <c>$A$1</c>).</summary>
    public bool IsAbsoluteColumn { get; }

    /// <summary>Gets the uppercase A1 column letter name (for example, <c>"A"</c>, <c>"AA"</c>, <c>"XFD"</c>).</summary>
    public string ColumnName => Column >= 1 ? A1Notation.ColumnIndexToName(Column) : string.Empty;

    /// <summary>Returns a copy with updated absolute anchors.</summary>
    public A1CellAddress WithAbsolute(bool isAbsoluteRow, bool isAbsoluteColumn) =>
        new(Row, Column, isAbsoluteRow, isAbsoluteColumn);

    /// <summary>Returns a copy with both row and column set to relative (<c>A1</c>).</summary>
    public A1CellAddress ToRelative() => new(Row, Column, false, false);

    /// <summary>Returns a copy with both row and column set to absolute (<c>$A$1</c>).</summary>
    public A1CellAddress ToAbsolute() => new(Row, Column, true, true);

    /// <summary>
    /// Returns a new <see cref="A1CellAddress"/> shifted by <paramref name="rowDelta"/> rows and <paramref name="colDelta"/> columns,
    /// throwing <see cref="ArgumentOutOfRangeException"/> if the resulting coordinate leaves Excel bounds.
    /// </summary>
    public A1CellAddress Offset(int rowDelta, int colDelta)
    {
        long targetRow = (long)Row + rowDelta;
        long targetCol = (long)Column + colDelta;
        if (targetRow is < 1 or > MaxRow)
        {
            throw new ArgumentOutOfRangeException(nameof(rowDelta), "Offset row falls outside valid Excel row bounds [1, 1048576].");
        }

        if (targetCol is < 1 or > MaxColumn)
        {
            throw new ArgumentOutOfRangeException(nameof(colDelta), "Offset column falls outside valid Excel column bounds [1, 16384].");
        }

        return new((int)targetRow, (int)targetCol, IsAbsoluteRow, IsAbsoluteColumn);
    }

    /// <summary>Attempts to shift this cell by <paramref name="rowDelta"/> and <paramref name="colDelta"/> without throwing on bounds overflow.</summary>
    public bool TryOffset(int rowDelta, int colDelta, out A1CellAddress result)
    {
        long targetRow = (long)Row + rowDelta;
        long targetCol = (long)Column + colDelta;
        if (targetRow is < 1 or > MaxRow || targetCol is < 1 or > MaxColumn)
        {
            result = default;
            return false;
        }

        result = new A1CellAddress((int)targetRow, (int)targetCol, IsAbsoluteRow, IsAbsoluteColumn);
        return true;
    }

    /// <summary>Formats this coordinate in canonical A1 notation.</summary>
    public string ToA1String(bool includeAbsoluteMarkers = true)
    {
        if (Row < 1 || Column < 1)
        {
            return string.Empty;
        }

        Span<char> buf = stackalloc char[16];
        return TryFormat(buf, out int written, includeAbsoluteMarkers ? "G" : "R", CultureInfo.InvariantCulture)
            ? new string(buf[..written])
            : string.Empty;
    }

    /// <summary>
    /// Converts this coordinate to R1C1 notation relative to <paramref name="anchor"/> (defaults to <see cref="Origin"/>).
    /// </summary>
    public string ToR1C1(A1CellAddress? anchor = null)
    {
        if (Row < 1 || Column < 1)
        {
            return string.Empty;
        }

        A1CellAddress origin = anchor ?? Origin;
        string rPart = IsAbsoluteRow
            ? string.Create(CultureInfo.InvariantCulture, $"R{Row}")
            : Row == origin.Row
                ? "R"
                : string.Create(CultureInfo.InvariantCulture, $"R[{Row - origin.Row}]");

        string cPart = IsAbsoluteColumn
            ? string.Create(CultureInfo.InvariantCulture, $"C{Column}")
            : Column == origin.Column
                ? "C"
                : string.Create(CultureInfo.InvariantCulture, $"C[{Column - origin.Column}]");

        return rPart + cPart;
    }

    /// <summary>Parses an R1C1 cell reference (for example, <c>"R3C2"</c>, <c>"R[1]C[-1]"</c>, or <c>"RC"</c>).</summary>
    public static A1CellAddress FromR1C1(string r1c1, A1CellAddress? anchor = null)
    {
        if (!TryFromR1C1(r1c1, anchor, out A1CellAddress result))
        {
            throw new FormatException($"Invalid R1C1 cell reference '{r1c1}'.");
        }

        return result;
    }

    /// <summary>Attempts to parse an R1C1 cell reference into an <see cref="A1CellAddress"/>.</summary>
    public static bool TryFromR1C1(ReadOnlySpan<char> r1c1, A1CellAddress? anchor, out A1CellAddress result)
    {
        result = default;
        ReadOnlySpan<char> span = r1c1.Trim();
        if (span.Length < 2 || span[0] is not ('R' or 'r'))
        {
            return false;
        }

        A1CellAddress origin = anchor ?? Origin;
        int pos = 1;
        if (!TryParseR1C1Axis(span, ref pos, origin.Row, MaxRow, 'C', out int row, out bool absRow))
        {
            return false;
        }

        if (pos >= span.Length || span[pos] is not ('C' or 'c'))
        {
            return false;
        }

        pos++;
        if (!TryParseR1C1Axis(span, ref pos, origin.Column, MaxColumn, '\0', out int col, out bool absCol) || pos != span.Length)
        {
            return false;
        }

        result = new A1CellAddress(row, col, absRow, absCol);
        return true;
    }

    /// <summary>Parses an A1-style cell address string (for example, <c>"B2"</c> or <c>"$B$2"</c>).</summary>
    public static A1CellAddress Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses an A1-style cell address span.</summary>
    public static A1CellAddress Parse(ReadOnlySpan<char> s)
    {
        if (!TryParse(s, out A1CellAddress result))
        {
            throw new FormatException($"Invalid A1 cell address '{s}'.");
        }

        return result;
    }

    static A1CellAddress IParsable<A1CellAddress>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static A1CellAddress ISpanParsable<A1CellAddress>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <summary>Attempts to parse an A1-style cell address string.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out A1CellAddress result)
    {
        if (s is null)
        {
            result = default;
            return false;
        }

        return TryParse(s.AsSpan(), out result);
    }

    static bool IParsable<A1CellAddress>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out A1CellAddress result) =>
        TryParse(s, out result);

    static bool ISpanParsable<A1CellAddress>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out A1CellAddress result) =>
        TryParse(s, out result);

    /// <summary>Attempts to parse an A1-style cell address span.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out A1CellAddress result)
    {
        result = default;
        ReadOnlySpan<char> span = s.Trim();
        if (span.IsEmpty)
        {
            return false;
        }

        int pos = 0;
        bool absCol = false;
        if (span[pos] == '$')
        {
            absCol = true;
            pos++;
        }

        int colStart = pos;
        while (pos < span.Length && span[pos] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z'))
        {
            pos++;
        }

        int colLen = pos - colStart;
        if (colLen is < 1 or > 3 || pos >= span.Length)
        {
            return false;
        }

        if (!A1Notation.TryColumnNameToIndex(span.Slice(colStart, colLen), out int col))
        {
            return false;
        }

        bool absRow = false;
        if (span[pos] == '$')
        {
            absRow = true;
            pos++;
        }

        if (pos >= span.Length || span[pos] is < '1' or > '9')
        {
            return false;
        }

        if (!int.TryParse(span[pos..], NumberStyles.None, CultureInfo.InvariantCulture, out int row) ||
            row is < 1 or > MaxRow)
        {
            return false;
        }

        result = new A1CellAddress(row, col, absRow, absCol);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(A1CellAddress other)
    {
        int rowCmp = Row.CompareTo(other.Row);
        return rowCmp != 0 ? rowCmp : Column.CompareTo(other.Column);
    }

    /// <summary>Returns whether <paramref name="left"/> precedes <paramref name="right"/> in row-major order.</summary>
    public static bool operator <(A1CellAddress left, A1CellAddress right) => left.CompareTo(right) < 0;

    /// <summary>Returns whether <paramref name="left"/> precedes or equals <paramref name="right"/> in row-major order.</summary>
    public static bool operator <=(A1CellAddress left, A1CellAddress right) => left.CompareTo(right) <= 0;

    /// <summary>Returns whether <paramref name="left"/> follows <paramref name="right"/> in row-major order.</summary>
    public static bool operator >(A1CellAddress left, A1CellAddress right) => left.CompareTo(right) > 0;

    /// <summary>Returns whether <paramref name="left"/> follows or equals <paramref name="right"/> in row-major order.</summary>
    public static bool operator >=(A1CellAddress left, A1CellAddress right) => left.CompareTo(right) >= 0;

    /// <inheritdoc />
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        charsWritten = 0;
        if (Row < 1 || Column < 1)
        {
            return true;
        }

        bool includeAbs = !format.Equals("R", StringComparison.OrdinalIgnoreCase);
        Span<char> colChars = stackalloc char[4];
        if (!A1Notation.TryWriteColumnName(Column, colChars, out int colLen))
        {
            return false;
        }

        int pos = 0;
        if (includeAbs && IsAbsoluteColumn)
        {
            if (pos >= destination.Length) return false;
            destination[pos++] = '$';
        }

        if (pos + colLen > destination.Length) return false;
        colChars[..colLen].CopyTo(destination[pos..]);
        pos += colLen;

        if (includeAbs && IsAbsoluteRow)
        {
            if (pos >= destination.Length) return false;
            destination[pos++] = '$';
        }

        if (!Row.TryFormat(destination[pos..], out int rowLen, default, CultureInfo.InvariantCulture))
        {
            return false;
        }

        charsWritten = pos + rowLen;
        return true;
    }

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        bool includeAbs = format is null || !format.Equals("R", StringComparison.OrdinalIgnoreCase);
        return ToA1String(includeAbs);
    }

    /// <inheritdoc />
    public override string ToString() => ToA1String(includeAbsoluteMarkers: true);

    internal static bool TryParseR1C1Axis(
        ReadOnlySpan<char> span,
        ref int pos,
        int anchorCoord,
        int maxCoord,
        char terminatorUpper,
        out int coord,
        out bool isAbsolute)
    {
        coord = 0;
        isAbsolute = false;

        if (pos >= span.Length || (terminatorUpper != '\0' && char.ToUpperInvariant(span[pos]) == terminatorUpper))
        {
            coord = anchorCoord;
            return true;
        }

        if (span[pos] == '[')
        {
            int closeOffset = span[(pos + 1)..].IndexOf(']');
            if (closeOffset < 1)
            {
                return false;
            }

            ReadOnlySpan<char> relSpan = span.Slice(pos + 1, closeOffset);
            if (!int.TryParse(relSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int delta))
            {
                return false;
            }

            long resolved = (long)anchorCoord + delta;
            if (resolved < 1 || resolved > maxCoord)
            {
                return false;
            }

            coord = (int)resolved;
            pos += closeOffset + 2;
            return true;
        }

        int numStart = pos;
        while (pos < span.Length && char.IsAsciiDigit(span[pos]))
        {
            pos++;
        }

        if (pos == numStart)
        {
            return false;
        }

        if (!int.TryParse(span[numStart..pos], NumberStyles.None, CultureInfo.InvariantCulture, out int absCoord) ||
            absCoord < 1 || absCoord > maxCoord)
        {
            return false;
        }

        isAbsolute = true;
        coord = absCoord;
        return true;
    }
}
