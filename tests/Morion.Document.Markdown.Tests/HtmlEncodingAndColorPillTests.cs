using System;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Forward;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 HTML5 色彩膠囊候選快速篩選與 SIMD HTML/XML 跳脫之正向與邊界正確性。
/// </summary>
[TestClass]
public sealed class HtmlEncodingAndColorPillTests
{
    /// <summary>驗證括號敘述後方之 rgb/rgba/hsl/hsla 與十六進位色碼皆正確渲染色彩膠囊。</summary>
    [TestMethod]
    [DataRow("Accent #0F6CBD in text", "morion-color-pill")]
    [DataRow("Note (with paren) and rgb(15, 108, 189) here", "morion-color-pill")]
    [DataRow("Alpha rgba(255, 0, 128, 0.5) swatch", "morion-color-pill")]
    [DataRow("Hue hsl(210, 80%, 50%) swatch", "morion-color-pill")]
    [DataRow("Hue hsla(120, 60%, 40%, 0.75) swatch", "morion-color-pill")]
    public void Given_MarkdownWithColorToken_When_ConvertedToHtml_Then_RendersColorPill(string markdown, string expectedClass)
    {
        // Arrange
        var options = new MarkdownToHtmlOptions { WrapStandaloneHtmlDocument = false, EnableColorPills = true };

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(markdown, options);

        // Assert
        StringAssert.Contains(html, expectedClass, StringComparison.Ordinal);
    }

    /// <summary>驗證一般含 r/h/括號文字與 URL 片段不會誤觸發色彩膠囊。</summary>
    [TestMethod]
    [DataRow("Regular prose with headers (overview) and references.")]
    [DataRow("Visit https://example.com/#0F6CBD for docs.")]
    public void Given_MarkdownWithoutStandaloneColorToken_When_ConvertedToHtml_Then_DoesNotRenderColorPill(string markdown)
    {
        // Arrange
        var options = new MarkdownToHtmlOptions { WrapStandaloneHtmlDocument = false, EnableColorPills = true };

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(markdown, options);

        // Assert
        Assert.IsFalse(html.Contains("morion-color-pill", StringComparison.Ordinal));
    }

    /// <summary>驗證 ASCII 特殊字元、Latin-1 與 UTF-16 代理對在 HTML/XML 編碼下正確跳脫且剔除非法控制字元。</summary>
    [TestMethod]
    public void Given_SpecialUnicodeAndControlChars_When_EncodedForHtmlAndXml_Then_ProducesValidEscapedOutput()
    {
        // Arrange
        const string input = "A&B <C> \"D\" 'E' \u00A9 \uD83D\uDE00\u0007";
        var htmlSb = new StringBuilder();
        var xmlSb = new StringBuilder();

        // Act
        MarkdownToHtmlConverter.AppendHtmlEncoded(htmlSb, input.AsSpan());
        MermaidDirectSvgWriter.AppendXmlEncodedStripControls(xmlSb, input.AsSpan());

        // Assert
        Assert.AreEqual("A&amp;B &lt;C&gt; &quot;D&quot; &#39;E&#39; &#169; &#128512;\u0007", htmlSb.ToString());
        Assert.AreEqual("A&amp;B &lt;C&gt; &quot;D&quot; &#39;E&#39; &#169; &#128512;", xmlSb.ToString());
    }
}
