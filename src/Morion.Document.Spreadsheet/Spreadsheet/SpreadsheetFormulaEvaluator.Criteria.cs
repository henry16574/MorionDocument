using System;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    internal enum CriteriaCompareOp : byte
    {
        Equal = 0,
        NotEqual = 1,
        Greater = 2,
        GreaterEqual = 3,
        Less = 4,
        LessEqual = 5
    }

    internal enum PreparedCriteriaKind : byte
    {
        ExactNumber = 0,
        ExactBoolean = 1,
        ExactEmpty = 2,
        EmptyTextComparison = 3,
        NumericComparison = 4,
        BooleanComparison = 5,
        TextComparison = 6,
        ErrorComparison = 7
    }

    internal readonly struct PreparedCriteria
    {
        public readonly PreparedCriteriaKind Kind;
        public readonly CriteriaCompareOp Op;
        public readonly bool HasWildcard;
        public readonly bool RhsBool;
        public readonly double RhsNumber;
        public readonly string? SourceText;
        public readonly int TextOffset;
        public readonly int TextLength;

        private PreparedCriteria(
            PreparedCriteriaKind kind,
            CriteriaCompareOp op = CriteriaCompareOp.Equal,
            bool hasWildcard = false,
            bool rhsBool = false,
            double rhsNumber = 0.0,
            string? sourceText = null,
            int textOffset = 0,
            int textLength = 0)
        {
            Kind = kind;
            Op = op;
            HasWildcard = hasWildcard;
            RhsBool = rhsBool;
            RhsNumber = rhsNumber;
            SourceText = sourceText;
            TextOffset = textOffset;
            TextLength = textLength;
        }

        public static PreparedCriteria Create(FormulaValue criteria)
        {
            if (criteria.Kind == FormulaValueKind.Array)
            {
                criteria = criteria.AsScalar();
            }

            if (criteria.Kind == FormulaValueKind.Number)
            {
                return new PreparedCriteria(PreparedCriteriaKind.ExactNumber, rhsNumber: criteria.NumberValue);
            }

            if (criteria.Kind == FormulaValueKind.Boolean)
            {
                return new PreparedCriteria(PreparedCriteriaKind.ExactBoolean, rhsBool: criteria.BooleanValue);
            }

            if (criteria.Kind == FormulaValueKind.Empty)
            {
                return new PreparedCriteria(PreparedCriteriaKind.ExactEmpty);
            }

            if (criteria.Kind == FormulaValueKind.Error)
            {
                return new PreparedCriteria(
                    PreparedCriteriaKind.ErrorComparison,
                    CriteriaCompareOp.Equal,
                    sourceText: criteria.ErrorCode,
                    textOffset: 0,
                    textLength: criteria.ErrorCode.Length);
            }

            string rawStr = criteria.TextValue;
            ReadOnlySpan<char> text = rawStr.AsSpan();
            CriteriaCompareOp op = CriteriaCompareOp.Equal;
            int offset = 0;

            if (text.StartsWith(">=", StringComparison.Ordinal))
            {
                op = CriteriaCompareOp.GreaterEqual;
                offset = 2;
            }
            else if (text.StartsWith("<=", StringComparison.Ordinal))
            {
                op = CriteriaCompareOp.LessEqual;
                offset = 2;
            }
            else if (text.StartsWith("<>", StringComparison.Ordinal))
            {
                op = CriteriaCompareOp.NotEqual;
                offset = 2;
            }
            else if (text.Length > 0 && text[0] is '>' or '<' or '=')
            {
                op = text[0] switch
                {
                    '>' => CriteriaCompareOp.Greater,
                    '<' => CriteriaCompareOp.Less,
                    _ => CriteriaCompareOp.Equal
                };
                offset = 1;
            }

            text = text[offset..];
            if (text.IsEmpty)
            {
                return new PreparedCriteria(PreparedCriteriaKind.EmptyTextComparison, op);
            }

            ReadOnlySpan<char> trimmed = text.Trim();
            if (double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double rhsNum) &&
                double.IsFinite(rhsNum))
            {
                return new PreparedCriteria(PreparedCriteriaKind.NumericComparison, op, rhsNumber: rhsNum);
            }

            if (trimmed.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            {
                return new PreparedCriteria(PreparedCriteriaKind.BooleanComparison, op, rhsBool: true);
            }

            if (trimmed.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            {
                return new PreparedCriteria(PreparedCriteriaKind.BooleanComparison, op, rhsBool: false);
            }

            if (IsExcelErrorLiteral(trimmed))
            {
                int leadSpaces = 0;
                while (leadSpaces < text.Length && char.IsWhiteSpace(text[leadSpaces])) leadSpaces++;
                return new PreparedCriteria(
                    PreparedCriteriaKind.ErrorComparison,
                    op,
                    sourceText: rawStr,
                    textOffset: offset + leadSpaces,
                    textLength: trimmed.Length);
            }

            bool hasWildcard = op is CriteriaCompareOp.Equal or CriteriaCompareOp.NotEqual &&
                               (text.Contains('*') || text.Contains('?') || text.Contains('~'));
            return new PreparedCriteria(
                PreparedCriteriaKind.TextComparison,
                op,
                hasWildcard: hasWildcard,
                sourceText: rawStr,
                textOffset: offset,
                textLength: rawStr.Length - offset);
        }

        public bool Matches(FormulaValue cellVal)
        {
            if (cellVal.Kind == FormulaValueKind.Array)
            {
                cellVal = cellVal.AsScalar();
            }

            if (Kind == PreparedCriteriaKind.ErrorComparison)
            {
                ReadOnlySpan<char> targetErr = SourceText.AsSpan(TextOffset, TextLength);
                bool matched = cellVal.IsError &&
                               cellVal.ErrorCode.AsSpan().Equals(targetErr, StringComparison.OrdinalIgnoreCase);
                return Op switch
                {
                    CriteriaCompareOp.Equal => matched,
                    CriteriaCompareOp.NotEqual => !matched,
                    _ => false
                };
            }

            if (cellVal.IsError)
            {
                return Op == CriteriaCompareOp.NotEqual;
            }

            switch (Kind)
            {
                case PreparedCriteriaKind.ExactNumber:
                    if (cellVal.Kind == FormulaValueKind.Number) return cellVal.NumberValue == RhsNumber;
                    return cellVal.Kind == FormulaValueKind.Text &&
                           double.TryParse(cellVal.TextValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double cNum) &&
                           double.IsFinite(cNum) &&
                           cNum == RhsNumber;

                case PreparedCriteriaKind.ExactBoolean:
                    return cellVal.Kind == FormulaValueKind.Boolean && cellVal.BooleanValue == RhsBool;

                case PreparedCriteriaKind.ExactEmpty:
                    return cellVal.Kind == FormulaValueKind.Empty;

                case PreparedCriteriaKind.EmptyTextComparison:
                {
                    if (Op is CriteriaCompareOp.Equal or CriteriaCompareOp.NotEqual)
                    {
                        bool isEmpty = cellVal.Kind == FormulaValueKind.Empty ||
                                       (cellVal.Kind == FormulaValueKind.Text && cellVal.TextValue.Length == 0);
                        return Op == CriteriaCompareOp.NotEqual ? !isEmpty : isEmpty;
                    }

                    if (cellVal.Kind != FormulaValueKind.Text)
                    {
                        return false;
                    }

                    return Op switch
                    {
                        CriteriaCompareOp.Greater => cellVal.TextValue.Length > 0,
                        CriteriaCompareOp.GreaterEqual => true,
                        CriteriaCompareOp.Less => false,
                        CriteriaCompareOp.LessEqual => cellVal.TextValue.Length == 0,
                        _ => false
                    };
                }

                case PreparedCriteriaKind.NumericComparison:
                {
                    if (cellVal.Kind == FormulaValueKind.Number)
                    {
                        int cmp = cellVal.NumberValue.CompareTo(RhsNumber);
                        return Op switch
                        {
                            CriteriaCompareOp.Equal => cmp == 0,
                            CriteriaCompareOp.NotEqual => cmp != 0,
                            CriteriaCompareOp.Greater => cmp > 0,
                            CriteriaCompareOp.GreaterEqual => cmp >= 0,
                            CriteriaCompareOp.Less => cmp < 0,
                            CriteriaCompareOp.LessEqual => cmp <= 0,
                            _ => false
                        };
                    }

                    if (Op is CriteriaCompareOp.Equal or CriteriaCompareOp.NotEqual &&
                        cellVal.Kind == FormulaValueKind.Text &&
                        double.TryParse(cellVal.TextValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double cellParsedNum) &&
                        double.IsFinite(cellParsedNum))
                    {
                        bool eq = cellParsedNum == RhsNumber;
                        return Op == CriteriaCompareOp.Equal ? eq : !eq;
                    }

                    return Op == CriteriaCompareOp.NotEqual;
                }

                case PreparedCriteriaKind.BooleanComparison:
                {
                    if (cellVal.Kind == FormulaValueKind.Boolean)
                    {
                        int cmp = cellVal.BooleanValue.CompareTo(RhsBool);
                        return Op switch
                        {
                            CriteriaCompareOp.Equal => cmp == 0,
                            CriteriaCompareOp.NotEqual => cmp != 0,
                            CriteriaCompareOp.Greater => cmp > 0,
                            CriteriaCompareOp.GreaterEqual => cmp >= 0,
                            CriteriaCompareOp.Less => cmp < 0,
                            CriteriaCompareOp.LessEqual => cmp <= 0,
                            _ => false
                        };
                    }

                    return Op == CriteriaCompareOp.NotEqual;
                }

                default:
                {
                    if (cellVal.Kind != FormulaValueKind.Text)
                    {
                        return Op == CriteriaCompareOp.NotEqual;
                    }

                    ReadOnlySpan<char> pattern = SourceText.AsSpan(TextOffset, TextLength);
                    if (Op is CriteriaCompareOp.Equal or CriteriaCompareOp.NotEqual)
                    {
                        bool matched = HasWildcard
                            ? WildcardMatch(cellVal.TextValue.AsSpan(), pattern)
                            : cellVal.TextValue.AsSpan().Equals(pattern, StringComparison.OrdinalIgnoreCase);
                        return Op == CriteriaCompareOp.Equal ? matched : !matched;
                    }

                    int sCmp = MemoryExtensions.CompareTo(cellVal.TextValue.AsSpan(), pattern, StringComparison.OrdinalIgnoreCase);
                    return Op switch
                    {
                        CriteriaCompareOp.Greater => sCmp > 0,
                        CriteriaCompareOp.GreaterEqual => sCmp >= 0,
                        CriteriaCompareOp.Less => sCmp < 0,
                        CriteriaCompareOp.LessEqual => sCmp <= 0,
                        _ => false
                    };
                }
            }
        }
        internal static bool IsExcelErrorLiteral(ReadOnlySpan<char> s) =>
            s.Length >= 4 && s[0] == '#' &&
            (s.Equals(FormulaValue.NotAvailableError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.DivZeroError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.ValueError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.RefError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.NameError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.NumError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.NullError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.SpillError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.CalcError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.FieldError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.BlockedError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.UnknownError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.ConnectError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.GettingDataError, StringComparison.OrdinalIgnoreCase) ||
             s.Equals(FormulaValue.CircularRefError, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool ExactOrWildcardEquals(FormulaValue candidate, FormulaValue target, bool allowWildcards)
    {
        if (candidate.Kind == FormulaValueKind.Array) candidate = candidate.AsScalar();
        if (target.Kind == FormulaValueKind.Array) target = target.AsScalar();
        if (candidate.IsError || target.IsError) return false;

        if (target.Kind == FormulaValueKind.Text && candidate.Kind == FormulaValueKind.Text)
        {
            return allowWildcards && (target.TextValue.Contains('*') || target.TextValue.Contains('?') || target.TextValue.Contains('~'))
                ? WildcardMatch(candidate.TextValue.AsSpan(), target.TextValue.AsSpan())
                : string.Equals(candidate.TextValue, target.TextValue, StringComparison.OrdinalIgnoreCase);
        }

        return candidate.Kind == target.Kind && CompareValues(candidate, target) == 0;
    }

    internal static bool MatchesCriteria(FormulaValue cellVal, FormulaValue criteria) =>
        PreparedCriteria.Create(criteria).Matches(cellVal);

    internal static bool WildcardMatch(ReadOnlySpan<char> input, ReadOnlySpan<char> pattern)
    {
        int i = 0, p = 0, starIdx = -1, matchIdx = 0;
        while (i < input.Length)
        {
            if (p < pattern.Length && pattern[p] == '~' && p + 1 < pattern.Length)
            {
                if (char.ToUpperInvariant(input[i]) == char.ToUpperInvariant(pattern[p + 1]))
                {
                    i++;
                    p += 2;
                    continue;
                }
                if (starIdx != -1) { p = starIdx + 1; i = ++matchIdx; continue; }
                return false;
            }

            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(input[i]) == char.ToUpperInvariant(pattern[p])))
            {
                i++;
                p++;
                continue;
            }

            if (p < pattern.Length && pattern[p] == '*')
            {
                starIdx = p++;
                matchIdx = i;
                continue;
            }

            if (starIdx != -1) { p = starIdx + 1; i = ++matchIdx; continue; }
            return false;
        }

        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
