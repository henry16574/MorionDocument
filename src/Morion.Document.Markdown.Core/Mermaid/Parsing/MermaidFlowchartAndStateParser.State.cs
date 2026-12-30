namespace Morion.Document.Markdown.Core.Mermaid.Parsing;

internal static partial class MermaidFlowchartAndStateParser
{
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
        var usedSubgraphIds = new HashSet<string>(StringComparer.Ordinal);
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

            if (IsStateNoteDirective(trimmed))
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
                ParseStateDeclaration(trimmed[6..].Trim(), ref currentSubgraphId, subgraphStack, subgraphs, usedSubgraphIds, nodesById, nodeOrder, ref scopeCounter);
                continue;
            }

            int arrowIdx = trimmed.IndexOf("-->", StringComparison.Ordinal);
            int firstColon = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (arrowIdx >= 0 && (firstColon < 0 || arrowIdx < firstColon))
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

                if (string.IsNullOrWhiteSpace(leftRaw) || string.IsNullOrWhiteSpace(rightRaw))
                {
                    diagnostics.Add($"Line {i + 1}: Skipped malformed state transition '{trimmed}'.");
                    continue;
                }

                string fromId = ResolveStateEndpoint(leftRaw, isSource: true, currentSubgraphId, subgraphStack, nodesById, nodeOrder);
                string toId = ResolveStateEndpoint(rightRaw, isSource: false, currentSubgraphId, subgraphStack, nodesById, nodeOrder);
                edges.Add(new MermaidEdge(fromId, toId, string.IsNullOrEmpty(edgeLabel) ? null : edgeLabel, MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.Arrow));
                continue;
            }

            if (firstColon > 0)
            {
                string stateId = trimmed[..firstColon].Trim();
                string label = MermaidParser.NormalizeLabel(trimmed[(firstColon + 1)..]);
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

    private static bool IsStateNoteDirective(string trimmed)
    {
        if (!trimmed.StartsWith("note ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = trimmed[5..].TrimStart();
        return rest.StartsWith("right of ", StringComparison.OrdinalIgnoreCase)
            || rest.StartsWith("left of ", StringComparison.OrdinalIgnoreCase);
    }

    private static void ParseStateDeclaration(
        string body,
        ref string? currentSubgraphId,
        Stack<MutableSubgraph> subgraphStack,
        List<MutableSubgraph> subgraphs,
        HashSet<string> usedSubgraphIds,
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        ref int scopeCounter)
    {
        bool opensBlock = body.EndsWith('{');
        string header = opensBlock ? body[..^1].Trim() : body;

        if (header.Contains("<<fork>>", StringComparison.OrdinalIgnoreCase) ||
            header.Contains("<<join>>", StringComparison.OrdinalIgnoreCase))
        {
            string[] tokens = MermaidParser.SplitWhitespaceTokens(header);
            if (tokens.Length > 0)
            {
                UpsertNode(tokens[0], string.Empty, MermaidNodeShape.ForkJoin, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
            }

            return;
        }

        if (header.Contains("<<choice>>", StringComparison.OrdinalIgnoreCase))
        {
            string[] tokens = MermaidParser.SplitWhitespaceTokens(header);
            if (tokens.Length > 0)
            {
                UpsertNode(tokens[0], string.Empty, MermaidNodeShape.Diamond, currentSubgraphId, null, subgraphStack, nodesById, nodeOrder);
            }

            return;
        }

        string idToken;
        string displayLabel;
        int asIdx = header.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
        if (asIdx > 0)
        {
            displayLabel = MermaidParser.NormalizeLabel(header[..asIdx]);
            idToken = header[(asIdx + 4)..].Trim();
            if (string.IsNullOrWhiteSpace(idToken))
            {
                idToken = SanitizeId(displayLabel, ref scopeCounter);
            }
        }
        else
        {
            idToken = SanitizeId(MermaidParser.StripQuotes(header), ref scopeCounter);
            displayLabel = MermaidParser.NormalizeLabel(header);
        }

        if (opensBlock)
        {
            string uniqueSgId = MakeUniqueSubgraphId(idToken, usedSubgraphIds);
            var sg = new MutableSubgraph
            {
                Id = uniqueSgId,
                Title = displayLabel,
                ParentId = currentSubgraphId
            };
            subgraphs.Add(sg);
            subgraphStack.Push(sg);
            currentSubgraphId = sg.Id;
        }
        else if (!string.IsNullOrWhiteSpace(idToken))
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
}
