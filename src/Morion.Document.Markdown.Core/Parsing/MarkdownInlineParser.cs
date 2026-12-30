using System.Diagnostics.CodeAnalysis;
using System.Text;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

/// <summary>
/// 純 .NET 10 BCL、無外部相依與線性時間複雜度之 Markdown 行內語法解析器。
/// </summary>
public static partial class MarkdownInlineParser
{
    private const string AsciiPunctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
    private static readonly bool s_isUtf8StringRuntime = "中".Length == 3;

    internal sealed class InlineParseContext(
        MarkdownParseOptions options,
        IReadOnlyDictionary<string, MarkdownLinkDefinition> linkDefinitions,
        IReadOnlyDictionary<string, MarkdownFootnoteDefinition> footnoteDefinitions,
        Dictionary<string, int> footnoteOrder)
    {
        public MarkdownParseOptions Options { get; } = options;
        public IReadOnlyDictionary<string, MarkdownLinkDefinition> LinkDefinitions { get; } = linkDefinitions;
        public IReadOnlyDictionary<string, MarkdownFootnoteDefinition> FootnoteDefinitions { get; } = footnoteDefinitions;
        public Dictionary<string, int> FootnoteOrder { get; } = footnoteOrder;

        public int GetOrAssignFootnoteIndex(string label)
        {
            if (FootnoteOrder.TryGetValue(label, out int existing))
            {
                return existing;
            }

            int next = FootnoteOrder.Count + 1;
            FootnoteOrder[label] = next;
            return next;
        }
    }

    /// <summary>
    /// 將單段行內文字解析為強型別 <see cref="MarkdownInline"/> 節點集合。
    /// </summary>
    /// <param name="text">輸入之行內文字。</param>
    /// <param name="options">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <returns>解析後之行內語法節點有序集合。</returns>
    public static IReadOnlyList<MarkdownInline> ParseInlines(string? text, MarkdownParseOptions? options = null)
    {
        options ??= MarkdownParseOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var emptyLinks = new Dictionary<string, MarkdownLinkDefinition>(StringComparer.OrdinalIgnoreCase);
        var emptyFootnotes = new Dictionary<string, MarkdownFootnoteDefinition>(StringComparer.OrdinalIgnoreCase);
        var footnoteOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var context = new InlineParseContext(options, emptyLinks, emptyFootnotes, footnoteOrder);
        return ParseInlines(text, context, depth: 0, insideLink: false);
    }

    internal static IReadOnlyList<MarkdownInline> ParseInlines(
        string? text,
        InlineParseContext context,
        int depth = 0,
        bool insideLink = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        if (depth >= context.Options.MaxNestingDepth)
        {
            return [new MarkdownTextInline(text)];
        }

        var slots = new List<InlineNodeSlot>();
        var delimiters = new List<DelimiterRun>();
        var textBuffer = new StringBuilder();
        Dictionary<int, int>? lastBacktickRunPos = null;
        Dictionary<int, int>? bracketCloseCache = null;
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];

