using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed, NativeAOT-compatible ECMA-376 Excel number, currency, percentage, and date/time
/// formatter used by <see cref="OoxmlSpreadsheetPdfHelper"/> to render worksheet cells identically to Excel.
/// </summary>
internal static class OoxmlSpreadsheetNumberFormatter
{
    private static readonly FrozenDictionary<int, string> BuiltInFormats = new Dictionary<int, string>
    {
        [0] = "General",
        [1] = "0",
        [2] = "0.00",
        [3] = "#,##0",
        [4] = "#,##0.00",
        [5] = "$#,##0;($#,##0)",
        [6] = "$#,##0;[Red]($#,##0)",
        [7] = "$#,##0.00;($#,##0.00)",
        [8] = "$#,##0.00;[Red]($#,##0.00)",
        [9] = "0%",
        [10] = "0.00%",
        [11] = "0.00E+00",
        [14] = "yyyy-mm-dd",
        [15] = "d-mmm-yy",
        [16] = "d-mmm",
        [17] = "mmm-yy",
        [18] = "h:mm AM/PM",
        [19] = "h:mm:ss AM/PM",
        [20] = "h:mm",
        [21] = "h:mm:ss",
        [22] = "yyyy-mm-dd h:mm",
        [37] = "#,##0;(#,##0)",
        [38] = "#,##0;[Red](#,##0)",
        [39] = "#,##0.00;(#,##0.00)",
        [40] = "#,##0.00;[Red](#,##0.00)",
        [44] = "$#,##0.00",
        [45] = "mm:ss",
        [46] = "h:mm:ss",
        [47] = "mm:ss.0",
        [48] = "##0.0E+0",
        [49] = "@"
    }.ToFrozenDictionary();

    private static readonly FrozenSet<int> BuiltInDateIds =
        new HashSet<int> { 14, 15, 16, 17, 18, 19, 20, 21, 22, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 45, 46, 47, 50, 51, 52, 53, 54, 55, 56, 57, 58 }.ToFrozenSet();

    public static string FormatNumeric(
        double value,
        int numFmtId,
        Dictionary<int, string> customNumFmts,
        bool isDate1904)
    {
        string? code = ResolveFormatCode(numFmtId, customNumFmts);
        if (string.IsNullOrWhiteSpace(code) ||
            string.Equals(code, "General", StringComparison.OrdinalIgnoreCase) ||
            code == "@")
        {
            return FormatGeneralNumber(value);
        }

        string section = SelectFormatSection(code, value, out bool negateMagnitude);
        string cleaned = StripColorAndLocaleBrackets(section, out string? bracketCurrency);

        if (IsDateFormat(numFmtId, cleaned))
            return FormatExcelDate(value, cleaned, isDate1904);

        double mag = negateMagnitude ? Math.Abs(value) : value;
        bool isNegativeSingleSection = value < 0.0 && !negateMagnitude && CountSections(code) == 1;
        return FormatNumberSection(isNegativeSingleSection ? Math.Abs(value) : mag, cleaned, bracketCurrency, isNegativeSingleSection);
    }

    private static string? ResolveFormatCode(int numFmtId, Dictionary<int, string> customNumFmts)
    {
        if (customNumFmts.TryGetValue(numFmtId, out string? custom)) return custom;
        return BuiltInFormats.TryGetValue(numFmtId, out string? builtIn) ? builtIn : null;
    }

    private static string FormatGeneralNumber(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);
        if (Math.Abs(value) < 1e-12) return "0";
        double rounded = Math.Round(value, 10);
        if (Math.Abs(rounded - Math.Round(rounded)) < 1e-10 && Math.Abs(rounded) < 1e15)
            return ((long)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        return rounded.ToString("G12", CultureInfo.InvariantCulture);
    }

