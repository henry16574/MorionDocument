using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

public static partial class MarkdownBlockParser
{
    private static readonly FrozenSet<string> s_htmlBlockType6Tags = FrozenSet.ToFrozenSet(
    [
        "address", "article", "aside", "base", "basefont", "blockquote", "body",
        "caption", "center", "col", "colgroup", "dd", "details", "dialog", "dir",
        "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form",
        "frame", "frameset", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header",
        "hr", "html", "iframe", "legend", "li", "link", "main", "menu", "menuitem",
        "nav", "noframes", "ol", "optgroup", "option", "p", "param", "search",
        "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead",
        "title", "tr", "track", "ul"
    ], StringComparer.OrdinalIgnoreCase);

    internal readonly record struct ListMarkerInfo(bool IsOrdered, int StartNumber, char Delimiter, int ContentIndent, string RestOfLine);

    private static bool TryParseListBlock(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        int depth,
        BlockParseContext context,
        [NotNullWhen(true)] out MarkdownListBlock? listBlock)
    {
        listBlock = null;
        if (!TryMatchListMarker(lines[index], out ListMarkerInfo firstMarker)) return false;

        int listStartLine = index + 1 + lineNumberOffset;
        var items = new List<MarkdownListItemBlock>();
        bool isLoose = false;
        int cursor = index;

        while (cursor < end)
        {
            if (IsBlankLine(lines[cursor]))
            {
                int nextNonBlank = cursor + 1;
                while (nextNonBlank < end && IsBlankLine(lines[nextNonBlank])) nextNonBlank++;
                if (nextNonBlank < end && TryMatchListMarker(lines[nextNonBlank], out ListMarkerInfo nextMarker)
                    && IsSameListType(firstMarker, nextMarker) && !TryParseThematicBreak(lines[nextNonBlank], 0, out _))
                {
                    isLoose = true;
                    cursor = nextNonBlank;
                    continue;
                }

                break;
            }

            if (!TryMatchListMarker(lines[cursor], out ListMarkerInfo marker)
                || !IsSameListType(firstMarker, marker)
                || TryParseThematicBreak(lines[cursor], 0, out _))
            {
                break;
            }

            int itemStartLine = cursor + 1 + lineNumberOffset;
            var itemLines = new List<string> { marker.RestOfLine };
            cursor++;

            while (cursor < end)
            {
                string line = lines[cursor];
                if (IsBlankLine(line))
                {
                    int lookahead = cursor + 1;
                    while (lookahead < end && IsBlankLine(lines[lookahead])) lookahead++;
                    if (lookahead < end && CountLeadingSpaces(lines[lookahead], marker.ContentIndent) >= marker.ContentIndent)
                    {
                        isLoose = true;
                        while (cursor < lookahead) { itemLines.Add(string.Empty); cursor++; }
                        continue;
                    }

                    break;
                }

                if (CountLeadingSpaces(line, marker.ContentIndent) >= marker.ContentIndent)
                {
                    itemLines.Add(StripIndentColumns(line, marker.ContentIndent));
                    cursor++;
                    continue;
                }

                if (TryMatchListMarker(line, out _) || CanInterruptParagraph(line, context.Options)) break;
                if (itemLines.Count > 0 && !IsBlankLine(itemLines[^1])) { itemLines.Add(line.TrimStart()); cursor++; continue; }
                break;
            }

            items.Add(BuildListItem(itemLines, itemStartLine, depth, context));
        }

        if (items.Count == 0) return false;
        index = cursor;
        listBlock = new MarkdownListBlock(firstMarker.IsOrdered, items, firstMarker.StartNumber, isLoose) { LineNumber = listStartLine };
        return true;
    }

    private static MarkdownListItemBlock BuildListItem(List<string> itemLines, int itemStartLine, int depth, BlockParseContext context)
    {
        bool isTask = false;
        bool? isChecked = null;
        if (context.Options.EnableTaskLists && itemLines.Count > 0 && TryStripTaskCheckbox(itemLines[0], out bool checkedState, out string rest))
        {
            isTask = true;
            isChecked = checkedState;
            itemLines[0] = rest;
        }

        List<MarkdownBlock> innerBlocks = depth >= context.Options.MaxNestingDepth
            ? (string.IsNullOrWhiteSpace(string.Join('\n', itemLines))
                ? []
                : [new MarkdownParagraphBlock([new PendingMarkdownInline(string.Join('\n', itemLines).Trim())]) { LineNumber = itemStartLine }])
            : ParseBlockSlice(itemLines, 0, itemLines.Count, itemStartLine - 1, depth + 1, context.Descend(collectDefs: false));

        return new MarkdownListItemBlock(innerBlocks, isTask, isChecked) { LineNumber = itemStartLine };
    }

