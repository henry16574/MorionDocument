using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// Text base directionality options for BiDi reordering and RTL container mirroring.
/// </summary>
public enum PdfTextDirection
{
    /// <summary>Infers base direction from the active container or first strong directional character.</summary>
    Auto = 0,
    /// <summary>Forces left-to-right text progression.</summary>
    LeftToRight = 1,
    /// <summary>Forces right-to-left text progression with BiDi run reordering and glyph mirroring.</summary>
    RightToLeft = 2
}

/// <summary>
/// Pure-managed text shaping and UAX #9 BiDi engine supporting standard Latin ligatures (<c>liga</c>),
/// Arabic contextual joining + mandatory Lam-Alef ligatures (Presentation Forms-B), and visual line BiDi reordering.
/// </summary>
internal static class PdfBiDiAndShapingEngine
{
    private enum JoinType { None, Transparent, Right, Dual }

    private readonly record struct ArabicForm(int Isolated, int Final, int Initial, int Medial, JoinType Joining);

    private static readonly FrozenDictionary<int, ArabicForm> ArabicForms = new Dictionary<int, ArabicForm>
    {
        [0x0621] = new(0xFE80, 0xFE80, 0xFE80, 0xFE80, JoinType.None),
        [0x0622] = new(0xFE81, 0xFE82, 0xFE81, 0xFE82, JoinType.Right),
        [0x0623] = new(0xFE83, 0xFE84, 0xFE83, 0xFE84, JoinType.Right),
        [0x0624] = new(0xFE85, 0xFE86, 0xFE85, 0xFE86, JoinType.Right),
        [0x0625] = new(0xFE87, 0xFE88, 0xFE87, 0xFE88, JoinType.Right),
        [0x0626] = new(0xFE89, 0xFE8A, 0xFE8B, 0xFE8C, JoinType.Dual),
        [0x0627] = new(0xFE8D, 0xFE8E, 0xFE8D, 0xFE8E, JoinType.Right),
        [0x0628] = new(0xFE8F, 0xFE90, 0xFE91, 0xFE92, JoinType.Dual),
        [0x0629] = new(0xFE93, 0xFE94, 0xFE93, 0xFE94, JoinType.Right),
        [0x062A] = new(0xFE95, 0xFE96, 0xFE97, 0xFE98, JoinType.Dual),
        [0x062B] = new(0xFE99, 0xFE9A, 0xFE9B, 0xFE9C, JoinType.Dual),
        [0x062C] = new(0xFE9D, 0xFE9E, 0xFE9F, 0xFEA0, JoinType.Dual),
        [0x062D] = new(0xFEA1, 0xFEA2, 0xFEA3, 0xFEA4, JoinType.Dual),
        [0x062E] = new(0xFEA5, 0xFEA6, 0xFEA7, 0xFEA8, JoinType.Dual),
        [0x062F] = new(0xFEA9, 0xFEAA, 0xFEA9, 0xFEAA, JoinType.Right),
        [0x0630] = new(0xFEAB, 0xFEAC, 0xFEAB, 0xFEAC, JoinType.Right),
        [0x0631] = new(0xFEAD, 0xFEAE, 0xFEAD, 0xFEAE, JoinType.Right),
        [0x0632] = new(0xFEAF, 0xFEB0, 0xFEAF, 0xFEB0, JoinType.Right),
        [0x0633] = new(0xFEB1, 0xFEB2, 0xFEB3, 0xFEB4, JoinType.Dual),
        [0x0634] = new(0xFEB5, 0xFEB6, 0xFEB7, 0xFEB8, JoinType.Dual),
        [0x0635] = new(0xFEB9, 0xFEBA, 0xFEBB, 0xFEBC, JoinType.Dual),
        [0x0636] = new(0xFEBD, 0xFEBE, 0xFEBF, 0xFEC0, JoinType.Dual),
        [0x0637] = new(0xFEC1, 0xFEC2, 0xFEC3, 0xFEC4, JoinType.Dual),
        [0x0638] = new(0xFEC5, 0xFEC6, 0xFEC7, 0xFEC8, JoinType.Dual),
        [0x0639] = new(0xFEC9, 0xFECA, 0xFECB, 0xFECC, JoinType.Dual),
        [0x063A] = new(0xFECD, 0xFECE, 0xFECF, 0xFED0, JoinType.Dual),
        [0x0640] = new(0x0640, 0x0640, 0x0640, 0x0640, JoinType.Dual), // Tatweel
        [0x0641] = new(0xFED1, 0xFED2, 0xFED3, 0xFED4, JoinType.Dual),
        [0x0642] = new(0xFED5, 0xFED6, 0xFED7, 0xFED8, JoinType.Dual),
        [0x0643] = new(0xFED9, 0xFEDA, 0xFEDB, 0xFEDC, JoinType.Dual),
        [0x0644] = new(0xFEDD, 0xFEDE, 0xFEDF, 0xFEE0, JoinType.Dual),
        [0x0645] = new(0xFEE1, 0xFEE2, 0xFEE3, 0xFEE4, JoinType.Dual),
        [0x0646] = new(0xFEE5, 0xFEE6, 0xFEE7, 0xFEE8, JoinType.Dual),
        [0x0647] = new(0xFEE9, 0xFEEA, 0xFEEB, 0xFEEC, JoinType.Dual),
        [0x0648] = new(0xFEED, 0xFEEE, 0xFEED, 0xFEEE, JoinType.Right),
        [0x0649] = new(0xFEEF, 0xFEF0, 0xFEEF, 0xFEF0, JoinType.Right),
        [0x064A] = new(0xFEF1, 0xFEF2, 0xFEF3, 0xFEF4, JoinType.Dual),
        [0x0671] = new(0xFB50, 0xFB51, 0xFB50, 0xFB51, JoinType.Right),
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<int, (int Isolated, int Final)> LamAlefLigatures = new Dictionary<int, (int, int)>
    {
        [0x0622] = (0xFEF5, 0xFEF6),
        [0x0623] = (0xFEF7, 0xFEF8),
        [0x0625] = (0xFEF9, 0xFEFA),
        [0x0627] = (0xFEFB, 0xFEFC),
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<char, char> MirrorBrackets = new Dictionary<char, char>
    {
        ['('] = ')',
        [')'] = '(',
        ['['] = ']',
        [']'] = '[',
        ['{'] = '}',
        ['}'] = '{',
        ['<'] = '>',
        ['>'] = '<',
        ['\u00AB'] = '\u00BB',
        ['\u00BB'] = '\u00AB',
    }.ToFrozenDictionary();

    public static bool ContainsRtlCharacters(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (Rune r in text.EnumerateRunes())
            if (IsStrongRtl(r.Value)) return true;
        return false;
    }

    public static PdfTextDirection ResolveBaseDirection(string text, PdfTextDirection hint = PdfTextDirection.Auto)
    {
        if (hint != PdfTextDirection.Auto) return hint;
        if (string.IsNullOrEmpty(text)) return PdfTextDirection.LeftToRight;
        foreach (Rune r in text.EnumerateRunes())
        {
            if (IsStrongRtl(r.Value)) return PdfTextDirection.RightToLeft;
            if (IsStrongLtr(r.Value)) return PdfTextDirection.LeftToRight;
        }
        return PdfTextDirection.LeftToRight;
    }

    /// <summary>
    /// Shapes standard Latin typographic ligatures (<c>ffi</c>, <c>ffl</c>, <c>fi</c>, <c>fl</c>, <c>ff</c>)
    /// when <paramref name="canEncodeCodePoint"/> confirms glyph availability in the target typeface.
    /// </summary>
    public static string ApplyLatinLigatures(string text, Func<int, bool>? canEncodeCodePoint)
    {
        if (string.IsNullOrEmpty(text) || canEncodeCodePoint is null || text.Length < 2)
            return text;

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;)
        {
            if (text[i] == 'f' && i + 1 < text.Length)
            {
                if (i + 2 < text.Length && text[i + 1] == 'f')
                {
                    if (text[i + 2] == 'i' && canEncodeCodePoint(0xFB03))
                    {
                        sb.Append('\uFB03');
                        i += 3;
                        continue;
                    }
                    if (text[i + 2] == 'l' && canEncodeCodePoint(0xFB04))
                    {
                        sb.Append('\uFB04');
                        i += 3;
                        continue;
                    }
                }

                if (text[i + 1] == 'i' && canEncodeCodePoint(0xFB01))
                {
                    sb.Append('\uFB01');
                    i += 2;
                    continue;
                }
                if (text[i + 1] == 'l' && canEncodeCodePoint(0xFB02))
                {
                    sb.Append('\uFB02');
                    i += 2;
                    continue;
                }
                if (text[i + 1] == 'f' && canEncodeCodePoint(0xFB00))
                {
                    sb.Append('\uFB00');
                    i += 2;
                    continue;
                }
            }

            sb.Append(text[i]);
            i++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Performs Arabic contextual joining + mandatory Lam-Alef ligature substitution when target presentation glyphs exist.
    /// </summary>
    public static string ShapeArabic(string text, Func<int, bool>? canEncodeCodePoint = null)
    {
        if (string.IsNullOrEmpty(text)) return text;
        bool hasArabic = false;
        foreach (Rune r in text.EnumerateRunes())
        {
            if (r.Value is >= 0x0600 and <= 0x06FF) { hasArabic = true; break; }
        }
        if (!hasArabic) return text;

        var runes = new List<int>(text.Length);
        foreach (Rune r in text.EnumerateRunes()) runes.Add(r.Value);

        var sb = new StringBuilder(runes.Count);
        for (int i = 0; i < runes.Count; i++)
        {
            int cp = runes[i];
            if (!ArabicForms.TryGetValue(cp, out ArabicForm form))
            {
                sb.Append(char.ConvertFromUtf32(cp));
                continue;
            }

            bool prevJoinsRight = false;
            for (int p = i - 1; p >= 0; p--)
            {
                if (IsArabicTransparent(runes[p])) continue;
                if (ArabicForms.TryGetValue(runes[p], out ArabicForm prevForm) && prevForm.Joining == JoinType.Dual)
                    prevJoinsRight = true;
                break;
            }

            // Lam + Alef mandatory ligatures (skipping intervening Arabic harakat / transparent marks)
            if (cp == 0x0644)
            {
                int nextIdx = i + 1;
                while (nextIdx < runes.Count && IsArabicTransparent(runes[nextIdx]))
                    nextIdx++;

                if (nextIdx < runes.Count && LamAlefLigatures.TryGetValue(runes[nextIdx], out (int Isolated, int Final) lamAlef))
                {
                    int lig = prevJoinsRight ? lamAlef.Final : lamAlef.Isolated;
                    if (canEncodeCodePoint is null || canEncodeCodePoint(lig))
                    {
                        sb.Append(char.ConvertFromUtf32(lig));
                        for (int h = i + 1; h < nextIdx; h++)
                            sb.Append(char.ConvertFromUtf32(runes[h]));
                        i = nextIdx;
                        continue;
                    }
                }
            }

            bool nextJoinsLeft = false;
            if (form.Joining == JoinType.Dual)
            {
                for (int n = i + 1; n < runes.Count; n++)
                {
                    if (IsArabicTransparent(runes[n])) continue;
                    if (ArabicForms.TryGetValue(runes[n], out ArabicForm nextForm) && nextForm.Joining is JoinType.Right or JoinType.Dual)
                        nextJoinsLeft = true;
                    break;
                }
            }

            int shaped = (prevJoinsRight, nextJoinsLeft) switch
            {
                (true, true) => form.Medial,
                (true, false) => form.Final,
                (false, true) => form.Initial,
                (false, false) => form.Isolated
            };

            if (canEncodeCodePoint is not null && !canEncodeCodePoint(shaped))
                shaped = cp;

            sb.Append(char.ConvertFromUtf32(shaped));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Applies UAX #9 simplified BiDi visual reordering (preserving LTR runs such as embedded Latin/numbers
    /// while reversing RTL runs, applying bracket mirroring, and ordering runs according to paragraph direction).
    /// </summary>
    public static string ReorderVisualLine(string logicalLine, PdfTextDirection baseDirection)
    {
        if (string.IsNullOrEmpty(logicalLine) || logicalLine.Length <= 1)
            return logicalLine;

        PdfTextDirection effective = ResolveBaseDirection(logicalLine, baseDirection);
        if (effective == PdfTextDirection.LeftToRight && !ContainsRtlCharacters(logicalLine))
            return logicalLine;

        var runes = new List<(int Cp, int Dir)>(logicalLine.Length);
        int baseDir = effective == PdfTextDirection.RightToLeft ? 1 : 0; // 0 = LTR, 1 = RTL
        int prevResolvedDir = baseDir;

        foreach (Rune r in logicalLine.EnumerateRunes())
        {
            UnicodeCategory cat = Rune.GetUnicodeCategory(r);
            int dir = cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
                ? prevResolvedDir
                : ClassifyRuneDirection(r.Value, baseDir);
            runes.Add((r.Value, dir));
            if (dir >= 0) prevResolvedDir = dir;
        }

        // Resolve neutral runs adjacent to identical strong types (simple UAX #9 W/N approximation)
        for (int i = 0; i < runes.Count; i++)
        {
            if (runes[i].Dir >= 0) continue;
            int prev = i > 0 ? runes[i - 1].Dir : baseDir;
            int next = baseDir;
            for (int j = i + 1; j < runes.Count; j++)
            {
                if (runes[j].Dir >= 0) { next = runes[j].Dir; break; }
            }
            runes[i] = (runes[i].Cp, prev == next ? prev : baseDir);
        }

        // Group into contiguous same-direction runs
        var runs = new List<(int Dir, List<int> Cps)>();
        foreach ((int cp, int dir) in runes)
        {
            if (runs.Count == 0 || runs[^1].Dir != dir)
                runs.Add((dir, [cp]));
            else
                runs[^1].Cps.Add(cp);
        }

        if (effective == PdfTextDirection.RightToLeft)
            runs.Reverse();

        var sb = new StringBuilder(logicalLine.Length);
        foreach ((int dir, List<int> cps) in runs)
        {
            if (dir == 1)
            {
                PdfComplexScriptShaper.ReverseRtlPreservingClusters(
                    cps,
                    static cp => cp <= 0xFFFF && MirrorBrackets.TryGetValue((char)cp, out char mirrored) ? mirrored : cp,
                    sb);
            }
            else
            {
                foreach (int cp in cps)
                    sb.Append(char.ConvertFromUtf32(cp));
            }
        }

        return sb.ToString();
    }

    private static int ClassifyRuneDirection(int cp, int baseDir)
    {
        if (IsArabicIndicDigit(cp)) return 0; // Arabic-Indic & Persian digits progress LTR inside RTL runs
        if (IsStrongRtl(cp)) return 1;
        if (IsStrongLtr(cp) || cp is >= '0' and <= '9') return 0;
        if (cp <= 0xFFFF && MirrorBrackets.ContainsKey((char)cp)) return -1;
        // Numeric separators and ASCII punctuation resolve neutrally between identical strong neighbors
        // so dates/decimals/codes (e.g. "2026-01-15", "12,345.67") stay intact LTR inside RTL text.
        if (cp is '.' or ',' or ':' or '/' or '-' or '+' or '%' or '\'' or '"' or '!' or '?' or ';' or '=' or '_' or '#' or '@' or '$' or '&' or '*' or '\\')
            return -1;
        return char.IsWhiteSpace((char)Math.Min(cp, 0xFFFF)) ? -1 : baseDir;
    }

    private static bool IsArabicIndicDigit(int cp) =>
        cp is (>= 0x0660 and <= 0x0669) or (>= 0x06F0 and <= 0x06F9);

    private static bool IsStrongRtl(int cp) =>
        !IsArabicIndicDigit(cp) &&
        cp is (>= 0x0590 and <= 0x08FF)
           or (>= 0xFB1D and <= 0xFDFF)
           or (>= 0xFE70 and <= 0xFEFC);

    private static bool IsStrongLtr(int cp) =>
        cp is (>= 'A' and <= 'Z')
           or (>= 'a' and <= 'z')
           or (>= 0x00C0 and <= 0x02AF)
           or (>= 0x0370 and <= 0x058F)   // Greek, Cyrillic, Armenian
           or (>= 0x0900 and <= 0x10FF)   // Devanagari/Indic, Thai, Lao, Tibetan, Myanmar, Georgian
           or (>= 0x1100 and <= 0x11FF)   // Hangul Jamo
           or (>= 0x3040 and <= 0x30FF)   // Hiragana, Katakana
           or (>= 0x3400 and <= 0x9FFF)   // CJK Unified Ideographs
           or (>= 0xAC00 and <= 0xD7AF)   // Hangul Syllables
           or (>= 0xF900 and <= 0xFAFF);  // CJK Compatibility Ideographs

    private static bool IsArabicTransparent(int cp) =>
        cp is (>= 0x064B and <= 0x065F) or 0x0670 or (>= 0x06D6 and <= 0x06ED);
}