    private static int CountSections(string code)
    {
        int count = 1;
        bool inQuotes = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '\\' && i + 1 < code.Length) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (!inQuotes && c == ';') count++;
        }
        return count;
    }

    private static string SelectFormatSection(string code, double value, out bool usesNegativeSection)
    {
        usesNegativeSection = false;
        var sections = new List<string>(4);
        int start = 0;
        bool inQuotes = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '\\' && i + 1 < code.Length) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (!inQuotes && c == ';')
            {
                sections.Add(code[start..i]);
                start = i + 1;
            }
        }
        sections.Add(code[start..]);

        if (value < 0.0 && sections.Count >= 2 && !string.IsNullOrEmpty(sections[1]))
        {
            usesNegativeSection = true;
            return sections[1];
        }
        if (Math.Abs(value) < 1e-12 && sections.Count >= 3 && !string.IsNullOrEmpty(sections[2]))
        {
            return sections[2];
        }
        return sections[0];
    }

    private static string StripColorAndLocaleBrackets(string section, out string? bracketCurrency)
    {
        bracketCurrency = null;
        var sb = new StringBuilder(section.Length);
        bool inQuotes = false;
        for (int i = 0; i < section.Length; i++)
        {
            char c = section[i];
            if (c == '\\' && i + 1 < section.Length) { sb.Append(c).Append(section[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; sb.Append(c); continue; }
            if (!inQuotes && c == '[')
            {
                int close = section.IndexOf(']', i + 1);
                if (close > i)
                {
                    ReadOnlySpan<char> inner = section.AsSpan(i + 1, close - i - 1);
                    if (inner.StartsWith("$", StringComparison.Ordinal))
                    {
                        int dash = inner.IndexOf('-');
                        ReadOnlySpan<char> sym = dash > 1 ? inner.Slice(1, dash - 1) : inner.Slice(1);
                        if (!sym.IsEmpty)
                        {
                            bracketCurrency = sym.ToString();
                            sb.Append('"').Append(bracketCurrency).Append('"');
                        }
                    }
                    else if (inner.Equals("h", StringComparison.OrdinalIgnoreCase) ||
                             inner.Equals("hh", StringComparison.OrdinalIgnoreCase) ||
                             inner.Equals("m", StringComparison.OrdinalIgnoreCase) ||
                             inner.Equals("mm", StringComparison.OrdinalIgnoreCase) ||
                             inner.Equals("s", StringComparison.OrdinalIgnoreCase) ||
                             inner.Equals("ss", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append('[').Append(inner).Append(']');
                    }
                    i = close;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool IsDateFormat(int numFmtId, string cleaned)
    {
        if (BuiltInDateIds.Contains(numFmtId)) return true;

        bool inQuotes = false;
        bool hasDateToken = false;
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (c == '\\' && i + 1 < cleaned.Length) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c == '[' && i + 2 < cleaned.Length)
            {
                int close = cleaned.IndexOf(']', i + 1);
                if (close > i)
                {
                    ReadOnlySpan<char> inner = cleaned.AsSpan(i + 1, close - i - 1);
                    if (inner.Equals("h", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("hh", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("m", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("mm", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("s", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("ss", StringComparison.OrdinalIgnoreCase))
                    {
                        hasDateToken = true;
                        i = close;
                        continue;
                    }
                }
            }
            if (c is '0' or '#' or '?' or '%') return false;
            if (c is 'y' or 'Y' or 'd' or 'D' or 'h' or 'H' or 's' or 'S') hasDateToken = true;
        }
        return hasDateToken;
    }

    private static bool HasElapsedDurationBracket(string fmt)
    {
        bool inQuotes = false;
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && i + 1 < fmt.Length) { i++; continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c == '[')
            {
                int close = fmt.IndexOf(']', i + 1);
                if (close > i)
                {
                    ReadOnlySpan<char> inner = fmt.AsSpan(i + 1, close - i - 1);
                    if (inner.Equals("h", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("hh", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("m", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("mm", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("s", StringComparison.OrdinalIgnoreCase) ||
                        inner.Equals("ss", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static string FormatExcelDate(double serial, string fmt, bool isDate1904)
    {
        double maxSerial = isDate1904 ? 2957003.0 : 2958465.0;
        double minSerial = isDate1904 ? -695055.0 : -693593.0;
        if (!double.IsFinite(serial) || serial < minSerial || serial > maxSerial)
            return FormatGeneralNumber(serial);

        bool isElapsed = HasElapsedDurationBracket(fmt);
        double effectiveDays = isElapsed ? Math.Abs(serial) : serial;
        if (effectiveDays < minSerial || effectiveDays > maxSerial)
            return FormatGeneralNumber(serial);

        bool isExcel1900Feb29 = !isDate1904 && !isElapsed && serial >= 60.0 && serial < 61.0;
        long totalWholeSecs = (long)Math.Round(Math.Abs(serial) * 86400.0, MidpointRounding.AwayFromZero);
        long elapsedHours = totalWholeSecs / 3600;
        long elapsedMinutesTotal = totalWholeSecs / 60;
        int elapsedMinutePart = (int)((totalWholeSecs % 3600) / 60);
        int elapsedSecondPart = (int)(totalWholeSecs % 60);

        DateTime epoch = isDate1904
            ? new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)
            : (serial >= 60.0
                ? new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified)
                : new DateTime(1899, 12, 31, 0, 0, 0, DateTimeKind.Unspecified));

        DateTime dt = epoch.AddDays(effectiveDays);
        bool hasAmPm = !isElapsed && (fmt.Contains("AM/PM", StringComparison.OrdinalIgnoreCase) ||
                       fmt.Contains("A/P", StringComparison.OrdinalIgnoreCase));

        var sb = new StringBuilder(fmt.Length + 8);
        if (isElapsed && serial < 0.0)
            sb.Append('-');

        bool inQuotes = false;
        bool sawHour = false;

        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && i + 1 < fmt.Length) { sb.Append(fmt[++i]); continue; }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) { sb.Append(c); continue; }
            if (c is '_' or '*' && i + 1 < fmt.Length) { i++; continue; }

            if (c == '[')
            {
                int close = fmt.IndexOf(']', i + 1);
                if (close > i)
                {
                    ReadOnlySpan<char> inner = fmt.AsSpan(i + 1, close - i - 1);
                    if (inner.Equals("h", StringComparison.OrdinalIgnoreCase) || inner.Equals("hh", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append(inner.Length >= 2 ? elapsedHours.ToString("00", CultureInfo.InvariantCulture) : elapsedHours.ToString(CultureInfo.InvariantCulture));
                        sawHour = true;
                        i = close;
                        continue;
                    }
                    if (inner.Equals("m", StringComparison.OrdinalIgnoreCase) || inner.Equals("mm", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append(inner.Length >= 2 ? elapsedMinutesTotal.ToString("00", CultureInfo.InvariantCulture) : elapsedMinutesTotal.ToString(CultureInfo.InvariantCulture));
                        sawHour = false;
                        i = close;
                        continue;
                    }
                    if (inner.Equals("s", StringComparison.OrdinalIgnoreCase) || inner.Equals("ss", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append(inner.Length >= 2 ? totalWholeSecs.ToString("00", CultureInfo.InvariantCulture) : totalWholeSecs.ToString(CultureInfo.InvariantCulture));
                        sawHour = false;
                        i = close;
                        continue;
                    }
                }
            }

            if (fmt.AsSpan(i).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(dt.Hour < 12 ? "AM" : "PM");
                i += 4;
                continue;
            }
            if (fmt.AsSpan(i).StartsWith("A/P", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(dt.Hour < 12 ? "A" : "P");
                i += 2;
                continue;
            }

            char lower = char.ToLowerInvariant(c);
            if (lower is 'y' or 'm' or 'd' or 'h' or 's')
            {
                int runStart = i;
                while (i + 1 < fmt.Length && char.ToLowerInvariant(fmt[i + 1]) == lower) i++;
                int len = i - runStart + 1;

                switch (lower)
                {
                    case 'y':
                        sb.Append(len <= 2 ? dt.ToString("yy", CultureInfo.InvariantCulture) : dt.ToString("yyyy", CultureInfo.InvariantCulture));
                        sawHour = false;
                        break;
                    case 'd':
                        if (isExcel1900Feb29)
                        {
                            sb.Append(len switch
                            {
                                1 or 2 => "29",
                                3 => "Wed",
                                _ => "Wednesday"
                            });
                        }
                        else
                        {
                            sb.Append(len switch
                            {
                                1 => dt.Day.ToString(CultureInfo.InvariantCulture),
                                2 => dt.Day.ToString("00", CultureInfo.InvariantCulture),
                                3 => dt.ToString("ddd", CultureInfo.InvariantCulture),
                                _ => dt.ToString("dddd", CultureInfo.InvariantCulture)
                            });
                        }
                        sawHour = false;
                        break;
                    case 'h':
                        int hr = hasAmPm ? (dt.Hour % 12 == 0 ? 12 : dt.Hour % 12) : dt.Hour;
                        sb.Append(len >= 2 ? hr.ToString("00", CultureInfo.InvariantCulture) : hr.ToString(CultureInfo.InvariantCulture));
                        sawHour = true;
                        break;
                    case 's':
                        int sec = isElapsed ? elapsedSecondPart : dt.Second;
                        sb.Append(len >= 2 ? sec.ToString("00", CultureInfo.InvariantCulture) : sec.ToString(CultureInfo.InvariantCulture));
                        sawHour = false;
                        break;
                    case 'm':
                        bool isMinutes = sawHour || NextNonSepIsSecond(fmt, i + 1);
                        if (isMinutes)
                        {
                            int min = isElapsed ? elapsedMinutePart : dt.Minute;
                            sb.Append(len >= 2 ? min.ToString("00", CultureInfo.InvariantCulture) : min.ToString(CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(len switch
                            {
                                1 => dt.Month.ToString(CultureInfo.InvariantCulture),
                                2 => dt.Month.ToString("00", CultureInfo.InvariantCulture),
                                3 => dt.ToString("MMM", CultureInfo.InvariantCulture),
                                _ => dt.ToString("MMMM", CultureInfo.InvariantCulture)
                            });
                        }
                        sawHour = false;
                        break;
                }
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static bool NextNonSepIsSecond(string fmt, int pos)
    {
        for (int i = pos; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c is ':' or ' ') continue;
            return c is 's' or 'S';
        }
        return false;
    }

    private static string FormatNumberSection(double absOrSignedValue, string fmt, string? bracketCurrency, bool prependMinus)
    {
        var prefix = new StringBuilder();
        var suffix = new StringBuilder();
        bool inQuotes = false;
        bool seenNumPlaceholder = false;
        bool seenDecimal = false;
        bool useThousands = false;
        bool useScientific = false;
        int percentCount = 0;
        int minIntDigits = 0;
        int minFracDigits = 0;
        int maxFracDigits = 0;
        int pendingCommas = 0;
        int trailingScalingCommas = 0;

        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c == '\\' && i + 1 < fmt.Length)
            {
                char lit = fmt[++i];
                if (!seenNumPlaceholder) prefix.Append(lit); else suffix.Append(lit);
                continue;
            }
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes)
            {
                if (!seenNumPlaceholder) prefix.Append(c); else suffix.Append(c);
                continue;
            }
            if (c == '_' && i + 1 < fmt.Length) { i++; continue; }
            if (c == '*' && i + 1 < fmt.Length) { i++; continue; }

            if (c is '0' or '#' or '?')
            {
                seenNumPlaceholder = true;
                if (!seenDecimal && pendingCommas > 0)
                {
                    useThousands = true;
                }
                pendingCommas = 0;
                if (!seenDecimal)
                {
                    if (c == '0') minIntDigits++;
                }
                else
                {
                    maxFracDigits++;
                    if (c == '0') minFracDigits++;
                }
            }
            else if (c == '.' && !seenDecimal)
            {
                seenNumPlaceholder = true;
                seenDecimal = true;
                trailingScalingCommas += pendingCommas;
                pendingCommas = 0;
            }
            else if (c == ',' && seenNumPlaceholder)
            {
                pendingCommas++;
            }
            else if (c == '%')
            {
                percentCount++;
                suffix.Append('%');
            }
            else if ((c is 'E' or 'e') && i + 1 < fmt.Length && fmt[i + 1] is '+' or '-')
            {
                useScientific = true;
                break;
            }
            else
            {
                if (!seenNumPlaceholder) prefix.Append(c); else suffix.Append(c);
            }
        }

        trailingScalingCommas += pendingCommas;

        double val = absOrSignedValue;
        for (int p = 0; p < percentCount; p++) val *= 100.0;
        for (int k = 0; k < trailingScalingCommas; k++) val /= 1000.0;

        string numText;
        if (useScientific)
        {
            numText = val.ToString(string.Create(CultureInfo.InvariantCulture, $"E{Math.Max(1, minFracDigits)}"), CultureInfo.InvariantCulture);
        }
        else
        {
            var fmtSb = new StringBuilder(16);
            if (useThousands) fmtSb.Append("#,##");
            fmtSb.Append(minIntDigits > 0 ? new string('0', Math.Min(minIntDigits, 12)) : "0");
            if (maxFracDigits > 0)
            {
                fmtSb.Append('.');
                if (minFracDigits > 0) fmtSb.Append('0', Math.Min(minFracDigits, 10));
                if (maxFracDigits > minFracDigits) fmtSb.Append('#', Math.Min(maxFracDigits - minFracDigits, 10));
            }
            numText = val.ToString(fmtSb.ToString(), CultureInfo.InvariantCulture);
        }

        string pre = prefix.ToString();
        string suf = suffix.ToString();
        if (string.IsNullOrEmpty(pre) && !string.IsNullOrEmpty(bracketCurrency)) pre = bracketCurrency;
        return prependMinus ? "-" + pre + numText + suf : pre + numText + suf;
    }
}
