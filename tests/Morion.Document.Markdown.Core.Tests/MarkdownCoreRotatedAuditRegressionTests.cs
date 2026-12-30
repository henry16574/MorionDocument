using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Markdown.Core</c> 交叉稽核發現之 Mermaid 流程圖／狀態圖／類別圖解析與行內括號線性效能缺陷之回歸單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownCoreRotatedAuditRegressionTests
{
    #region Mermaid 流程圖無空白邊與共享界定符回歸測試

    /// <summary>測試流程圖無空白箭頭語法（A-->B、A---B、A-.->B、A-->|Yes|B）時，應正確解析為節點與邊而不吞入節點識別碼（正面測試）。</summary>
    [TestMethod]
    [DataRow("flowchart TD\nA-->B", "A", "B", null)]
    [DataRow("flowchart TD\nA---B", "A", "B", null)]
    [DataRow("flowchart TD\nA-.->B", "A", "B", null)]
    [DataRow("flowchart TD\nA-->|Yes|B", "A", "B", "Yes")]
    [DataRow("flowchart TD\nstep-1-->step-2", "step-1", "step-2", null)]
    public void Given_SpacelessFlowchartEdge_When_ParseMermaid_Then_ParsesBothNodesAndEdge(
        string source,
        string expectedFrom,
        string expectedTo,
        string? expectedLabel)
    {
        // Arrange
        string mermaid = source;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(mermaid);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual(expectedFrom, doc.Edges[0].FromId);
        Assert.AreEqual(expectedTo, doc.Edges[0].ToId);
        Assert.AreEqual(expectedLabel, doc.Edges[0].Label);
    }

    /// <summary>測試流程圖無空白邊後接帶形狀節點（A-->B[End]）時，不應將目標節點誤判為 Asymmetric 節點。</summary>
    [TestMethod]
    public void Given_SpacelessFlowchartEdgeWithShapedTarget_When_ParseMermaid_Then_PreservesTargetLabelAndShape()
    {
        // Arrange
        const string source = "flowchart TD\nA-->B[End]";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("A", doc.Nodes[0].Id);
        Assert.AreEqual("B", doc.Nodes[1].Id);
        Assert.AreEqual("End", doc.Nodes[1].Label);
        Assert.AreEqual(MermaidNodeShape.Rectangle, doc.Nodes[1].Shape);
    }

    /// <summary>測試流程圖節點含 CSS 類別註記緊接無空白邊（A:::hot-->B）時，應正確切分類別名稱與邊運算子。</summary>
    [TestMethod]
    public void Given_FlowchartNodeWithCssClassAndSpacelessEdge_When_ParseMermaid_Then_PreservesCssClassAndEdge()
    {
        // Arrange
        const string source = "flowchart LR\nA:::hot-->B";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual("hot", doc.Nodes[0].CssClass);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("A", doc.Edges[0].FromId);
        Assert.AreEqual("B", doc.Edges[0].ToId);
    }

    /// <summary>測試同行出現共享開頭界定符之平行四邊形與反向平行四邊形（A[/Input/] --> B[\Output\]）時，應以最近閉合界定符解析兩個獨立節點與一條邊。</summary>
    [TestMethod]
    public void Given_ParallelogramAndAltOnSameLine_When_ParseMermaid_Then_SplitsAtNearestClosingDelimiter()
    {
        // Arrange
        const string source = "flowchart LR\nA[/Input/] --> B[\\Output\\]";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual(MermaidNodeShape.Parallelogram, doc.Nodes[0].Shape);
        Assert.AreEqual("Input", doc.Nodes[0].Label);
        Assert.AreEqual(MermaidNodeShape.ParallelogramAlt, doc.Nodes[1].Shape);
        Assert.AreEqual("Output", doc.Nodes[1].Label);
    }

    /// <summary>測試同行先出現反向平行四邊形再出現反向梯形（A[\In\] --> B[\Out/]）時，應保留正確形狀而不跨越邊吞併節點。</summary>
    [TestMethod]
    public void Given_ParallelogramAltFollowedByTrapezoidAlt_When_ParseMermaid_Then_PreservesBothShapesAndEdge()
    {
        // Arrange
        const string source = "flowchart LR\nA[\\In\\] --> B[\\Out/]";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual(MermaidNodeShape.ParallelogramAlt, doc.Nodes[0].Shape);
        Assert.AreEqual("In", doc.Nodes[0].Label);
        Assert.AreEqual(MermaidNodeShape.TrapezoidAlt, doc.Nodes[1].Shape);
        Assert.AreEqual("Out", doc.Nodes[1].Label);
    }

    #endregion

    #region 行內括號線性複雜度回歸測試

    /// <summary>測試大量平衡巢狀方括號且無連結目標時，行內解析應於線性時間內完成而無二次方停頓（邊界效能測試）。</summary>
    [TestMethod]
    public void Given_DeepBalancedBracketsWithoutDestinations_When_Parse_Then_CompletesInLinearTime()
    {
        // Arrange
        string pathological = new string('[', 25_000) + new string(']', 25_000);
        _ = MorionMarkdown.Parse("[warmup](https://example.com)");
        long startTicks = Stopwatch.GetTimestamp();

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(pathological);
        double elapsedMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        Assert.IsTrue(elapsedMs < 1500.0, $"預期線性時間 (<1500ms)，實際耗時 {elapsedMs:F1}ms。");
    }

    #endregion

    #region Mermaid 狀態圖與類別圖回歸測試

    /// <summary>測試狀態圖包含單行缺漏目標端點之錯誤轉移（Idle --> : bad）時，應記錄診斷並跳過該行，不應使整份合法狀態圖退化為 Unknown（反面容錯測試）。</summary>
    [TestMethod]
    public void Given_StateDiagramWithMalformedEmptyEndpointTransition_When_ParseMermaid_Then_KeepsValidStateDiagramAndRecordsDiagnostic()
    {
        // Arrange
        const string source = "stateDiagram-v2\n[*] --> Idle\nIdle --> : bad\nIdle --> Running";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual(2, doc.Edges.Count);
        Assert.IsTrue(doc.Diagnostics.Count > 0, "應記錄錯誤狀態轉移診斷訊息。");
        Assert.IsTrue(doc.Nodes.All(n => !string.IsNullOrWhiteSpace(n.Id)), "不得產生空識別碼節點。");
    }

    /// <summary>測試狀態圖包含缺漏來源端點之轉移（--> Idle）時，應安全略過而不產生無效空節點（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_StateDiagramWithEmptySourceEndpoint_When_ParseMermaid_Then_SkipsInvalidEdgeWithoutCollapsingDiagram()
    {
        // Arrange
        const string source = "stateDiagram-v2\n[*] --> Idle\n--> Idle";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.IsTrue(doc.Diagnostics.Count > 0);
    }

    /// <summary>測試類別圖左側基數引號內含雙點範圍（"0..*"）且關聯運算子為點線（..）時，應忽略引號內字元並正確解析雙方類別與基數（正面測試）。</summary>
    [TestMethod]
    public void Given_ClassDiagramQuotedRangeCardinalityWithDottedRelation_When_ParseMermaid_Then_ParsesClassesAndCardinalities()
    {
        // Arrange
        const string source = "classDiagram\nCustomer \"0..*\" .. \"1\" Order : links";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Class, doc.Kind);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("Customer", doc.Edges[0].FromId);
        Assert.AreEqual("Order", doc.Edges[0].ToId);
        Assert.AreEqual("0..*", doc.Edges[0].SourceCardinality);
        Assert.AreEqual("1", doc.Edges[0].TargetCardinality);
        Assert.AreEqual("links", doc.Edges[0].Label);
    }

    /// <summary>測試類別圖兩側基數引號內含多種關聯符號片段（"1..*" ..|> "0..1"）時，仍應正確對齊引號外之真實運算子。</summary>
    [TestMethod]
    public void Given_ClassDiagramQuotedCardinalityWithRealizationOperator_When_ParseMermaid_Then_IgnoresQuotedDots()
    {
        // Arrange
        const string source = "classDiagram\nService \"1..*\" ..|> \"0..1\" IService";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Class, doc.Kind);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("Service", doc.Edges[0].FromId);
        Assert.AreEqual("IService", doc.Edges[0].ToId);
        Assert.AreEqual("1..*", doc.Edges[0].SourceCardinality);
        Assert.AreEqual("0..1", doc.Edges[0].TargetCardinality);
        Assert.AreEqual(MermaidArrowHead.Triangle, doc.Edges[0].TargetArrow);
    }

    #endregion

    #region Cycle 3B：Mermaid 單引號撇號與狀態描述箭頭回歸測試

    /// <summary>測試流程圖節點標籤含未加引號之英文撇號（A[User's Login] --> B[Dashboard]）時，應正確解析節點標籤與邊而不得吞噬閉合括號（正面測試）。</summary>
    [TestMethod]
    public void Given_FlowchartLabelWithSingleApostrophe_When_ParseMermaid_Then_ParsesNodeLabelAndEdge()
    {
        // Arrange
        const string source = "flowchart LR\n    A[User's Login] --> B[Dashboard]";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("User's Login", doc.Nodes[0].Label);
        Assert.AreEqual("Dashboard", doc.Nodes[1].Label);
        Assert.AreEqual("A", doc.Edges[0].FromId);
        Assert.AreEqual("B", doc.Edges[0].ToId);
    }

    /// <summary>測試流程圖同行兩個節點皆含英文撇號（A[User's Home] --> B[Admin's Panel]）時，不應跨邊合併為單一節點（反面吞邊回歸測試）。</summary>
    [TestMethod]
    public void Given_TwoFlowchartLabelsWithApostrophesOnSameLine_When_ParseMermaid_Then_DoesNotSwallowEdge()
    {
        // Arrange
        const string source = "flowchart LR\n    A[User's Home] --> B[Admin's Panel]";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("User's Home", doc.Nodes[0].Label);
        Assert.AreEqual("Admin's Panel", doc.Nodes[1].Label);
    }

    /// <summary>測試流程圖節點含英文撇號且以分號分隔多敘述或附帶行尾 %% 註解時，應正確切分敘述並移除行尾註解。</summary>
    [TestMethod]
    public void Given_FlowchartLabelWithApostropheSemicolonAndTrailingComment_When_ParseMermaid_Then_SplitsStatementsAndStripsComment()
    {
        // Arrange
        const string source = "flowchart LR\n    A[User's Login]; B[Don't Stop] %% trailing note";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Flowchart, doc.Kind);
        Assert.AreEqual(2, doc.Nodes.Count);
        Assert.AreEqual("User's Login", doc.Nodes[0].Label);
        Assert.AreEqual("Don't Stop", doc.Nodes[1].Label);
    }

    /// <summary>測試 Mermaid 單引號字串值內含 %%（如 title '100%% Done' %% comment）時，應保留引號內之 %% 並僅移除後方真實註解（正面邊界測試）。</summary>
    [TestMethod]
    public void Given_SingleQuotedTitleContainingDoublePercentAndTrailingComment_When_ParseMermaid_Then_PreservesQuotedTextAndStripsTrailingComment()
    {
        // Arrange
        const string source = "stateDiagram-v2\n    title '100%% Done' %% trailing comment\n    [*] --> Done";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual("100%% Done", doc.Title);
        Assert.AreEqual(1, doc.Edges.Count);
    }

    /// <summary>測試狀態圖狀態描述文字內含 -->（Retry : retry --> fallback）時，冒號在箭頭之前應解析為狀態描述而非誤判為轉移邊（反面誤判回歸測試）。</summary>
    [TestMethod]
    public void Given_StateDescriptionContainingArrow_When_ParseMermaid_Then_ParsesAsStateLabelNotTransition()
    {
        // Arrange
        const string source = "stateDiagram-v2\n    Retry : retry --> fallback\n    [*] --> Retry";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("Retry", doc.Edges[0].ToId);
        MermaidNode? retryNode = doc.Nodes.FirstOrDefault(n => n.Id == "Retry");
        Assert.IsNotNull(retryNode);
        Assert.AreEqual("retry --> fallback", retryNode.Label);
    }

    /// <summary>測試狀態圖轉移邊之標籤內含 -->（Idle --> Retry : go --> next）時，箭頭在冒號之前仍應正確解析為轉移邊與標籤（正面對照測試）。</summary>
    [TestMethod]
    public void Given_StateTransitionWithArrowInsideLabel_When_ParseMermaid_Then_ParsesTransitionAndPreservesLabel()
    {
        // Arrange
        const string source = "stateDiagram-v2\n    Idle --> Retry : go --> next";

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.State, doc.Kind);
        Assert.AreEqual(1, doc.Edges.Count);
        Assert.AreEqual("Idle", doc.Edges[0].FromId);
        Assert.AreEqual("Retry", doc.Edges[0].ToId);
        Assert.AreEqual("go --> next", doc.Edges[0].Label);
    }

    #endregion
}
