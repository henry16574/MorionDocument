using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Pure BCL Excel formula lexer and recursive-descent AST parser supporting full Excel 365 syntax,
/// operator precedence, 3D sheet ranges, full column/row references, 2D array literals, structured table
/// references, spill ranges (<c>#</c>), implicit intersection (<c>@</c>), <c>_xlfn.</c> prefixes, and lambda invocation.
/// </summary>
public static partial class SpreadsheetFormulaParser
{
    /// <summary>
    /// Normalizes an Excel function or parameter name by stripping OpenXML future-function prefixes
    /// (<c>_xlfn._xlws.</c>, <c>_xlfn._xlpm.</c>, <c>_xlfn.</c>, <c>_xlws.</c>, <c>_xlpm.</c>) and converting to uppercase.
    /// </summary>
    public static string NormalizeFunctionName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        ReadOnlySpan<char> span = rawName.AsSpan().Trim();
        while (true)
        {
            if (span.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase)) span = span[6..];
            else if (span.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase)) span = span[6..];
            else if (span.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase)) span = span[6..];
            else break;
        }

        bool alreadyUpperAscii = true;
        for (int i = 0; i < span.Length; i++)
        {
            char ch = span[i];
            if (ch is >= 'a' and <= 'z' || ch > 0x7F)
            {
                alreadyUpperAscii = false;
                break;
            }
        }

        if (alreadyUpperAscii)
        {
            return span.Length == rawName.Length ? rawName : span.ToString();
        }

        if (span.Length <= 64)
        {
            Span<char> upperBuf = stackalloc char[span.Length];
            int written = span.ToUpperInvariant(upperBuf);
            if (written == span.Length)
            {
                return new string(upperBuf);
            }
        }

        return span.ToString().ToUpperInvariant();
    }

    /// <summary>
    /// Parses an Excel formula string into an immutable AST (<see cref="FormulaParseResult"/>).
    /// </summary>
    public static FormulaParseResult Parse(string formula)
    {
        IReadOnlyList<FormulaToken> tokens = Tokenize(formula ?? string.Empty);
        if (tokens.Count == 1 && tokens[0].Kind == FormulaTokenKind.End)
        {
            return new FormulaParseResult(true, new FormulaLiteralExpression(FormulaValue.Empty), tokens, null, -1);
        }

        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == FormulaTokenKind.Unknown)
            {
                return new FormulaParseResult(
                    false,
                    null,
                    tokens,
                    $"Unexpected or malformed token '{tokens[i].Text}' at position {tokens[i].Start}.",
                    tokens[i].Start);
            }
        }

        var parser = new RecursiveDescentParser(tokens);
        FormulaExpression? root = parser.ParseRoot();
        if (parser.ErrorMessage is not null || root is null)
        {
            return new FormulaParseResult(false, null, tokens, parser.ErrorMessage ?? "Invalid formula syntax.", parser.ErrorPosition);
        }

        return new FormulaParseResult(true, root, tokens, null, -1);
    }

    private sealed class RecursiveDescentParser
    {
        private const int MaxRecursionDepth = 128;
        private readonly IReadOnlyList<FormulaToken> _tokens;
        private int _pos;
        private int _depth;

        public RecursiveDescentParser(IReadOnlyList<FormulaToken> tokens) => _tokens = tokens;

        public string? ErrorMessage { get; private set; }
        public int ErrorPosition { get; private set; } = -1;

        private FormulaToken Current => _tokens[_pos];
        private FormulaToken Peek(int offset) => _pos + offset < _tokens.Count ? _tokens[_pos + offset] : _tokens[^1];
        private FormulaToken Advance() => _pos < _tokens.Count - 1 ? _tokens[_pos++] : _tokens[^1];

        private void SetError(string message, int position)
        {
            if (ErrorMessage is null)
            {
                ErrorMessage = message;
                ErrorPosition = position;
            }
        }

        private bool EnterDepth()
        {
            if (++_depth > MaxRecursionDepth)
            {
                SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                return false;
            }
            return true;
        }

        private void ExitDepth() => _depth--;

        public FormulaExpression? ParseRoot()
        {
            FormulaExpression expr = ParseComparison();
            if (ErrorMessage is null && Current.Kind != FormulaTokenKind.End)
            {
                SetError($"Unexpected token '{Current.Text}' at position {Current.Start}.", Current.Start);
            }
            return expr;
        }

        private FormulaExpression ParseComparison()
        {
            if (!EnterDepth()) return new FormulaErrorExpression(FormulaValue.ValueError);
            try
            {
                FormulaExpression left = ParseConcat();
                while (ErrorMessage is null && Current.Kind is FormulaTokenKind.Equal or FormulaTokenKind.NotEqual
                       or FormulaTokenKind.Less or FormulaTokenKind.LessEqual
                       or FormulaTokenKind.Greater or FormulaTokenKind.GreaterEqual)
                {
                    FormulaBinaryOperator op = Advance().Kind switch
                    {
                        FormulaTokenKind.Equal => FormulaBinaryOperator.Equal,
                        FormulaTokenKind.NotEqual => FormulaBinaryOperator.NotEqual,
                        FormulaTokenKind.Less => FormulaBinaryOperator.Less,
                        FormulaTokenKind.LessEqual => FormulaBinaryOperator.LessEqual,
                        FormulaTokenKind.Greater => FormulaBinaryOperator.Greater,
                        _ => FormulaBinaryOperator.GreaterEqual
                    };
                    left = new FormulaBinaryExpression(op, left, ParseConcat());
                }
                return left;
            }
            finally
            {
                ExitDepth();
            }
        }

        private FormulaExpression ParseConcat()
        {
            FormulaExpression left = ParseAddSub();
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Concat)
            {
                Advance();
                left = new FormulaBinaryExpression(FormulaBinaryOperator.Concat, left, ParseAddSub());
            }
            return left;
        }

        private FormulaExpression ParseAddSub()
        {
            FormulaExpression left = ParseMulDiv();
            while (ErrorMessage is null && Current.Kind is FormulaTokenKind.Plus or FormulaTokenKind.Minus)
            {
                FormulaBinaryOperator op = Advance().Kind == FormulaTokenKind.Plus
                    ? FormulaBinaryOperator.Add
                    : FormulaBinaryOperator.Subtract;
                left = new FormulaBinaryExpression(op, left, ParseMulDiv());
            }
            return left;
        }

        private FormulaExpression ParseMulDiv()
        {
            FormulaExpression left = ParsePower();
            while (ErrorMessage is null && Current.Kind is FormulaTokenKind.Multiply or FormulaTokenKind.Divide)
            {
                FormulaBinaryOperator op = Advance().Kind == FormulaTokenKind.Multiply
                    ? FormulaBinaryOperator.Multiply
                    : FormulaBinaryOperator.Divide;
                left = new FormulaBinaryExpression(op, left, ParsePower());
            }
            return left;
        }

        private FormulaExpression ParsePower()
        {
            FormulaExpression left = ParseUnary();
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Power)
            {
                Advance();
                left = new FormulaBinaryExpression(FormulaBinaryOperator.Power, left, ParseUnary());
            }
            return left;
        }

        private FormulaExpression ParseUnary()
        {
            if (Current.Kind is FormulaTokenKind.Plus or FormulaTokenKind.Minus)
            {
                if (!EnterDepth()) return new FormulaErrorExpression(FormulaValue.ValueError);
                try
                {
                    FormulaUnaryOperator op = Advance().Kind == FormulaTokenKind.Plus
                        ? FormulaUnaryOperator.Plus
                        : FormulaUnaryOperator.Minus;
                    return new FormulaUnaryExpression(op, ParseUnary());
                }
                finally
                {
                    ExitDepth();
                }
            }

            return ParsePercent();
        }

        private FormulaExpression ParsePercent()
        {
            FormulaExpression expr = ParseImplicitIntersection();
            int chain = 0;
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Percent)
            {
                if (++chain > MaxRecursionDepth)
                {
                    SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                    return new FormulaErrorExpression(FormulaValue.ValueError);
                }
                Advance();
                expr = new FormulaUnaryExpression(FormulaUnaryOperator.Percent, expr);
            }
            return expr;
        }

        private FormulaExpression ParseImplicitIntersection()
        {
            if (Current.Kind == FormulaTokenKind.At)
            {
                if (!EnterDepth()) return new FormulaErrorExpression(FormulaValue.ValueError);
                try
                {
                    Advance();
                    return new FormulaImplicitIntersectionExpression(ParseImplicitIntersection());
                }
                finally
                {
                    ExitDepth();
                }
            }

            return ParseIntersection();
        }

        private FormulaExpression ParseIntersection()
        {
            FormulaExpression left = ParseRange();
            int chain = 0;
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Space)
            {
                if (++chain > MaxRecursionDepth)
                {
                    SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                    return new FormulaErrorExpression(FormulaValue.ValueError);
                }
                Advance();
                FormulaExpression right = ParseRange();
                left = new FormulaBinaryExpression(FormulaBinaryOperator.Intersection, left, right);
            }
            return left;
        }

        private FormulaExpression ParseRange()
        {
            FormulaExpression left = ParsePostfix();
            int chain = 0;
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Colon)
            {
                if (++chain > MaxRecursionDepth)
                {
                    SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                    return new FormulaErrorExpression(FormulaValue.ValueError);
                }
                Advance();
                FormulaExpression right = ParsePostfix();
                if (left is FormulaCellReferenceExpression lc &&
                    right is FormulaCellReferenceExpression rc &&
                    (rc.StartSheet is null ||
                     (lc.EndSheet is null && rc.EndSheet is null &&
                      string.Equals(lc.StartSheet, rc.StartSheet, StringComparison.OrdinalIgnoreCase))))
                {
                    left = new FormulaRangeReferenceExpression(
                        lc.StartSheet,
                        lc.EndSheet,
                        Math.Min(lc.Row1Based, rc.Row1Based),
                        Math.Min(lc.Column1Based, rc.Column1Based),
                        Math.Max(lc.Row1Based, rc.Row1Based),
                        Math.Max(lc.Column1Based, rc.Column1Based));
                }
                else
                {
                    left = new FormulaBinaryExpression(FormulaBinaryOperator.Range, left, right);
                }
            }
            return left;
        }

        private FormulaExpression ParsePostfix()
        {
            FormulaExpression expr = ParsePrimary();
            int chain = 0;
            while (ErrorMessage is null)
            {
                if (Current.Kind == FormulaTokenKind.Hash)
                {
                    if (++chain > MaxRecursionDepth)
                    {
                        SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                        return new FormulaErrorExpression(FormulaValue.ValueError);
                    }
                    Advance();
                    expr = new FormulaSpillRangeExpression(expr);
                }
                else if (Current.Kind == FormulaTokenKind.LeftParen)
                {
                    if (++chain > MaxRecursionDepth)
                    {
                        SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                        return new FormulaErrorExpression(FormulaValue.ValueError);
                    }
                    List<FormulaExpression> args = ParseArgumentList();
                    expr = new FormulaInvokeExpression(expr, args);
                }
                else
                {
                    break;
                }
            }
            return expr;
        }

        private FormulaExpression ParsePrimary()
        {
            FormulaToken tok = Current;
            switch (tok.Kind)
            {
                case FormulaTokenKind.Number:
                    if (Peek(1).Kind == FormulaTokenKind.Colon &&
                        TryParseRowToken(tok, out int rStart) &&
                        TryParseRowToken(Peek(2), out int rEnd))
                    {
                        Advance(); Advance(); Advance();
                        return new FormulaRangeReferenceExpression(
                            null, null,
                            Math.Min(rStart, rEnd), 1,
                            Math.Max(rStart, rEnd), A1CellAddress.MaxColumn,
                            IsFullColumn: false, IsFullRow: true);
                    }
                    Advance();
                    return new FormulaLiteralExpression(FormulaValue.FromNumber(tok.NumberValue));

                case FormulaTokenKind.String:
                    Advance();
                    return new FormulaLiteralExpression(FormulaValue.FromText(tok.Text));

                case FormulaTokenKind.Error:
                    Advance();
                    return new FormulaErrorExpression(tok.Text);

                case FormulaTokenKind.LeftParen:
                    return ParseParenthesizedOrUnion();

                case FormulaTokenKind.LeftBrace:
                    return ParseArrayLiteral();

                case FormulaTokenKind.StructuredRef:
                    if (Peek(1).Kind == FormulaTokenKind.Identifier &&
                        Peek(2).Kind == FormulaTokenKind.Colon &&
                        Peek(3).Kind is FormulaTokenKind.Identifier or FormulaTokenKind.QuotedIdentifier &&
                        Peek(4).Kind == FormulaTokenKind.Bang)
                    {
                        string extPrefix = Advance().Text;
                        string startSheet = extPrefix + Advance().Text;
                        Advance();
                        string endSheet = Advance().Text;
                        Advance();
                        return ParseSheetQualifiedTarget(startSheet, endSheet);
                    }
                    if (Peek(1).Kind == FormulaTokenKind.Identifier && Peek(2).Kind == FormulaTokenKind.Bang)
                    {
                        string extPrefix = Advance().Text;
                        string sheetName = extPrefix + Advance().Text;
                        Advance();
                        return ParseSheetQualifiedTarget(sheetName, null);
                    }
                    if (Peek(1).Kind == FormulaTokenKind.Bang)
                    {
                        string extWorkbookPrefix = Advance().Text;
                        Advance();
                        return ParseSheetQualifiedTarget(extWorkbookPrefix, null);
                    }
                    Advance();
                    return ParseStructuredReference(null, tok.Text);

                case FormulaTokenKind.QuotedIdentifier:
                    return ParseQuotedSheetOr3D();

                case FormulaTokenKind.Identifier:
                    return ParseIdentifierPrimary();

                default:
                    SetError($"Unexpected token '{tok.Text}' at position {tok.Start}.", tok.Start);
                    return new FormulaErrorExpression(FormulaValue.ValueError);
            }
        }

        private FormulaExpression ParseParenthesizedOrUnion()
        {
            FormulaToken open = Advance();
            if (Current.Kind == FormulaTokenKind.RightParen)
            {
                SetError("Empty parentheses '()' are not valid.", open.Start);
                Advance();
                return new FormulaErrorExpression(FormulaValue.ValueError);
            }

            FormulaExpression first = ParseComparison();
            if (Current.Kind != FormulaTokenKind.Comma)
            {
                if (Current.Kind == FormulaTokenKind.RightParen) Advance();
                else SetError($"Expected ')' at position {Current.Start}.", Current.Start);
                return first;
            }

            var areas = new List<FormulaExpression> { first };
            while (Current.Kind == FormulaTokenKind.Comma)
            {
                Advance();
                areas.Add(ParseComparison());
            }

            if (Current.Kind == FormulaTokenKind.RightParen) Advance();
            else SetError($"Expected ')' to close union at position {Current.Start}.", Current.Start);

            return new FormulaUnionExpression(areas);
        }

        private FormulaExpression ParseArrayLiteral()
        {
            FormulaToken open = Advance();
            if (Current.Kind == FormulaTokenKind.RightBrace)
            {
                Advance();
                SetError("Empty array constant '{}' is not valid.", open.Start);
                return new FormulaErrorExpression(FormulaValue.CalcError);
            }

            var rows = new List<IReadOnlyList<FormulaExpression>>();
            int expectedCols = -1;

            while (true)
            {
                var row = new List<FormulaExpression>();
                while (true)
                {
                    row.Add(ParseArrayElement());
                    if (Current.Kind == FormulaTokenKind.Comma) { Advance(); continue; }
                    break;
                }

                if (expectedCols < 0) expectedCols = row.Count;
                else if (row.Count != expectedCols)
                    SetError("Array literal rows must have the same number of columns.", Current.Start);

                rows.Add(row);
                if (Current.Kind == FormulaTokenKind.Semicolon) { Advance(); continue; }
                break;
            }

            if (Current.Kind == FormulaTokenKind.RightBrace) Advance();
            else SetError($"Expected '}}' to close array literal at position {Current.Start}.", Current.Start);

            return new FormulaArrayLiteralExpression(rows);
        }

        private FormulaExpression ParseArrayElement()
        {
            if (Current.Kind is FormulaTokenKind.Plus or FormulaTokenKind.Minus)
            {
                if (!EnterDepth()) return new FormulaErrorExpression(FormulaValue.ValueError);
                try
                {
                    FormulaUnaryOperator op = Advance().Kind == FormulaTokenKind.Plus
                        ? FormulaUnaryOperator.Plus
                        : FormulaUnaryOperator.Minus;
                    return new FormulaUnaryExpression(op, ParseArrayElement());
                }
                finally
                {
                    ExitDepth();
                }
            }

            FormulaToken tok = Current;
            FormulaExpression elem = tok.Kind switch
            {
                FormulaTokenKind.Number => ConsumeLiteral(FormulaValue.FromNumber(tok.NumberValue)),
                FormulaTokenKind.String => ConsumeLiteral(FormulaValue.FromText(tok.Text)),
                FormulaTokenKind.Error => ConsumeError(tok.Text),
                FormulaTokenKind.Identifier when string.Equals(tok.Text, "TRUE", StringComparison.OrdinalIgnoreCase)
                    => ConsumeLiteral(FormulaValue.FromBoolean(true)),
                FormulaTokenKind.Identifier when string.Equals(tok.Text, "FALSE", StringComparison.OrdinalIgnoreCase)
                    => ConsumeLiteral(FormulaValue.FromBoolean(false)),
                _ => InvalidArrayElement(tok)
            };

            int pctChain = 0;
            while (ErrorMessage is null && Current.Kind == FormulaTokenKind.Percent)
            {
                if (++pctChain > MaxRecursionDepth)
                {
                    SetError($"Formula nesting depth exceeds maximum allowed limit ({MaxRecursionDepth}).", Current.Start);
                    return new FormulaErrorExpression(FormulaValue.ValueError);
                }
                Advance();
                elem = new FormulaUnaryExpression(FormulaUnaryOperator.Percent, elem);
            }

            return elem;
        }

        private FormulaLiteralExpression ConsumeLiteral(FormulaValue val)
        {
            Advance();
            return new FormulaLiteralExpression(val);
        }

        private FormulaErrorExpression ConsumeError(string code)
        {
            Advance();
            return new FormulaErrorExpression(code);
        }

        private FormulaErrorExpression InvalidArrayElement(FormulaToken tok)
        {
            SetError($"Invalid array literal element '{tok.Text}' at position {tok.Start}.", tok.Start);
            if (tok.Kind != FormulaTokenKind.End && tok.Kind != FormulaTokenKind.RightBrace) Advance();
            return new FormulaErrorExpression(FormulaValue.ValueError);
        }

        private FormulaExpression ParseQuotedSheetOr3D()
        {
            FormulaToken first = Advance();
            if (Current.Kind == FormulaTokenKind.Colon &&
                Peek(1).Kind is FormulaTokenKind.Identifier or FormulaTokenKind.QuotedIdentifier &&
                Peek(2).Kind == FormulaTokenKind.Bang)
            {
                Advance();
                string endSheet = Advance().Text;
                Advance();
                return ParseSheetQualifiedTarget(first.Text, endSheet);
            }

            if (Current.Kind == FormulaTokenKind.Bang)
            {
                Advance();
                int searchFrom = first.Text.LastIndexOf(']');
                int colon = first.Text.IndexOf(':', searchFrom >= 0 ? searchFrom + 1 : 0);
                if (colon > 0 && colon < first.Text.Length - 1)
                {
                    return ParseSheetQualifiedTarget(first.Text[..colon], first.Text[(colon + 1)..]);
                }
                return ParseSheetQualifiedTarget(first.Text, null);
            }

            SetError($"Expected '!' after quoted sheet name '{first.Text}' at position {Current.Start}.", Current.Start);
            return new FormulaErrorExpression(FormulaValue.NameError);
        }

        private FormulaExpression ParseIdentifierPrimary()
        {
            FormulaToken tok = Current;

            if (Peek(1).Kind == FormulaTokenKind.Colon &&
                Peek(2).Kind is FormulaTokenKind.Identifier or FormulaTokenKind.QuotedIdentifier &&
                Peek(3).Kind == FormulaTokenKind.Bang)
            {
                string startSheet = Advance().Text;
                Advance();
                string endSheet = Advance().Text;
                Advance();
                return ParseSheetQualifiedTarget(startSheet, endSheet);
            }

            if (Peek(1).Kind == FormulaTokenKind.Bang)
            {
                string sheet = Advance().Text;
                Advance();
                return ParseSheetQualifiedTarget(sheet, null);
            }

            if (Peek(1).Kind == FormulaTokenKind.LeftParen)
            {
                string rawName = Advance().Text;
                List<FormulaExpression> args = ParseArgumentList();
                if (string.Equals(rawName, "_xlfn.SINGLE", StringComparison.OrdinalIgnoreCase) && args.Count == 1)
                {
                    return new FormulaImplicitIntersectionExpression(args[0]);
                }

                string canonical = NormalizeFunctionName(rawName);
                return new FormulaFunctionCallExpression(canonical, rawName, args);
            }

            if (Peek(1).Kind == FormulaTokenKind.StructuredRef &&
                Peek(1).Start == tok.Start + tok.Length)
            {
                string tableName = Advance().Text;
                string spec = Advance().Text;
                return ParseStructuredReference(tableName, spec);
            }

            if (string.Equals(tok.Text, "TRUE", StringComparison.OrdinalIgnoreCase))
            {
                Advance();
                return new FormulaLiteralExpression(FormulaValue.FromBoolean(true));
            }
            if (string.Equals(tok.Text, "FALSE", StringComparison.OrdinalIgnoreCase))
            {
                Advance();
                return new FormulaLiteralExpression(FormulaValue.FromBoolean(false));
            }

            if (Peek(1).Kind == FormulaTokenKind.Colon &&
                TryParseRowToken(tok, out int r1) &&
                TryParseRowToken(Peek(2), out int r2))
            {
                Advance(); Advance(); Advance();
                return new FormulaRangeReferenceExpression(
                    null, null,
                    Math.Min(r1, r2), 1,
                    Math.Max(r1, r2), A1CellAddress.MaxColumn,
                    IsFullColumn: false, IsFullRow: true);
            }

            if (Peek(1).Kind == FormulaTokenKind.Colon &&
                Peek(2).Kind == FormulaTokenKind.Identifier &&
                TryParseColumnToken(tok.Text.AsSpan(), out int c1) &&
                TryParseColumnToken(Peek(2).Text.AsSpan(), out int c2))
            {
                Advance(); Advance(); Advance();
                return new FormulaRangeReferenceExpression(
                    null, null,
                    1, Math.Min(c1, c2),
                    A1CellAddress.MaxRow, Math.Max(c1, c2),
                    IsFullColumn: true, IsFullRow: false);
            }

            if (TryParseCellAddressWithFlags(tok.Text.AsSpan(), out int row, out int col, out bool rowAbs, out bool colAbs))
            {
                Advance();
                return new FormulaCellReferenceExpression(null, null, row, col, rowAbs, colAbs);
            }

            Advance();
            return new FormulaNameExpression(tok.Text);
        }

        private FormulaExpression ParseSheetQualifiedTarget(string startSheet, string? endSheet)
        {
            FormulaToken tok = Current;
            if (tok.Kind == FormulaTokenKind.Error)
            {
                Advance();
                return new FormulaErrorExpression(tok.Text);
            }

            if (Peek(1).Kind == FormulaTokenKind.Colon &&
                TryParseRowToken(tok, out int r1) &&
                TryParseRowToken(Peek(2), out int r2))
            {
                Advance(); Advance(); Advance();
                return new FormulaRangeReferenceExpression(
                    startSheet, endSheet,
                    Math.Min(r1, r2), 1,
                    Math.Max(r1, r2), A1CellAddress.MaxColumn,
                    IsFullColumn: false, IsFullRow: true);
            }

            if (tok.Kind != FormulaTokenKind.Identifier)
            {
                SetError($"Expected cell or range reference after '{startSheet}!' at position {tok.Start}.", tok.Start);
                return new FormulaErrorExpression(FormulaValue.RefError);
            }

            if (Peek(1).Kind == FormulaTokenKind.Colon &&
                Peek(2).Kind == FormulaTokenKind.Identifier &&
                TryParseColumnToken(tok.Text.AsSpan(), out int c1) &&
                TryParseColumnToken(Peek(2).Text.AsSpan(), out int c2))
            {
                Advance(); Advance(); Advance();
                return new FormulaRangeReferenceExpression(
                    startSheet, endSheet,
                    1, Math.Min(c1, c2),
                    A1CellAddress.MaxRow, Math.Max(c1, c2),
                    IsFullColumn: true, IsFullRow: false);
            }

            if (TryParseCellAddressWithFlags(tok.Text.AsSpan(), out int row, out int col, out bool rowAbs, out bool colAbs))
            {
                Advance();
                return new FormulaCellReferenceExpression(startSheet, endSheet, row, col, rowAbs, colAbs);
            }

            if (endSheet is null)
            {
                Advance();
                return new FormulaNameExpression(tok.Text, startSheet);
            }

            SetError($"Invalid 3D reference target '{tok.Text}' at position {tok.Start}.", tok.Start);
            return new FormulaErrorExpression(FormulaValue.RefError);
        }

        private List<FormulaExpression> ParseArgumentList()
        {
            Advance();
            var args = new List<FormulaExpression>();
            if (Current.Kind != FormulaTokenKind.RightParen)
            {
                while (true)
                {
                    args.Add(Current.Kind is FormulaTokenKind.Comma or FormulaTokenKind.RightParen
                        ? FormulaOmittedArgumentExpression.Instance
                        : ParseComparison());

                    if (Current.Kind == FormulaTokenKind.Comma) { Advance(); continue; }
                    break;
                }
            }

            if (Current.Kind == FormulaTokenKind.RightParen) Advance();
            else SetError($"Expected ')' to close argument list at position {Current.Start}.", Current.Start);

            return args;
        }
    }
}