    private static bool TryStripTaskCheckbox(string firstLine, out bool isChecked, out string remaining)
    {
        isChecked = false;
        remaining = firstLine;
        ReadOnlySpan<char> trimmed = firstLine.AsSpan().TrimStart();
        if (trimmed.Length < 3 || trimmed[0] != '[' || trimmed[2] != ']' || trimmed[1] is not (' ' or 'x' or 'X')) return false;
        if (trimmed.Length > 3 && trimmed[3] is not (' ' or '\t')) return false;

        isChecked = trimmed[1] is 'x' or 'X';
        remaining = trimmed.Length <= 3 ? string.Empty : trimmed[4..].ToString();
        return true;
    }

    private static bool IsSameListType(ListMarkerInfo first, ListMarkerInfo current) =>
        first.IsOrdered == current.IsOrdered && first.Delimiter == current.Delimiter;

    private static bool TryMatchListMarker(string line, out ListMarkerInfo info)
    {
        info = default;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length) return false;

        char firstChar = line[indent];
        if (firstChar is '-' or '*' or '+')
        {
            int afterMarker = indent + 1;
            if (afterMarker < line.Length && line[afterMarker] is not (' ' or '\t')) return false;
            int spaceCount = CountSpacesAfterMarker(line, afterMarker, out string rest);
            info = new ListMarkerInfo(false, 1, firstChar, indent + 1 + (spaceCount is >= 1 and <= 4 ? spaceCount : 1), rest);
            return true;
        }

        if (char.IsAsciiDigit(firstChar))
        {
            int digitsEnd = indent;
            while (digitsEnd < line.Length && char.IsAsciiDigit(line[digitsEnd]) && digitsEnd - indent < 9) digitsEnd++;
            if (digitsEnd >= line.Length || line[digitsEnd] is not ('.' or ')')) return false;

            int afterMarker = digitsEnd + 1;
            if (afterMarker < line.Length && line[afterMarker] is not (' ' or '\t')) return false;
            if (!int.TryParse(line.AsSpan(indent, digitsEnd - indent), NumberStyles.Integer, CultureInfo.InvariantCulture, out int startNum)) return false;

            int spaceCount = CountSpacesAfterMarker(line, afterMarker, out string rest);
            int contentIndent = indent + (digitsEnd - indent + 1) + (spaceCount is >= 1 and <= 4 ? spaceCount : 1);
            info = new ListMarkerInfo(true, startNum, line[digitsEnd], contentIndent, rest);
            return true;
        }

