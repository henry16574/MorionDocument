using Morion.Document.Markdown.Core.Contracts;

namespace Morion.Document.Markdown.Core.Mermaid.Layout;

/// <summary>
/// 針對 <c>Flowchart</c>、<c>State</c>、<c>Class</c> 與 <c>EntityRelationship</c> 執行 Sugiyama 分層有向無環圖排版。
/// </summary>
internal static class MermaidGraphLayoutEngine
{
    private sealed class NodeLayoutInfo
    {
        public required MermaidNode Node { get; init; }
        public required int OriginalIndex { get; init; }
        public double Width { get; set; }
        public double Height { get; set; }
        public int Layer { get; set; }
        public double CenterX { get; set; }
        public double CenterY { get; set; }
    }

    public static MermaidLayoutDiagram LayoutGraph(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        var nodeMap = new Dictionary<string, NodeLayoutInfo>(StringComparer.Ordinal);
        var orderedNodes = new List<NodeLayoutInfo>();

        foreach (MermaidNode node in doc.Nodes)
        {
            if (!nodeMap.ContainsKey(node.Id))
            {
                var info = new NodeLayoutInfo { Node = node, OriginalIndex = orderedNodes.Count };
                nodeMap[node.Id] = info;
                orderedNodes.Add(info);
            }
        }

        foreach (MermaidEdge edge in doc.Edges)
        {
            if (!nodeMap.ContainsKey(edge.FromId))
            {
                var synth = new MermaidNode(edge.FromId, edge.FromId);
                var info = new NodeLayoutInfo { Node = synth, OriginalIndex = orderedNodes.Count };
                nodeMap[edge.FromId] = info;
                orderedNodes.Add(info);
            }

            if (!nodeMap.ContainsKey(edge.ToId))
            {
                var synth = new MermaidNode(edge.ToId, edge.ToId);
                var info = new NodeLayoutInfo { Node = synth, OriginalIndex = orderedNodes.Count };
                nodeMap[edge.ToId] = info;
                orderedNodes.Add(info);
            }
        }

        if (orderedNodes.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = doc.Kind };
        }

        bool isHorizontal = doc.Direction is MermaidDirection.LeftToRight or MermaidDirection.RightToLeft;
        foreach (NodeLayoutInfo info in orderedNodes)
        {
            MeasureNodeSize(info, doc.Kind, isHorizontal, options);
        }

        // 1. 偵測並暫時反轉循環邊（Cycle Breaking）
        List<(int From, int To)> dagEdges = BreakCycles(orderedNodes, nodeMap, doc.Edges);

        // 2. 最長路徑分層（Layer Assignment）
        AssignLayers(orderedNodes, dagEdges);

        // 3. 層內重心排序減少交錯（Barycenter Crossing Minimization）
        List<List<NodeLayoutInfo>> layers = OrderNodesInLayers(orderedNodes, dagEdges, doc.Subgraphs);

        // 4. 依流向配置節點中心座標
        AssignCoordinates(layers, doc.Direction, options);

        // 5. 計算子圖邊界框並微調位置
        List<MermaidLayoutGroup> groups = BuildSubgraphGroups(doc.Subgraphs, nodeMap, options);

        // 6. 統一平移至正座標畫布（保留標題與邊距）
        double titleReserve = string.IsNullOrWhiteSpace(doc.Title) ? 0 : 34;
        NormalizePositions(orderedNodes, groups, titleReserve, out double width, out double height);

        // 7. 建置 Shapes、Texts 與 Connectors
        var shapes = new List<MermaidLayoutShape>(orderedNodes.Count);
        var texts = new List<MermaidLayoutText>();
        var connectors = new List<MermaidLayoutConnector>(doc.Edges.Count);

