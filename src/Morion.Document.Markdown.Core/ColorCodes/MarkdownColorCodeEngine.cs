using System.Buffers;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Morion.Document.Markdown.Core.ColorCodes;

/// <summary>
/// 零反射、純靜態之聊天訊息色碼解析引擎 (<see cref="MarkdownColorCodeEngine"/>)：
/// 支援解析 <c>#RGB</c>、<c>#RRGGBB</c>、<c>#AARRGGBB</c>、<c>rgb(...)</c>、<c>rgba(...)</c>、<c>hsl(...)</c> 與 <c>hsla(...)</c>
/// （含傳統逗號語法與 CSS Color 4 空白／斜線語法）。
/// </summary>
public static partial class MarkdownColorCodeEngine
{
    private static readonly SearchValues<char> s_colorCandidateChars = SearchValues.Create("#rRhH");

    [GeneratedRegex(
        @"(?<hex>#[0-9A-Fa-f]{8}|#[0-9A-Fa-f]{6}|#[0-9A-Fa-f]{3})|(?<func>(?:rgba?|hsla?)\([^()\r\n]{3,64}\))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColorCandidateRegex();

    internal readonly record struct ParsedChannels(byte A, byte R, byte G, byte B, ColorCodeFormat Format);

    /// <summary>
    /// 判斷整段輸入（忽略前後空白）是否恰好為單一合法色碼。
    /// </summary>
    public static bool TryParseExact(
        ReadOnlySpan<char> input,
        out ColorCodeMatch match,
        bool allowExtendedHueUnits = true)
    {
        int start = 0;
        int end = input.Length;
        while (start < end && char.IsWhiteSpace(input[start])) start++;
        while (end > start && char.IsWhiteSpace(input[end - 1])) end--;

        ReadOnlySpan<char> trimmed = input.Slice(start, end - start);
        int maxLen = allowExtendedHueUnits ? 70 : 72;
        if (trimmed.Length < 4 || trimmed.Length > maxLen)
        {
            match = default;
            return false;
        }

        ParsedChannels? channels = trimmed[0] == '#'
            ? ParseHexSpan(trimmed)
            : ParseFunctionalColorSpan(trimmed, allowExtendedHueUnits);

        if (channels is ParsedChannels c)
        {
            match = new ColorCodeMatch(start, trimmed.Length, trimmed.ToString(), c.A, c.R, c.G, c.B, c.Format);
            return true;
        }

        match = default;
        return false;
    }

    /// <summary>快速檢查輸入文本是否包含至少一筆合法行內色碼（零清單配置快速判斷）。</summary>
    public static bool ContainsColorCode(string? text) => ContainsColorCodeCore(text, skipCodeFences: false);

    /// <summary>快速檢查原始多行文本於排除圍欄程式碼區塊 (<c>```</c>／<c>~~~</c>) 後是否包含至少一筆合法色碼。</summary>
    public static bool ContainsColorCodeSkippingCodeFences(string? text) => ContainsColorCodeCore(text, skipCodeFences: true);

    /// <summary>掃描輸入文本並依出現順序回傳所有合法且不重疊之色碼匹配結果。</summary>
    public static IReadOnlyList<ColorCodeMatch> FindMatches(string? text) => FindMatchesCore(text, skipCodeFences: false);

    /// <summary>掃描原始多行文本並回傳所有位於圍欄程式碼區塊 (<c>```</c>／<c>~~~</c>) 之外之合法色碼匹配結果。</summary>
    public static IReadOnlyList<ColorCodeMatch> FindMatchesSkippingCodeFences(string? text) => FindMatchesCore(text, skipCodeFences: true);

    private static bool MayContainColorCandidate(ReadOnlySpan<char> span) =>
        span.Length >= 4 && span.IndexOfAny(s_colorCandidateChars) >= 0;

    private static bool ContainsColorCodeCore(string? text, bool skipCodeFences)
    {
        if (string.IsNullOrEmpty(text) || !MayContainColorCandidate(text.AsSpan()))
        {
            return false;
        }

        List<(int Start, int End)>? fencedRanges = skipCodeFences ? FindFencedCodeBlockRanges(text) : null;
        foreach (Match candidate in ColorCandidateRegex().Matches(text))
        {
            if (IsInsideAnyRange(candidate.Index, candidate.Length, fencedRanges)) continue;
            if (TryValidateCandidate(text, candidate, out _)) return true;
        }

        return false;
    }

    private static List<ColorCodeMatch> FindMatchesCore(string? text, bool skipCodeFences)
    {
        if (string.IsNullOrEmpty(text) || !MayContainColorCandidate(text.AsSpan()))
        {
            return [];
        }

        List<(int Start, int End)>? fencedRanges = skipCodeFences ? FindFencedCodeBlockRanges(text) : null;
        List<ColorCodeMatch>? results = null;
        foreach (Match candidate in ColorCandidateRegex().Matches(text))
        {
            if (IsInsideAnyRange(candidate.Index, candidate.Length, fencedRanges)) continue;
            if (TryValidateCandidate(text, candidate, out ColorCodeMatch parsed))
            {
                results ??= [];
                results.Add(parsed);
            }
        }

        return results ?? [];
    }

    private static bool TryValidateCandidate(string fullText, Match candidate, out ColorCodeMatch parsed)
    {
        int start = candidate.Index;
        int length = candidate.Length;
        ReadOnlySpan<char> rawSpan = fullText.AsSpan(start, length);

        bool boundariesOk = candidate.Groups["hex"].Success
            ? HasValidHexBoundaries(fullText, start, length)
            : HasValidFunctionLeftBoundary(fullText, start);

        if (!boundariesOk || IsInsideUrlToken(fullText, start))
        {
            parsed = default;
            return false;
        }

        ParsedChannels? channels = candidate.Groups["hex"].Success
            ? ParseHexSpan(rawSpan)
            : ParseFunctionalColorSpan(rawSpan, allowExtendedHueUnits: true);

        if (channels is ParsedChannels c)
        {
            parsed = new ColorCodeMatch(start, length, candidate.Value, c.A, c.R, c.G, c.B, c.Format);
            return true;
        }

        parsed = default;
        return false;
    }

    private static bool HasValidHexBoundaries(string text, int start, int length)
    {
        if (start > 0)
        {
            char prev = text[start - 1];
            if (char.IsAsciiLetterOrDigit(prev) ||
                prev is '_' or '-' or '/' or '?' or '&' or '=' or '.' or '#' or '~' or '@' or '\\')
            {
                return false;
            }
        }

        int afterIdx = start + length;
        if (afterIdx < text.Length)
        {
            char next = text[afterIdx];
            if (char.IsAsciiLetterOrDigit(next) || next is '_' or '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasValidFunctionLeftBoundary(string text, int start)
    {
        if (start <= 0) return true;
        char prev = text[start - 1];
        return !char.IsAsciiLetterOrDigit(prev) && prev is not ('_' or '-' or '.');
    }

    private static bool IsInsideUrlToken(string text, int start)
    {
        int i = start - 1;
        while (i >= 0)
        {
            char ch = text[i];
            if (char.IsWhiteSpace(ch) ||
                ch is '<' or '>' or '"' or '\'' or '[' or ']' or '`' or '{' or '}' or
                    '（' or '）' or '「' or '」' or '『' or '』' or '【' or '】' or '，' or '。' or '、' or '；')
            {
                break;
            }

            i--;
        }

        int tokenStart = i + 1;
        if (tokenStart >= start) return false;

        ReadOnlySpan<char> prefix = text.AsSpan(tokenStart, start - tokenStart);
        while (prefix.Length > 0 && prefix[0] == '(') prefix = prefix[1..];

        return prefix.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               prefix.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               prefix.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
               prefix.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
    }

    private static List<(int Start, int End)>? FindFencedCodeBlockRanges(string text)
    {
        if (!text.Contains("```", StringComparison.Ordinal) &&
            !text.Contains("~~~", StringComparison.Ordinal))
        {
            return null;
        }

        List<(int Start, int End)>? ranges = null;
        bool inFence = false;
        char fenceChar = '\0';
        int fenceLen = 0;
        int fenceStart = 0;

        for (int idx = 0, len = text.Length; idx < len;)
        {
            int lineStart = idx;
            int lineEnd = text.IndexOfAny(['\r', '\n'], idx);
            int contentEnd;
            if (lineEnd < 0)
            {
                contentEnd = len;
                idx = len;
            }
            else
            {
                contentEnd = lineEnd;
                idx = (text[lineEnd] == '\r' && lineEnd + 1 < len && text[lineEnd + 1] == '\n')
                    ? lineEnd + 2
                    : lineEnd + 1;
            }

            ReadOnlySpan<char> line = text.AsSpan(lineStart, contentEnd - lineStart);

            int indent = 0;
            while (indent < line.Length && indent < 3 && line[indent] == ' ') indent++;
            if (indent >= line.Length) continue;

            char marker = line[indent];
            if (marker is not ('`' or '~')) continue;

            int run = 0;
            while (indent + run < line.Length && line[indent + run] == marker) run++;
            if (run < 3) continue;

            ReadOnlySpan<char> tail = line[(indent + run)..];
            if (!inFence)
            {
                if (marker == '`' && tail.IndexOf('`') >= 0) continue;
                inFence = true;
                fenceChar = marker;
                fenceLen = run;
                fenceStart = lineStart;
            }
            else if (marker == fenceChar && run >= fenceLen && tail.Trim().IsEmpty)
            {
                ranges ??= [];
                ranges.Add((fenceStart, idx));
                inFence = false;
                fenceChar = '\0';
                fenceLen = 0;
            }
        }

        if (inFence)
        {
            ranges ??= [];
            ranges.Add((fenceStart, text.Length));
        }

        return ranges;
    }

    private static bool IsInsideAnyRange(int start, int length, List<(int Start, int End)>? ranges)
    {
        if (ranges is null || ranges.Count == 0) return false;
        int end = start + length;
        for (int i = 0; i < ranges.Count; i++)
        {
            if (start >= ranges[i].Start && end <= ranges[i].End) return true;
        }

        return false;
    }
}
