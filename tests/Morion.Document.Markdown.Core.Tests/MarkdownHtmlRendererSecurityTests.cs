using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Rendering;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// HTML5 安全算繪、XSS 原始標籤轉義、危險 URL 協定封鎖、Mermaid 算繪切換與色碼膠囊整合之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownHtmlRendererSecurityTests
{
    /// <summary>驗證各種空白與控制字元混淆之危險 URL 協定皆被 <see cref="MarkdownHtmlRenderer.IsDangerousUrl"/> 偵測封鎖。</summary>
    [DataTestMethod]
    [DataRow("javascript:alert(1)", true)]
    [DataRow("  JaVaScRiPt:alert(1)", true)]
    [DataRow("java\tscript:alert(1)", true)]
    [DataRow("&#106;avascript:alert(1)", true)]
    [DataRow("vbscript:msgbox(1)", true)]
    [DataRow("data:text/html,<script>alert(1)</script>", true)]
    [DataRow("data:image/svg+xml,<svg onload=alert(1)>", true)]
    [DataRow("https://morion.example.dev/docs", false)]
    [DataRow("mailto:support@morion.example.dev", false)]
    [DataRow("/relative/path#section", false)]
    public void Given_CandidateUrls_When_CheckingIsDangerousUrl_Then_ReturnsExpectedClassification(
        string candidateUrl,
        bool expectedDangerous)
    {
        // Arrange
        // Act
        bool isDangerous = MarkdownHtmlRenderer.IsDangerousUrl(candidateUrl);

        // Assert
        Assert.AreEqual(expectedDangerous, isDangerous);
    }

    /// <summary>驗證預設安全模式下原始 HTML 區塊與行內標籤皆被轉義，且危險連結與圖片均被中和。</summary>
    [TestMethod]
    public void Given_UntrustedHtmlAndDangerousLinks_When_RenderedWithDefaultOptions_Then_NeutralizesXssPayloads()
    {
        // Arrange
        const string markdown = """
            <script>alert('block')</script>

            Safe text <span onclick="steal()">inline</span> [bad](java&#x09;script:alert(1)) [bad2](<java	script:alert(1)>) ![pic](data:image/svg+xml,<svg/>) [ok](https://morion.example.dev)
            """;

        // Act
        string html = MorionMarkdown.ToHtml(markdown);

        // Assert
        Assert.IsFalse(html.Contains("<script>", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("<span onclick=", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("href=\"java", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("src=\"data:image/svg+xml", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "&lt;script&gt;alert(&#39;block&#39;)&lt;/script&gt;");
        StringAssert.Contains(html, "class=\"morion-blocked-link\"");
        StringAssert.Contains(html, "class=\"morion-blocked-image\"");
        StringAssert.Contains(html, "<a href=\"https://morion.example.dev\">ok</a>");
    }

    /// <summary>驗證明確停用 <see cref="MarkdownHtmlRenderOptions.DisableRawHtml"/> 時可保留原始 HTML 輸出。</summary>
    [TestMethod]
    public void Given_RawHtmlInput_When_DisableRawHtmlIsFalse_Then_PreservesRawHtml()
    {
        // Arrange
        const string markdown = "<div class=\"custom-box\">Hello</div>";
        var renderOptions = MarkdownHtmlRenderOptions.Default with
        {
            DisableRawHtml = false
        };

        // Act
        string html = MorionMarkdown.ToHtml(markdown, renderOptions: renderOptions);

        // Assert
        StringAssert.Contains(html, "<div class=\"custom-box\">Hello</div>");
    }

    /// <summary>驗證 <see cref="MarkdownHtmlRenderOptions.RenderMermaidAsSvg"/> 可在向量 SVG 卡片與程式碼圍欄之間切換。</summary>
    [TestMethod]
    public void Given_MermaidDiagramMarkdown_When_TogglingRenderMermaidAsSvg_Then_SwitchesBetweenCardAndCodePre()
    {
        // Arrange
        const string markdown = """
            ```mermaid
            flowchart LR
                A[Parse] --> B[Render]
            ```
            """;
        var svgOptions = MarkdownHtmlRenderOptions.Default with { RenderMermaidAsSvg = true };
        var codeOptions = MarkdownHtmlRenderOptions.Default with { RenderMermaidAsSvg = false };

        // Act
        string svgHtml = MorionMarkdown.ToHtml(markdown, renderOptions: svgOptions);
        string codeHtml = MorionMarkdown.ToHtml(markdown, renderOptions: codeOptions);

        // Assert
        StringAssert.Contains(svgHtml, "morion-mermaid-card");
        StringAssert.Contains(svgHtml, "<svg");
        StringAssert.Contains(codeHtml, "<pre><code class=\"language-mermaid\">");
        Assert.IsFalse(codeHtml.Contains("<svg", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>驗證啟用 <see cref="MarkdownHtmlRenderOptions.EnableColorPills"/> 與 <see cref="MarkdownHtmlRenderOptions.SoftBreakAsHardBreak"/> 之算繪結果。</summary>
    [TestMethod]
    public void Given_ColorCodesAndSoftBreaks_When_RenderedWithColorPillsAndHardBreak_Then_FormatsCorrectly()
    {
        // Arrange
        const string markdown = "Line one #0078D4\nLine two `#10B981`";
        var renderOptions = MarkdownHtmlRenderOptions.Default with
        {
            EnableColorPills = true,
            SoftBreakAsHardBreak = true,
            ColorPillCopyLabel = "複製色碼",
            ColorPillCopiedLabel = "已複製"
        };

        // Act
        string html = MorionMarkdown.ToHtml(markdown, renderOptions: renderOptions);

        // Assert
        StringAssert.Contains(html, "<br />");
        StringAssert.Contains(html, "class=\"morion-color-pill\"");
        StringAssert.Contains(html, "data-label-copy=\"複製色碼\"");
        StringAssert.Contains(html, "data-label-copied=\"已複製\"");
    }
}
