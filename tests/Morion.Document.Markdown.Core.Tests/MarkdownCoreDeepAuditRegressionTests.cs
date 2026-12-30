using System.Diagnostics;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.ColorCodes;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Mermaid.Rendering;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Markdown.Core</c> 深度稽核發現之區塊解析、行內解析、XSS URL 防護、色碼掃描與 13 家族 Mermaid 排版／SVG 算繪缺陷之回歸單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownCoreDeepAuditRegressionTests
{
    #region 區塊與行內解析器回歸測試

    /// <summary>測試圍欄程式碼區塊開頭包含空白行時，不應靜默遺失前導換行字元。</summary>
    [TestMethod]
    public void Given_FencedCodeBlockWithLeadingBlankLines_When_Parse_Then_PreservesLeadingNewlines()
    {
        // Arrange
        const string markdown = "```text\n\n\nhello\n```";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        var code = (MarkdownFencedCodeBlock)doc.Blocks[0];
        Assert.AreEqual("\n\nhello", code.Code);
    }

    /// <summary>測試非獨立之雙錢字號行（如 <c>$$a$$ trailing</c> 或空 <c>$$$$</c>）不得誤入多行數學區塊並吞噬後續段落。</summary>
    [TestMethod]
    public void Given_InlineDoubleDollarWithTrailingText_When_Parse_Then_DoesNotSwallowFollowingParagraphs()
    {
        // Arrange
        const string markdown = "$$a$$ trailing text\n\nSecond paragraph must survive.";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(2, doc.Blocks.Count);
        Assert.IsInstanceOfType<MarkdownParagraphBlock>(doc.Blocks[0]);
        Assert.IsInstanceOfType<MarkdownParagraphBlock>(doc.Blocks[1]);
        StringAssert.Contains(MorionMarkdown.ToPlainText(doc), "Second paragraph must survive.");
    }

    /// <summary>測試空雙錢字號行 <c>$$$$</c> 不得誤入未閉合多行數學區塊並吞噬後續內容。</summary>
    [TestMethod]
    public void Given_EmptyQuadrupleDollarLine_When_Parse_Then_DoesNotConsumeSubsequentContent()
    {
        // Arrange
        const string markdown = "$$$$\n\nVisible paragraph";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.IsTrue(doc.Blocks.Count >= 2);
        StringAssert.Contains(MorionMarkdown.ToPlainText(doc), "Visible paragraph");
    }

    /// <summary>測試 GFM 表格儲存格內含行內反斜線程式碼 <c>`\`</c> 或未閉合反引號時，不應吞併後續欄位。</summary>
    [TestMethod]
    public void Given_GfmTableWithBackslashInCodeSpanAndUnclosedBacktick_When_Parse_Then_SplitsColumnsCorrectly()
    {
        // Arrange
        const string markdown = "| Col1 | Col2 |\n| --- | --- |\n| `\\` | AfterBackslash |\n| unclosed ` tick | AfterUnclosed |";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var table = (MarkdownTableBlock)doc.Blocks[0];
        Assert.AreEqual(2, table.Rows.Count);
        Assert.AreEqual("\\", ((MarkdownCodeInline)table.Rows[0][0].Inlines[0]).Code);
        Assert.AreEqual("AfterBackslash", ((MarkdownTextInline)table.Rows[0][1].Inlines[0]).Text);
        Assert.AreEqual("AfterUnclosed", ((MarkdownTextInline)table.Rows[1][1].Inlines[0]).Text);
    }

    /// <summary>測試四空白縮排之表格樣式行不得中斷進行中之段落。</summary>
    [TestMethod]
    public void Given_ParagraphFollowedByFourSpaceIndentedPipeLines_When_Parse_Then_DoesNotInterruptParagraphAsTable()
    {
        // Arrange
        const string markdown = "Intro paragraph\n    | A | B |\n    | --- | --- |";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        Assert.IsInstanceOfType<MarkdownParagraphBlock>(doc.Blocks[0]);
    }

    /// <summary>測試段落內含 <c>$$a$$ and $b$</c> 時，雙錢字號不得錯位吞併並破壞後方單錢字號行內公式。</summary>
    [TestMethod]
    public void Given_ParagraphWithDoubleDollarAndInlineMath_When_Parse_Then_ParsesTrailingInlineMathCleanly()
    {
        // Arrange
        const string markdown = "Text $$a$$ and $b$ end.";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var para = (MarkdownParagraphBlock)doc.Blocks[0];
        MarkdownMathInline[] maths = para.Inlines.OfType<MarkdownMathInline>().ToArray();
        Assert.AreEqual(1, maths.Length);
        Assert.AreEqual("b", maths[0].Latex);
    }

    /// <summary>測試帶正負號之無效十進位數值實體（<c>&amp;#-1;</c> 與 <c>&amp;#+65;</c>）不得被誤解碼為字元。</summary>
    [TestMethod]
    public void Given_SignedNumericHtmlEntities_When_Parse_Then_PreservesLiteralEntityText()
    {
        // Arrange
        const string markdown = "Signed &#-1; and &#+65; stay literal.";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        string plain = MorionMarkdown.ToPlainText(doc);
        StringAssert.Contains(plain, "&#-1;");
        StringAssert.Contains(plain, "&#+65;");
    }

    /// <summary>測試巢狀連結語法 <c>[outer [inner](https://a.test)](https://b.test)</c> 算繪 HTML 時不得產生非法巢狀 <c>&lt;a&gt;</c> 標籤。</summary>
    [TestMethod]
    public void Given_NestedLinkSyntax_When_ToHtml_Then_NeverEmitsNestedAnchorElements()
    {
        // Arrange
        const string markdown = "[outer [inner](https://inner.example)](https://outer.example)";

        // Act
        string html = MorionMarkdown.ToHtml(markdown);

        // Assert
        int firstOpen = html.IndexOf("<a ", StringComparison.Ordinal);
        int firstClose = html.IndexOf("</a>", StringComparison.Ordinal);
        Assert.IsTrue(firstOpen >= 0 && firstClose > firstOpen);
        int secondOpenBeforeClose = html.IndexOf("<a ", firstOpen + 3, firstClose - (firstOpen + 3), StringComparison.Ordinal);
        Assert.AreEqual(-1, secondOpenBeforeClose, $"Nested <a> detected in HTML: {html}");
    }

    /// <summary>測試大量重複強調標記、未閉合左括號與連續雙錢字號在線性時間內完成解析，無二次方效能退化。</summary>
    [TestMethod]
    public void Given_PathologicalInlineInputs_When_Parse_Then_CompletesInLinearTime()
    {
        // Arrange
        string manyEmphasis = string.Concat(Enumerable.Repeat("*a* ", 4_000));
        string manyBrackets = new string('[', 8_000) + "[]";
        string manyDoubleDollars = string.Concat(Enumerable.Repeat("$a$$", 4_000));
        var sw = Stopwatch.StartNew();

        // Act
        MarkdownDocument d1 = MorionMarkdown.Parse(manyEmphasis);
        MarkdownDocument d2 = MorionMarkdown.Parse(manyBrackets);
        MarkdownDocument d3 = MorionMarkdown.Parse(manyDoubleDollars);
        sw.Stop();

        // Assert
        Assert.AreEqual(1, d1.Blocks.Count);
        Assert.AreEqual(1, d2.Blocks.Count);
        Assert.AreEqual(1, d3.Blocks.Count);
        Assert.IsTrue(sw.ElapsedMilliseconds < 2_000, $"Pathological inline parse took too long: {sw.ElapsedMilliseconds} ms.");
    }

    #endregion

    #region URL XSS 防護與色碼換行回歸測試

    /// <summary>測試 <see cref="MarkdownHtmlRenderer.IsDangerousUrl"/> 能攔截 <c>data:text/xml</c>、<c>data:application/xml</c>、缺分號數值實體與不可見格式字元混淆，且放行安全點陣圖 <c>data:image/png</c>。</summary>
    [DataTestMethod]
    [DataRow("data:text/xml,<x:script xmlns:x='http://www.w3.org/1999/xhtml'>alert(1)</x:script>", true)]
    [DataRow("data:application/xml,<root/>", true)]
    [DataRow("data:text/ecmascript,alert(1)", true)]
    [DataRow("data:,<script>alert(1)</script>", true)]
    [DataRow("&#106avascript:alert(1)", true)]
    [DataRow("&#000000000106avascript:alert(1)", true)]
    [DataRow("&#x0000006a\tavascript:alert(1)", true)]
    [DataRow("java\u200Bscript:alert(1)", true)]
    [DataRow("livescript:alert(1)", true)]
    [DataRow("data:image/png;base64,iVBORw0KGgo=", false)]
    [DataRow("data:image/webp;base64,UklGRg==", false)]
    public void Given_ObfuscatedOrDataUrls_When_IsDangerousUrl_Then_ClassifiesAccurately(string url, bool expectedDangerous)
    {
        // Arrange
        string candidate = url;

        // Act
        bool actual = MarkdownHtmlRenderer.IsDangerousUrl(candidate);

        // Assert
        Assert.AreEqual(expectedDangerous, actual);
    }

    /// <summary>測試經典 CR（<c>\r</c>）換行之圍欄程式碼區塊中的色碼能被 <see cref="MarkdownColorCodeEngine.FindMatchesSkippingCodeFences"/> 正確略過。</summary>
    [TestMethod]
    public void Given_CrOnlyFencedCodeBlock_When_FindMatchesSkippingCodeFences_Then_SkipsColorsInsideFence()
    {
        // Arrange
        const string markdown = "```css\rcolor: #FF0000;\r```\rOutside #00FF00";

        // Act
        IReadOnlyList<ColorCodeMatch> matches = MarkdownColorCodeEngine.FindMatchesSkippingCodeFences(markdown);

        // Assert
        Assert.AreEqual(1, matches.Count);
        Assert.AreEqual("#00FF00", matches[0].RawText);
    }

    #endregion

    #region Mermaid 解析、排版與 SVG 算繪回歸測試

    /// <summary>測試 Sequence 循序圖參與者名稱以 <c>And</c>、<c>Else</c> 或 <c>Option</c> 開頭時，其訊息不得被誤判為區塊關鍵字而遺失。</summary>
    [TestMethod]
    public void Given_SequenceParticipantsNamedAndrewOptionalElsewhere_When_Parse_Then_RetainsAllMessages()
    {
        // Arrange
        const string source = """
            sequenceDiagram
                Andrew->>Bob: Hello
                Optional->>Andrew: ACK
                Elsewhere-->>Optional: Done
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.Sequence, doc.Kind);
        Assert.IsNotNull(doc.Sequence);
        Assert.AreEqual(3, doc.Sequence.Messages.Count);
        Assert.AreEqual("Andrew", doc.Sequence.Messages[0].FromId);
        Assert.AreEqual("Optional", doc.Sequence.Messages[1].FromId);
        Assert.AreEqual("Elsewhere", doc.Sequence.Messages[2].FromId);
    }

    /// <summary>測試 Sequence 循序圖首個參與者名稱較寬時，前兩個參與者方框不得水平重疊。</summary>
    [TestMethod]
    public void Given_SequenceWithWideFirstParticipant_When_ComputeLayout_Then_ParticipantBoxesDoNotOverlap()
    {
        // Arrange
        const string source = """
            sequenceDiagram
                participant Long as VeryLongParticipantDisplayNameForOverlapCheck
                participant Short as API
                Long->>Short: Call
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        MermaidLayoutShape firstTop = layout.Shapes.First(s => s.Id == "part_top_Long");
        MermaidLayoutShape secondTop = layout.Shapes.First(s => s.Id == "part_top_Short");
        Assert.IsTrue(
            firstTop.X + firstTop.Width < secondTop.X,
            $"Participant boxes overlapped: first right={firstTop.X + firstTop.Width}, second left={secondTop.X}");
    }

    /// <summary>測試手動建立僅含訊息而無參與者清單的 Sequence 模型時，排版不應擲出 IndexOutOfRangeException。</summary>
    [TestMethod]
    public void Given_SequenceModelWithMessagesButEmptyParticipants_When_ComputeLayout_Then_SynthesizesParticipantsSafely()
    {
        // Arrange
        var doc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Sequence,
            RawSource = "sequenceDiagram\nA->>B: Hi",
            Sequence = new MermaidSequenceModel([], [new MermaidSequenceMessage("A", "B", "Hi")])
        };

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.IsTrue(layout.IsValidSemanticContract(out string? violation), violation);
        Assert.IsTrue(layout.Shapes.Count >= 2);
    }

    /// <summary>測試 Class 圖中類別名稱結尾含 <c>o</c>（如 <c>Foo--Bar</c>）時，不得誤判為 <c>o--</c> 聚合關聯並截斷類別名稱。</summary>
    [TestMethod]
    public void Given_ClassRelationWithoutSpacesEndingInO_When_Parse_Then_PreservesFullClassNames()
    {
        // Arrange
        const string source = """
            classDiagram
                Foo--Bar : links
                Alpha--open : uses
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(2, doc.Edges.Count);
        Assert.AreEqual("Foo", doc.Edges[0].FromId);
        Assert.AreEqual("Bar", doc.Edges[0].ToId);
        Assert.AreEqual(MermaidArrowHead.None, doc.Edges[0].SourceArrow);
        Assert.AreEqual("Alpha", doc.Edges[1].FromId);
        Assert.AreEqual("open", doc.Edges[1].ToId);
        Assert.AreEqual(MermaidArrowHead.None, doc.Edges[1].TargetArrow);
    }

    /// <summary>測試 Class 與 ER 圖中未閉合大括號之成員區塊在檔尾時仍保留已解析成員。</summary>
    [TestMethod]
    public void Given_UnclosedClassAndErBlocks_When_Parse_Then_FlushesCollectedMembers()
    {
        // Arrange
        const string classSrc = "classDiagram\nclass Widget {\n  +int Id\n";
        const string erSrc = "erDiagram\nUSER {\n  string email\n";

        // Act
        MermaidDiagramDocument classDoc = MermaidParser.Parse(classSrc);
        MermaidDiagramDocument erDoc = MermaidParser.Parse(erSrc);

        // Assert
        Assert.IsNotNull(classDoc.Nodes[0].SecondaryLines);
        Assert.AreEqual(1, classDoc.Nodes[0].SecondaryLines!.Count);
        Assert.IsNotNull(erDoc.Nodes[0].SecondaryLines);
        Assert.AreEqual(1, erDoc.Nodes[0].SecondaryLines!.Count);
    }

    /// <summary>測試 State 狀態圖包含名為 <c>note</c> 之狀態轉移（<c>note --&gt; Active</c>）時，不得誤判為多行註解而吞噬後續狀態。</summary>
    [TestMethod]
    public void Given_StateNamedNoteWithTransition_When_Parse_Then_ParsesTransitionInsteadOfMultilineNote()
    {
        // Arrange
        const string source = """
            stateDiagram-v2
                note --> Active
                Active --> Done
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Assert
        Assert.AreEqual(2, doc.Edges.Count);
        Assert.AreEqual("note", doc.Edges[0].FromId);
        Assert.AreEqual("Active", doc.Edges[0].ToId);
    }

    /// <summary>測試 Gantt 甘特圖包含極大天數、非有限持續時間（<c>Infinityd</c>/<c>NaNd</c>）與重複任務 ID 時，不擲出例外且保留各任務位置。</summary>
    [TestMethod]
    public void Given_GanttWithExtremeDurationNaNAndDuplicateIds_When_ComputeLayout_Then_ProducesValidLayoutWithoutOverflow()
    {
        // Arrange
        const string source = """
            gantt
                title Stress
                dateFormat YYYY-MM-DD
                Task1 :dup, 2026-01-01, 5d
                Task2 :dup, 2026-01-10, 99999999d
                Task3 :t3, 2026-01-15, NaNd
                Task4 :t4, 2026-01-20, Infinityd
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);
        string svg = MermaidSvgRenderer.RenderSvg(layout);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.IsTrue(layout.IsValidSemanticContract(out string? violation), violation);
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
        MermaidLayoutShape[] taskBars = layout.Shapes.Where(s => s.Id.StartsWith("gantt_task_", StringComparison.Ordinal)).ToArray();
        Assert.AreEqual(4, taskBars.Length);
        Assert.AreNotEqual(taskBars[0].X, taskBars[1].X, "Duplicate task IDs must not overwrite earlier task coordinates.");
    }

    /// <summary>測試 Mindmap 心智圖包含相同前綴識別碼之兄弟節點時，排版不會覆寫彼此尺寸與位置。</summary>
    [TestMethod]
    public void Given_MindmapWithDuplicatePrefixIds_When_ComputeLayout_Then_LayoutsDistinctNodeBounds()
    {
        // Arrange
        const string source = """
            mindmap
              root((Center))
                a(Short)
                a(MuchLongerSiblingLabelText)
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.AreEqual(3, layout.Shapes.Count);
        Assert.IsTrue(layout.Shapes[2].Width > layout.Shapes[1].Width);
        Assert.IsTrue(layout.Shapes[2].Y > layout.Shapes[1].Y);
    }

    /// <summary>測試 QuadrantChart 含空標籤資料點與長 Y 軸標籤時，不會回退至 Unknown 且 Y 軸標籤不被左邊界裁切。</summary>
    [TestMethod]
    public void Given_QuadrantWithEmptyLabelPointAndLongYAxisLabels_When_ParseAndLayout_Then_StaysQuadrantAndAvoidsLeftClipping()
    {
        // Arrange
        const string source = """
            quadrantChart
                title Matrix
                y-axis Very Low Performance --> Very High Performance
                "" : [0.2, 0.2]
                ValidPoint: [0.6, 0.8]
            """;

        // Act
        MermaidDiagramDocument doc = MermaidParser.Parse(source);
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        Assert.AreEqual(MermaidDiagramKind.QuadrantChart, doc.Kind);
        Assert.AreEqual(1, doc.Quadrant!.Points.Count);
        MermaidLayoutText yTopLabel = layout.Texts.First(t => t.Text == "Very High Performance");
        (double labelW, _) = MermaidLayoutEngine.MeasureText(yTopLabel.Text, yTopLabel.FontSize);
        Assert.IsTrue(yTopLabel.X - labelW >= 0, $"Y-axis label clipped left of viewBox: x={yTopLabel.X}, width={labelW}");
    }

    /// <summary>測試 XyChart 契約驗證會拒絕非有限 YAxisMin／YAxisMax，且超大數值區間排版仍維持合法有限座標。</summary>
    [TestMethod]
    public void Given_XyChartWithNonFiniteAxisBounds_When_ValidatingContract_Then_ReturnsInvalid()
    {
        // Arrange
        var invalidDoc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.XyChart,
            XyChart = new MermaidXyChartModel(["Q1"], [new MermaidXyChartSeries("bar", [10])], YAxisMin: double.NaN, YAxisMax: 20)
        };

        // Act
        bool valid = invalidDoc.IsValidSemanticContract(out string? violation);

        // Assert
        Assert.IsFalse(valid);
        Assert.IsNotNull(violation);
    }

    /// <summary>測試 Mermaid 節點標籤包含未配對 UTF-16 代理字元與 XML 1.0 非法字元（<c>\uFFFE</c>）時，SVG 仍能通過嚴格 XML 解析。</summary>
    [TestMethod]
    public void Given_MermaidNodeWithLoneSurrogateAndNonChar_When_RenderSvg_Then_ProducesWellFormedXml()
    {
        // Arrange
        string dirtyLabel = "Node \uD800 lone \uDC00 end \uFFFE ok \U0001F680";
        var doc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            RawSource = "flowchart TD\nA-->B",
            Nodes = [new MermaidNode("A", dirtyLabel), new MermaidNode("B", "End")],
            Edges = [new MermaidEdge("A", "B")]
        };

        // Act
        string svg = MermaidSvgRenderer.RenderSvg(doc);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
        StringAssert.Contains(xml.Root!.Value, "\U0001F680");
    }

    /// <summary>測試 Flowchart 自迴圈連線與邊線標籤不會超出 SVG <c>viewBox</c> 畫布右邊界。</summary>
    [TestMethod]
    public void Given_FlowchartWithRightmostSelfLoop_When_ComputeLayout_Then_SelfLoopFitsInsideViewBox()
    {
        // Arrange
        const string source = """
            flowchart LR
                A[Start] --> B[Retry]
                B -->|retry-loop| B
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        MermaidLayoutConnector selfLoop = layout.Connectors[1];
        double maxPtX = selfLoop.Points.Max(p => p.X);
        Assert.IsTrue(maxPtX <= layout.Width, $"Self-loop point {maxPtX} exceeds canvas width {layout.Width}.");
    }

    /// <summary>測試巢狀同名子圖與程式建構之循環子圖父參照排版時不得發生堆疊溢位。</summary>
    [TestMethod]
    public void Given_NestedDuplicateAndCyclicSubgraphs_When_ParseAndComputeLayout_Then_CompletesWithoutStackOverflow()
    {
        // Arrange
        const string nestedDupSource = """
            flowchart TD
                subgraph dup
                    subgraph dup
                        A[Inner] --> B[End]
                    end
                end
            """;
        var cyclicDoc = new MermaidDiagramDocument
        {
            Kind = MermaidDiagramKind.Flowchart,
            Nodes = [new MermaidNode("A", "A", SubgraphId: "S1")],
            Subgraphs =
            [
                new MermaidSubgraph("S1", "Sub1", ["A"], ParentSubgraphId: "S2"),
                new MermaidSubgraph("S2", "Sub2", [], ParentSubgraphId: "S1")
            ]
        };

        // Act
        MermaidLayoutDiagram dupLayout = MermaidLayoutEngine.ComputeLayout(MermaidParser.Parse(nestedDupSource));
        MermaidLayoutDiagram cyclicLayout = MermaidLayoutEngine.ComputeLayout(cyclicDoc);

        // Assert
        Assert.IsTrue(dupLayout.IsValidSemanticContract(out string? dupViolation), dupViolation);
        Assert.AreEqual(2, dupLayout.Groups.Count);
        Assert.IsTrue(cyclicLayout.IsValidSemanticContract(out string? cyclicViolation), cyclicViolation);
    }

    /// <summary>測試深層鏈狀 Flowchart（2,500 節點）與深層巢狀 Mindmap（1,500 層）皆以迭代演算法安全完成而不造成堆疊溢位。</summary>
    [TestMethod]
    public void Given_DeeplyNestedMindmapAndLongFlowchartChain_When_ParseAndComputeLayout_Then_CompletesWithoutStackOverflow()
    {
        // Arrange
        var flowLines = new List<string>(2502) { "flowchart TD" };
        for (int i = 0; i < 2500; i++)
        {
            flowLines.Add($"N{i} --> N{i + 1}");
        }

        var mindmapLines = new List<string>(1502) { "mindmap", "root((Top))" };
        for (int i = 1; i <= 1500; i++)
        {
            mindmapLines.Add($"{new string(' ', i)}Item{i}");
        }

        // Act
        MermaidLayoutDiagram flowLayout = MermaidLayoutEngine.ComputeLayout(MermaidParser.Parse(flowLines));
        MermaidLayoutDiagram mindmapLayout = MermaidLayoutEngine.ComputeLayout(MermaidParser.Parse(mindmapLines));

        // Assert
        Assert.IsTrue(flowLayout.IsValidSemanticContract(out string? flowViolation), flowViolation);
        Assert.AreEqual(2501, flowLayout.Shapes.Count);
        Assert.IsTrue(mindmapLayout.IsValidSemanticContract(out string? mmViolation), mmViolation);
        Assert.AreEqual(1501, mindmapLayout.Shapes.Count);
    }

    /// <summary>測試 GitGraph 長分支名稱排版時左邊距會動態擴張，避免分支標籤被裁切出 viewBox 左緣。</summary>
    [TestMethod]
    public void Given_GitGraphWithLongBranchName_When_ComputeLayout_Then_BranchLabelStaysInsideViewBox()
    {
        // Arrange
        const string source = """
            gitGraph
                commit id: "init"
                branch feature/very-long-architecture-branch-name
                commit id: "work"
            """;
        MermaidDiagramDocument doc = MermaidParser.Parse(source);

        // Act
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(doc);

        // Assert
        MermaidLayoutText branchText = layout.Texts.First(t => t.Text == "feature/very-long-architecture-branch-name");
        (double labelW, _) = MermaidLayoutEngine.MeasureText(branchText.Text, branchText.FontSize);
        Assert.IsTrue(branchText.X - labelW >= 0, $"GitGraph branch label clipped left: x={branchText.X}, width={labelW}");
    }

    #endregion
}
