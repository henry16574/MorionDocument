using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaParser
{
    private static readonly string[] ExcelErrorLiterals =
    [
        FormulaValue.GettingDataError,
        FormulaValue.BlockedError,
        FormulaValue.ConnectError,
        FormulaValue.UnknownError,
        FormulaValue.DivZeroError,
        FormulaValue.ValueError,
        FormulaValue.SpillError,
        FormulaValue.FieldError,
        FormulaValue.NullError,
        FormulaValue.NameError,
        FormulaValue.CalcError,
        FormulaValue.CircularRefError,
        FormulaValue.RefError,
        FormulaValue.NumError,
        FormulaValue.NotAvailableError
    ];

    /// <summary>
    /// Tokenizes an Excel formula string (with or without a leading <c>'='</c>) into a sequence of <see cref="FormulaToken"/> values.
    /// </summary>
    public static IReadOnlyList<FormulaToken> Tokenize(string formula)
    {
        if (string.IsNullOrEmpty(formula))
        {
            return [new FormulaToken(FormulaTokenKind.End, string.Empty, 0, 0)];
        }

        var tokens = new List<FormulaToken>(16);
        int i = 0;
        int len = formula.Length;
        int braceDepth = 0;

        while (i < len && char.IsWhiteSpace(formula[i])) i++;
        if (i < len && formula[i] == '=') i++;

        while (i < len)
        {
            char c = formula[i];
            if (char.IsWhiteSpace(c))
            {
                int wsStart = i;
                while (i < len && char.IsWhiteSpace(formula[i])) i++;
                if (braceDepth == 0 && i < len && ShouldEmitSpaceIntersection(tokens, formula, i))
                {
                    tokens.Add(new FormulaToken(FormulaTokenKind.Space, " ", wsStart, i - wsStart));
                }
                continue;
            }

            if (c is '"' or '\'')
            {
                int start = i;
                char quote = c;
                i++;
                int contentStart = i;
                StringBuilder? sb = null;
                bool closed = false;
                int contentEnd = i;
                while (i < len)
                {
                    if (formula[i] == quote)
                    {
                        if (i + 1 < len && formula[i + 1] == quote)
                        {
                            sb ??= new StringBuilder(len - contentStart);
                            sb.Append(formula, contentStart, i - contentStart);
                            sb.Append(quote);
                            i += 2;
                            contentStart = i;
                            continue;
                        }
                        contentEnd = i;
                        i++;
                        closed = true;
                        break;
                    }
                    i++;
                }

                string unescaped;
                if (sb is not null)
                {
                    int tailEnd = closed ? contentEnd : i;
                    if (tailEnd > contentStart)
                    {
                        sb.Append(formula, contentStart, tailEnd - contentStart);
                    }
                    unescaped = sb.ToString();
                }
                else
                {
                    int sliceEnd = closed ? contentEnd : i;
                    unescaped = sliceEnd > contentStart ? formula[contentStart..sliceEnd] : string.Empty;
                }

                FormulaTokenKind kind = !closed
                    ? FormulaTokenKind.Unknown
                    : (quote == '"' ? FormulaTokenKind.String : FormulaTokenKind.QuotedIdentifier);
                tokens.Add(new FormulaToken(kind, unescaped, start, i - start));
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

                tokens.Add(new FormulaToken(
                    depth == 0 ? FormulaTokenKind.StructuredRef : FormulaTokenKind.Unknown,
                    formula[start..i],
                    start,
                    i - start));
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < len && char.IsAsciiDigit(formula[i + 1])))
            {
                int start = i;
                while (i < len && char.IsAsciiDigit(formula[i])) i++;
                if (i < len && formula[i] == '.')
                {
                    i++;
                    while (i < len && char.IsAsciiDigit(formula[i])) i++;
                }
                if (i < len && formula[i] is 'e' or 'E')
                {
                    int expPos = i++;
                    if (i < len && formula[i] is '+' or '-') i++;
                    int digits = i;
                    while (i < len && char.IsAsciiDigit(formula[i])) i++;
                    if (i == digits) i = expPos;
                }

                string rawNum = formula[start..i];
                double parsed = double.TryParse(rawNum.AsSpan(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                    ? d
                    : double.NaN;
                tokens.Add(new FormulaToken(FormulaTokenKind.Number, rawNum, start, i - start, parsed));
                continue;
            }

            if (c == '#')
            {
                if (TryMatchErrorLiteral(formula, i, out string errCode, out int errLen))
                {
                    tokens.Add(new FormulaToken(FormulaTokenKind.Error, errCode, i, errLen));
                    i += errLen;
                }
                else
                {
                    tokens.Add(new FormulaToken(FormulaTokenKind.Hash, "#", i, 1));
                    i++;
                }
                continue;
            }

            if (c is '$' or '_' or '\\' || char.IsLetter(c))
            {
                int start = i++;
                while (i < len && (char.IsLetterOrDigit(formula[i]) || formula[i] is '_' or '.' or '$' or '\\'))
                {
                    i++;
                }
                tokens.Add(new FormulaToken(FormulaTokenKind.Identifier, formula[start..i], start, i - start));
                continue;
            }

            if (c == '<' && i + 1 < len && formula[i + 1] == '>')
            {
                tokens.Add(new FormulaToken(FormulaTokenKind.NotEqual, "<>", i, 2));
                i += 2;
                continue;
            }
            if (c == '<' && i + 1 < len && formula[i + 1] == '=')
            {
                tokens.Add(new FormulaToken(FormulaTokenKind.LessEqual, "<=", i, 2));
                i += 2;
                continue;
            }
            if (c == '>' && i + 1 < len && formula[i + 1] == '=')
            {
                tokens.Add(new FormulaToken(FormulaTokenKind.GreaterEqual, ">=", i, 2));
                i += 2;
                continue;
            }

            (FormulaTokenKind single, string? singleText) = c switch
            {
                '+' => (FormulaTokenKind.Plus, "+"),
                '-' => (FormulaTokenKind.Minus, "-"),
                '*' => (FormulaTokenKind.Multiply, "*"),
                '/' => (FormulaTokenKind.Divide, "/"),
                '^' => (FormulaTokenKind.Power, "^"),
                '&' => (FormulaTokenKind.Concat, "&"),
                '%' => (FormulaTokenKind.Percent, "%"),
                '=' => (FormulaTokenKind.Equal, "="),
                '<' => (FormulaTokenKind.Less, "<"),
                '>' => (FormulaTokenKind.Greater, ">"),
                '(' => (FormulaTokenKind.LeftParen, "("),
                ')' => (FormulaTokenKind.RightParen, ")"),
                '{' => (FormulaTokenKind.LeftBrace, "{"),
                '}' => (FormulaTokenKind.RightBrace, "}"),
                ',' => (FormulaTokenKind.Comma, ","),
                ';' => (FormulaTokenKind.Semicolon, ";"),
                ':' => (FormulaTokenKind.Colon, ":"),
                '!' => (FormulaTokenKind.Bang, "!"),
                '@' => (FormulaTokenKind.At, "@"),
                _ => (FormulaTokenKind.Unknown, null)
            };

            if (single == FormulaTokenKind.LeftBrace) braceDepth++;
            else if (single == FormulaTokenKind.RightBrace && braceDepth > 0) braceDepth--;

            tokens.Add(new FormulaToken(single, singleText ?? formula.Substring(i, 1), i, 1));
            i++;
        }

        tokens.Add(new FormulaToken(FormulaTokenKind.End, string.Empty, len, 0));
        return tokens;
    }

    private static bool TryMatchErrorLiteral(string formula, int index, out string canonical, out int matchLen)
    {
        ReadOnlySpan<char> slice = formula.AsSpan(index);
        for (int e = 0; e < ExcelErrorLiterals.Length; e++)
        {
            string lit = ExcelErrorLiterals[e];
            if (slice.Length < lit.Length || !slice.StartsWith(lit.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            char last = lit[^1];
            if (last is not ('!' or '?') && slice.Length > lit.Length)
            {
                char next = slice[lit.Length];
                if (char.IsLetterOrDigit(next) || next == '_') continue;
            }

            canonical = lit;
            matchLen = lit.Length;
            return true;
        }

        canonical = string.Empty;
        matchLen = 0;
        return false;
    }

    private static bool ShouldEmitSpaceIntersection(List<FormulaToken> tokens, string formula, int nextIdx)
    {
        if (tokens.Count == 0) return false;

        FormulaToken prev = tokens[^1];
        bool prevCanEndRef = prev.Kind switch
        {
            FormulaTokenKind.Identifier => !IsBooleanKeyword(prev.Text),
            FormulaTokenKind.QuotedIdentifier => true,
            FormulaTokenKind.StructuredRef => true,
            FormulaTokenKind.RightParen => true,
            FormulaTokenKind.Hash => true,
            FormulaTokenKind.Number => tokens.Count >= 2 && tokens[^2].Kind == FormulaTokenKind.Colon,
            _ => false
        };

        if (!prevCanEndRef) return false;

        char next = formula[nextIdx];
        if (next is '\'' or '[' or '(' or '@') return true;

        if (char.IsAsciiDigit(next))
        {
            int j = nextIdx;
            while (j < formula.Length && char.IsAsciiDigit(formula[j])) j++;
            return j < formula.Length && formula[j] == ':';
        }

        if (next is '$' or '_' or '\\' || char.IsLetter(next))
        {
            int j = nextIdx + 1;
            while (j < formula.Length && (char.IsLetterOrDigit(formula[j]) || formula[j] is '_' or '.' or '$' or '\\')) j++;
            ReadOnlySpan<char> word = formula.AsSpan(nextIdx, j - nextIdx);
            if ((word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) &&
                (j >= formula.Length || formula[j] is not ('(' or '!' or '[')))
            {
                return false;
            }
            return true;
        }

        return false;
    }

    private static bool IsBooleanKeyword(string text) =>
        string.Equals(text, "TRUE", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(text, "FALSE", StringComparison.OrdinalIgnoreCase);

    internal static bool TryParseCellAddressWithFlags(
        ReadOnlySpan<char> text,
        out int row1Based,
        out int col1Based,
        out bool isRowAbs,
        out bool isColAbs)
    {
        row1Based = 0; col1Based = 0; isRowAbs = false; isColAbs = false;
        if (text.IsEmpty) return false;

        int i = 0;
        if (text[i] == '$') { isColAbs = true; i++; }

        int colAcc = 0, colDigits = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is >= 'a' and <= 'z') c = (char)(c - 32);
            if (c is < 'A' or > 'Z') break;
            colAcc = (colAcc * 26) + (c - 'A' + 1);
            colDigits++;
            i++;
        }

        if (colDigits is < 1 or > 3 || colAcc is < 1 or > A1CellAddress.MaxColumn) return false;
        if (i < text.Length && text[i] == '$') { isRowAbs = true; i++; }
        if (i >= text.Length) return false;

        int rowAcc = 0, rowDigits = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is < '0' or > '9') return false;
            rowAcc = (rowAcc * 10) + (c - '0');
            if (rowAcc > A1CellAddress.MaxRow) return false;
            rowDigits++;
            i++;
        }

        if (rowDigits == 0 || rowAcc < 1) return false;
        row1Based = rowAcc;
        col1Based = colAcc;
        return true;
    }

    internal static bool TryParseColumnToken(ReadOnlySpan<char> text, out int col1Based)
    {
        col1Based = 0;
        if (text.IsEmpty) return false;
        if (text[0] == '$') text = text[1..];
        return SpreadsheetRowData.TryParseColumnLetter(text, out col1Based);
    }

    internal static bool TryParseRowToken(FormulaToken token, out int row1Based)
    {
        row1Based = 0;
        if (token.Kind == FormulaTokenKind.Number)
        {
            ReadOnlySpan<char> s = token.Text.AsSpan();
            if (s.IndexOfAny('.', 'e', 'E') >= 0) return false;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out row1Based) &&
                   row1Based is >= 1 and <= A1CellAddress.MaxRow;
        }

        if (token.Kind == FormulaTokenKind.Identifier && token.Text.Length >= 2 && token.Text[0] == '$')
        {
            ReadOnlySpan<char> s = token.Text.AsSpan(1);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out row1Based) &&
                   row1Based is >= 1 and <= A1CellAddress.MaxRow;
        }

        return false;
    }

    private static FormulaStructuredReferenceExpression ParseStructuredReference(string? tableName, string rawSpec)
    {
        ReadOnlySpan<char> inner = rawSpec.AsSpan();
        if (inner.Length >= 2 && inner[0] == '[' && inner[^1] == ']') inner = inner[1..^1].Trim();
        if (inner.IsEmpty)
            return new FormulaStructuredReferenceExpression(tableName, rawSpec, null, null, StructuredRefScope.DefaultData);

        if (inner[0] == '@')
        {
            ReadOnlySpan<char> rest = inner[1..].Trim();
            if (rest.IsEmpty)
                return new FormulaStructuredReferenceExpression(tableName, rawSpec, null, null, StructuredRefScope.ThisRow);

            (string? cs, string? ce) = ParseStructuredColumnRange(rest);
            return new FormulaStructuredReferenceExpression(tableName, rawSpec, cs, ce, StructuredRefScope.ThisRow);
        }

        if (TryParseScopeKeyword(inner, out StructuredRefScope directScope))
            return new FormulaStructuredReferenceExpression(tableName, rawSpec, null, null, directScope);

        List<string> parts = SplitTopLevelStructuredParts(inner);
        if (parts.Count == 1 && !inner.StartsWith('['))
            return new FormulaStructuredReferenceExpression(tableName, rawSpec, UnescapeStructuredName(inner), null, StructuredRefScope.DefaultData);

        bool sawHeaders = false, sawData = false, sawTotals = false, sawAll = false, sawThisRow = false;
        string? colStart = null, colEnd = null;
        for (int p = 0; p < parts.Count; p++)
        {
            ReadOnlySpan<char> part = parts[p].AsSpan().Trim();
            ReadOnlySpan<char> unwrapped = UnwrapSingleBrackets(part);
            if (TryParseScopeKeyword(unwrapped, out StructuredRefScope parsedScope))
            {
                switch (parsedScope)
                {
                    case StructuredRefScope.Headers: sawHeaders = true; break;
                    case StructuredRefScope.Data: sawData = true; break;
                    case StructuredRefScope.Totals: sawTotals = true; break;
                    case StructuredRefScope.All: sawAll = true; break;
                    case StructuredRefScope.ThisRow: sawThisRow = true; break;
                }
            }
            else if (!part.IsEmpty)
            {
                (colStart, colEnd) = ParseStructuredColumnRange(part);
            }
        }

        StructuredRefScope scope;
        if (sawThisRow)
        {
            scope = (sawHeaders || sawData || sawTotals || sawAll) ? StructuredRefScope.Invalid : StructuredRefScope.ThisRow;
        }
        else if (sawAll || (sawHeaders && sawData && sawTotals))
        {
            scope = StructuredRefScope.All;
        }
        else if (sawHeaders && sawTotals)
        {
            scope = StructuredRefScope.Invalid;
        }
        else if (sawHeaders && sawData)
        {
            scope = StructuredRefScope.HeadersAndData;
        }
        else if (sawData && sawTotals)
        {
            scope = StructuredRefScope.DataAndTotals;
        }
        else if (sawHeaders)
        {
            scope = StructuredRefScope.Headers;
        }
        else if (sawTotals)
        {
            scope = StructuredRefScope.Totals;
        }
        else if (sawData)
        {
            scope = StructuredRefScope.Data;
        }
        else
        {
            scope = StructuredRefScope.DefaultData;
        }

        return new FormulaStructuredReferenceExpression(tableName, rawSpec, colStart, colEnd, scope);
    }

    private static (string? ColStart, string? ColEnd) ParseStructuredColumnRange(ReadOnlySpan<char> spec)
    {
        int depth = 0, colonIdx = -1;
        for (int i = 0; i < spec.Length; i++)
        {
            if (spec[i] == '\'' && i + 1 < spec.Length) { i++; continue; }
            if (spec[i] == '[') depth++;
            else if (spec[i] == ']' && depth > 0) depth--;
            else if (spec[i] == ':' && depth == 0) { colonIdx = i; break; }
        }

        if (colonIdx > 0)
        {
            string start = UnescapeStructuredName(UnwrapSingleBrackets(spec[..colonIdx].Trim()));
            string end = UnescapeStructuredName(UnwrapSingleBrackets(spec[(colonIdx + 1)..].Trim()));
            return (start, end);
        }

        return (UnescapeStructuredName(UnwrapSingleBrackets(spec.Trim())), null);
    }

    private static List<string> SplitTopLevelStructuredParts(ReadOnlySpan<char> inner)
    {
        var list = new List<string>(2);
        int depth = 0, start = 0;
        for (int i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\'' && i + 1 < inner.Length) { i++; continue; }
            if (inner[i] == '[') depth++;
            else if (inner[i] == ']' && depth > 0) depth--;
            else if (inner[i] == ',' && depth == 0) { list.Add(inner[start..i].Trim().ToString()); start = i + 1; }
        }

        list.Add(inner[start..].Trim().ToString());
        return list;
    }

    private static ReadOnlySpan<char> UnwrapSingleBrackets(ReadOnlySpan<char> span) =>
        span.Length >= 2 && span[0] == '[' && span[^1] == ']' ? span[1..^1] : span;

    private static bool TryParseScopeKeyword(ReadOnlySpan<char> text, out StructuredRefScope scope)
    {
        if (text.Equals("#Headers", StringComparison.OrdinalIgnoreCase)) { scope = StructuredRefScope.Headers; return true; }
        if (text.Equals("#Data", StringComparison.OrdinalIgnoreCase)) { scope = StructuredRefScope.Data; return true; }
        if (text.Equals("#Totals", StringComparison.OrdinalIgnoreCase)) { scope = StructuredRefScope.Totals; return true; }
        if (text.Equals("#All", StringComparison.OrdinalIgnoreCase)) { scope = StructuredRefScope.All; return true; }
        if (text.Equals("#This Row", StringComparison.OrdinalIgnoreCase)) { scope = StructuredRefScope.ThisRow; return true; }
        scope = StructuredRefScope.DefaultData;
        return false;
    }

    private static string UnescapeStructuredName(ReadOnlySpan<char> raw)
    {
        if (!raw.Contains('\'')) return raw.ToString();
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\'' && i + 1 < raw.Length) sb.Append(raw[++i]);
            else sb.Append(raw[i]);
        }
        return sb.ToString();
    }
}
