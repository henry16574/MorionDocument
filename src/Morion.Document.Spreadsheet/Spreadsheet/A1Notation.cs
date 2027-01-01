using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// High-performance, NativeAOT-safe public entry point for Excel A1 notation conversions,
/// range parsing, validation, sheet quoting, and R1C1 interoperability.
/// </summary>
public static class A1Notation
{
    /// <summary>Converts a 1-based column index (<c>1..16384</c>) to an uppercase Excel column name (<c>A..XFD</c>).</summary>
    public static string ColumnIndexToName(int column1Based)
    {
        if (column1Based is < 1 or > A1CellAddress.MaxColumn)
        {
            throw new ArgumentOutOfRangeException(
                nameof(column1Based),
                column1Based,
                $"Column index must be between 1 and {A1CellAddress.MaxColumn} (XFD).");
        }

        Span<char> buffer = stackalloc char[4];
        TryWriteColumnName(column1Based, buffer, out int written);
        return new string(buffer[..written]);
    }

    /// <summary>Attempts to convert a 1-based column index (<c>1..16384</c>) into an uppercase Excel column name.</summary>
    public static bool TryColumnIndexToName(int column1Based, out string columnName)
    {
        if (column1Based is < 1 or > A1CellAddress.MaxColumn)
        {
            columnName = string.Empty;
            return false;
        }

        Span<char> buffer = stackalloc char[4];
        TryWriteColumnName(column1Based, buffer, out int written);
        columnName = new string(buffer[..written]);
        return true;
    }

    internal static bool TryWriteColumnName(int column1Based, Span<char> destination, out int written)
    {
        written = 0;
        if (column1Based is < 1 or > A1CellAddress.MaxColumn)
        {
            return false;
        }

        Span<char> temp = stackalloc char[4];
        int len = 0;
        int current = column1Based;
        while (current > 0)
        {
            int rem = (current - 1) % 26;
            temp[len++] = (char)('A' + rem);
            current = (current - 1) / 26;
        }

        if (len > destination.Length)
        {
            return false;
        }

        temp[..len].Reverse();
        temp[..len].CopyTo(destination);
        written = len;
        return true;
    }

    /// <summary>Converts an Excel column name (<c>A..XFD</c>, optional leading <c>$</c>) to a 1-based column index.</summary>
    public static int ColumnNameToIndex(string columnName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnName);
        if (!TryColumnNameToIndex(columnName.AsSpan(), out int index))
        {
            throw new ArgumentException($"Invalid Excel column name '{columnName}'.", nameof(columnName));
        }

