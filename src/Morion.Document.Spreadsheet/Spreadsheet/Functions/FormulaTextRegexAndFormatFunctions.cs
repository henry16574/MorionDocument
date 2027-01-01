using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace Morion.Document.Spreadsheet;

internal static class FormulaTextRegexAndFormatFunctions
{
    private const int MaxCachedUserRegexCount = 128;
    private const int MaxCachedUserRegexPatternLength = 2048;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly ConcurrentDictionary<(string Pattern, RegexOptions Options), Regex> s_userRegexCache = new();

    internal static Regex GetOrCreateUserRegex(string pattern, RegexOptions options)
    {
        if (pattern.Length <= MaxCachedUserRegexPatternLength && s_userRegexCache.TryGetValue((pattern, options), out Regex? cached))
        {
            return cached;
        }

        var compiled = new Regex(pattern, options, RegexTimeout);
        if (pattern.Length <= MaxCachedUserRegexPatternLength)
        {
            if (s_userRegexCache.Count >= MaxCachedUserRegexCount)
            {
                s_userRegexCache.Clear();
            }

            s_userRegexCache.TryAdd((pattern, options), compiled);
        }

        return compiled;
    }

    private static readonly string[] ThaiDigits =
        ["ศูนย์", "หนึ่ง", "สอง", "สาม", "สี่", "ห้า", "หก", "เจ็ด", "แปด", "เก้า"];

    private static readonly string[] ThaiPositions =
        ["", "สิบ", "ร้อย", "พัน", "หมื่น", "แสน"];

