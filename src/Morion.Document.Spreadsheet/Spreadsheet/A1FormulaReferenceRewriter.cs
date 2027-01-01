using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Lexical Excel formula A1 reference extractor and rewriter.
/// Safely skips string literals (<c>"..."</c>), function calls (<c>SUM(...)</c>), numeric scientific constants (<c>1E2</c>),
/// and structured table references while shifting relative/mixed A1 coordinates or emitting <c>#REF!</c> on deleted targets.
/// </summary>
public static partial class A1FormulaReferenceRewriter
{
    private const string RefErrorLiteral = "#REF!";

    /// <summary>Extracts all A1 cell and range references appearing inside an Excel formula.</summary>
    public static IReadOnlyList<A1Range> ExtractReferences(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return Array.Empty<A1Range>();
        }

        var refs = new List<A1Range>();
        ScanAndRewrite(formula, refs, static (token, list) =>
        {
            list.Add(token);
            return null;
        });
        return refs;
    }

    /// <summary>
    /// Shifts all non-<c>$</c> coordinates in <paramref name="formula"/> by (<paramref name="rowDelta"/>, <paramref name="colDelta"/>),
    /// matching Excel copy/fill semantics. Out-of-bounds references become <c>#REF!</c>.
    /// </summary>
    public static string TranslateFormula(string formula, int rowDelta, int colDelta)
    {
        ArgumentNullException.ThrowIfNull(formula);
        if (rowDelta == 0 && colDelta == 0) return formula;

        return ScanAndRewrite(formula, (rowDelta, colDelta), static (range, delta) =>
        {
            if (!TryShiftCopyCoordinate(range.Start, delta.rowDelta, delta.colDelta, range.Kind, out A1CellAddress s) ||
                !TryShiftCopyCoordinate(range.End, delta.rowDelta, delta.colDelta, range.Kind, out A1CellAddress e))
            {
                return RefErrorLiteral;
            }

            if (s == range.Start && e == range.End)
            {
                return null;
            }

            return new A1Range(range.Kind, s, e, range.SheetName, range.EndSheetName).ToA1String();
        });
    }

    /// <summary>Rewrites sheet-qualified A1 references (including 3D sheet spans) when a worksheet is renamed.</summary>
    public static string RenameSheet(string formula, string oldSheetName, string newSheetName)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentException.ThrowIfNullOrWhiteSpace(oldSheetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newSheetName);
        if (string.Equals(oldSheetName, newSheetName, StringComparison.OrdinalIgnoreCase)) return formula;
        if (!formula.Contains('!')) return formula;

        return ScanAndRewrite(
            formula,
            (oldSheetName, newSheetName),
            static (range, names) =>
            {
                bool matchStart = !string.IsNullOrEmpty(range.SheetName) &&
                                  string.Equals(range.SheetName, names.oldSheetName, StringComparison.OrdinalIgnoreCase);
                bool matchEnd = !string.IsNullOrEmpty(range.EndSheetName) &&
                                string.Equals(range.EndSheetName, names.oldSheetName, StringComparison.OrdinalIgnoreCase);
                if (!matchStart && !matchEnd) return null;

                return new A1Range(
                    range.Kind,
                    range.Start,
                    range.End,
                    matchStart ? names.newSheetName : range.SheetName,
                    matchEnd ? names.newSheetName : range.EndSheetName).ToA1String();
            },
            SheetFilterKind.MatchStartOrEndSheet,
            oldSheetName);
    }

    /// <summary>Rewrites sheet-qualified A1 references in a single pass using a case-insensitive sheet rename map.</summary>
    public static string RenameSheets(string formula, IReadOnlyDictionary<string, string> renameMap)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(renameMap);
        if (renameMap.Count == 0 || !formula.Contains('!')) return formula;

        return ScanAndRewrite(formula, renameMap, static (range, map) =>
        {
            string? newStart = TryLookupSheetRename(map, range.SheetName, out string? mappedStart)
                ? mappedStart
                : range.SheetName;
            string? newEnd = TryLookupSheetRename(map, range.EndSheetName, out string? mappedEnd)
                ? mappedEnd
                : range.EndSheetName;

            if (string.Equals(newStart, range.SheetName, StringComparison.Ordinal) &&
                string.Equals(newEnd, range.EndSheetName, StringComparison.Ordinal))
            {
                return null;
            }

            return new A1Range(range.Kind, range.Start, range.End, newStart, newEnd).ToA1String();
        });
    }

    private static bool TryLookupSheetRename(IReadOnlyDictionary<string, string> renameMap, string? sheetName, out string? mapped)
    {
        if (string.IsNullOrEmpty(sheetName))
        {
            mapped = null;
            return false;
        }

        if (renameMap.TryGetValue(sheetName, out mapped))
        {
            return true;
        }

        foreach (KeyValuePair<string, string> kvp in renameMap)
        {
            if (string.Equals(kvp.Key, sheetName, StringComparison.OrdinalIgnoreCase))
            {
                mapped = kvp.Value;
                return true;
            }
        }

        mapped = null;
        return false;
    }

    internal static string RewriteHyperlinkLocation(string location, string oldSheetName, string newSheetName)
    {
        if (string.IsNullOrWhiteSpace(location) ||
            string.IsNullOrWhiteSpace(oldSheetName) ||
            string.IsNullOrWhiteSpace(newSheetName) ||
            !location.Contains('!'))
        {
            return location;
        }

        return RewriteHyperlinkLocationCore(
            location,
            (oldSheetName, newSheetName),
            static (s, names) => string.Equals(s, names.oldSheetName, StringComparison.OrdinalIgnoreCase) ? names.newSheetName : null);
    }

    internal static string RewriteHyperlinkLocation(string location, IReadOnlyDictionary<string, string> renameMap)
    {
        if (string.IsNullOrWhiteSpace(location) || renameMap.Count == 0 || !location.Contains('!'))
        {
            return location;
        }

        return RewriteHyperlinkLocationCore(
            location,
            renameMap,
            static (s, map) => TryLookupSheetRename(map, s, out string? mapped) ? mapped : null);
    }

    private static string RewriteHyperlinkLocationCore<TState>(string location, TState state, Func<string, TState, string?> lookup)
    {
        ReadOnlySpan<char> span = location.AsSpan().Trim();
        bool hasLeadingHash = !span.IsEmpty && span[0] == '#';
        if (hasLeadingHash)
        {
            span = span[1..];
        }

        if (!A1Range.TrySplitSheetPrefix(span, out string? s1, out string? s2, out ReadOnlySpan<char> body) ||
            string.IsNullOrEmpty(s1) ||
            body.IsEmpty)
        {
            return location;
        }

        string? newS1 = lookup(s1, state);
        string? newS2 = !string.IsNullOrEmpty(s2) ? lookup(s2, state) : null;
        if (newS1 is null && newS2 is null)
        {
            return location;
        }

        string prefix = A1Notation.FormatSheetPrefix(newS1 ?? s1, newS2 ?? s2);
        return hasLeadingHash
            ? string.Concat("#", prefix, body)
            : string.Concat(prefix, body);
    }

    internal static string RenameTables(string formula, IReadOnlyDictionary<string, string> tableRenameMap)
    {
        if (string.IsNullOrWhiteSpace(formula) || tableRenameMap.Count == 0 || !formula.Contains('['))
        {
            return formula;
        }

        StringBuilder? sb = null;
        int flushedEnd = 0;
        int i = 0;
        int len = formula.Length;

        while (i < len)
        {
            char c = formula[i];
            if (c == '"')
            {
                i++;
                while (i < len)
                {
                    if (formula[i] == '"')
                    {
                        if (i + 1 < len && formula[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }

            if (c == '\'')
            {
                i++;
                while (i < len)
                {
                    if (formula[i] == '\'')
                    {
                        if (i + 1 < len && formula[i + 1] == '\'') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }

            if (c == '[')
            {
                i++;
                int depth = 1;
                while (i < len && depth > 0)
                {
                    if (formula[i] == '\'' && i + 1 < len) { i += 2; continue; }
                    if (formula[i] == '[') depth++;
                    else if (formula[i] == ']') depth--;
                    i++;
                }
                continue;
            }

            if ((char.IsLetter(c) || c == '_') &&
                (i == 0 || (!IsIdentBoundaryChar(formula[i - 1]) && formula[i - 1] is not ('!' or ']'))))
            {
                int start = i++;
                while (i < len && (char.IsLetterOrDigit(formula[i]) || formula[i] is '_' or '.')) i++;
                if (i < len && formula[i] == '[')
                {
                    string candidate = formula[start..i];
                    if (TryLookupSheetRename(tableRenameMap, candidate, out string? mappedTable) &&
                        !string.IsNullOrEmpty(mappedTable))
                    {
                        sb ??= new StringBuilder(len);
                        if (start > flushedEnd) sb.Append(formula, flushedEnd, start - flushedEnd);
                        sb.Append(mappedTable);
                        flushedEnd = i;
                    }
                }
                continue;
            }

            i++;
        }

        if (sb is null)
        {
            return formula;
        }

        if (len > flushedEnd)
        {
            sb.Append(formula, flushedEnd, len - flushedEnd);
        }

        return sb.ToString();
    }

    /// <summary>Rewrites A1 references in <paramref name="formula"/> when <paramref name="count"/> rows are inserted at <paramref name="insertAtRow1Based"/>.</summary>
    public static string ShiftOnRowInsert(
        string formula,
        int insertAtRow1Based,
        int count = 1,
        string? targetSheetName = null,
        string? formulaSheetName = null)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentOutOfRangeException.ThrowIfLessThan(insertAtRow1Based, 1);
        if (count == 0) return formula;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        return ScanAndRewrite(
            formula,
            (insertAtRow1Based, count, targetSheetName, formulaSheetName),
            static (range, s) =>
            {
                if (!AppliesToSheet(range, s.targetSheetName, s.formulaSheetName)) return null;
                if (range.Kind == A1RangeKind.FullColumn) return null;

                int r1 = range.Start.Row;
                int r2 = range.End.Row;
                if (r2 < s.insertAtRow1Based) return null;

                long newR1 = r1 >= s.insertAtRow1Based ? (long)r1 + s.count : r1;
                long newR2 = r2 >= s.insertAtRow1Based ? (long)r2 + s.count : r2;
                if (newR1 > A1CellAddress.MaxRow || newR2 > A1CellAddress.MaxRow) return RefErrorLiteral;

                return new A1Range(
                    range.Kind,
                    new A1CellAddress((int)newR1, range.Start.Column, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                    new A1CellAddress((int)newR2, range.End.Column, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                    range.SheetName,
                    range.EndSheetName).ToA1String();
            },
            SheetFilterKind.SingleTargetSheet,
            targetSheetName);
    }

    /// <summary>Rewrites A1 references in <paramref name="formula"/> when <paramref name="count"/> rows are deleted at <paramref name="deleteAtRow1Based"/>.</summary>
    public static string ShiftOnRowDelete(
        string formula,
        int deleteAtRow1Based,
        int count = 1,
        string? targetSheetName = null,
        string? formulaSheetName = null)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentOutOfRangeException.ThrowIfLessThan(deleteAtRow1Based, 1);
        if (count == 0) return formula;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        long deleteEnd = (long)deleteAtRow1Based + count - 1;
        return ScanAndRewrite(
            formula,
            (deleteAtRow1Based, deleteEnd, targetSheetName, formulaSheetName),
            static (range, s) =>
            {
                if (!AppliesToSheet(range, s.targetSheetName, s.formulaSheetName)) return null;
                if (range.Kind == A1RangeKind.FullColumn) return null;

                if (!TryShiftAxisAfterDelete(range.Start.Row, range.End.Row, s.deleteAtRow1Based, s.deleteEnd, out int newR1, out int newR2))
                {
                    return RefErrorLiteral;
                }

                if (newR1 == range.Start.Row && newR2 == range.End.Row) return null;

                return new A1Range(
                    range.Kind,
                    new A1CellAddress(newR1, range.Start.Column, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                    new A1CellAddress(newR2, range.End.Column, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                    range.SheetName,
                    range.EndSheetName).ToA1String();
            },
            SheetFilterKind.SingleTargetSheet,
            targetSheetName);
    }

    /// <summary>Rewrites A1 references in <paramref name="formula"/> when <paramref name="count"/> columns are inserted at <paramref name="insertAtCol1Based"/>.</summary>
    public static string ShiftOnColumnInsert(
        string formula,
        int insertAtCol1Based,
        int count = 1,
        string? targetSheetName = null,
        string? formulaSheetName = null)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentOutOfRangeException.ThrowIfLessThan(insertAtCol1Based, 1);
        if (count == 0) return formula;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        return ScanAndRewrite(
            formula,
            (insertAtCol1Based, count, targetSheetName, formulaSheetName),
            static (range, s) =>
            {
                if (!AppliesToSheet(range, s.targetSheetName, s.formulaSheetName)) return null;
                if (range.Kind == A1RangeKind.FullRow) return null;

                int c1 = range.Start.Column;
                int c2 = range.End.Column;
                if (c2 < s.insertAtCol1Based) return null;

                long newC1 = c1 >= s.insertAtCol1Based ? (long)c1 + s.count : c1;
                long newC2 = c2 >= s.insertAtCol1Based ? (long)c2 + s.count : c2;
                if (newC1 > A1CellAddress.MaxColumn || newC2 > A1CellAddress.MaxColumn) return RefErrorLiteral;

                return new A1Range(
                    range.Kind,
                    new A1CellAddress(range.Start.Row, (int)newC1, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                    new A1CellAddress(range.End.Row, (int)newC2, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                    range.SheetName,
                    range.EndSheetName).ToA1String();
            },
            SheetFilterKind.SingleTargetSheet,
            targetSheetName);
    }

    /// <summary>Rewrites A1 references in <paramref name="formula"/> when <paramref name="count"/> columns are deleted at <paramref name="deleteAtCol1Based"/>.</summary>
    public static string ShiftOnColumnDelete(
        string formula,
        int deleteAtCol1Based,
        int count = 1,
        string? targetSheetName = null,
        string? formulaSheetName = null)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentOutOfRangeException.ThrowIfLessThan(deleteAtCol1Based, 1);
        if (count == 0) return formula;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        long deleteEnd = (long)deleteAtCol1Based + count - 1;
        return ScanAndRewrite(
            formula,
            (deleteAtCol1Based, deleteEnd, targetSheetName, formulaSheetName),
            static (range, s) =>
            {
                if (!AppliesToSheet(range, s.targetSheetName, s.formulaSheetName)) return null;
                if (range.Kind == A1RangeKind.FullRow) return null;

                if (!TryShiftAxisAfterDelete(range.Start.Column, range.End.Column, s.deleteAtCol1Based, s.deleteEnd, out int newC1, out int newC2))
                {
                    return RefErrorLiteral;
                }

                if (newC1 == range.Start.Column && newC2 == range.End.Column) return null;

                return new A1Range(
                    range.Kind,
                    new A1CellAddress(range.Start.Row, newC1, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                    new A1CellAddress(range.End.Row, newC2, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                    range.SheetName,
                    range.EndSheetName).ToA1String();
            },
            SheetFilterKind.SingleTargetSheet,
            targetSheetName);
    }

    private static bool TryShiftCopyCoordinate(
        A1CellAddress coord,
        int rowDelta,
        int colDelta,
        A1RangeKind kind,
        out A1CellAddress shifted)
    {
        int rShift = coord.IsAbsoluteRow || kind == A1RangeKind.FullColumn ? 0 : rowDelta;
        int cShift = coord.IsAbsoluteColumn || kind == A1RangeKind.FullRow ? 0 : colDelta;
        return coord.TryOffset(rShift, cShift, out shifted);
    }

    private static bool TryShiftAxisAfterDelete(int start, int end, long delStart, long delEnd, out int newStart, out int newEnd)
    {
        long count = delEnd - delStart + 1;
        if (end < delStart)
        {
            newStart = start;
            newEnd = end;
            return true;
        }

        if (start > delEnd)
        {
            newStart = (int)(start - count);
            newEnd = (int)(end - count);
            return true;
        }

        if (start >= delStart && end <= delEnd)
        {
            newStart = 0;
            newEnd = 0;
            return false;
        }

        long shiftedStart = start < delStart ? start : delStart;
        long shiftedEnd = end <= delEnd ? delStart - 1 : end - count;
        if (shiftedStart < 1 || shiftedEnd < shiftedStart)
        {
            newStart = 0;
            newEnd = 0;
            return false;
        }

        newStart = (int)shiftedStart;
        newEnd = (int)shiftedEnd;
        return true;
    }

    private static bool AppliesToSheet(A1Range range, string? targetSheetName, string? formulaSheetName)
    {
        if (range.Is3D) return false;
        if (string.IsNullOrEmpty(range.SheetName))
        {
            if (formulaSheetName is not null && formulaSheetName.Length == 0)
            {
                return false;
            }

            return string.IsNullOrEmpty(targetSheetName) ||
                   formulaSheetName is null ||
                   string.Equals(targetSheetName, formulaSheetName, StringComparison.OrdinalIgnoreCase);
        }

        return !string.IsNullOrEmpty(targetSheetName) &&
               string.Equals(range.SheetName, targetSheetName, StringComparison.OrdinalIgnoreCase);
    }
}
