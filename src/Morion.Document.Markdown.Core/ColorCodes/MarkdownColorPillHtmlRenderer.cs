using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Morion.Document.Markdown.Core.ColorCodes;

/// <summary>
/// 純靜態、零反射與 Span 安全之 Markdig HTML 後處理器，
/// 將聊天訊息中的色碼（<c>#RGB</c>、<c>#RRGGBB</c>、<c>#AARRGGBB</c>、<c>rgb(...)</c>、<c>rgba(...)</c>、<c>hsl(...)</c>、<c>hsla(...)</c>）
/// 轉換為內嵌 Fluent 2 色碼膠囊（色塊預覽 + 色碼文字 + 複製按鈕）。
/// </summary>
public static partial class MarkdownColorPillHtmlRenderer
{
    private const string DefaultCopyLabel = "Copy color code";
    private const string DefaultCopiedLabel = "Color code copied";
    private const string PillCssClass = "morion-color-pill";

    private const string FluentCopySvg =
        "<svg class=\"morion-color-pill-icon morion-color-pill-icon-copy\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\">" +
        "<path fill=\"currentColor\" d=\"M4 4.09V10.5A2.5 2.5 0 0 0 6.5 13h4.41c-.2.58-.76 1-1.41 1h-3A3.5 3.5 0 0 1 3 10.5v-5c0-.65.42-1.2 1-1.41ZM6.5 2h5A1.5 1.5 0 0 1 13 3.5v7a1.5 1.5 0 0 1-1.5 1.5h-5A1.5 1.5 0 0 1 5 10.5v-7A1.5 1.5 0 0 1 6.5 2Zm0 1a.5.5 0 0 0-.5.5v7c0 .28.22.5.5.5h5a.5.5 0 0 0 .5-.5v-7a.5.5 0 0 0-.5-.5h-5Z\"/>" +
        "</svg>";

    private const string FluentCheckSvg =
        "<svg class=\"morion-color-pill-icon morion-color-pill-icon-check\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\">" +
        "<path fill=\"currentColor\" d=\"M13.86 3.66a.5.5 0 0 1-.02.7l-7.93 7.48a.6.6 0 0 1-.84-.02L2.4 9.1a.5.5 0 0 1 .72-.7l2.38 2.44 7.65-7.2a.5.5 0 0 1 .7.02Z\"/>" +
        "</svg>";

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_&#])#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})(?![0-9A-Za-z_])|(?<![A-Za-z0-9_-])(?:rgba?|hsla?)\(\s*[^()]{3,64}\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColorTokenCandidateRegex();

    private struct HtmlProtectionState
    {
        public int PreDepth;
        public int AnchorDepth;
        public int CodeDepth;
        public int ScriptDepth;
        public int StyleDepth;
        public int ButtonDepth;
        public int TextareaDepth;
        public int SvgDepth;
        public int ExistingPillDepth;

        public readonly bool IsProtected =>
            PreDepth > 0
            || AnchorDepth > 0
            || CodeDepth > 0
            || ScriptDepth > 0
            || StyleDepth > 0
            || ButtonDepth > 0
            || TextareaDepth > 0
            || SvgDepth > 0
            || ExistingPillDepth > 0;

        public void Update(ReadOnlySpan<char> tagSpan, ReadOnlySpan<char> tagName, bool isClosing, bool isSelfClosing)
        {
            if (tagName.IsEmpty || isSelfClosing)
            {
                return;
            }

            if (tagName.Equals("span", StringComparison.OrdinalIgnoreCase))
            {
                if (isClosing)
                {
                    if (ExistingPillDepth > 0) ExistingPillDepth--;
                }
                else if (ExistingPillDepth > 0 || HasCssClassToken(tagSpan, PillCssClass))
                {
                    ExistingPillDepth++;
                }

                return;
            }

            int delta = isClosing ? -1 : 1;
            if (tagName.Equals("pre", StringComparison.OrdinalIgnoreCase)) PreDepth = Math.Max(0, PreDepth + delta);
            else if (tagName.Equals("a", StringComparison.OrdinalIgnoreCase)) AnchorDepth = Math.Max(0, AnchorDepth + delta);
            else if (tagName.Equals("code", StringComparison.OrdinalIgnoreCase)) CodeDepth = Math.Max(0, CodeDepth + delta);
            else if (tagName.Equals("script", StringComparison.OrdinalIgnoreCase)) ScriptDepth = Math.Max(0, ScriptDepth + delta);
            else if (tagName.Equals("style", StringComparison.OrdinalIgnoreCase)) StyleDepth = Math.Max(0, StyleDepth + delta);
            else if (tagName.Equals("button", StringComparison.OrdinalIgnoreCase)) ButtonDepth = Math.Max(0, ButtonDepth + delta);
            else if (tagName.Equals("textarea", StringComparison.OrdinalIgnoreCase)) TextareaDepth = Math.Max(0, TextareaDepth + delta);
            else if (tagName.Equals("svg", StringComparison.OrdinalIgnoreCase)) SvgDepth = Math.Max(0, SvgDepth + delta);
        }
    }

