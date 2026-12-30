using System.Globalization;
using Morion.Document.Markdown.Core.Contracts;

namespace Morion.Document.Markdown.Core.Mermaid.Layout;

/// <summary>
/// 針對 <c>Mindmap</c>、<c>Timeline</c>、<c>GitGraph</c>、<c>Journey</c>、<c>QuadrantChart</c> 與 <c>XyChart</c> 執行專屬幾何排版。
/// </summary>
internal static class MermaidExtraChartsLayoutEngine
{
    public static MermaidLayoutDiagram LayoutMindmap(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidMindmapModel? model = doc.Mindmap;
        if (model?.Root is null)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Mindmap };
        }

        var subtreeHeights = new Dictionary<MermaidMindmapNode, double>(ReferenceEqualityComparer.Instance);
        var nodeSizes = new Dictionary<MermaidMindmapNode, (double W, double H)>(ReferenceEqualityComparer.Instance);
        double vGap = Math.Max(16, options.VerticalGap * 0.45);
        double hGap = Math.Max(36, options.HorizontalGap * 0.85);

        // 迭代式後序量測子樹高度，避免深層心智圖造成堆疊溢位，並以物件參照為鍵防重複 ID 碰撞。
        var measureStack = new Stack<(MermaidMindmapNode Node, bool Expanded)>();
        measureStack.Push((model.Root, false));
        while (measureStack.Count > 0)
        {
            (MermaidMindmapNode node, bool expanded) = measureStack.Pop();
            if (!expanded)
            {
                (double tw, double th) = MermaidLayoutEngine.MeasureText(node.Label, options.FontSize);
                double w = Math.Max(72, tw + (options.NodePaddingX * 2));
                double h = Math.Max(34, th + (options.NodePaddingY * 1.6));
                if (node.Shape == MermaidNodeShape.Circle)
                {
                    double d = Math.Max(w, h) + 8;
                    w = d; h = d;
                }

                nodeSizes[node] = (w, h);
                measureStack.Push((node, true));
                for (int i = node.Children.Count - 1; i >= 0; i--)
                {
                    measureStack.Push((node.Children[i], false));
                }
            }
            else
            {
                double h = nodeSizes[node].H;
                if (node.Children.Count == 0)
                {
                    subtreeHeights[node] = h;
                }
                else
                {
                    double sum = 0;
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        if (i > 0) sum += vGap;
                        sum += subtreeHeights[node.Children[i]];
                    }

                    subtreeHeights[node] = Math.Max(h, sum);
                }
            }
        }

        double rootTreeH = subtreeHeights[model.Root];
        double titleReserve = string.IsNullOrWhiteSpace(doc.Title) ? 0 : 32;
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();
        double maxX = 0;
        int edgeSeq = 0;

        // 迭代式前序擺放節點，維持與遞迴完全相同之幾何座標與順序。
        var placeStack = new Stack<(MermaidMindmapNode Node, double LeftX, double TopY, int BranchColorIdx)>();
        placeStack.Push((model.Root, 24, 24 + titleReserve, 0));
        while (placeStack.Count > 0)
        {
            (MermaidMindmapNode node, double leftX, double topY, int branchColorIdx) = placeStack.Pop();
            (double w, double h) = nodeSizes[node];
            double boxY = topY + ((subtreeHeights[node] - h) * 0.5);
            double cx = leftX + (w * 0.5);
            double cy = boxY + (h * 0.5);
            maxX = Math.Max(maxX, leftX + w);

            string strokeTok = node.Depth == 0
                ? MermaidLayoutEngine.TokenAccent
                : MermaidLayoutEngine.SeriesTokens[branchColorIdx % MermaidLayoutEngine.SeriesTokens.Length];

            double radius = node.Shape == MermaidNodeShape.Stadium ? h * 0.5 : 8;
            shapes.Add(new MermaidLayoutShape(
                node.Id,
                node.Shape,
                leftX,
                boxY,
                w,
                h,
                node.Label,
                node.Depth == 0 ? MermaidLayoutEngine.TokenAccent : MermaidLayoutEngine.TokenNodeBg,
                strokeTok,
                radius,
                MermaidLayoutEngine.BuildShapePathData(node.Shape, leftX, boxY, w, h, radius)));
            texts.Add(new MermaidLayoutText(node.Label, cx, cy, options.FontSize, MermaidTextAnchor.Middle, node.Depth == 0, MermaidLayoutEngine.TokenText));

            double childTop = topY;
            var childJobs = node.Children.Count > 0
                ? new (MermaidMindmapNode Child, double LeftX, double TopY, int ColorIdx)[node.Children.Count]
                : [];
            for (int i = 0; i < node.Children.Count; i++)
            {
                MermaidMindmapNode child = node.Children[i];
                int cIdx = node.Depth == 0 ? i : branchColorIdx;
                double cH = subtreeHeights[child];
                double childLeftX = leftX + w + hGap;
                double childCenterY = childTop + (cH * 0.5);
                double midX = (leftX + w + childLeftX) * 0.5;

                connectors.Add(new MermaidLayoutConnector(
                    $"mm_edge_{edgeSeq++}",
                    [new MermaidPoint(leftX + w, cy), new MermaidPoint(midX, cy), new MermaidPoint(midX, childCenterY), new MermaidPoint(childLeftX, childCenterY)],
                    MermaidEdgeLineStyle.Solid,
                    MermaidArrowHead.None,
                    MermaidArrowHead.None,
                    StrokeToken: MermaidLayoutEngine.SeriesTokens[cIdx % MermaidLayoutEngine.SeriesTokens.Length]));

                childJobs[i] = (child, childLeftX, childTop, cIdx);
                childTop += cH + vGap;
            }

            for (int i = childJobs.Length - 1; i >= 0; i--)
            {
                placeStack.Push(childJobs[i]);
            }
        }
        double totalW = maxX + 28;
        double totalH = rootTreeH + 48 + titleReserve;

        if (!string.IsNullOrWhiteSpace(doc.Title))
        {
            texts.Insert(0, new MermaidLayoutText(doc.Title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Mindmap,
            Width = totalW,
            Height = totalH,
            Title = doc.Title,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutTimeline(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidTimelineModel? model = doc.Timeline;
        if (model is null || model.Entries.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Timeline };
        }

        string? title = model.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;
        double colW = 168;
        double gapX = 24;
        double headerY = 32 + titleReserve;
        double headerH = 38;
        double spineY = headerY + headerH + 18;
        double eventStartY = spineY + 18;
        double eventH = 38;
        double eventGap = 10;

        var groups = new List<MermaidLayoutGroup>();
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        int maxEvents = model.Entries.Max(e => Math.Max(1, e.Events.Count));
        double totalW = 24 + (model.Entries.Count * colW) + (Math.Max(0, model.Entries.Count - 1) * gapX) + 24;
        double totalH = eventStartY + (maxEvents * (eventH + eventGap)) + 24;

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        double firstCenterX = model.Entries.Count == 1 ? 24 : 24 + (colW * 0.5);
        double lastCenterX = model.Entries.Count == 1
            ? 24 + colW
            : 24 + ((model.Entries.Count - 1) * (colW + gapX)) + (colW * 0.5);
        connectors.Add(new MermaidLayoutConnector(
            "timeline_spine",
            [new MermaidPoint(firstCenterX, spineY), new MermaidPoint(lastCenterX, spineY)],
            MermaidEdgeLineStyle.Thick,
            MermaidArrowHead.None,
            MermaidArrowHead.Arrow,
            StrokeToken: MermaidLayoutEngine.TokenAccent));

        for (int i = 0; i < model.Entries.Count; i++)
        {
            MermaidTimelineEntry entry = model.Entries[i];
            double x = 24 + (i * (colW + gapX));
            double cx = x + (colW * 0.5);
            string colorTok = MermaidLayoutEngine.SeriesTokens[i % MermaidLayoutEngine.SeriesTokens.Length];

            shapes.Add(new MermaidLayoutShape(
                $"tl_period_{i}",
                MermaidNodeShape.Stadium,
                x,
                headerY,
                colW,
                headerH,
                entry.Period,
                MermaidLayoutEngine.TokenNodeBg,
                colorTok,
                headerH * 0.5,
                MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.Stadium, x, headerY, colW, headerH, headerH * 0.5)));
            texts.Add(new MermaidLayoutText(entry.Period, cx, headerY + (headerH * 0.5), options.FontSize, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));

            connectors.Add(new MermaidLayoutConnector(
                $"tl_stem_{i}",
                [new MermaidPoint(cx, headerY + headerH), new MermaidPoint(cx, spineY)],
                MermaidEdgeLineStyle.Solid,
                MermaidArrowHead.None,
                MermaidArrowHead.Circle,
                StrokeToken: colorTok));

            for (int e = 0; e < entry.Events.Count; e++)
            {
                double ey = eventStartY + (e * (eventH + eventGap));
                shapes.Add(new MermaidLayoutShape(
                    $"tl_evt_{i}_{e}",
                    MermaidNodeShape.RoundedRectangle,
                    x,
                    ey,
                    colW,
                    eventH,
                    entry.Events[e],
                    MermaidLayoutEngine.TokenGroupBg,
                    colorTok,
                    6,
                    MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.RoundedRectangle, x, ey, colW, eventH, 6)));
                texts.Add(new MermaidLayoutText(entry.Events[e], cx, ey + (eventH * 0.5), Math.Max(11, options.FontSize - 1), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
            }
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Timeline,
            Width = totalW,
            Height = totalH,
            Title = title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutGitGraph(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidGitGraphModel? model = doc.GitGraph;
        if (model is null || model.Operations.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.GitGraph };
        }

        var branchLanes = new Dictionary<string, int>(StringComparer.Ordinal) { [model.MainBranchName] = 0 };
        var branchHeads = new Dictionary<string, MermaidPoint>(StringComparer.Ordinal);
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        double titleReserve = string.IsNullOrWhiteSpace(doc.Title) ? 0 : 32;
        double maxBranchW = MermaidLayoutEngine.MeasureText(model.MainBranchName, options.FontSize - 0.5).Width;
        foreach (MermaidGitGraphOperation op in model.Operations)
        {
            if (!string.IsNullOrWhiteSpace(op.Branch))
            {
                maxBranchW = Math.Max(maxBranchW, MermaidLayoutEngine.MeasureText(op.Branch, options.FontSize - 0.5).Width);
            }
        }

        double leftLabelW = Math.Max(96, maxBranchW + 24);
        double startX = 24 + leftLabelW;
        double stepX = 72;
        double topY = 36 + titleReserve;
        double laneStepY = 54;
        double commitRadius = 11;

        string activeBranch = model.MainBranchName;
        int commitIndex = 0;

        int EnsureLane(string branch)
        {
            if (!branchLanes.TryGetValue(branch, out int lane))
            {
                lane = branchLanes.Count;
                branchLanes[branch] = lane;
            }

            return lane;
        }

        foreach (MermaidGitGraphOperation op in model.Operations)
        {
            if (op.Operation is "branch")
            {
                int lane = EnsureLane(op.Branch);
                if (branchHeads.TryGetValue(activeBranch, out MermaidPoint parentPt))
                {
                    double ny = topY + (lane * laneStepY);
                    var branchPt = new MermaidPoint(parentPt.X + (stepX * 0.4), ny);
                    connectors.Add(new MermaidLayoutConnector(
                        $"git_branch_{op.Branch}_{commitIndex}",
                        [parentPt, new MermaidPoint(parentPt.X, ny), branchPt],
                        MermaidEdgeLineStyle.Solid,
                        MermaidArrowHead.None,
                        MermaidArrowHead.None,
                        StrokeToken: MermaidLayoutEngine.SeriesTokens[lane % MermaidLayoutEngine.SeriesTokens.Length]));
                    branchHeads[op.Branch] = branchPt;
                }

                activeBranch = op.Branch;
                continue;
            }

            if (op.Operation is "checkout")
            {
                EnsureLane(op.Branch);
                activeBranch = op.Branch;
                continue;
            }

            if (op.Operation is "commit" or "cherry-pick")
            {
                int lane = EnsureLane(activeBranch);
                double cx = startX + (commitIndex * stepX);
                double cy = topY + (lane * laneStepY);
                var pt = new MermaidPoint(cx, cy);
                string tok = MermaidLayoutEngine.SeriesTokens[lane % MermaidLayoutEngine.SeriesTokens.Length];

                if (branchHeads.TryGetValue(activeBranch, out MermaidPoint prev))
                {
                    connectors.Add(new MermaidLayoutConnector(
                        $"git_line_{commitIndex}",
                        [prev, pt],
                        MermaidEdgeLineStyle.Solid,
                        MermaidArrowHead.None,
                        MermaidArrowHead.None,
                        StrokeToken: tok));
                }

                branchHeads[activeBranch] = pt;
                string label = op.CommitId ?? $"c{commitIndex + 1}";
                shapes.Add(new MermaidLayoutShape(
                    $"git_commit_{commitIndex}",
                    MermaidNodeShape.Circle,
                    cx - commitRadius,
                    cy - commitRadius,
                    commitRadius * 2,
                    commitRadius * 2,
                    label,
                    tok,
                    MermaidLayoutEngine.TokenBg,
                    commitRadius,
                    MermaidLayoutEngine.BuildCirclePath(cx, cy, commitRadius)));
                texts.Add(new MermaidLayoutText(label, cx, cy + commitRadius + 12, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
                if (!string.IsNullOrWhiteSpace(op.Tag))
                {
                    texts.Add(new MermaidLayoutText($"[{op.Tag}]", cx, cy - commitRadius - 10, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenAccent));
                }

                commitIndex++;
                continue;
            }

            if (op.Operation is "merge")
            {
                int targetLane = EnsureLane(activeBranch);
                int srcLane = EnsureLane(op.Branch);
                double cx = startX + (commitIndex * stepX);
                double cy = topY + (targetLane * laneStepY);
                var pt = new MermaidPoint(cx, cy);
                string tok = MermaidLayoutEngine.SeriesTokens[targetLane % MermaidLayoutEngine.SeriesTokens.Length];

                if (branchHeads.TryGetValue(activeBranch, out MermaidPoint prevActive))
                {
                    connectors.Add(new MermaidLayoutConnector($"git_mrail_{commitIndex}", [prevActive, pt], MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: tok));
                }

                if (branchHeads.TryGetValue(op.Branch, out MermaidPoint prevSrc))
                {
                    connectors.Add(new MermaidLayoutConnector(
                        $"git_merge_{commitIndex}",
                        [prevSrc, new MermaidPoint(cx, prevSrc.Y), pt],
                        MermaidEdgeLineStyle.Dotted,
                        MermaidArrowHead.None,
                        MermaidArrowHead.Arrow,
                        StrokeToken: MermaidLayoutEngine.SeriesTokens[srcLane % MermaidLayoutEngine.SeriesTokens.Length]));
                }

                branchHeads[activeBranch] = pt;
                string label = op.CommitId ?? $"m{commitIndex + 1}";
                shapes.Add(new MermaidLayoutShape(
                    $"git_commit_{commitIndex}",
                    MermaidNodeShape.DoubleCircle,
                    cx - commitRadius,
                    cy - commitRadius,
                    commitRadius * 2,
                    commitRadius * 2,
                    label,
                    tok,
                    MermaidLayoutEngine.TokenBg,
                    commitRadius,
                    MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.DoubleCircle, cx - commitRadius, cy - commitRadius, commitRadius * 2, commitRadius * 2)));
                if (!string.IsNullOrWhiteSpace(op.Tag))
                {
                    texts.Add(new MermaidLayoutText($"[{op.Tag}]", cx, cy - commitRadius - 10, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenAccent));
                }

                commitIndex++;
            }
        }

        foreach ((string branch, int lane) in branchLanes)
        {
            double ly = topY + (lane * laneStepY);
            texts.Add(new MermaidLayoutText(branch, startX - 18, ly, options.FontSize - 0.5, MermaidTextAnchor.End, true, MermaidLayoutEngine.SeriesTokens[lane % MermaidLayoutEngine.SeriesTokens.Length]));
        }

        double totalW = Math.Max(280, startX + (Math.Max(1, commitIndex) * stepX) + 32);
        double totalH = topY + (Math.Max(1, branchLanes.Count) * laneStepY) + 28;
        if (!string.IsNullOrWhiteSpace(doc.Title))
        {
            texts.Insert(0, new MermaidLayoutText(doc.Title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.GitGraph,
            Width = totalW,
            Height = totalH,
            Title = doc.Title,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutJourney(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidJourneyModel? model = doc.Journey;
        if (model is null || model.Tasks.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Journey };
        }

        string? title = model.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;
        double cardW = 148;
        double gapX = 20;
        double chartTop = 58 + titleReserve;
        double laneH = 220;

        var groups = new List<MermaidLayoutGroup>();
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        double totalW = 36 + (model.Tasks.Count * cardW) + (Math.Max(0, model.Tasks.Count - 1) * gapX) + 24;
        double totalH = chartTop + laneH + 44;

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        // 水平基準線（評分 1..5）
        double midLineY = chartTop + (laneH * 0.5);
        connectors.Add(new MermaidLayoutConnector(
            "journey_baseline",
            [new MermaidPoint(24, midLineY), new MermaidPoint(totalW - 24, midLineY)],
            MermaidEdgeLineStyle.Dotted,
            MermaidArrowHead.None,
            MermaidArrowHead.None,
            StrokeToken: MermaidLayoutEngine.TokenMuted));

        string? activeSec = null;
        int secStart = 0;
        for (int i = 0; i <= model.Tasks.Count; i++)
        {
            string? sec = i < model.Tasks.Count ? model.Tasks[i].Section : null;
            if (i == model.Tasks.Count || !string.Equals(sec, activeSec, StringComparison.Ordinal))
            {
                if (activeSec is not null && i > secStart)
                {
                    double gx = 24 + (secStart * (cardW + gapX)) - 6;
                    double gw = ((i - secStart) * cardW) + (Math.Max(0, i - secStart - 1) * gapX) + 12;
                    groups.Add(new MermaidLayoutGroup($"jsec_{secStart}", activeSec, gx, chartTop - 26, gw, laneH + 34, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 8));
                }

                activeSec = sec;
                secStart = i;
            }
        }

        var pathPoints = new List<MermaidPoint>(model.Tasks.Count);
        for (int i = 0; i < model.Tasks.Count; i++)
        {
            MermaidJourneyTask t = model.Tasks[i];
            double x = 24 + (i * (cardW + gapX));
            double cx = x + (cardW * 0.5);
            double norm = (5 - Math.Clamp(t.Score, 1, 5)) / 4.0;
            double cy = chartTop + 26 + (norm * (laneH - 64));
            double boxH = 40;
            double by = cy - (boxH * 0.5);
            string tok = MermaidLayoutEngine.SeriesTokens[Math.Clamp(t.Score - 1, 0, 4)];

            pathPoints.Add(new MermaidPoint(cx, cy));
            shapes.Add(new MermaidLayoutShape(
                $"journey_task_{i}",
                MermaidNodeShape.RoundedRectangle,
                x,
                by,
                cardW,
                boxH,
                t.Label,
                MermaidLayoutEngine.TokenNodeBg,
                tok,
                6,
                MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.RoundedRectangle, x, by, cardW, boxH, 6)));
            texts.Add(new MermaidLayoutText($"{t.Label} ({t.Score}/5)", cx, cy, Math.Max(11, options.FontSize - 1), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
        }

        if (pathPoints.Count >= 2)
        {
            connectors.Insert(1, new MermaidLayoutConnector(
                "journey_trend",
                pathPoints,
                MermaidEdgeLineStyle.Solid,
                MermaidArrowHead.None,
                MermaidArrowHead.Arrow,
                StrokeToken: MermaidLayoutEngine.TokenAccent));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Journey,
            Width = totalW,
            Height = totalH,
            Title = title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutQuadrant(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidQuadrantModel? model = doc.Quadrant;
        if (model is null)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.QuadrantChart };
        }

        string? title = model.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;
        double yLabelFont = Math.Max(10, options.FontSize - 1);
        double maxYAxisLabelW = Math.Max(
            MermaidLayoutEngine.MeasureText(model.YAxisTop, yLabelFont).Width,
            MermaidLayoutEngine.MeasureText(model.YAxisBottom, yLabelFont).Width);
        double plotX = Math.Max(56, maxYAxisLabelW + 20);
        double plotY = 38 + titleReserve;
        double plotSize = 340;
        double half = plotSize * 0.5;
        double totalW = plotX + plotSize + 44;
        double totalH = plotY + plotSize + 52;

        var groups = new List<MermaidLayoutGroup>
        {
            new("q2", model.Quadrant2Label ?? "Q2", plotX, plotY, half, half, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 4),
            new("q1", model.Quadrant1Label ?? "Q1", plotX + half, plotY, half, half, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 4),
            new("q3", model.Quadrant3Label ?? "Q3", plotX, plotY + half, half, half, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 4),
            new("q4", model.Quadrant4Label ?? "Q4", plotX + half, plotY + half, half, half, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 4)
        };

        var connectors = new List<MermaidLayoutConnector>
        {
            new("q_x_axis", [new MermaidPoint(plotX, plotY + half), new MermaidPoint(plotX + plotSize, plotY + half)], MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: MermaidLayoutEngine.TokenMuted),
            new("q_y_axis", [new MermaidPoint(plotX + half, plotY + plotSize), new MermaidPoint(plotX + half, plotY)], MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: MermaidLayoutEngine.TokenMuted)
        };

        var shapes = new List<MermaidLayoutShape>();
        var texts = new List<MermaidLayoutText>();

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        if (!string.IsNullOrWhiteSpace(model.XAxisLeft))
        {
            texts.Add(new MermaidLayoutText(model.XAxisLeft, plotX, plotY + plotSize + 20, options.FontSize - 1, MermaidTextAnchor.Start, false, MermaidLayoutEngine.TokenMuted));
        }

        if (!string.IsNullOrWhiteSpace(model.XAxisRight))
        {
            texts.Add(new MermaidLayoutText(model.XAxisRight, plotX + plotSize, plotY + plotSize + 20, options.FontSize - 1, MermaidTextAnchor.End, false, MermaidLayoutEngine.TokenMuted));
        }

        if (!string.IsNullOrWhiteSpace(model.YAxisTop))
        {
            texts.Add(new MermaidLayoutText(model.YAxisTop, plotX - 8, plotY + 14, options.FontSize - 1, MermaidTextAnchor.End, false, MermaidLayoutEngine.TokenMuted));
        }

        if (!string.IsNullOrWhiteSpace(model.YAxisBottom))
        {
            texts.Add(new MermaidLayoutText(model.YAxisBottom, plotX - 8, plotY + plotSize - 8, options.FontSize - 1, MermaidTextAnchor.End, false, MermaidLayoutEngine.TokenMuted));
        }

        for (int i = 0; i < model.Points.Count; i++)
        {
            MermaidQuadrantPoint pt = model.Points[i];
            double px = plotX + (pt.X * plotSize);
            double py = plotY + ((1.0 - pt.Y) * plotSize);
            double r = 7;
            string tok = MermaidLayoutEngine.SeriesTokens[i % MermaidLayoutEngine.SeriesTokens.Length];

            shapes.Add(new MermaidLayoutShape(
                $"q_pt_{i}",
                MermaidNodeShape.Circle,
                px - r,
                py - r,
                r * 2,
                r * 2,
                pt.Label,
                tok,
                MermaidLayoutEngine.TokenBg,
                r,
                MermaidLayoutEngine.BuildCirclePath(px, py, r)));
            texts.Add(new MermaidLayoutText(pt.Label, px, py - 14, Math.Max(10.5, options.FontSize - 1.5), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.QuadrantChart,
            Width = totalW,
            Height = totalH,
            Title = title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutXyChart(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidXyChartModel? model = doc.XyChart;
        if (model is null || (model.XAxisLabels.Count == 0 && model.Series.Count == 0))
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.XyChart };
        }

        string? title = model.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;

        int categoryCount = Math.Max(model.XAxisLabels.Count, model.Series.Count > 0 ? model.Series.Max(s => s.Values.Count) : 1);
        double dataMin = model.Series.SelectMany(s => s.Values).Where(double.IsFinite).DefaultIfEmpty(0).Min();
        double dataMax = model.Series.SelectMany(s => s.Values).Where(double.IsFinite).DefaultIfEmpty(10).Max();
        double minVal = model.YAxisMin is double ym && double.IsFinite(ym) ? ym : Math.Min(0, dataMin);
        double maxVal = model.YAxisMax is double yx && double.IsFinite(yx) ? yx : Math.Max(1, dataMax);
        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal) || maxVal <= minVal)
        {
            minVal = double.IsFinite(minVal) ? minVal : 0;
            maxVal = minVal + 1;
        }

        double valueSpan = maxVal - minVal;
        if (!double.IsFinite(valueSpan) || valueSpan <= 0)
        {
            minVal = 0;
            maxVal = 1;
            valueSpan = 1;
        }

        double plotX = 72;
        double plotY = 30 + titleReserve;
        double plotW = Math.Max(280, Math.Min(options.MaxCanvasWidth - plotX - 32, categoryCount * 84));
        double plotH = 220;
        double totalW = plotX + plotW + 32;
        double totalH = plotY + plotH + 48;

        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        // 座標軸
        connectors.Add(new MermaidLayoutConnector("xy_y_axis", [new MermaidPoint(plotX, plotY), new MermaidPoint(plotX, plotY + plotH)], MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: MermaidLayoutEngine.TokenMuted));
        connectors.Add(new MermaidLayoutConnector("xy_x_axis", [new MermaidPoint(plotX, plotY + plotH), new MermaidPoint(plotX + plotW, plotY + plotH)], MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: MermaidLayoutEngine.TokenMuted));

        // Y 軸刻度
        for (int t = 0; t <= 4; t++)
        {
            double frac = t / 4.0;
            double gy = plotY + plotH - (frac * plotH);
            double v = minVal + (frac * valueSpan);
            if (t > 0)
            {
                connectors.Add(new MermaidLayoutConnector($"xy_grid_{t}", [new MermaidPoint(plotX, gy), new MermaidPoint(plotX + plotW, gy)], MermaidEdgeLineStyle.Dotted, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: MermaidLayoutEngine.TokenGroupBorder));
            }

            texts.Add(new MermaidLayoutText(v.ToString("0.##", CultureInfo.InvariantCulture), plotX - 8, gy, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.End, false, MermaidLayoutEngine.TokenMuted));
        }

        double slotW = plotW / Math.Max(1, categoryCount);
        for (int c = 0; c < categoryCount; c++)
        {
            string cat = c < model.XAxisLabels.Count ? model.XAxisLabels[c] : (c + 1).ToString(CultureInfo.InvariantCulture);
            double cx = plotX + ((c + 0.5) * slotW);
            texts.Add(new MermaidLayoutText(cat, cx, plotY + plotH + 18, options.FontSize - 1, MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
        }

        for (int s = 0; s < model.Series.Count; s++)
        {
            MermaidXyChartSeries series = model.Series[s];
            string tok = MermaidLayoutEngine.SeriesTokens[s % MermaidLayoutEngine.SeriesTokens.Length];
            bool isLine = series.SeriesType.Equals("line", StringComparison.OrdinalIgnoreCase);

            var linePts = new List<MermaidPoint>(series.Values.Count);
            for (int i = 0; i < series.Values.Count; i++)
            {
                double norm = (series.Values[i] - minVal) / valueSpan;
                if (!double.IsFinite(norm)) norm = 0;
                double cx = plotX + ((i + 0.5) * slotW);
                double py = plotY + plotH - (Math.Clamp(norm, 0, 1) * plotH);

                if (isLine)
                {
                    linePts.Add(new MermaidPoint(cx, py));
                    double r = 4.5;
                    shapes.Add(new MermaidLayoutShape(
                        $"xy_pt_{s}_{i}",
                        MermaidNodeShape.Circle,
                        cx - r,
                        py - r,
                        r * 2,
                        r * 2,
                        null,
                        tok,
                        MermaidLayoutEngine.TokenBg,
                        r,
                        MermaidLayoutEngine.BuildCirclePath(cx, py, r)));
                }
                else
                {
                    double barW = Math.Max(12, slotW * 0.48);
                    double barX = cx - (barW * 0.5);
                    double barH = Math.Max(2, (plotY + plotH) - py);
                    shapes.Add(new MermaidLayoutShape(
                        $"xy_bar_{s}_{i}",
                        MermaidNodeShape.RoundedRectangle,
                        barX,
                        py,
                        barW,
                        barH,
                        null,
                        tok,
                        MermaidLayoutEngine.TokenBg,
                        4,
                        MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.RoundedRectangle, barX, py, barW, barH, 4)));
                }
            }

            if (isLine && linePts.Count >= 2)
            {
                connectors.Add(new MermaidLayoutConnector($"xy_line_{s}", linePts, MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.None, StrokeToken: tok));
            }
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.XyChart,
            Width = totalW,
            Height = totalH,
            Title = title,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }
}
