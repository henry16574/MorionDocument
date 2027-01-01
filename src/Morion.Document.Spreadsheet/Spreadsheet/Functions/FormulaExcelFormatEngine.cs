using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaExcelFormatEngine
{
    private const int MaxDynamicLocaleCacheEntries = 256;
    private static readonly FrozenDictionary<string, CultureInfo> s_knownLocaleMap = BuildKnownLocaleMap();
    private static readonly ConcurrentDictionary<string, CultureInfo?> s_dynamicLocaleCache = new(StringComparer.OrdinalIgnoreCase);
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
        string cleaned = StripConditionsAndExtractCurrency(section, out _, out string? bracketLocale);

        if (string.Equals(cleaned.Trim(), "General", StringComparison.OrdinalIgnoreCase))
        {
            double gVal = prependMinus ? num : Math.Abs(num);
            CultureInfo genCulture = TryResolveExcelLocale(bracketLocale) ?? CultureInfo.InvariantCulture;
            return FormulaValue.FromText(gVal.ToString("G15", genCulture));
        }

        if (IsDateTimeFormat(cleaned))
        {
            if (num < 0.0) return FormulaValue.FromError(FormulaValue.ValueError);
            return FormatDateTime(num, cleaned, bracketLocale, isDate1904);
        }

        return FormulaValue.FromText(FormatNumber(num, cleaned, bracketLocale, prependMinus));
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
        bool anyConditional = false;
        int elseIdx = -1;
        for (int i = 0; i < sections.Count && i < 3; i++)
        {
            if (TryEvaluateSectionCondition(sections[i], num, out bool hasCond, out bool matched) && hasCond)
            {
                anyConditional = true;
                if (matched)
                {
                    return sections[i];
                }
            }
            else if (elseIdx < 0)
            {
                elseIdx = i;
            }
        }

        if (anyConditional)
        {
            if (elseIdx >= 0)
            {
                prependMinus = num < 0;
                return sections[elseIdx];
            }

            return string.Empty;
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

    private static string StripConditionsAndExtractCurrency(string section, out string? currencySymbol, out string? localeCode)
    {
        currencySymbol = null;
        localeCode = null;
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

                        ReadOnlySpan<char> loc = dash >= 1 && dash + 1 < inner.Length ? inner[(dash + 1)..].Trim() : ReadOnlySpan<char>.Empty;
                        if (!loc.IsEmpty)
                        {
                            localeCode = loc.ToString();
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

    private static FrozenDictionary<string, CultureInfo> BuildKnownLocaleMap()
    {
        var map = new Dictionary<string, CultureInfo>(64, StringComparer.OrdinalIgnoreCase);
        ReadOnlySpan<(uint Lcid, string Tag)> pairs =
        [
            (0x0409, "en-US"), (0x0809, "en-GB"), (0x0C09, "en-AU"), (0x1009, "en-CA"),
            (0x0407, "de-DE"), (0x0807, "de-DE"), (0x0C07, "de-DE"),
            (0x040C, "fr-FR"), (0x080C, "fr-FR"), (0x0C0C, "fr-FR"),
            (0x040A, "es-ES"), (0x080A, "es-ES"), (0x0C0A, "es-ES"),
            (0x0410, "it-IT"), (0x0413, "nl-NL"), (0x0416, "pt-BR"), (0x0816, "pt-PT"),
            (0x0419, "ru-RU"), (0x0411, "ja-JP"), (0x0412, "ko-KR"),
            (0x0404, "zh-TW"), (0x0C04, "zh-TW"), (0x0804, "zh-CN"), (0x1004, "zh-CN"),
            (0x041D, "sv-SE"), (0x0415, "pl-PL"), (0x041F, "tr-TR")
        ];

        foreach ((uint lcid, string tag) in pairs)
        {
            try
            {
                CultureInfo ci = CultureInfo.GetCultureInfo(tag);
                map[tag] = ci;
                map[lcid.ToString("X", CultureInfo.InvariantCulture)] = ci;
                map[lcid.ToString("X4", CultureInfo.InvariantCulture)] = ci;
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    internal static CultureInfo? TryResolveExcelLocale(string? localeCode)
    {
        if (string.IsNullOrEmpty(localeCode))
        {
            return null;
        }

        ReadOnlySpan<char> span = localeCode.AsSpan().Trim();
        if (span.IsEmpty)
        {
            return null;
        }

        FrozenDictionary<string, CultureInfo>.AlternateLookup<ReadOnlySpan<char>> fastLookup = s_knownLocaleMap.GetAlternateLookup<ReadOnlySpan<char>>();
        if (fastLookup.TryGetValue(span, out CultureInfo? cachedKnown))
        {
            return cachedKnown;
        }

        if (!span.Contains('-') && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rawLcid))
        {
            uint langId = rawLcid & 0xFFFFu;
            Span<char> hexBuf = stackalloc char[4];
            if (langId.TryFormat(hexBuf, out int written, "X4", CultureInfo.InvariantCulture) &&
                fastLookup.TryGetValue(hexBuf[..written], out CultureInfo? lcidCulture))
            {
                return lcidCulture;
            }

            return null;
        }

        string key = span.Length == localeCode.Length ? localeCode : span.ToString();
        if (s_dynamicLocaleCache.TryGetValue(key, out CultureInfo? dynamicCached))
        {
            return dynamicCached;
        }

        CultureInfo? resolved = ResolveDynamicBcp47Slow(key);
        if (s_dynamicLocaleCache.Count < MaxDynamicLocaleCacheEntries)
        {
            s_dynamicLocaleCache.TryAdd(key, resolved);
        }

        return resolved;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static CultureInfo? ResolveDynamicBcp47Slow(string tag)
    {
        try
        {
            CultureInfo ci = CultureInfo.GetCultureInfo(tag);
            if (ci.LCID == 0x1000 && !tag.Contains('-', StringComparison.Ordinal))
            {
                return null;
            }

            return ci;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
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
        string cleaned = StripConditionsAndExtractCurrency(section, out _, out _);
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

    private static FormulaValue FormatDateTime(double serial, string fmt, string? locale, bool isDate1904)
    {
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, isDate1904, out int year, out int month, out int day))
            return FormulaValue.FromError(FormulaValue.ValueError);

        DateTimeFormatInfo? localeDtf = TryResolveExcelLocale(locale)?.DateTimeFormat;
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
            if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(wholeDays, isDate1904, out year, out month, out day))
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }
            sun0Dow = FormulaDateTimeFunctions.GetExcelDayOfWeekSun0(wholeDays, isDate1904);
        }

        int intTotalSec = (int)Math.Floor(roundedSec);
        double subSec = roundedSec - intTotalSec;
        long roundedTotalSec = ((long)wholeDays * 86400L) + intTotalSec;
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
                    'h' => roundedTotalSec / 3600L,
                    'm' => roundedTotalSec / 60L,
                    _ => roundedTotalSec
                };
                sb.Append(elapsed.ToString("D" + width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
                continue;
            }

            if (tok.Equals("AM/PM", StringComparison.OrdinalIgnoreCase))
            {
                bool lower = char.IsLower(tok[0]);
                if (localeDtf is not null && !string.IsNullOrEmpty(localeDtf.AMDesignator) && !string.IsNullOrEmpty(localeDtf.PMDesignator))
                {
                    string desig = hour24 < 12 ? localeDtf.AMDesignator : localeDtf.PMDesignator;
                    sb.Append(lower ? desig.ToLowerInvariant() : desig);
                }
                else
                {
                    sb.Append(hour24 < 12 ? (lower ? "am" : "AM") : (lower ? "pm" : "PM"));
                }
                continue;
            }
            if (tok.Equals("A/P", StringComparison.OrdinalIgnoreCase))
            {
                bool lower = char.IsLower(tok[0]);
                sb.Append(hour24 < 12 ? (lower ? "a" : "A") : (lower ? "p" : "P"));
                continue;
            }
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
                    else if (len == 3) sb.Append(localeDtf is not null ? localeDtf.GetAbbreviatedDayName((DayOfWeek)sun0Dow) : ShortDays[sun0Dow]);
                    else sb.Append(localeDtf is not null ? localeDtf.GetDayName((DayOfWeek)sun0Dow) : LongDays[sun0Dow]);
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
                    else if (len == 3) sb.Append(localeDtf is not null ? localeDtf.GetAbbreviatedMonthName(month) : ShortMonths[month]);
                    else if (len == 4) sb.Append(localeDtf is not null ? localeDtf.GetMonthName(month) : LongMonths[month]);
                    else
                    {
                        string? localizedMonth = localeDtf?.GetMonthName(month);
                        string fullM = !string.IsNullOrEmpty(localizedMonth) ? localizedMonth : LongMonths[month];
                        sb.Append(fullM[0]);
                    }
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
}
