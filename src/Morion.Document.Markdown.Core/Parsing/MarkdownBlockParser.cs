using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Parsing;

/// <summary>
/// 純 .NET 10 BCL、無外部相依與 NativeAOT 相容之 CommonMark + GFM + 擴充語法區塊解析器。
/// </summary>
public static partial class MarkdownBlockParser
{
    internal sealed record PendingMarkdownInline(string RawText) : MarkdownInline;

    internal sealed class BlockParseContext(
        MarkdownParseOptions options,
        Dictionary<string, MarkdownLinkDefinition> linkDefinitions,
        Dictionary<string, (int LineNumber, List<string> Lines)>? footnoteRawBlocks,
        bool collectDefinitions)
    {
        public MarkdownParseOptions Options { get; } = options;
        public Dictionary<string, MarkdownLinkDefinition> LinkDefinitions { get; } = linkDefinitions;
        public Dictionary<string, (int LineNumber, List<string> Lines)>? FootnoteRawBlocks { get; } = footnoteRawBlocks;
        public bool CollectDefinitions { get; } = collectDefinitions;

        public BlockParseContext Descend(bool collectDefs = false) =>
            new(Options, LinkDefinitions, FootnoteRawBlocks, collectDefs);
    }

    /// <summary>
    /// 將 Markdown 原始文字解析為結構化 <see cref="MarkdownDocument"/> 抽象語法樹。
    /// </summary>
    /// <param name="markdown">輸入之 Markdown 原始字串；傳入 <see langword="null"/> 或空字串時回傳空文件。</param>
    /// <param name="options">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <returns>完整解析後之 <see cref="MarkdownDocument"/>。</returns>
    /// <exception cref="ArgumentException">當 <paramref name="options"/> 未通過 <see cref="MarkdownParseOptions.IsValidSemanticContract(out string?)"/> 驗證時擲出。</exception>
    public static MarkdownDocument Parse(string? markdown, MarkdownParseOptions? options = null)
    {
        options ??= MarkdownParseOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        if (string.IsNullOrEmpty(markdown))
        {
            return MarkdownDocument.Empty;
        }

        string boundedInput = TruncateSafely(markdown, options.MaxInputLength);
        List<string> lines = SplitNormalizedLines(boundedInput);

        int startLineIndex = 0;
        string? yamlFrontMatter = null;
        if (options.EnableYamlFrontMatter && TryExtractYamlFrontMatter(lines, out string? frontMatter, out int nextIndex))
        {
            yamlFrontMatter = frontMatter;
            startLineIndex = nextIndex;
        }

        var linkDefinitions = new Dictionary<string, MarkdownLinkDefinition>(StringComparer.OrdinalIgnoreCase);
        var footnoteRawBlocks = new Dictionary<string, (int LineNumber, List<string> Lines)>(StringComparer.OrdinalIgnoreCase);
        var rootContext = new BlockParseContext(options, linkDefinitions, footnoteRawBlocks, collectDefinitions: true);

        List<MarkdownBlock> rawBlocks = ParseBlockSlice(lines, startLineIndex, lines.Count, lineNumberOffset: 0, depth: 0, rootContext);

        var footnoteDefinitions = new Dictionary<string, MarkdownFootnoteDefinition>(StringComparer.OrdinalIgnoreCase);
        BlockParseContext footnoteContext = rootContext.Descend(collectDefs: false);
        foreach (KeyValuePair<string, (int LineNumber, List<string> Lines)> pair in footnoteRawBlocks)
        {
            List<MarkdownBlock> innerRaw = ParseBlockSlice(
                pair.Value.Lines, 0, pair.Value.Lines.Count, pair.Value.LineNumber - 1, depth: 1, footnoteContext);
            footnoteDefinitions[pair.Key] = new MarkdownFootnoteDefinition(pair.Key, innerRaw, pair.Value.LineNumber);
        }

        var footnoteOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var inlineContext = new MarkdownInlineParser.InlineParseContext(options, linkDefinitions, footnoteDefinitions, footnoteOrder);

        IReadOnlyList<MarkdownBlock> resolvedBlocks = MarkdownInlineParser.ResolveBlockInlines(rawBlocks, inlineContext);
        var resolvedFootnotes = new Dictionary<string, MarkdownFootnoteDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, MarkdownFootnoteDefinition> pair in footnoteDefinitions)
        {
            IReadOnlyList<MarkdownBlock> resolvedInner = MarkdownInlineParser.ResolveBlockInlines(pair.Value.Blocks, inlineContext);
            resolvedFootnotes[pair.Key] = pair.Value with { Blocks = resolvedInner };
        }

