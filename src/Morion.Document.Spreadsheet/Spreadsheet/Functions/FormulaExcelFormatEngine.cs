using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal static class FormulaExcelFormatEngine
{
    private static readonly string[] ShortMonths =
        ["", "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static readonly string[] LongMonths =
        ["", "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static readonly string[] ShortDays =
        ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private static readonly string[] LongDays =
        ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    internal static FormulaValue Format(FormulaValue value, string formatText, bool isDate1904)
    {
        if (value.IsError) return value;
        if (formatText.Length == 0) return FormulaValue.FromText(string.Empty);

        List<string> sections = SplitSections(formatText);

        if (value.Kind == FormulaValueKind.Text)
        {
            if (sections.Count >= 4) return FormulaValue.FromText(FormatTextSection(value.TextValue, sections[3]));
            if (sections.Count == 1 && ContainsUnquotedAt(sections[0]))
                return FormulaValue.FromText(FormatTextSection(value.TextValue, sections[0]));
            return value;
        }

        if (value.Kind == FormulaValueKind.Boolean)
        {
            return FormulaValue.FromText(value.BooleanValue ? "TRUE" : "FALSE");
        }

        if (!value.TryAsNumber(out double num))
        {
            return FormulaValue.FromText(value.AsString());
        }

        string section = SelectNumericSection(sections, num, out bool prependMinus);
        string cleaned = StripConditionsAndExtractCurrency(section, out string? bracketCurrency);

        if (string.Equals(cleaned.Trim(), "General", StringComparison.OrdinalIgnoreCase))
        {
            double gVal = prependMinus ? num : Math.Abs(num);
            return FormulaValue.FromText(gVal.ToString("G15", CultureInfo.InvariantCulture));
        }

        if (IsDateTimeFormat(cleaned))
        {
            if (num < 0.0) return FormulaValue.FromError(FormulaValue.ValueError);
            return FormatDateTime(num, cleaned, bracketCurrency, isDate1904);
        }

        return FormulaValue.FromText(FormatNumber(num, cleaned, bracketCurrency, prependMinus));
    }

    private static List<string> SplitSections(string fmt)
    {
        var sections = new List<string>(4);
        var current = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && !inQuotes && i + 1 < fmt.Length)
            {
                current.Append(c).Append(fmt[++i]);
                continue;
            }
            if (c == '"')
            {
                inQuotes = !inQuotes;
                current.Append(c);
                continue;
            }
            if (c == ';' && !inQuotes)
            {
                sections.Add(current.ToString());
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        sections.Add(current.ToString());
        return sections;
    }

    private static string SelectNumericSection(List<string> sections, double num, out bool prependMinus)
    {
        prependMinus = false;
        for (int i = 0; i < sections.Count && i < 3; i++)
        {
            if (TryEvaluateSectionCondition(sections[i], num, out bool hasCond, out bool matched))
            {
                if (hasCond && matched) return sections[i];
            }
        }

        if (sections.Count == 1)
        {
            prependMinus = num < 0;
            return sections[0];
        }
        if (sections.Count == 2)
        {
            return num < 0 ? sections[1] : sections[0];
        }
        if (num > 0) return sections[0];
        if (num < 0) return sections[1];
        return sections[2];
    }

    private static bool TryEvaluateSectionCondition(string section, double num, out bool hasCond, out bool matched)
    {
        hasCond = false;
        matched = false;
        bool inQuotes = false;
        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes || c != '[') continue;
            int close = section.IndexOf(']', i + 1);
            if (close < 0) break;
            ReadOnlySpan<char> body = section.AsSpan(i + 1, close - i - 1).Trim();
            string op;
            int opLen;
            if (body.StartsWith(">=") || body.StartsWith("<=") || body.StartsWith("<>")) { op = body[..2].ToString(); opLen = 2; }
            else if (body.Length > 0 && body[0] is '>' or '<' or '=') { op = body[..1].ToString(); opLen = 1; }
            else { i = close; continue; }

            if (double.TryParse(body[opLen..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double rhs))
            {
                hasCond = true;
                matched = op switch
                {
                    ">" => num > rhs,
                    ">=" => num >= rhs,
                    "<" => num < rhs,
                    "<=" => num <= rhs,
                    "=" => num == rhs,
                    "<>" => num != rhs,
                    _ => false
                };
                return true;
            }
            i = close;
        }
        return false;
    }

    private static string StripConditionsAndExtractCurrency(string section, out string? currencySymbol)
    {
        currencySymbol = null;
        var sb = new StringBuilder(section.Length);
        bool inQuotes = false;
        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            if (c == '\\' && !inQuotes && i + 1 < section.Length)
            {
                sb.Append(c).Append(section[++i]);
                continue;
            }
            if (c == '"') { inQuotes = !inQuotes; sb.Append(c); continue; }
            if (!inQuotes && c == '[')
            {
                int close = section.IndexOf(']', i + 1);
                if (close > i)
                {
                    ReadOnlySpan<char> inner = section.AsSpan(i + 1, close - i - 1);
                    if (IsElapsedTimeToken(inner))
                    {
                        sb.Append(section, i, close - i + 1);
                    }
                    else if (inner.StartsWith('$'))
                    {
                        int dash = inner.IndexOf('-');
                        ReadOnlySpan<char> sym = dash > 1 ? inner[1..dash] : (dash < 0 && inner.Length > 1 ? inner[1..] : ReadOnlySpan<char>.Empty);
                        if (!sym.IsEmpty)
                        {
                            currencySymbol = sym.ToString();
                            sb.Append('"').Append(currencySymbol).Append('"');
                        }
                    }
                    i = close;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool IsElapsedTimeToken(ReadOnlySpan<char> inner)
    {
        if (inner.IsEmpty) return false;
        char first = char.ToLowerInvariant(inner[0]);
        if (first is not ('h' or 'm' or 's')) return false;
        for (int i = 1; i < inner.Length; i++)
        {
            if (char.ToLowerInvariant(inner[i]) != first) return false;
        }
        return true;
    }

    private static bool ContainsUnquotedAt(string section)
    {
        bool inQuotes = false;
        for (int i = 0; i < section.Length; i++)
        {
            if (section[i] == '\\' && !inQuotes) { i++; continue; }
            if (section[i] == '"') { inQuotes = !inQuotes; continue; }
            if (!inQuotes && section[i] == '@') return true;
        }
        return false;
    }

    private static string FormatTextSection(string text, string section)
    {
        string cleaned = StripConditionsAndExtractCurrency(section, out _);
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (c == '\\' && !inQuotes && i + 1 < cleaned.Length) { sb.Append(cleaned[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (!inQuotes && c == '_' && i + 1 < cleaned.Length) { sb.Append(' '); i++; continue; }
            if (!inQuotes && c == '*' && i + 1 < cleaned.Length) { i++; continue; }
            if (!inQuotes && c == '@') { sb.Append(text); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool IsDateTimeFormat(string fmt)
    {
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && !inQuotes) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c == '[' && i + 2 < fmt.Length)
            {
                int close = fmt.IndexOf(']', i + 1);
                if (close > i && IsElapsedTimeToken(fmt.AsSpan(i + 1, close - i - 1))) return true;
            }
            if (c is '_' or '*') { i++; continue; }
            char lo = char.ToLowerInvariant(c);
            if (lo is 'y' or 'm' or 'd' or 'h' or 's') return true;
        }
        return false;
    }

    private static FormulaValue FormatDateTime(double serial, string fmt, string? _, bool isDate1904)
    {
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, isDate1904, out int year, out int month, out int day))
            return FormulaValue.FromError(FormulaValue.ValueError);

        int sun0Dow = FormulaDateTimeFunctions.GetExcelDayOfWeekSun0(serial, isDate1904);

        double wholeDays = Math.Floor(serial);
        double frac = serial - wholeDays;
        double totalSecondsExact = frac * 86400.0;
        int subSecDigits = CountSubSecondDigits(fmt);
        double roundedSec = Math.Round(totalSecondsExact, subSecDigits, MidpointRounding.AwayFromZero);
        if (roundedSec >= 86400.0)
        {
            roundedSec -= 86400.0;
            wholeDays += 1.0;
            SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(wholeDays, isDate1904, out year, out month, out day);
            sun0Dow = FormulaDateTimeFunctions.GetExcelDayOfWeekSun0(wholeDays, isDate1904);
        }

        int intTotalSec = (int)Math.Floor(roundedSec);
        double subSec = roundedSec - intTotalSec;
        int hour24 = (intTotalSec / 3600) % 24;
        int minute = (intTotalSec / 60) % 60;
        int second = intTotalSec % 60;

        bool hasAmPm = HasAmPmToken(fmt);
        int hourDisplay = hasAmPm ? (hour24 % 12 == 0 ? 12 : hour24 % 12) : hour24;

        // Tokenize date/time format to resolve 'm' as minute vs month accurately.
        var tokens = TokenizeDateTime(fmt);
        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            (bool isLit, string tok) = tokens[i];
            if (isLit) { sb.Append(tok); continue; }

            if (tok.StartsWith('[') && tok.EndsWith(']'))
            {
                char kind = char.ToLowerInvariant(tok[1]);
                int width = tok.Length - 2;
                long elapsed = kind switch
                {
                    'h' => (long)Math.Floor(serial * 24.0 + 1e-9),
                    'm' => (long)Math.Floor(serial * 1440.0 + 1e-9),
                    _ => (long)Math.Round(serial * 86400.0, MidpointRounding.AwayFromZero)
                };
                sb.Append(elapsed.ToString("D" + width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                continue;
            }

            if (tok.Equals("AM/PM", StringComparison.Ordinal)) { sb.Append(hour24 < 12 ? "AM" : "PM"); continue; }
            if (tok.Equals("am/pm", StringComparison.Ordinal)) { sb.Append(hour24 < 12 ? "am" : "pm"); continue; }
            if (tok.Equals("A/P", StringComparison.Ordinal)) { sb.Append(hour24 < 12 ? "A" : "P"); continue; }
            if (tok.Equals("a/p", StringComparison.Ordinal)) { sb.Append(hour24 < 12 ? "a" : "p"); continue; }
            if (tok.StartsWith('.'))
            {
                int digits = tok.Length - 1;
                string fStr = subSec.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                int dot = fStr.IndexOf('.');
                sb.Append(dot >= 0 ? fStr[dot..] : "." + new string('0', digits));
                continue;
            }

            char ch = char.ToLowerInvariant(tok[0]);
            int len = tok.Length;
            switch (ch)
            {
                case 'y':
                    sb.Append(len <= 2
                        ? (year % 100).ToString("D2", CultureInfo.InvariantCulture)
                        : year.ToString("D4", CultureInfo.InvariantCulture));
                    break;
                case 'd':
                    if (len == 1) sb.Append(day.ToString(CultureInfo.InvariantCulture));
                    else if (len == 2) sb.Append(day.ToString("D2", CultureInfo.InvariantCulture));
                    else if (len == 3) sb.Append(ShortDays[sun0Dow]);
                    else sb.Append(LongDays[sun0Dow]);
                    break;
                case 'h':
                    sb.Append(len == 1
                        ? hourDisplay.ToString(CultureInfo.InvariantCulture)
                        : hourDisplay.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case 's':
                    sb.Append(len == 1
                        ? second.ToString(CultureInfo.InvariantCulture)
                        : second.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case 'm':
                    bool isMinute = IsMinuteContext(tokens, i);
                    if (isMinute)
                    {
                        sb.Append(len == 1
                            ? minute.ToString(CultureInfo.InvariantCulture)
                            : minute.ToString("D2", CultureInfo.InvariantCulture));
                    }
                    else if (len == 1) sb.Append(month.ToString(CultureInfo.InvariantCulture));
                    else if (len == 2) sb.Append(month.ToString("D2", CultureInfo.InvariantCulture));
                    else if (len == 3) sb.Append(ShortMonths[month]);
                    else if (len == 4) sb.Append(LongMonths[month]);
                    else sb.Append(LongMonths[month][0]);
                    break;
            }
        }

        return FormulaValue.FromText(sb.ToString());
    }

    private static List<(bool IsLiteral, string Token)> TokenizeDateTime(string fmt)
    {
        var list = new List<(bool, string)>();
        int i = 0;
        while (i < fmt.Length)
        {
            char c = fmt[i];
            if (c == '\\' && i + 1 < fmt.Length) { list.Add((true, fmt.Substring(i + 1, 1))); i += 2; continue; }
            if (c == '"')
            {
                int end = fmt.IndexOf('"', i + 1);
                if (end < 0) { list.Add((true, fmt[(i + 1)..])); break; }
                list.Add((true, fmt[(i + 1)..end]));
                i = end + 1;
                continue;
            }
            if (c == '_' && i + 1 < fmt.Length) { list.Add((true, " ")); i += 2; continue; }
            if (c == '*' && i + 1 < fmt.Length) { i += 2; continue; }
            if (c == '[')
            {
                int close = fmt.IndexOf(']', i + 1);
                if (close > i) { list.Add((false, fmt[i..(close + 1)])); i = close + 1; continue; }
            }
            if (fmt.AsSpan(i).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase))
            {
                list.Add((false, fmt.Substring(i, 5)));
                i += 5;
                continue;
            }
            if (fmt.AsSpan(i).StartsWith("A/P", StringComparison.OrdinalIgnoreCase))
            {
                list.Add((false, fmt.Substring(i, 3)));
                i += 3;
                continue;
            }
            if (c == '.' && i + 1 < fmt.Length && fmt[i + 1] == '0')
            {
                int j = i + 1;
                while (j < fmt.Length && fmt[j] == '0') j++;
                list.Add((false, fmt[i..j]));
                i = j;
                continue;
            }
            char lo = char.ToLowerInvariant(c);
            if (lo is 'y' or 'm' or 'd' or 'h' or 's')
            {
                int j = i + 1;
                while (j < fmt.Length && char.ToLowerInvariant(fmt[j]) == lo) j++;
                list.Add((false, fmt[i..j]));
                i = j;
                continue;
            }
            list.Add((true, fmt.Substring(i, 1)));
            i++;
        }
        return list;
    }

    private static bool IsMinuteContext(List<(bool IsLiteral, string Token)> tokens, int idx)
    {
        for (int p = idx - 1; p >= 0; p--)
        {
            if (tokens[p].IsLiteral) continue;
            string prev = tokens[p].Token;
            if (prev.Length > 0 && (char.ToLowerInvariant(prev[0]) == 'h' || (prev[0] == '[' && char.ToLowerInvariant(prev[1]) == 'h')))
                return true;
            break;
        }
        for (int n = idx + 1; n < tokens.Count; n++)
        {
            if (tokens[n].IsLiteral) continue;
            string next = tokens[n].Token;
            if (next.Length > 0 && char.ToLowerInvariant(next[0]) == 's') return true;
            break;
        }
        return false;
    }

    private static bool HasAmPmToken(string fmt)
    {
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            if (fmt[i] == '\\' && !inQuotes) { i++; continue; }
            if (fmt[i] == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            ReadOnlySpan<char> rem = fmt.AsSpan(i);
            if (rem.StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase) ||
                rem.StartsWith("A/P", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int CountSubSecondDigits(string fmt)
    {
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            if (fmt[i] == '\\' && !inQuotes) { i++; continue; }
            if (fmt[i] == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (fmt[i] == '.' && i + 1 < fmt.Length && fmt[i + 1] == '0')
            {
                int count = 0;
                while (i + 1 + count < fmt.Length && fmt[i + 1 + count] == '0') count++;
                return Math.Min(count, 3);
            }
        }
        return 0;
    }

    private static string FormatNumber(double rawValue, string fmt, string? locale, bool prependMinus)
    {
        if (TryFormatFraction(rawValue, fmt, prependMinus, out string fractionText))
            return fractionText;

        double absVal = Math.Abs(rawValue);

        // Scan for unquoted %, scientific notation E+/E-, decimal point, thousands commas, and trailing scaling commas.
        int percentCount = 0;
        int expIdx = -1;
        bool expPlus = true;
        char expChar = 'E';
        int dotIdx = -1;
        bool inQuotes = false;
        int firstDigitPos = -1, lastDigitBeforeDot = -1;

        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && !inQuotes) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c is '_' or '*') { i++; continue; }
            if (c == '%') percentCount++;
            else if ((c is 'E' or 'e') && i + 1 < fmt.Length && fmt[i + 1] is '+' or '-')
            {
                expIdx = i;
                expChar = c;
                expPlus = fmt[i + 1] == '+';
                break;
            }
            else if (c == '.' && dotIdx < 0) dotIdx = i;
            else if (c is '0' or '#' or '?')
            {
                if (firstDigitPos < 0) firstDigitPos = i;
                if (dotIdx < 0) lastDigitBeforeDot = i;
            }
        }

        string mantissaFmt = expIdx >= 0 ? fmt[..expIdx] : fmt;
        string expFmt = expIdx >= 0 ? fmt[(expIdx + 2)..] : string.Empty;

        int trailingCommas = 0;
        if (lastDigitBeforeDot >= 0)
        {
            int k = lastDigitBeforeDot + 1;
            while (k < mantissaFmt.Length && mantissaFmt[k] == ',') { trailingCommas++; k++; }
        }

        bool hasThousands = false;
        if (firstDigitPos >= 0 && lastDigitBeforeDot > firstDigitPos)
        {
            inQuotes = false;
            for (int i = firstDigitPos; i < lastDigitBeforeDot; i++)
            {
                if (mantissaFmt[i] == '\\' && !inQuotes) { i++; continue; }
                if (mantissaFmt[i] == '"') { inQuotes = !inQuotes; continue; }
                if (!inQuotes && mantissaFmt[i] == ',') { hasThousands = true; break; }
            }
        }

        for (int i = 0; i < percentCount; i++) absVal *= 100.0;
        for (int i = 0; i < trailingCommas; i++) absVal /= 1000.0;

        string intFmt = dotIdx >= 0 && dotIdx < mantissaFmt.Length ? mantissaFmt[..dotIdx] : mantissaFmt;
        string fracFmt = dotIdx >= 0 && dotIdx < mantissaFmt.Length ? mantissaFmt[(dotIdx + 1)..] : string.Empty;

        int intPlaceholders = CountDigitPlaceholders(intFmt, out int intZeros);
        int fracPlaceholders = CountDigitPlaceholders(fracFmt, out int fracZeros);

        int exponent = 0;
        if (expIdx >= 0)
        {
            int targetIntDigits = Math.Max(1, intPlaceholders);
            if (absVal > 0.0)
            {
                int rawExp = (int)Math.Floor(Math.Log10(absVal));
                if (targetIntDigits > 1)
                {
                    exponent = (int)Math.Floor((double)rawExp / targetIntDigits) * targetIntDigits;
                }
                else
                {
                    exponent = rawExp;
                }
                absVal /= Math.Pow(10.0, exponent);
                double roundedCheck = Math.Round(absVal, fracPlaceholders, MidpointRounding.AwayFromZero);
                if (roundedCheck >= Math.Pow(10.0, targetIntDigits))
                {
                    absVal /= Math.Pow(10.0, targetIntDigits > 1 ? targetIntDigits : 1);
                    exponent += targetIntDigits > 1 ? targetIntDigits : 1;
                }
            }
        }

        double rounded = fracPlaceholders <= 14
            ? Math.Round(absVal, fracPlaceholders, MidpointRounding.AwayFromZero)
            : absVal;

        string fixedStr = rounded.ToString("F" + Math.Min(fracPlaceholders, 15).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int fixedDot = fixedStr.IndexOf('.');
        string intDigits = fixedDot >= 0 ? fixedStr[..fixedDot] : fixedStr;
        string fracDigits = fixedDot >= 0 ? fixedStr[(fixedDot + 1)..] : string.Empty;

        if (intDigits == "0" && intZeros == 0) intDigits = string.Empty;
        if (intDigits.Length < intZeros) intDigits = intDigits.PadLeft(intZeros, '0');

        // Trim trailing zeros beyond mandatory fracZeros for '#' placeholders.
        if (fracDigits.Length > fracZeros)
        {
            int keep = fracDigits.Length;
            while (keep > fracZeros && fracDigits[keep - 1] == '0') keep--;
            fracDigits = fracDigits[..keep];
        }

        bool hasAnyPlaceholder = intPlaceholders > 0 || fracPlaceholders > 0 || expIdx >= 0;
        var sb = new StringBuilder();
        if (prependMinus && rounded > 0.0 && hasAnyPlaceholder) sb.Append('-');

        EmitIntegerPart(sb, intFmt, intDigits, intPlaceholders, hasThousands, emitOverflowWhenNoPlaceholders: fracPlaceholders > 0 || expIdx >= 0);
        if (dotIdx >= 0 && (fracDigits.Length > 0 || fracZeros > 0 || fracFmt.Contains('?')))
        {
            sb.Append('.');
            EmitFractionDecimalPart(sb, fracFmt, fracDigits);
        }
        else if (dotIdx >= 0)
        {
            // Emit trailing literals from fracFmt (such as '%') without decimal point.
            EmitLiteralsOnly(sb, fracFmt);
        }

        if (expIdx >= 0)
        {
            int expWidth = Math.Max(1, CountDigitPlaceholders(expFmt, out _));
            sb.Append(expChar);
            sb.Append(exponent < 0 ? '-' : (expPlus ? '+' : string.Empty));
            sb.Append(Math.Abs(exponent).ToString("D" + expWidth.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
            EmitLiteralsOnly(sb, expFmt);
        }

        return sb.ToString();
    }

    private static int CountDigitPlaceholders(string part, out int zeroCount)
    {
        int total = 0;
        zeroCount = 0;
        bool inQuotes = false;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c == '\\' && !inQuotes) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c is '_' or '*') { i++; continue; }
            if (c == '0') { total++; zeroCount++; }
            else if (c is '#' or '?') total++;
        }
        return total;
    }

    private static void AppendDigitWithThousands(StringBuilder sb, string digits, int digitIndex, bool hasThousands)
    {
        if (hasThousands && digitIndex > 0 && (digits.Length - digitIndex) % 3 == 0)
        {
            sb.Append(',');
        }
        sb.Append(digits[digitIndex]);
    }

    private static void EmitIntegerPart(
        StringBuilder sb,
        string part,
        string digits,
        int totalPlaceholders,
        bool hasThousands,
        bool emitOverflowWhenNoPlaceholders)
    {
        bool inQuotes = false;
        int pIdx = 0;
        int dLen = digits.Length;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c == '\\' && !inQuotes && i + 1 < part.Length) { sb.Append(part[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) { sb.Append(c); continue; }
            if (c == '_' && i + 1 < part.Length) { sb.Append(' '); i++; continue; }
            if (c == '*' && i + 1 < part.Length) { i++; continue; }
            if (c == ',') continue;
            if (c is '0' or '#' or '?')
            {
                if (dLen > totalPlaceholders)
                {
                    if (pIdx == 0)
                    {
                        int overflowEnd = dLen - totalPlaceholders + 1;
                        for (int k = 0; k < overflowEnd; k++)
                            AppendDigitWithThousands(sb, digits, k, hasThousands);
                    }
                    else
                    {
                        AppendDigitWithThousands(sb, digits, dLen - totalPlaceholders + pIdx, hasThousands);
                    }
                }
                else
                {
                    int dIdx = pIdx - (totalPlaceholders - dLen);
                    if (dIdx >= 0) AppendDigitWithThousands(sb, digits, dIdx, hasThousands);
                    else if (c == '0') sb.Append('0');
                    else if (c == '?') sb.Append(' ');
                }
                pIdx++;
                continue;
            }
            sb.Append(c);
        }

        if (totalPlaceholders == 0 && emitOverflowWhenNoPlaceholders && dLen > 0)
        {
            for (int k = 0; k < dLen; k++)
                AppendDigitWithThousands(sb, digits, k, hasThousands);
        }
    }

    private static void EmitFractionDecimalPart(StringBuilder sb, string part, string digits)
    {
        bool inQuotes = false;
        int fracPos = 0;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c == '\\' && !inQuotes && i + 1 < part.Length) { sb.Append(part[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) { sb.Append(c); continue; }
            if (c == '_' && i + 1 < part.Length) { sb.Append(' '); i++; continue; }
            if (c == '*' && i + 1 < part.Length) { i++; continue; }
            if (c == ',') continue;
            if (c is '0' or '#' or '?')
            {
                if (fracPos < digits.Length) sb.Append(digits[fracPos++]);
                else if (c == '0') sb.Append('0');
                else if (c == '?') sb.Append(' ');
                continue;
            }
            sb.Append(c);
        }
    }

    private static bool TryFormatFraction(double rawValue, string fmt, bool prependMinus, out string formatted)
    {
        formatted = string.Empty;
        int slashIdx = FindUnquotedChar(fmt, '/');
        if (slashIdx <= 0 || slashIdx >= fmt.Length - 1) return false;

        // Parse numerator token block immediately preceding '/'.
        int numEnd = slashIdx;
        int numStart = numEnd;
        while (numStart > 0 && fmt[numStart - 1] is '?' or '#' or '0') numStart--;
        if (numStart == numEnd) return false;

        // Parse denominator token block immediately following '/' (placeholders or fixed integer denominator).
        int denStart = slashIdx + 1;
        int denEnd = denStart;
        bool fixedDen = false;
        long fixedDenVal = 0;
        if (denStart < fmt.Length && char.IsAsciiDigit(fmt[denStart]) && fmt[denStart] != '0')
        {
            while (denEnd < fmt.Length && char.IsAsciiDigit(fmt[denEnd])) denEnd++;
            if (!long.TryParse(fmt.AsSpan(denStart, denEnd - denStart), NumberStyles.None, CultureInfo.InvariantCulture, out fixedDenVal) || fixedDenVal <= 0)
                return false;
            fixedDen = true;
        }
        else
        {
            while (denEnd < fmt.Length && fmt[denEnd] is '?' or '#' or '0') denEnd++;
            if (denEnd == denStart) return false;
        }

        string beforeNum = fmt[..numStart];
        string numFmt = fmt[numStart..numEnd];
        string denFmt = fmt[denStart..denEnd];
        string suffixFmt = fmt[denEnd..];

        int intPlaceholders = CountDigitPlaceholders(beforeNum, out int intZeros);
        bool hasWholePart = intPlaceholders > 0;

        double absVal = Math.Abs(rawValue);
        long whole = 0;
        long num, den;

        if (fixedDen)
        {
            den = fixedDenVal;
            if (hasWholePart)
            {
                whole = (long)Math.Floor(absVal);
                num = (long)Math.Round((absVal - whole) * den, MidpointRounding.AwayFromZero);
                if (num >= den) { whole += num / den; num %= den; }
            }
            else
            {
                num = (long)Math.Round(absVal * den, MidpointRounding.AwayFromZero);
            }
        }
        else
        {
            int denDigits = Math.Clamp(denFmt.Length, 1, 6);
            long maxDen = 1;
            for (int i = 0; i < denDigits; i++) maxDen *= 10;
            maxDen -= 1;

            if (hasWholePart)
            {
                whole = (long)Math.Floor(absVal);
                (num, den) = BestRationalApproximation(absVal - whole, maxDen);
                if (num >= den) { whole += num / den; num %= den; }
            }
            else
            {
                long w = (long)Math.Floor(absVal);
                (long fn, long fd) = BestRationalApproximation(absVal - w, maxDen);
                num = w * fd + fn;
                den = fd;
            }
        }

        var sb = new StringBuilder();
        if (prependMinus && (whole > 0 || num > 0)) sb.Append('-');

        if (hasWholePart)
        {
            string wholeStr = (whole == 0 && intZeros == 0)
                ? (num == 0 ? "0" : string.Empty)
                : whole.ToString(CultureInfo.InvariantCulture).PadLeft(intZeros, '0');
            EmitIntegerPart(sb, beforeNum, wholeStr, intPlaceholders, beforeNum.Contains(','), emitOverflowWhenNoPlaceholders: false);

            if (num == 0)
            {
                if (numFmt.Contains('0') || denFmt.Contains('0'))
                {
                    sb.Append(FormatFractionDigits(0, numFmt, padLeft: true));
                    sb.Append('/');
                    sb.Append(fixedDen ? den.ToString(CultureInfo.InvariantCulture) : FormatFractionDigits(den, denFmt, padLeft: false));
                }
                else if (numFmt.Contains('?') || denFmt.Contains('?'))
                {
                    int blankSpaces = CountQuestionMarks(numFmt) + 1 + (fixedDen ? denFmt.Length : CountQuestionMarks(denFmt));
                    sb.Append(' ', blankSpaces);
                }
            }
            else
            {
                sb.Append(FormatFractionDigits(num, numFmt, padLeft: true));
                sb.Append('/');
                sb.Append(fixedDen ? den.ToString(CultureInfo.InvariantCulture) : FormatFractionDigits(den, denFmt, padLeft: false));
            }
        }
        else
        {
            EmitLiteralsOnly(sb, beforeNum);
            sb.Append(FormatFractionDigits(num, numFmt, padLeft: true));
            sb.Append('/');
            sb.Append(fixedDen ? den.ToString(CultureInfo.InvariantCulture) : FormatFractionDigits(den, denFmt, padLeft: false));
        }

        EmitLiteralsOnly(sb, suffixFmt);
        formatted = sb.ToString();
        return true;
    }

    private static int FindUnquotedChar(string fmt, char target)
    {
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && !inQuotes) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c is '_' or '*') { i++; continue; }
            if (c == target) return i;
        }
        return -1;
    }

    private static int CountQuestionMarks(string s)
    {
        int n = 0;
        for (int i = 0; i < s.Length; i++) if (s[i] == '?') n++;
        return n;
    }

    private static string FormatFractionDigits(long value, string partFmt, bool padLeft)
    {
        int zeroCount = 0;
        int qCount = 0;
        for (int i = 0; i < partFmt.Length; i++)
        {
            if (partFmt[i] == '0') zeroCount++;
            else if (partFmt[i] == '?') qCount++;
        }

        string s = value.ToString(CultureInfo.InvariantCulture);
        if (s.Length < zeroCount) s = s.PadLeft(zeroCount, '0');
        int targetWidth = zeroCount + qCount;
        if (qCount > 0 && s.Length < targetWidth)
        {
            s = padLeft ? s.PadLeft(targetWidth, ' ') : s.PadRight(targetWidth, ' ');
        }
        return s;
    }

    private static (long Num, long Den) BestRationalApproximation(double x, long maxDen)
    {
        if (x <= 1e-12) return (0, 1);
        if (x >= 1.0 - 1e-12) return (1, 1);

        long pPrev = 0, qPrev = 1;
        long pCurr = 1, qCurr = 0;
        double rem = x;

        for (int iter = 0; iter < 64; iter++)
        {
            long a = (long)Math.Floor(rem);
            long pNext = a * pCurr + pPrev;
            long qNext = a * qCurr + qPrev;

            if (qNext > maxDen)
            {
                if (qCurr == 0) return (0, 1);
                long k = (maxDen - qPrev) / qCurr;
                if (k > 0)
                {
                    long pSemi = k * pCurr + pPrev;
                    long qSemi = k * qCurr + qPrev;
                    double errCurr = Math.Abs(x - (double)pCurr / qCurr);
                    double errSemi = Math.Abs(x - (double)pSemi / qSemi);
                    if (errSemi < errCurr) return (pSemi, qSemi);
                }
                return (pCurr, qCurr);
            }

            pPrev = pCurr;
            qPrev = qCurr;
            pCurr = pNext;
            qCurr = qNext;

            double frac = rem - a;
            if (frac < 1e-12) break;
            rem = 1.0 / frac;
        }

        return (pCurr, qCurr);
    }

    private static void EmitLiteralsOnly(StringBuilder sb, string part)
    {
        bool inQuotes = false;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c == '\\' && !inQuotes && i + 1 < part.Length) { sb.Append(part[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) { sb.Append(c); continue; }
            if (c == '_' && i + 1 < part.Length) { sb.Append(' '); i++; continue; }
            if (c == '*' && i + 1 < part.Length) { i++; continue; }
            if (c is '0' or '#' or '?' or ',') continue;
            sb.Append(c);
        }
    }
}
