using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

public static partial class MarkdownInlineParser
{
    private static readonly FrozenDictionary<string, string> s_namedHtmlEntities =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["amp"] = "&",
            ["lt"] = "<",
            ["gt"] = ">",
            ["quot"] = "\"",
            ["apos"] = "'",
            ["nbsp"] = "\u00A0",
            ["copy"] = "\u00A9",
            ["reg"] = "\u00AE",
            ["trade"] = "\u2122",
            ["mdash"] = "\u2014",
            ["ndash"] = "\u2013",
            ["hellip"] = "\u2026",
            ["lsquo"] = "\u2018",
            ["rsquo"] = "\u2019",
            ["ldquo"] = "\u201C",
            ["rdquo"] = "\u201D",
            ["laquo"] = "\u00AB",
            ["raquo"] = "\u00BB",
            ["bull"] = "\u2022",
            ["middot"] = "\u00B7",
            ["sect"] = "\u00A7",
            ["para"] = "\u00B6",
            ["deg"] = "\u00B0",
            ["plusmn"] = "\u00B1",
            ["times"] = "\u00D7",
            ["divide"] = "\u00F7",
            ["cent"] = "\u00A2",
            ["pound"] = "\u00A3",
            ["yen"] = "\u00A5",
            ["euro"] = "\u20AC",
            ["larr"] = "\u2190",
            ["uarr"] = "\u2191",
            ["rarr"] = "\u2192",
            ["darr"] = "\u2193",
            ["harr"] = "\u2194",
            ["le"] = "\u2264",
            ["ge"] = "\u2265",
            ["ne"] = "\u2260",
            ["asymp"] = "\u2248",
            ["equiv"] = "\u2261",
            ["infin"] = "\u221E",
            ["ensp"] = "\u2002",
            ["emsp"] = "\u2003",
            ["thinsp"] = "\u2009",
            ["zwnj"] = "\u200C",
            ["zwj"] = "\u200D",
            ["shy"] = "\u00AD",
            ["auml"] = "\u00E4",
            ["ouml"] = "\u00F6",
            ["uuml"] = "\u00FC",
            ["Auml"] = "\u00C4",
            ["Ouml"] = "\u00D6",
            ["Uuml"] = "\u00DC",
            ["szlig"] = "\u00DF",
            ["frac12"] = "\u00BD",
            ["frac14"] = "\u00BC",
            ["frac34"] = "\u00BE"
        }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static string UnescapeAndDecodeEntities(string input)
    {
        if (string.IsNullOrEmpty(input) || (!input.Contains('\\') && !input.Contains('&')))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\\' && i + 1 < input.Length && AsciiPunctuation.Contains(input[i + 1]))
            {
                sb.Append(input[i + 1]);
                i++;
                continue;
            }

            if (c == '&' && TryDecodeHtmlEntity(input, i, out string decoded, out int endIdx))
            {
                sb.Append(decoded);
                i = endIdx - 1;
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static bool TryDecodeHtmlEntity(string text, int startIndex, out string decoded, out int endIndex)
    {
        decoded = string.Empty;
        endIndex = startIndex;

        int maxScan = Math.Min(text.Length, startIndex + 36);
        int semiIndex = -1;
        for (int i = startIndex + 1; i < maxScan; i++)
        {
            char c = text[i];
            if (c == ';')
            {
                semiIndex = i;
                break;
            }

            if (char.IsWhiteSpace(c) || c == '&' || c == '<')
            {
                return false;
            }
        }

        if (semiIndex <= startIndex + 1)
        {
            return false;
        }

        ReadOnlySpan<char> body = text.AsSpan(startIndex + 1, semiIndex - (startIndex + 1));
        if (body[0] == '#')
        {
            if (body.Length < 2)
            {
                return false;
            }

            int codePoint;
            if (body[1] is 'x' or 'X')
            {
                ReadOnlySpan<char> hex = body[2..];
                if (hex.Length is < 1 or > 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out codePoint))
                {
                    return false;
                }
            }
            else
            {
                ReadOnlySpan<char> dec = body[1..];
                if (dec.Length is < 1 or > 7 || !int.TryParse(dec, NumberStyles.Integer, CultureInfo.InvariantCulture, out codePoint))
                {
                    return false;
                }
            }

            if (codePoint == 0 || !Rune.TryCreate(codePoint, out Rune rune))
            {
                decoded = "\uFFFD";
            }
            else
            {
                decoded = rune.ToString();
            }

            endIndex = semiIndex + 1;
            return true;
        }

        string name = body.ToString();
        if (s_namedHtmlEntities.TryGetValue(name, out string? mapped))
        {
            decoded = mapped;
            endIndex = semiIndex + 1;
            return true;
        }

        return false;
    }

    private static bool TryParseAngleAutolinkOrHtml(string text, ref int index, [NotNullWhen(true)] out MarkdownInline? inline)
    {
        inline = null;
        if (index + 2 >= text.Length)
        {
            return false;
        }

        if (text.AsSpan(index).StartsWith("<!--", StringComparison.Ordinal))
        {
            int endComment = text.IndexOf("-->", index + 4, StringComparison.Ordinal);
            if (endComment >= 0)
            {
                int end = endComment + 3;
                inline = new MarkdownHtmlInline(text[index..end]);
                index = end;
                return true;
            }
        }

        if (text.AsSpan(index).StartsWith("<?", StringComparison.Ordinal))
        {
            int endPi = text.IndexOf("?>", index + 2, StringComparison.Ordinal);
            if (endPi >= 0)
            {
                int end = endPi + 2;
                inline = new MarkdownHtmlInline(text[index..end]);
                index = end;
                return true;
            }
        }

        if (text.AsSpan(index).StartsWith("<![CDATA[", StringComparison.OrdinalIgnoreCase))
        {
            int endCdata = text.IndexOf("]]>", index + 9, StringComparison.Ordinal);
            if (endCdata >= 0)
            {
                int end = endCdata + 3;
                inline = new MarkdownHtmlInline(text[index..end]);
                index = end;
                return true;
            }
        }

        int closeGt = FindTagOrAutolinkEnd(text, index);
        if (closeGt < 0)
        {
            return false;
        }

        string inner = text[(index + 1)..closeGt];
        if (IsUriAutolink(inner))
        {
            inline = new MarkdownLinkInline(inner, null, [new MarkdownTextInline(inner)], IsAutolink: true);
            index = closeGt + 1;
            return true;
        }

        if (IsEmailAutolink(inner))
        {
            inline = new MarkdownLinkInline("mailto:" + inner, null, [new MarkdownTextInline(inner)], IsAutolink: true);
            index = closeGt + 1;
            return true;
        }

        if (IsValidHtmlTagInner(inner))
        {
            inline = new MarkdownHtmlInline(text[index..(closeGt + 1)]);
            index = closeGt + 1;
            return true;
        }

        return false;
    }

    private static int FindTagOrAutolinkEnd(string text, int ltIndex)
    {
        char quote = '\0';
        for (int i = ltIndex + 1; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (c == '<')
            {
                return -1;
            }

            if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsUriAutolink(string inner)
    {
        int colon = inner.IndexOf(':');
        if (colon < 2 || colon > 32)
        {
            return false;
        }

        if (!char.IsAsciiLetter(inner[0]))
        {
            return false;
        }

        for (int i = 1; i < colon; i++)
        {
            char c = inner[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '.' or '-'))
            {
                return false;
            }
        }

        for (int i = colon + 1; i < inner.Length; i++)
        {
            if (char.IsWhiteSpace(inner[i]) || char.IsControl(inner[i]) || inner[i] is '<' or '>')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsEmailAutolink(string inner)
    {
        int at = inner.IndexOf('@');
        if (at <= 0 || at >= inner.Length - 2 || inner.IndexOf('@', at + 1) >= 0)
        {
            return false;
        }

        for (int i = 0; i < inner.Length; i++)
        {
            if (char.IsWhiteSpace(inner[i]) || inner[i] is '<' or '>')
            {
                return false;
            }
        }

        return inner[(at + 1)..].Contains('.');
    }

    private static bool IsValidHtmlTagInner(string inner)
    {
        if (string.IsNullOrEmpty(inner))
        {
            return false;
        }

        int pos = inner[0] == '/' ? 1 : (inner[0] == '!' ? 1 : 0);
        if (pos >= inner.Length || !char.IsAsciiLetter(inner[pos]))
        {
            return false;
        }

        return true;
    }

    private static bool TryParseGfmBareAutolink(
        string text,
        ref int index,
        StringBuilder textBuffer,
        [NotNullWhen(true)] out MarkdownLinkInline? bareLink)
    {
        bareLink = null;
        if (textBuffer.Length > 0)
        {
            char prev = textBuffer[^1];
            if (char.IsAsciiLetterOrDigit(prev) || prev is '_' or '/' or '.')
            {
                return false;
            }
        }

        ReadOnlySpan<char> slice = text.AsSpan(index);
        bool isWww = slice.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        bool isHttp = slice.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || slice.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        if (isHttp || isWww)
        {
            int end = index;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ('<' or '>'))
            {
                end++;
            }

            end = TrimTrailingAutolinkPunctuation(text, index, end);
            if (end <= index + (isWww ? 4 : 8))
            {
                return false;
            }

            string rawUrl = text[index..end];
            if (!rawUrl.Contains('.'))
            {
                return false;
            }

            string targetUrl = isWww ? "http://" + rawUrl : rawUrl;
            bareLink = new MarkdownLinkInline(targetUrl, null, [new MarkdownTextInline(rawUrl)], IsAutolink: true);
            index = end;
            return true;
        }

        if (TryMatchBareEmail(text, index, out string email, out int emailEnd))
        {
            bareLink = new MarkdownLinkInline("mailto:" + email, null, [new MarkdownTextInline(email)], IsAutolink: true);
            index = emailEnd;
            return true;
        }

        return false;
    }

    private static int TrimTrailingAutolinkPunctuation(string text, int start, int end)
    {
        while (end > start)
        {
            char last = text[end - 1];
            if (last is '.' or ',' or '!' or '?' or ':' or ';' or '\'' or '"' or '*' or '_' or '~')
            {
                end--;
                continue;
            }

            if (last == ')')
            {
                int openParens = 0;
                int closeParens = 0;
                for (int i = start; i < end; i++)
                {
                    if (text[i] == '(') openParens++;
                    else if (text[i] == ')') closeParens++;
                }

                if (closeParens > openParens)
                {
                    end--;
                    continue;
                }
            }

            break;
        }

        return end;
    }

    private static bool TryMatchBareEmail(string text, int start, out string email, out int endIndex)
    {
        email = string.Empty;
        endIndex = start;

        int i = start;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '_' or '-' or '+'))
        {
            i++;
        }

        if (i == start || i >= text.Length || text[i] != '@')
        {
            return false;
        }

        int at = i;
        i++;
        int domainStart = i;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '-' or '_'))
        {
            i++;
        }

        while (i > domainStart && text[i - 1] is '.' or '-' or '_')
        {
            i--;
        }

        if (i <= domainStart || !text.AsSpan(domainStart, i - domainStart).Contains('.'))
        {
            return false;
        }

        if (i < text.Length && char.IsAsciiLetterOrDigit(text[i]))
        {
            return false;
        }

        email = text[start..i];
        endIndex = i;
        return at > start;
    }

    private static bool TryParseFootnoteReference(
        string text,
        ref int index,
        InlineParseContext context,
        [NotNullWhen(true)] out MarkdownFootnoteReferenceInline? footnoteRef)
    {
        footnoteRef = null;
        if (index + 3 >= text.Length || text[index] != '[' || text[index + 1] != '^')
        {
            return false;
        }

        int close = text.IndexOf(']', index + 2);
        if (close <= index + 2)
        {
            return false;
        }

        ReadOnlySpan<char> labelSpan = text.AsSpan(index + 2, close - (index + 2));
        if (labelSpan.IsWhiteSpace() || labelSpan.Contains(' ') || labelSpan.Contains('\t') || labelSpan.Contains('['))
        {
            return false;
        }

        if (close + 1 < text.Length && text[close + 1] is '(' or '[' or ':')
        {
            return false;
        }

        string label = labelSpan.ToString();
        if (!context.FootnoteDefinitions.ContainsKey(label))
        {
            return false;
        }

        int assignedIndex = context.GetOrAssignFootnoteIndex(label);
        footnoteRef = new MarkdownFootnoteReferenceInline(label, assignedIndex);
        index = close + 1;
        return true;
    }

    private static bool TryParseLink(
        string text,
        ref int index,
        InlineParseContext context,
        int depth,
        [NotNullWhen(true)] out MarkdownLinkInline? linkInline)
    {
        linkInline = null;
        int closeBracket = FindMatchingCloseBracket(text, index + 1);
        if (closeBracket < 0)
        {
            return false;
        }

        string innerText = text[(index + 1)..closeBracket];
        int afterBracket = closeBracket + 1;

        if (afterBracket < text.Length && text[afterBracket] == '('
            && TryParseInlineLinkDestination(text, afterBracket, out string url, out string? title, out int afterParen))
        {
            IReadOnlyList<MarkdownInline> children = ParseInlines(innerText, context, depth + 1);
            linkInline = new MarkdownLinkInline(url, title, children);
            index = afterParen;
            return true;
        }

        if (context.Options.EnableReferenceLinks
            && TryResolveReferenceLink(text, innerText, afterBracket, context, out MarkdownLinkDefinition? linkDef, out int afterRef))
        {
            IReadOnlyList<MarkdownInline> children = ParseInlines(innerText, context, depth + 1);
            linkInline = new MarkdownLinkInline(linkDef.Url, linkDef.Title, children, IsAutolink: false, ReferenceLabel: linkDef.Label);
            index = afterRef;
            return true;
        }

        return false;
    }

    private static bool TryParseImage(
        string text,
        ref int index,
        InlineParseContext context,
        int depth,
        [NotNullWhen(true)] out MarkdownImageInline? imageInline)
    {
        imageInline = null;
        int closeBracket = FindMatchingCloseBracket(text, index + 2);
        if (closeBracket < 0)
        {
            return false;
        }

        string altText = text[(index + 2)..closeBracket];
        int afterBracket = closeBracket + 1;

        if (afterBracket < text.Length && text[afterBracket] == '('
            && TryParseInlineLinkDestination(text, afterBracket, out string url, out string? title, out int afterParen))
        {
            IReadOnlyList<MarkdownInline> altInlines = ParseInlines(altText, context, depth + 1);
            imageInline = new MarkdownImageInline(url, title, altInlines);
            index = afterParen;
            return true;
        }

        if (context.Options.EnableReferenceLinks
            && TryResolveReferenceLink(text, altText, afterBracket, context, out MarkdownLinkDefinition? linkDef, out int afterRef))
        {
            IReadOnlyList<MarkdownInline> altInlines = ParseInlines(altText, context, depth + 1);
            imageInline = new MarkdownImageInline(linkDef.Url, linkDef.Title, altInlines, ReferenceLabel: linkDef.Label);
            index = afterRef;
            return true;
        }

        return false;
    }

    private static int FindMatchingCloseBracket(string text, int start)
    {
        int bracketDepth = 1;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (c == '`')
            {
                int openTicks = 0;
                while (i + openTicks < text.Length && text[i + openTicks] == '`')
                {
                    openTicks++;
                }

                int cursor = i + openTicks;
                bool closed = false;
                while (cursor < text.Length)
                {
                    if (text[cursor] == '`')
                    {
                        int closeTicks = 0;
                        while (cursor + closeTicks < text.Length && text[cursor + closeTicks] == '`')
                        {
                            closeTicks++;
                        }

                        if (closeTicks == openTicks)
                        {
                            i = cursor + closeTicks - 1;
                            closed = true;
                            break;
                        }

                        cursor += closeTicks;
                        continue;
                    }

                    cursor++;
                }

                if (!closed)
                {
                    i += openTicks - 1;
                }

                continue;
            }

            if (c == '[')
            {
                bracketDepth++;
            }
            else if (c == ']')
            {
                bracketDepth--;
                if (bracketDepth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static bool TryParseInlineLinkDestination(
        string text,
        int openParenIndex,
        out string url,
        out string? title,
        out int afterCloseParen)
    {
        url = string.Empty;
        title = null;
        afterCloseParen = openParenIndex;

        int i = openParenIndex + 1;
        SkipWhitespace(text, ref i);
        if (i >= text.Length)
        {
            return false;
        }

        if (text[i] == ')')
        {
            afterCloseParen = i + 1;
            return true;
        }

        if (text[i] == '<')
        {
            int urlStart = i + 1;
            int cursor = urlStart;
            while (cursor < text.Length && text[cursor] != '>')
            {
                if (text[cursor] == '\\' && cursor + 1 < text.Length)
                {
                    cursor += 2;
                    continue;
                }

                if (text[cursor] is '<' or '\n')
                {
                    return false;
                }

                cursor++;
            }

            if (cursor >= text.Length)
            {
                return false;
            }

            url = UnescapeAndDecodeEntities(text[urlStart..cursor]);
            i = cursor + 1;
        }
        else
        {
            int urlStart = i;
            int parenDepth = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    i += 2;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    break;
                }

                if (c == '(')
                {
                    parenDepth++;
                }
                else if (c == ')')
                {
                    if (parenDepth == 0)
                    {
                        break;
                    }

                    parenDepth--;
                }

                i++;
            }

            if (parenDepth != 0)
            {
                return false;
            }

            url = UnescapeAndDecodeEntities(text[urlStart..i]);
        }

        SkipWhitespace(text, ref i);
        if (i < text.Length && text[i] is '"' or '\'' or '(')
        {
            char closeTitle = text[i] == '(' ? ')' : text[i];
            int titleStart = i + 1;
            int cursor = titleStart;
            while (cursor < text.Length && text[cursor] != closeTitle)
            {
                if (text[cursor] == '\\' && cursor + 1 < text.Length)
                {
                    cursor += 2;
                    continue;
                }

                cursor++;
            }

            if (cursor >= text.Length)
            {
                return false;
            }

            title = UnescapeAndDecodeEntities(text[titleStart..cursor]);
            i = cursor + 1;
            SkipWhitespace(text, ref i);
        }

        if (i >= text.Length || text[i] != ')')
        {
            return false;
        }

        afterCloseParen = i + 1;
        return true;
    }

    private static bool TryResolveReferenceLink(
        string text,
        string innerText,
        int afterFirstBracket,
        InlineParseContext context,
        [NotNullWhen(true)] out MarkdownLinkDefinition? definition,
        out int afterRef)
    {
        definition = null;
        afterRef = afterFirstBracket;

        if (afterFirstBracket < text.Length && text[afterFirstBracket] == '[')
        {
            int secondClose = FindMatchingCloseBracket(text, afterFirstBracket + 1);
            if (secondClose >= 0)
            {
                string rawSecondLabel = text[(afterFirstBracket + 1)..secondClose];
                string key = string.IsNullOrWhiteSpace(rawSecondLabel)
                    ? MarkdownBlockParser.NormalizeReferenceLabel(innerText)
                    : MarkdownBlockParser.NormalizeReferenceLabel(rawSecondLabel);

                if (!string.IsNullOrEmpty(key) && context.LinkDefinitions.TryGetValue(key, out MarkdownLinkDefinition? found))
                {
                    definition = found;
                    afterRef = secondClose + 1;
                    return true;
                }
            }

            return false;
        }

        string shortcutKey = MarkdownBlockParser.NormalizeReferenceLabel(innerText);
        if (!string.IsNullOrEmpty(shortcutKey) && context.LinkDefinitions.TryGetValue(shortcutKey, out MarkdownLinkDefinition? shortcutDef))
        {
            definition = shortcutDef;
            afterRef = afterFirstBracket;
            return true;
        }

        return false;
    }

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }
}
