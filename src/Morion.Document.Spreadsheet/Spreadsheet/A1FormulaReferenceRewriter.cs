using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Lexical Excel formula A1 reference extractor and rewriter.
/// Safely skips string literals (<c>"..."</c>), function calls (<c>SUM(...)</c>), numeric scientific constants (<c>1E2</c>),
/// and structured table references while shifting relative/mixed A1 coordinates or emitting <c>#REF!</c> on deleted targets.
/// </summary>
public static class A1FormulaReferenceRewriter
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
        ScanAndRewrite(formula, token =>
        {
            refs.Add(token);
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

        return ScanAndRewrite(formula, range =>
        {
            if (!TryShiftCopyCoordinate(range.Start, rowDelta, colDelta, range.Kind, out A1CellAddress s) ||
                !TryShiftCopyCoordinate(range.End, rowDelta, colDelta, range.Kind, out A1CellAddress e))
            {
                return RefErrorLiteral;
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

        return ScanAndRewrite(formula, range =>
        {
            bool matchStart = !string.IsNullOrEmpty(range.SheetName) &&
                              string.Equals(range.SheetName, oldSheetName, StringComparison.OrdinalIgnoreCase);
            bool matchEnd = !string.IsNullOrEmpty(range.EndSheetName) &&
                            string.Equals(range.EndSheetName, oldSheetName, StringComparison.OrdinalIgnoreCase);
            if (!matchStart && !matchEnd) return null;

            return new A1Range(
                range.Kind,
                range.Start,
                range.End,
                matchStart ? newSheetName : range.SheetName,
                matchEnd ? newSheetName : range.EndSheetName).ToA1String();
        });
    }

    /// <summary>Rewrites sheet-qualified A1 references in a single pass using a case-insensitive sheet rename map.</summary>
    public static string RenameSheets(string formula, IReadOnlyDictionary<string, string> renameMap)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(renameMap);
        if (renameMap.Count == 0) return formula;

        return ScanAndRewrite(formula, range =>
        {
            string? newStart = TryLookupSheetRename(renameMap, range.SheetName, out string? mappedStart)
                ? mappedStart
                : range.SheetName;
            string? newEnd = TryLookupSheetRename(renameMap, range.EndSheetName, out string? mappedEnd)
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
            string.IsNullOrWhiteSpace(newSheetName))
        {
            return location;
        }

        return RewriteHyperlinkLocationCore(
            location,
            s => string.Equals(s, oldSheetName, StringComparison.OrdinalIgnoreCase) ? newSheetName : null);
    }

    internal static string RewriteHyperlinkLocation(string location, IReadOnlyDictionary<string, string> renameMap)
    {
        if (string.IsNullOrWhiteSpace(location) || renameMap.Count == 0)
        {
            return location;
        }

        return RewriteHyperlinkLocationCore(
            location,
            s => TryLookupSheetRename(renameMap, s, out string? mapped) ? mapped : null);
    }

    private static string RewriteHyperlinkLocationCore(string location, Func<string, string?> lookup)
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

        string? newS1 = lookup(s1);
        string? newS2 = !string.IsNullOrEmpty(s2) ? lookup(s2) : null;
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
        if (string.IsNullOrWhiteSpace(formula) || tableRenameMap.Count == 0)
        {
            return formula;
        }

        var sb = new StringBuilder(formula.Length);
        int i = 0;
        int len = formula.Length;

        while (i < len)
        {
            char c = formula[i];
            if (c == '"')
            {
                int start = i++;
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
                sb.Append(formula, start, i - start);
                continue;
            }

            if (c == '\'')
            {
                int start = i++;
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
                sb.Append(formula, start, i - start);
                continue;
            }

            if (c == '[')
            {
                int start = i++;
                int depth = 1;
                while (i < len && depth > 0)
                {
                    if (formula[i] == '\'' && i + 1 < len) { i += 2; continue; }
                    if (formula[i] == '[') depth++;
                    else if (formula[i] == ']') depth--;
                    i++;
                }
                sb.Append(formula, start, i - start);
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
                        sb.Append(mappedTable);
                        continue;
                    }
                }

                sb.Append(formula, start, i - start);
                continue;
            }

            sb.Append(c);
            i++;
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

        return ScanAndRewrite(formula, range =>
        {
            if (!AppliesToSheet(range, targetSheetName, formulaSheetName)) return null;
            if (range.Kind == A1RangeKind.FullColumn) return null;

            int r1 = range.Start.Row;
            int r2 = range.End.Row;
            if (r2 < insertAtRow1Based) return null;

            long newR1 = r1 >= insertAtRow1Based ? (long)r1 + count : r1;
            long newR2 = r2 >= insertAtRow1Based ? (long)r2 + count : r2;
            if (newR1 > A1CellAddress.MaxRow || newR2 > A1CellAddress.MaxRow) return RefErrorLiteral;

            return new A1Range(
                range.Kind,
                new A1CellAddress((int)newR1, range.Start.Column, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                new A1CellAddress((int)newR2, range.End.Column, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                range.SheetName,
                range.EndSheetName).ToA1String();
        });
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
        return ScanAndRewrite(formula, range =>
        {
            if (!AppliesToSheet(range, targetSheetName, formulaSheetName)) return null;
            if (range.Kind == A1RangeKind.FullColumn) return null;

            if (!TryShiftAxisAfterDelete(range.Start.Row, range.End.Row, deleteAtRow1Based, deleteEnd, out int newR1, out int newR2))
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
        });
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

        return ScanAndRewrite(formula, range =>
        {
            if (!AppliesToSheet(range, targetSheetName, formulaSheetName)) return null;
            if (range.Kind == A1RangeKind.FullRow) return null;

            int c1 = range.Start.Column;
            int c2 = range.End.Column;
            if (c2 < insertAtCol1Based) return null;

            long newC1 = c1 >= insertAtCol1Based ? (long)c1 + count : c1;
            long newC2 = c2 >= insertAtCol1Based ? (long)c2 + count : c2;
            if (newC1 > A1CellAddress.MaxColumn || newC2 > A1CellAddress.MaxColumn) return RefErrorLiteral;

            return new A1Range(
                range.Kind,
                new A1CellAddress(range.Start.Row, (int)newC1, range.Start.IsAbsoluteRow, range.Start.IsAbsoluteColumn),
                new A1CellAddress(range.End.Row, (int)newC2, range.End.IsAbsoluteRow, range.End.IsAbsoluteColumn),
                range.SheetName,
                range.EndSheetName).ToA1String();
        });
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
        return ScanAndRewrite(formula, range =>
        {
            if (!AppliesToSheet(range, targetSheetName, formulaSheetName)) return null;
            if (range.Kind == A1RangeKind.FullRow) return null;

            if (!TryShiftAxisAfterDelete(range.Start.Column, range.End.Column, deleteAtCol1Based, deleteEnd, out int newC1, out int newC2))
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
        });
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

    private static string ScanAndRewrite(string formula, Func<A1Range, string?> rewriter)
    {
        var sb = new StringBuilder(formula.Length);
        int i = 0;
        int len = formula.Length;

        while (i < len)
        {
            char c = formula[i];

            if (c == '"')
            {
                int start = i++;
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
                sb.Append(formula, start, i - start);
                continue;
            }

            if (c == '[')
            {
                int start = i++;
                int depth = 1;
                while (i < len && depth > 0)
                {
                    if (formula[i] == '\'' && i + 1 < len)
                    {
                        i += 2;
                        continue;
                    }
                    if (formula[i] == '[') depth++;
                    else if (formula[i] == ']') depth--;
                    i++;
                }

                // External workbook prefix such as [1]Sheet1!A1:B2, [1]Sheet1:Sheet3!A1, or [1]Table1[Col].
                if (start == 0 || (!IsIdentBoundaryChar(formula[start - 1]) && formula[start - 1] != ']'))
                {
                    if (i < len && (char.IsLetter(formula[i]) || formula[i] == '_'))
                    {
                        while (i < len && (char.IsLetterOrDigit(formula[i]) || formula[i] is '_' or '.')) i++;
                        if (i < len && formula[i] == ':')
                        {
                            int afterColon = i + 1;
                            while (afterColon < len && (char.IsLetterOrDigit(formula[afterColon]) || formula[afterColon] is '_' or '.')) afterColon++;
                            if (afterColon < len && formula[afterColon] == '!') i = afterColon;
                        }
                        if (i < len && formula[i] == '!')
                        {
                            i++;
                            if (i < len && TryScanA1Atom(formula, ref i, out A1AtomKind extAtomKind))
                            {
                                TryAdvanceRightRangeAtom(formula, ref i, extAtomKind);
                            }
                            else
                            {
                                while (i < len && (char.IsLetterOrDigit(formula[i]) || formula[i] is '_' or '.' or '$')) i++;
                            }
                        }
                    }
                }

                sb.Append(formula, start, i - start);
                continue;
            }

            if (c == '#')
            {
                int start = i++;
                while (i < len && (char.IsAsciiLetter(formula[i]) || formula[i] is '/' or '0' or '!' or '?'))
                {
                    char ch = formula[i++];
                    if (ch is '!' or '?') break;
                }
                sb.Append(formula, start, i - start);
                continue;
            }

            if (c == '\'' && (i == 0 || !IsIdentBoundaryChar(formula[i - 1])))
            {
                if (TryConsumePrefixedReference(formula, i, out int tokenEnd, out A1Range sheetRange))
                {
                    sb.Append(rewriter(sheetRange) ?? formula[i..tokenEnd]);
                    i = tokenEnd;
                    continue;
                }

                int qStart = i++;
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
                sb.Append(formula, qStart, i - qStart);
                continue;
            }

            if ((char.IsAsciiDigit(c) || c == '.') && (i == 0 || !IsIdentBoundaryChar(formula[i - 1])))
            {
                int start = i;
                while (i < len && char.IsAsciiDigit(formula[i])) i++;
                bool sawDot = false;
                if (i < len && formula[i] == '.')
                {
                    sawDot = true;
                    i++;
                    while (i < len && char.IsAsciiDigit(formula[i])) i++;
                }

                // Pure integer rows may form a full-row range like 2:10 when not decimal.
                if (!sawDot && i < len && formula[i] == ':' && i + 1 < len && (char.IsAsciiDigit(formula[i + 1]) || formula[i + 1] == '$'))
                {
                    if (TryConsumeFullRowOrRange(formula, start, out int rangeEnd, out A1Range rowRange))
                    {
                        sb.Append(rewriter(rowRange) ?? formula[start..rangeEnd]);
                        i = rangeEnd;
                        continue;
                    }
                }

                if (i < len && formula[i] is 'e' or 'E')
                {
                    int exp = i++;
                    if (i < len && formula[i] is '+' or '-') i++;
                    int dStart = i;
                    while (i < len && char.IsAsciiDigit(formula[i])) i++;
                    if (i == dStart) i = exp;
                }

                sb.Append(formula, start, i - start);
                continue;
            }

            if ((c == '$' || char.IsLetterOrDigit(c) || c == '_') && (i == 0 || !IsIdentBoundaryChar(formula[i - 1])))
            {
                if (TryConsumeUnquotedSheetOrA1Reference(formula, i, out int tokenEnd, out A1Range refRange))
                {
                    sb.Append(rewriter(refRange) ?? formula[i..tokenEnd]);
                    i = tokenEnd;
                    continue;
                }

                int identStart = i++;
                while (i < len && IsIdentBodyChar(formula[i])) i++;
                sb.Append(formula, identStart, i - identStart);
                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    private static bool TryConsumePrefixedReference(string formula, int start, out int endPos, out A1Range range)
    {
        range = default;
        endPos = start;
        int i = start;
        int len = formula.Length;

        if (!TryAdvanceQuotedSheetSegment(formula, ref i))
        {
            return false;
        }

        if (i < len && formula[i] == ':')
        {
            int afterColon = i + 1;
            if (afterColon < len && formula[afterColon] == '\'')
            {
                if (!TryAdvanceQuotedSheetSegment(formula, ref afterColon))
                {
                    return false;
                }
                i = afterColon;
            }
            else
            {
                int nameStart = afterColon;
                while (afterColon < len && (char.IsLetterOrDigit(formula[afterColon]) || formula[afterColon] is '_' or '.'))
                {
                    afterColon++;
                }
                if (afterColon == nameStart)
                {
                    return false;
                }
                i = afterColon;
            }
        }

        while (i < len && formula[i] == ' ') i++;
        if (i >= len || formula[i] != '!')
        {
            return false;
        }

        return TryConsumeRangeBody(formula, start, i + 1, out endPos, out range);
    }

    private static bool TryAdvanceQuotedSheetSegment(string formula, ref int pos)
    {
        int len = formula.Length;
        if (pos >= len || formula[pos] != '\'')
        {
            return false;
        }

        int i = pos + 1;
        while (i < len)
        {
            if (formula[i] == '\'')
            {
                if (i + 1 < len && formula[i + 1] == '\'')
                {
                    i += 2;
                    continue;
                }

                pos = i + 1;
                return true;
            }
            i++;
        }

        return false;
    }

    private static bool TryConsumeUnquotedSheetOrA1Reference(string formula, int start, out int endPos, out A1Range range)
    {
        range = default;
        endPos = start;
        int len = formula.Length;

        // Check for unquoted sheet prefix (including 3D Sheet1:Sheet3!Ref or Sheet1:'Sheet 3'!Ref).
        int scan = start;
        while (scan < len && (char.IsLetterOrDigit(formula[scan]) || formula[scan] is '_' or '.'))
        {
            scan++;
        }

        if (scan > start && scan < len && formula[scan] == ':')
        {
            int afterColon = scan + 1;
            if (afterColon < len && formula[afterColon] == '\'')
            {
                if (TryAdvanceQuotedSheetSegment(formula, ref afterColon) &&
                    afterColon < len &&
                    formula[afterColon] == '!')
                {
                    scan = afterColon;
                }
            }
            else
            {
                int secondStart = afterColon;
                while (afterColon < len && (char.IsLetterOrDigit(formula[afterColon]) || formula[afterColon] is '_' or '.'))
                {
                    afterColon++;
                }
                if (afterColon > secondStart && afterColon < len && formula[afterColon] == '!')
                {
                    scan = afterColon;
                }
            }
        }

        if (scan > start && scan < len && formula[scan] == '!')
        {
            return TryConsumeRangeBody(formula, start, scan + 1, out endPos, out range);
        }

        // Otherwise check direct A1 cell or A1:A1 / Col:Col range without sheet prefix.
        return TryConsumeRangeBody(formula, start, start, out endPos, out range);
    }

    private static bool TryConsumeFullRowOrRange(string formula, int start, out int endPos, out A1Range range)
    {
        endPos = start;
        range = default;
        int i = start;
        int len = formula.Length;
        while (i < len && char.IsAsciiDigit(formula[i])) i++;
        if (i >= len || formula[i] != ':') return false;
        i++;
        if (i < len && formula[i] == '$') i++;
        int rStart = i;
        while (i < len && char.IsAsciiDigit(formula[i])) i++;
        if (i == rStart || (i < len && IsIdentBodyChar(formula[i]))) return false;

        if (!A1Range.TryParse(formula.AsSpan(start, i - start), out range)) return false;
        endPos = i;
        return true;
    }

    private static bool TryConsumeRangeBody(string formula, int fullStart, int bodyStart, out int endPos, out A1Range range)
    {
        endPos = fullStart;
        range = default;
        int len = formula.Length;
        int i = bodyStart;

        if (!TryScanA1Atom(formula, ref i, out A1AtomKind leftKind))
        {
            return false;
        }

        TryAdvanceRightRangeAtom(formula, ref i, leftKind);

        // Skip function invocations like SUM( or LOG10(.
        int ws = i;
        while (ws < len && formula[ws] == ' ') ws++;
        if (ws < len && formula[ws] == '(')
        {
            return false;
        }

        if (i < len)
        {
            char nextCh = formula[i];
            if (nextCh == '.')
            {
                int dotScan = i;
                while (dotScan < len && formula[dotScan] == '.')
                {
                    dotScan++;
                    if (dotScan < len && formula[dotScan] == '[') break;
                    while (dotScan < len && (char.IsLetterOrDigit(formula[dotScan]) || formula[dotScan] == '_')) dotScan++;
                }

                if (dotScan == i + 1 && (dotScan >= len || formula[dotScan] != '['))
                {
                    return false;
                }

                int afterDotWs = dotScan;
                while (afterDotWs < len && formula[afterDotWs] == ' ') afterDotWs++;
                if ((afterDotWs < len && formula[afterDotWs] == '(') ||
                    (dotScan < len && dotScan > i + 1 &&
                     (formula[dotScan] == '!' || (formula[dotScan] == '[' && formula[dotScan - 1] != '.'))))
                {
                    return false;
                }
            }
            else if (IsIdentBodyChar(nextCh) || nextCh is '!' or '[')
            {
                return false;
            }
        }

        if (!A1Range.TryParse(formula.AsSpan(fullStart, i - fullStart), out range))
        {
            return false;
        }

        endPos = i;
        return true;
    }

    private enum A1AtomKind : byte
    {
        Cell = 0,
        Column = 1,
        Row = 2
    }

    private static bool TryAdvanceRightRangeAtom(string formula, ref int pos, A1AtomKind leftKind)
    {
        int len = formula.Length;
        if (pos >= len || formula[pos] != ':') return false;

        int afterColon = pos + 1;
        if (!TryScanA1Atom(formula, ref afterColon, out A1AtomKind rightKind) || rightKind != leftKind)
        {
            return false;
        }

        ReadOnlySpan<char> rightToken = formula.AsSpan(pos + 1, afterColon - (pos + 1));
        if (!IsValidA1AtomToken(rightToken, rightKind))
        {
            return false;
        }

        if (afterColon < len)
        {
            char next = formula[afterColon];
            if (IsIdentBodyChar(next) || next is '!' or '[' or '(')
            {
                return false;
            }

            if (next == ' ')
            {
                int ws = afterColon + 1;
                while (ws < len && formula[ws] == ' ') ws++;
                if (ws < len && formula[ws] == '(')
                {
                    return false;
                }
            }
        }

        pos = afterColon;
        return true;
    }

    private static bool IsValidA1AtomToken(ReadOnlySpan<char> token, A1AtomKind kind)
    {
        switch (kind)
        {
            case A1AtomKind.Cell:
                return A1CellAddress.TryParse(token, out _);
            case A1AtomKind.Column:
                ReadOnlySpan<char> colSpan = token.Length > 0 && token[0] == '$' ? token[1..] : token;
                return A1Notation.TryColumnNameToIndex(colSpan, out _);
            case A1AtomKind.Row:
                ReadOnlySpan<char> rowSpan = token.Length > 0 && token[0] == '$' ? token[1..] : token;
                return int.TryParse(rowSpan, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int row) &&
                       row >= 1 && row <= A1CellAddress.MaxRow;
            default:
                return false;
        }
    }

    private static bool TryScanA1Atom(string formula, ref int pos, out A1AtomKind kind)
    {
        kind = default;
        int len = formula.Length;
        int i = pos;
        if (i >= len) return false;

        if (formula[i] == '$') i++;
        int lettersStart = i;
        while (i < len && char.IsAsciiLetter(formula[i])) i++;
        int lettersLen = i - lettersStart;

        if (lettersLen > 0)
        {
            if (lettersLen > 3) return false;
            int beforeRowDollar = i;
            if (i < len && formula[i] == '$') i++;
            int digitsStart = i;
            while (i < len && char.IsAsciiDigit(formula[i])) i++;
            if (i == digitsStart)
            {
                i = beforeRowDollar;
                // Allow Column atom (letters only, e.g. A:C) only when adjacent to ':'.
                if ((i >= len || formula[i] != ':') && (pos == 0 || formula[pos - 1] != ':'))
                {
                    return false;
                }

                kind = A1AtomKind.Column;
                pos = i;
                return true;
            }

            kind = A1AtomKind.Cell;
            pos = i;
            return true;
        }

        // Row token (digits only, e.g. $2:$10)
        int dStart = i;
        while (i < len && char.IsAsciiDigit(formula[i])) i++;
        if (i == dStart) return false;

        kind = A1AtomKind.Row;
        pos = i;
        return true;
    }

    private static bool IsIdentBoundaryChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '.';

    private static bool IsIdentBodyChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '.' or '$';
}