            if (c == '\\')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(new MarkdownLineBreakInline(IsHard: true)));
                    i += 2;
                    SkipSpaces(text, ref i);
                    continue;
                }

                if (i + 1 < text.Length && AsciiPunctuation.Contains(text[i + 1]))
                {
                    textBuffer.Append(text[i + 1]);
                    i += 2;
                    continue;
                }

                textBuffer.Append('\\');
                i++;
                continue;
            }

            if (c == '\n')
            {
                bool isHard = TrimTrailingSpacesForLineBreak(textBuffer);
                FlushTextBuffer(slots, textBuffer);
                slots.Add(new InlineNodeSlot(new MarkdownLineBreakInline(isHard)));
                i++;
                SkipSpaces(text, ref i);
                continue;
            }

            if (c == '`')
            {
                if (TryParseCodeSpan(text, ref i, ref lastBacktickRunPos, out MarkdownCodeInline? codeInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(codeInline));
                    continue;
                }

                int runEnd = i;
                while (runEnd < text.Length && text[runEnd] == '`')
                {
                    textBuffer.Append('`');
                    runEnd++;
                }

                i = runEnd;
                continue;
            }

            if (c == '&')
            {
                if (TryDecodeHtmlEntity(text, i, out string decodedEntity, out int entityEnd))
                {
                    textBuffer.Append(decodedEntity);
                    i = entityEnd;
                    continue;
                }

                textBuffer.Append('&');
                i++;
                continue;
            }

            if (c == '<')
            {
                if (TryParseAngleAutolinkOrHtml(text, ref i, insideLink, out MarkdownInline? angleInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(angleInline));
                    continue;
                }

                textBuffer.Append('<');
                i++;
                continue;
            }

            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[')
            {
                if (TryParseImage(text, ref i, context, depth, insideLink, ref bracketCloseCache, out MarkdownImageInline? imageInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(imageInline));
                    continue;
                }

                textBuffer.Append("![");
                i += 2;
                continue;
            }

            if (c == '[')
            {
                if (context.Options.EnableFootnotes
                    && TryParseFootnoteReference(text, ref i, context, out MarkdownFootnoteReferenceInline? footnoteInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(footnoteInline));
                    continue;
                }

                if (!insideLink
                    && TryParseLink(text, ref i, context, depth, ref bracketCloseCache, out MarkdownLinkInline? linkInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(linkInline));
                    continue;
                }

                textBuffer.Append('[');
                i++;
                continue;
            }

            if (c == '$' && context.Options.EnableMath)
            {
                if (i + 1 < text.Length && text[i + 1] == '$')
                {
                    while (i < text.Length && text[i] == '$')
                    {
                        textBuffer.Append('$');
                        i++;
                    }

                    continue;
                }

                if (TryParseInlineMath(text, ref i, out MarkdownMathInline? mathInline))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(mathInline));
                    continue;
                }
            }

            if (IsDelimiterMarker(c, context.Options))
            {
                if (TryConsumeDelimiterRun(text, ref i, context.Options, slots, delimiters, textBuffer))
                {
                    continue;
                }
            }

            if (!insideLink && context.Options.EnableAutolinks
                && (c == 'h' || c == 'H' || c == 'w' || c == 'W' || char.IsAsciiLetterOrDigit(c)))
            {
                if (TryParseGfmBareAutolink(text, ref i, textBuffer, out MarkdownLinkInline? bareLink))
                {
                    FlushTextBuffer(slots, textBuffer);
                    slots.Add(new InlineNodeSlot(bareLink));
                    continue;
                }
            }

            textBuffer.Append(c);
            i++;
        }

        FlushTextBuffer(slots, textBuffer);
        ProcessEmphasisDelimiters(slots, delimiters, context.Options);
        return CoalesceSlots(slots);
    }

    private static bool TryParseInlineMath(
        string text,
        ref int index,
        [NotNullWhen(true)] out MarkdownMathInline? mathInline)
    {
        mathInline = null;
        if (index + 2 >= text.Length || text[index] != '$' || text[index + 1] == '$')
        {
            return false;
        }

        char firstInside = text[index + 1];
        if (firstInside is ' ' or '\t' or '\n' or '\r')
        {
            return false;
        }

        int cursor = index + 1;
        while (cursor < text.Length)
        {
            char cur = text[cursor];
            if (cur == '\\')
            {
                cursor += cursor + 1 < text.Length ? 2 : 1;
                continue;
            }

            if (cur is '\n' or '\r')
            {
                return false;
            }

            if (cur == '$')
            {
                // 行內單錢字號公式內部不得含未跳脫雙錢字號，立即中止以維持線性複雜度並避免吞噬跨區段文字。
                if (cursor + 1 < text.Length && text[cursor + 1] == '$')
                {
                    return false;
                }

                char prevInside = text[cursor - 1];
                if (prevInside is ' ' or '\t')
                {
                    return false;
                }

                if (cursor + 1 < text.Length && char.IsAsciiDigit(text[cursor + 1]))
                {
                    return false;
                }

                string latex = text.Substring(index + 1, cursor - index - 1).Trim();
                if (string.IsNullOrEmpty(latex))
                {
                    return false;
                }

                mathInline = new MarkdownMathInline(latex);
                index = cursor + 1;
                return true;
            }

            cursor++;
        }

        return false;
    }

    private static void FlushTextBuffer(List<InlineNodeSlot> slots, StringBuilder textBuffer)
    {
        if (textBuffer.Length > 0)
        {
            slots.Add(new InlineNodeSlot(new MarkdownTextInline(textBuffer.ToString())));
            textBuffer.Clear();
        }
    }

    private static void SkipSpaces(string text, ref int index)
    {
        while (index < text.Length && (text[index] == ' ' || text[index] == '\t'))
        {
            index++;
        }
    }

    private static bool TrimTrailingSpacesForLineBreak(StringBuilder sb)
    {
        int trailingSpaces = 0;
        while (sb.Length > 0 && sb[^1] == ' ')
        {
            sb.Length--;
            trailingSpaces++;
        }

        return trailingSpaces >= 2;
    }

    private static bool TryParseCodeSpan(
        string text,
        ref int index,
        ref Dictionary<int, int>? lastBacktickRunPos,
        [NotNullWhen(true)] out MarkdownCodeInline? codeInline)
    {
        codeInline = null;
        int openLen = 0;
        while (index + openLen < text.Length && text[index + openLen] == '`')
        {
            openLen++;
        }

        if (lastBacktickRunPos is not null
            && (!lastBacktickRunPos.TryGetValue(openLen, out int latestCloseStart) || latestCloseStart <= index))
        {
            return false;
        }

        int cursor = index + openLen;
        while (cursor < text.Length)
        {
            if (text[cursor] != '`')
            {
                cursor++;
                continue;
            }

            int closeStart = cursor;
            int closeLen = 0;
            while (cursor < text.Length && text[cursor] == '`')
            {
                closeLen++;
                cursor++;
            }

            if (closeLen == openLen)
            {
                string raw = text.Substring(index + openLen, closeStart - (index + openLen));
                string normalized = NormalizeCodeSpanContent(raw);
                codeInline = new MarkdownCodeInline(normalized);
                index = cursor;
                return true;
            }
        }

        // 首次遇未閉合反引號時建立長度→最後位置表，使後續不同長度反引號皆為 O(1) 判定。
        if (lastBacktickRunPos is null && text.Length - index > 128)
        {
            lastBacktickRunPos = BuildLastBacktickRunPositions(text, index + openLen);
        }

        return false;
    }

    private static Dictionary<int, int> BuildLastBacktickRunPositions(string text, int start)
    {
        var map = new Dictionary<int, int>();
        int pos = start;
        while (pos < text.Length)
        {
            if (text[pos] != '`')
            {
                pos++;
                continue;
            }

            int runStart = pos;
            while (pos < text.Length && text[pos] == '`')
            {
                pos++;
            }

            map[pos - runStart] = runStart;
        }

        return map;
    }

    private static string NormalizeCodeSpanContent(string raw)
    {
        string replaced = raw.Replace('\n', ' ');
        if (replaced.Length >= 2 && replaced[0] == ' ' && replaced[^1] == ' ')
        {
            bool allSpaces = true;
            for (int i = 0; i < replaced.Length; i++)
            {
                if (replaced[i] != ' ')
                {
                    allSpaces = false;
                    break;
                }
            }

            if (!allSpaces)
            {
                return replaced[1..^1];
            }
        }

        return replaced;
    }

    internal static List<MarkdownBlock> ResolveBlockInlines(
        IReadOnlyList<MarkdownBlock> blocks,
        InlineParseContext context)
    {
        var resolved = new List<MarkdownBlock>(blocks.Count);
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock heading:
                    resolved.Add(heading with { Inlines = ResolvePendingList(heading.Inlines, context) });
                    break;
                case MarkdownParagraphBlock paragraph:
                    resolved.Add(paragraph with { Inlines = ResolvePendingList(paragraph.Inlines, context) });
                    break;
                case MarkdownQuoteBlock quote:
                    resolved.Add(quote with { Blocks = ResolveBlockInlines(quote.Blocks, context) });
                    break;
                case MarkdownAlertBlock alert:
                    resolved.Add(alert with { Blocks = ResolveBlockInlines(alert.Blocks, context) });
                    break;
                case MarkdownListBlock list:
                    var resolvedItems = new List<MarkdownListItemBlock>(list.Items.Count);
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        MarkdownListItemBlock item = list.Items[j];
                        resolvedItems.Add(item with { Blocks = ResolveBlockInlines(item.Blocks, context) });
                    }

                    resolved.Add(list with { Items = resolvedItems });
                    break;
                case MarkdownTableBlock table:
                    resolved.Add(ResolveTableInlines(table, context));
                    break;
                case MarkdownDefinitionListBlock defList:
                    resolved.Add(ResolveDefinitionListInlines(defList, context));
                    break;
                default:
                    resolved.Add(blocks[i]);
                    break;
            }
        }

        return resolved;
    }

    private static MarkdownTableBlock ResolveTableInlines(MarkdownTableBlock table, InlineParseContext context)
    {
        var headers = new List<MarkdownTableCell>(table.Headers.Count);
        for (int i = 0; i < table.Headers.Count; i++)
        {
            headers.Add(new MarkdownTableCell(ResolvePendingList(table.Headers[i].Inlines, context)));
        }

        var rows = new List<IReadOnlyList<MarkdownTableCell>>(table.Rows.Count);
        for (int r = 0; r < table.Rows.Count; r++)
        {
            IReadOnlyList<MarkdownTableCell> row = table.Rows[r];
            var resolvedRow = new List<MarkdownTableCell>(row.Count);
            for (int c = 0; c < row.Count; c++)
            {
                resolvedRow.Add(new MarkdownTableCell(ResolvePendingList(row[c].Inlines, context)));
            }

            rows.Add(resolvedRow);
        }

        return table with { Headers = headers, Rows = rows };
    }

    private static MarkdownDefinitionListBlock ResolveDefinitionListInlines(
        MarkdownDefinitionListBlock defList,
        InlineParseContext context)
    {
        var items = new List<MarkdownDefinitionItem>(defList.Items.Count);
        for (int i = 0; i < defList.Items.Count; i++)
        {
            MarkdownDefinitionItem item = defList.Items[i];
            IReadOnlyList<MarkdownInline> term = ResolvePendingList(item.Term, context);
            var defs = new List<IReadOnlyList<MarkdownBlock>>(item.Definitions.Count);
            for (int d = 0; d < item.Definitions.Count; d++)
            {
                defs.Add(ResolveBlockInlines(item.Definitions[d], context));
            }

            items.Add(new MarkdownDefinitionItem(term, defs));
        }

        return defList with { Items = items };
    }

    private static IReadOnlyList<MarkdownInline> ResolvePendingList(
        IReadOnlyList<MarkdownInline> inlines,
        InlineParseContext context)
    {
        if (inlines.Count == 1 && inlines[0] is MarkdownBlockParser.PendingMarkdownInline pending)
        {
            return ParseInlines(pending.RawText, context);
        }

        return inlines;
    }
}