        return false;
    }

    private static int CountSpacesAfterMarker(string line, int pos, out string rest)
    {
        if (pos >= line.Length) { rest = string.Empty; return 1; }
        int spaces = 0;
        int idx = pos;
        while (idx < line.Length && (line[idx] == ' ' || line[idx] == '\t'))
        {
            spaces += line[idx] == '\t' ? 4 : 1;
            idx++;
            if (spaces >= 5) break;
        }

        if (idx >= line.Length) { rest = string.Empty; return 1; }
        if (spaces > 4) { rest = line[(pos + 1)..]; return 1; }
        rest = line[idx..];
        return spaces;
    }

    private static string StripIndentColumns(string line, int columns)
    {
        int removed = 0;
        int idx = 0;
        while (idx < line.Length && removed < columns)
        {
            if (line[idx] == ' ') { removed++; idx++; }
            else if (line[idx] == '\t')
            {
                removed += 4 - (removed % 4);
                idx++;
                if (removed > columns) return new string(' ', removed - columns) + line[idx..];
            }
            else break;
        }

        return line[idx..];
    }

    private static bool IsGfmTableStartAt(IReadOnlyList<string> lines, int index, int end)
    {
        if (index + 1 >= end || CountLeadingSpaces(lines[index], 4) >= 4 || !lines[index].Contains('|') || !lines[index + 1].Contains('|')) return false;
        List<string> headerCells = SplitTableRow(lines[index]);
        List<string> delimiterCells = SplitTableRow(lines[index + 1]);
        if (headerCells.Count == 0 || headerCells.Count != delimiterCells.Count) return false;
        for (int c = 0; c < delimiterCells.Count; c++)
        {
            if (!TryParseTableAlignment(delimiterCells[c], out _)) return false;
        }

        return true;
    }

    private static bool TryParseGfmTable(IReadOnlyList<string> lines, ref int index, int end, int lineNum, [NotNullWhen(true)] out MarkdownTableBlock? table)
    {
        table = null;
        if (index + 1 >= end || !lines[index].Contains('|') || !lines[index + 1].Contains('|')) return false;

        List<string> headerCells = SplitTableRow(lines[index]);
        List<string> delimiterCells = SplitTableRow(lines[index + 1]);
        if (headerCells.Count == 0 || headerCells.Count != delimiterCells.Count) return false;

        var alignments = new List<MarkdownTableColumnAlignment>(delimiterCells.Count);
        for (int c = 0; c < delimiterCells.Count; c++)
        {
            if (!TryParseTableAlignment(delimiterCells[c], out MarkdownTableColumnAlignment alignment)) return false;
            alignments.Add(alignment);
        }

        var headers = new List<MarkdownTableCell>(headerCells.Count);
        for (int c = 0; c < headerCells.Count; c++)
        {
            headers.Add(new MarkdownTableCell([new PendingMarkdownInline(UnescapeTableCellPipes(headerCells[c]))]));
        }

        var rows = new List<IReadOnlyList<MarkdownTableCell>>();
        int cursor = index + 2;
        while (cursor < end)
        {
            string rowLine = lines[cursor];
            if (IsBlankLine(rowLine) || TryParseAtxHeading(rowLine, 0, out _) || IsFencedCodeStart(rowLine)
                || TryStripQuoteMarker(rowLine, out _) || TryParseThematicBreak(rowLine, 0, out _)
                || IsHtmlBlockInterruptStart(rowLine) || !rowLine.Contains('|'))
            {
                break;
            }

            List<string> rawCells = SplitTableRow(rowLine);
            var rowCells = new List<MarkdownTableCell>(headers.Count);
            for (int c = 0; c < headers.Count; c++)
            {
                rowCells.Add(c < rawCells.Count
                    ? new MarkdownTableCell([new PendingMarkdownInline(UnescapeTableCellPipes(rawCells[c]))])
                    : new MarkdownTableCell([]));
            }

            rows.Add(rowCells);
            cursor++;
        }

        index = cursor;
        table = new MarkdownTableBlock(headers, alignments, rows) { LineNumber = lineNum };
        return true;
    }

    private static List<string> SplitTableRow(string line)
    {
        string trimmed = line.Trim();
        var cells = new List<string>();
        int start = trimmed.Length > 0 && trimmed[0] == '|' ? 1 : 0;
        int end = trimmed.Length;
        if (end - start > 0 && trimmed[end - 1] == '|' && !IsEscapedAt(trimmed, end - 1)) end--;

        int cellStart = start;

        for (int i = start; i < end; i++)
        {
            char c = trimmed[i];
            if (c == '\\' && i + 1 < end)
            {
                i++;
                continue;
            }

            if (c == '`')
            {
                int openTicks = 0;
                while (i + openTicks < end && trimmed[i + openTicks] == '`') openTicks++;

                int search = i + openTicks;
                int closeEnd = -1;
                while (search < end)
                {
                    if (trimmed[search] == '`')
                    {
                        int closeTicks = 0;
                        while (search + closeTicks < end && trimmed[search + closeTicks] == '`') closeTicks++;
                        if (closeTicks == openTicks)
                        {
                            closeEnd = search + closeTicks;
                            break;
                        }

                        search += closeTicks;
                        continue;
                    }

                    search++;
                }

                i = closeEnd >= 0 ? closeEnd - 1 : i + openTicks - 1;
                continue;
            }

            if (c == '|')
            {
                cells.Add(trimmed[cellStart..i].Trim());
                cellStart = i + 1;
            }
        }

        if (cellStart <= end) cells.Add(trimmed[cellStart..end].Trim());
        return cells;
    }

    private static string UnescapeTableCellPipes(string cell)
    {
        if (!cell.Contains("\\|", StringComparison.Ordinal)) return cell;
        var sb = new StringBuilder(cell.Length);
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '\\' && i + 1 < cell.Length && cell[i + 1] == '|') { sb.Append('|'); i++; }
            else sb.Append(cell[i]);
        }

        return sb.ToString();
    }

    private static bool IsEscapedAt(string text, int index)
    {
        int backslashes = 0;
        for (int i = index - 1; i >= 0 && text[i] == '\\'; i--) backslashes++;
        return (backslashes & 1) == 1;
    }

    private static bool TryParseTableAlignment(string cell, out MarkdownTableColumnAlignment alignment)
    {
        alignment = MarkdownTableColumnAlignment.None;
        ReadOnlySpan<char> span = cell.AsSpan().Trim();
        if (span.IsEmpty) return false;

        bool leftColon = span[0] == ':';
        bool rightColon = span.Length > 1 && span[^1] == ':';
        int dashStart = leftColon ? 1 : 0;
        int dashEnd = rightColon ? span.Length - 1 : span.Length;
        if (dashEnd <= dashStart) return false;

        for (int i = dashStart; i < dashEnd; i++)
        {
            if (span[i] != '-') return false;
        }

        alignment = (leftColon, rightColon) switch
        {
            (true, true) => MarkdownTableColumnAlignment.Center,
            (true, false) => MarkdownTableColumnAlignment.Left,
            (false, true) => MarkdownTableColumnAlignment.Right,
            _ => MarkdownTableColumnAlignment.None
        };
        return true;
    }

    private static bool TryParseDefinitionList(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        int depth,
        BlockParseContext context,
        [NotNullWhen(true)] out MarkdownDefinitionListBlock? defList)
    {
        defList = null;
        if (index + 1 >= end || IsDefinitionLine(lines[index]) || FindNextDefinitionLine(lines, index + 1, end) < 0) return false;

        int listStartLine = index + 1 + lineNumberOffset;
        var items = new List<MarkdownDefinitionItem>();
        int cursor = index;

        while (cursor < end)
        {
            if (IsBlankLine(lines[cursor])) { cursor++; continue; }
            if (IsDefinitionLine(lines[cursor]) || CanInterruptParagraph(lines[cursor], context.Options)) break;
            int nextDef = FindNextDefinitionLine(lines, cursor + 1, end);
            if (nextDef < 0) break;

            string termLine = lines[cursor].Trim();
            cursor = nextDef;
            var definitions = new List<IReadOnlyList<MarkdownBlock>>();

            while (cursor < end)
            {
                if (IsBlankLine(lines[cursor]))
                {
                    int afterBlank = cursor + 1;
                    while (afterBlank < end && IsBlankLine(lines[afterBlank])) afterBlank++;
                    if (afterBlank < end && IsDefinitionLine(lines[afterBlank])) { cursor = afterBlank; continue; }
                    break;
                }

                if (!TryStripDefinitionMarker(lines[cursor], out string firstBody)) break;
                int defLineNum = cursor + 1 + lineNumberOffset;
                var defLines = new List<string> { firstBody };
                cursor++;

                while (cursor < end && !IsBlankLine(lines[cursor]) && !IsDefinitionLine(lines[cursor]))
                {
                    if (CountLeadingSpaces(lines[cursor], 4) >= 2) { defLines.Add(StripUpToSpaces(lines[cursor], 4)); cursor++; }
                    else if (!CanInterruptParagraph(lines[cursor], context.Options)) { defLines.Add(lines[cursor].TrimStart()); cursor++; }
                    else break;
                }

                List<MarkdownBlock> parsedDef = depth >= context.Options.MaxNestingDepth
                    ? [new MarkdownParagraphBlock([new PendingMarkdownInline(string.Join('\n', defLines))]) { LineNumber = defLineNum }]
                    : ParseBlockSlice(defLines, 0, defLines.Count, defLineNum - 1, depth + 1, context.Descend(collectDefs: false));
                definitions.Add(parsedDef);
            }

            if (definitions.Count > 0) items.Add(new MarkdownDefinitionItem([new PendingMarkdownInline(termLine)], definitions));
        }

        if (items.Count == 0) return false;
        index = cursor;
        defList = new MarkdownDefinitionListBlock(items) { LineNumber = listStartLine };
        return true;
    }

    private static int FindNextDefinitionLine(IReadOnlyList<string> lines, int nextIndex, int end)
    {
        if (nextIndex < end && IsDefinitionLine(lines[nextIndex])) return nextIndex;
        if (nextIndex + 1 < end && IsBlankLine(lines[nextIndex]) && IsDefinitionLine(lines[nextIndex + 1])) return nextIndex + 1;
        return -1;
    }

    private static bool IsDefinitionLine(string line) => TryStripDefinitionMarker(line, out _);

    private static bool TryStripDefinitionMarker(string line, out string body)
    {
        body = string.Empty;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent + 1 >= line.Length || line[indent] != ':' || line[indent + 1] is not (' ' or '\t')) return false;
        body = line[(indent + 2)..].TrimStart();
        return true;
    }

    private static bool LooksLikeFootnoteDefinition(string line)
    {
        int indent = CountLeadingSpaces(line, 4);
        return indent < 4 && indent + 4 < line.Length && line[indent] == '[' && line[indent + 1] == '^'
            && line.IndexOf("]:", indent + 2, StringComparison.Ordinal) > indent + 2;
    }

    private static bool TryParseFootnoteDefinition(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        Dictionary<string, (int LineNumber, List<string> Lines)> footnoteRawBlocks)
    {
        string line = lines[index];
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent + 4 >= line.Length || line[indent] != '[' || line[indent + 1] != '^') return false;

        int closeBracket = line.IndexOf("]:", indent + 2, StringComparison.Ordinal);
        if (closeBracket <= indent + 2) return false;

        ReadOnlySpan<char> labelSpan = line.AsSpan(indent + 2, closeBracket - (indent + 2));
        if (labelSpan.IsWhiteSpace() || labelSpan.Contains(' ') || labelSpan.Contains('\t') || labelSpan.Contains('[')) return false;

        string label = labelSpan.ToString();
        int lineNum = index + 1 + lineNumberOffset;
        var bodyLines = new List<string>();
        string firstRest = line[(closeBracket + 2)..].TrimStart();
        if (!string.IsNullOrEmpty(firstRest)) bodyLines.Add(firstRest);

        int cursor = index + 1;
        while (cursor < end)
        {
            string nextLine = lines[cursor];
            if (IsBlankLine(nextLine))
            {
                int lookahead = cursor + 1;
                while (lookahead < end && IsBlankLine(lines[lookahead])) lookahead++;
                if (lookahead < end && CountLeadingSpaces(lines[lookahead], 4) >= 2)
                {
                    while (cursor < lookahead) { bodyLines.Add(string.Empty); cursor++; }
                    continue;
                }

                break;
            }

            if (CountLeadingSpaces(nextLine, 4) >= 2) { bodyLines.Add(StripUpToSpaces(nextLine, 4)); cursor++; continue; }

            if (!LooksLikeFootnoteDefinition(nextLine) && !LooksLikeLinkReferenceStart(nextLine)
                && bodyLines.Count > 0 && !IsBlankLine(bodyLines[^1])
                && !TryParseAtxHeading(nextLine, 0, out _) && !IsFencedCodeStart(nextLine)
                && !TryParseThematicBreak(nextLine, 0, out _) && !TryStripQuoteMarker(nextLine, out _))
            {
                bodyLines.Add(nextLine.TrimStart());
                cursor++;
                continue;
            }

            break;
        }

        footnoteRawBlocks.TryAdd(label, (lineNum, bodyLines));
        index = cursor;
        return true;
    }

    private static bool LooksLikeLinkReferenceStart(string line)
    {
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != '[') return false;
        if (indent + 1 < line.Length && line[indent + 1] == '^') return false;
        return line.IndexOf("]:", indent + 1, StringComparison.Ordinal) > indent + 1;
    }

    private static bool TryParseLinkReferenceDefinition(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        bool footnotesEnabled,
        Dictionary<string, MarkdownLinkDefinition> linkDefinitions)
    {
        string line = lines[index];
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != '[') return false;
        if (footnotesEnabled && indent + 1 < line.Length && line[indent + 1] == '^') return false;

        int closeColon = FindLinkRefClosingBracketColon(line, indent);
        if (closeColon < 0) return false;

        string normalizedLabel = NormalizeReferenceLabel(line[(indent + 1)..closeColon]);
        if (string.IsNullOrEmpty(normalizedLabel)) return false;

        int cursor = index;
        string rest = line[(closeColon + 2)..].TrimStart();
        if (string.IsNullOrEmpty(rest) && cursor + 1 < end && !IsBlankLine(lines[cursor + 1]))
        {
            cursor++;
            rest = lines[cursor].TrimStart();
        }

        if (!TryExtractRefDestination(rest, out string url, out string afterUrl)) return false;

        string? title = null;
        string afterTrimmed = afterUrl.TrimStart();
        if (!string.IsNullOrEmpty(afterTrimmed))
        {
            if (!TryExtractRefTitle(afterTrimmed, out title, out string trailing) || !string.IsNullOrWhiteSpace(trailing)) return false;
        }
        else if (cursor + 1 < end && !IsBlankLine(lines[cursor + 1]))
        {
            string nextTrimmed = lines[cursor + 1].TrimStart();
            if (TryExtractRefTitle(nextTrimmed, out string? nextTitle, out string trailing) && string.IsNullOrWhiteSpace(trailing))
            {
                title = nextTitle;
                cursor++;
            }
        }

        linkDefinitions.TryAdd(normalizedLabel, new MarkdownLinkDefinition(normalizedLabel, url, title, index + 1 + lineNumberOffset));
        index = cursor + 1;
        return true;
    }

    private static int FindLinkRefClosingBracketColon(string line, int openBracketIndex)
    {
        for (int i = openBracketIndex + 1; i < line.Length - 1; i++)
        {
            if (line[i] == '\\') { i++; continue; }
            if (line[i] == '[') return -1;
            if (line[i] == ']' && line[i + 1] == ':') return i;
        }

        return -1;
    }

    internal static string NormalizeReferenceLabel(string label)
    {
        var sb = new StringBuilder(label.Length);
        bool pendingSpace = false;
        foreach (char c in label.Trim())
        {
            if (char.IsWhiteSpace(c)) pendingSpace = true;
            else
            {
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                pendingSpace = false;
                sb.Append(c);
            }
        }

        return sb.ToString().ToLowerInvariant();
    }

    private static bool TryExtractRefDestination(string input, out string url, out string remaining)
    {
        url = string.Empty;
        remaining = string.Empty;
        if (string.IsNullOrEmpty(input)) return false;

        if (input[0] == '<')
        {
            for (int i = 1; i < input.Length; i++)
            {
                if (input[i] == '\\' && i + 1 < input.Length) { i++; continue; }
                if (input[i] == '<') return false;
                if (input[i] == '>')
                {
                    url = MarkdownInlineParser.UnescapeAndDecodeEntities(input[1..i]);
                    remaining = input[(i + 1)..];
                    return true;
                }
            }

            return false;
        }

        int end = 0;
        while (end < input.Length && !char.IsWhiteSpace(input[end])) end++;
        if (end == 0) return false;
        url = MarkdownInlineParser.UnescapeAndDecodeEntities(input[..end]);
        remaining = input[end..];
        return true;
    }

    private static bool TryExtractRefTitle(string input, out string? title, out string remaining)
    {
        title = null;
        remaining = string.Empty;
        if (string.IsNullOrEmpty(input)) return false;

        char close = input[0] switch { '"' => '"', '\'' => '\'', '(' => ')', _ => '\0' };
        if (close == '\0') return false;

        for (int i = 1; i < input.Length; i++)
        {
            if (input[i] == '\\' && i + 1 < input.Length) { i++; continue; }
            if (input[i] == close)
            {
                title = MarkdownInlineParser.UnescapeAndDecodeEntities(input[1..i]);
                remaining = input[(i + 1)..];
                return true;
            }
        }

        return false;
    }

    private static bool TryParseHtmlBlock(IReadOnlyList<string> lines, ref int index, int end, int lineNum, [NotNullWhen(true)] out MarkdownHtmlBlock? block)
    {
        block = null;
        string first = lines[index];
        int indent = CountLeadingSpaces(first, 4);
        if (indent >= 4 || indent >= first.Length || first[indent] != '<') return false;

        ReadOnlySpan<char> span = first.AsSpan(indent);
        string? closingToken = DetectType1To5ClosingToken(span);
        if (closingToken is not null)
        {
            var sb = new StringBuilder(first);
            int cursor = index + 1;
            if (!first.Contains(closingToken, StringComparison.OrdinalIgnoreCase))
            {
                while (cursor < end)
                {
                    sb.Append('\n').Append(lines[cursor]);
                    if (lines[cursor].Contains(closingToken, StringComparison.OrdinalIgnoreCase)) { cursor++; break; }
                    cursor++;
                }
            }

            index = cursor;
            block = new MarkdownHtmlBlock(sb.ToString()) { LineNumber = lineNum };
            return true;
        }

        if (IsHtmlBlockType6Or7(span))
        {
            var sb = new StringBuilder(first);
            int cursor = index + 1;
            while (cursor < end && !IsBlankLine(lines[cursor])) { sb.Append('\n').Append(lines[cursor]); cursor++; }
            index = cursor;
            block = new MarkdownHtmlBlock(sb.ToString()) { LineNumber = lineNum };
            return true;
        }

        return false;
    }

    private static bool IsHtmlBlockInterruptStart(string line)
    {
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != '<') return false;
        ReadOnlySpan<char> span = line.AsSpan(indent);
        return DetectType1To5ClosingToken(span) is not null || IsHtmlBlockType6Start(span);
    }

    private static string? DetectType1To5ClosingToken(ReadOnlySpan<char> span)
    {
        if (span.StartsWith("<!--", StringComparison.Ordinal)) return "-->";
        if (span.StartsWith("<?", StringComparison.Ordinal)) return "?>";
        if (span.StartsWith("<![CDATA[", StringComparison.OrdinalIgnoreCase)) return "]]>";
        if (span.Length >= 3 && span[0] == '<' && span[1] == '!' && char.IsAsciiLetter(span[2])) return ">";
        if (StartsWithTagToken(span, "script")) return "</script>";
        if (StartsWithTagToken(span, "pre")) return "</pre>";
        if (StartsWithTagToken(span, "style")) return "</style>";
        if (StartsWithTagToken(span, "textarea")) return "</textarea>";
        return null;
    }

    private static bool StartsWithTagToken(ReadOnlySpan<char> span, string tag)
    {
        if (span.Length <= tag.Length || span[0] != '<' || !span[1..].StartsWith(tag, StringComparison.OrdinalIgnoreCase)) return false;
        int after = 1 + tag.Length;
        return after == span.Length || span[after] is ' ' or '\t' or '>';
    }

    private static bool IsHtmlBlockType6Start(ReadOnlySpan<char> span)
    {
        if (span.Length < 2 || span[0] != '<') return false;
        int nameStart = span[1] == '/' ? 2 : 1;
        int nameEnd = nameStart;
        while (nameEnd < span.Length && char.IsAsciiLetterOrDigit(span[nameEnd])) nameEnd++;
        if (nameEnd == nameStart) return false;
        if (!s_htmlBlockType6Tags.Contains(span[nameStart..nameEnd].ToString())) return false;
        if (nameEnd == span.Length) return true;
        char next = span[nameEnd];
        return next is ' ' or '\t' or '>' || (next == '/' && nameEnd + 1 < span.Length && span[nameEnd + 1] == '>');
    }

    private static bool IsHtmlBlockType6Or7(ReadOnlySpan<char> span)
    {
        if (IsHtmlBlockType6Start(span)) return true;
        int closeGt = span.IndexOf('>');
        if (closeGt <= 1 || !span[(closeGt + 1)..].Trim().IsEmpty) return false;
        if (span.Contains("://", StringComparison.OrdinalIgnoreCase) || (span.Contains('@') && !span.Contains(' '))) return false;
        return span[1] == '/' ? char.IsAsciiLetter(span[2]) : char.IsAsciiLetter(span[1]);
    }
}