        return new MarkdownDocument(resolvedBlocks, yamlFrontMatter, linkDefinitions, resolvedFootnotes);
    }

    private static string TruncateSafely(string markdown, int maxLength)
    {
        if (markdown.Length <= maxLength)
        {
            return markdown;
        }

        int safeLength = maxLength;
        if (safeLength > 0 && char.IsHighSurrogate(markdown[safeLength - 1]))
        {
            safeLength--;
        }

        return markdown[..safeLength];
    }

    private static List<string> SplitNormalizedLines(string input)
    {
        var lines = new List<string>();
        var sb = new StringBuilder(Math.Min(input.Length, 256));

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\0')
            {
                sb.Append('\uFFFD');
                continue;
            }

            if (c is '\r' or '\n')
            {
                lines.Add(sb.ToString());
                sb.Clear();
                if (c == '\r' && i + 1 < input.Length && input[i + 1] == '\n')
                {
                    i++;
                }

                continue;
            }

            sb.Append(c);
        }

        lines.Add(sb.ToString());
        return lines;
    }

    private static bool TryExtractYamlFrontMatter(List<string> lines, [NotNullWhen(true)] out string? yamlFrontMatter, out int nextLineIndex)
    {
        yamlFrontMatter = null;
        nextLineIndex = 0;

        if (lines.Count < 2 || !IsYamlDelimiter(lines[0], allowDots: false))
        {
            return false;
        }

        for (int i = 1; i < lines.Count; i++)
        {
            if (IsYamlDelimiter(lines[i], allowDots: true))
            {
                yamlFrontMatter = string.Join('\n', lines.GetRange(1, i - 1));
                nextLineIndex = i + 1;
                return true;
            }
        }

        return false;
    }

    private static bool IsYamlDelimiter(string line, bool allowDots)
    {
        ReadOnlySpan<char> trimmed = line.AsSpan().TrimEnd();
        return trimmed.Equals("---", StringComparison.Ordinal) || (allowDots && trimmed.Equals("...", StringComparison.Ordinal));
    }

    internal static List<MarkdownBlock> ParseBlockSlice(
        IReadOnlyList<string> lines,
        int start,
        int end,
        int lineNumberOffset,
        int depth,
        BlockParseContext context)
    {
        var blocks = new List<MarkdownBlock>();
        int i = start;

        while (i < end)
        {
            string line = lines[i];
            if (IsBlankLine(line))
            {
                i++;
                continue;
            }

            int lineNum = i + 1 + lineNumberOffset;

            if (context.CollectDefinitions && context.Options.EnableFootnotes && context.FootnoteRawBlocks is not null
                && TryParseFootnoteDefinition(lines, ref i, end, lineNumberOffset, context.FootnoteRawBlocks))
            {
                continue;
            }

            if (context.CollectDefinitions && context.Options.EnableReferenceLinks
                && TryParseLinkReferenceDefinition(lines, ref i, end, lineNumberOffset, context.Options.EnableFootnotes, context.LinkDefinitions))
            {
                continue;
            }

            if (TryParseAtxHeading(line, lineNum, out MarkdownHeadingBlock? atxHeading))
            {
                blocks.Add(atxHeading);
                i++;
                continue;
            }

            if (context.Options.EnableMath && TryParseDisplayMathBlock(lines, ref i, end, lineNum, out MarkdownMathBlock? mathBlock))
            {
                blocks.Add(mathBlock);
                continue;
            }

            if (TryParseFencedCodeBlock(lines, ref i, end, lineNum, context.Options, out MarkdownBlock? fencedBlock))
            {
                blocks.Add(fencedBlock);
                continue;
            }

            if (TryParseThematicBreak(line, lineNum, out MarkdownThematicBreakBlock? thematicBreak))
            {
                blocks.Add(thematicBreak);
                i++;
                continue;
            }

            if (TryParseHtmlBlock(lines, ref i, end, lineNum, out MarkdownHtmlBlock? htmlBlock))
            {
                blocks.Add(htmlBlock);
                continue;
            }

            if (TryParseBlockquoteOrAlert(lines, ref i, end, lineNumberOffset, depth, context, out MarkdownBlock? quoteBlock))
            {
                blocks.Add(quoteBlock);
                continue;
            }

            if (TryParseListBlock(lines, ref i, end, lineNumberOffset, depth, context, out MarkdownListBlock? listBlock))
            {
                blocks.Add(listBlock);
                continue;
            }

            if (TryParseIndentedCodeBlock(lines, ref i, end, lineNum, out MarkdownIndentedCodeBlock? indentedBlock))
            {
                blocks.Add(indentedBlock);
                continue;
            }

            if (context.Options.EnableGfmTables && TryParseGfmTable(lines, ref i, end, lineNum, out MarkdownTableBlock? tableBlock))
            {
                blocks.Add(tableBlock);
                continue;
            }

            if (context.Options.EnableDefinitionLists && TryParseDefinitionList(lines, ref i, end, lineNumberOffset, depth, context, out MarkdownDefinitionListBlock? defList))
            {
                blocks.Add(defList);
                continue;
            }

            blocks.Add(ParseParagraphOrSetextHeading(lines, ref i, end, lineNumberOffset, context));
        }

        return blocks;
    }

    private static bool TryParseAtxHeading(string line, int lineNum, [NotNullWhen(true)] out MarkdownHeadingBlock? heading)
    {
        heading = null;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != '#') return false;

        int hashes = 0;
        while (indent + hashes < line.Length && line[indent + hashes] == '#' && hashes <= 6) hashes++;
        if (hashes is < 1 or > 6) return false;

        int afterHashes = indent + hashes;
        if (afterHashes < line.Length && line[afterHashes] is not (' ' or '\t')) return false;

        ReadOnlySpan<char> content = line.AsSpan(afterHashes).Trim();
        if (content.Length > 0 && content[^1] == '#')
        {
            int endIdx = content.Length - 1;
            while (endIdx >= 0 && content[endIdx] == '#') endIdx--;
            if (endIdx < 0) content = ReadOnlySpan<char>.Empty;
            else if (content[endIdx] is ' ' or '\t') content = content[..endIdx].TrimEnd();
        }

        heading = new MarkdownHeadingBlock(hashes, [new PendingMarkdownInline(content.ToString())]) { LineNumber = lineNum };
        return true;
    }

    private static bool TryParseThematicBreak(string line, int lineNum, [NotNullWhen(true)] out MarkdownThematicBreakBlock? thematicBreak)
    {
        thematicBreak = null;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length) return false;

        char marker = line[indent];
        if (marker is not ('-' or '*' or '_')) return false;

        int count = 0;
        for (int i = indent; i < line.Length; i++)
        {
            if (line[i] == marker) count++;
            else if (line[i] is not (' ' or '\t')) return false;
        }

        if (count < 3) return false;
        thematicBreak = new MarkdownThematicBreakBlock { LineNumber = lineNum };
        return true;
    }

    private static bool TryParseFencedCodeBlock(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNum,
        MarkdownParseOptions options,
        [NotNullWhen(true)] out MarkdownBlock? block)
    {
        block = null;
        string openLine = lines[index];
        int indent = CountLeadingSpaces(openLine, 4);
        if (indent >= 4 || indent >= openLine.Length) return false;

        char fenceChar = openLine[indent];
        if (fenceChar is not ('`' or '~')) return false;

        int fenceLen = 0;
        while (indent + fenceLen < openLine.Length && openLine[indent + fenceLen] == fenceChar) fenceLen++;
        if (fenceLen < 3) return false;

        string rawInfo = openLine[(indent + fenceLen)..].Trim();
        if (fenceChar == '`' && rawInfo.Contains('`')) return false;

        int cursor = index + 1;
        var codeBuilder = new StringBuilder();
        while (cursor < end)
        {
            string bodyLine = lines[cursor];
            if (IsClosingFence(bodyLine, fenceChar, fenceLen))
            {
                cursor++;
                break;
            }

            if (codeBuilder.Length > 0) codeBuilder.Append('\n');
            codeBuilder.Append(StripUpToSpaces(bodyLine, indent));
            cursor++;
        }

        index = cursor;
        string code = codeBuilder.ToString();
        string? infoString = string.IsNullOrEmpty(rawInfo) ? null : rawInfo;
        ParseInfoString(rawInfo, out string? language, out int startLineNumber);

        if (options.EnableMermaidDiagrams && language is not null
            && (language.Equals("mermaid", StringComparison.OrdinalIgnoreCase)
                || language.Equals("nomnoml", StringComparison.OrdinalIgnoreCase)))
        {
            MermaidDiagramDocument parsedDiagram = MermaidParser.Parse(code);
            block = new MarkdownDiagramBlock(language, code, parsedDiagram) { LineNumber = lineNum };
            return true;
        }

        if (options.EnableMath && language is not null
            && (language.Equals("math", StringComparison.OrdinalIgnoreCase)
                || language.Equals("latex", StringComparison.OrdinalIgnoreCase)))
        {
            block = new MarkdownMathBlock(code) { LineNumber = lineNum };
            return true;
        }

        block = new MarkdownFencedCodeBlock(language, code, infoString, startLineNumber, fenceChar, fenceLen)
        {
            LineNumber = lineNum
        };
        return true;
    }

    private static bool TryParseDisplayMathBlock(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNum,
        [NotNullWhen(true)] out MarkdownMathBlock? mathBlock)
    {
        mathBlock = null;
        string openLine = lines[index];
        int indent = CountLeadingSpaces(openLine, 4);
        if (indent >= 4 || indent + 1 >= openLine.Length || openLine[indent] != '$' || openLine[indent + 1] != '$')
        {
            return false;
        }

        ReadOnlySpan<char> afterOpen = openLine.AsSpan(indent + 2).Trim();
        if (!afterOpen.IsEmpty)
        {
            int closingOnSameLine = afterOpen.LastIndexOf("$$".AsSpan(), StringComparison.Ordinal);
            if (closingOnSameLine >= 0 && afterOpen[(closingOnSameLine + 2)..].Trim().IsEmpty)
            {
                string singleLineLatex = afterOpen[..closingOnSameLine].Trim().ToString();
                if (!string.IsNullOrEmpty(singleLineLatex))
                {
                    mathBlock = new MarkdownMathBlock(singleLineLatex) { LineNumber = lineNum };
                    index++;
                    return true;
                }
            }

            if (!afterOpen.Contains("$$".AsSpan(), StringComparison.Ordinal))
            {
                // Keep multi-line block opening only when $$ starts a block cleanly.
                return false;
            }
        }

        int cursor = index + 1;
        var sb = new StringBuilder();
        while (cursor < end)
        {
            string bodyLine = lines[cursor];
            int bodyIndent = CountLeadingSpaces(bodyLine, 4);
            if (bodyIndent < 4 && bodyIndent + 1 < bodyLine.Length && bodyLine[bodyIndent] == '$' && bodyLine[bodyIndent + 1] == '$')
            {
                ReadOnlySpan<char> trail = bodyLine.AsSpan(bodyIndent + 2).Trim();
                if (trail.IsEmpty)
                {
                    cursor++;
                    break;
                }
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(StripUpToSpaces(bodyLine, indent));
            cursor++;
        }

        index = cursor;
        mathBlock = new MarkdownMathBlock(sb.ToString().Trim()) { LineNumber = lineNum };
        return true;
    }

    private static bool IsClosingFence(string line, char fenceChar, int minFenceLength)
    {
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != fenceChar) return false;
        int run = 0;
        while (indent + run < line.Length && line[indent + run] == fenceChar) run++;
        return run >= minFenceLength && line.AsSpan(indent + run).Trim().IsEmpty;
    }

    private static void ParseInfoString(string infoString, out string? language, out int startLineNumber)
    {
        language = null;
        startLineNumber = 1;
        if (string.IsNullOrWhiteSpace(infoString)) return;

        string[] tokens = infoString.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return;

        if (!tokens[0].StartsWith("startline=", StringComparison.OrdinalIgnoreCase))
        {
            language = tokens[0].ToLowerInvariant();
        }

        for (int i = 0; i < tokens.Length; i++)
        {
            if (tokens[i].StartsWith("startline=", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> valueSpan = tokens[i].AsSpan("startline=".Length).Trim('"').Trim('\'');
                if (int.TryParse(valueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 1)
                {
                    startLineNumber = parsed;
                }
            }
        }
    }

    private static bool TryParseIndentedCodeBlock(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNum,
        [NotNullWhen(true)] out MarkdownIndentedCodeBlock? block)
    {
        block = null;
        if (!HasIndentedCodePrefix(lines[index])) return false;

        var collected = new List<string>();
        int lastNonBlankIndex = -1;
        int cursor = index;

        while (cursor < end)
        {
            string line = lines[cursor];
            if (HasIndentedCodePrefix(line))
            {
                collected.Add(StripCodeIndent(line));
                lastNonBlankIndex = collected.Count - 1;
                cursor++;
                continue;
            }

            if (IsBlankLine(line))
            {
                int lookahead = cursor + 1;
                while (lookahead < end && IsBlankLine(lines[lookahead])) lookahead++;
                if (lookahead < end && HasIndentedCodePrefix(lines[lookahead]))
                {
                    while (cursor < lookahead)
                    {
                        collected.Add(string.Empty);
                        cursor++;
                    }

                    continue;
                }
            }

            break;
        }

        if (lastNonBlankIndex < 0) return false;
        index = cursor;
        block = new MarkdownIndentedCodeBlock(string.Join('\n', collected.GetRange(0, lastNonBlankIndex + 1)))
        {
            LineNumber = lineNum
        };
        return true;
    }

    private static bool TryParseBlockquoteOrAlert(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        int depth,
        BlockParseContext context,
        [NotNullWhen(true)] out MarkdownBlock? block)
    {
        block = null;
        if (!TryStripQuoteMarker(lines[index], out string firstInner)) return false;

        int startLineNum = index + 1 + lineNumberOffset;
        var innerLines = new List<string> { firstInner };
        int cursor = index + 1;

        while (cursor < end)
        {
            string line = lines[cursor];
            if (TryStripQuoteMarker(line, out string stripped))
            {
                innerLines.Add(stripped);
                cursor++;
                continue;
            }

            if (!IsBlankLine(line) && innerLines.Count > 0 && !IsBlankLine(innerLines[^1])
                && !CanInterruptParagraph(line, context.Options))
            {
                innerLines.Add(line);
                cursor++;
                continue;
            }

            break;
        }

        index = cursor;
        if (depth >= context.Options.MaxNestingDepth)
        {
            block = new MarkdownParagraphBlock([new PendingMarkdownInline(string.Join('\n', innerLines))])
            {
                LineNumber = startLineNum
            };
            return true;
        }

        BlockParseContext innerContext = context.Descend(collectDefs: false);
        if (context.Options.EnableGitHubAlerts && innerLines.Count > 0 && TryParseAlertKind(innerLines[0], out MarkdownAlertKind alertKind))
        {
            List<MarkdownBlock> alertInner = ParseBlockSlice(innerLines, 1, innerLines.Count, startLineNum - 1, depth + 1, innerContext);
            block = new MarkdownAlertBlock(alertKind, alertInner) { LineNumber = startLineNum };
            return true;
        }

        List<MarkdownBlock> quoteInner = ParseBlockSlice(innerLines, 0, innerLines.Count, startLineNum - 1, depth + 1, innerContext);
        block = new MarkdownQuoteBlock(quoteInner) { LineNumber = startLineNum };
        return true;
    }

    private static bool TryParseAlertKind(string firstLine, out MarkdownAlertKind kind)
    {
        ReadOnlySpan<char> trimmed = firstLine.AsSpan().Trim();
        if (trimmed.Equals("[!NOTE]", StringComparison.OrdinalIgnoreCase)) { kind = MarkdownAlertKind.Note; return true; }
        if (trimmed.Equals("[!TIP]", StringComparison.OrdinalIgnoreCase)) { kind = MarkdownAlertKind.Tip; return true; }
        if (trimmed.Equals("[!IMPORTANT]", StringComparison.OrdinalIgnoreCase)) { kind = MarkdownAlertKind.Important; return true; }
        if (trimmed.Equals("[!WARNING]", StringComparison.OrdinalIgnoreCase)) { kind = MarkdownAlertKind.Warning; return true; }
        if (trimmed.Equals("[!CAUTION]", StringComparison.OrdinalIgnoreCase)) { kind = MarkdownAlertKind.Caution; return true; }
        kind = default;
        return false;
    }

    private static bool TryStripQuoteMarker(string line, out string inner)
    {
        inner = string.Empty;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length || line[indent] != '>') return false;

        int pos = indent + 1;
        if (pos < line.Length && line[pos] == ' ') pos++;
        else if (pos < line.Length && line[pos] == '\t')
        {
            inner = "  " + line[(pos + 1)..];
            return true;
        }

        inner = line[pos..];
        return true;
    }

    private static MarkdownBlock ParseParagraphOrSetextHeading(
        IReadOnlyList<string> lines,
        ref int index,
        int end,
        int lineNumberOffset,
        BlockParseContext context)
    {
        int startLineNum = index + 1 + lineNumberOffset;
        var paragraphLines = new List<string> { lines[index].TrimStart() };
        int cursor = index + 1;

        while (cursor < end)
        {
            string line = lines[cursor];
            if (IsBlankLine(line)) break;

            if (TryParseSetextUnderline(line, out int setextLevel))
            {
                index = cursor + 1;
                return new MarkdownHeadingBlock(setextLevel, [new PendingMarkdownInline(string.Join('\n', paragraphLines).Trim())])
                {
                    LineNumber = startLineNum
                };
            }

            if (CanInterruptParagraph(line, context.Options)) break;
            if (context.Options.EnableDefinitionLists && IsDefinitionLine(line)) break;
            if (context.FootnoteRawBlocks is not null && context.Options.EnableFootnotes && LooksLikeFootnoteDefinition(line)) break;
            if (context.Options.EnableReferenceLinks && LooksLikeLinkReferenceStart(line)) break;

            paragraphLines.Add(line.TrimStart());
            cursor++;
        }

        index = cursor;
        return new MarkdownParagraphBlock([new PendingMarkdownInline(string.Join('\n', paragraphLines))])
        {
            LineNumber = startLineNum
        };
    }

    private static bool TryParseSetextUnderline(string line, out int level)
    {
        level = 0;
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length) return false;

        char marker = line[indent];
        if (marker is not ('=' or '-')) return false;

        int pos = indent;
        while (pos < line.Length && line[pos] == marker) pos++;
        if (!line.AsSpan(pos).Trim().IsEmpty) return false;

        level = marker == '=' ? 1 : 2;
        return true;
    }

    private static bool CanInterruptParagraph(string line, MarkdownParseOptions options)
    {
        if (TryParseAtxHeading(line, 0, out _) || TryParseThematicBreak(line, 0, out _)
            || IsFencedCodeStart(line) || TryStripQuoteMarker(line, out _) || IsHtmlBlockInterruptStart(line)
            || (options.EnableMath && IsDisplayMathDelimiterLine(line)))
        {
            return true;
        }

        if (TryMatchListMarker(line, out ListMarkerInfo marker) && (!marker.IsOrdered || marker.StartNumber == 1))
        {
            return !string.IsNullOrWhiteSpace(marker.RestOfLine);
        }

        return false;
    }

    private static bool IsDisplayMathDelimiterLine(string line)
    {
        int indent = CountLeadingSpaces(line, 4);
        return indent < 4 && indent + 1 < line.Length && line[indent] == '$' && line[indent + 1] == '$'
            && line.AsSpan(indent + 2).Trim().IsEmpty;
    }

    private static bool IsFencedCodeStart(string line)
    {
        int indent = CountLeadingSpaces(line, 4);
        if (indent >= 4 || indent >= line.Length) return false;
        char c = line[indent];
        if (c is not ('`' or '~')) return false;
        int run = 0;
        while (indent + run < line.Length && line[indent + run] == c) run++;
        return run >= 3 && (c != '`' || !line.AsSpan(indent + run).Contains('`'));
    }

    internal static int CountLeadingSpaces(string line, int maxStop)
    {
        int count = 0;
        for (int i = 0; i < line.Length && count < maxStop; i++)
        {
            if (line[i] == ' ') count++;
            else if (line[i] == '\t') count += 4 - (count % 4);
            else break;
        }

        return count;
    }

    internal static bool IsBlankLine(string line) => line.AsSpan().Trim().IsEmpty;

    private static bool HasIndentedCodePrefix(string line)
    {
        int cols = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == ' ') { if (++cols >= 4) return true; }
            else if (line[i] == '\t') return true;
            else return false;
        }

        return false;
    }

    private static string StripCodeIndent(string line)
    {
        int cols = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == ' ')
            {
                if (++cols == 4) return line[(i + 1)..];
            }
            else if (line[i] == '\t')
            {
                cols += 4 - (cols % 4);
                if (cols >= 4)
                {
                    int extra = cols - 4;
                    return extra > 0 ? new string(' ', extra) + line[(i + 1)..] : line[(i + 1)..];
                }
            }
            else
            {
                return line[i..];
            }
        }

        return string.Empty;
    }

    private static string StripUpToSpaces(string line, int maxSpaces)
    {
        int idx = 0;
        while (idx < line.Length && idx < maxSpaces && line[idx] == ' ') idx++;
        return line[idx..];
    }
}
