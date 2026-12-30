using System.Globalization;

namespace Morion.Document.Markdown.Core.Mermaid.Parsing;

/// <summary>
/// 解析 <c>pie</c>、<c>gantt</c>、<c>mindmap</c>、<c>timeline</c>、<c>gitGraph</c>、<c>journey</c>、<c>quadrantChart</c> 與 <c>xychart-beta</c>。
/// </summary>
internal static class MermaidChartsAndTimelinesParser
{
    public static MermaidDiagramDocument ParsePie(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle,
        bool showData)
    {
        var slices = new List<MermaidPieSlice>();
        var diagnostics = new List<string>();
        string? title = initialTitle;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.Equals("showData", StringComparison.OrdinalIgnoreCase))
            {
                showData = true;
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            int colonIdx = trimmed.LastIndexOf(':');
            if (colonIdx > 0)
            {
                string label = MermaidParser.StripQuotes(trimmed[..colonIdx].Trim());
                string numText = trimmed[(colonIdx + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(label) &&
                    double.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) &&
                    double.IsFinite(val) && val >= 0)
                {
                    slices.Add(new MermaidPieSlice(label, val));
                    continue;
                }
            }

            diagnostics.Add($"MERMAID_PIE_UNPARSED: {trimmed}");
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Pie,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Pie = new MermaidPieModel(slices, title, showData),
            Diagnostics = diagnostics
        };
    }

    public static MermaidDiagramDocument ParseGantt(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var tasks = new List<MermaidGanttTask>();
        var diagnostics = new List<string>();
        string? title = initialTitle;
        string? dateFormat = null;
        string? axisFormat = null;
        string? currentSection = null;
        int autoId = 0;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("dateFormat ", StringComparison.OrdinalIgnoreCase))
            {
                dateFormat = trimmed[11..].Trim();
                continue;
            }

            if (trimmed.StartsWith("axisFormat ", StringComparison.OrdinalIgnoreCase))
            {
                axisFormat = trimmed[11..].Trim();
                continue;
            }

            if (trimmed.StartsWith("excludes ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("todayMarker ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("tickInterval ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmed.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
            {
                currentSection = MermaidParser.StripQuotes(trimmed[8..].Trim());
                continue;
            }

            int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx > 0)
            {
                string label = trimmed[..colonIdx].Trim();
                string[] args = trimmed[(colonIdx + 1)..]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                string? status = null;
                string? taskId = null;
                string? startToken = null;
                string? durationToken = null;
                var positional = new List<string>();

                foreach (string arg in args)
                {
                    if (arg.Equals("done", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("active", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("crit", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("milestone", StringComparison.OrdinalIgnoreCase))
                    {
                        status = status is null ? arg.ToLowerInvariant() : $"{status},{arg.ToLowerInvariant()}";
                    }
                    else
                    {
                        positional.Add(arg);
                    }
                }

                if (positional.Count >= 3)
                {
                    taskId = positional[0];
                    startToken = positional[1];
                    durationToken = positional[2];
                }
                else if (positional.Count == 2)
                {
                    if (LooksLikeStartOrDate(positional[0]))
                    {
                        startToken = positional[0];
                        durationToken = positional[1];
                    }
                    else
                    {
                        taskId = positional[0];
                        durationToken = positional[1];
                    }
                }
                else if (positional.Count == 1)
                {
                    durationToken = positional[0];
                }

                autoId++;
                string finalId = string.IsNullOrWhiteSpace(taskId) ? $"task_{autoId}" : taskId;
                tasks.Add(new MermaidGanttTask(finalId, label, currentSection, status, startToken, durationToken));
            }
            else
            {
                diagnostics.Add($"MERMAID_GANTT_UNPARSED: {trimmed}");
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Gantt,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Gantt = new MermaidGanttModel(tasks, title, dateFormat, axisFormat),
            Diagnostics = diagnostics
        };
    }

    private sealed class MutableMindmapNode
    {
        public required string Id { get; init; }
        public required string Label { get; init; }
        public required MermaidNodeShape Shape { get; init; }
        public required int Indent { get; init; }
        public required int Depth { get; init; }
        public List<MutableMindmapNode> Children { get; } = [];

        public MermaidMindmapNode ToImmutable()
        {
            var converted = new Dictionary<MutableMindmapNode, MermaidMindmapNode>(ReferenceEqualityComparer.Instance);
            var stack = new Stack<(MutableMindmapNode Node, bool Expanded)>();
            stack.Push((this, false));

            while (stack.Count > 0)
            {
                (MutableMindmapNode current, bool expanded) = stack.Pop();
                if (!expanded)
                {
                    stack.Push((current, true));
                    for (int i = current.Children.Count - 1; i >= 0; i--)
                    {
                        stack.Push((current.Children[i], false));
                    }
                }
                else
                {
                    var children = new List<MermaidMindmapNode>(current.Children.Count);
                    for (int i = 0; i < current.Children.Count; i++)
                    {
                        children.Add(converted[current.Children[i]]);
                    }

                    converted[current] = new MermaidMindmapNode(current.Id, current.Label, current.Shape, current.Depth, children);
                }
            }

            return converted[this];
        }
    }

    public static MermaidDiagramDocument ParseMindmap(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var stack = new Stack<MutableMindmapNode>();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        MutableMindmapNode? root = null;
        int counter = 0;

        for (int i = 1; i < lines.Count; i++)
        {
            string line = lines[i];
            string trimmed = line.Trim();
            if (trimmed.Length == 0 ||
                trimmed.StartsWith("::icon(", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith(":::", StringComparison.Ordinal))
            {
                continue;
            }

            int indent = CountLeadingSpaces(line);
            (string rawId, string label, MermaidNodeShape shape) = ParseMindmapToken(trimmed, ref counter);
            string id = EnsureUniqueMindmapId(rawId, usedIds);

            if (root is null)
            {
                root = new MutableMindmapNode { Id = id, Label = label, Shape = shape, Indent = indent, Depth = 0 };
                stack.Push(root);
                continue;
            }

            while (stack.Count > 1 && stack.Peek().Indent >= indent)
            {
                stack.Pop();
            }

            MutableMindmapNode parent = stack.Peek();
            var child = new MutableMindmapNode
            {
                Id = id,
                Label = label,
                Shape = shape,
                Indent = indent,
                Depth = parent.Depth + 1
            };
            parent.Children.Add(child);
            stack.Push(child);
        }

        root ??= new MutableMindmapNode
        {
            Id = "root",
            Label = initialTitle ?? "Mindmap",
            Shape = MermaidNodeShape.Circle,
            Indent = 0,
            Depth = 0
        };

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Mindmap,
            Direction = MermaidDirection.LeftToRight,
            Title = initialTitle,
            RawSource = rawSource,
            Mindmap = new MermaidMindmapModel(root.ToImmutable())
        };
    }

    public static MermaidDiagramDocument ParseTimeline(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var entries = new List<MermaidTimelineEntry>();
        string? title = initialTitle;
        string? currentSection = null;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
            {
                currentSection = MermaidParser.StripQuotes(trimmed[8..].Trim());
                continue;
            }

            if (trimmed.StartsWith(':'))
            {
                string[] extraEvents = trimmed[1..]
                    .Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (entries.Count > 0 && extraEvents.Length > 0)
                {
                    MermaidTimelineEntry last = entries[^1];
                    var merged = new List<string>(last.Events);
                    merged.AddRange(extraEvents.Select(MermaidParser.NormalizeLabel));
                    entries[^1] = last with { Events = merged };
                }

                continue;
            }

            string[] parts = trimmed.Split(':', StringSplitOptions.TrimEntries);
            string period = MermaidParser.NormalizeLabel(parts[0]);
            var events = new List<string>();
            for (int p = 1; p < parts.Length; p++)
            {
                if (!string.IsNullOrWhiteSpace(parts[p]))
                {
                    events.Add(MermaidParser.NormalizeLabel(parts[p]));
                }
            }

            if (!string.IsNullOrWhiteSpace(period))
            {
                entries.Add(new MermaidTimelineEntry(period, events, currentSection));
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Timeline,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Timeline = new MermaidTimelineModel(entries, title)
        };
    }

    public static MermaidDiagramDocument ParseGitGraph(
        string rawSource,
        IReadOnlyList<string> lines,
        MermaidDirection direction,
        string? initialTitle)
    {
        var operations = new List<MermaidGitGraphOperation>();
        var diagnostics = new List<string>();
        string currentBranch = "main";
        string mainBranch = "main";
        string? title = initialTitle;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            string[] tokens = MermaidParser.SplitWhitespaceTokens(trimmed);
            if (tokens.Length == 0)
            {
                continue;
            }

            string cmd = tokens[0].ToLowerInvariant();
            switch (cmd)
            {
                case "commit":
                    string? commitId = ExtractGitProperty(trimmed, "id");
                    string? tag = ExtractGitProperty(trimmed, "tag");
                    string? commitType = ExtractGitProperty(trimmed, "type");
                    operations.Add(new MermaidGitGraphOperation("commit", currentBranch, commitId, tag, commitType));
                    break;

                case "branch":
                    if (tokens.Length >= 2)
                    {
                        string branchName = MermaidParser.StripQuotes(tokens[1]);
                        if (!string.IsNullOrWhiteSpace(branchName))
                        {
                            currentBranch = branchName;
                            operations.Add(new MermaidGitGraphOperation("branch", branchName));
                        }
                    }

                    break;

                case "checkout":
                case "switch":
                    if (tokens.Length >= 2)
                    {
                        string targetBranch = MermaidParser.StripQuotes(tokens[1]);
                        if (!string.IsNullOrWhiteSpace(targetBranch))
                        {
                            currentBranch = targetBranch;
                            operations.Add(new MermaidGitGraphOperation("checkout", currentBranch));
                        }
                    }

                    break;

                case "merge":
                    if (tokens.Length >= 2)
                    {
                        string mergedBranch = MermaidParser.StripQuotes(tokens[1]);
                        if (!string.IsNullOrWhiteSpace(mergedBranch))
                        {
                            string? mergeId = ExtractGitProperty(trimmed, "id");
                            string? mergeTag = ExtractGitProperty(trimmed, "tag");
                            string? mergeType = ExtractGitProperty(trimmed, "type");
                            operations.Add(new MermaidGitGraphOperation("merge", mergedBranch, mergeId, mergeTag, mergeType));
                        }
                    }

                    break;

                case "cherry-pick":
                    string? pickId = ExtractGitProperty(trimmed, "id");
                    string? pickTag = ExtractGitProperty(trimmed, "tag");
                    operations.Add(new MermaidGitGraphOperation("cherry-pick", currentBranch, pickId, pickTag));
                    break;

                default:
                    diagnostics.Add($"MERMAID_GITGRAPH_UNPARSED: {trimmed}");
                    break;
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.GitGraph,
            Direction = direction,
            Title = title,
            RawSource = rawSource,
            GitGraph = new MermaidGitGraphModel(operations, mainBranch),
            Diagnostics = diagnostics
        };
    }

    public static MermaidDiagramDocument ParseJourney(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var tasks = new List<MermaidJourneyTask>();
        string? title = initialTitle;
        string? currentSection = null;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
            {
                currentSection = MermaidParser.StripQuotes(trimmed[8..].Trim());
                continue;
            }

            string[] parts = trimmed.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2 &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int score))
            {
                string label = MermaidParser.NormalizeLabel(parts[0]);
                int clampedScore = Math.Clamp(score, 1, 5);
                IReadOnlyList<string>? actors = parts.Length >= 3
                    ? parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : null;
                tasks.Add(new MermaidJourneyTask(label, clampedScore, currentSection, actors));
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Journey,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Journey = new MermaidJourneyModel(tasks, title)
        };
    }

    public static MermaidDiagramDocument ParseQuadrant(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        var points = new List<MermaidQuadrantPoint>();
        string? title = initialTitle;
        string? xLeft = null, xRight = null, yBottom = null, yTop = null;
        string? q1 = null, q2 = null, q3 = null, q4 = null;

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("x-axis ", StringComparison.OrdinalIgnoreCase))
            {
                SplitAxisEnds(trimmed[7..].Trim(), out xLeft, out xRight);
                continue;
            }

            if (trimmed.StartsWith("y-axis ", StringComparison.OrdinalIgnoreCase))
            {
                SplitAxisEnds(trimmed[7..].Trim(), out yBottom, out yTop);
                continue;
            }

            if (trimmed.StartsWith("quadrant-1 ", StringComparison.OrdinalIgnoreCase)) { q1 = MermaidParser.StripQuotes(trimmed[11..].Trim()); continue; }
            if (trimmed.StartsWith("quadrant-2 ", StringComparison.OrdinalIgnoreCase)) { q2 = MermaidParser.StripQuotes(trimmed[11..].Trim()); continue; }
            if (trimmed.StartsWith("quadrant-3 ", StringComparison.OrdinalIgnoreCase)) { q3 = MermaidParser.StripQuotes(trimmed[11..].Trim()); continue; }
            if (trimmed.StartsWith("quadrant-4 ", StringComparison.OrdinalIgnoreCase)) { q4 = MermaidParser.StripQuotes(trimmed[11..].Trim()); continue; }

            int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx > 0)
            {
                string label = MermaidParser.StripQuotes(trimmed[..colonIdx].Trim());
                string coordPart = trimmed[(colonIdx + 1)..].Trim();
                int lb = coordPart.IndexOf('[');
                int rb = coordPart.LastIndexOf(']');
                if (!string.IsNullOrWhiteSpace(label) && lb >= 0 && rb > lb)
                {
                    string[] coords = coordPart[(lb + 1)..rb].Split(',', StringSplitOptions.TrimEntries);
                    if (coords.Length == 2 &&
                        double.TryParse(coords[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                        double.TryParse(coords[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) &&
                        double.IsFinite(x) && double.IsFinite(y))
                    {
                        points.Add(new MermaidQuadrantPoint(label, Math.Clamp(x, 0.0, 1.0), Math.Clamp(y, 0.0, 1.0)));
                    }
                }
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.QuadrantChart,
            Direction = MermaidDirection.LeftToRight,
            Title = title,
            RawSource = rawSource,
            Quadrant = new MermaidQuadrantModel(points, title, xLeft, xRight, yBottom, yTop, q1, q2, q3, q4)
        };
    }

    public static MermaidDiagramDocument ParseXyChart(
        string rawSource,
        IReadOnlyList<string> lines,
        string? initialTitle)
    {
        bool isHorizontal = lines[0].Contains("horizontal", StringComparison.OrdinalIgnoreCase);
        string? title = initialTitle;
        string? yAxisTitle = null;
        double? yMin = null;
        double? yMax = null;
        var xLabels = new List<string>();
        var seriesList = new List<MermaidXyChartSeries>();

        for (int i = 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = MermaidParser.StripQuotes(trimmed[6..].Trim());
                continue;
            }

            if (trimmed.StartsWith("x-axis ", StringComparison.OrdinalIgnoreCase))
            {
                string rest = trimmed[7..].Trim();
                int lb = rest.IndexOf('[');
                int rb = rest.LastIndexOf(']');
                if (lb >= 0 && rb > lb)
                {
                    foreach (string item in SplitArrayItems(rest[(lb + 1)..rb]))
                    {
                        xLabels.Add(MermaidParser.StripQuotes(item));
                    }
                }

                continue;
            }

            if (trimmed.StartsWith("y-axis ", StringComparison.OrdinalIgnoreCase))
            {
                ParseXyYAxis(trimmed[7..].Trim(), ref yAxisTitle, ref yMin, ref yMax);
                continue;
            }

            if (TryParseXySeries(trimmed, "bar", out MermaidXyChartSeries? barSeries) && barSeries is not null)
            {
                seriesList.Add(barSeries);
                continue;
            }

            if (TryParseXySeries(trimmed, "line", out MermaidXyChartSeries? lineSeries) && lineSeries is not null)
            {
                seriesList.Add(lineSeries);
            }
        }

        return new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.XyChart,
            Direction = isHorizontal ? MermaidDirection.LeftToRight : MermaidDirection.TopToBottom,
            Title = title,
            RawSource = rawSource,
            XyChart = new MermaidXyChartModel(xLabels, seriesList, title, yAxisTitle, yMin, yMax, isHorizontal)
        };
    }

    private static bool LooksLikeStartOrDate(string token)
    {
        return token.StartsWith("after ", StringComparison.OrdinalIgnoreCase)
            || token.Contains('-', StringComparison.Ordinal)
            || token.Contains('/', StringComparison.Ordinal);
    }

    private static int CountLeadingSpaces(string line)
    {
        int count = 0;
        foreach (char c in line)
        {
            if (c == ' ') count++;
            else if (c == '\t') count += 2;
            else break;
        }

        return count;
    }

    private static string EnsureUniqueMindmapId(string candidate, HashSet<string> usedIds)
    {
        string baseId = string.IsNullOrWhiteSpace(candidate) ? "mm" : candidate;
        if (usedIds.Add(baseId))
        {
            return baseId;
        }

        int suffix = 2;
        while (true)
        {
            string next = $"{baseId}_{suffix++}";
            if (usedIds.Add(next))
            {
                return next;
            }
        }
    }

    private static (string Id, string Label, MermaidNodeShape Shape) ParseMindmapToken(string trimmed, ref int counter)
    {
        ReadOnlySpan<(string Open, string Close, MermaidNodeShape Shape)> delimiters =
        [
            ("(((", ")))", MermaidNodeShape.DoubleCircle),
            ("((", "))", MermaidNodeShape.Circle),
            ("{{", "}}", MermaidNodeShape.Hexagon),
            ("([", "])", MermaidNodeShape.Stadium),
            ("))", "((", MermaidNodeShape.DoubleCircle),
            ("(", ")", MermaidNodeShape.RoundedRectangle),
            ("[", "]", MermaidNodeShape.Rectangle)
        ];

        foreach ((string open, string close, MermaidNodeShape shape) in delimiters)
        {
            int openIdx = trimmed.IndexOf(open, StringComparison.Ordinal);
            if (openIdx >= 0)
            {
                int closeIdx = trimmed.LastIndexOf(close, StringComparison.Ordinal);
                if (closeIdx > openIdx)
                {
                    string prefix = trimmed[..openIdx].Trim();
                    string inner = MermaidParser.NormalizeLabel(trimmed[(openIdx + open.Length)..closeIdx]);
                    string id = prefix.Length > 0 ? prefix : $"mm_{++counter}";
                    return (id, inner, shape);
                }
            }
        }

        counter++;
        return ($"mm_{counter}", MermaidParser.NormalizeLabel(trimmed), MermaidNodeShape.RoundedRectangle);
    }

    private static string? ExtractGitProperty(string line, string propName)
    {
        string key = propName + ":";
        int idx = line.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        string rest = line[(idx + key.Length)..].TrimStart();
        if (rest.Length == 0)
        {
            return null;
        }

        if (rest[0] is '"' or '\'')
        {
            char q = rest[0];
            int endQ = rest.IndexOf(q, 1);
            return endQ > 0 ? rest[1..endQ] : rest[1..];
        }

        int space = rest.IndexOfAny([' ', '\t', ',']);
        return space > 0 ? rest[..space] : rest;
    }

    private static void SplitAxisEnds(string text, out string? first, out string? second)
    {
        int arrowIdx = text.IndexOf("-->", StringComparison.Ordinal);
        if (arrowIdx >= 0)
        {
            first = MermaidParser.StripQuotes(text[..arrowIdx].Trim());
            second = MermaidParser.StripQuotes(text[(arrowIdx + 3)..].Trim());
        }
        else
        {
            first = MermaidParser.StripQuotes(text);
            second = null;
        }
    }

    private static void ParseXyYAxis(string rest, ref string? title, ref double? min, ref double? max)
    {
        string working = rest;
        if (working.StartsWith('"'))
        {
            int endQuote = working.IndexOf('"', 1);
            if (endQuote > 0)
            {
                title = working[1..endQuote];
                working = working[(endQuote + 1)..].Trim();
            }
        }

        int arrowIdx = working.IndexOf("-->", StringComparison.Ordinal);
        if (arrowIdx >= 0)
        {
            string minText = working[..arrowIdx].Trim();
            string maxText = working[(arrowIdx + 3)..].Trim();
            if (double.TryParse(minText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedMin) && double.IsFinite(parsedMin))
            {
                min = parsedMin;
            }

            if (double.TryParse(maxText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedMax) && double.IsFinite(parsedMax))
            {
                max = parsedMax;
            }

            if (title is null && min is null)
            {
                title = MermaidParser.StripQuotes(minText);
            }
        }
        else if (working.Length > 0 && title is null)
        {
            title = MermaidParser.StripQuotes(working);
        }
    }

    private static bool TryParseXySeries(string trimmed, string keyword, out MermaidXyChartSeries? series)
    {
        series = null;
        if (!trimmed.StartsWith(keyword, StringComparison.OrdinalIgnoreCase) ||
            (trimmed.Length > keyword.Length && !char.IsWhiteSpace(trimmed[keyword.Length])))
        {
            return false;
        }

        string rest = trimmed[keyword.Length..].Trim();
        string? name = null;
        if (rest.StartsWith('"'))
        {
            int endQ = rest.IndexOf('"', 1);
            if (endQ > 0)
            {
                name = rest[1..endQ];
                rest = rest[(endQ + 1)..].Trim();
            }
        }

        int lb = rest.IndexOf('[');
        int rb = rest.LastIndexOf(']');
        if (lb < 0 || rb <= lb)
        {
            return false;
        }

        var values = new List<double>();
        foreach (string item in SplitArrayItems(rest[(lb + 1)..rb]))
        {
            if (double.TryParse(item, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val))
            {
                values.Add(val);
            }
        }

        series = new MermaidXyChartSeries(keyword, values, name);
        return true;
    }

    private static List<string> SplitArrayItems(string arrayBody)
    {
        var items = new List<string>();
        bool inQuotes = false;
        int start = 0;

        for (int i = 0; i < arrayBody.Length; i++)
        {
            char c = arrayBody[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                string item = arrayBody[start..i].Trim();
                if (item.Length > 0) items.Add(item);
                start = i + 1;
            }
        }

        string tail = arrayBody[start..].Trim();
        if (tail.Length > 0)
        {
            items.Add(tail);
        }

        return items;
    }
}
