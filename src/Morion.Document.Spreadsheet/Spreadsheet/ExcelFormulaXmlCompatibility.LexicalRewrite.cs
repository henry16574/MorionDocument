using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

public static partial class ExcelFormulaXmlCompatibility
{
    private static string RewriteFunctionPrefixesOnly(
        string formula,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        ReadOnlySpan<char> span = formula.AsSpan();
        var sb = new StringBuilder(formula.Length + 24);
        int lastCopied = 0;
        int i = 0;

        while (i < span.Length)
        {
            char c = span[i];
            if (c == '"') { i = SkipStringLiteral(span, i); continue; }
            if (c == '\'') { i = SkipQuotedSheetName(span, i); continue; }
            if (c == '[') { i = SkipBracketedSegment(span, i); continue; }

            if (IsIdentifierStart(c))
            {
                int start = i;
                i++;
                while (i < span.Length && IsIdentifierPart(span[i])) i++;

                int nextNonSpace = SkipSpaces(span, i);
                if (nextNonSpace < span.Length && span[nextNonSpace] == '(' && !IsPrecededByMemberOrSheet(span, start))
                {
                    ReadOnlySpan<char> ident = span[start..i];
                    if (!HasKnownXmlPrefix(ident))
                    {
                        string? prefix = xlwsLookup.Contains(ident)
                            ? "_xlfn._xlws."
                            : (xlfnLookup.Contains(ident) ? "_xlfn." : null);
                        if (prefix is not null)
                        {
                            sb.Append(span[lastCopied..start]);
                            sb.Append(prefix);
                            sb.Append(ident);
                            lastCopied = i;
                        }
                    }
                }

                continue;
            }

            i++;
        }

        if (lastCopied == 0)
        {
            return formula;
        }

        sb.Append(span[lastCopied..]);
        return sb.ToString();
    }

    private static string RewriteWithLexicalParams(
        string formula,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        ReadOnlySpan<char> span = formula.AsSpan();
        var sb = new StringBuilder(formula.Length + 48);
        var scopeStack = new List<HashSet<string>>(4);
        RewriteSlice(span, 0, span.Length, sb, scopeStack, xlwsLookup, xlfnLookup);
        string rewritten = sb.ToString();
        return string.Equals(rewritten, formula, StringComparison.Ordinal) ? formula : rewritten;
    }