    /// <summary>
    /// 增強 Markdig 產出之 HTML，將純色碼行內 <c>&lt;code&gt;</c> 與正文中的色碼轉換為內嵌 Fluent 2 色碼膠囊，
    /// 同時完整保留 <c>&lt;pre&gt;</c>、<c>&lt;a&gt;</c>、一般行內程式碼片段、HTML 標籤屬性及既有膠囊。
    /// </summary>
    public static string Enhance(string? html, string? copyLabel = null, string? copiedLabel = null)
    {
        if (string.IsNullOrEmpty(html))
        {
            return html ?? string.Empty;
        }

        ReadOnlySpan<char> fullSpan = html.AsSpan();
        if (!MayContainColorToken(fullSpan))
        {
            return html;
        }

        string safeCopyLabel = WebUtility.HtmlEncode(
            string.IsNullOrWhiteSpace(copyLabel) ? DefaultCopyLabel : copyLabel);
        string safeCopiedLabel = WebUtility.HtmlEncode(
            string.IsNullOrWhiteSpace(copiedLabel) ? DefaultCopiedLabel : copiedLabel);

        var sb = new StringBuilder(html.Length + 256);
        HtmlProtectionState protection = default;
        int pos = 0;

        while (pos < html.Length)
        {
            if (html[pos] == '<')
            {
                if (fullSpan[pos..].StartsWith("<!--", StringComparison.Ordinal))
                {
                    int commentEnd = html.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                    int endExclusive = commentEnd >= 0 ? commentEnd + 3 : html.Length;
                    sb.Append(html, pos, endExclusive - pos);
                    pos = endExclusive;
                    continue;
                }

                if (IsPotentialHtmlTagStart(fullSpan, pos))
                {
                    int tagEnd = FindTagEnd(fullSpan, pos);
                    if (tagEnd >= 0)
                    {
                        ReadOnlySpan<char> tagSpan = fullSpan.Slice(pos, tagEnd - pos + 1);
                        ParseTagHeader(tagSpan, out ReadOnlySpan<char> tagName, out bool isClosing, out bool isSelfClosing);

                        if (!protection.IsProtected
                            && !isClosing
                            && !isSelfClosing
                            && tagName.Equals("code", StringComparison.OrdinalIgnoreCase)
                            && TryConsumeStandaloneColorCodeElement(
                                html,
                                tagEnd + 1,
                                safeCopyLabel,
                                safeCopiedLabel,
                                sb,
                                out int nextPosAfterClose))
                        {
                            pos = nextPosAfterClose;
                            continue;
                        }

                        protection.Update(tagSpan, tagName, isClosing, isSelfClosing);
                        sb.Append(html, pos, tagEnd - pos + 1);
                        pos = tagEnd + 1;
                        continue;
                    }
                }

                sb.Append('<');
                pos++;
                continue;
            }

            int nextTag = html.IndexOf('<', pos);
            int textEnd = nextTag < 0 ? html.Length : nextTag;
            int textLen = textEnd - pos;

            if (protection.IsProtected || !MayContainColorToken(fullSpan.Slice(pos, textLen)))
            {
                sb.Append(html, pos, textLen);
            }
            else
            {
                AppendEnhancedPlainText(fullSpan.Slice(pos, textLen), safeCopyLabel, safeCopiedLabel, sb);
            }

            pos = textEnd;
        }

        return sb.ToString();
    }