        if (!string.IsNullOrWhiteSpace(doc.Title))
        {
            texts.Add(new MermaidLayoutText(doc.Title, width * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        foreach (NodeLayoutInfo info in orderedNodes)
        {
            double x = info.CenterX - (info.Width * 0.5);
            double y = info.CenterY - (info.Height * 0.5);
            double cornerRadius = info.Node.Shape switch
            {
                MermaidNodeShape.Stadium => info.Height * 0.5,
                MermaidNodeShape.RoundedRectangle => 8,
                MermaidNodeShape.Rectangle => 4,
                _ => 6
            };

            var polyPoints = new List<MermaidPoint>();
            string pathData = MermaidLayoutEngine.BuildShapePathData(info.Node.Shape, x, y, info.Width, info.Height, cornerRadius, polyPoints);
            string fillToken = info.Node.Shape switch
            {
                MermaidNodeShape.StartState or MermaidNodeShape.ForkJoin => MermaidLayoutEngine.TokenText,
                MermaidNodeShape.EndState => MermaidLayoutEngine.TokenBg,
                _ => MermaidLayoutEngine.TokenNodeBg
            };

            shapes.Add(new MermaidLayoutShape(
                info.Node.Id,
                info.Node.Shape,
                x,
                y,
                info.Width,
                info.Height,
                info.Node.Label,
                fillToken,
                MermaidLayoutEngine.TokenNodeBorder,
                cornerRadius,
                pathData,
                polyPoints.Count > 0 ? polyPoints : null));

            EmitNodeTexts(info, x, y, options, texts, connectors);
        }

        BuildConnectors(doc.Edges, nodeMap, options, connectors, texts);

        // 納入自迴圈、多邊偏移與連線標籤尺寸，避免超出 viewBox 邊界。
        EnsureConnectorBounds(groups, shapes, connectors, texts, ref width, ref height);

        return new MermaidLayoutDiagram
        {
            Kind = doc.Kind,
            Width = Math.Max(120, width),
            Height = Math.Max(80, height),
            Title = doc.Title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    private static void EnsureConnectorBounds(
        List<MermaidLayoutGroup> groups,
        List<MermaidLayoutShape> shapes,
        List<MermaidLayoutConnector> connectors,
        List<MermaidLayoutText> texts,
        ref double width,
        ref double height)
    {
        double minX = 0;
        double minY = 0;
        double maxX = width;
        double maxY = height;

        for (int i = 0; i < connectors.Count; i++)
        {
            MermaidLayoutConnector conn = connectors[i];
            for (int p = 0; p < conn.Points.Count; p++)
            {
                MermaidPoint pt = conn.Points[p];
                if (pt.X - 10 < minX) minX = pt.X - 10;
                if (pt.Y - 10 < minY) minY = pt.Y - 10;
                if (pt.X + 12 > maxX) maxX = pt.X + 12;
                if (pt.Y + 12 > maxY) maxY = pt.Y + 12;
            }

            if (!string.IsNullOrWhiteSpace(conn.Label) && conn.LabelPosition is MermaidPoint lp)
            {
                (double lw, double lh) = MermaidLayoutEngine.MeasureText(conn.Label, 11.5);
                double halfW = (lw * 0.5) + 10;
                double halfH = (lh * 0.5) + 6;
                if (lp.X - halfW < minX) minX = lp.X - halfW;
                if (lp.Y - halfH < minY) minY = lp.Y - halfH;
                if (lp.X + halfW > maxX) maxX = lp.X + halfW;
                if (lp.Y + halfH > maxY) maxY = lp.Y + halfH;
            }
        }

        double shiftX = minX < 0 ? -minX + 12 : 0;
        double shiftY = minY < 0 ? -minY + 12 : 0;
        if (shiftX > 0 || shiftY > 0)
        {
            for (int i = 0; i < groups.Count; i++)
            {
                groups[i] = groups[i] with { X = groups[i].X + shiftX, Y = groups[i].Y + shiftY };
            }

            for (int i = 0; i < shapes.Count; i++)
            {
                MermaidLayoutShape s = shapes[i];
                double nx = s.X + shiftX;
                double ny = s.Y + shiftY;
                var pts = new List<MermaidPoint>();
                string path = MermaidLayoutEngine.BuildShapePathData(s.Shape, nx, ny, s.Width, s.Height, s.CornerRadius, pts);
                shapes[i] = s with { X = nx, Y = ny, PathData = path, Points = pts.Count > 0 ? pts : null };
            }

            for (int i = 0; i < connectors.Count; i++)
            {
                MermaidLayoutConnector c = connectors[i];
                var shiftedPts = new List<MermaidPoint>(c.Points.Count);
                for (int p = 0; p < c.Points.Count; p++)
                {
                    shiftedPts.Add(new MermaidPoint(c.Points[p].X + shiftX, c.Points[p].Y + shiftY));
                }

                MermaidPoint? shiftedLp = c.LabelPosition is MermaidPoint lp
                    ? new MermaidPoint(lp.X + shiftX, lp.Y + shiftY)
                    : null;
                connectors[i] = c with { Points = shiftedPts, LabelPosition = shiftedLp };
            }

            for (int i = 0; i < texts.Count; i++)
            {
                texts[i] = texts[i] with { X = texts[i].X + shiftX, Y = texts[i].Y + shiftY };
            }
        }

        width = Math.Max(width + shiftX, maxX + shiftX);
        height = Math.Max(height + shiftY, maxY + shiftY);
    }

    private static void MeasureNodeSize(
        NodeLayoutInfo info,
        MermaidDiagramKind kind,
        bool isHorizontal,
        MermaidLayoutOptions options)
    {
        MermaidNode node = info.Node;
        if (node.Shape is MermaidNodeShape.StartState or MermaidNodeShape.EndState)
        {
            info.Width = 22;
            info.Height = 22;
            return;
        }

        if (node.Shape == MermaidNodeShape.ForkJoin)
        {
            info.Width = isHorizontal ? 10 : 108;
            info.Height = isHorizontal ? 108 : 10;
            return;
        }

        (double labelW, double labelH) = MermaidLayoutEngine.MeasureText(node.Label, options.FontSize);
        double minW = Math.Max(68, labelW + (options.NodePaddingX * 2));
        double minH = Math.Max(38, labelH + (options.NodePaddingY * 2));

        if ((kind is MermaidDiagramKind.Class or MermaidDiagramKind.EntityRelationship) &&
            node.SecondaryLines is { Count: > 0 } members)
        {
            double memberFont = Math.Max(10, options.FontSize - 1.5);
            double maxMemberW = 0;
            foreach (string line in members)
            {
                (double mw, _) = MermaidLayoutEngine.MeasureText(line, memberFont);
                if (mw > maxMemberW) maxMemberW = mw;
            }

            minW = Math.Max(minW, maxMemberW + (options.NodePaddingX * 2));
            double headerH = Math.Max(30, labelH + 12);
            double bodyH = (members.Count * memberFont * 1.45) + 14;
            info.Width = minW;
            info.Height = headerH + bodyH;
            return;
        }

        switch (node.Shape)
        {
            case MermaidNodeShape.Diamond:
                info.Width = Math.Max(minW * 1.38, 92);
                info.Height = Math.Max(minH * 1.52, 62);
                break;

            case MermaidNodeShape.Circle:
            case MermaidNodeShape.DoubleCircle:
            {
                double diameter = Math.Max(minW, minH) + 12;
                info.Width = diameter;
                info.Height = diameter;
                break;
            }

            case MermaidNodeShape.Hexagon:
            case MermaidNodeShape.Parallelogram:
            case MermaidNodeShape.ParallelogramAlt:
            case MermaidNodeShape.Trapezoid:
            case MermaidNodeShape.TrapezoidAlt:
            case MermaidNodeShape.Asymmetric:
                info.Width = minW + 24;
                info.Height = minH;
                break;

            case MermaidNodeShape.Cylinder:
                info.Width = minW + 8;
                info.Height = minH + 14;
                break;

            case MermaidNodeShape.Subroutine:
                info.Width = minW + 18;
                info.Height = minH;
                break;

            default:
                info.Width = minW;
                info.Height = minH;
                break;
        }
    }

    private static List<(int From, int To)> BreakCycles(
        List<NodeLayoutInfo> nodes,
        Dictionary<string, NodeLayoutInfo> nodeMap,
        IReadOnlyList<MermaidEdge> edges)
    {
        var adj = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) adj[i] = [];

        var rawEdges = new List<(int From, int To)>(edges.Count);
        foreach (MermaidEdge edge in edges)
        {
            int u = nodeMap[edge.FromId].OriginalIndex;
            int v = nodeMap[edge.ToId].OriginalIndex;
            if (u == v) continue;
            adj[u].Add(v);
            rawEdges.Add((u, v));
        }

        int[] state = new int[nodes.Count];
        var backEdges = new HashSet<(int From, int To)>();
        var stack = new Stack<(int Node, int EdgeIndex)>();

        for (int i = 0; i < nodes.Count; i++)
        {
            if (state[i] != 0)
            {
                continue;
            }

            state[i] = 1;
            stack.Push((i, 0));
            while (stack.Count > 0)
            {
                (int u, int edgeIdx) = stack.Pop();
                List<int> neighbors = adj[u];
                if (edgeIdx < neighbors.Count)
                {
                    stack.Push((u, edgeIdx + 1));
                    int v = neighbors[edgeIdx];
                    if (state[v] == 1)
                    {
                        backEdges.Add((u, v));
                    }
                    else if (state[v] == 0)
                    {
                        state[v] = 1;
                        stack.Push((v, 0));
                    }
                }
                else
                {
                    state[u] = 2;
                }
            }
        }

        var dag = new List<(int From, int To)>(rawEdges.Count);
        foreach ((int u, int v) in rawEdges)
        {
            dag.Add(backEdges.Contains((u, v)) ? (v, u) : (u, v));
        }

        return dag;
    }

    private static void AssignLayers(List<NodeLayoutInfo> nodes, List<(int From, int To)> dagEdges)
    {
        int n = nodes.Count;
        var indegree = new int[n];
        var adj = new List<int>[n];
        for (int i = 0; i < n; i++) adj[i] = [];

        foreach ((int u, int v) in dagEdges)
        {
            adj[u].Add(v);
            indegree[v]++;
        }

        var queue = new Queue<int>();
        for (int i = 0; i < n; i++)
        {
            if (indegree[i] == 0) queue.Enqueue(i);
        }

        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            foreach (int v in adj[u])
            {
                if (nodes[v].Layer < nodes[u].Layer + 1)
                {
                    nodes[v].Layer = nodes[u].Layer + 1;
                }

                indegree[v]--;
                if (indegree[v] == 0)
                {
                    queue.Enqueue(v);
                }
            }
        }
    }

    private static List<List<NodeLayoutInfo>> OrderNodesInLayers(
        List<NodeLayoutInfo> nodes,
        List<(int From, int To)> dagEdges,
        IReadOnlyList<MermaidSubgraph> subgraphs)
    {
        int maxLayer = nodes.Max(x => x.Layer);
        var layers = new List<List<NodeLayoutInfo>>(maxLayer + 1);
        for (int l = 0; l <= maxLayer; l++) layers.Add([]);

        var subgraphRank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < subgraphs.Count; i++)
        {
            subgraphRank[subgraphs[i].Id] = i + 1;
        }

        foreach (NodeLayoutInfo node in nodes)
        {
            layers[node.Layer].Add(node);
        }

        var parents = new List<int>[nodes.Count];
        var children = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            parents[i] = [];
            children[i] = [];
        }

        foreach ((int u, int v) in dagEdges)
        {
            children[u].Add(v);
            parents[v].Add(u);
        }

        var orderInLayer = new int[nodes.Count];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int l = 0; l < layers.Count; l++)
            {
                for (int idx = 0; idx < layers[l].Count; idx++)
                {
                    orderInLayer[layers[l][idx].OriginalIndex] = idx;
                }
            }

