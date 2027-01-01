using System;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

public static partial class A1FormulaReferenceRewriter
{
    private enum SheetFilterKind : byte
    {
        None = 0,
        SingleTargetSheet = 1,
        MatchStartOrEndSheet = 2
    }

    private enum A1AtomKind : byte
    {
        Cell = 0,
        Column = 1,
        Row = 2
    }

    private static string ScanAndRewrite<TState>(
        string formula,
        TState state,
        Func<A1Range, TState, string?> rewriter,
        SheetFilterKind filterKind = SheetFilterKind.None,
        string? filterSheetName = null)
    {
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
                continue;
            }

            if (c == '#')
            {
                i++;
                while (i < len && (char.IsAsciiLetter(formula[i]) || formula[i] is '/' or '0' or '!' or '?'))
                {
                    char ch = formula[i++];
                    if (ch is '!' or '?') break;
                }
                continue;
            }

            if (c == '\'' && (i == 0 || !IsIdentBoundaryChar(formula[i - 1])))
            {
                if (TryConsumePrefixedReference(formula, i, filterKind, filterSheetName, out int tokenEnd, out A1Range sheetRange, out bool skipped))
                {
                    if (!skipped)
                    {
                        string? replacement = rewriter(sheetRange, state);
                        if (replacement is not null)
                        {
                            sb ??= new StringBuilder(len);
                            if (i > flushedEnd) sb.Append(formula, flushedEnd, i - flushedEnd);
                            sb.Append(replacement);
                            flushedEnd = tokenEnd;
                        }
                    }
                    i = tokenEnd;
                    continue;
                }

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
                    if (TryConsumeFullRowOrRange(formula, start, filterKind, out int rangeEnd, out A1Range rowRange, out bool skipped))
                    {
                        if (!skipped)
                        {
                            string? replacement = rewriter(rowRange, state);
                            if (replacement is not null)
                            {
                                sb ??= new StringBuilder(len);
                                if (start > flushedEnd) sb.Append(formula, flushedEnd, start - flushedEnd);
                                sb.Append(replacement);
                                flushedEnd = rangeEnd;
                            }
                        }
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
                continue;
            }

            if ((c == '$' || char.IsLetterOrDigit(c) || c == '_') && (i == 0 || !IsIdentBoundaryChar(formula[i - 1])))
            {
                if (TryConsumeUnquotedSheetOrA1Reference(formula, i, filterKind, filterSheetName, out int tokenEnd, out A1Range refRange, out bool skipped))
                {
                    if (!skipped)
                    {
                        string? replacement = rewriter(refRange, state);
                        if (replacement is not null)
                        {
                            sb ??= new StringBuilder(len);
                            if (i > flushedEnd) sb.Append(formula, flushedEnd, i - flushedEnd);
                            sb.Append(replacement);
                            flushedEnd = tokenEnd;
                        }
                    }
                    i = tokenEnd;
                    continue;
                }

                i++;
                while (i < len && IsIdentBodyChar(formula[i])) i++;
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

    private static bool TryConsumePrefixedReference(
        string formula,
        int start,
        SheetFilterKind filterKind,
        string? filterSheetName,
        out int endPos,
        out A1Range range,
        out bool skippedByFilter)
    {
        range = default;
        endPos = start;
        skippedByFilter = false;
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

        return TryConsumeRangeBody(formula, start, i + 1, filterKind, filterSheetName, out endPos, out range, out skippedByFilter);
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

    private static bool TryConsumeUnquotedSheetOrA1Reference(
        string formula,
        int start,
        SheetFilterKind filterKind,
        string? filterSheetName,
        out int endPos,
        out A1Range range,
        out bool skippedByFilter)
    {
        range = default;
        endPos = start;
        skippedByFilter = false;
        int len = formula.Length;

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
            return TryConsumeRangeBody(formula, start, scan + 1, filterKind, filterSheetName, out endPos, out range, out skippedByFilter);
        }

        return TryConsumeRangeBody(formula, start, start, filterKind, filterSheetName, out endPos, out range, out skippedByFilter);
    }

    private static bool TryConsumeFullRowOrRange(
        string formula,
        int start,
        SheetFilterKind filterKind,
        out int endPos,
        out A1Range range,
        out bool skippedByFilter)
    {
        endPos = start;
        range = default;
        skippedByFilter = false;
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
        if (filterKind == SheetFilterKind.MatchStartOrEndSheet)
        {
            skippedByFilter = true;
        }
        endPos = i;
        return true;
    }

    private static bool TryConsumeRangeBody(
        string formula,
        int fullStart,
        int bodyStart,
        SheetFilterKind filterKind,
        string? filterSheetName,
        out int endPos,
        out A1Range range,
        out bool skippedByFilter)
    {
        endPos = fullStart;
        range = default;
        skippedByFilter = false;
        int len = formula.Length;
        int i = bodyStart;

        if (!TryScanA1Atom(formula, ref i, out A1AtomKind leftKind))
        {
            return false;
        }

        TryAdvanceRightRangeAtom(formula, ref i, leftKind);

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

        if (filterKind == SheetFilterKind.SingleTargetSheet && fullStart < bodyStart)
        {
            ReadOnlySpan<char> rawPrefix = formula.AsSpan(fullStart, bodyStart - 1 - fullStart);
            if (!SheetPrefixMatchesSingleSheet(rawPrefix, filterSheetName))
            {
                if (!A1Range.TryParse(formula.AsSpan(bodyStart, i - bodyStart), out _))
                {
                    return false;
                }

                endPos = i;
                skippedByFilter = true;
                return true;
            }
        }
        else if (filterKind == SheetFilterKind.MatchStartOrEndSheet)
        {
            if (fullStart == bodyStart)
            {
                if (!A1Range.TryParse(formula.AsSpan(bodyStart, i - bodyStart), out _))
                {
                    return false;
                }

                endPos = i;
                skippedByFilter = true;
                return true;
            }

            ReadOnlySpan<char> rawPrefix = formula.AsSpan(fullStart, bodyStart - 1 - fullStart);
            if (!SheetPrefixMentionsSheet(rawPrefix, filterSheetName))
            {
                if (!A1Range.TryParse(formula.AsSpan(bodyStart, i - bodyStart), out _))
                {
                    return false;
                }

                endPos = i;
                skippedByFilter = true;
                return true;
            }
        }

        if (!A1Range.TryParse(formula.AsSpan(fullStart, i - fullStart), out range))
        {
            return false;
        }

        endPos = i;
        return true;
    }

    private static bool SheetPrefixMatchesSingleSheet(ReadOnlySpan<char> prefixBeforeBang, string? targetSheetName)
    {
        if (string.IsNullOrEmpty(targetSheetName))
        {
            return false;
        }

        while (!prefixBeforeBang.IsEmpty && prefixBeforeBang[^1] == ' ')
        {
            prefixBeforeBang = prefixBeforeBang[..^1];
        }

        if (!TryReadSheetSegment(prefixBeforeBang, out ReadOnlySpan<char> seg1, out bool q1, out ReadOnlySpan<char> rest) ||
            !rest.IsEmpty ||
            (q1 && seg1.Contains(':')))
        {
            return false;
        }

        return SegmentEqualsSheetName(seg1, q1, targetSheetName.AsSpan());
    }

    private static bool SheetPrefixMentionsSheet(ReadOnlySpan<char> prefixBeforeBang, string? targetSheetName)
    {
        if (string.IsNullOrEmpty(targetSheetName))
        {
            return false;
        }

        while (!prefixBeforeBang.IsEmpty && prefixBeforeBang[^1] == ' ')
        {
            prefixBeforeBang = prefixBeforeBang[..^1];
        }

        if (!TryReadSheetSegment(prefixBeforeBang, out ReadOnlySpan<char> seg1, out bool q1, out ReadOnlySpan<char> rest))
        {
            return false;
        }

        ReadOnlySpan<char> target = targetSheetName.AsSpan();
        if (rest.IsEmpty)
        {
            if (q1)
            {
                int colonIdx = seg1.IndexOf(':');
                if (colonIdx > 0 && colonIdx < seg1.Length - 1)
                {
                    return SegmentEqualsSheetName(seg1[..colonIdx], isQuoted: true, target) ||
                           SegmentEqualsSheetName(seg1[(colonIdx + 1)..], isQuoted: true, target);
                }
            }

            return SegmentEqualsSheetName(seg1, q1, target);
        }

        if (rest[0] != ':' ||
            !TryReadSheetSegment(rest[1..], out ReadOnlySpan<char> seg2, out bool q2, out ReadOnlySpan<char> rest2) ||
            !rest2.IsEmpty)
        {
            return false;
        }

        return SegmentEqualsSheetName(seg1, q1, target) || SegmentEqualsSheetName(seg2, q2, target);
    }

    private static bool TryReadSheetSegment(
        ReadOnlySpan<char> span,
        out ReadOnlySpan<char> segmentRaw,
        out bool isQuoted,
        out ReadOnlySpan<char> rest)
    {
        segmentRaw = default;
        isQuoted = false;
        rest = default;
        if (span.IsEmpty)
        {
            return false;
        }

        if (span[0] == '\'')
        {
            int i = 1;
            while (i < span.Length)
            {
                if (span[i] == '\'')
                {
                    if (i + 1 < span.Length && span[i + 1] == '\'')
                    {
                        i += 2;
                        continue;
                    }

                    segmentRaw = span[1..i];
                    isQuoted = true;
                    rest = span[(i + 1)..];
                    return !segmentRaw.IsEmpty;
                }
                i++;
            }

            return false;
        }

        int end = 0;
        while (end < span.Length && (char.IsLetterOrDigit(span[end]) || span[end] is '_' or '.'))
        {
            end++;
        }

        if (end == 0)
        {
            return false;
        }

        segmentRaw = span[..end];
        isQuoted = false;
        rest = span[end..];
        return true;
    }

    private static bool SegmentEqualsSheetName(ReadOnlySpan<char> segmentRaw, bool isQuoted, ReadOnlySpan<char> target)
    {
        if (!isQuoted)
        {
            return segmentRaw.Equals(target, StringComparison.OrdinalIgnoreCase);
        }

        int p = 0;
        int t = 0;
        while (p < segmentRaw.Length)
        {
            char ch = segmentRaw[p];
            if (ch == '\'')
            {
                if (p + 1 >= segmentRaw.Length || segmentRaw[p + 1] != '\'')
                {
                    return false;
                }
                p += 2;
            }
            else
            {
                p++;
            }

            if (t >= target.Length)
            {
                return false;
            }

            if (ch != target[t] && char.ToUpperInvariant(ch) != char.ToUpperInvariant(target[t]))
            {
                return false;
            }
            t++;
        }

        return t == target.Length;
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
                return int.TryParse(rowSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int row) &&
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
