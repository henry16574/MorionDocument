using System.Text;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

public static partial class MarkdownInlineParser
{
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
        public int NodeIndex { get; } = nodeIndex;
        public bool CanOpen { get; } = canOpen;
        public bool CanClose { get; } = canClose;
        public bool IsSinglePairOnly { get; } = isSinglePairOnly;
    }

    private sealed class InlineNodeSlot(MarkdownInline? inline, string? delimiterText = null)
    {
        public MarkdownInline? Inline { get; set; } = inline;
        public string? DelimiterText { get; set; } = delimiterText;
        public bool Removed { get; set; }
        public int Prev { get; set; } = -1;
        public int Next { get; set; } = -1;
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
        int beforeCp = ReadCodePointBefore(text, runStart);
        int afterCp = ReadCodePointAfter(text, runEnd);

        bool beforeWs = IsUnicodeWhiteSpace(beforeCp);
        bool afterWs = IsUnicodeWhiteSpace(afterCp);
        bool beforePunct = !beforeWs && IsUnicodeOrCjkPunctuation(beforeCp);
        bool afterPunct = !afterWs && IsUnicodeOrCjkPunctuation(afterCp);

        bool leftFlanking = !afterWs && (!afterPunct || beforeWs || beforePunct);
        bool rightFlanking = !beforeWs && (!beforePunct || afterWs || afterPunct);

        if (marker == '*')
        {
            bool beforeCjk = !beforeWs && IsCjkChar(beforeCp);
            bool afterCjk = !afterWs && IsCjkChar(afterCp);
            if (!leftFlanking && !afterWs && (beforeCjk || afterCjk))
            {
                leftFlanking = true;
            }

            if (!rightFlanking && !beforeWs && (beforeCjk || afterCjk))
            {
                rightFlanking = true;
            }
        }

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

    private static int ReadCodePointBefore(string text, int index)
    {
        if (index <= 0) return '\n';
        if (!s_isUtf8StringRuntime)
        {
            char c = text[index - 1];
            if (char.IsLowSurrogate(c) && index - 2 >= 0 && char.IsHighSurrogate(text[index - 2]))
            {
                return char.ConvertToUtf32(text[index - 2], c);
            }

            return c;
        }

        int start = index - 1;
        int steps = 0;
        while (start > 0 && steps < 3 && (text[start] & 0xC0) == 0x80)
        {
            start--;
            steps++;
        }

        return DecodeUtf8CodePoint(text, start, index);
    }

    private static int ReadCodePointAfter(string text, int index)
    {
        if (index >= text.Length) return '\n';
        if (!s_isUtf8StringRuntime)
        {
            char c = text[index];
            if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                return char.ConvertToUtf32(c, text[index + 1]);
            }

            return c;
        }

        return DecodeUtf8CodePoint(text, index, text.Length);
    }

    private static int DecodeUtf8CodePoint(string text, int index, int limit)
    {
        int b0 = text[index] & 0xFF;
        if (b0 < 0x80) return b0;
        if ((b0 & 0xE0) == 0xC0 && index + 1 < limit)
        {
            return ((b0 & 0x1F) << 6) | (text[index + 1] & 0x3F);
        }

        if ((b0 & 0xF0) == 0xE0 && index + 2 < limit)
        {
            return ((b0 & 0x0F) << 12) | ((text[index + 1] & 0x3F) << 6) | (text[index + 2] & 0x3F);
        }

        if ((b0 & 0xF8) == 0xF0 && index + 3 < limit)
        {
            return ((b0 & 0x07) << 18) | ((text[index + 1] & 0x3F) << 12) | ((text[index + 2] & 0x3F) << 6) | (text[index + 3] & 0x3F);
        }

        return b0;
    }

    private static bool IsUnicodeWhiteSpace(int cp)
    {
        if (cp is ' ' or '\t' or '\r' or '\n' or '\f' or '\v' or 0x00A0 or 0x3000)
        {
            return true;
        }

        return !s_isUtf8StringRuntime && cp is >= 0 and <= 0xFFFF && char.IsWhiteSpace((char)cp);
    }

    private static bool IsUnicodeOrCjkPunctuation(int cp)
    {
        if (cp < 0x80) return AsciiPunctuation.Contains((char)cp);
        if (cp is (>= 0x2000 and <= 0x206F) or (>= 0x3000 and <= 0x303F) or (>= 0xFE10 and <= 0xFE6F)
            or (>= 0xFF01 and <= 0xFF0F) or (>= 0xFF1A and <= 0xFF20) or (>= 0xFF3B and <= 0xFF40) or (>= 0xFF5B and <= 0xFF65))
        {
            return true;
        }

        return !s_isUtf8StringRuntime && cp is >= 0 and <= 0xFFFF && (char.IsPunctuation((char)cp) || char.IsSymbol((char)cp));
    }

    private static bool IsCjkChar(int cp) =>
        cp is (>= 0x2E80 and <= 0x2EFF) or (>= 0x3040 and <= 0x9FFF) or (>= 0xAC00 and <= 0xD7AF) or (>= 0xF900 and <= 0xFAFF);

    private static void ProcessEmphasisDelimiters(
        List<InlineNodeSlot> slots,
        List<DelimiterRun> delimiters,
        MarkdownParseOptions options)
    {
        if (delimiters.Count == 0 || slots.Count == 0)
        {
            return;
        }

        // 建立槽位雙向串列以確保強調折疊為嚴格線性時間，避免 List.Insert 造成 O(N^2) 位移。
        for (int s = 0; s < slots.Count; s++)
        {
            slots[s].Prev = s - 1;
            slots[s].Next = s + 1 < slots.Count ? s + 1 : -1;
        }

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
                int firstInner = slots[openSlotIdx].Next;
                if (firstInner < 0 || firstInner == closeSlotIdx)
                {
                    break;
                }

                var children = new List<MarkdownInline>();
                int cur = firstInner;
                while (cur >= 0 && cur != closeSlotIdx)
                {
                    InlineNodeSlot innerSlot = slots[cur];
                    int next = innerSlot.Next;
                    if (!innerSlot.Removed)
                    {
                        if (innerSlot.Inline is not null)
                        {
                            children.Add(innerSlot.Inline);
                        }
                        else if (!string.IsNullOrEmpty(innerSlot.DelimiterText))
                        {
                            children.Add(new MarkdownTextInline(innerSlot.DelimiterText));
                        }
                    }

                    if (cur != firstInner)
                    {
                        innerSlot.Removed = true;
                        innerSlot.Prev = -1;
                        innerSlot.Next = -1;
                    }

                    cur = next;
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
                InlineNodeSlot targetSlot = slots[firstInner];
                targetSlot.Inline = emphasisInline;
                targetSlot.DelimiterText = null;
                targetSlot.Removed = false;
                targetSlot.Prev = openSlotIdx;
                targetSlot.Next = closeSlotIdx;
                slots[openSlotIdx].Next = firstInner;
                slots[closeSlotIdx].Prev = firstInner;

                if (opener.Length == 0)
                {
                    UnlinkSlot(slots, openSlotIdx);
                }

                if (closer.Length == 0)
                {
                    UnlinkSlot(slots, closeSlotIdx);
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

    private static void UnlinkSlot(List<InlineNodeSlot> slots, int slotIdx)
    {
        InlineNodeSlot slot = slots[slotIdx];
        slot.Removed = true;
        int prev = slot.Prev;
        int next = slot.Next;
        if (prev >= 0)
        {
            slots[prev].Next = next;
        }

        if (next >= 0)
        {
            slots[next].Prev = prev;
        }

        slot.Prev = -1;
        slot.Next = -1;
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
}
