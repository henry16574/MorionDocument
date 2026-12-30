using System.Text;

namespace Morion.Document.Markdown.Core.Mermaid.Parsing;

/// <summary>
/// 純託管、零外部相依且永不拋出例外之 Mermaid 圖表語法解析器（支援 13 種圖表家族與 <see cref="MermaidDiagramKind.Unknown"/> 安全回退）。
/// </summary>
public static class MermaidParser
{
    /// <summary>
    /// 解析 Mermaid 原始碼字串為結構化 <see cref="MermaidDiagramDocument"/>；遇無法辨識或異常語法時安全回退至 <see cref="MermaidDiagramKind.Unknown"/>。
    /// </summary>
    /// <param name="source">Mermaid 圖表原始碼文字。</param>
    /// <returns>結構化 Mermaid 圖表文件（保證通過 <see cref="MermaidDiagramDocument.IsValidSemanticContract"/>）。</returns>
    public static MermaidDiagramDocument Parse(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return CreateUnknownDocument(source ?? string.Empty, ["MERMAID_EMPTY_SOURCE"]);
        }

        string[] lines = SplitLines(source);
        return ParseInternal(source, lines);
    }

    /// <summary>
    /// 解析已依行切分之 Mermaid 原始碼集合為結構化 <see cref="MermaidDiagramDocument"/>。
    /// </summary>
    /// <param name="lines">Mermaid 原始碼文字行清單。</param>
    /// <returns>結構化 Mermaid 圖表文件（保證通過 <see cref="MermaidDiagramDocument.IsValidSemanticContract"/>）。</returns>
    public static MermaidDiagramDocument Parse(IReadOnlyList<string> lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return CreateUnknownDocument(string.Empty, ["MERMAID_EMPTY_SOURCE"]);
        }

        string rawSource = string.Join('\n', lines);
        if (string.IsNullOrWhiteSpace(rawSource))
        {
            return CreateUnknownDocument(rawSource, ["MERMAID_EMPTY_SOURCE"]);
        }

        return ParseInternal(rawSource, lines);
    }

    private static MermaidDiagramDocument ParseInternal(string rawSource, IReadOnlyList<string> rawLines)
    {
        try
        {
            List<string> cleanedLines = PreprocessLines(rawLines, out string? frontMatterTitle);
            if (cleanedLines.Count == 0)
            {
                return CreateUnknownDocument(rawSource, ["MERMAID_NO_STATEMENTS"]);
            }

            string headerLine = cleanedLines[0].Trim();
            MermaidDiagramKind kind = DetectDiagramKind(headerLine, out MermaidDirection initialDirection, out string? inlineTitle, out bool showData);
            string? initialTitle = inlineTitle ?? frontMatterTitle;

            MermaidDiagramDocument parsed = kind switch
            {
                MermaidDiagramKind.Flowchart => MermaidFlowchartAndStateParser.ParseFlowchart(rawSource, cleanedLines, initialDirection, initialTitle),
                MermaidDiagramKind.State => MermaidFlowchartAndStateParser.ParseState(rawSource, cleanedLines, initialDirection, initialTitle),
                MermaidDiagramKind.Sequence => MermaidSequenceAndClassErParser.ParseSequence(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.Class => MermaidSequenceAndClassErParser.ParseClass(rawSource, cleanedLines, initialDirection, initialTitle),
                MermaidDiagramKind.EntityRelationship => MermaidSequenceAndClassErParser.ParseEntityRelationship(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.Pie => MermaidChartsAndTimelinesParser.ParsePie(rawSource, cleanedLines, initialTitle, showData),
                MermaidDiagramKind.Gantt => MermaidChartsAndTimelinesParser.ParseGantt(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.Mindmap => MermaidChartsAndTimelinesParser.ParseMindmap(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.Timeline => MermaidChartsAndTimelinesParser.ParseTimeline(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.GitGraph => MermaidChartsAndTimelinesParser.ParseGitGraph(rawSource, cleanedLines, initialDirection, initialTitle),
                MermaidDiagramKind.Journey => MermaidChartsAndTimelinesParser.ParseJourney(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.QuadrantChart => MermaidChartsAndTimelinesParser.ParseQuadrant(rawSource, cleanedLines, initialTitle),
                MermaidDiagramKind.XyChart => MermaidChartsAndTimelinesParser.ParseXyChart(rawSource, cleanedLines, initialTitle),
                _ => CreateUnknownDocument(rawSource, [$"MERMAID_UNSUPPORTED_HEADER: {headerLine}"])
            };

            return parsed.IsValidSemanticContract(out string? violation)
                ? parsed
                : CreateUnknownDocument(rawSource, [violation ?? "MERMAID_CONTRACT_FALLBACK"]);
        }
        catch (Exception ex)
        {
            return CreateUnknownDocument(rawSource, [$"MERMAID_PARSE_EXCEPTION: {ex.GetType().Name}"]);
        }
    }

    internal static MermaidDiagramDocument CreateUnknownDocument(string rawSource, IReadOnlyList<string> diagnostics) =>
        new()
        {
            Kind = MermaidDiagramKind.Unknown,
            Direction = MermaidDirection.TopToBottom,
            RawSource = rawSource,
            Diagnostics = diagnostics
        };

    private static string[] SplitLines(string source)
    {
        return source.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Replace('\r', '\n')
                     .Split('\n');
    }

    private static List<string> PreprocessLines(IReadOnlyList<string> rawLines, out string? frontMatterTitle)
    {
        frontMatterTitle = null;
        var result = new List<string>(rawLines.Count);
        int index = 0;

        while (index < rawLines.Count && string.IsNullOrWhiteSpace(rawLines[index]))
        {
            index++;
        }

        // 支援 Mermaid v10+ YAML Front Matter 標題區塊（--- ... ---）
        if (index < rawLines.Count && rawLines[index].Trim() == "---")
        {
            int endFrontMatter = -1;
            for (int j = index + 1; j < rawLines.Count; j++)
            {
                string trimmed = rawLines[j].Trim();
                if (trimmed == "---")
                {
                    endFrontMatter = j;
                    break;
                }

                if (trimmed.StartsWith("title:", StringComparison.OrdinalIgnoreCase))
                {
                    frontMatterTitle = StripQuotes(trimmed[6..].Trim());
                }
            }

            if (endFrontMatter > index)
            {
                index = endFrontMatter + 1;
            }
        }

        bool inInitDirective = false;
        for (int i = index; i < rawLines.Count; i++)
        {
            string line = rawLines[i] ?? string.Empty;
            string trimmed = line.Trim();

            if (inInitDirective)
            {
                int closeIdx = trimmed.IndexOf("}%%", StringComparison.Ordinal);
                if (closeIdx >= 0)
                {
                    inInitDirective = false;
                    string remainder = trimmed[(closeIdx + 3)..].Trim();
                    if (remainder.Length > 0 && !remainder.StartsWith("%%", StringComparison.Ordinal))
                    {
                        result.Add(remainder);
                    }
                }
                continue;
            }

            if (trimmed.StartsWith("%%{", StringComparison.Ordinal))
            {
                int closeIdx = trimmed.IndexOf("}%%", 3, StringComparison.Ordinal);
                if (closeIdx < 0)
                {
                    inInitDirective = true;
                    continue;
                }

                string remainder = trimmed[(closeIdx + 3)..].Trim();
                if (remainder.Length == 0 || remainder.StartsWith("%%", StringComparison.Ordinal))
                {
                    continue;
                }

                line = remainder;
                trimmed = remainder;
            }

            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            // 保留前導縮排（mindmap 需依賴縮排深度），僅移除行尾 %% 註解
            string withoutComment = StripTrailingComment(line);
            if (!string.IsNullOrWhiteSpace(withoutComment))
            {
                result.Add(withoutComment.TrimEnd());
            }
        }

        return result;
    }

    private static string StripTrailingComment(string line)
    {
        bool inDoubleQuote = false;
        bool inSingleQuote = false;
        for (int i = 0; i < line.Length - 1; i++)
        {
            char c = line[i];
            if (c == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
            }
            else if (c == '\'' && !inDoubleQuote)
            {
                if (inSingleQuote)
                {
                    inSingleQuote = false;
                }
                else if ((i == 0 || line[i - 1] is ' ' or '\t' or ':' or '=' or ',' or '[') &&
                         line.IndexOf('\'', i + 1) >= 0)
                {
                    inSingleQuote = true;
                }
            }
            else if (!inDoubleQuote && !inSingleQuote && c == '%' && line[i + 1] == '%')
            {
                return line[..i];
            }
        }

        return line;
    }

    private static MermaidDiagramKind DetectDiagramKind(
        string headerLine,
        out MermaidDirection direction,
        out string? inlineTitle,
        out bool showData)
    {
        direction = MermaidDirection.TopToBottom;
        inlineTitle = null;
        showData = false;

        string normalized = headerLine.Trim();
        string[] tokens = SplitWhitespaceTokens(normalized);
        if (tokens.Length == 0)
        {
            return MermaidDiagramKind.Unknown;
        }

        string first = tokens[0].TrimEnd(':');

        if (first.Equals("flowchart", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("flowchart-v2", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("flowchart-elk", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("graph", StringComparison.OrdinalIgnoreCase))
        {
            if (tokens.Length >= 2 && TryParseDirection(tokens[1], out MermaidDirection dir))
            {
                direction = dir;
            }

            return MermaidDiagramKind.Flowchart;
        }

        if (first.Equals("sequenceDiagram", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Sequence;
        }

        if (first.Equals("stateDiagram", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("stateDiagram-v2", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.State;
        }

        if (first.Equals("classDiagram", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("classDiagram-v2", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Class;
        }

        if (first.Equals("erDiagram", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.EntityRelationship;
        }

        if (first.Equals("pie", StringComparison.OrdinalIgnoreCase))
        {
            string rest = normalized.Length > tokens[0].Length ? normalized[tokens[0].Length..].Trim() : string.Empty;
            if (rest.StartsWith("showData", StringComparison.OrdinalIgnoreCase))
            {
                showData = true;
                rest = rest[8..].Trim();
            }

            if (rest.StartsWith("title", StringComparison.OrdinalIgnoreCase))
            {
                string titlePart = rest[5..].Trim();
                if (titlePart.Length > 0)
                {
                    inlineTitle = StripQuotes(titlePart);
                }
            }

            return MermaidDiagramKind.Pie;
        }

        if (first.Equals("gantt", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Gantt;
        }

        if (first.Equals("mindmap", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Mindmap;
        }

        if (first.Equals("timeline", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Timeline;
        }

        if (first.Equals("gitGraph", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 1; i < tokens.Length; i++)
            {
                string t = tokens[i].TrimEnd(':');
                if (TryParseDirection(t, out MermaidDirection dir))
                {
                    direction = dir;
                }
            }

            return MermaidDiagramKind.GitGraph;
        }

        if (first.Equals("journey", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.Journey;
        }

        if (first.Equals("quadrantChart", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.QuadrantChart;
        }

        if (first.Equals("xychart-beta", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("xychart", StringComparison.OrdinalIgnoreCase))
        {
            return MermaidDiagramKind.XyChart;
        }

        return MermaidDiagramKind.Unknown;
    }

    internal static bool TryParseDirection(string token, out MermaidDirection direction)
    {
        if (token.Equals("TD", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("TB", StringComparison.OrdinalIgnoreCase))
        {
            direction = MermaidDirection.TopToBottom;
            return true;
        }

        if (token.Equals("BT", StringComparison.OrdinalIgnoreCase))
        {
            direction = MermaidDirection.BottomToTop;
            return true;
        }

        if (token.Equals("LR", StringComparison.OrdinalIgnoreCase))
        {
            direction = MermaidDirection.LeftToRight;
            return true;
        }

        if (token.Equals("RL", StringComparison.OrdinalIgnoreCase))
        {
            direction = MermaidDirection.RightToLeft;
            return true;
        }

        direction = MermaidDirection.TopToBottom;
        return false;
    }

    internal static string StripQuotes(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length >= 2)
        {
            char first = trimmed[0];
            char last = trimmed[^1];
            if ((first == '"' && last == '"') || (first == '\'' && last == '\'') || (first == '`' && last == '`'))
            {
                return trimmed[1..^1];
            }
        }

        return trimmed;
    }

    internal static string NormalizeLabel(string rawLabel)
    {
        string stripped = StripQuotes(rawLabel);
        return stripped
            .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    internal static string[] SplitWhitespaceTokens(string text)
    {
        return text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
    }

    internal static List<string> SplitSemicolonStatements(string line)
    {
        var statements = new List<string>();
        bool inDouble = false;
        int bracketDepth = 0;
        int parenDepth = 0;
        int braceDepth = 0;
        int start = 0;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                inDouble = !inDouble;
            }
            else if (!inDouble)
            {
                switch (c)
                {
                    case '[': bracketDepth++; break;
                    case ']': if (bracketDepth > 0) bracketDepth--; break;
                    case '(': parenDepth++; break;
                    case ')': if (parenDepth > 0) parenDepth--; break;
                    case '{': braceDepth++; break;
                    case '}': if (braceDepth > 0) braceDepth--; break;
                    case ';' when bracketDepth == 0 && parenDepth == 0 && braceDepth == 0:
                        string seg = line[start..i].Trim();
                        if (seg.Length > 0) statements.Add(seg);
                        start = i + 1;
                        break;
                }
            }
        }

        string tail = line[start..].Trim();
        if (tail.Length > 0)
        {
            statements.Add(tail);
        }

        return statements;
    }

    internal static string EscapeXmlText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    sb.Append(c);
                    sb.Append(value[i + 1]);
                    i++;
                }

                continue;
            }

            if (char.IsLowSurrogate(c) || c is '\uFFFE' or '\uFFFF')
            {
                continue;
            }

            if (c == '\t' || c == '\n' || c == '\r' || c >= 0x20)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
