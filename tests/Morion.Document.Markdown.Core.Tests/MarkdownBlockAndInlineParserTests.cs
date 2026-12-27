using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// CommonMark、GFM、擴充區塊與行內語法解析器之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownBlockAndInlineParserTests
{
    private static readonly MarkdownTableColumnAlignment[] s_expectedAlignments =
    [
        MarkdownTableColumnAlignment.Left,
        MarkdownTableColumnAlignment.Center,
        MarkdownTableColumnAlignment.Right,
        MarkdownTableColumnAlignment.None
    ];

    /// <summary>驗證 YAML Front Matter、ATX 與 Setext 標題以及主題分隔線解析正確。</summary>
    [TestMethod]
    public void Given_YamlAndHeadingsAndThematicBreak_When_Parsed_Then_BuildsExpectedBlocks()
    {
        // Arrange
        const string markdown = """
            ---
            author: Morion
            ---

            ## ATX Title

            Setext H1
            ===

            Setext H2
            ---

            ***
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual("author: Morion", doc.YamlFrontMatter);
        Assert.AreEqual(4, doc.Blocks.Count);
        Assert.AreEqual(2, ((MarkdownHeadingBlock)doc.Blocks[0]).Level);
        Assert.AreEqual(1, ((MarkdownHeadingBlock)doc.Blocks[1]).Level);
        Assert.AreEqual(2, ((MarkdownHeadingBlock)doc.Blocks[2]).Level);
        Assert.IsInstanceOfType<MarkdownThematicBreakBlock>(doc.Blocks[3]);
    }

    /// <summary>驗證圍欄程式碼區塊能保留 <c>startline=N</c> 並依設定決定是否轉換 Mermaid 圖表區塊。</summary>
    [TestMethod]
    public void Given_FencedCodeAndMermaidBlocks_When_ParsedWithOptions_Then_HonorsStartLineAndMermaidFlag()
    {
        // Arrange
        const string markdown = """
            ~~~csharp startline=15
            var x = 1;
            ~~~

            ```mermaid
            flowchart TD
                A[Start] --> B[End]
            ```
            """;

        // Act
        MarkdownDocument defaultDoc = MorionMarkdown.Parse(markdown, MarkdownParseOptions.Default);
        MarkdownDocument strictDoc = MorionMarkdown.Parse(markdown, MarkdownParseOptions.CommonMarkStrict);

        // Assert
        var codeBlock = (MarkdownFencedCodeBlock)defaultDoc.Blocks[0];
        Assert.AreEqual("csharp", codeBlock.Language);
        Assert.AreEqual(15, codeBlock.StartLineNumber);
        Assert.AreEqual('~', codeBlock.FenceChar);
        Assert.IsInstanceOfType<MarkdownDiagramBlock>(defaultDoc.Blocks[1]);
        Assert.IsInstanceOfType<MarkdownFencedCodeBlock>(strictDoc.Blocks[1]);
    }

    /// <summary>驗證五種 GitHub Alerts 與巢狀引用區塊皆可正確解析。</summary>
    [DataTestMethod]
    [DataRow("[!NOTE]", MarkdownAlertKind.Note)]
    [DataRow("[!TIP]", MarkdownAlertKind.Tip)]
    [DataRow("[!IMPORTANT]", MarkdownAlertKind.Important)]
    [DataRow("[!WARNING]", MarkdownAlertKind.Warning)]
    [DataRow("[!CAUTION]", MarkdownAlertKind.Caution)]
    public void Given_GitHubAlertBlockquote_When_Parsed_Then_ProducesMatchingAlertKind(
        string marker,
        MarkdownAlertKind expectedKind)
    {
        // Arrange
        string markdown = $"> {marker}\n> Nested > inner quote\n> > deep line";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        var alert = (MarkdownAlertBlock)doc.Blocks[0];
        Assert.AreEqual(expectedKind, alert.Kind);
        Assert.IsTrue(alert.Blocks.Count >= 1);
    }

    /// <summary>驗證 GFM 管線表格支援欄位對齊與跳脫管線字元。</summary>
    [TestMethod]
    public void Given_GfmTableWithEscapedPipesAndAlignments_When_Parsed_Then_PreservesColumnsAndAlignments()
    {
        // Arrange
        const string markdown = """
            | Left | Center | Right | Default |
            | :--- | :---: | ---: | --- |
            | a \| b | `x|y` | 42 | plain |
            | short |
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var table = (MarkdownTableBlock)doc.Blocks[0];
        Assert.AreEqual(4, table.Headers.Count);
        CollectionAssert.AreEqual(s_expectedAlignments, table.Alignments.ToArray());
        Assert.AreEqual(2, table.Rows.Count);
        Assert.AreEqual(4, table.Rows[1].Count);
        Assert.AreEqual("a | b", ((MarkdownTextInline)table.Rows[0][0].Inlines[0]).Text);
        Assert.AreEqual("x|y", ((MarkdownCodeInline)table.Rows[0][1].Inlines[0]).Code);
    }

    /// <summary>驗證任務核取清單、有序清單、定義清單與腳註收集。</summary>
    [TestMethod]
    public void Given_ListsTaskListsDefinitionListAndFootnotes_When_Parsed_Then_BuildsStructuredAst()
    {
        // Arrange
        const string markdown = """
            3. Ordered first
            4. Ordered second

            - [x] Done task
            - [ ] Pending task

            Morion
            : Pure .NET 10 engine[^note1]

            [^note1]: Footnote detail line.
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var orderedList = (MarkdownListBlock)doc.Blocks[0];
        Assert.IsTrue(orderedList.IsOrdered);
        Assert.AreEqual(3, orderedList.StartNumber);
        Assert.AreEqual(2, orderedList.Items.Count);

        var taskList = (MarkdownListBlock)doc.Blocks[1];
        Assert.IsFalse(taskList.IsOrdered);
        Assert.IsTrue(taskList.Items[0].IsTask);
        Assert.IsTrue(taskList.Items[0].IsChecked == true);
        Assert.IsTrue(taskList.Items[1].IsTask);
        Assert.IsTrue(taskList.Items[1].IsChecked == false);

        var defList = (MarkdownDefinitionListBlock)doc.Blocks[2];
        Assert.AreEqual(1, defList.Items.Count);
        Assert.IsTrue(doc.FootnoteDefinitions.ContainsKey("note1"));
    }

    /// <summary>驗證多反引號行內程式碼、強調組合、擴充裝飾、HTML 實體與參考式連結。</summary>
    [TestMethod]
    public void Given_RichInlineSyntaxAndEntities_When_Parsed_Then_ProducesExpectedInlineNodes()
    {
        // Arrange
        const string markdown = """
            ``code with ` backtick`` *em* **strong** ~~del~~ ==mark== H~2~O x^2^ &mdash; &#x1F680; \*escaped\* [Go][home]

            [home]: https://morion.example.dev "Home Title"
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var para = (MarkdownParagraphBlock)doc.Blocks[0];
        Assert.IsTrue(para.Inlines.OfType<MarkdownCodeInline>().Any(c => c.Code == "code with ` backtick"));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Emphasis));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Strong));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Strikethrough));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Highlight));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Subscript));
        Assert.IsTrue(para.Inlines.OfType<MarkdownEmphasisInline>().Any(e => e.Kind == MarkdownEmphasisKind.Superscript));

        string combinedText = string.Concat(para.Inlines.OfType<MarkdownTextInline>().Select(t => t.Text));
        StringAssert.Contains(combinedText, "\u2014");
        StringAssert.Contains(combinedText, "\U0001F680");
        StringAssert.Contains(combinedText, "*escaped*");

        MarkdownLinkInline link = para.Inlines.OfType<MarkdownLinkInline>().Single();
        Assert.AreEqual("https://morion.example.dev", link.Url);
        Assert.AreEqual("Home Title", link.Title);
        Assert.AreEqual("home", link.ReferenceLabel);
    }

    /// <summary>驗證嚴格 <see cref="MarkdownParseOptions.CommonMarkStrict"/> 模式會停用 GFM 與擴充語法。</summary>
    [TestMethod]
    public void Given_ExtensionsInput_When_ParsedWithCommonMarkStrict_Then_TreatsExtensionsAsPlainText()
    {
        // Arrange
        const string markdown = "~~del~~ ==mark== H~2~O E^2^ https://morion.example.dev";

        // Act
        MarkdownDocument doc = MorionMarkdownPipeline.CommonMarkStrict.Parse(markdown);

        // Assert
        var para = (MarkdownParagraphBlock)doc.Blocks[0];
        Assert.IsFalse(para.Inlines.OfType<MarkdownEmphasisInline>().Any());
        Assert.IsFalse(para.Inlines.OfType<MarkdownLinkInline>().Any());
    }

    /// <summary>驗證超過 <see cref="MarkdownParseOptions.MaxNestingDepth"/> 與 <see cref="MarkdownParseOptions.MaxInputLength"/> 時會平緩收斂且不發生堆疊溢位。</summary>
    [TestMethod]
    public void Given_DeeplyNestedAndOversizedInput_When_ParsedWithTightLimits_Then_DegradesSafelyWithoutOverflow()
    {
        // Arrange
        var options = new MarkdownParseOptions
        {
            MaxNestingDepth = 3,
            MaxInputLength = 40
        };
        string deepQuote = string.Join(' ', Enumerable.Repeat(">", 20)) + " trailing-content-beyond-limit";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(deepQuote, options);
        string plain = MorionMarkdown.ToPlainText(doc);

        // Assert
        Assert.IsTrue(doc.Blocks.Count >= 1);
        Assert.IsTrue(plain.Length <= 40);
    }
}
