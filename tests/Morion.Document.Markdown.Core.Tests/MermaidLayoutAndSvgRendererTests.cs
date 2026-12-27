using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.ColorCodes;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Mermaid.Rendering;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// <see cref="MermaidLayoutEngine"/> 自動排版引擎與 <see cref="MermaidSvgRenderer"/> CSS 變數 SVG 算繪器之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MermaidLayoutAndSvgRendererTests
{
    /// <summary>
    /// 測試全部 13 種 Mermaid 圖表家族與 Unknown 回退黃金樣本皆可完成自動排版並通過語義契約。
    /// </summary>
    [DataTestMethod]
    [DataRow(MermaidDiagramKind.Flowchart)]
    [DataRow(MermaidDiagramKind.Sequence)]
    [DataRow(MermaidDiagramKind.State)]
    [DataRow(MermaidDiagramKind.Class)]
    [DataRow(MermaidDiagramKind.EntityRelationship)]
    [DataRow(MermaidDiagramKind.Pie)]
    [DataRow(MermaidDiagramKind.Gantt)]
    [DataRow(MermaidDiagramKind.Mindmap)]
    [DataRow(MermaidDiagramKind.Timeline)]
    [DataRow(MermaidDiagramKind.GitGraph)]
    [DataRow(MermaidDiagramKind.Journey)]
    [DataRow(MermaidDiagramKind.QuadrantChart)]
    [DataRow(MermaidDiagramKind.XyChart)]
    [DataRow(MermaidDiagramKind.Unknown)]
    public void Given_GoldenSampleForKind_When_ComputeLayoutAndRenderSvg_Then_ProducesValidContractAndXml(MermaidDiagramKind kind)
    {
        // Arrange
        string source = MarkdownContractGoldenSamples.MermaidSamplesByKind[kind];
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);
        string svg = MermaidSvgRenderer.RenderSvg(layout);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.AreEqual(kind, layout.Kind);
        Assert.IsTrue(layout.Width > 0);
        Assert.IsTrue(layout.Height > 0);
        Assert.IsTrue(layout.IsValidSemanticContract(out string? violation), violation);
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
        Assert.IsNotNull(xml.Root?.Attribute("viewBox"));
    }

    /// <summary>
    /// 測試全部 17 種 <see cref="MermaidNodeShape"/> 形狀皆產出僅含標準 M/L/C/A/Z 指令之向量路徑字串。
    /// </summary>
    [DataTestMethod]
    [DataRow(MermaidNodeShape.Rectangle)]
    [DataRow(MermaidNodeShape.RoundedRectangle)]
    [DataRow(MermaidNodeShape.Stadium)]
    [DataRow(MermaidNodeShape.Subroutine)]
    [DataRow(MermaidNodeShape.Cylinder)]
    [DataRow(MermaidNodeShape.Circle)]
    [DataRow(MermaidNodeShape.DoubleCircle)]
    [DataRow(MermaidNodeShape.Asymmetric)]
    [DataRow(MermaidNodeShape.Diamond)]
    [DataRow(MermaidNodeShape.Hexagon)]
    [DataRow(MermaidNodeShape.Parallelogram)]
    [DataRow(MermaidNodeShape.ParallelogramAlt)]
    [DataRow(MermaidNodeShape.Trapezoid)]
    [DataRow(MermaidNodeShape.TrapezoidAlt)]
    [DataRow(MermaidNodeShape.StartState)]
    [DataRow(MermaidNodeShape.EndState)]
    [DataRow(MermaidNodeShape.ForkJoin)]
    public void Given_NodeWithSpecificShape_When_ComputeLayout_Then_ProducesStandardSvgPathCommands(MermaidNodeShape shape)
    {
        // Arrange
        var doc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            Nodes = [new MermaidNode("N1", "ShapeTest", shape)]
        };

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.AreEqual(1, layout.Shapes.Count);
        string? pathData = layout.Shapes[0].PathData;
        Assert.IsNotNull(pathData);
        Assert.IsFalse(string.IsNullOrWhiteSpace(pathData));
        Assert.IsTrue(ContainsOnlyStandardPathLetters(pathData));
        Assert.IsTrue(layout.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試包含循環依賴與自迴圈之有向圖排版時，應安全破除循環並為自迴圈產生 4 點外繞折線。
    /// </summary>
    [TestMethod]
    public void Given_CyclicFlowchartWithSelfLoop_When_ComputeLayout_Then_BreaksCyclesAndLayoutsCleanly()
    {
        // Arrange
        const string source = """
            flowchart TD
                A[Start] --> B[Process]
                B --> C[Check]
                C --> A
                B --> B
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.AreEqual(3, layout.Shapes.Count);
        Assert.AreEqual(4, layout.Connectors.Count);
        Assert.IsTrue(layout.Connectors[3].Points.Count >= 4);
        Assert.IsTrue(layout.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試子圖外框應完整包覆其內部所有成員節點。
    /// </summary>
    [TestMethod]
    public void Given_FlowchartWithSubgraph_When_ComputeLayout_Then_GroupBoundsEncloseMemberNodes()
    {
        // Arrange
        MermaidDiagramDocument doc = MermaidParser.Parse(MarkdownContractGoldenSamples.MermaidFlowchartSample);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.AreEqual(1, layout.Groups.Count);
        MermaidLayoutGroup group = layout.Groups[0];
        MermaidLayoutShape nodeA = layout.Shapes.First(s => s.Id == "A");
        MermaidLayoutShape nodeC = layout.Shapes.First(s => s.Id == "C");
        Assert.IsTrue(group.X <= nodeA.X);
        Assert.IsTrue(group.Y <= nodeA.Y);
        Assert.IsTrue(group.X + group.Width >= nodeC.X + nodeC.Width);
        Assert.IsTrue(group.Y + group.Height >= nodeC.Y + nodeC.Height);
    }

    /// <summary>
    /// 測試中文 CJK 節點文字排版寬度應大於同字數之純 ASCII 節點文字。
    /// </summary>
    [TestMethod]
    public void Given_CjkAndAsciiNodes_When_ComputeLayout_Then_CjkNodeHasWiderBounds()
    {
        // Arrange
        var doc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            Nodes =
            [
                new MermaidNode("CJK", "中文流程節點測試"),
                new MermaidNode("ASC", "abcdefgh")
            ]
        };

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        MermaidLayoutShape cjkShape = layout.Shapes.First(s => s.Id == "CJK");
        MermaidLayoutShape ascShape = layout.Shapes.First(s => s.Id == "ASC");
        Assert.IsTrue(cjkShape.Width > ascShape.Width);
    }

    /// <summary>
    /// 測試啟用 CSS 變數時 SVG 應輸出 var(--morion-mermaid-*) 主題色票；停用時應輸出具體回退色碼。
    /// </summary>
    [TestMethod]
    public void Given_EnableCssVariablesToggle_When_RenderSvg_Then_SwitchesBetweenCssVarsAndConcreteColors()
    {
        // Arrange
        MermaidDiagramDocument doc = MarkdownContractGoldenSamples.SampleFlowchartDocument;
        var noCssOptions = new MermaidLayoutOptions { EnableCssVariables = false };

        // Act
        string svgWithVars = MermaidSvgRenderer.RenderSvg(doc, MermaidLayoutOptions.Default);
        string svgNoVars = MermaidSvgRenderer.RenderSvg(doc, noCssOptions);

        // Assert
        StringAssert.Contains(svgWithVars, "var(--morion-mermaid-bg,");
        StringAssert.Contains(svgWithVars, "var(--morion-mermaid-node-bg,");
        Assert.IsFalse(svgNoVars.Contains("var(--morion-mermaid-", StringComparison.Ordinal));
        StringAssert.Contains(svgNoVars, "#ffffff");
    }

    /// <summary>
    /// 測試圖表標題、節點文字與連線標籤含 XSS 負載時，SVG 應嚴格編碼且不得產生可執行腳本標籤。
    /// </summary>
    [TestMethod]
    public void Given_DiagramWithXssPayloads_When_RenderSvg_Then_EncodesAllTextAndProducesValidXml()
    {
        // Arrange
        var doc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            Title = "Title <script>alert(1)</script> & \"quote\"",
            RawSource = "flowchart TD\nA-->B",
            Nodes =
            [
                new MermaidNode("A", "<img src=x onerror=alert(1)>"),
                new MermaidNode("B", "Safe & Sound")
            ],
            Edges = [new MermaidEdge("A", "B", "<svg onload=alert(1)>")]
        };

        // Act
        string svg = MermaidSvgRenderer.RenderSvg(doc);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.IsFalse(svg.Contains("<script>", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(svg, "&lt;script&gt;alert(1)&lt;/script&gt;");
        StringAssert.Contains(svg, "&lt;img src=x onerror=alert(1)&gt;");
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
    }

    /// <summary>
    /// 測試 RenderCardHtml 輸出於正常圖表應包覆卡片容器並可安全通過色碼膠囊後處理器。
    /// </summary>
    [TestMethod]
    public void Given_ValidFlowchartWithHexColorInSource_When_RenderCardHtmlThenEnhance_Then_ProducesSafeCardHtml()
    {
        // Arrange
        MermaidDiagramDocument doc = MermaidParser.Parse("""
            flowchart LR
                A[#3B82F6] --> B[Done]
            """);

        // Act
        string cardHtml = MermaidSvgRenderer.RenderCardHtml(doc);
        string enhanced = MarkdownColorPillHtmlRenderer.Enhance(cardHtml);

        // Assert
        StringAssert.Contains(enhanced, "class=\"morion-mermaid-card\"");
        StringAssert.Contains(enhanced, "data-mermaid-kind=\"flowchart\"");
        StringAssert.Contains(enhanced, "<svg ");
        StringAssert.Contains(enhanced, "<details class=\"morion-mermaid-source\">");
        Assert.IsFalse(enhanced.Contains("morion-color-pill", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 RenderCardHtml 於 Unknown 圖表時應輸出安全編碼之 pre/code 原始碼回退區塊。
    /// </summary>
    [TestMethod]
    public void Given_UnknownDiagramWithHtmlTags_When_RenderCardHtml_Then_RendersEncodedFallbackCodeBlock()
    {
        // Arrange
        MermaidDiagramDocument doc = MermaidParser.Parse("unknown-chart\n<script>alert('xss')</script>");

        // Act
        string cardHtml = MermaidSvgRenderer.RenderCardHtml(doc);

        // Assert
        StringAssert.Contains(cardHtml, "data-mermaid-kind=\"unknown\"");
        StringAssert.Contains(cardHtml, "<pre class=\"morion-mermaid-fallback\"><code>");
        StringAssert.Contains(cardHtml, "&lt;script&gt;");
        Assert.IsFalse(cardHtml.Contains("<script>", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsOnlyStandardPathLetters(string pathData)
    {
        foreach (char c in pathData)
        {
            if (char.IsLetter(c) && c is not ('M' or 'L' or 'C' or 'A' or 'Z'))
            {
                return false;
            }
        }

        return true;
    }
}
