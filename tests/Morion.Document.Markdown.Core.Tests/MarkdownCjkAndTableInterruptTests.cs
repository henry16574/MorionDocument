using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 驗證 CJK 標點／字元相鄰強調解析（如 <c>**`Code`**：</c>、<c>**中文**：</c>）與無空行 GFM 表格中斷段落解析之單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownCjkAndTableInterruptTests
{
    /// <summary>
    /// 測試粗體行內程式碼後方緊接全形冒號時，應正確解析為 Strong 強調包裹 CodeInline 節點。
    /// </summary>
    [TestMethod]
    public void Given_BoldInlineCodeBeforeFullwidthColon_When_Parse_Then_ProducesStrongCodeInline()
    {
        // Arrange
        const string markdown = "**`NativeMemory.AlignedAlloc`**：配置對齊緩衝區";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        MarkdownParagraphBlock para = (MarkdownParagraphBlock)doc.Blocks[0];
        Assert.IsInstanceOfType<MarkdownEmphasisInline>(para.Inlines[0]);
        MarkdownEmphasisInline strong = (MarkdownEmphasisInline)para.Inlines[0];
        Assert.AreEqual(MarkdownEmphasisKind.Strong, strong.Kind);
        Assert.IsInstanceOfType<MarkdownCodeInline>(strong.Children[0]);
        Assert.AreEqual("NativeMemory.AlignedAlloc", ((MarkdownCodeInline)strong.Children[0]).Code);
    }

    /// <summary>
    /// 測試粗體文字含括號且後方緊接全形冒號時，應正確解析為 Strong 強調而不殘留原始星號。
    /// </summary>
    [TestMethod]
    public void Given_BoldCjkWithParensBeforeFullwidthColon_When_Parse_Then_ProducesStrongWithoutRawAsterisks()
    {
        // Arrange
        const string markdown = "**增量更新地獄 (Delta Bomb)**：攻擊者發送大量微小補丁";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        MarkdownParagraphBlock para = (MarkdownParagraphBlock)doc.Blocks[0];
        Assert.IsInstanceOfType<MarkdownEmphasisInline>(para.Inlines[0]);
        MarkdownEmphasisInline strong = (MarkdownEmphasisInline)para.Inlines[0];
        Assert.AreEqual(MarkdownEmphasisKind.Strong, strong.Kind);
        Assert.AreEqual("增量更新地獄 (Delta Bomb)", ((MarkdownTextInline)strong.Children[0]).Text);
    }

    /// <summary>
    /// 測試粗體行內程式碼後方緊接中文字元或粗體包裹中文引號時，皆應正確解析為 Strong 強調節點。
    /// </summary>
    [TestMethod]
    [DataRow("**`Span<T>`**配置緩衝區", "Span<T>", true)]
    [DataRow("說明：**「零配置」**模式", "「零配置」", false)]
    public void Given_BoldAdjacentToCjkOrQuotes_When_Parse_Then_ProducesStrongEmphasis(
        string markdown,
        string expectedInner,
        bool expectCodeChild)
    {
        // Arrange
        MarkdownDocument? doc = null;

        // Act
        doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        MarkdownParagraphBlock para = (MarkdownParagraphBlock)doc.Blocks[0];
        MarkdownEmphasisInline? foundStrong = null;
        for (int i = 0; i < para.Inlines.Count; i++)
        {
            if (para.Inlines[i] is MarkdownEmphasisInline em && em.Kind == MarkdownEmphasisKind.Strong)
            {
                foundStrong = em;
                break;
            }
        }

        Assert.IsNotNull(foundStrong);
        if (expectCodeChild)
        {
            Assert.AreEqual(expectedInner, ((MarkdownCodeInline)foundStrong.Children[0]).Code);
        }
        else
        {
            Assert.AreEqual(expectedInner, ((MarkdownTextInline)foundStrong.Children[0]).Text);
        }
    }

    /// <summary>
    /// 測試純 ASCII 語境下不符合 CommonMark 左右翼規範之星號，不得被 CJK 放寬規則誤判為強調。
    /// </summary>
    [TestMethod]
    public void Given_PureAsciiNonFlankingAsterisks_When_Parse_Then_PreservesLiteralAsterisks()
    {
        // Arrange
        const string markdown = "a* \"foo\" *b";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(1, doc.Blocks.Count);
        MarkdownParagraphBlock para = (MarkdownParagraphBlock)doc.Blocks[0];
        Assert.IsInstanceOfType<MarkdownTextInline>(para.Inlines[0]);
        Assert.AreEqual("a* \"foo\" *b", ((MarkdownTextInline)para.Inlines[0]).Text);
    }

    /// <summary>
    /// 測試段落後無空行直接緊接 GFM 管線表格時，段落應正確中斷並獨立解析出 MarkdownTableBlock。
    /// </summary>
    [TestMethod]
    public void Given_GfmTableWithoutPrecedingBlankLine_When_Parse_Then_InterruptsParagraphAndProducesTableBlock()
    {
        // Arrange
        const string markdown = "摘要說明：\n| # | 項目 | 說明 |\n| :---: | :--- | :--- |\n| 1 | `Span<T>` | **零配置** |";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(2, doc.Blocks.Count);
        Assert.IsInstanceOfType<MarkdownParagraphBlock>(doc.Blocks[0]);
        Assert.IsInstanceOfType<MarkdownTableBlock>(doc.Blocks[1]);
        MarkdownTableBlock table = (MarkdownTableBlock)doc.Blocks[1];
        Assert.AreEqual(3, table.Headers.Count);
        Assert.AreEqual(1, table.Rows.Count);
        Assert.AreEqual(MarkdownTableColumnAlignment.Center, table.Alignments[0]);
    }
}