    private static bool TryConsumeStandaloneColorCodeElement(
        string html,
        int contentStart,
        string safeCopyLabel,
        string safeCopiedLabel,
        StringBuilder sb,
        out int nextPosAfterClose)
    {
        nextPosAfterClose = 0;

        int nextLt = html.IndexOf('<', contentStart);
        if (nextLt < 0)
        {
            return false;
        }

        int contentLen = nextLt - contentStart;
        if (contentLen <= 0 || contentLen > 96)
        {
            return false;
        }

        ReadOnlySpan<char> fullSpan = html.AsSpan();
        int closeTagEnd = FindTagEnd(fullSpan, nextLt);
        if (closeTagEnd < 0)
        {
            return false;
        }

        ReadOnlySpan<char> closeTagSpan = fullSpan.Slice(nextLt, closeTagEnd - nextLt + 1);
        ParseTagHeader(closeTagSpan, out ReadOnlySpan<char> closeTagName, out bool isClosing, out _);
        if (!isClosing || !closeTagName.Equals("code", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        ReadOnlySpan<char> innerSpan = fullSpan.Slice(contentStart, contentLen);
        string decoded = innerSpan.Contains('&')
            ? WebUtility.HtmlDecode(innerSpan.ToString())
            : innerSpan.ToString();

        ReadOnlySpan<char> trimmed = decoded.AsSpan().Trim();
        if (!MarkdownColorCodeEngine.TryParseExact(trimmed, out ColorCodeMatch parsedColor, allowExtendedHueUnits: false))
        {
            return false;
        }

        AppendColorPillHtml(trimmed, parsedColor, safeCopyLabel, safeCopiedLabel, sb);
        nextPosAfterClose = closeTagEnd + 1;
        return true;
    }

    private static void AppendEnhancedPlainText(
        ReadOnlySpan<char> text,
        string safeCopyLabel,
        string safeCopiedLabel,
        StringBuilder sb)
    {
        int lastCopiedIndex = 0;

        foreach (ValueMatch match in ColorTokenCandidateRegex().EnumerateMatches(text))
        {
            ReadOnlySpan<char> candidate = text.Slice(match.Index, match.Length);

            if (candidate[0] == '#' && IsInsideUrlFragment(text, match.Index))
            {
                continue;
            }

            if (!MarkdownColorCodeEngine.TryParseExact(candidate, out ColorCodeMatch parsedColor, allowExtendedHueUnits: false))
            {
                continue;
            }

            if (match.Index > lastCopiedIndex)
            {
                sb.Append(text.Slice(lastCopiedIndex, match.Index - lastCopiedIndex));
            }

            AppendColorPillHtml(candidate, parsedColor, safeCopyLabel, safeCopiedLabel, sb);
            lastCopiedIndex = match.Index + match.Length;
        }

        if (lastCopiedIndex < text.Length)
        {
            sb.Append(text[lastCopiedIndex..]);
        }
    }

    private static void AppendColorPillHtml(
        ReadOnlySpan<char> rawColorCode,
        ColorCodeMatch parsedColor,
        string safeCopyLabel,
        string safeCopiedLabel,
        StringBuilder sb)
    {
        string encodedCode = WebUtility.HtmlEncode(rawColorCode.ToString());
        string cssColor = parsedColor.ToCssColorString();

        sb.Append("<span class=\"morion-color-pill\">");
        sb.Append("<span class=\"morion-color-pill-swatch\" aria-hidden=\"true\">");
        sb.Append("<span class=\"morion-color-pill-swatch-fill\" style=\"background-color:");
        sb.Append(cssColor);
        sb.Append(";\"></span></span>");
        sb.Append("<span class=\"morion-color-pill-code\">");
        sb.Append(encodedCode);
        sb.Append("</span>");
        sb.Append("<button type=\"button\" class=\"morion-color-pill-copy\" data-color-copy=\"");
        sb.Append(encodedCode);
        sb.Append("\" data-label-copy=\"");
        sb.Append(safeCopyLabel);
        sb.Append("\" data-label-copied=\"");
        sb.Append(safeCopiedLabel);
        sb.Append("\" title=\"");
        sb.Append(safeCopyLabel);
        sb.Append("\" aria-label=\"");
        sb.Append(safeCopyLabel);
        sb.Append("\">");
        sb.Append(FluentCopySvg);
        sb.Append(FluentCheckSvg);
        sb.Append("</button></span>");
    }

    private static bool MayContainColorToken(ReadOnlySpan<char> span) =>
        span.IndexOf('#') >= 0
        || span.Contains("rgb(", StringComparison.OrdinalIgnoreCase)
        || span.Contains("rgba(", StringComparison.OrdinalIgnoreCase)
        || span.Contains("hsl(", StringComparison.OrdinalIgnoreCase)
        || span.Contains("hsla(", StringComparison.OrdinalIgnoreCase);

    private static bool IsInsideUrlFragment(ReadOnlySpan<char> text, int hashIndex)
    {
        int tokenStart = hashIndex;
        while (tokenStart > 0)
        {
            char c = text[tokenStart - 1];
            if (char.IsWhiteSpace(c)
                || c is '(' or ')' or '[' or ']' or '{' or '}' or '<' or '>' or '"' or '\'' or ',' or ';' or '`'
                || c is '（' or '）' or '「' or '」' or '【' or '】' or '、' or '。' or '，' or '；')
            {
                break;
            }

            tokenStart--;
        }

        if (tokenStart == hashIndex)
        {
            return false;
        }

        ReadOnlySpan<char> prefix = text.Slice(tokenStart, hashIndex - tokenStart);
        if (prefix.Contains("://", StringComparison.Ordinal)
            || prefix.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return prefix[^1] == '/' && (prefix[0] == '/' || prefix.Contains('.'));
    }

    private static bool IsPotentialHtmlTagStart(ReadOnlySpan<char> span, int ltIndex)
    {
        if (ltIndex + 1 >= span.Length) return false;
        char next = span[ltIndex + 1];
        return char.IsAsciiLetter(next) || next is '/' or '!';
    }

    private static int FindTagEnd(ReadOnlySpan<char> span, int start)
    {
        char quote = '\0';
        for (int i = start + 1; i < span.Length; i++)
        {
            char c = span[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }

            if (c is '"' or '\'') { quote = c; continue; }
            if (c == '>') return i;
        }

        return -1;
    }

    private static void ParseTagHeader(
        ReadOnlySpan<char> tagSpan,
        out ReadOnlySpan<char> tagName,
        out bool isClosing,
        out bool isSelfClosing)
    {
        tagName = ReadOnlySpan<char>.Empty;
        isClosing = false;
        isSelfClosing = false;

        if (tagSpan.Length < 3 || tagSpan[0] != '<' || tagSpan[^1] != '>')
        {
            return;
        }

        int i = 1;
        if (tagSpan[i] == '/')
        {
            isClosing = true;
            i++;
        }

        while (i < tagSpan.Length - 1 && char.IsWhiteSpace(tagSpan[i])) i++;

        int nameStart = i;
        while (i < tagSpan.Length - 1 && (char.IsAsciiLetterOrDigit(tagSpan[i]) || tagSpan[i] == '-')) i++;
        tagName = tagSpan.Slice(nameStart, i - nameStart);

        if (!isClosing)
        {
            int endCheck = tagSpan.Length - 2;
            while (endCheck > nameStart && char.IsWhiteSpace(tagSpan[endCheck])) endCheck--;
            isSelfClosing = endCheck > nameStart && tagSpan[endCheck] == '/';
        }
    }

    private static bool HasCssClassToken(ReadOnlySpan<char> tagSpan, ReadOnlySpan<char> targetClass)
    {
        int i = 1;
        int limit = tagSpan.Length - 1;
        while (i < limit && !char.IsWhiteSpace(tagSpan[i])) i++;

        while (i < limit)
        {
            while (i < limit && (char.IsWhiteSpace(tagSpan[i]) || tagSpan[i] == '/')) i++;
            int attrNameStart = i;
            while (i < limit && !char.IsWhiteSpace(tagSpan[i]) && tagSpan[i] is not '=' and not '/') i++;
            ReadOnlySpan<char> attrName = tagSpan.Slice(attrNameStart, i - attrNameStart);
            if (attrName.IsEmpty) break;

            while (i < limit && char.IsWhiteSpace(tagSpan[i])) i++;
            if (i >= limit || tagSpan[i] != '=') continue;

            i++;
            while (i < limit && char.IsWhiteSpace(tagSpan[i])) i++;
            if (i >= limit) break;

            ReadOnlySpan<char> attrValue;
            if (tagSpan[i] is '"' or '\'')
            {
                char quote = tagSpan[i++];
                int valStart = i;
                while (i < limit && tagSpan[i] != quote) i++;
                attrValue = tagSpan.Slice(valStart, i - valStart);
                if (i < limit && tagSpan[i] == quote) i++;
            }
            else
            {
                int valStart = i;
                while (i < limit && !char.IsWhiteSpace(tagSpan[i])) i++;
                attrValue = tagSpan.Slice(valStart, i - valStart);
            }

            if (attrName.Equals("class", StringComparison.OrdinalIgnoreCase)
                && ContainsWhitespaceSeparatedToken(attrValue, targetClass))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsWhitespaceSeparatedToken(ReadOnlySpan<char> value, ReadOnlySpan<char> token)
    {
        int i = 0;
        while (i < value.Length)
        {
            while (i < value.Length && char.IsWhiteSpace(value[i])) i++;
            int start = i;
            while (i < value.Length && !char.IsWhiteSpace(value[i])) i++;
            if (i > start && value.Slice(start, i - start).Equals(token, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