    internal static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["VALUE"] = FnValue;
        map["NUMBERVALUE"] = FnNumberValue;
        map["TEXT"] = FnText;
        map["FIXED"] = FnFixed;
        map["DOLLAR"] = FnDollar;
        map["VALUETOTEXT"] = FnValueToText;
        map["ARRAYTOTEXT"] = FnArrayToText;
        map["BAHTTEXT"] = FnBahtText;
        map["ENCODEURL"] = FnEncodeUrl;
        map["FILTERXML"] = FnFilterXml;
        map["REGEXTEST"] = FnRegexTest;
        map["REGEXEXTRACT"] = FnRegexExtract;
        map["REGEXREPLACE"] = FnRegexReplace;
    }

    private static FormulaValue FnValue(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            item => ParseExcelValue(item, ctx.IsDate1904),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue ParseExcelValue(FormulaValue item, bool isDate1904)
    {
        if (item.IsError) return item;
        if (item.Kind == FormulaValueKind.Number) return item;
        if (item.Kind == FormulaValueKind.Empty) return FormulaValue.FromNumber(0.0);
        if (item.Kind != FormulaValueKind.Text) return FormulaValue.FromError(FormulaValue.ValueError);

        string raw = item.TextValue.Trim();
        if (raw.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        bool negative = false;
        if (raw.Length >= 2 && raw[0] == '(' && raw[^1] == ')')
        {
            negative = true;
            raw = raw[1..^1].Trim();
        }

        int percentCount = 0;
        while (raw.EndsWith('%'))
        {
            percentCount++;
            raw = raw[..^1].TrimEnd();
        }

        if (raw.StartsWith('$')) raw = raw[1..].TrimStart();
        else if (raw.StartsWith("-$", StringComparison.Ordinal)) { negative = !negative; raw = raw[2..].TrimStart(); }
        else if (raw.StartsWith("+$", StringComparison.Ordinal)) raw = raw[2..].TrimStart();

        if (double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double num) &&
            double.IsFinite(num))
        {
            if (negative) num = -num;
            for (int i = 0; i < percentCount; i++) num /= 100.0;
            return FormulaValue.FromNumber(num);
        }

        if (percentCount == 0 && !negative)
        {
            if (FormulaDateTimeFunctions.TryParseExcelDateString(item.TextValue, isDate1904, includeTime: true, out double dateSerial))
            {
                return FormulaValue.FromNumber(dateSerial);
            }

            if (FormulaDateTimeFunctions.TryParseExcelTimeString(item.TextValue, out double timeSerial))
            {
                return FormulaValue.FromNumber(timeSerial);
            }
        }

        return FormulaValue.FromError(FormulaValue.ValueError);
    }

    private static FormulaValue FnNumberValue(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet).AsScalar();
        if (tv.IsError) return tv;
        if (tv.Kind == FormulaValueKind.Number) return tv;
        if (tv.Kind == FormulaValueKind.Empty) return FormulaValue.FromNumber(0.0);
        if (tv.Kind != FormulaValueKind.Text) return FormulaValue.FromError(FormulaValue.ValueError);

        char decSep = '.';
        if (args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue dv = ctx.Eval(args[1], sheet).AsScalar();
            if (dv.IsError) return dv;
            string ds = dv.AsString();
            if (ds.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);
            decSep = ds[0];
        }

        char grpSep = decSep == ',' ? '.' : ',';
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue gv = ctx.Eval(args[2], sheet).AsScalar();
            if (gv.IsError) return gv;
            string gs = gv.AsString();
            if (gs.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);
            grpSep = gs[0];
        }

        if (decSep == grpSep) return FormulaValue.FromError(FormulaValue.ValueError);

        var cleaned = new StringBuilder(tv.TextValue.Length);
        for (int i = 0; i < tv.TextValue.Length; i++)
        {
            char c = tv.TextValue[i];
            if (!char.IsWhiteSpace(c)) cleaned.Append(c);
        }

        string s = cleaned.ToString();
        if (s.Length == 0) return FormulaValue.FromNumber(0.0);

        int pctCount = 0;
        while (s.EndsWith('%'))
        {
            pctCount++;
            s = s[..^1];
        }
        if (s.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        int decIdx = s.IndexOf(decSep);
        if (decIdx >= 0 && s.IndexOf(decSep, decIdx + 1) >= 0)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int lastGrp = s.LastIndexOf(grpSep);
        if (decIdx >= 0 && lastGrp > decIdx)
            return FormulaValue.FromError(FormulaValue.ValueError);

        var normalized = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == grpSep) continue;
            normalized.Append(c == decSep ? '.' : c);
        }

        if (!double.TryParse(normalized.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double result) ||
            !double.IsFinite(result))
            return FormulaValue.FromError(FormulaValue.ValueError);

        for (int i = 0; i < pctCount; i++) result /= 100.0;
        return FormulaValue.FromNumber(result);
    }

    private static FormulaValue FnText(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vv = ctx.Eval(args[0], sheet);
        FormulaValue fv = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(
            vv,
            fv,
            (val, fmt) =>
            {
                if (val.IsError) return val;
                if (fmt.IsError) return fmt;
                return FormulaExcelFormatEngine.Format(val, fmt.AsString(), ctx.IsDate1904);
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnFixed(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue nv = ctx.Eval(args[0], sheet).AsScalar();
        if (nv.IsError) return nv;
        if (!nv.TryAsNumber(out double num)) return FormulaValue.FromError(FormulaValue.ValueError);

        double decRaw = 2.0;
        if (args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue dv = ctx.Eval(args[1], sheet).AsScalar();
            if (dv.IsError) return dv;
            if (!dv.TryAsNumber(out double dd)) return FormulaValue.FromError(FormulaValue.ValueError);
            decRaw = Math.Truncate(dd);
        }

        if (decRaw > 127.0) return FormulaValue.FromError(FormulaValue.ValueError);

        bool noCommas = false;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue cv = ctx.Eval(args[2], sheet).AsScalar();
            if (cv.IsError) return cv;
            if (!cv.TryAsBoolean(out noCommas)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        FormulaValue roundedVal = SpreadsheetFormulaEvaluator.RoundDoubleCore(num, decRaw, mode: 0);
        if (roundedVal.IsError) return roundedVal;
        double rounded = roundedVal.NumberValue;
        int displayDec = decRaw > 0.0 ? (int)decRaw : 0;
        return FormulaValue.FromText(FormatFixedDecimals(rounded, displayDec, useThousands: !noCommas));
    }

    private static FormulaValue FnDollar(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue nv = ctx.Eval(args[0], sheet).AsScalar();
        if (nv.IsError) return nv;
        if (!nv.TryAsNumber(out double num)) return FormulaValue.FromError(FormulaValue.ValueError);

        double decRaw = 2.0;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue dv = ctx.Eval(args[1], sheet).AsScalar();
            if (dv.IsError) return dv;
            if (!dv.TryAsNumber(out double dd)) return FormulaValue.FromError(FormulaValue.ValueError);
            decRaw = Math.Truncate(dd);
        }

        if (decRaw > 127.0) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue roundedVal = SpreadsheetFormulaEvaluator.RoundDoubleCore(num, decRaw, mode: 0);
        if (roundedVal.IsError) return roundedVal;
        double rounded = roundedVal.NumberValue;
        int displayDec = decRaw > 0.0 ? (int)decRaw : 0;
        string formatted = FormatFixedDecimals(Math.Abs(rounded), displayDec, useThousands: true);
        return FormulaValue.FromText(rounded < 0.0 ? $"(${formatted})" : $"${formatted}");
    }

    private static string FormatFixedDecimals(double value, int displayDec, bool useThousands)
    {
        string prefix = useThousands ? "N" : "F";
        if (displayDec <= 99)
        {
            return value.ToString(prefix + displayDec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        string baseStr = value.ToString(prefix + "99", CultureInfo.InvariantCulture);
        return baseStr + new string('0', displayDec - 99);
    }

    private static FormulaValue FnValueToText(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue vv = ctx.Eval(args[0], sheet);
        FormulaValue fv = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(0.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(vv, fv, static (val, fmtVal) =>
        {
            if (fmtVal.IsError) return fmtVal;
            if (!fmtVal.TryAsNumber(out double fd)) return FormulaValue.FromError(FormulaValue.ValueError);
            int mode = (int)Math.Truncate(fd);
            if (mode is not (0 or 1)) return FormulaValue.FromError(FormulaValue.ValueError);
            return FormulaValue.FromText(FormatValueToText(val, strict: mode == 1));
        }, ctx.Options.MaxArrayElements, propagateErrors: false);
    }

    private static FormulaValue FnArrayToText(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        int mode = 0;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue fv = ctx.Eval(args[1], sheet).AsScalar();
            if (fv.IsError) return fv;
            if (!fv.TryAsNumber(out double fd)) return FormulaValue.FromError(FormulaValue.ValueError);
            mode = (int)Math.Truncate(fd);
            if (mode is not (0 or 1)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        var sb = new StringBuilder();
        if (mode == 1)
        {
            sb.Append('{');
            for (int r = 0; r < rows; r++)
            {
                if (r > 0) sb.Append(';');
                for (int c = 0; c < cols; c++)
                {
                    if (c > 0) sb.Append(',');
                    sb.Append(FormatValueToText(mat[r, c], strict: true));
                }
            }
            sb.Append('}');
        }
        else
        {
            bool first = true;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (!first) sb.Append(", ");
                    sb.Append(FormatValueToText(mat[r, c], strict: false));
                    first = false;
                }
            }
        }

        return FormulaValue.FromText(sb.ToString());
    }

    private static string FormatValueToText(FormulaValue v, bool strict)
    {
        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
        return v.Kind switch
        {
            FormulaValueKind.Text => strict ? $"\"{v.TextValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : v.TextValue,
            FormulaValueKind.Empty => strict ? "\"\"" : string.Empty,
            FormulaValueKind.Boolean => v.BooleanValue ? "TRUE" : "FALSE",
            FormulaValueKind.Number => v.NumberValue.ToString("G15", CultureInfo.InvariantCulture),
            FormulaValueKind.Error => v.ErrorCode,
            _ => FormulaValue.CalcError
        };
    }

    private static FormulaValue FnBahtText(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            if (!item.TryAsNumber(out double d)) return FormulaValue.FromError(FormulaValue.ValueError);
            if (Math.Abs(d) > 999_999_999_999_999.0) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromText(ConvertToBahtText(d));
        }, ctx.Options.MaxArrayElements);
    }

    private static string ConvertToBahtText(double value)
    {
        double rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        bool neg = rounded < 0;
        decimal abs = Math.Abs((decimal)rounded);
        long baht = (long)Math.Truncate(abs);
        int satang = (int)Math.Round((abs - baht) * 100m, 0, MidpointRounding.AwayFromZero);

        var sb = new StringBuilder();
        if (neg && (baht > 0 || satang > 0)) sb.Append("ลบ");

        if (baht == 0 && satang == 0)
        {
            sb.Append("ศูนย์บาทถ้วน");
            return sb.ToString();
        }

        if (baht > 0)
        {
            AppendThaiInteger(sb, baht);
            sb.Append("บาท");
        }

        if (satang == 0)
        {
            sb.Append("ถ้วน");
        }
        else
        {
            AppendThaiInteger(sb, satang);
            sb.Append("สตางค์");
        }

        return sb.ToString();
    }

    private static void AppendThaiInteger(StringBuilder sb, long n)
    {
        if (n >= 1_000_000)
        {
            AppendThaiInteger(sb, n / 1_000_000);
            sb.Append("ล้าน");
            long rem = n % 1_000_000;
            if (rem > 0) AppendThaiSixDigits(sb, rem, hasHigherGroup: true);
            return;
        }
        AppendThaiSixDigits(sb, n, hasHigherGroup: false);
    }

    private static void AppendThaiSixDigits(StringBuilder sb, long n, bool hasHigherGroup)
    {
        string digits = n.ToString(CultureInfo.InvariantCulture);
        int len = digits.Length;
        for (int i = 0; i < len; i++)
        {
            int d = digits[i] - '0';
            if (d == 0) continue;
            int pos = len - 1 - i;
            if (pos == 0 && d == 1 && (len > 1 || hasHigherGroup)) sb.Append("เอ็ด");
            else if (pos == 1 && d == 2) sb.Append("ยี่สิบ");
            else if (pos == 1 && d == 1) sb.Append("สิบ");
            else
            {
                sb.Append(ThaiDigits[d]);
                sb.Append(ThaiPositions[pos]);
            }
        }
    }

    private static FormulaValue FnEncodeUrl(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item => item.IsError ? item : FormulaValue.FromText(Uri.EscapeDataString(item.AsString())),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnFilterXml(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue xmlVal = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue xpVal = ctx.Eval(args[1], sheet).AsScalar();
        if (xmlVal.IsError) return xmlVal;
        if (xpVal.IsError) return xpVal;

        string xml = xmlVal.AsString();
        string xpath = xpVal.AsString();
        if (string.IsNullOrWhiteSpace(xml) || string.IsNullOrWhiteSpace(xpath))
            return FormulaValue.FromError(FormulaValue.ValueError);

        try
        {
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(xml), writable: false);
            XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
            object? evaluated = doc.XPathEvaluate(xpath);

            if (evaluated is bool b) return FormulaValue.FromBoolean(b);
            if (evaluated is double d) return FormulaValue.FromNumber(d);
            if (evaluated is string s) return FormulaValue.FromText(s);

            if (evaluated is IEnumerable seq)
            {
                var items = new List<string>();
                foreach (object? node in seq)
                {
                    if (node is XElement el) items.Add(el.Value);
                    else if (node is XAttribute attr) items.Add(attr.Value);
                    else if (node is XText txt) items.Add(txt.Value);
                    else if (node is not null) items.Add(node.ToString() ?? string.Empty);
                }

                if (items.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
                if (items.Count == 1) return FormulaValue.FromText(items[0]);
                if (items.Count > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

                var matrix = new FormulaValue[items.Count, 1];
                for (int i = 0; i < items.Count; i++) matrix[i, 0] = FormulaValue.FromText(items[i]);
                return FormulaValue.WrapArray(matrix);
            }

            return FormulaValue.FromError(FormulaValue.ValueError);
        }
        catch (XmlException) { return FormulaValue.FromError(FormulaValue.ValueError); }
        catch (XPathException) { return FormulaValue.FromError(FormulaValue.ValueError); }
        catch (InvalidOperationException) { return FormulaValue.FromError(FormulaValue.ValueError); }
    }

    private static FormulaValue FnRegexTest(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        FormulaValue pv = ctx.Eval(args[1], sheet);
        FormulaValue cv = args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[2], sheet)
            : FormulaValue.FromNumber(0.0);

        return FormulaTextFunctions.BroadcastTernary(tv, pv, cv, static (t, p, c) =>
        {
            if (t.IsError) return t;
            if (p.IsError) return p;
            if (c.IsError) return c;
            if (!TryParseRegexOptions(c, out RegexOptions opts)) return FormulaValue.FromError(FormulaValue.ValueError);

            try
            {
                bool matched = GetOrCreateUserRegex(p.AsString(), opts).IsMatch(t.AsString());
                return FormulaValue.FromBoolean(matched);
            }
            catch (ArgumentException) { return FormulaValue.FromError(FormulaValue.ValueError); }
            catch (RegexMatchTimeoutException) { return FormulaValue.FromError(FormulaValue.ValueError); }
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnRegexExtract(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue pv = ctx.Eval(args[1], sheet).AsScalar();
        if (tv.IsError) return tv;
        if (pv.IsError) return pv;

        int returnMode = 0;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mv = ctx.Eval(args[2], sheet).AsScalar();
            if (mv.IsError) return mv;
            if (!mv.TryAsNumber(out double md)) return FormulaValue.FromError(FormulaValue.ValueError);
            returnMode = (int)Math.Truncate(md);
            if (returnMode is < 0 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        RegexOptions opts = RegexOptions.CultureInvariant;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue cv = ctx.Eval(args[3], sheet).AsScalar();
            if (cv.IsError) return cv;
            if (!TryParseRegexOptions(cv, out opts)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        try
        {
            Regex regex = GetOrCreateUserRegex(pv.AsString(), opts);
            string text = tv.AsString();

            if (returnMode == 0)
            {
                Match m = regex.Match(text);
                return m.Success ? FormulaValue.FromText(m.Value) : FormulaValue.FromError(FormulaValue.NotAvailableError);
            }

            if (returnMode == 1)
            {
                MatchCollection matches = regex.Matches(text);
                if (matches.Count == 0) return FormulaValue.FromError(FormulaValue.NotAvailableError);
                if (matches.Count > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);
                if (matches.Count == 1) return FormulaValue.FromText(matches[0].Value);
                var arr = new FormulaValue[1, matches.Count];
                for (int i = 0; i < matches.Count; i++) arr[0, i] = FormulaValue.FromText(matches[i].Value);
                return FormulaValue.WrapArray(arr);
            }

            Match first = regex.Match(text);
            if (!first.Success || first.Groups.Count <= 1)
                return FormulaValue.FromError(FormulaValue.NotAvailableError);

            int groupCount = first.Groups.Count - 1;
            if (groupCount == 1) return FormulaValue.FromText(first.Groups[1].Success ? first.Groups[1].Value : string.Empty);
            var groups = new FormulaValue[1, groupCount];
            for (int g = 0; g < groupCount; g++)
            {
                Group grp = first.Groups[g + 1];
                groups[0, g] = FormulaValue.FromText(grp.Success ? grp.Value : string.Empty);
            }
            return FormulaValue.WrapArray(groups);
        }
        catch (ArgumentException) { return FormulaValue.FromError(FormulaValue.ValueError); }
        catch (RegexMatchTimeoutException) { return FormulaValue.FromError(FormulaValue.ValueError); }
    }

    private static FormulaValue FnRegexReplace(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue pv = ctx.Eval(args[1], sheet).AsScalar();
        FormulaValue rv = ctx.Eval(args[2], sheet).AsScalar();
        if (tv.IsError) return tv;
        if (pv.IsError) return pv;
        if (rv.IsError) return rv;

        int occurrence = 0;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue ov = ctx.Eval(args[3], sheet).AsScalar();
            if (ov.IsError) return ov;
            if (!ov.TryAsNumber(out double od)) return FormulaValue.FromError(FormulaValue.ValueError);
            occurrence = (int)Math.Truncate(od);
        }

        RegexOptions opts = RegexOptions.CultureInvariant;
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue cv = ctx.Eval(args[4], sheet).AsScalar();
            if (cv.IsError) return cv;
            if (!TryParseRegexOptions(cv, out opts)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        try
        {
            Regex regex = GetOrCreateUserRegex(pv.AsString(), opts);
            string text = tv.AsString();
            string replacement = rv.AsString();

            if (occurrence == 0)
            {
                return FormulaValue.FromText(regex.Replace(text, replacement));
            }

            MatchCollection matches = regex.Matches(text);
            int targetIdx = occurrence > 0 ? occurrence - 1 : matches.Count + occurrence;
            if (targetIdx < 0 || targetIdx >= matches.Count) return FormulaValue.FromText(text);

            Match m = matches[targetIdx];
            string repText = m.Result(replacement);
            string replaced = string.Concat(text.AsSpan(0, m.Index), repText, text.AsSpan(m.Index + m.Length));
            return FormulaValue.FromText(replaced);
        }
        catch (ArgumentException) { return FormulaValue.FromError(FormulaValue.ValueError); }
        catch (RegexMatchTimeoutException) { return FormulaValue.FromError(FormulaValue.ValueError); }
    }

    private static bool TryParseRegexOptions(FormulaValue caseVal, out RegexOptions opts)
    {
        opts = RegexOptions.CultureInvariant;
        if (!caseVal.TryAsNumber(out double d)) return false;
        int mode = (int)Math.Truncate(d);
        if (mode == 0) return true;
        if (mode == 1) { opts |= RegexOptions.IgnoreCase; return true; }
        return false;
    }
}
