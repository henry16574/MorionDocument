namespace Morion.Document.Markdown.Core.Mermaid.Parsing;

/// <summary>
/// 解析 Mermaid <c>sequenceDiagram</c>、<c>classDiagram</c> 與 <c>erDiagram</c> 語法。
/// </summary>
internal static class MermaidSequenceAndClassErParser
{
    public static MermaidDiagramDocument ParseSequence(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var participants = new List<MermaidSequenceParticipant>();
        var participantMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var messages = new List<MermaidSequenceMessage>();
        var blocks = new List<MermaidSequenceBlock>();
        var blockStack = new Stack<(string Keyword, string Condition, int StartIndex)>();
        var diagnostics = new List<string>();
        string? title = initialTitle;
        bool autoNumber = false;
        bool inMultilineNote = false;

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

            if (trimmed.StartsWith("Note ", StringComparison.OrdinalIgnoreCase))
            {
                if (!trimmed.Contains(':', StringComparison.Ordinal))
                {
                    inMultilineNote = true;
                }

                continue;
            }

            if (trimmed.Equals("autonumber", StringComparison.OrdinalIgnoreCase))
            {
                autoNumber = true;
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("title:", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[5..].TrimStart(':').Trim());
                continue;
            }

            if (TryParseParticipantDeclaration(trimmed, out MermaidSequenceParticipant? decl) && decl is not null)
            {
                UpsertParticipant(participants, participantMap, decl);
                continue;
            }

            if (TryHandleSequenceBlockKeyword(trimmed, messages.Count, blockStack, blocks))
            {
                continue;
            }

            if (trimmed.StartsWith("activate ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("deactivate ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("box ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("link ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("links ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("properties ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryParseSequenceMessage(trimmed, out MermaidSequenceMessage? msg) && msg is not null)
            {
                EnsureParticipant(participants, participantMap, msg.FromId);
                EnsureParticipant(participants, participantMap, msg.ToId);
                messages.Add(msg);
            }
            else
            {
                diagnostics.Add($"MERMAID_SEQUENCE_UNPARSED: {trimmed}");
            }
        }

        while (blockStack.Count > 0)
        {
            (string kw, string cond, int startIdx) = blockStack.Pop();
            if (messages.Count > startIdx)
            {
                blocks.Add(new MermaidSequenceBlock(kw, cond, startIdx, messages.Count - 1));
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Sequence,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Sequence = new MermaidSequenceModel(participants, messages, blocks, autoNumber),
            Diagnostics = diagnostics
        };
    }

    public static MermaidDiagramDocument ParseClass(
        string rawSource,
        IReadOnlyList<string> lines,
        MermaidDirection direction,
        string? initialTitle)
    {
        var nodesById = new Dictionary<string, MermaidNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<MermaidEdge>();
        var subgraphs = new List<MermaidSubgraph>();
        var diagnostics = new List<string>();
        string? title = initialTitle;
        MermaidDirection rootDirection = direction;

        string? currentClassId = null;
        var currentMembers = new List<string>();
        string? currentNamespaceId = null;
        var namespaceNodeIds = new List<string>();

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (currentClassId is not null)
            {
                if (trimmed == "}")
                {
                    AppendClassMembers(nodesById, currentClassId, currentMembers);
                    currentClassId = null;
                    currentMembers.Clear();
                }
                else
                {
                    currentMembers.Add(trimmed);
                }

                continue;
            }

            if (trimmed == "}" && currentNamespaceId is not null)
            {
                subgraphs.Add(new MermaidSubgraph(currentNamespaceId, currentNamespaceId, namespaceNodeIds.ToList()));
                currentNamespaceId = null;
                namespaceNodeIds.Clear();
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
                    rootDirection = dir;
                }

                continue;
            }

            if (trimmed.StartsWith("namespace ", StringComparison.OrdinalIgnoreCase))
            {
                string nsPart = trimmed[10..].TrimEnd('{').Trim();
                if (!string.IsNullOrWhiteSpace(nsPart))
                {
                    currentNamespaceId = nsPart;
                    namespaceNodeIds.Clear();
                }

                continue;
            }

            if (trimmed.StartsWith("note ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("style ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("link ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmed.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
            {
                string rest = trimmed[6..].Trim();
                bool opensBlock = rest.EndsWith('{');
                string classHeader = opensBlock ? rest[..^1].Trim() : rest;
                string classId = ExtractClassName(classHeader, out string displayLabel);
                if (!string.IsNullOrWhiteSpace(classId))
                {
                    UpsertClassNode(nodesById, nodeOrder, classId, displayLabel, currentNamespaceId, namespaceNodeIds);
                    if (opensBlock)
                    {
                        currentClassId = classId;
                        currentMembers.Clear();
                    }
                }

                continue;
            }

            if (TryParseClassRelation(trimmed, out MermaidEdge? edge, out string? leftId, out string? rightId) &&
                edge is not null && leftId is not null && rightId is not null)
            {
                UpsertClassNode(nodesById, nodeOrder, leftId, null, currentNamespaceId, namespaceNodeIds);
                UpsertClassNode(nodesById, nodeOrder, rightId, null, currentNamespaceId, namespaceNodeIds);
                edges.Add(edge);
                continue;
            }

            int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx > 0)
            {
                string target = trimmed[..colonIdx].Trim();
                string member = trimmed[(colonIdx + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(target) && !string.IsNullOrWhiteSpace(member))
                {
                    UpsertClassNode(nodesById, nodeOrder, target, null, currentNamespaceId, namespaceNodeIds);
                    AppendClassMembers(nodesById, target, [member]);
                    continue;
                }
            }

            diagnostics.Add($"MERMAID_CLASS_UNPARSED: {trimmed}");
        }

        if (currentClassId is not null && currentMembers.Count > 0)
        {
            AppendClassMembers(nodesById, currentClassId, currentMembers);
        }

        if (currentNamespaceId is not null)
        {
            subgraphs.Add(new MermaidSubgraph(currentNamespaceId, currentNamespaceId, namespaceNodeIds.ToList()));
        }

        List<MermaidNode> orderedNodes = nodeOrder.Select(id => nodesById[id]).ToList();
        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Class,
            Direction = rootDirection,
            Title = title,
            RawSource = rawSource,
            Nodes = orderedNodes,
            Edges = edges,
            Subgraphs = subgraphs,
            Diagnostics = diagnostics
        };
    }

    public static MermaidDiagramDocument ParseEntityRelationship(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var nodesById = new Dictionary<string, MermaidNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var edges = new List<MermaidEdge>();
        var diagnostics = new List<string>();
        string? title = initialTitle;

        string? currentEntity = null;
        var currentAttributes = new List<string>();

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (currentEntity is not null)
            {
                if (trimmed == "}")
                {
                    AppendClassMembers(nodesById, currentEntity, currentAttributes);
                    currentEntity = null;
                    currentAttributes.Clear();
                }
                else
                {
                    currentAttributes.Add(FormatErAttribute(trimmed));
                }

                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.EndsWith('{'))
            {
                string entityName = MermaidParser.StripQuotes(trimmed[..^1].Trim());
                if (!string.IsNullOrWhiteSpace(entityName))
                {
                    UpsertEntityNode(nodesById, nodeOrder, entityName);
                    currentEntity = entityName;
                    currentAttributes.Clear();
                }

                continue;
            }

            if (TryParseErRelation(trimmed, out MermaidEdge? edge, out string? leftEntity, out string? rightEntity) &&
                edge is not null && leftEntity is not null && rightEntity is not null)
            {
                UpsertEntityNode(nodesById, nodeOrder, leftEntity);
                UpsertEntityNode(nodesById, nodeOrder, rightEntity);
                edges.Add(edge);
            }
            else
            {
                diagnostics.Add($"MERMAID_ER_UNPARSED: {trimmed}");
            }
        }

        if (currentEntity is not null && currentAttributes.Count > 0)
        {
            AppendClassMembers(nodesById, currentEntity, currentAttributes);
        }

        List<MermaidNode> orderedNodes = nodeOrder.Select(id => nodesById[id]).ToList();
        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.EntityRelationship,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Nodes = orderedNodes,
            Edges = edges,
            Diagnostics = diagnostics
        };
    }

    private static bool TryParseParticipantDeclaration(string trimmed, out MermaidSequenceParticipant? participant)
    {
        participant = null;
        bool isActor;
        string rest;

        string working = trimmed;
        if (working.StartsWith("create ", StringComparison.OrdinalIgnoreCase))
        {
            working = working[7..].Trim();
        }

        if (working.StartsWith("participant ", StringComparison.OrdinalIgnoreCase))
        {
            isActor = false;
            rest = working[12..].Trim();
        }
        else if (working.StartsWith("actor ", StringComparison.OrdinalIgnoreCase))
        {
            isActor = true;
            rest = working[6..].Trim();
        }
        else
        {
            return false;
        }

        int asIdx = rest.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
        if (asIdx > 0)
        {
            string id = MermaidParser.StripQuotes(rest[..asIdx].Trim());
            string display = MermaidParser.NormalizeLabel(rest[(asIdx + 4)..]);
            if (!string.IsNullOrWhiteSpace(id))
            {
                participant = new MermaidSequenceParticipant(id, string.IsNullOrWhiteSpace(display) ? id : display, isActor);
                return true;
            }
        }
        else if (!string.IsNullOrWhiteSpace(rest))
        {
            string id = MermaidParser.StripQuotes(rest);
            participant = new MermaidSequenceParticipant(id, id, isActor);
            return true;
        }

        return false;
    }

    private static void UpsertParticipant(
        List<MermaidSequenceParticipant> list,
        Dictionary<string, int> map,
        MermaidSequenceParticipant participant)
    {
        if (map.TryGetValue(participant.Id, out int idx))
        {
            list[idx] = participant;
        }
        else
        {
            map[participant.Id] = list.Count;
            list.Add(participant);
        }
    }

    private static void EnsureParticipant(
        List<MermaidSequenceParticipant> list,
        Dictionary<string, int> map,
        string id)
    {
        if (!map.ContainsKey(id))
        {
            map[id] = list.Count;
            list.Add(new MermaidSequenceParticipant(id, id, IsActor: false));
        }
    }

    private static readonly string[] BlockKeywords = ["alt ", "loop ", "opt ", "par ", "critical ", "break ", "rect "];

    private static bool TryHandleSequenceBlockKeyword(
        string trimmed,
        int currentMsgCount,
        Stack<(string Keyword, string Condition, int StartIndex)> stack,
        List<MermaidSequenceBlock> blocks)
    {
        foreach (string kw in BlockKeywords)
        {
            if (trimmed.StartsWith(kw, StringComparison.OrdinalIgnoreCase))
            {
                stack.Push((kw.Trim(), trimmed[kw.Length..].Trim(), currentMsgCount));
                return true;
            }
        }

        if (trimmed.Equals("alt", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("loop", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("opt", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("par", StringComparison.OrdinalIgnoreCase))
        {
            stack.Push((trimmed.ToLowerInvariant(), string.Empty, currentMsgCount));
            return true;
        }

        if (IsKeywordToken(trimmed, "else") ||
            IsKeywordToken(trimmed, "and") ||
            IsKeywordToken(trimmed, "option"))
        {
            if (stack.Count > 0)
            {
                (string kw, string cond, int startIdx) = stack.Pop();
                if (currentMsgCount > startIdx)
                {
                    blocks.Add(new MermaidSequenceBlock(kw, cond, startIdx, currentMsgCount - 1));
                }

                int spaceIdx = trimmed.IndexOf(' ');
                string subKw = spaceIdx > 0 ? trimmed[..spaceIdx].ToLowerInvariant() : trimmed.ToLowerInvariant();
                string subCond = spaceIdx > 0 ? trimmed[(spaceIdx + 1)..].Trim() : string.Empty;
                stack.Push((subKw, subCond, currentMsgCount));
            }

            return true;
        }

        if (trimmed.Equals("end", StringComparison.OrdinalIgnoreCase))
        {
            if (stack.Count > 0)
            {
                (string kw, string cond, int startIdx) = stack.Pop();
                if (currentMsgCount > startIdx)
                {
                    blocks.Add(new MermaidSequenceBlock(kw, cond, startIdx, currentMsgCount - 1));
                }
            }

            return true;
        }

        return false;
    }

    private static bool TryParseSequenceMessage(string trimmed, out MermaidSequenceMessage? message)
    {
        message = null;
        int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
        string header = colonIdx >= 0 ? trimmed[..colonIdx].Trim() : trimmed;
        string text = colonIdx >= 0 ? MermaidParser.NormalizeLabel(trimmed[(colonIdx + 1)..]) : string.Empty;

        ReadOnlySpan<(string Op, MermaidEdgeLineStyle Style, MermaidArrowHead Arrow)> ops =
        [
            ("<<-->>", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Arrow),
            ("<<->>", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Arrow),
            ("-->>", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Arrow),
            ("->>", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Arrow),
            ("--x", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Cross),
            ("-x", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Cross),
            ("--)", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Arrow),
            ("-)", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Arrow),
            ("-->", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Arrow),
            ("->", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Arrow)
        ];

        foreach ((string op, MermaidEdgeLineStyle style, MermaidArrowHead arrow) in ops)
        {
            int idx = header.IndexOf(op, StringComparison.Ordinal);
            if (idx <= 0)
            {
                continue;
            }

            string fromRaw = header[..idx].Trim();
            string toRaw = header[(idx + op.Length)..].Trim();

            bool activateTarget = false;
            bool deactivateSource = false;

            if (toRaw.StartsWith('+'))
            {
                activateTarget = true;
                toRaw = toRaw[1..].Trim();
            }
            else if (toRaw.StartsWith('-'))
            {
                deactivateSource = true;
                toRaw = toRaw[1..].Trim();
            }

            if (fromRaw.EndsWith('+') && !activateTarget)
            {
                activateTarget = true;
                fromRaw = fromRaw[..^1].Trim();
            }
            else if (fromRaw.EndsWith('-') && !deactivateSource)
            {
                deactivateSource = true;
                fromRaw = fromRaw[..^1].Trim();
            }

            string fromId = MermaidParser.StripQuotes(fromRaw);
            string toId = MermaidParser.StripQuotes(toRaw);
            if (string.IsNullOrWhiteSpace(fromId) || string.IsNullOrWhiteSpace(toId))
            {
                return false;
            }

            message = new MermaidSequenceMessage(fromId, toId, text, style, arrow, activateTarget, deactivateSource);
            return true;
        }

        return false;
    }

    private static string ExtractClassName(string classHeader, out string displayLabel)
    {
        int bracketIdx = classHeader.IndexOf('[');
        if (bracketIdx > 0 && classHeader.EndsWith(']'))
        {
            string id = classHeader[..bracketIdx].Trim();
            displayLabel = MermaidParser.StripQuotes(classHeader[(bracketIdx + 1)..^1]);
            return id;
        }

        string clean = classHeader.Trim();
        displayLabel = clean;
        if (clean.Contains('~', StringComparison.Ordinal))
        {
            int first = clean.IndexOf('~');
            int last = clean.LastIndexOf('~');
            if (last > first)
            {
                displayLabel = string.Concat(clean.AsSpan(0, first), "<", clean.AsSpan(first + 1, last - first - 1), ">");
            }
        }

        return clean;
    }

    private static void UpsertClassNode(
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        string id,
        string? displayLabel,
        string? subgraphId,
        List<string> namespaceNodeIds)
    {
        if (!nodesById.TryGetValue(id, out MermaidNode? existing))
        {
            nodesById[id] = new MermaidNode(id, displayLabel ?? id, MermaidNodeShape.Rectangle, subgraphId);
            nodeOrder.Add(id);
        }
        else if (displayLabel is not null || (existing.SubgraphId is null && subgraphId is not null))
        {
            nodesById[id] = existing with
            {
                Label = displayLabel ?? existing.Label,
                SubgraphId = existing.SubgraphId ?? subgraphId
            };
        }

        if (subgraphId is not null && !namespaceNodeIds.Contains(id, StringComparer.Ordinal))
        {
            namespaceNodeIds.Add(id);
        }
    }

    private static void AppendClassMembers(
        Dictionary<string, MermaidNode> nodesById,
        string id,
        List<string> newLines)
    {
        if (newLines.Count == 0 || !nodesById.TryGetValue(id, out MermaidNode? existing))
        {
            return;
        }

        var combined = new List<string>();
        if (existing.SecondaryLines is not null)
        {
            combined.AddRange(existing.SecondaryLines);
        }

        combined.AddRange(newLines);
        nodesById[id] = existing with { SecondaryLines = combined };
    }

    private static bool TryParseClassRelation(
        string trimmed,
        out MermaidEdge? edge,
        out string? leftId,
        out string? rightId)
    {
        edge = null;
        leftId = null;
        rightId = null;

        int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
        string relationPart = colonIdx >= 0 ? trimmed[..colonIdx].Trim() : trimmed;
        string? label = colonIdx >= 0 ? MermaidParser.NormalizeLabel(trimmed[(colonIdx + 1)..]) : null;
        if (string.IsNullOrEmpty(label))
        {
            label = null;
        }

        ReadOnlySpan<(string Op, MermaidEdgeLineStyle Style, MermaidArrowHead Src, MermaidArrowHead Dst)> ops =
        [
            ("<|--", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Triangle, MermaidArrowHead.None),
            ("--|>", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.Triangle),
            ("<|..", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Triangle, MermaidArrowHead.None),
            ("..|>", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.None, MermaidArrowHead.Triangle),
            ("*--", MermaidEdgeLineStyle.Solid, MermaidArrowHead.FilledDiamond, MermaidArrowHead.None),
            ("--*", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.FilledDiamond),
            ("o--", MermaidEdgeLineStyle.Solid, MermaidArrowHead.OpenDiamond, MermaidArrowHead.None),
            ("--o", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.OpenDiamond),
            ("<--", MermaidEdgeLineStyle.Solid, MermaidArrowHead.Arrow, MermaidArrowHead.None),
            ("-->", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.Arrow),
            ("<..", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.Arrow, MermaidArrowHead.None),
            ("..>", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.None, MermaidArrowHead.Arrow),
            ("--", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None),
            ("..", MermaidEdgeLineStyle.Dotted, MermaidArrowHead.None, MermaidArrowHead.None)
        ];

        foreach ((string op, MermaidEdgeLineStyle style, MermaidArrowHead src, MermaidArrowHead dst) in ops)
        {
            int idx = FindClassRelationOperator(relationPart, op);
            if (idx <= 0)
            {
                continue;
            }

            string leftSide = relationPart[..idx].Trim();
            string rightSide = relationPart[(idx + op.Length)..].Trim();
            ParseClassOperandAndCardinality(leftSide, isLeft: true, out leftId, out string? srcCard);
            ParseClassOperandAndCardinality(rightSide, isLeft: false, out rightId, out string? dstCard);

            if (string.IsNullOrWhiteSpace(leftId) || string.IsNullOrWhiteSpace(rightId))
            {
                return false;
            }

            edge = new MermaidEdge(leftId, rightId, label, style, src, dst, srcCard, dstCard);
            return true;
        }

        return false;
    }

    private static bool IsKeywordToken(string trimmed, string keyword) =>
        trimmed.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
        && (trimmed.Length == keyword.Length || char.IsWhiteSpace(trimmed[keyword.Length]));

    private static int FindClassRelationOperator(string relationPart, string op)
    {
        bool startsWithLetter = char.IsAsciiLetter(op[0]);
        bool endsWithLetter = char.IsAsciiLetter(op[^1]);
        bool inQuotes = false;
        int limit = relationPart.Length - op.Length;

        for (int i = 0; i <= limit; i++)
        {
            if (relationPart[i] == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes || i == 0)
            {
                continue;
            }

            if (!relationPart.AsSpan(i, op.Length).SequenceEqual(op))
            {
                continue;
            }

            bool leftBoundaryOk = !startsWithLetter || !(char.IsLetterOrDigit(relationPart[i - 1]) || relationPart[i - 1] == '_');
            int after = i + op.Length;
            bool rightBoundaryOk = !endsWithLetter || after >= relationPart.Length || !(char.IsLetterOrDigit(relationPart[after]) || relationPart[after] == '_');
            if (leftBoundaryOk && rightBoundaryOk)
            {
                return i;
            }
        }

        return -1;
    }

    private static void ParseClassOperandAndCardinality(string side, bool isLeft, out string classId, out string? cardinality)
    {
        cardinality = null;
        int firstQuote = side.IndexOf('"');
        int lastQuote = side.LastIndexOf('"');
        if (firstQuote >= 0 && lastQuote > firstQuote)
        {
            cardinality = side[(firstQuote + 1)..lastQuote];
            string remainder = isLeft ? side[..firstQuote].Trim() : side[(lastQuote + 1)..].Trim();
            classId = remainder;
            return;
        }

        classId = side;
    }

    private static void UpsertEntityNode(
        Dictionary<string, MermaidNode> nodesById,
        List<string> nodeOrder,
        string entityName)
    {
        if (!nodesById.ContainsKey(entityName))
        {
            nodesById[entityName] = new MermaidNode(entityName, entityName, MermaidNodeShape.Rectangle);
            nodeOrder.Add(entityName);
        }
    }

    private static string FormatErAttribute(string rawAttr)
    {
        string[] parts = MermaidParser.SplitWhitespaceTokens(rawAttr);
        return parts.Length switch
        {
            >= 3 => $"{parts[0]} {parts[1]} ({parts[2]})",
            2 => $"{parts[0]} {parts[1]}",
            _ => rawAttr
        };
    }

    private static bool TryParseErRelation(
        string trimmed,
        out MermaidEdge? edge,
        out string? leftEntity,
        out string? rightEntity)
    {
        edge = null;
        leftEntity = null;
        rightEntity = null;

        int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
        string relationPart = colonIdx >= 0 ? trimmed[..colonIdx].Trim() : trimmed;
        string? label = colonIdx >= 0 ? MermaidParser.NormalizeLabel(trimmed[(colonIdx + 1)..]) : null;
        if (string.IsNullOrEmpty(label))
        {
            label = null;
        }

        string[] tokens = MermaidParser.SplitWhitespaceTokens(relationPart);
        if (tokens.Length < 3)
        {
            return false;
        }

        leftEntity = MermaidParser.StripQuotes(tokens[0]);
        string op = tokens[1];
        rightEntity = MermaidParser.StripQuotes(tokens[2]);

        int lineIdx = op.IndexOf("--", StringComparison.Ordinal);
        MermaidEdgeLineStyle lineStyle = MermaidEdgeLineStyle.Solid;
        if (lineIdx < 0)
        {
            lineIdx = op.IndexOf("..", StringComparison.Ordinal);
            lineStyle = MermaidEdgeLineStyle.Dotted;
        }

        if (lineIdx <= 0 || lineIdx + 2 >= op.Length)
        {
            return false;
        }

        string leftMarker = op[..lineIdx];
        string rightMarker = op[(lineIdx + 2)..];

        (MermaidArrowHead srcArrow, string srcCard) = MapErMarker(leftMarker);
        (MermaidArrowHead dstArrow, string dstCard) = MapErMarker(rightMarker);

        edge = new MermaidEdge(leftEntity, rightEntity, label, lineStyle, srcArrow, dstArrow, srcCard, dstCard);
        return true;
    }

    private static (MermaidArrowHead Arrow, string Cardinality) MapErMarker(string marker)
    {
        return marker switch
        {
            "||" or "1" => (MermaidArrowHead.CrowFootOne, "1"),
            "|o" or "o|" => (MermaidArrowHead.CrowFootOne, "0..1"),
            "}|" or "|{" => (MermaidArrowHead.CrowFootMany, "1..*"),
            "}o" or "o{" => (MermaidArrowHead.CrowFootMany, "0..*"),
            _ => marker.Contains('{') || marker.Contains('}')
                ? (MermaidArrowHead.CrowFootMany, "*")
                : (MermaidArrowHead.CrowFootOne, "1")
        };
    }
}
