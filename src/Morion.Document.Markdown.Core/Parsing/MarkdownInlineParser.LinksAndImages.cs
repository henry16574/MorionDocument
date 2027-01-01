using System.Diagnostics.CodeAnalysis;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

public static partial class MarkdownInlineParser
{
    private static bool TryParseLink(
        string text,
        ref int index,
        InlineParseContext context,
        int depth,
        ref Dictionary<int, int>? bracketCloseCache,
        [NotNullWhen(true)] out MarkdownLinkInline? linkInline)
    {
        linkInline = null;
        int closeBracket = FindMatchingCloseBracketCached(text, index, ref bracketCloseCache);
        if (closeBracket < 0)
        {
            return false;
        }

        int innerStart = index + 1;
        int innerLength = closeBracket - innerStart;
        int afterBracket = closeBracket + 1;

        if (afterBracket < text.Length && text[afterBracket] == '('
            && TryParseInlineLinkDestination(text, afterBracket, out string url, out string? title, out int afterParen))
        {
            string innerText = text.Substring(innerStart, innerLength);
            IReadOnlyList<MarkdownInline> children = ParseInlines(innerText, context, depth + 1, insideLink: true);
            linkInline = new MarkdownLinkInline(url, title, children);
            index = afterParen;
            return true;
        }

        if (context.Options.EnableReferenceLinks
            && context.LinkDefinitions.Count > 0
            && TryResolveReferenceLink(text, innerStart, innerLength, afterBracket, context, ref bracketCloseCache, out MarkdownLinkDefinition? linkDef, out int afterRef))
        {
            string innerText = text.Substring(innerStart, innerLength);
            IReadOnlyList<MarkdownInline> children = ParseInlines(innerText, context, depth + 1, insideLink: true);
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
        bool insideLink,
        ref Dictionary<int, int>? bracketCloseCache,
        [NotNullWhen(true)] out MarkdownImageInline? imageInline)
    {
        imageInline = null;
        int closeBracket = FindMatchingCloseBracketCached(text, index + 1, ref bracketCloseCache);
        if (closeBracket < 0)
        {
            return false;
        }

        int altStart = index + 2;
        int altLength = closeBracket - altStart;
        int afterBracket = closeBracket + 1;

        if (afterBracket < text.Length && text[afterBracket] == '('
            && TryParseInlineLinkDestination(text, afterBracket, out string url, out string? title, out int afterParen))
        {
            string altText = text.Substring(altStart, altLength);
            IReadOnlyList<MarkdownInline> altInlines = ParseInlines(altText, context, depth + 1, insideLink);
            imageInline = new MarkdownImageInline(url, title, altInlines);
            index = afterParen;
            return true;
        }

        if (context.Options.EnableReferenceLinks
            && context.LinkDefinitions.Count > 0
            && TryResolveReferenceLink(text, altStart, altLength, afterBracket, context, ref bracketCloseCache, out MarkdownLinkDefinition? linkDef, out int afterRef))
        {
            string altText = text.Substring(altStart, altLength);
            IReadOnlyList<MarkdownInline> altInlines = ParseInlines(altText, context, depth + 1, insideLink);
            imageInline = new MarkdownImageInline(linkDef.Url, linkDef.Title, altInlines, ReferenceLabel: linkDef.Label);
            index = afterRef;
            return true;
        }

        return false;
    }

    private static int FindMatchingCloseBracketCached(
        string text,
        int openBracketIndex,
        ref Dictionary<int, int>? bracketCloseCache)
    {
        if (bracketCloseCache is not null)
        {
            return bracketCloseCache.TryGetValue(openBracketIndex, out int cached) ? cached : -1;
        }

        int found = FindMatchingCloseBracket(text, openBracketIndex + 1);
        if ((found < 0 || found - openBracketIndex > 256) && text.Length - openBracketIndex > 256)
        {
            bracketCloseCache = BuildBracketCloseMap(text, openBracketIndex);
        }

        return found;
    }

    private static Dictionary<int, int> BuildBracketCloseMap(string text, int start)
    {
        var map = new Dictionary<int, int>();
        var stack = new Stack<int>();
        HashSet<int>? unmatchedTickCounts = null;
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
                while (i + openTicks < text.Length && text[i + openTicks] == '`') openTicks++;
                if (unmatchedTickCounts is not null && unmatchedTickCounts.Contains(openTicks))
                {
                    i += openTicks - 1;
                    continue;
                }

                int cursor = i + openTicks;
                bool closed = false;
                while (cursor < text.Length)
                {
                    if (text[cursor] == '`')
                    {
                        int closeTicks = 0;
                        while (cursor + closeTicks < text.Length && text[cursor + closeTicks] == '`') closeTicks++;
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
                    (unmatchedTickCounts ??= new HashSet<int>()).Add(openTicks);
                    i += openTicks - 1;
                }

                continue;
            }

            if (c == '[')
            {
                stack.Push(i);
            }
            else if (c == ']' && stack.Count > 0)
            {
                map[stack.Pop()] = i;
            }
        }

        return map;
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
        int innerStart,
        int innerLength,
        int afterFirstBracket,
        InlineParseContext context,
        ref Dictionary<int, int>? bracketCloseCache,
        [NotNullWhen(true)] out MarkdownLinkDefinition? definition,
        out int afterRef)
    {
        const int MaxReferenceLabelLength = 999;
        definition = null;
        afterRef = afterFirstBracket;

        if (afterFirstBracket < text.Length && text[afterFirstBracket] == '[')
        {
            int secondClose = FindMatchingCloseBracketCached(text, afterFirstBracket, ref bracketCloseCache);
            if (secondClose >= 0)
            {
                ReadOnlySpan<char> secondSpan = text.AsSpan(afterFirstBracket + 1, secondClose - (afterFirstBracket + 1));
                string key;
                if (secondSpan.IsWhiteSpace())
                {
                    if (innerLength is < 1 or > MaxReferenceLabelLength)
                    {
                        return false;
                    }

                    key = MarkdownBlockParser.NormalizeReferenceLabel(text.Substring(innerStart, innerLength));
                }
                else
                {
                    if (secondSpan.Length > MaxReferenceLabelLength)
                    {
                        return false;
                    }

                    key = MarkdownBlockParser.NormalizeReferenceLabel(secondSpan.ToString());
                }

                if (!string.IsNullOrEmpty(key) && context.LinkDefinitions.TryGetValue(key, out MarkdownLinkDefinition? found))
                {
                    definition = found;
                    afterRef = secondClose + 1;
                    return true;
                }
            }

            return false;
        }

        if (innerLength is < 1 or > MaxReferenceLabelLength)
        {
            return false;
        }

        string shortcutKey = MarkdownBlockParser.NormalizeReferenceLabel(text.Substring(innerStart, innerLength));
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
