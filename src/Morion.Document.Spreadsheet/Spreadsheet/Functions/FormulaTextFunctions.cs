using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    static partial void RegisterTextDateFinFunctions(Dictionary<string, FormulaFunction> map)
    {
        FormulaTextFunctions.Register(map);
        FormulaTextRegexAndFormatFunctions.Register(map);
        FormulaDateTimeFunctions.Register(map);
        FormulaFinancialCoreFunctions.Register(map);
        FormulaFinancialBondsFunctions.Register(map);
    }
}

internal static class FormulaTextFunctions
{
    private const int MaxExcelTextLength = 32767;

    // Windows-1252 mapping for byte values 0x80..0x9F.
    private static readonly char[] Win1252HighChars =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178'
    ];

    internal static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["CONCAT"] = FnConcat;
        map["CONCATENATE"] = FnConcatenate;
        map["TEXTJOIN"] = FnTextJoin;
        map["TEXTSPLIT"] = FormulaTextSplitAndDbcsHelpers.FnTextSplit;
        map["TEXTBEFORE"] = static (c, s, a) => FormulaTextSplitAndDbcsHelpers.FnTextBeforeOrAfter(c, s, a, isBefore: true);
        map["TEXTAFTER"] = static (c, s, a) => FormulaTextSplitAndDbcsHelpers.FnTextBeforeOrAfter(c, s, a, isBefore: false);
        map["LEFT"] = static (c, s, a) => FnLeftOrRight(c, s, a, isLeft: true, isBytes: false);
        map["LEFTB"] = static (c, s, a) => FnLeftOrRight(c, s, a, isLeft: true, isBytes: true);
        map["RIGHT"] = static (c, s, a) => FnLeftOrRight(c, s, a, isLeft: false, isBytes: false);
        map["RIGHTB"] = static (c, s, a) => FnLeftOrRight(c, s, a, isLeft: false, isBytes: true);
        map["MID"] = static (c, s, a) => FnMid(c, s, a, isBytes: false);
        map["MIDB"] = static (c, s, a) => FnMid(c, s, a, isBytes: true);
        map["LEN"] = static (c, s, a) => FnLen(c, s, a, isBytes: false);
        map["LENB"] = static (c, s, a) => FnLen(c, s, a, isBytes: true);
        map["LOWER"] = FnLower;
        map["UPPER"] = FnUpper;
        map["PROPER"] = FnProper;
        map["TRIM"] = FnTrim;
        map["CLEAN"] = FnClean;
        map["FIND"] = static (c, s, a) => FnFindOrSearch(c, s, a, isSearch: false, isBytes: false);
        map["FINDB"] = static (c, s, a) => FnFindOrSearch(c, s, a, isSearch: false, isBytes: true);
        map["SEARCH"] = static (c, s, a) => FnFindOrSearch(c, s, a, isSearch: true, isBytes: false);
        map["SEARCHB"] = static (c, s, a) => FnFindOrSearch(c, s, a, isSearch: true, isBytes: true);
        map["SUBSTITUTE"] = FnSubstitute;
        map["REPLACE"] = static (c, s, a) => FnReplace(c, s, a, isBytes: false);
        map["REPLACEB"] = static (c, s, a) => FnReplace(c, s, a, isBytes: true);
        map["REPT"] = FnRept;
        map["EXACT"] = FnExact;
        map["CHAR"] = FnChar;
        map["CODE"] = FnCode;
        map["UNICHAR"] = FnUnichar;
        map["UNICODE"] = FnUnicode;
        map["T"] = FnT;
        map["N"] = FnN;
        map["ASC"] = FormulaTextSplitAndDbcsHelpers.FnAsc;
        map["DBCS"] = FormulaTextSplitAndDbcsHelpers.FnDbcs;
        map["JIS"] = FormulaTextSplitAndDbcsHelpers.FnDbcs;
        map["PHONETIC"] = FnPhonetic;
    }

    private static FormulaValue FnConcat(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        var sb = new StringBuilder();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is FormulaOmittedArgumentExpression) continue;
            FormulaValue? err = AppendFlattenedText(ctx, sheet, args[i], sb, items: null);
            if (err.HasValue) return err.Value;
        }
        return sb.Length > MaxExcelTextLength
            ? FormulaValue.FromError(FormulaValue.ValueError)
            : FormulaValue.FromText(sb.ToString());
    }

    private static FormulaValue FnConcatenate(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue acc = args[0] is FormulaOmittedArgumentExpression
            ? FormulaValue.FromText(string.Empty)
            : ctx.Eval(args[0], sheet);

        if (args.Count == 1)
        {
            return SpreadsheetFormulaEvaluator.BroadcastUnary(
                acc,
                static v => v.IsError ? v : FormulaValue.FromText(v.AsString()),
                ctx.Options.MaxArrayElements);
        }

        for (int i = 1; i < args.Count; i++)
        {
            FormulaValue next = args[i] is FormulaOmittedArgumentExpression
                ? FormulaValue.FromText(string.Empty)
                : ctx.Eval(args[i], sheet);

            acc = SpreadsheetFormulaEvaluator.BroadcastBinary(
                acc,
                next,
                static (l, r) =>
                {
                    if (l.IsError) return l;
                    if (r.IsError) return r;
                    string s = l.AsString() + r.AsString();
                    return s.Length > MaxExcelTextLength
                        ? FormulaValue.FromError(FormulaValue.ValueError)
                        : FormulaValue.FromText(s);
                },
                ctx.Options.MaxArrayElements);
        }

        return acc;
    }

    private static FormulaValue FnTextJoin(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 3) return FormulaValue.FromError(FormulaValue.ValueError);

        var delimiters = new List<string>();
        if (args[0] is FormulaOmittedArgumentExpression)
        {
            delimiters.Add(string.Empty);
        }
        else
        {
            FormulaValue? delimErr = AppendFlattenedText(ctx, sheet, args[0], sb: null, delimiters);
            if (delimErr.HasValue) return delimErr.Value;
            if (delimiters.Count == 0) delimiters.Add(string.Empty);
        }

        FormulaValue ignoreVal = ctx.Eval(args[1], sheet).AsScalar();
        if (ignoreVal.IsError) return ignoreVal;
        if (!ignoreVal.TryAsBoolean(out bool ignoreEmpty))
            return FormulaValue.FromError(FormulaValue.ValueError);

        var texts = new List<string>();
        for (int i = 2; i < args.Count; i++)
        {
            if (args[i] is FormulaOmittedArgumentExpression)
            {
                if (!ignoreEmpty) texts.Add(string.Empty);
                continue;
            }

            FormulaValue? err = AppendFlattenedText(ctx, sheet, args[i], sb: null, texts);
            if (err.HasValue) return err.Value;
        }

        var sb = new StringBuilder();
        int emitted = 0;
        for (int i = 0; i < texts.Count; i++)
        {
            string item = texts[i];
            if (ignoreEmpty && item.Length == 0) continue;
            if (emitted > 0)
            {
                sb.Append(delimiters[(emitted - 1) % delimiters.Count]);
            }
            sb.Append(item);
            emitted++;
            if (sb.Length > MaxExcelTextLength) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        return FormulaValue.FromText(sb.ToString());
    }

    private static FormulaValue? AppendFlattenedText(
        EvalContext ctx,
        string sheet,
        FormulaExpression expr,
        StringBuilder? sb,
        List<string>? items)
    {
        if (ctx.TryResolveReference(expr, sheet, out FormulaReference reference, out string? refErr))
        {
            for (int a = 0; a < reference.Areas.Count; a++)
            {
                FormulaArea area = reference.Areas[a];
                for (int r = area.StartRow; r <= area.EndRow; r++)
                {
                    for (int c = area.StartCol; c <= area.EndCol; c++)
                    {
                        FormulaValue v = ctx.EvaluateCell(area.SheetName, r, c);
                        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                        if (v.IsError) return v;
                        string s = v.AsString();
                        sb?.Append(s);
                        items?.Add(s);
                    }
                }
            }
            return null;
        }

        if (refErr is not null) return FormulaValue.FromError(refErr);

        FormulaValue val = ctx.Eval(expr, sheet);
        if (val.IsError) return val;
        if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
        {
            int rows = arr.GetLength(0);
            int cols = arr.GetLength(1);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    FormulaValue el = arr[r, c];
                    if (el.IsError) return el;
                    string s = el.AsString();
                    sb?.Append(s);
                    items?.Add(s);
                }
            }
            return null;
        }

        string scalarStr = val.AsString();
        sb?.Append(scalarStr);
        items?.Add(scalarStr);
        return null;
    }

    private static FormulaValue FnLeftOrRight(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool isLeft,
        bool isBytes)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        FormulaValue nv = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(tv, nv, (t, nVal) =>
        {
            if (t.IsError) return t;
            if (nVal.IsError) return nVal;
            if (!nVal.TryAsNumber(out double d) || d < 0 || !double.IsFinite(d)) return FormulaValue.FromError(FormulaValue.ValueError);
            double dt = Math.Truncate(d);
            if (dt == 0.0) return FormulaValue.FromText(string.Empty);
            string s = t.AsString();
            if (!isBytes)
            {
                if (dt >= s.Length) return FormulaValue.FromText(s);
                int count = (int)dt;
                return FormulaValue.FromText(isLeft ? s[..count] : s[^count..]);
            }
            int byteCount = dt >= int.MaxValue ? int.MaxValue : (int)dt;
            return FormulaValue.FromText(isLeft
                ? FormulaTextSplitAndDbcsHelpers.LeftBytes(s, byteCount)
                : FormulaTextSplitAndDbcsHelpers.RightBytes(s, byteCount));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnMid(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isBytes)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        FormulaValue sv = ctx.Eval(args[1], sheet);
        FormulaValue cv = ctx.Eval(args[2], sheet);

        return BroadcastTernary(tv, sv, cv, (t, sVal, cVal) =>
        {
            if (t.IsError) return t;
            if (sVal.IsError) return sVal;
            if (cVal.IsError) return cVal;
            if (!sVal.TryAsNumber(out double sd) || !cVal.TryAsNumber(out double cd) ||
                sd < 1 || cd < 0 || !double.IsFinite(sd) || !double.IsFinite(cd))
                return FormulaValue.FromError(FormulaValue.ValueError);

            string s = t.AsString();
            double st = Math.Truncate(sd);
            double ct = Math.Truncate(cd);
            if (ct == 0.0) return FormulaValue.FromText(string.Empty);
            if (!isBytes)
            {
                if (st > s.Length) return FormulaValue.FromText(string.Empty);
                int start0 = (int)st - 1;
                int avail = s.Length - start0;
                int count = ct >= avail ? avail : (int)ct;
                return FormulaValue.FromText(s.Substring(start0, count));
            }
            int totalBytes = FormulaTextSplitAndDbcsHelpers.GetDbcsStringByteLength(s);
            if (st > totalBytes) return FormulaValue.FromText(string.Empty);
            int start1 = (int)st;
            int byteCount = ct >= totalBytes ? totalBytes : (int)ct;
            return FormulaValue.FromText(FormulaTextSplitAndDbcsHelpers.MidBytes(s, start1, byteCount));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnLen(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isBytes)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, item =>
        {
            if (item.IsError) return item;
            string s = item.AsString();
            return FormulaValue.FromNumber(isBytes ? FormulaTextSplitAndDbcsHelpers.GetDbcsStringByteLength(s) : s.Length);
        }, ctx.Options.MaxArrayElements);
    }

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Implements the Excel LOWER() text function.")]
    private static FormulaValue FnLower(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item => item.IsError ? item : FormulaValue.FromText(item.AsString().ToLowerInvariant()),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnUpper(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item => item.IsError ? item : FormulaValue.FromText(item.AsString().ToUpperInvariant()),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnProper(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item =>
            {
                if (item.IsError) return item;
                string s = item.AsString();
                if (s.Length == 0) return FormulaValue.FromText(string.Empty);
                var sb = new StringBuilder(s.Length);
                bool startWord = true;
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (char.IsLetter(c))
                    {
                        sb.Append(startWord ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                        startWord = false;
                    }
                    else
                    {
                        sb.Append(c);
                        startWord = true;
                    }
                }
                return FormulaValue.FromText(sb.ToString());
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnTrim(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item =>
            {
                if (item.IsError) return item;
                string s = item.AsString().Trim(' ');
                var sb = new StringBuilder(s.Length);
                bool prevSpace = false;
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == ' ')
                    {
                        if (!prevSpace) { sb.Append(' '); prevSpace = true; }
                    }
                    else
                    {
                        sb.Append(c);
                        prevSpace = false;
                    }
                }
                return FormulaValue.FromText(sb.ToString());
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnClean(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            ctx.Eval(args[0], sheet),
            static item =>
            {
                if (item.IsError) return item;
                string s = item.AsString();
                var sb = new StringBuilder(s.Length);
                for (int i = 0; i < s.Length; i++)
                {
                    if (s[i] >= 32) sb.Append(s[i]);
                }
                return FormulaValue.FromText(sb.ToString());
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnFindOrSearch(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool isSearch,
        bool isBytes)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue fv = ctx.Eval(args[0], sheet);
        FormulaValue wv = ctx.Eval(args[1], sheet);
        FormulaValue sv = args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[2], sheet)
            : FormulaValue.FromNumber(1.0);

        return BroadcastTernary(fv, wv, sv, (f, w, sVal) =>
        {
            if (f.IsError) return f;
            if (w.IsError) return w;
            if (sVal.IsError) return sVal;
            if (!sVal.TryAsNumber(out double sd) || sd < 1 || !double.IsFinite(sd)) return FormulaValue.FromError(FormulaValue.ValueError);

            string findText = f.AsString();
            string withinText = w.AsString();
            double st = Math.Truncate(sd);

            int charStart0;
            if (isBytes)
            {
                int totalBytes = FormulaTextSplitAndDbcsHelpers.GetDbcsStringByteLength(withinText);
                if (st > totalBytes + 1) return FormulaValue.FromError(FormulaValue.ValueError);
                charStart0 = FormulaTextSplitAndDbcsHelpers.BytePosToCharIndex(withinText, (int)st);
            }
            else
            {
                if (st > withinText.Length + 1) return FormulaValue.FromError(FormulaValue.ValueError);
                charStart0 = (int)st - 1;
            }

            int foundChar0 = isSearch
                ? FormulaTextSplitAndDbcsHelpers.WildcardIndexOf(withinText.AsSpan(), findText.AsSpan(), charStart0)
                : (findText.Length == 0
                    ? charStart0
                    : withinText.IndexOf(findText, charStart0, StringComparison.Ordinal));

            if (foundChar0 < 0) return FormulaValue.FromError(FormulaValue.ValueError);
            int resultPos1 = isBytes
                ? FormulaTextSplitAndDbcsHelpers.CharIndexToBytePos1(withinText, foundChar0)
                : foundChar0 + 1;
            return FormulaValue.FromNumber(resultPos1);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnSubstitute(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        FormulaValue ov = ctx.Eval(args[1], sheet);
        FormulaValue nv = ctx.Eval(args[2], sheet);
        bool hasInstance = args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression;
        FormulaValue iv = hasInstance ? ctx.Eval(args[3], sheet) : FormulaValue.Empty;

        return BroadcastTernary(tv, ov, nv, (t, o, nVal) =>
        {
            if (t.IsError) return t;
            if (o.IsError) return o;
            if (nVal.IsError) return nVal;

            int instanceNum = 0;
            if (hasInstance)
            {
                FormulaValue inst = iv.AsScalar();
                if (inst.IsError) return inst;
                if (!inst.TryAsNumber(out double id) || id < 1 || !double.IsFinite(id)) return FormulaValue.FromError(FormulaValue.ValueError);
                double it = Math.Truncate(id);
                if (it > int.MaxValue) return FormulaValue.FromText(t.AsString());
                instanceNum = (int)it;
            }

            string text = t.AsString();
            string oldText = o.AsString();
            string newText = nVal.AsString();
            if (oldText.Length == 0) return FormulaValue.FromText(text);

            if (!hasInstance)
            {
                string replaced = text.Replace(oldText, newText, StringComparison.Ordinal);
                return replaced.Length > MaxExcelTextLength
                    ? FormulaValue.FromError(FormulaValue.ValueError)
                    : FormulaValue.FromText(replaced);
            }

            int searchPos = 0;
            int count = 0;
            while (searchPos <= text.Length)
            {
                int idx = text.IndexOf(oldText, searchPos, StringComparison.Ordinal);
                if (idx < 0) break;
                count++;
                if (count == instanceNum)
                {
                    string res = string.Concat(text.AsSpan(0, idx), newText, text.AsSpan(idx + oldText.Length));
                    return res.Length > MaxExcelTextLength
                        ? FormulaValue.FromError(FormulaValue.ValueError)
                        : FormulaValue.FromText(res);
                }
                searchPos = idx + oldText.Length;
            }
            return FormulaValue.FromText(text);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnReplace(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool isBytes)
    {
        if (args.Count != 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue ov = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue sv = ctx.Eval(args[1], sheet).AsScalar();
        FormulaValue cv = ctx.Eval(args[2], sheet).AsScalar();
        FormulaValue nv = ctx.Eval(args[3], sheet).AsScalar();
        if (ov.IsError) return ov;
        if (sv.IsError) return sv;
        if (cv.IsError) return cv;
        if (nv.IsError) return nv;
        if (!sv.TryAsNumber(out double sd) || !cv.TryAsNumber(out double cd) ||
            sd < 1 || cd < 0 || !double.IsFinite(sd) || !double.IsFinite(cd))
            return FormulaValue.FromError(FormulaValue.ValueError);

        string oldText = ov.AsString();
        string newText = nv.AsString();
        double st = Math.Truncate(sd);
        double ct = Math.Truncate(cd);

        string result;
        if (!isBytes)
        {
            int start0 = st > oldText.Length + 1 ? oldText.Length : (int)st - 1;
            int avail = oldText.Length - start0;
            int removeLen = ct >= avail ? avail : (int)ct;
            result = string.Concat(oldText.AsSpan(0, start0), newText, oldText.AsSpan(start0 + removeLen));
        }
        else
        {
            int totalBytes = FormulaTextSplitAndDbcsHelpers.GetDbcsStringByteLength(oldText);
            int start1 = st > totalBytes + 1 ? totalBytes + 1 : (int)st;
            int count = ct >= totalBytes ? totalBytes : (int)ct;
            result = FormulaTextSplitAndDbcsHelpers.ReplaceBytes(oldText, start1, count, newText);
        }

        return result.Length > MaxExcelTextLength
            ? FormulaValue.FromError(FormulaValue.ValueError)
            : FormulaValue.FromText(result);
    }

    private static FormulaValue FnRept(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue tv = ctx.Eval(args[0], sheet);
        FormulaValue nv = ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(tv, nv, static (t, nVal) =>
        {
            if (t.IsError) return t;
            if (nVal.IsError) return nVal;
            if (!nVal.TryAsNumber(out double d) || d < 0 || !double.IsFinite(d)) return FormulaValue.FromError(FormulaValue.ValueError);
            double dt = Math.Truncate(d);
            string s = t.AsString();
            if (dt == 0.0 || s.Length == 0) return FormulaValue.FromText(string.Empty);
            if (dt > MaxExcelTextLength || dt * s.Length > MaxExcelTextLength) return FormulaValue.FromError(FormulaValue.ValueError);
            int times = (int)dt;
            var sb = new StringBuilder(s.Length * times);
            for (int i = 0; i < times; i++) sb.Append(s);
            return FormulaValue.FromText(sb.ToString());
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnExact(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(
            ctx.Eval(args[0], sheet),
            ctx.Eval(args[1], sheet),
            static (a, b) => a.IsError ? a : (b.IsError ? b : FormulaValue.FromBoolean(string.Equals(a.AsString(), b.AsString(), StringComparison.Ordinal))),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnChar(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            if (!item.TryAsNumber(out double d) || !double.IsFinite(d)) return FormulaValue.FromError(FormulaValue.ValueError);
            double dt = Math.Truncate(d);
            if (dt is < 1.0 or > 255.0) return FormulaValue.FromError(FormulaValue.ValueError);
            int code = (int)dt;
            char c = code is >= 0x80 and <= 0x9F ? Win1252HighChars[code - 0x80] : (char)code;
            return FormulaValue.FromText(new string(c, 1));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnCode(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            string s = item.AsString();
            if (s.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);
            char c = s[0];
            if (c <= 0x7F || (c >= 0xA0 && c <= 0xFF)) return FormulaValue.FromNumber(c);
            for (int i = 0; i < Win1252HighChars.Length; i++)
            {
                if (Win1252HighChars[i] == c) return FormulaValue.FromNumber(0x80 + i);
            }
            return FormulaValue.FromNumber(c <= 0xFF ? c : '?');
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnUnichar(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            if (!item.TryAsNumber(out double d) || !double.IsFinite(d)) return FormulaValue.FromError(FormulaValue.ValueError);
            double dt = Math.Truncate(d);
            if (dt is < 1.0 or > 0x10FFFF) return FormulaValue.FromError(FormulaValue.ValueError);
            int cp = (int)dt;
            if (cp is >= 0xD800 and <= 0xDFFF) return FormulaValue.FromError(FormulaValue.NotAvailableError);
            return FormulaValue.FromText(char.ConvertFromUtf32(cp));
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnUnicode(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            string s = item.AsString();
            if (s.Length == 0) return FormulaValue.FromError(FormulaValue.ValueError);
            if (char.IsHighSurrogate(s[0]) && s.Length >= 2 && char.IsLowSurrogate(s[1]))
            {
                return FormulaValue.FromNumber(char.ConvertToUtf32(s[0], s[1]));
            }
            return FormulaValue.FromNumber(s[0]);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnT(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, static item =>
            item.IsError ? item : (item.Kind == FormulaValueKind.Text ? item : FormulaValue.FromText(string.Empty)),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnN(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet).AsScalar();
        return v.Kind switch
        {
            FormulaValueKind.Error => v,
            FormulaValueKind.Number => v,
            FormulaValueKind.Boolean => FormulaValue.FromNumber(v.BooleanValue ? 1.0 : 0.0),
            _ => FormulaValue.FromNumber(0.0)
        };
    }

    private static FormulaValue FnPhonetic(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
        {
            return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);
        }

        var sb = new StringBuilder();
        for (int a = 0; a < reference.Areas.Count; a++)
        {
            FormulaArea area = reference.Areas[a];
            ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws);
            for (int r = area.StartRow; r <= area.EndRow; r++)
            {
                for (int c = area.StartCol; c <= area.EndCol; c++)
                {
                    SpreadsheetCellData? meta = ws?.GetCell(r, c);
                    if (meta?.PhoneticText is { Length: > 0 } phonetic)
                    {
                        sb.Append(phonetic);
                        continue;
                    }

                    FormulaValue v = ctx.EvaluateCell(area.SheetName, r, c);
                    if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                    if (v.IsError) return v;
                    if (v.Kind == FormulaValueKind.Text) sb.Append(v.TextValue);
                }
            }
        }
        return FormulaValue.FromText(sb.ToString());
    }

    internal static FormulaValue BroadcastTernary(
        FormulaValue a,
        FormulaValue b,
        FormulaValue c,
        Func<FormulaValue, FormulaValue, FormulaValue, FormulaValue> op,
        int maxElements)
    {
        bool aArr = a.Kind == FormulaValueKind.Array && a.RawArray is not null;
        bool bArr = b.Kind == FormulaValueKind.Array && b.RawArray is not null;
        bool cArr = c.Kind == FormulaValueKind.Array && c.RawArray is not null;
        if (!aArr && !bArr && !cArr) return op(a, b, c);

        FormulaValue[,] mA = a.AsArray();
        FormulaValue[,] mB = b.AsArray();
        FormulaValue[,] mC = c.AsArray();
        int rows = Math.Max(mA.GetLength(0), Math.Max(mB.GetLength(0), mC.GetLength(0)));
        int cols = Math.Max(mA.GetLength(1), Math.Max(mB.GetLength(1), mC.GetLength(1)));
        if ((long)rows * cols > maxElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int col = 0; col < cols; col++)
            {
                FormulaValue va = GetElem(mA, r, col);
                FormulaValue vb = GetElem(mB, r, col);
                FormulaValue vc = GetElem(mC, r, col);
                res[r, col] = op(va, vb, vc);
            }
        }
        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    private static FormulaValue GetElem(FormulaValue[,] arr, int r, int c)
    {
        int rows = arr.GetLength(0);
        int cols = arr.GetLength(1);
        if (rows == 1 && cols == 1) return arr[0, 0];
        if (rows == 1) return c < cols ? arr[0, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (cols == 1) return r < rows ? arr[r, 0] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return r < rows && c < cols ? arr[r, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
    }
}