        return index;
    }

    /// <summary>Attempts to convert an Excel column name (<c>A..XFD</c>) into a 1-based column index.</summary>
    public static bool TryColumnNameToIndex(ReadOnlySpan<char> columnName, out int column1Based)
    {
        column1Based = 0;
        ReadOnlySpan<char> span = columnName.Trim();
        if (!span.IsEmpty && span[0] == '$')
        {
            span = span[1..];
        }

        if (span.Length is < 1 or > 3)
        {
            return false;
        }

        int acc = 0;
        for (int i = 0; i < span.Length; i++)
        {
            char upper = char.ToUpperInvariant(span[i]);
            if (upper is < 'A' or > 'Z')
            {
                return false;
            }

            acc = (acc * 26) + (upper - 'A' + 1);
        }

        if (acc is < 1 or > A1CellAddress.MaxColumn)
        {
            return false;
        }

        column1Based = acc;
        return true;
    }

    /// <summary>Formats 1-based coordinates into a canonical A1 cell address string.</summary>
    public static string ToCellAddress(int row1Based, int column1Based, bool isAbsoluteRow = false, bool isAbsoluteColumn = false) =>
        new A1CellAddress(row1Based, column1Based, isAbsoluteRow, isAbsoluteColumn).ToA1String();

    /// <summary>Parses a single A1 cell address string.</summary>
    public static A1CellAddress ParseCell(string a1Address) => A1CellAddress.Parse(a1Address);

    /// <summary>Attempts to parse a single A1 cell address string.</summary>
    public static bool TryParseCell([NotNullWhen(true)] string? a1Address, out A1CellAddress address) =>
        A1CellAddress.TryParse(a1Address, out address);

    /// <summary>Parses an A1 cell or range string (supporting optional sheet and 3D prefixes).</summary>
    public static A1Range ParseRange(string a1Range) => A1Range.Parse(a1Range);

    /// <summary>Attempts to parse an A1 cell or range string.</summary>
    public static bool TryParseRange([NotNullWhen(true)] string? a1Range, out A1Range range) =>
        A1Range.TryParse(a1Range, out range);

    /// <summary>Parses a comma- or space-separated A1 multi-range string.</summary>
    public static A1MultiRange ParseMultiRange(string text) => A1MultiRange.Parse(text);

    /// <summary>Attempts to parse a comma- or space-separated A1 multi-range string.</summary>
    public static bool TryParseMultiRange([NotNullWhen(true)] string? text, out A1MultiRange? multiRange) =>
        A1MultiRange.TryParse(text, out multiRange);

    /// <summary>Returns whether <paramref name="a1Address"/> is a syntactically and bounds-valid single A1 cell address.</summary>
    public static bool IsValidCellAddress([NotNullWhen(true)] string? a1Address) =>
        A1CellAddress.TryParse(a1Address, out _);

    /// <summary>Returns whether <paramref name="a1Range"/> is a valid A1 cell, rectangular, full-row, full-column, or sheet range.</summary>
    public static bool IsValidRange([NotNullWhen(true)] string? a1Range) =>
        A1Range.TryParse(a1Range, out _);

    /// <summary>Converts an A1 cell or range expression into R1C1 notation relative to <paramref name="anchorCell"/>.</summary>
    public static string ToR1C1(string a1CellOrRange, string? anchorCell = null)
    {
        A1Range range = A1Range.Parse(a1CellOrRange);
        A1CellAddress? anchor = !string.IsNullOrWhiteSpace(anchorCell) ? A1CellAddress.Parse(anchorCell) : null;
        return range.ToR1C1(anchor);
    }

    /// <summary>Converts an R1C1 cell or range expression into A1 notation relative to <paramref name="anchorCell"/>.</summary>
    public static string FromR1C1(string r1c1CellOrRange, string? anchorCell = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(r1c1CellOrRange);
        A1CellAddress? anchor = !string.IsNullOrWhiteSpace(anchorCell) ? A1CellAddress.Parse(anchorCell) : null;
        A1CellAddress origin = anchor ?? A1CellAddress.Origin;

        if (!A1Range.TrySplitSheetPrefix(r1c1CellOrRange.AsSpan().Trim(), out string? sheetName, out string? endSheetName, out ReadOnlySpan<char> body) ||
            body.IsEmpty)
        {
            throw new FormatException($"Invalid R1C1 reference '{r1c1CellOrRange}'.");
        }

        int colonIdx = body.IndexOf(':');
        if (colonIdx < 0)
        {
            if (A1CellAddress.TryFromR1C1(body, origin, out A1CellAddress singleCell))
            {
                return new A1Range(A1RangeKind.Cell, singleCell, singleCell, sheetName, endSheetName).ToA1String();
            }

            if (TryParseSingleR1C1Axis(body, 'C', origin.Column, A1CellAddress.MaxColumn, out int col, out bool absCol))
            {
                return new A1Range(
                    A1RangeKind.FullColumn,
                    new A1CellAddress(1, col, false, absCol),
                    new A1CellAddress(A1CellAddress.MaxRow, col, false, absCol),
                    sheetName,
                    endSheetName).ToA1String();
            }

            if (TryParseSingleR1C1Axis(body, 'R', origin.Row, A1CellAddress.MaxRow, out int row, out bool absRow))
            {
                return new A1Range(
                    A1RangeKind.FullRow,
                    new A1CellAddress(row, 1, absRow, false),
                    new A1CellAddress(row, A1CellAddress.MaxColumn, absRow, false),
                    sheetName,
                    endSheetName).ToA1String();
            }

            throw new FormatException($"Invalid R1C1 cell reference '{r1c1CellOrRange}'.");
        }

        ReadOnlySpan<char> left = body[..colonIdx].Trim();
        ReadOnlySpan<char> right = body[(colonIdx + 1)..].Trim();
        if (left.IsEmpty || right.IsEmpty || right.Contains(':'))
        {
            throw new FormatException($"Invalid R1C1 range reference '{r1c1CellOrRange}'.");
        }

        if (A1CellAddress.TryFromR1C1(left, origin, out A1CellAddress start) &&
            A1CellAddress.TryFromR1C1(right, origin, out A1CellAddress end))
        {
            return new A1Range(start, end, sheetName, endSheetName).ToA1String();
        }

        if (TryParseSingleR1C1Axis(left, 'C', origin.Column, A1CellAddress.MaxColumn, out int c1, out bool absC1) &&
            TryParseSingleR1C1Axis(right, 'C', origin.Column, A1CellAddress.MaxColumn, out int c2, out bool absC2))
        {
            return new A1Range(
                A1RangeKind.FullColumn,
                new A1CellAddress(1, c1, false, absC1),
                new A1CellAddress(A1CellAddress.MaxRow, c2, false, absC2),
                sheetName,
                endSheetName).ToA1String();
        }

        if (TryParseSingleR1C1Axis(left, 'R', origin.Row, A1CellAddress.MaxRow, out int r1, out bool absR1) &&
            TryParseSingleR1C1Axis(right, 'R', origin.Row, A1CellAddress.MaxRow, out int r2, out bool absR2))
        {
            return new A1Range(
                A1RangeKind.FullRow,
                new A1CellAddress(r1, 1, absR1, false),
                new A1CellAddress(r2, A1CellAddress.MaxColumn, absR2, false),
                sheetName,
                endSheetName).ToA1String();
        }

        throw new FormatException($"Invalid R1C1 range reference '{r1c1CellOrRange}'.");
    }

    private static bool TryParseSingleR1C1Axis(
        ReadOnlySpan<char> token,
        char expectedAxisUpper,
        int originCoord,
        int maxCoord,
        out int coord,
        out bool isAbsolute)
    {
        coord = 0;
        isAbsolute = false;
        if (token.IsEmpty || char.ToUpperInvariant(token[0]) != expectedAxisUpper)
        {
            return false;
        }

        int pos = 1;
        return A1CellAddress.TryParseR1C1Axis(token, ref pos, originCoord, maxCoord, '\0', out coord, out isAbsolute)
            && pos == token.Length;
    }

    /// <summary>Formats a worksheet name (or 3D sheet span) into an Excel-quoted <c>!</c> prefix.</summary>
    public static string FormatSheetPrefix(string sheetName, string? endSheetName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (string.IsNullOrWhiteSpace(endSheetName))
        {
            return NeedsSheetQuoting(sheetName)
                ? $"'{sheetName.Replace("'", "''", StringComparison.Ordinal)}'!"
                : $"{sheetName}!";
        }

        string combined = $"{sheetName}:{endSheetName}";
        bool quoteBoth = NeedsSheetQuoting(sheetName) || NeedsSheetQuoting(endSheetName);
        return quoteBoth
            ? $"'{combined.Replace("'", "''", StringComparison.Ordinal)}'!"
            : $"{combined}!";
    }

    internal static bool TryWriteSheetPrefix(string sheetName, string? endSheetName, Span<char> destination, out int written)
    {
        written = 0;
        if (string.IsNullOrEmpty(sheetName))
        {
            return true;
        }

        bool hasEnd = !string.IsNullOrWhiteSpace(endSheetName);
        bool quote = NeedsSheetQuoting(sheetName.AsSpan()) || (hasEnd && NeedsSheetQuoting(endSheetName.AsSpan()));
        int pos = 0;

        if (quote)
        {
            if (pos >= destination.Length) return false;
            destination[pos++] = '\'';
        }

        if (!TryWriteSheetSpan(sheetName.AsSpan(), quote, destination, ref pos))
        {
            return false;
        }

        if (hasEnd)
        {
            if (pos >= destination.Length) return false;
            destination[pos++] = ':';
            if (!TryWriteSheetSpan(endSheetName.AsSpan(), quote, destination, ref pos))
            {
                return false;
            }
        }

        if (quote)
        {
            if (pos >= destination.Length) return false;
            destination[pos++] = '\'';
        }

        if (pos >= destination.Length) return false;
        destination[pos++] = '!';
        written = pos;
        return true;
    }

    private static bool TryWriteSheetSpan(ReadOnlySpan<char> source, bool escapeSingleQuotes, Span<char> destination, ref int pos)
    {
        if (!escapeSingleQuotes)
        {
            if (source.Length > destination.Length - pos)
            {
                return false;
            }

            source.CopyTo(destination[pos..]);
            pos += source.Length;
            return true;
        }

        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '\'')
            {
                if (2 > destination.Length - pos)
                {
                    return false;
                }

                destination[pos++] = '\'';
                destination[pos++] = '\'';
            }
            else
            {
                if (pos >= destination.Length)
                {
                    return false;
                }

                destination[pos++] = c;
            }
        }

        return true;
    }

    internal static bool NeedsSheetQuoting(string name) => NeedsSheetQuoting(name.AsSpan());

    internal static bool NeedsSheetQuoting(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty) return false;
        if (A1CellAddress.TryParse(name, out _)) return true;
        if (name.Equals("R", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("C", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("FALSE", StringComparison.OrdinalIgnoreCase) ||
            A1CellAddress.TryFromR1C1(name, null, out _))
        {
            return true;
        }

        char first = name[0];
        if (!char.IsLetter(first) && first != '_') return true;

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '.')
            {
                return true;
            }
        }

        return false;
    }
}
