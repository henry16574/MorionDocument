using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// <see cref="MermaidParser"/> 全 13 種圖表家族與 <see cref="MermaidDiagramKind.Unknown"/> 安全回退之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MermaidParserAllDiagramsTests
{
    /// <summary>
    /// 測試解析包含子圖、流向與多種節點形狀的 Flowchart 語法時，應產出正確節點、邊線與子圖契約。
    /// </summary>
    [TestMethod]
    public void Given_FlowchartGoldenSample_When_Parse_Then_ExtractsSubgraphNodesAndEdges()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidFlowchartSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(MermaidDirection.LeftToRight, doc.Direction);
        Assert.AreEqual(5, doc.Nodes.Count);
        Assert.AreEqual(4, doc.Edges.Count);
        Assert.AreEqual(1, doc.Subgraphs.Count);
        Assert.AreEqual("Core Pipeline", doc.Subgraphs[0].Title);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試 Flowchart 全部 14 種節點幾何外框、邊線樣式與串接邊語法皆能精準解析。
    /// </summary>
    [TestMethod]
    public void Given_FlowchartWithAllShapesAndEdgeStyles_When_Parse_Then_MapsEveryShapeAndArrow()
    {
        // Arrange
        const string source = """
            flowchart TD
                N1[Rect] --> N2(Round)
                N2 -. async .-> N3([Stadium])
                N3 == thick ==> N4[[Subroutine]]
                N4 --o N5[(Cylinder)]
                N5 --x N6((Circle))
                N6 <--> N7(((Double)))
                N7 --> N8>Asym]
                N8 --> N9{Diamond}
                N9 --> N10{{Hex}}
                N10 --> N11[/Para/]
                N11 --> N12[\ParaAlt\]
                N12 --> N13[/Trap\]
                N13 --> N14[\TrapAlt/]
                N14 ~~~ N15[Hidden]
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(15, doc.Nodes.Count);
        Assert.AreEqual(MermaidNodeShape.Rectangle, doc.Nodes[0].Shape);
        Assert.AreEqual(MermaidNodeShape.RoundedRectangle, doc.Nodes[1].Shape);
        Assert.AreEqual(MermaidNodeShape.Stadium, doc.Nodes[2].Shape);
        Assert.AreEqual(MermaidNodeShape.Subroutine, doc.Nodes[3].Shape);
        Assert.AreEqual(MermaidNodeShape.Cylinder, doc.Nodes[4].Shape);
        Assert.AreEqual(MermaidNodeShape.Circle, doc.Nodes[5].Shape);
        Assert.AreEqual(MermaidNodeShape.DoubleCircle, doc.Nodes[6].Shape);
        Assert.AreEqual(MermaidNodeShape.Asymmetric, doc.Nodes[7].Shape);
        Assert.AreEqual(MermaidNodeShape.Diamond, doc.Nodes[8].Shape);
        Assert.AreEqual(MermaidNodeShape.Hexagon, doc.Nodes[9].Shape);
        Assert.AreEqual(MermaidNodeShape.Parallelogram, doc.Nodes[10].Shape);
        Assert.AreEqual(MermaidNodeShape.ParallelogramAlt, doc.Nodes[11].Shape);
        Assert.AreEqual(MermaidNodeShape.Trapezoid, doc.Nodes[12].Shape);
        Assert.AreEqual(MermaidNodeShape.TrapezoidAlt, doc.Nodes[13].Shape);
        Assert.AreEqual(MermaidEdgeLineStyle.Dotted, doc.Edges[1].LineStyle);
        Assert.AreEqual("async", doc.Edges[1].Label);
        Assert.AreEqual(MermaidEdgeLineStyle.Thick, doc.Edges[2].LineStyle);
        Assert.AreEqual(MermaidArrowHead.Circle, doc.Edges[3].TargetArrow);
        Assert.AreEqual(MermaidArrowHead.Cross, doc.Edges[4].TargetArrow);
        Assert.AreEqual(MermaidArrowHead.Arrow, doc.Edges[5].SourceArrow);
        Assert.AreEqual(MermaidEdgeLineStyle.Invisible, doc.Edges[13].LineStyle);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Sequence 循序圖黃金樣本時，應正確擷取參與者、Actor、Autonumber 與訊息清單。
    /// </summary>
    [TestMethod]
    public void Given_SequenceGoldenSample_When_Parse_Then_ExtractsParticipantsAndMessages()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidSequenceSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Sequence, doc.Kind);
        Assert.IsNotNull(doc.Sequence);
        Assert.IsTrue(doc.Sequence.AutoNumber);
        Assert.AreEqual(3, doc.Sequence.Participants.Count);
        Assert.IsTrue(doc.Sequence.Participants[0].IsActor);
        Assert.AreEqual("WinUI Card", doc.Sequence.Participants[1].DisplayName);
        Assert.AreEqual(4, doc.Sequence.Messages.Count);
        Assert.IsTrue(doc.Sequence.Messages[0].ActivateTarget);
        Assert.IsTrue(doc.Sequence.Messages[2].DeactivateSource);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析包含 alt/else 與 loop 互動區塊的 Sequence 語法時，應產出對應區段索引。
    /// </summary>
    [TestMethod]
    public void Given_SequenceWithAltAndLoopBlocks_When_Parse_Then_RecordsBlocks()
    {
        // Arrange
        const string source = """
            sequenceDiagram
                participant A
                participant B
                loop Retry
                    A->>B: Ping
                end
                alt Ok
                    B-->>A: Pong
                else Fail
                    B--xA: Error
                end
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Sequence, doc.Kind);
        Assert.IsNotNull(doc.Sequence);
        Assert.IsNotNull(doc.Sequence.Blocks);
        Assert.AreEqual(3, doc.Sequence.Blocks.Count);
        Assert.AreEqual("loop", doc.Sequence.Blocks[0].Keyword);
        Assert.AreEqual("alt", doc.Sequence.Blocks[1].Keyword);
        Assert.AreEqual("else", doc.Sequence.Blocks[2].Keyword);
        Assert.AreEqual(MermaidArrowHead.Cross, doc.Sequence.Messages[2].TargetArrow);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 State 狀態圖黃金樣本與複合狀態／ForkJoin 時，應正確解析起訖節點與轉移邊。
    /// </summary>
    [TestMethod]
    public void Given_StateWithStartEndAndForkJoin_When_Parse_Then_MapsStateNodesAndCompositeSubgraph()
    {
        // Arrange
        const string source = """
            stateDiagram-v2
                [*] --> ForkNode
                state ForkNode <<fork>>
                ForkNode --> Active
                state Active {
                    [*] --> Working
                    Working --> [*]
                }
                Active --> [*] : Done
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual(1, doc.Subgraphs.Count);
        Assert.IsTrue(doc.Nodes.Any(n => n.Shape == MermaidNodeShape.StartState));
        Assert.IsTrue(doc.Nodes.Any(n => n.Shape == MermaidNodeShape.EndState));
        Assert.IsTrue(doc.Nodes.Any(n => n.Shape == MermaidNodeShape.ForkJoin));
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Class 類別圖黃金樣本與基數繼承關係時，應擷取成員與關聯端點。
    /// </summary>
    [TestMethod]
    public void Given_ClassDiagramWithMembersAndCardinalities_When_Parse_Then_ExtractsClassDetails()
    {
        // Arrange
        const string source = """
            classDiagram
                class BaseBlock {
                    +int LineNumber
                    +Render() string
                }
                BaseBlock <|-- TextBlock : inherits
                Document "1" *-- "*" BaseBlock : contains
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Class, doc.Kind);
        Assert.AreEqual(3, doc.Nodes.Count);
        IReadOnlyList<string>? secondaryLines = doc.Nodes[0].SecondaryLines;
        Assert.IsNotNull(secondaryLines);
        Assert.AreEqual(2, secondaryLines.Count);
        Assert.AreEqual(MermaidArrowHead.Triangle, doc.Edges[0].SourceArrow);
        Assert.AreEqual(MermaidArrowHead.FilledDiamond, doc.Edges[1].SourceArrow);
        Assert.AreEqual("1", doc.Edges[1].SourceCardinality);
        Assert.AreEqual("*", doc.Edges[1].TargetCardinality);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 EntityRelationship 圖表黃金樣本時，應解析實體屬性與烏鴉腳記號。
    /// </summary>
    [TestMethod]
    public void Given_ErDiagramGoldenSample_When_Parse_Then_ExtractsEntitiesAndCrowFootEdges()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidErSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.EntityRelationship, doc.Kind);
        Assert.AreEqual(3, doc.Nodes.Count);
        Assert.AreEqual(2, doc.Edges.Count);
        Assert.AreEqual(MermaidArrowHead.CrowFootOne, doc.Edges[0].SourceArrow);
        Assert.AreEqual(MermaidArrowHead.CrowFootMany, doc.Edges[0].TargetArrow);
        IReadOnlyList<string>? erAttributes = doc.Nodes[0].SecondaryLines;
        Assert.IsNotNull(erAttributes);
        Assert.AreEqual(2, erAttributes.Count);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Pie 圓餅圖黃金樣本時，應正確讀取標題、showData 與扇區數值。
    /// </summary>
    [TestMethod]
    public void Given_PieGoldenSample_When_Parse_Then_ExtractsSlicesAndShowData()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidPieSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Pie, doc.Kind);
        Assert.IsNotNull(doc.Pie);
        Assert.IsTrue(doc.Pie.ShowData);
        Assert.AreEqual("Coverage Distribution", doc.Pie.Title);
        Assert.AreEqual(3, doc.Pie.Slices.Count);
        Assert.AreEqual(45d, doc.Pie.Slices[0].Value);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Gantt 甘特圖黃金樣本時，應解析日期格式、區段與相依任務。
    /// </summary>
    [TestMethod]
    public void Given_GanttGoldenSample_When_Parse_Then_ExtractsTasksAndSections()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidGanttSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Gantt, doc.Kind);
        Assert.IsNotNull(doc.Gantt);
        Assert.AreEqual("Release 1.1.0 Plan", doc.Gantt.Title);
        Assert.AreEqual("YYYY-MM-DD", doc.Gantt.DateFormat);
        Assert.AreEqual(2, doc.Gantt.Tasks.Count);
        Assert.AreEqual("done", doc.Gantt.Tasks[0].Status);
        Assert.AreEqual("after w1", doc.Gantt.Tasks[1].StartToken);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Mindmap 心智圖黃金樣本時，應依縮排深度建立遞迴樹狀節點。
    /// </summary>
    [TestMethod]
    public void Given_MindmapGoldenSample_When_Parse_Then_BuildsHierarchicalTree()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidMindmapSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Mindmap, doc.Kind);
        Assert.IsNotNull(doc.Mindmap);
        Assert.AreEqual("Morion Markdown", doc.Mindmap.Root.Label);
        Assert.AreEqual(MermaidNodeShape.Circle, doc.Mindmap.Root.Shape);
        Assert.AreEqual(2, doc.Mindmap.Root.Children.Count);
        Assert.AreEqual(2, doc.Mindmap.Root.Children[0].Children.Count);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Timeline 時間軸圖黃金樣本時，應正確拆解每個時期的事件清單。
    /// </summary>
    [TestMethod]
    public void Given_TimelineGoldenSample_When_Parse_Then_ExtractsPeriodsAndEvents()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidTimelineSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Timeline, doc.Kind);
        Assert.IsNotNull(doc.Timeline);
        Assert.AreEqual(2, doc.Timeline.Entries.Count);
        Assert.AreEqual("1.0.0", doc.Timeline.Entries[0].Period);
        Assert.AreEqual(2, doc.Timeline.Entries[0].Events.Count);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 GitGraph 分支圖黃金樣本時，應依序記錄 commit、branch、checkout 與 merge 操作。
    /// </summary>
    [TestMethod]
    public void Given_GitGraphGoldenSample_When_Parse_Then_ExtractsBranchOperations()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidGitGraphSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.GitGraph, doc.Kind);
        Assert.IsNotNull(doc.GitGraph);
        Assert.AreEqual(6, doc.GitGraph.Operations.Count);
        Assert.AreEqual("commit", doc.GitGraph.Operations[0].Operation);
        Assert.AreEqual("init", doc.GitGraph.Operations[0].CommitId);
        Assert.AreEqual("merge", doc.GitGraph.Operations[5].Operation);
        Assert.AreEqual("v1.1.0", doc.GitGraph.Operations[5].Tag);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 Journey 使用者旅程圖黃金樣本時，應擷取區段、評分與角色清單。
    /// </summary>
    [TestMethod]
    public void Given_JourneyGoldenSample_When_Parse_Then_ExtractsTasksScoresAndActors()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidJourneySample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Journey, doc.Kind);
        Assert.IsNotNull(doc.Journey);
        Assert.AreEqual(3, doc.Journey.Tasks.Count);
        Assert.AreEqual(5, doc.Journey.Tasks[0].Score);
        Assert.AreEqual("Discovery", doc.Journey.Tasks[0].Section);
        IReadOnlyList<string>? actors = doc.Journey.Tasks[2].Actors;
        Assert.IsNotNull(actors);
        Assert.AreEqual(2, actors.Count);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 QuadrantChart 象限圖黃金樣本時，應擷取軸標籤、象限標籤與座標點。
    /// </summary>
    [TestMethod]
    public void Given_QuadrantGoldenSample_When_Parse_Then_ExtractsAxesAndPoints()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidQuadrantSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.QuadrantChart, doc.Kind);
        Assert.IsNotNull(doc.Quadrant);
        Assert.AreEqual("Low Coupling", doc.Quadrant.XAxisLeft);
        Assert.AreEqual("Ideal Core", doc.Quadrant.Quadrant1Label);
        Assert.AreEqual(2, doc.Quadrant.Points.Count);
        Assert.AreEqual(0.15d, doc.Quadrant.Points[0].X);
        Assert.AreEqual(0.92d, doc.Quadrant.Points[0].Y);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試解析 XyChart 統計圖黃金樣本時，應解析 X 軸類別、Y 軸範圍與 bar/line 數列。
    /// </summary>
    [TestMethod]
    public void Given_XyChartGoldenSample_When_Parse_Then_ExtractsAxesAndSeries()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidXyChartSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.XyChart, doc.Kind);
        Assert.IsNotNull(doc.XyChart);
        Assert.AreEqual(4, doc.XyChart.XAxisLabels.Count);
        Assert.AreEqual(0d, doc.XyChart.YAxisMin);
        Assert.AreEqual(20d, doc.XyChart.YAxisMax);
        Assert.AreEqual(2, doc.XyChart.Series.Count);
        Assert.AreEqual("bar", doc.XyChart.Series[0].SeriesType);
        Assert.AreEqual("line", doc.XyChart.Series[1].SeriesType);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試遇未知圖表語法時應安全回退至 <see cref="MermaidDiagramKind.Unknown"/> 並完整保留原始碼。
    /// </summary>
    [TestMethod]
    public void Given_UnknownDiagramSample_When_Parse_Then_FallsBackToUnknownPreservingRawSource()
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidUnknownFallbackSample;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Unknown, doc.Kind);
        Assert.AreEqual(source, doc.RawSource);
        Assert.IsTrue(doc.Diagnostics.Count > 0);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試傳入 <see langword="null"/> 或空白字串時不得拋出例外，並回退至 <see cref="MermaidDiagramKind.Unknown"/>。
    /// </summary>
    [TestMethod]
    public void Given_NullOrWhitespaceSource_When_Parse_Then_NeverThrowsAndReturnsUnknown()
    {
        // Arrange
        string? source = null;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Unknown, doc.Kind);
        Assert.AreEqual(string.Empty, doc.RawSource);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試以文字行集合重載呼叫 <see cref="MermaidParser.Parse(IReadOnlyList{string})"/> 時應正確解析並通過契約檢核。
    /// </summary>
    [TestMethod]
    public void Given_LineListWithFrontMatter_When_ParseLines_Then_ExtractsTitleAndDiagram()
    {
        // Arrange
        string[] lines =
        [
            "---",
            "title: FrontMatter Title",
            "---",
            "%% comment line",
            "flowchart LR",
            "    A[起點] --> B[終點]"
        ];

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(lines);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual("FrontMatter Title", doc.Title);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.IsTrue(doc.IsValidSemanticContract(out string? violation), violation);
    }
}
