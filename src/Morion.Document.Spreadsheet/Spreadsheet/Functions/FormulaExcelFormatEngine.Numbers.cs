using System;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaExcelFormatEngine
{
    private static string FormatNumber(double rawValue, string fmt, string? locale, bool prependMinus)
    {
        string decSep = ".";
        string groupSep = ",";
        if (!string.IsNullOrEmpty(locale))
        {
            NumberFormatInfo? localeNfi = TryResolveExcelLocale(locale)?.NumberFormat;
            if (localeNfi is not null)
            {
                if (!string.IsNullOrEmpty(localeNfi.NumberDecimalSeparator)) decSep = localeNfi.NumberDecimalSeparator;
                if (!string.IsNullOrEmpty(localeNfi.NumberGroupSeparator)) groupSep = localeNfi.NumberGroupSeparator;
            }
        }

        if (TryFormatFraction(rawValue, fmt, prependMinus, groupSep, out string fractionText))
            return fractionText;

        double absVal = Math.Abs(rawValue);

        // Scan for unquoted %, scientific notation E+/E-, decimal point, thousands commas, and trailing scaling commas.
        int percentCount = 0;
        int expIdx = -1;
        bool expPlus = true;
        char expChar = 'E';
        int dotIdx = -1;
        bool inQuotes = false;
        int firstDigitPos = -1, lastDigitBeforeDot = -1, lastDigitPos = -1;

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
                lastDigitPos = i;
            }
        }

        string mantissaFmt = expIdx >= 0 ? fmt[..expIdx] : fmt;
        string expFmt = expIdx >= 0 ? fmt[(expIdx + 2)..] : string.Empty;

        int trailingCommas = 0;
        if (lastDigitPos >= 0 || dotIdx >= 0)
        {
            int endStart = dotIdx > lastDigitPos ? dotIdx + 1 : lastDigitPos + 1;
            int k = endStart;
            while (k < mantissaFmt.Length && mantissaFmt[k] == ',') { trailingCommas++; k++; }

            // Also count scaling commas placed immediately before the decimal point (e.g. "0,.0").
            if (dotIdx >= 0 && lastDigitBeforeDot >= 0 && lastDigitBeforeDot < dotIdx)
            {
                int b = lastDigitBeforeDot + 1;
                while (b < dotIdx && mantissaFmt[b] == ',') { trailingCommas++; b++; }
            }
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
                if (exponent < -300)
                {
                    absVal *= 1e200;
                    absVal /= Math.Pow(10.0, exponent + 200);
                }
                else
                {
                    absVal /= Math.Pow(10.0, exponent);
                }
                double roundedCheck = Math.Round(absVal, Math.Min(fracPlaceholders, 14), MidpointRounding.AwayFromZero);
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

        EmitIntegerPart(sb, intFmt, intDigits, intPlaceholders, hasThousands, groupSep, emitOverflowWhenNoPlaceholders: fracPlaceholders > 0 || expIdx >= 0);
        if (dotIdx >= 0 && (fracDigits.Length > 0 || fracZeros > 0 || fracFmt.Contains('?')))
        {
            if (decSep.Length == 1) sb.Append(decSep[0]);
            else sb.Append(decSep);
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

    private static void AppendDigitWithThousands(StringBuilder sb, string digits, int digitIndex, bool hasThousands, string groupSep)
    {
        if (hasThousands && digitIndex > 0 && (digits.Length - digitIndex) % 3 == 0)
        {
            if (groupSep.Length == 1) sb.Append(groupSep[0]);
            else sb.Append(groupSep);
        }
        sb.Append(digits[digitIndex]);
    }

    private static void EmitIntegerPart(
        StringBuilder sb,
        string part,
        string digits,
        int totalPlaceholders,
        bool hasThousands,
        string groupSep,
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
                            AppendDigitWithThousands(sb, digits, k, hasThousands, groupSep);
                    }
                    else
                    {
                        AppendDigitWithThousands(sb, digits, dLen - totalPlaceholders + pIdx, hasThousands, groupSep);
                    }
                }
                else
                {
                    int dIdx = pIdx - (totalPlaceholders - dLen);
                    if (dIdx >= 0) AppendDigitWithThousands(sb, digits, dIdx, hasThousands, groupSep);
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
                AppendDigitWithThousands(sb, digits, k, hasThousands, groupSep);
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

    private static bool TryFormatFraction(double rawValue, string fmt, bool prependMinus, string groupSep, out string formatted)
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
        if (!double.IsFinite(absVal)) return false;

        long whole = 0;
        long num = 0, den = 1;
        string? largeWholeStr = null;
        string? largeNumStr = null;

        if (fixedDen)
        {
            den = fixedDenVal;
            if (hasWholePart)
            {
                if (absVal >= 9e18)
                {
                    largeWholeStr = absVal.ToString("F0", CultureInfo.InvariantCulture);
                }
                else
                {
                    whole = (long)Math.Floor(absVal);
                    num = (long)Math.Round((absVal - whole) * den, MidpointRounding.AwayFromZero);
                    if (num >= den) { whole += num / den; num %= den; }
                }
            }
            else
            {
                double scaled = absVal * den;
                if (!double.IsFinite(scaled))
                {
                    formatted = rawValue.ToString("G15", CultureInfo.InvariantCulture);
                    return true;
                }
                if (scaled >= 9e18)
                {
                    largeNumStr = Math.Round(scaled, MidpointRounding.AwayFromZero).ToString("F0", CultureInfo.InvariantCulture);
                }
                else
                {
                    num = (long)Math.Round(scaled, MidpointRounding.AwayFromZero);
                }
            }
        }
        else
        {
            int denDigits = Math.Clamp(denFmt.Length, 1, 6);
            long maxDen = 1;
            for (int i = 0; i < denDigits; i++) maxDen *= 10;
            maxDen -= 1;

            if (absVal >= 9e18)
            {
                if (hasWholePart)
                {
                    largeWholeStr = absVal.ToString("F0", CultureInfo.InvariantCulture);
                }
                else
                {
                    largeNumStr = absVal.ToString("F0", CultureInfo.InvariantCulture);
                }
            }
            else if (hasWholePart)
            {
                whole = (long)Math.Floor(absVal);
                (num, den) = BestRationalApproximation(absVal - whole, maxDen);
                if (num >= den) { whole += num / den; num %= den; }
            }
            else
            {
                long w = (long)Math.Floor(absVal);
                (long fn, long fd) = BestRationalApproximation(absVal - w, maxDen);
                double numD = ((double)w * fd) + fn;
                if (numD >= 9e18)
                {
                    largeNumStr = numD.ToString("F0", CultureInfo.InvariantCulture);
                    den = fd;
                }
                else
                {
                    num = (w * fd) + fn;
                    den = fd;
                }
            }
        }

        var sb = new StringBuilder();
        if (prependMinus && (largeWholeStr is not null || largeNumStr is not null || whole > 0 || num > 0)) sb.Append('-');

        if (hasWholePart)
        {
            string wholeStr = largeWholeStr is not null
                ? (largeWholeStr.Length < intZeros ? largeWholeStr.PadLeft(intZeros, '0') : largeWholeStr)
                : ((whole == 0 && intZeros == 0)
                    ? (num == 0 ? "0" : string.Empty)
                    : whole.ToString(CultureInfo.InvariantCulture).PadLeft(intZeros, '0'));
            EmitIntegerPart(sb, beforeNum, wholeStr, intPlaceholders, beforeNum.Contains(','), groupSep, emitOverflowWhenNoPlaceholders: false);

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
            sb.Append(largeNumStr is not null
                ? FormatFractionDigitsString(largeNumStr, numFmt, padLeft: true)
                : FormatFractionDigits(num, numFmt, padLeft: true));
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

    private static string FormatFractionDigits(long value, string partFmt, bool padLeft) =>
        FormatFractionDigitsString(value.ToString(CultureInfo.InvariantCulture), partFmt, padLeft);

    private static string FormatFractionDigitsString(string s, string partFmt, bool padLeft)
    {
        int zeroCount = 0;
        int qCount = 0;
        for (int i = 0; i < partFmt.Length; i++)
        {
            if (partFmt[i] == '0') zeroCount++;
            else if (partFmt[i] == '?') qCount++;
        }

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
