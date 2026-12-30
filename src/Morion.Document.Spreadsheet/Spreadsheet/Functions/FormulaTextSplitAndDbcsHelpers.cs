using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal static class FormulaTextSplitAndDbcsHelpers
{
    private const string FullwidthKatakanaBase = "。「」、・ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン゛゜";
    private const string HalfwidthKatakanaBase = "\uFF61\uFF62\uFF63\uFF64\uFF65\uFF66\uFF67\uFF68\uFF69\uFF6A\uFF6B\uFF6C\uFF6D\uFF6E\uFF6F\uFF70\uFF71\uFF72\uFF73\uFF74\uFF75\uFF76\uFF77\uFF78\uFF79\uFF7A\uFF7B\uFF7C\uFF7D\uFF7E\uFF7F\uFF80\uFF81\uFF82\uFF83\uFF84\uFF85\uFF86\uFF87\uFF88\uFF89\uFF8A\uFF8B\uFF8C\uFF8D\uFF8E\uFF8F\uFF90\uFF91\uFF92\uFF93\uFF94\uFF95\uFF96\uFF97\uFF98\uFF99\uFF9A\uFF9B\uFF9C\uFF9D\uFF9E\uFF9F";

    private const string VoicedFullKatakana = "ガギグゲゴザジズゼゾダヂヅデドバビブベボヴ";
    private const string VoicedHalfBase = "\uFF76\uFF77\uFF78\uFF79\uFF7A\uFF7B\uFF7C\uFF7D\uFF7E\uFF7F\uFF80\uFF81\uFF82\uFF83\uFF84\uFF8A\uFF8B\uFF8C\uFF8D\uFF8E\uFF73";
    private const string SemiVoicedFullKatakana = "パピプペポ";
    private const string SemiVoicedHalfBase = "\uFF8A\uFF8B\uFF8C\uFF8D\uFF8E";

    internal static FormulaValue FnTextSplit(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue textVal = ctx.Eval(args[0], sheet).AsScalar();
        if (textVal.IsError) return textVal;
        string text = textVal.AsString();

        bool hasColDelim = args[1] is not FormulaOmittedArgumentExpression;
        bool hasRowDelim = args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression;
        if (!hasColDelim && !hasRowDelim) return FormulaValue.FromError(FormulaValue.ValueError);

        List<string>? colDelims = null;
        if (hasColDelim)
        {
            if (!TryExtractDelimiters(ctx.Eval(args[1], sheet), out colDelims, out FormulaValue err)) return err;
            if (colDelims.Count == 0) hasColDelim = false;
        }

        List<string>? rowDelims = null;
        if (hasRowDelim)
        {
            if (!TryExtractDelimiters(ctx.Eval(args[2], sheet), out rowDelims, out FormulaValue err)) return err;
            if (rowDelims.Count == 0) hasRowDelim = false;
        }

        if (!hasColDelim && !hasRowDelim) return FormulaValue.FromError(FormulaValue.ValueError);

        bool ignoreEmpty = false;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue iv = ctx.Eval(args[3], sheet).AsScalar();
            if (iv.IsError) return iv;
            if (!iv.TryAsBoolean(out ignoreEmpty)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        StringComparison comparison = StringComparison.Ordinal;
        if (args.Count >= 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mv = ctx.Eval(args[4], sheet).AsScalar();
            if (mv.IsError) return mv;
            if (!mv.TryAsNumber(out double md)) return FormulaValue.FromError(FormulaValue.ValueError);
            int mode = (int)Math.Truncate(md);
            if (mode == 1) comparison = StringComparison.OrdinalIgnoreCase;
            else if (mode != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        FormulaValue padWith = FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (args.Count >= 6 && args[5] is not FormulaOmittedArgumentExpression)
        {
            padWith = ctx.Eval(args[5], sheet).AsScalar();
        }

        List<string> rows = hasRowDelim ? SplitByDelimiters(text, rowDelims!, ignoreEmpty, comparison) : [text];
        if (rows.Count == 0) return FormulaValue.FromError(FormulaValue.CalcError);

        var splitRows = new List<List<string>>(rows.Count);
        int maxCols = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            List<string> cols = hasColDelim
                ? SplitByDelimiters(rows[r], colDelims!, ignoreEmpty, comparison)
                : [rows[r]];
            if (cols.Count > maxCols) maxCols = cols.Count;
            splitRows.Add(cols);
        }

        if (maxCols == 0) return FormulaValue.FromError(FormulaValue.CalcError);
        if ((long)splitRows.Count * maxCols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var matrix = new FormulaValue[splitRows.Count, maxCols];
        for (int r = 0; r < splitRows.Count; r++)
        {
            List<string> row = splitRows[r];
            for (int c = 0; c < maxCols; c++)
            {
                matrix[r, c] = c < row.Count ? FormulaValue.FromText(row[c]) : padWith;
            }
        }

        return splitRows.Count == 1 && maxCols == 1 ? matrix[0, 0] : FormulaValue.WrapArray(matrix);
    }

    internal static FormulaValue FnTextBeforeOrAfter(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool isBefore)
    {
        if (args.Count is < 2 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue tv = ctx.Eval(args[0], sheet).AsScalar();
        if (tv.IsError) return tv;
        string text = tv.AsString();

        if (!TryExtractDelimiters(ctx.Eval(args[1], sheet), out List<string> delims, out FormulaValue delimErr))
            return delimErr;
        if (delims.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        int instanceNum = 1;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue iv = ctx.Eval(args[2], sheet).AsScalar();
            if (iv.IsError) return iv;
            if (!iv.TryAsNumber(out double id) || !double.IsFinite(id)) return FormulaValue.FromError(FormulaValue.ValueError);
            double idT = Math.Truncate(id);
            if (idT == 0.0) return FormulaValue.FromError(FormulaValue.ValueError);
            int maxMeaningful = text.Length + 2;
            instanceNum = idT > maxMeaningful ? maxMeaningful : (idT < -maxMeaningful ? -maxMeaningful : (int)idT);
        }

        StringComparison comparison = StringComparison.Ordinal;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mv = ctx.Eval(args[3], sheet).AsScalar();
            if (mv.IsError) return mv;
            if (!mv.TryAsNumber(out double md)) return FormulaValue.FromError(FormulaValue.ValueError);
            int mode = (int)Math.Truncate(md);
            if (mode == 1) comparison = StringComparison.OrdinalIgnoreCase;
            else if (mode != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        bool matchEnd = false;
        if (args.Count >= 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue ev = ctx.Eval(args[4], sheet).AsScalar();
            if (ev.IsError) return ev;
            if (!ev.TryAsNumber(out double ed)) return FormulaValue.FromError(FormulaValue.ValueError);
            int me = (int)Math.Truncate(ed);
            if (me is not (0 or 1)) return FormulaValue.FromError(FormulaValue.ValueError);
            matchEnd = me == 1;
        }

        bool hasNotFound = args.Count >= 6 && args[5] is not FormulaOmittedArgumentExpression;
        FormulaValue notFoundVal = hasNotFound
            ? ctx.Eval(args[5], sheet).AsScalar()
            : FormulaValue.FromError(FormulaValue.NotAvailableError);

        for (int i = 0; i < delims.Count; i++)
        {
            if (delims[i].Length == 0)
            {
                bool returnEmpty = isBefore ? instanceNum > 0 : instanceNum < 0;
                return FormulaValue.FromText(returnEmpty ? string.Empty : text);
            }
        }

        var matches = FindAllDelimiterMatches(text, delims, comparison, reverseOrder: instanceNum < 0);
        long absInst = Math.Abs((long)instanceNum);

        if (absInst <= matches.Count)
        {
            (int pos, int len) = matches[(int)absInst - 1];
            return FormulaValue.FromText(isBefore ? text[..pos] : text[(pos + len)..]);
        }

        if (matchEnd && absInst == (long)matches.Count + 1)
        {
            bool returnFull = (isBefore && instanceNum > 0) || (!isBefore && instanceNum < 0);
            return FormulaValue.FromText(returnFull ? text : string.Empty);
        }

        return notFoundVal;
    }

    internal static FormulaValue FnAsc(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            string s = item.AsString();
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\u3000') { sb.Append(' '); continue; }
                if (c is >= '\uFF01' and <= '\uFF5E') { sb.Append((char)(c - 0xFEE0)); continue; }
                int idx = FullwidthKatakanaBase.IndexOf(c);
                if (idx >= 0) { sb.Append(HalfwidthKatakanaBase[idx]); continue; }
                idx = VoicedFullKatakana.IndexOf(c);
                if (idx >= 0) { sb.Append(VoicedHalfBase[idx]).Append('\uFF9E'); continue; }
                idx = SemiVoicedFullKatakana.IndexOf(c);
                if (idx >= 0) { sb.Append(SemiVoicedHalfBase[idx]).Append('\uFF9F'); continue; }
                sb.Append(c);
            }
            return FormulaValue.FromText(sb.ToString());
        }, ctx.Options.MaxArrayElements);
    }

    internal static FormulaValue FnDbcs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), static item =>
        {
            if (item.IsError) return item;
            string s = item.AsString();
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ') { sb.Append('\u3000'); continue; }
                if (c is >= '\u0021' and <= '\u007E') { sb.Append((char)(c + 0xFEE0)); continue; }

                if (i + 1 < s.Length && s[i + 1] == '\uFF9E')
                {
                    int vIdx = VoicedHalfBase.IndexOf(c);
                    if (vIdx >= 0) { sb.Append(VoicedFullKatakana[vIdx]); i++; continue; }
                }
                if (i + 1 < s.Length && s[i + 1] == '\uFF9F')
                {
                    int svIdx = SemiVoicedHalfBase.IndexOf(c);
                    if (svIdx >= 0) { sb.Append(SemiVoicedFullKatakana[svIdx]); i++; continue; }
                }
                int idx = HalfwidthKatakanaBase.IndexOf(c);
                if (idx >= 0) { sb.Append(FullwidthKatakanaBase[idx]); continue; }
                sb.Append(c);
            }
            return FormulaValue.FromText(sb.ToString());
        }, ctx.Options.MaxArrayElements);
    }

    internal static int GetDbcsCharByteLength(char c) =>
        (c <= 0x007F || (c >= 0xFF61 && c <= 0xFF9F)) ? 1 : 2;

    internal static int GetDbcsStringByteLength(string s)
    {
        int total = 0;
        for (int i = 0; i < s.Length; i++) total += GetDbcsCharByteLength(s[i]);
        return total;
    }

    internal static string LeftBytes(string s, int numBytes)
    {
        var sb = new StringBuilder();
        int used = 0;
        for (int i = 0; i < s.Length && used < numBytes; i++)
        {
            int w = GetDbcsCharByteLength(s[i]);
            if (used + w <= numBytes)
            {
                sb.Append(s[i]);
                used += w;
            }
            else
            {
                break;
            }
        }
        return sb.ToString();
    }

    internal static string RightBytes(string s, int numBytes)
    {
        int total = GetDbcsStringByteLength(s);
        if (numBytes >= total) return s;
        int skip = total - numBytes;
        int cur = 0;
        int startIdx = s.Length;
        for (int i = 0; i < s.Length; i++)
        {
            int w = GetDbcsCharByteLength(s[i]);
            if (cur >= skip) { startIdx = i; break; }
            cur += w;
        }
        return startIdx >= s.Length ? string.Empty : s[startIdx..];
    }

    internal static string MidBytes(string s, int startByte1, int numBytes)
    {
        int startByte0 = startByte1 - 1;
        int endByte0 = startByte0 + numBytes;
        var sb = new StringBuilder();
        int pos = 0;
        for (int i = 0; i < s.Length && pos < endByte0; i++)
        {
            int w = GetDbcsCharByteLength(s[i]);
            int charEnd = pos + w;
            if (charEnd > startByte0 && pos < endByte0)
            {
                if (pos >= startByte0 && charEnd <= endByte0)
                {
                    sb.Append(s[i]);
                }
                else
                {
                    sb.Append(' ');
                }
            }
            pos = charEnd;
        }
        return sb.ToString();
    }

    internal static int BytePosToCharIndex(string s, int bytePos1)
    {
        int target0 = bytePos1 - 1;
        int pos = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (pos >= target0) return i;
            pos += GetDbcsCharByteLength(s[i]);
        }
        return s.Length;
    }

    internal static int CharIndexToBytePos1(string s, int charIdx0)
    {
        int pos = 1;
        for (int i = 0; i < charIdx0 && i < s.Length; i++) pos += GetDbcsCharByteLength(s[i]);
        return pos;
    }

    internal static string ReplaceBytes(string oldText, int startByte1, int numBytes, string newText)
    {
        int total = GetDbcsStringByteLength(oldText);
        int start0 = Math.Min(startByte1 - 1, total);
        int end0 = Math.Min(start0 + numBytes, total);

        var prefix = new StringBuilder();
        var suffix = new StringBuilder();
        int pos = 0;
        for (int i = 0; i < oldText.Length; i++)
        {
            int w = GetDbcsCharByteLength(oldText[i]);
            int charEnd = pos + w;
            if (charEnd <= start0) prefix.Append(oldText[i]);
            else if (pos >= end0) suffix.Append(oldText[i]);
            else
            {
                if (pos < start0) prefix.Append(' ');
                if (charEnd > end0) suffix.Append(' ');
            }
            pos = charEnd;
        }
        return string.Concat(prefix.ToString(), newText, suffix.ToString());
    }

    /// <summary>
    /// Finds the earliest 0-based character index >= <paramref name="startIndex0"/> where Excel wildcard
    /// <paramref name="pattern"/> (<c>?</c>, <c>*</c>, <c>~</c> escape) matches a substring of <paramref name="haystack"/>.
    /// </summary>
    internal static int WildcardIndexOf(ReadOnlySpan<char> haystack, ReadOnlySpan<char> pattern, int startIndex0)
    {
        if (pattern.IsEmpty) return startIndex0 <= haystack.Length ? startIndex0 : -1;
        if (startIndex0 > haystack.Length) return -1;

        for (int start = startIndex0; start <= haystack.Length; start++)
        {
            if (MatchesPrefix(haystack[start..], pattern))
            {
                return start;
            }
        }
        return -1;
    }

    private static bool MatchesPrefix(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
    {
        int ti = 0, pi = 0;
        int starPi = -1, starTi = 0;

        while (pi < pattern.Length)
        {
            if (pattern[pi] == '*')
            {
                while (pi < pattern.Length && pattern[pi] == '*') pi++;
                if (pi == pattern.Length) return true;
                starPi = pi;
                starTi = ti;
                continue;
            }

            if (ti < text.Length)
            {
                if (pattern[pi] == '~' && pi + 1 < pattern.Length)
                {
                    if (char.ToUpperInvariant(text[ti]) == char.ToUpperInvariant(pattern[pi + 1]))
                    {
                        ti++;
                        pi += 2;
                        continue;
                    }
                }
                else if (pattern[pi] == '?' || char.ToUpperInvariant(text[ti]) == char.ToUpperInvariant(pattern[pi]))
                {
                    ti++;
                    pi++;
                    continue;
                }
            }

            if (starPi != -1 && starTi < text.Length)
            {
                starTi++;
                ti = starTi;
                pi = starPi;
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool TryExtractDelimiters(FormulaValue val, out List<string> delimiters, out FormulaValue error)
    {
        delimiters = new List<string>();
        error = FormulaValue.Empty;
        if (val.IsError) { error = val; return false; }

        if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
        {
            for (int r = 0; r < arr.GetLength(0); r++)
            {
                for (int c = 0; c < arr.GetLength(1); c++)
                {
                    if (arr[r, c].IsError) { error = arr[r, c]; return false; }
                    delimiters.Add(arr[r, c].AsString());
                }
            }
            return true;
        }

        delimiters.Add(val.AsString());
        return true;
    }

    private static List<string> SplitByDelimiters(string text, List<string> delimiters, bool ignoreEmpty, StringComparison comparison)
    {
        var result = new List<string>();
        int pos = 0;
        while (pos <= text.Length)
        {
            int bestIdx = -1;
            int bestLen = 0;
            for (int i = 0; i < delimiters.Count; i++)
            {
                string d = delimiters[i];
                if (d.Length == 0) continue;
                int idx = text.IndexOf(d, pos, comparison);
                if (idx >= 0 && (bestIdx < 0 || idx < bestIdx || (idx == bestIdx && d.Length > bestLen)))
                {
                    bestIdx = idx;
                    bestLen = d.Length;
                }
            }

            if (bestIdx < 0)
            {
                string tail = text[pos..];
                if (!ignoreEmpty || tail.Length > 0) result.Add(tail);
                break;
            }

            string token = text[pos..bestIdx];
            if (!ignoreEmpty || token.Length > 0) result.Add(token);
            pos = bestIdx + bestLen;
        }

        return result;
    }

    private static List<(int Pos, int Len)> FindAllDelimiterMatches(
        string text,
        List<string> delimiters,
        StringComparison comparison,
        bool reverseOrder)
    {
        var matches = new List<(int Pos, int Len)>();
        if (!reverseOrder)
        {
            int pos = 0;
            while (pos < text.Length)
            {
                int bestIdx = -1;
                int bestLen = 0;
                for (int i = 0; i < delimiters.Count; i++)
                {
                    string d = delimiters[i];
                    if (d.Length == 0) continue;
                    int idx = text.IndexOf(d, pos, comparison);
                    if (idx >= 0 && (bestIdx < 0 || idx < bestIdx || (idx == bestIdx && d.Length > bestLen)))
                    {
                        bestIdx = idx;
                        bestLen = d.Length;
                    }
                }
                if (bestIdx < 0) break;
                matches.Add((bestIdx, bestLen));
                pos = bestIdx + bestLen;
            }
        }
        else
        {
            int endBound = text.Length;
            while (endBound > 0)
            {
                int bestIdx = -1;
                int bestLen = 0;
                for (int i = 0; i < delimiters.Count; i++)
                {
                    string d = delimiters[i];
                    if (d.Length == 0 || d.Length > endBound) continue;
                    int idx = text.LastIndexOf(d, endBound - 1, endBound, comparison);
                    if (idx >= 0)
                    {
                        int candEnd = idx + d.Length;
                        int bestEnd = bestIdx + bestLen;
                        if (bestIdx < 0 || candEnd > bestEnd || (candEnd == bestEnd && d.Length > bestLen))
                        {
                            bestIdx = idx;
                            bestLen = d.Length;
                        }
                    }
                }
                if (bestIdx < 0) break;
                matches.Add((bestIdx, bestLen));
                endBound = bestIdx;
            }
        }

        return matches;
    }
}