    private static void RewriteSlice(
        ReadOnlySpan<char> span,
        int startIndex,
        int endIndex,
        StringBuilder sb,
        List<HashSet<string>> scopeStack,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        int i = startIndex;
        while (i < endIndex)
        {
            char c = span[i];
            if (c == '"')
            {
                int next = Math.Min(endIndex, SkipStringLiteral(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if (c == '\'')
            {
                int next = Math.Min(endIndex, SkipQuotedSheetName(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if (c == '[')
            {
                int next = Math.Min(endIndex, SkipBracketedSegment(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if ((c == '$' || IsIdentifierStart(c)) &&
                TryMatchColumnRange(span, i, endIndex, out int colRangeEnd))
            {
                sb.Append(span[i..colRangeEnd]);
                i = colRangeEnd;
                continue;
            }

            if (IsIdentifierStart(c))
            {
                int identStart = i;
                i++;
                while (i < endIndex && IsIdentifierPart(span[i])) i++;
                ReadOnlySpan<char> ident = span[identStart..i];

                int nextNonSpace = SkipSpaces(span[..endIndex], i);
                bool isCall = nextNonSpace < endIndex && span[nextNonSpace] == '(';
                bool precededByMemberOrSheet = IsPrecededByMemberOrSheet(span, identStart);

                if (isCall && !precededByMemberOrSheet)
                {
                    ReadOnlySpan<char> bare = StripKnownXmlPrefixes(ident);
                    bool isLet = bare.Equals("LET", StringComparison.OrdinalIgnoreCase);
                    bool isLambda = bare.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase);
                    if ((isLet || isLambda) && TryFindMatchingCloseParen(span, nextNonSpace, endIndex, out int closeParen))
                    {
                        if (!HasKnownXmlPrefix(ident))
                        {
                            sb.Append("_xlfn.");
                        }

                        sb.Append(ident);
                        sb.Append(span[i..(nextNonSpace + 1)]);
                        RewriteLetOrLambdaArgs(span, nextNonSpace + 1, closeParen, isLet, sb, scopeStack, xlwsLookup, xlfnLookup);
                        sb.Append(')');
                        i = closeParen + 1;
                        continue;
                    }

                    if (!HasKnownXmlPrefix(ident))
                    {
                        if (IsInLexicalScope(ident, scopeStack))
                        {
                            sb.Append("_xlpm.");
                            sb.Append(ident);
                            continue;
                        }

                        if (xlwsLookup.Contains(ident))
                        {
                            sb.Append("_xlfn._xlws.");
                            sb.Append(ident);
                            continue;
                        }

                        if (xlfnLookup.Contains(ident))
                        {
                            sb.Append("_xlfn.");
                            sb.Append(ident);
                            continue;
                        }
                    }

                    sb.Append(ident);
                    continue;
                }

                if (!precededByMemberOrSheet &&
                    !IsFollowedBySheetOrTable(span, nextNonSpace, endIndex) &&
                    !HasKnownXmlPrefix(ident) &&
                    IsInLexicalScope(ident, scopeStack))
                {
                    sb.Append("_xlpm.");
                }

                sb.Append(ident);
                continue;
            }

            sb.Append(c);
            i++;
        }
    }

    private static bool TryMatchColumnRange(ReadOnlySpan<char> span, int start, int endIndex, out int rangeEnd)
    {
        rangeEnd = start;
        if (start > 0 && span[start - 1] == '.')
        {
            return false;
        }

        int p = start;
        if (p < endIndex && span[p] == '$') p++;
        int leftStart = p;
        while (p < endIndex && char.IsAsciiLetter(span[p])) p++;
        int leftLen = p - leftStart;
        if (leftLen is < 1 or > 3 || p >= endIndex || span[p] != ':')
        {
            return false;
        }

        if (!A1Notation.TryColumnNameToIndex(span[leftStart..p], out _))
        {
            return false;
        }

        p++;
        if (p < endIndex && span[p] == '$') p++;
        int rightStart = p;
        while (p < endIndex && char.IsAsciiLetter(span[p])) p++;
        int rightLen = p - rightStart;
        if (rightLen is < 1 or > 3)
        {
            return false;
        }

        if (!A1Notation.TryColumnNameToIndex(span[rightStart..p], out _))
        {
            return false;
        }

        if (p < endIndex && (IsIdentifierPart(span[p]) || span[p] == '$'))
        {
            return false;
        }

        int after = SkipSpaces(span[..endIndex], p);
        if (after < endIndex && span[after] is '(' or '!' or '[')
        {
            return false;
        }

        rangeEnd = p;
        return true;
    }

    private static bool IsFollowedBySheetOrTable(ReadOnlySpan<char> span, int nextNonSpace, int endIndex)
    {
        if (nextNonSpace >= endIndex) return false;
        char ch = span[nextNonSpace];
        if (ch is '!' or '[') return true;
        if (ch == ':')
        {
            int j = SkipSpaces(span[..endIndex], nextNonSpace + 1);
            if (j < endIndex)
            {
                if (span[j] == '\'') j = Math.Min(endIndex, SkipQuotedSheetName(span, j));
                else if (IsIdentifierStart(span[j])) { j++; while (j < endIndex && IsIdentifierPart(span[j])) j++; }
                j = SkipSpaces(span[..endIndex], j);
                if (j < endIndex && span[j] == '!') return true;
            }
        }
        return false;
    }

    private static void RewriteLetOrLambdaArgs(
        ReadOnlySpan<char> span,
        int argsStart,
        int argsEnd,
        bool isLet,
        StringBuilder sb,
        List<HashSet<string>> scopeStack,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        List<(int Start, int End)> argRanges = SplitTopLevelArgs(span, argsStart, argsEnd);
        var localScope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        scopeStack.Add(localScope);
        try
        {
            string? pendingLetParam = null;
            for (int a = 0; a < argRanges.Count; a++)
            {
                if (a > 0) sb.Append(',');
                (int aStart, int aEnd) = argRanges[a];
                bool isParamDecl = isLet
                    ? (a % 2 == 0 && a + 1 < argRanges.Count)
                    : (a + 1 < argRanges.Count);

                if (isParamDecl)
                {
                    int trimStart = aStart;
                    while (trimStart < aEnd && char.IsWhiteSpace(span[trimStart])) trimStart++;
                    int trimEnd = aEnd;
                    while (trimEnd > trimStart && char.IsWhiteSpace(span[trimEnd - 1])) trimEnd--;
                    ReadOnlySpan<char> paramTok = span[trimStart..trimEnd];
                    if (paramTok.Length > 0 && IsValidSimpleParamToken(paramTok))
                    {
                        sb.Append(span[aStart..trimStart]);
                        ReadOnlySpan<char> bareParam = StripKnownXmlPrefixes(paramTok);
                        if (isLet) pendingLetParam = bareParam.ToString();
                        else localScope.Add(bareParam.ToString());
                        if (!paramTok.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append("_xlpm.");
                        }

                        sb.Append(paramTok);
                        sb.Append(span[trimEnd..aEnd]);
                        continue;
                    }
                }

                RewriteSlice(span, aStart, aEnd, sb, scopeStack, xlwsLookup, xlfnLookup);
                if (isLet && pendingLetParam is not null)
                {
                    localScope.Add(pendingLetParam);
                    pendingLetParam = null;
                }
            }
        }
        finally
        {
            scopeStack.RemoveAt(scopeStack.Count - 1);
        }
    }

    private static List<(int Start, int End)> SplitTopLevelArgs(ReadOnlySpan<char> span, int start, int end)
    {
        var result = new List<(int Start, int End)>(4);
        int parenDepth = 0;
        int braceDepth = 0;
        int segStart = start;
        int i = start;
        while (i < end)
        {
            char c = span[i];
            if (c == '"') { i = Math.Min(end, SkipStringLiteral(span, i)); continue; }
            if (c == '\'') { i = Math.Min(end, SkipQuotedSheetName(span, i)); continue; }
            if (c == '[') { i = Math.Min(end, SkipBracketedSegment(span, i)); continue; }

            if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '{') braceDepth++;
            else if (c == '}' && braceDepth > 0) braceDepth--;
            else if (c == ',' && parenDepth == 0 && braceDepth == 0)
            {
                result.Add((segStart, i));
                segStart = i + 1;
            }

            i++;
        }

        result.Add((segStart, end));
        return result;
    }

    private static bool TryFindMatchingCloseParen(ReadOnlySpan<char> span, int openParenIndex, int limit, out int closeParenIndex)
    {
        int depth = 0;
        int i = openParenIndex;
        while (i < limit)
        {
            char c = span[i];
            if (c == '"') { i = Math.Min(limit, SkipStringLiteral(span, i)); continue; }
            if (c == '\'') { i = Math.Min(limit, SkipQuotedSheetName(span, i)); continue; }
            if (c == '[') { i = Math.Min(limit, SkipBracketedSegment(span, i)); continue; }

            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    closeParenIndex = i;
                    return true;
                }
            }

            i++;
        }

        closeParenIndex = -1;
        return false;
    }

    private static bool IsInLexicalScope(ReadOnlySpan<char> ident, List<HashSet<string>> scopeStack)
    {
        if (scopeStack.Count == 0) return false;
        string name = ident.ToString();
        for (int i = scopeStack.Count - 1; i >= 0; i--)
        {
            if (scopeStack[i].Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidSimpleParamToken(ReadOnlySpan<char> tok)
    {
        if (tok.IsEmpty || !IsIdentifierStart(tok[0])) return false;
        for (int i = 1; i < tok.Length; i++)
        {
            if (!IsIdentifierPart(tok[i])) return false;
        }
        return true;
    }

    private static bool HasKnownXmlPrefix(ReadOnlySpan<char> ident) =>
        ident.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase) ||
        ident.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase) ||
        ident.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase);

    private static ReadOnlySpan<char> StripKnownXmlPrefixes(ReadOnlySpan<char> ident)
    {
        while (true)
        {
            if (ident.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else if (ident.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else if (ident.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else break;
        }

        return ident;
    }

    private static bool IsPrecededByMemberOrSheet(ReadOnlySpan<char> span, int start) =>
        start > 0 && (span[start - 1] == '!' || span[start - 1] == '.');

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

    private static int SkipSpaces(ReadOnlySpan<char> span, int index)
    {
        while (index < span.Length && span[index] == ' ') index++;
        return index;
    }

    private static int SkipStringLiteral(ReadOnlySpan<char> span, int index) =>
        SkipDoubledDelimited(span, index, '"');

    private static int SkipQuotedSheetName(ReadOnlySpan<char> span, int index) =>
        SkipDoubledDelimited(span, index, '\'');

    private static int SkipDoubledDelimited(ReadOnlySpan<char> span, int index, char delimiter)
    {
        index++;
        while (index < span.Length)
        {
            if (span[index] == delimiter)
            {
                if (index + 1 < span.Length && span[index + 1] == delimiter) { index += 2; continue; }
                return index + 1;
            }
            index++;
        }
        return span.Length;
    }

    private static int SkipBracketedSegment(ReadOnlySpan<char> span, int index)
    {
        int depth = 0;
        while (index < span.Length)
        {
            char ch = span[index];
            if (ch == '\'' && index + 1 < span.Length)
            {
                index += 2;
                continue;
            }
            if (ch == '[') depth++;
            else if (ch == ']')
            {
                depth--;
                if (depth == 0) return index + 1;
            }
            index++;
        }
        return span.Length;
    }
}