            for (int l = 1; l < layers.Count; l++)
            {
                layers[l].Sort((a, b) => CompareBarycenter(a, b, parents, orderInLayer, subgraphRank));
            }

            for (int l = layers.Count - 2; l >= 0; l--)
            {
                layers[l].Sort((a, b) => CompareBarycenter(a, b, children, orderInLayer, subgraphRank));
            }
        }

        return layers;
    }

    private static int CompareBarycenter(
        NodeLayoutInfo a,
        NodeLayoutInfo b,
        List<int>[] neighbors,
        int[] orderInLayer,
        Dictionary<string, int> subgraphRank)
    {
        int sgA = a.Node.SubgraphId is not null && subgraphRank.TryGetValue(a.Node.SubgraphId, out int ra) ? ra : 0;
        int sgB = b.Node.SubgraphId is not null && subgraphRank.TryGetValue(b.Node.SubgraphId, out int rb) ? rb : 0;
        if (sgA != sgB)
        {
            return sgA.CompareTo(sgB);
        }

        double avgA = ComputeAvg(neighbors[a.OriginalIndex], orderInLayer);
        double avgB = ComputeAvg(neighbors[b.OriginalIndex], orderInLayer);
        int cmp = avgA.CompareTo(avgB);
        return cmp != 0 ? cmp : a.OriginalIndex.CompareTo(b.OriginalIndex);

        static double ComputeAvg(List<int> list, int[] pos)
        {
            if (list.Count == 0) return double.MaxValue * 0.5;
            double sum = 0;
            foreach (int n in list) sum += pos[n];
            return sum / list.Count;
        }
    }

    private static void AssignCoordinates(
        List<List<NodeLayoutInfo>> layers,
        MermaidDirection direction,
        MermaidLayoutOptions options)
    {
        bool horizontalFlow = direction is MermaidDirection.LeftToRight or MermaidDirection.RightToLeft;
        bool reverseFlow = direction is MermaidDirection.BottomToTop or MermaidDirection.RightToLeft;

        double primaryCursor = 0;
        double[] layerOffsets = new double[layers.Count];
        double[] layerThickness = new double[layers.Count];

        for (int l = 0; l < layers.Count; l++)
        {
            int actualLayer = reverseFlow ? layers.Count - 1 - l : l;
            List<NodeLayoutInfo> layer = layers[actualLayer];
            double maxThick = 0;
            foreach (NodeLayoutInfo n in layer)
            {
                double thick = horizontalFlow ? n.Width : n.Height;
                if (thick > maxThick) maxThick = thick;
            }

            layerThickness[actualLayer] = maxThick;
            layerOffsets[actualLayer] = primaryCursor + (maxThick * 0.5);
            primaryCursor += maxThick + (horizontalFlow ? options.HorizontalGap : options.VerticalGap);
        }

        for (int l = 0; l < layers.Count; l++)
        {
            List<NodeLayoutInfo> layer = layers[l];
            double totalBreadth = 0;
            for (int i = 0; i < layer.Count; i++)
            {
                totalBreadth += horizontalFlow ? layer[i].Height : layer[i].Width;
                if (i > 0)
                {
                    bool crossSubgraph = !string.Equals(layer[i - 1].Node.SubgraphId, layer[i].Node.SubgraphId, StringComparison.Ordinal);
                    totalBreadth += (horizontalFlow ? options.VerticalGap : options.HorizontalGap) + (crossSubgraph ? 18 : 0);
                }
            }

            double breadthCursor = -totalBreadth * 0.5;
            for (int i = 0; i < layer.Count; i++)
            {
                NodeLayoutInfo n = layer[i];
                double span = horizontalFlow ? n.Height : n.Width;
                double centerBreadth = breadthCursor + (span * 0.5);

                if (horizontalFlow)
                {
                    n.CenterX = layerOffsets[l];
                    n.CenterY = centerBreadth;
                }
                else
                {
                    n.CenterX = centerBreadth;
                    n.CenterY = layerOffsets[l];
                }

                breadthCursor += span;
                if (i + 1 < layer.Count)
                {
                    bool crossSubgraph = !string.Equals(n.Node.SubgraphId, layer[i + 1].Node.SubgraphId, StringComparison.Ordinal);
                    breadthCursor += (horizontalFlow ? options.VerticalGap : options.HorizontalGap) + (crossSubgraph ? 18 : 0);
                }
            }
        }
    }

    private static List<MermaidLayoutGroup> BuildSubgraphGroups(
        IReadOnlyList<MermaidSubgraph> subgraphs,
        Dictionary<string, NodeLayoutInfo> nodeMap,
        MermaidLayoutOptions options)
    {
        if (subgraphs.Count == 0)
        {
            return [];
        }

        var boundsById = new Dictionary<string, (double MinX, double MinY, double MaxX, double MaxY)>(StringComparer.Ordinal);
        var childrenMap = new Dictionary<string, List<MermaidSubgraph>>(StringComparer.Ordinal);

        foreach (MermaidSubgraph sg in subgraphs)
        {
            if (sg.ParentSubgraphId is not null)
            {
                if (!childrenMap.TryGetValue(sg.ParentSubgraphId, out List<MermaidSubgraph>? children))
                {
                    children = [];
                    childrenMap[sg.ParentSubgraphId] = children;
                }

                children.Add(sg);
            }
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        void ComputeBounds(MermaidSubgraph sg)
        {
            if (boundsById.ContainsKey(sg.Id) || !visiting.Add(sg.Id)) return;

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            foreach (string nodeId in sg.NodeIds)
            {
                if (nodeMap.TryGetValue(nodeId, out NodeLayoutInfo? node))
                {
                    minX = Math.Min(minX, node.CenterX - (node.Width * 0.5));
                    minY = Math.Min(minY, node.CenterY - (node.Height * 0.5));
                    maxX = Math.Max(maxX, node.CenterX + (node.Width * 0.5));
                    maxY = Math.Max(maxY, node.CenterY + (node.Height * 0.5));
                }
            }

            if (childrenMap.TryGetValue(sg.Id, out List<MermaidSubgraph>? nested))
            {
                foreach (MermaidSubgraph child in nested)
                {
                    ComputeBounds(child);
                    if (boundsById.TryGetValue(child.Id, out var cb))
                    {
                        minX = Math.Min(minX, cb.MinX);
                        minY = Math.Min(minY, cb.MinY);
                        maxX = Math.Max(maxX, cb.MaxX);
                        maxY = Math.Max(maxY, cb.MaxY);
                    }
                }
            }

            if (double.IsInfinity(minX))
            {
                minX = 0; minY = 0; maxX = 120; maxY = 60;
            }

            (double titleW, _) = MermaidLayoutEngine.MeasureText(sg.Title, options.FontSize);
            double pad = 16;
            double titleTop = 28;
            double curW = (maxX - minX) + (pad * 2);
            double extraW = Math.Max(0, (titleW + 24) - curW);

            boundsById[sg.Id] = (minX - pad - (extraW * 0.5), minY - pad - titleTop, maxX + pad + (extraW * 0.5), maxY + pad);
            visiting.Remove(sg.Id);
        }

        foreach (MermaidSubgraph sg in subgraphs)
        {
            ComputeBounds(sg);
        }

        var result = new List<MermaidLayoutGroup>(subgraphs.Count);
        foreach (MermaidSubgraph sg in subgraphs)
        {
            var b = boundsById[sg.Id];
            result.Add(new MermaidLayoutGroup(
                sg.Id,
                sg.Title,
                b.MinX,
                b.MinY,
                Math.Max(40, b.MaxX - b.MinX),
                Math.Max(40, b.MaxY - b.MinY),
                MermaidLayoutEngine.TokenGroupBg,
                MermaidLayoutEngine.TokenGroupBorder,
                8));
        }

        return result;
    }

    private static void NormalizePositions(
        List<NodeLayoutInfo> nodes,
        List<MermaidLayoutGroup> groups,
        double titleReserve,
        out double totalWidth,
        out double totalHeight)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        foreach (NodeLayoutInfo n in nodes)
        {
            minX = Math.Min(minX, n.CenterX - (n.Width * 0.5));
            minY = Math.Min(minY, n.CenterY - (n.Height * 0.5));
            maxX = Math.Max(maxX, n.CenterX + (n.Width * 0.5));
            maxY = Math.Max(maxY, n.CenterY + (n.Height * 0.5));
        }

        foreach (MermaidLayoutGroup g in groups)
        {
            minX = Math.Min(minX, g.X);
            minY = Math.Min(minY, g.Y);
            maxX = Math.Max(maxX, g.X + g.Width);
            maxY = Math.Max(maxY, g.Y + g.Height);
        }

        const double margin = 24;
        double shiftX = margin - minX;
        double shiftY = margin + titleReserve - minY;

        foreach (NodeLayoutInfo n in nodes)
        {
            n.CenterX += shiftX;
            n.CenterY += shiftY;
        }

        for (int i = 0; i < groups.Count; i++)
        {
            groups[i] = groups[i] with { X = groups[i].X + shiftX, Y = groups[i].Y + shiftY };
        }

        totalWidth = (maxX - minX) + (margin * 2);
        totalHeight = (maxY - minY) + (margin * 2) + titleReserve;
    }

    private static void EmitNodeTexts(
        NodeLayoutInfo info,
        double x,
        double y,
        MermaidLayoutOptions options,
        List<MermaidLayoutText> texts,
        List<MermaidLayoutConnector> connectors)
    {
        if (info.Node.Shape is MermaidNodeShape.StartState or MermaidNodeShape.EndState or MermaidNodeShape.ForkJoin)
        {
            return;
        }

        if (info.Node.SecondaryLines is { Count: > 0 } members)
        {
            (_, double labelH) = MermaidLayoutEngine.MeasureText(info.Node.Label, options.FontSize);
            double headerH = Math.Max(30, labelH + 12);
            texts.Add(new MermaidLayoutText(info.Node.Label, info.CenterX, y + (headerH * 0.5), options.FontSize, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));

            double dividerY = y + headerH;
            connectors.Add(new MermaidLayoutConnector(
                $"divider_{info.Node.Id}",
                [new MermaidPoint(x, dividerY), new MermaidPoint(x + info.Width, dividerY)],
                MermaidEdgeLineStyle.Solid,
                MermaidArrowHead.None,
                MermaidArrowHead.None,
                StrokeToken: MermaidLayoutEngine.TokenNodeBorder));

            double memberFont = Math.Max(10, options.FontSize - 1.5);
            double lineStep = memberFont * 1.45;
            double cursorY = dividerY + 8 + (memberFont * 0.65);
            foreach (string member in members)
            {
                texts.Add(new MermaidLayoutText(member, x + options.NodePaddingX, cursorY, memberFont, MermaidTextAnchor.Start, false, MermaidLayoutEngine.TokenText));
                cursorY += lineStep;
            }

            return;
        }

        if (!string.IsNullOrEmpty(info.Node.Label))
        {
            double textY = info.Node.Shape == MermaidNodeShape.Cylinder ? info.CenterY + 3 : info.CenterY;
            texts.Add(new MermaidLayoutText(info.Node.Label, info.CenterX, textY, options.FontSize, MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenText));
        }
    }

    private static void BuildConnectors(
        IReadOnlyList<MermaidEdge> edges,
        Dictionary<string, NodeLayoutInfo> nodeMap,
        MermaidLayoutOptions options,
        List<MermaidLayoutConnector> connectors,
        List<MermaidLayoutText> texts)
    {
        var pairCounts = new Dictionary<(string, string), int>();

        for (int i = 0; i < edges.Count; i++)
        {
            MermaidEdge edge = edges[i];
            NodeLayoutInfo from = nodeMap[edge.FromId];
            NodeLayoutInfo to = nodeMap[edge.ToId];
            string edgeId = $"edge_{i}_{edge.FromId}_{edge.ToId}";

            if (string.Equals(edge.FromId, edge.ToId, StringComparison.Ordinal))
            {
                double rx = from.CenterX + (from.Width * 0.5);
                double ty = from.CenterY - (from.Height * 0.25);
                double by = from.CenterY + (from.Height * 0.25);
                double loopOut = 30;
                MermaidPoint[] pts =
                [
                    new(rx, ty),
                    new(rx + loopOut, ty),
                    new(rx + loopOut, by),
                    new(rx, by)
                ];
                MermaidPoint labelPos = new(rx + loopOut + 6, from.CenterY);
                connectors.Add(new MermaidLayoutConnector(edgeId, pts, edge.LineStyle, edge.SourceArrow, edge.TargetArrow, edge.Label, labelPos, MermaidLayoutEngine.TokenEdge));
                continue;
            }

            (string A, string B) pairKey = string.CompareOrdinal(edge.FromId, edge.ToId) <= 0
                ? (edge.FromId, edge.ToId)
                : (edge.ToId, edge.FromId);
            pairCounts.TryGetValue(pairKey, out int dupIndex);
            pairCounts[pairKey] = dupIndex + 1;

            var fromCenter = new MermaidPoint(from.CenterX, from.CenterY);
            var toCenter = new MermaidPoint(to.CenterX, to.CenterY);

            double dx = toCenter.X - fromCenter.X;
            double dy = toCenter.Y - fromCenter.Y;
            double len = Math.Max(1, double.Hypot(dx, dy));
            double nx = -dy / len;
            double ny = dx / len;

            double offset = dupIndex == 0 ? 0 : ((dupIndex % 2 == 1 ? 1 : -1) * ((dupIndex + 1) / 2) * 18);
            var mid = new MermaidPoint(((fromCenter.X + toCenter.X) * 0.5) + (nx * offset), ((fromCenter.Y + toCenter.Y) * 0.5) + (ny * offset));

            MermaidPoint pStart = MermaidLayoutEngine.ClipToShapePerimeter(fromCenter, from.Width, from.Height, mid, from.Node.Shape);
            MermaidPoint pEnd = MermaidLayoutEngine.ClipToShapePerimeter(toCenter, to.Width, to.Height, mid, to.Node.Shape);

            IReadOnlyList<MermaidPoint> points = Math.Abs(offset) > 0.1
                ? [pStart, mid, pEnd]
                : [pStart, pEnd];

            connectors.Add(new MermaidLayoutConnector(
                edgeId,
                points,
                edge.LineStyle,
                edge.SourceArrow,
                edge.TargetArrow,
                edge.Label,
                mid,
                MermaidLayoutEngine.TokenEdge));

            if (!string.IsNullOrEmpty(edge.SourceCardinality))
            {
                double sx = pStart.X + ((mid.X - pStart.X) * 0.16) + (nx * 10);
                double sy = pStart.Y + ((mid.Y - pStart.Y) * 0.16) + (ny * 10);
                texts.Add(new MermaidLayoutText(edge.SourceCardinality, sx, sy, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenMuted));
            }

            if (!string.IsNullOrEmpty(edge.TargetCardinality))
            {
                double tx = pEnd.X + ((mid.X - pEnd.X) * 0.16) + (nx * 10);
                double ty = pEnd.Y + ((mid.Y - pEnd.Y) * 0.16) + (ny * 10);
                texts.Add(new MermaidLayoutText(edge.TargetCardinality, tx, ty, Math.Max(10, options.FontSize - 2), MermaidTextAnchor.Middle, false, MermaidLayoutEngine.TokenMuted));
            }
        }
    }
}
