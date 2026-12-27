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

    private sealed class DelimiterRun(
        char marker,
        int length,
        int nodeIndex,
        bool canOpen,
        bool canClose,
        bool isSinglePairOnly)
    {
        public char Marker { get; } = marker;
        public int Length { get; set; } = length;
        public int OriginalLength { get; } = length;
        public int NodeIndex { get; set; } = nodeIndex;
        public bool CanOpen { get; } = canOpen;
        public bool CanClose { get; } = canClose;
        public bool IsSinglePairOnly { get; } = isSinglePairOnly;
    }

    private sealed class InlineNodeSlot(MarkdownInline? inline, string? delimiterText = null)
    {
        public MarkdownInline? Inline { get; set; } = inline;
        public string? DelimiterText { get; set; } = delimiterText;
        public bool Removed { get; set; }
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
        return ParseInlines(text, context, depth: 0);
    }

    internal static IReadOnlyList<MarkdownInline> ParseInlines(string? text, InlineParseContext context, int depth = 0)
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
                if (TryParseCodeSpan(text, ref i, out MarkdownCodeInline? codeInline))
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
                if (TryParseAngleAutolinkOrHtml(text, ref i, out MarkdownInline? angleInline))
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
                if (TryParseImage(text, ref i, context, depth, out MarkdownImageInline? imageInline))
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

                if (TryParseLink(text, ref i, context, depth, out MarkdownLinkInline? linkInline))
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

            if (context.Options.EnableAutolinks && (c == 'h' || c == 'H' || c == 'w' || c == 'W' || char.IsAsciiLetterOrDigit(c)))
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
                if (cursor + 1 < text.Length && text[cursor + 1] == '$')
                {
                    cursor += 2;
                    continue;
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

    private static bool TryParseCodeSpan(string text, ref int index, [NotNullWhen(true)] out MarkdownCodeInline? codeInline)
    {
        codeInline = null;
        int openLen = 0;
        while (index + openLen < text.Length && text[index + openLen] == '`')
        {
            openLen++;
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

        return false;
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

    private static bool IsDelimiterMarker(char c, MarkdownParseOptions options) =>
        c is '*' or '_'
        || (c == '~' && (options.EnableStrikethrough || options.EnableSubSuperscript))
        || (c == '=' && options.EnableHighlightMark)
        || (c == '^' && options.EnableSubSuperscript);

    private static bool TryConsumeDelimiterRun(
        string text,
        ref int index,
        MarkdownParseOptions options,
        List<InlineNodeSlot> slots,
        List<DelimiterRun> delimiters,
        StringBuilder textBuffer)
    {
        char marker = text[index];
        int runStart = index;
        int runEnd = index;
        while (runEnd < text.Length && text[runEnd] == marker)
        {
            runEnd++;
        }

        int runLength = runEnd - runStart;

        if (marker == '=' && (!options.EnableHighlightMark || runLength != 2))
        {
            return false;
        }

        if (marker == '^' && (!options.EnableSubSuperscript || runLength != 1))
        {
            return false;
        }

        if (marker == '~')
        {
            if (runLength == 2 && !options.EnableStrikethrough)
            {
                return false;
            }

            if (runLength == 1 && !options.EnableSubSuperscript)
            {
                return false;
            }

            if (runLength > 2)
            {
                return false;
            }
        }

        ComputeFlankingFlags(text, runStart, runEnd, marker, out bool canOpen, out bool canClose);
        if (!canOpen && !canClose)
        {
            return false;
        }

        FlushTextBuffer(slots, textBuffer);
        int slotIndex = slots.Count;
        string rawRun = text[runStart..runEnd];
        slots.Add(new InlineNodeSlot(null, rawRun));
        bool isSinglePairOnly = marker is '~' or '=' or '^';
        delimiters.Add(new DelimiterRun(marker, runLength, slotIndex, canOpen, canClose, isSinglePairOnly));
        index = runEnd;
        return true;
    }

    private static void ComputeFlankingFlags(
        string text,
        int runStart,
        int runEnd,
        char marker,
        out bool canOpen,
        out bool canClose)
    {
        char before = runStart > 0 ? text[runStart - 1] : '\n';
        char after = runEnd < text.Length ? text[runEnd] : '\n';

        bool beforeWs = char.IsWhiteSpace(before);
        bool afterWs = char.IsWhiteSpace(after);
        bool beforePunct = !beforeWs && IsUnicodeOrAsciiPunctuation(before);
        bool afterPunct = !afterWs && IsUnicodeOrAsciiPunctuation(after);

        bool leftFlanking = !afterWs && (!afterPunct || beforeWs || beforePunct);
        bool rightFlanking = !beforeWs && (!beforePunct || afterWs || afterPunct);

        if (marker == '_')
        {
            canOpen = leftFlanking && (!rightFlanking || beforePunct);
            canClose = rightFlanking && (!leftFlanking || afterPunct);
        }
        else if (marker is '~' or '^')
        {
            canOpen = !afterWs;
            canClose = !beforeWs;
        }
        else
        {
            canOpen = leftFlanking;
            canClose = rightFlanking;
        }
    }

    private static bool IsUnicodeOrAsciiPunctuation(char c) =>
        AsciiPunctuation.Contains(c) || char.IsPunctuation(c) || char.IsSymbol(c);

    private static void ProcessEmphasisDelimiters(
        List<InlineNodeSlot> slots,
        List<DelimiterRun> delimiters,
        MarkdownParseOptions options)
    {
        var openersBottom = new Dictionary<(char Marker, int Mod3, bool CanOpen), int>();

        for (int closerIdx = 0; closerIdx < delimiters.Count; closerIdx++)
        {
            DelimiterRun closer = delimiters[closerIdx];
            if (!closer.CanClose || closer.Length == 0)
            {
                continue;
            }

            while (closer.Length > 0)
            {
                int openerIdx = FindMatchingOpener(delimiters, closerIdx, closer, openersBottom);
                if (openerIdx < 0)
                {
                    break;
                }

                DelimiterRun opener = delimiters[openerIdx];
                int useCount = DetermineUseCount(opener, closer, options);
                if (useCount == 0)
                {
                    break;
                }

                MarkdownEmphasisKind? kind = ResolveEmphasisKind(closer.Marker, useCount, options);
                if (kind is null)
                {
                    break;
                }

                int openSlotIdx = opener.NodeIndex;
                int closeSlotIdx = closer.NodeIndex;

                var children = new List<MarkdownInline>();
                for (int s = openSlotIdx + 1; s < closeSlotIdx; s++)
                {
                    InlineNodeSlot innerSlot = slots[s];
                    if (innerSlot.Removed)
                    {
                        continue;
                    }

                    if (innerSlot.Inline is not null)
                    {
                        children.Add(innerSlot.Inline);
                    }
                    else if (!string.IsNullOrEmpty(innerSlot.DelimiterText))
                    {
                        children.Add(new MarkdownTextInline(innerSlot.DelimiterText));
                    }

                    innerSlot.Removed = true;
                }

                for (int d = openerIdx + 1; d < closerIdx; d++)
                {
                    delimiters[d].Length = 0;
                }

                opener.Length -= useCount;
                closer.Length -= useCount;

                slots[openSlotIdx].DelimiterText = opener.Length > 0
                    ? new string(opener.Marker, opener.Length)
                    : null;
                slots[closeSlotIdx].DelimiterText = closer.Length > 0
                    ? new string(closer.Marker, closer.Length)
                    : null;

                var emphasisInline = new MarkdownEmphasisInline(kind.Value, CoalesceInlines(children));
                var emphasisSlot = new InlineNodeSlot(emphasisInline);
                slots.Insert(openSlotIdx + 1, emphasisSlot);

                for (int d = 0; d < delimiters.Count; d++)
                {
                    if (delimiters[d].NodeIndex > openSlotIdx)
                    {
                        delimiters[d].NodeIndex++;
                    }
                }

                if (opener.Length == 0)
                {
                    slots[openSlotIdx].Removed = true;
                }

                if (closer.Length == 0)
                {
                    slots[closer.NodeIndex].Removed = true;
                }
            }

            if (closer.Length > 0)
            {
                openersBottom[(closer.Marker, closer.OriginalLength % 3, closer.CanOpen)] = closerIdx - 1;
            }
        }

        for (int s = 0; s < slots.Count; s++)
        {
            InlineNodeSlot slot = slots[s];
            if (!slot.Removed && slot.Inline is null && !string.IsNullOrEmpty(slot.DelimiterText))
            {
                slot.Inline = new MarkdownTextInline(slot.DelimiterText);
            }
        }
    }

    private static int FindMatchingOpener(
        List<DelimiterRun> delimiters,
        int closerIdx,
        DelimiterRun closer,
        Dictionary<(char Marker, int Mod3, bool CanOpen), int> openersBottom)
    {
        int bottom = openersBottom.TryGetValue((closer.Marker, closer.OriginalLength % 3, closer.CanOpen), out int b) ? b : -1;

        for (int i = closerIdx - 1; i > bottom; i--)
        {
            DelimiterRun opener = delimiters[i];
            if (!opener.CanOpen || opener.Length == 0 || opener.Marker != closer.Marker)
            {
                continue;
            }

            if (closer.IsSinglePairOnly && opener.OriginalLength != closer.OriginalLength)
            {
                continue;
            }

            if ((opener.CanClose || closer.CanOpen)
                && (opener.OriginalLength + closer.OriginalLength) % 3 == 0
                && (opener.OriginalLength % 3 != 0 || closer.OriginalLength % 3 != 0))
            {
                continue;
            }

            return i;
        }

        return -1;
    }

    private static int DetermineUseCount(DelimiterRun opener, DelimiterRun closer, MarkdownParseOptions options)
    {
        if (closer.Marker == '=')
        {
            return opener.Length == 2 && closer.Length == 2 && options.EnableHighlightMark ? 2 : 0;
        }

        if (closer.Marker == '^')
        {
            return opener.Length == 1 && closer.Length == 1 && options.EnableSubSuperscript ? 1 : 0;
        }

        if (closer.Marker == '~')
        {
            if (opener.Length == 2 && closer.Length == 2 && options.EnableStrikethrough) return 2;
            if (opener.Length == 1 && closer.Length == 1 && options.EnableSubSuperscript) return 1;
            return 0;
        }

        return opener.Length >= 2 && closer.Length >= 2 ? 2 : 1;
    }

    private static MarkdownEmphasisKind? ResolveEmphasisKind(char marker, int useCount, MarkdownParseOptions options) =>
        (marker, useCount) switch
        {
            ('*', 1) or ('_', 1) => MarkdownEmphasisKind.Emphasis,
            ('*', 2) or ('_', 2) => MarkdownEmphasisKind.Strong,
            ('~', 2) when options.EnableStrikethrough => MarkdownEmphasisKind.Strikethrough,
            ('~', 1) when options.EnableSubSuperscript => MarkdownEmphasisKind.Subscript,
            ('^', 1) when options.EnableSubSuperscript => MarkdownEmphasisKind.Superscript,
            ('=', 2) when options.EnableHighlightMark => MarkdownEmphasisKind.Highlight,
            _ => null
        };

    private static List<MarkdownInline> CoalesceSlots(List<InlineNodeSlot> slots)
    {
        var list = new List<MarkdownInline>(slots.Count);
        for (int i = 0; i < slots.Count; i++)
        {
            InlineNodeSlot slot = slots[i];
            if (!slot.Removed && slot.Inline is not null)
            {
                list.Add(slot.Inline);
            }
        }

        return CoalesceInlines(list);
    }

    private static List<MarkdownInline> CoalesceInlines(List<MarkdownInline> items)
    {
        if (items.Count <= 1)
        {
            return items;
        }

        var merged = new List<MarkdownInline>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            MarkdownInline current = items[i];
            if (current is MarkdownTextInline textNode && merged.Count > 0 && merged[^1] is MarkdownTextInline prevText)
            {
                merged[^1] = new MarkdownTextInline(prevText.Text + textNode.Text);
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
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
