using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown.Core</c> 原生 LaTeX 數學公式 AST（<see cref="MarkdownMathBlock"/>、<see cref="MarkdownMathInline"/>）、貨幣防誤判與安全 HTML 輸出。
/// </summary>
[TestClass]
public sealed class MarkdownMathParserAndHtmlTests
{
    /// <summary>驗證單行 <c>$$...$$</c>、多行 <c>$$</c> 區塊以及 <c>```math</c> 圍欄皆解析為 <see cref="MarkdownMathBlock"/>。</summary>
    [TestMethod]
    public void Given_DisplayAndFencedMathBlocks_When_Parsed_Then_ProducesMarkdownMathBlocks()
    {
        // Arrange
        const string markdown = """
            $$E = mc^2$$

            $$
            \int_{0}^{1} x^2 \, dx = \frac{1}{3}
            $$

            ```math
            a^2 + b^2 = c^2
            ```
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        Assert.AreEqual(3, doc.Blocks.Count);
        Assert.AreEqual("E = mc^2", ((MarkdownMathBlock)doc.Blocks[0]).Latex);
        Assert.AreEqual(@"\int_{0}^{1} x^2 \, dx = \frac{1}{3}", ((MarkdownMathBlock)doc.Blocks[1]).Latex);
        Assert.AreEqual("a^2 + b^2 = c^2", ((MarkdownMathBlock)doc.Blocks[2]).Latex);
    }

    /// <summary>驗證行內公式 <c>$...$</c> 正確解析，而價格寫法 <c>$100 and $200</c> 與跳脫 <c>\$x$</c> 不會誤判為公式。</summary>
    [TestMethod]
    public void Given_InlineMathAndCurrencyStrings_When_Parsed_Then_ParsesMathWithoutFalsePositives()
    {
        // Arrange
        const string markdown = @"Costs $100 and $200. Inline $x_1 + y_2 = z$ with escaped \$a$ plus `not $math$`.";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);

        // Assert
        var para = (MarkdownParagraphBlock)doc.Blocks[0];
        MarkdownMathInline[] mathNodes = para.Inlines.OfType<MarkdownMathInline>().ToArray();
        Assert.AreEqual(1, mathNodes.Length);
        Assert.AreEqual("x_1 + y_2 = z", mathNodes[0].Latex);
    }

    /// <summary>驗證 <see cref="MarkdownParseOptions.CommonMarkStrict"/> 會停用數學公式語法擴充。</summary>
    [TestMethod]
    public void Given_CommonMarkStrict_When_ParsedMathSyntax_Then_DisablesMathAst()
    {
        // Arrange
        const string markdown = "$$E = mc^2$$\n\nInline $a + b$.";

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown, MarkdownParseOptions.CommonMarkStrict);

        // Assert
        Assert.AreEqual(0, doc.Blocks.OfType<MarkdownMathBlock>().Count());
        var para = (MarkdownParagraphBlock)doc.Blocks[^1];
        Assert.AreEqual(0, para.Inlines.OfType<MarkdownMathInline>().Count());
    }

    /// <summary>驗證數學公式轉換為 HTML5 時進行嚴格 XSS 編碼且在純文字模式下保留運算式。</summary>
    [TestMethod]
    public void Given_MathWithHtmlChars_When_RenderedToHtmlAndPlainText_Then_EncodesHtmlSafely()
    {
        // Arrange
        const string markdown = """
            $x < y & z > 0$

            $$
            f(x) = x + 1
            $$
            """;

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);
        string html = MorionMarkdown.ToHtml(doc);
        string plain = MorionMarkdown.ToPlainText(doc);

        // Assert
        StringAssert.Contains(html, "<span class=\"morion-math-inline\" data-math-display=\"inline\">x &lt; y &amp; z &gt; 0</span>");
        StringAssert.Contains(html, "<div class=\"morion-math-block\" data-math-display=\"block\">f(x) = x + 1</div>");
        StringAssert.Contains(plain, "x < y & z > 0");
        StringAssert.Contains(plain, "f(x) = x + 1");
    }
}
