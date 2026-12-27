namespace Morion.Document.Markdown.Core.Mermaid.Parsing;

/// <summary>
/// 解析 Mermaid <c>flowchart</c>/<c>graph</c> 與 <c>stateDiagram</c>/<c>stateDiagram-v2</c> 語法。
/// </summary>
internal static class MermaidFlowchartAndStateParser
{
    private sealed class MutableSubgraph
    {
        public required string Id { get; init; }
        public required string Title { get; init; }
        public string? ParentId { get; init; }
        public MermaidDirection? Direction { get; set; }
        public List<string> NodeIds { get; } = [];
    }

    public static MermaidDiagramDocument ParseFlowchart(
        string rawSource,
        IReadOnlyList<string> lines,
        MermaidDirection direction,
        string? initialTitle)
    {
        var nodesById = new Dictionary<string, MermaidNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<MermaidEdge>();
        var subgraphs = new List<MutableSubgraph>();
        var subgraphStack = new Stack<MutableSubgraph>();
        var diagnostics = new List<string>();
        string? title = initialTitle;
        MermaidDirection rootDirection = direction;
        int autoSubgraphIndex = 0;

        for (int i = 1; i < lines.Count; i++)
        {
            foreach (string stmt in MermaidParser.SplitSemicolonStatements(lines[i]))
            {
                string trimmed = stmt.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
                {
                    title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                    continue;
                }

                if (trimmed.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
                {
                    string dirToken = trimmed[10..].Trim();
                    if (MermaidParser.TryParseDirection(dirToken, out MermaidDirection parsedDir))
                    {
                        if (subgraphStack.Count > 0)
                        {
                            subgraphStack.Peek().Direction = parsedDir;
                        }
                        else
                        {
                            rootDirection = parsedDir;
                        }
                    }

                    continue;
                }

                if (trimmed.Equals("end", StringComparison.OrdinalIgnoreCase))
                {
                    if (subgraphStack.Count > 0)
                    {
                        subgraphStack.Pop();
                    }

                    continue;
                }

                if (trimmed.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase) &&
                    (trimmed.Length == 8 || char.IsWhiteSpace(trimmed[8])))
                {
                    MutableSubgraph sg = ParseSubgraphHeader(
                        trimmed[8..].Trim(),
                        subgraphStack.Count > 0 ? subgraphStack.Peek().Id : null,
                        ref autoSubgraphIndex);
                    subgraphs.Add(sg);
                    subgraphStack.Push(sg);
                    continue;
                }

                if (IsFlowchartDirectiveToSkip(trimmed))
                {
                    ApplyClassStatementIfAny(trimmed, nodesById);
                    continue;
                }

                string? currentSubgraphId = subgraphStack.Count > 0 ? subgraphStack.Peek().Id : null;
                ParseFlowchartStatement(trimmed, currentSubgraphId, subgraphStack, nodesById, nodeOrder, edges, diagnostics);
            }
        }

        List<MermaidNode> orderedNodes = nodeOrder.Select(id => nodesById[id]).ToList();
        List<MermaidSubgraph> builtSubgraphs = subgraphs
            .Select(s => new MermaidSubgraph(s.Id, s.Title, s.NodeIds, s.Direction, s.ParentId))
            .ToList();

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            Direction = rootDirection,
            Title = title,
            RawSource = rawSource,
            Nodes = orderedNodes,
            Edges = edges,
            Subgraphs = builtSubgraphs,
            Diagnostics = diagnostics
        };
    }

    public static MermaidDiagramDocument ParseState(
        string rawSource,
        IReadOnlyList<string> lines,
        MermaidDirection direction,
        string? initialTitle)
    {
        var nodesById = new Dictionary<string, MermaidNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<MermaidEdge>();
        var subgraphs = new List<MutableSubgraph>();
        var subgraphStack = new Stack<MutableSubgraph>();
        var diagnostics = new List<string>();
        string? title = initialTitle;
        MermaidDirection rootDirection = direction;
        bool inMultilineNote = false;
        int scopeCounter = 0;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (inMultilineNote)
            {
                if (trimmed.Equals("end note", StringComparison.OrdinalIgnoreCase))
                {
                    inMultilineNote = false;
                }

                continue;
            }

            if (trimmed.StartsWith("note ", StringComparison.OrdinalIgnoreCase))
            {
                if (!trimmed.Contains(':', StringComparison.Ordinal))
                {
                    inMultilineNote = true;
                }

                continue;
            }

            if (trimmed == "--" || trimmed.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("style ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
            {
                if (MermaidParser.TryParseDirection(trimmed[10..].Trim(), out MermaidDirection dir))
                {
                    if (subgraphStack.Count > 0) subgraphStack.Peek().Direction = dir;
                    else rootDirection = dir;
                }

                continue;
            }

            if (trimmed == "}" || trimmed.Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                if (subgraphStack.Count > 0) subgraphStack.Pop();
                continue;
            }

            string? currentSubgraphId = subgraphStack.Count > 0 ? subgraphStack.Peek().Id : null;

            if (trimmed.StartsWith("state ", StringComparison.OrdinalIgnoreCase))
            {
                ParseStateDeclaration(trimmed[6..].Trim(), ref currentSubgraphId, subgraphStack, subgraphs, nodesById, nodeOrder, ref scopeCounter);
                continue;
            }

            int arrowIdx = trimmed.IndexOf("-->", StringComparison.Ordinal);
            if (arrowIdx >= 0)
            {
                string leftRaw = trimmed[..arrowIdx].Trim();
                string rightPart = trimmed[(arrowIdx + 3)..].Trim();
                string? edgeLabel = null;
                int colonIdx = rightPart.IndexOf(':', StringComparison.Ordinal);
                string rightRaw = rightPart;
                if (colonIdx >= 0)
                {
                    rightRaw = rightPart[..colonIdx].Trim();
                    edgeLabel = MermaidParser.NormalizeLabel(rightPart[(colonIdx + 1)..]);
                }

                string fromId = ResolveStateEndpoint(leftRaw, isSource: true, currentSubgraphId, subgraphStack, nodesById, nodeOrder);
                string toId = ResolveStateEndpoint(rightRaw, isSource: false, currentSubgraphId, subgraphStack, nodesById, nodeOrder);
                edges.Add(new MermaidEdge(fromId, toId, string.IsNullOrEmpty(edgeLabel) ? null : edgeLabel, MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.Arrow));
                continue;
            }

            int singleColon = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (singleColon > 0)
            {
                string stateId = trimmed[..singleColon].Trim();
                string label = MermaidParser.NormalizeLabel(trimmed[(singleColon + 1)..]);
                if (!string.IsNullOrWhiteSpace(stateId))
                {
                    MermaidNodeShape? shape = nodesById.ContainsKey(stateId) ? null : MermaidNodeShape.RoundedRectangle;
                    UpsertNode(stateId, label, shape, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
                }
            }
        }

        List<MermaidNode> orderedNodes = nodeOrder.Select(id => nodesById[id]).ToList();
        List<MermaidSubgraph> builtSubgraphs = subgraphs
            .Select(s => new MermaidSubgraph(s.Id, s.Title, s.NodeIds, s.Direction, s.ParentId))
            .ToList();

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.State,
            Direction = rootDirection,
            Title = title,
            RawSource = rawSource,
            Nodes = orderedNodes,
            Edges = edges,
            Subgraphs = builtSubgraphs,
            Diagnostics = diagnostics
        };
    }

    private static MutableSubgraph ParseSubgraphHeader(string header, string? parentId, ref int autoIndex)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            autoIndex++;
            string autoId = $"subgraph_{autoIndex}";
            return new MutableSubgraph { Id = autoId, Title = autoId, ParentId = parentId };
        }

        // 支援 subgraph Core["Core Pipeline"] 或 subgraph sg1 [Title] 或 subgraph Title
        int bracketIdx = header.IndexOf('[', StringComparison.Ordinal);
        if (bracketIdx > 0 && header.EndsWith(']'))
        {
            string id = header[..bracketIdx].Trim();
            string title = MermaidParser.NormalizeLabel(header[(bracketIdx + 1)..^1]);
            return new MutableSubgraph { Id = SanitizeId(id, ref autoIndex), Title = title, ParentId = parentId };
        }

        string[] parts = header.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && !header.StartsWith('"'))
        {
            return new MutableSubgraph
            {
                Id = SanitizeId(parts[0], ref autoIndex),
                Title = MermaidParser.NormalizeLabel(parts[1]),
                ParentId = parentId
            };
        }

        string cleanTitle = MermaidParser.NormalizeLabel(header);
        string generatedId = IsSimpleIdentifier(cleanTitle) ? cleanTitle : $"subgraph_{++autoIndex}";
        return new MutableSubgraph { Id = generatedId, Title = cleanTitle, ParentId = parentId };
    }

    private static bool IsFlowchartDirectiveToSkip(string trimmed)
    {
        return trimmed.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("class ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("style ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("linkStyle ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("click ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("accTitle:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("accDescr", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyClassStatementIfAny(string trimmed, Dictionary<string, MermaidNode> nodesById)
    {
        if (!trimmed.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string[] parts = MermaidParser.SplitWhitespaceTokens(trimmed[6..]);
        if (parts.Length < 2)
        {
            return;
        }

        string className = parts[1];
        foreach (string rawId in parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (nodesById.TryGetValue(rawId, out MermaidNode? existing))
            {
                nodesById[rawId] = existing with { CssClass = className };
            }
        }
    }

    private static void ParseFlowchartStatement(
        string statement,
        string? subgraphId,
        Stack<MutableSubgraph> subgraphStack,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        List<MermaidEdge> edges,
        List<string> diagnostics)
    {
        int cursor = 0;
        if (!TryReadNodeGroup(statement, ref cursor, subgraphId, subgraphStack, nodesById, nodeOrder, out List<string> leftIds))
        {
            diagnostics.Add($"MERMAID_FLOWCHART_UNPARSED: {statement}");
            return;
        }

        while (cursor < statement.Length)
        {
            SkipWhitespace(statement, ref cursor);
            if (cursor >= statement.Length)
            {
                break;
            }

            if (!TryReadEdgeOperator(statement, ref cursor, out MermaidEdgeLineStyle lineStyle, out MermaidArrowHead srcArrow, out MermaidArrowHead dstArrow, out string? label))
            {
                break;
            }

            SkipWhitespace(statement, ref cursor);
            if (!TryReadNodeGroup(statement, ref cursor, subgraphId, subgraphStack, nodesById, nodeOrder, out List<string> rightIds))
            {
                diagnostics.Add($"MERMAID_FLOWCHART_DANGLING_EDGE: {statement}");
                break;
            }

            foreach (string fromId in leftIds)
            {
                foreach (string toId in rightIds)
                {
                    edges.Add(new MermaidEdge(fromId, toId, label, lineStyle, srcArrow, dstArrow));
                }
            }

            leftIds = rightIds;
        }
    }

    private static bool TryReadNodeGroup(
        string text,
        ref int cursor,
        string? subgraphId,
        Stack<MutableSubgraph> subgraphStack,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        out List<string> ids)
    {
        ids = [];
        while (cursor < text.Length)
        {
            SkipWhitespace(text, ref cursor);
            if (!TryReadSingleNodeToken(text, ref cursor, subgraphId, subgraphStack, nodesById, nodeOrder, out string id))
            {
                break;
            }

            ids.Add(id);
            int saved = cursor;
            SkipWhitespace(text, ref cursor);
            if (cursor < text.Length && text[cursor] == '&')
            {
                cursor++;
                continue;
            }

            cursor = saved;
            break;
        }

        return ids.Count > 0;
    }

    private static bool TryReadSingleNodeToken(
        string text,
        ref int cursor,
        string? subgraphId,
        Stack<MutableSubgraph> subgraphStack,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        out string nodeId)
    {
        nodeId = string.Empty;
        SkipWhitespace(text, ref cursor);
        if (cursor >= text.Length)
        {
            return false;
        }

        int idStart = cursor;
        while (cursor < text.Length && IsNodeIdChar(text[cursor]))
        {
            cursor++;
        }

        if (cursor == idStart)
        {
            return false;
        }

        nodeId = text[idStart..cursor];
        string label = nodeId;
        MermaidNodeShape shape = MermaidNodeShape.Rectangle;
        bool hasExplicitShape = false;

        if (cursor < text.Length)
        {
            if (TryReadShapePayload(text, ref cursor, out MermaidNodeShape parsedShape, out string parsedLabel))
            {
                shape = parsedShape;
                label = parsedLabel;
                hasExplicitShape = true;
            }
        }

        string? cssClass = null;
        if (cursor + 3 <= text.Length && text.AsSpan(cursor, 3).SequenceEqual(":::"))
        {
            cursor += 3;
            int clsStart = cursor;
            while (cursor < text.Length && IsNodeIdChar(text[cursor]))
            {
                cursor++;
            }

            if (cursor > clsStart)
            {
                cssClass = text[clsStart..cursor];
            }
        }

        UpsertNode(
            nodeId,
            hasExplicitShape ? label : null,
            hasExplicitShape ? shape : null,
            subgraphId,
            cssClass,
            subgraphStack,
            nodesById,
            nodeOrder);
        return true;
    }

    private static bool TryReadShapePayload(
        string text,
        ref int cursor,
        out MermaidNodeShape shape,
        out string label)
    {
        shape = MermaidNodeShape.Rectangle;
        label = string.Empty;
        ReadOnlySpan<char> span = text.AsSpan(cursor);

        // 依界定符號長度由長至短比對，避免 ((...)) 與 (((...))) 誤判
        ReadOnlySpan<(string Open, string Close, MermaidNodeShape Shape)> patterns =
        [
            ("(((", ")))", MermaidNodeShape.DoubleCircle),
            ("((", "))", MermaidNodeShape.Circle),
            ("([", "])", MermaidNodeShape.Stadium),
            ("[[", "]]", MermaidNodeShape.Subroutine),
            ("[(", ")]", MermaidNodeShape.Cylinder),
            ("{{", "}}", MermaidNodeShape.Hexagon),
            ("[/", "\\]", MermaidNodeShape.Trapezoid),
            ("[\\", "/]", MermaidNodeShape.TrapezoidAlt),
            ("[/", "/]", MermaidNodeShape.Parallelogram),
            ("[\\", "\\]", MermaidNodeShape.ParallelogramAlt),
            (">", "]", MermaidNodeShape.Asymmetric),
            ("{", "}", MermaidNodeShape.Diamond),
            ("(", ")", MermaidNodeShape.RoundedRectangle),
            ("[", "]", MermaidNodeShape.Rectangle)
        ];

        foreach ((string open, string close, MermaidNodeShape candidateShape) in patterns)
        {
            if (!span.StartsWith(open, StringComparison.Ordinal))
            {
                continue;
            }

            int closeIdx = FindClosingDelimiter(text, cursor + open.Length, close);
            if (closeIdx < 0)
            {
                continue;
            }

            string rawContent = text[(cursor + open.Length)..closeIdx];
            shape = candidateShape;
            label = MermaidParser.NormalizeLabel(rawContent);
            cursor = closeIdx + close.Length;
            return true;
        }

        return false;
    }

    private static int FindClosingDelimiter(string text, int start, string close)
    {
        bool inDoubleQuote = false;
        bool inSingleQuote = false;
        for (int i = start; i <= text.Length - close.Length; i++)
        {
            char c = text[i];
            if (c == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
            }
            else if (c == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
            }
            else if (!inDoubleQuote && !inSingleQuote && text.AsSpan(i, close.Length).SequenceEqual(close))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryReadEdgeOperator(
        string text,
        ref int cursor,
        out MermaidEdgeLineStyle lineStyle,
        out MermaidArrowHead sourceArrow,
        out MermaidArrowHead targetArrow,
        out string? label)
    {
        lineStyle = MermaidEdgeLineStyle.Solid;
        sourceArrow = MermaidArrowHead.None;
        targetArrow = MermaidArrowHead.Arrow;
        label = null;

        int start = cursor;
        if (cursor >= text.Length)
        {
            return false;
        }

        // 先試探是否以起點修飾（<, o, x）開頭
        char first = text[cursor];
        if (first is '<' or 'o' or 'x' && cursor + 1 < text.Length && text[cursor + 1] is '-' or '=')
        {
            sourceArrow = first switch
            {
                '<' => MermaidArrowHead.Arrow,
                'o' => MermaidArrowHead.Circle,
                'x' => MermaidArrowHead.Cross,
                _ => MermaidArrowHead.None
            };
            cursor++;
        }

        if (cursor >= text.Length)
        {
            cursor = start;
            return false;
        }

        char bodyChar = text[cursor];
        if (bodyChar is not '-' and not '=' and not '~')
        {
            cursor = start;
            return false;
        }

        // 識別 ~~~ 不可見線
        if (text.AsSpan(cursor).StartsWith("~~~", StringComparison.Ordinal))
        {
            while (cursor < text.Length && text[cursor] == '~') cursor++;
            lineStyle = MermaidEdgeLineStyle.Invisible;
            targetArrow = MermaidArrowHead.None;
            return true;
        }

        // 識別行內標籤語法：-- text --> / -. text .-> / == text ==>
        if (TryReadInlineLabeledEdge(text, ref cursor, bodyChar, ref lineStyle, ref targetArrow, out label))
        {
            ReadOptionalPipeLabel(text, ref cursor, ref label);
            return true;
        }

        // 一般固定長度／伸縮箭頭運算子
        int opStart = cursor;
        while (cursor < text.Length && text[cursor] is '-' or '.' or '=')
        {
            cursor++;
        }

        string body = text[opStart..cursor];
        if (body.Length < 2)
        {
            cursor = start;
            return false;
        }

        lineStyle = body.Contains('.', StringComparison.Ordinal)
            ? MermaidEdgeLineStyle.Dotted
            : body.Contains('=', StringComparison.Ordinal)
                ? MermaidEdgeLineStyle.Thick
                : MermaidEdgeLineStyle.Solid;

        if (cursor < text.Length && text[cursor] is '>' or 'o' or 'x')
        {
            targetArrow = text[cursor] switch
            {
                '>' => MermaidArrowHead.Arrow,
                'o' => MermaidArrowHead.Circle,
                'x' => MermaidArrowHead.Cross,
                _ => MermaidArrowHead.None
            };
            cursor++;
        }
        else
        {
            targetArrow = MermaidArrowHead.None;
        }

        ReadOptionalPipeLabel(text, ref cursor, ref label);
        return true;
    }

    private static bool TryReadInlineLabeledEdge(
        string text,
        ref int cursor,
        char bodyChar,
        ref MermaidEdgeLineStyle lineStyle,
        ref MermaidArrowHead targetArrow,
        out string? label)
    {
        label = null;
        string? prefix = null;
        string[] terminators = [];
        MermaidEdgeLineStyle detectedStyle = MermaidEdgeLineStyle.Solid;

        if (text.AsSpan(cursor).StartsWith("-. ", StringComparison.Ordinal) ||
            (text.AsSpan(cursor).StartsWith("-.", StringComparison.Ordinal) && !text.AsSpan(cursor).StartsWith("-.-", StringComparison.Ordinal)))
        {
            prefix = "-.";
            terminators = [".->", ".-"];
            detectedStyle = MermaidEdgeLineStyle.Dotted;
        }
        else if (bodyChar == '-' && text.AsSpan(cursor).StartsWith("-- ", StringComparison.Ordinal))
        {
            prefix = "--";
            terminators = ["-->", "---", "--o", "--x"];
            detectedStyle = MermaidEdgeLineStyle.Solid;
        }
        else if (bodyChar == '=' && text.AsSpan(cursor).StartsWith("== ", StringComparison.Ordinal))
        {
            prefix = "==";
            terminators = ["==>", "===", "==o", "==x"];
            detectedStyle = MermaidEdgeLineStyle.Thick;
        }

        if (prefix is null)
        {
            return false;
        }

        int contentStart = cursor + prefix.Length;
        int bestEnd = -1;
        string? matchedTerm = null;
        foreach (string term in terminators)
        {
            int idx = text.IndexOf(term, contentStart, StringComparison.Ordinal);
            if (idx >= 0 && (bestEnd < 0 || idx < bestEnd))
            {
                bestEnd = idx;
                matchedTerm = term;
            }
        }

        if (bestEnd < 0 || matchedTerm is null)
        {
            return false;
        }

        label = MermaidParser.NormalizeLabel(text[contentStart..bestEnd]);
        if (string.IsNullOrEmpty(label))
        {
            label = null;
        }

        lineStyle = detectedStyle;
        targetArrow = matchedTerm[^1] switch
        {
            '>' => MermaidArrowHead.Arrow,
            'o' => MermaidArrowHead.Circle,
            'x' => MermaidArrowHead.Cross,
            _ => MermaidArrowHead.None
        };
        cursor = bestEnd + matchedTerm.Length;
        return true;
    }

    private static void ReadOptionalPipeLabel(string text, ref int cursor, ref string? label)
    {
        int saved = cursor;
        SkipWhitespace(text, ref cursor);
        if (cursor < text.Length && text[cursor] == '|')
        {
            int endPipe = text.IndexOf('|', cursor + 1);
            if (endPipe > cursor)
            {
                string raw = MermaidParser.NormalizeLabel(text[(cursor + 1)..endPipe]);
                if (!string.IsNullOrEmpty(raw))
                {
                    label = raw;
                }

                cursor = endPipe + 1;
                return;
            }
        }

        cursor = saved;
    }

    private static void ParseStateDeclaration(
        string body,
        ref string? currentSubgraphId,
        Stack<MutableSubgraph> subgraphStack,
        List<MutableSubgraph> subgraphs,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        ref int scopeCounter)
    {
        bool opensBlock = body.EndsWith('{');
        string header = opensBlock ? body[..^1].Trim() : body;

        if (header.Contains("<<fork>>", StringComparison.OrdinalIgnoreCase) ||
            header.Contains("<<join>>", StringComparison.OrdinalIgnoreCase))
        {
            string id = MermaidParser.SplitWhitespaceTokens(header)[0];
            UpsertNode(id, string.Empty, MermaidNodeShape.ForkJoin, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
            return;
        }

        if (header.Contains("<<choice>>", StringComparison.OrdinalIgnoreCase))
        {
            string id = MermaidParser.SplitWhitespaceTokens(header)[0];
            UpsertNode(id, string.Empty, MermaidNodeShape.Diamond, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
            return;
        }

        string idToken;
        string displayLabel;
        int asIdx = header.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
        if (asIdx > 0)
        {
            displayLabel = MermaidParser.NormalizeLabel(header[..asIdx]);
            idToken = header[(asIdx + 4)..].Trim();
        }
        else
        {
            idToken = SanitizeId(MermaidParser.StripQuotes(header), ref scopeCounter);
            displayLabel = MermaidParser.NormalizeLabel(header);
        }

        if (opensBlock)
        {
            var sg = new MutableSubgraph
            {
                Id = idToken,
                Title = displayLabel,
                ParentId = currentSubgraphId
            };
            subgraphs.Add(sg);
            subgraphStack.Push(sg);
            currentSubgraphId = sg.Id;
        }
        else
        {
            UpsertNode(idToken, displayLabel, MermaidNodeShape.RoundedRectangle, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
        }
    }

    private static string ResolveStateEndpoint(
        string raw,
        bool isSource,
        string? subgraphId,
        Stack<MutableSubgraph> subgraphStack,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder)
    {
        if (raw == "[*]")
        {
            string scope = subgraphId ?? "root";
            string id = isSource ? $"__start_{scope}" : $"__end_{scope}";
            MermaidNodeShape shape = isSource ? MermaidNodeShape.StartState : MermaidNodeShape.EndState;
            UpsertNode(id, string.Empty, shape, subgraphId, null, subgraphStack, nodesById, nodeOrder);
            return id;
        }

        MermaidNodeShape? defaultShape = nodesById.ContainsKey(raw) ? null : MermaidNodeShape.RoundedRectangle;
        UpsertNode(raw, null, defaultShape, subgraphId, null, subgraphStack, nodesById, nodeOrder);
        return raw;
    }

    private static void UpsertNode(
        string id,
        string? explicitLabel,
        MermaidNodeShape? explicitShape,
        string? subgraphId,
        string? cssClass,
        Stack<MutableSubgraph> subgraphStack,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder)
    {
        if (!nodesById.TryGetValue(id, out MermaidNode? existing))
        {
            var node = new MermaidNode(
                id,
                explicitLabel ?? id,
                explicitShape ?? MermaidNodeShape.Rectangle,
                subgraphId,
                cssClass);
            nodesById[id] = node;
            nodeOrder.Add(id);
            if (subgraphStack.Count > 0)
            {
                subgraphStack.Peek().NodeIds.Add(id);
            }

            return;
        }

        string updatedLabel = explicitLabel ?? existing.Label;
        MermaidNodeShape updatedShape = explicitShape ?? existing.Shape;
        string? updatedSubgraph = existing.SubgraphId ?? subgraphId;
        string? updatedCss = cssClass ?? existing.CssClass;

        if (existing.SubgraphId is null && subgraphId is not null && subgraphStack.Count > 0)
        {
            MutableSubgraph top = subgraphStack.Peek();
            if (!top.NodeIds.Contains(id, StringComparer.Ordinal))
            {
                top.NodeIds.Add(id);
            }
        }

        nodesById[id] = existing with
        {
            Label = updatedLabel,
            Shape = updatedShape,
            SubgraphId = updatedSubgraph,
            CssClass = updatedCss
        };
    }

    private static void SkipWhitespace(string text, ref int cursor)
    {
        while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
        {
            cursor++;
        }
    }

    private static bool IsNodeIdChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '-' or '.';

    private static bool IsSimpleIdentifier(string s) =>
        s.Length > 0 && s.All(IsNodeIdChar);

    private static string SanitizeId(string raw, ref int counter)
    {
        string cleaned = new(raw.Where(IsNodeIdChar).ToArray());
        if (cleaned.Length > 0)
        {
            return cleaned;
        }

        counter++;
        return $"sg_{counter}";
    }
}
