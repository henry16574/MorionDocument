using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.ColorCodes;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// <see cref="Morion.Document.Markdown.Core"/> 色碼引擎與 HTML 膠囊後處理器之決定性單元測試。
/// </summary>
[TestClass]
public sealed class ColorCodeEngineAndHtmlRendererTests
{
    /// <summary>
    /// 測試各種合法 Hex、RGB、RGBA、HSL 與 HSLA 色碼字串透過 <see cref="MarkdownColorCodeEngine.TryParseExact"/> 解析時應回傳精確色彩通道與格式列舉（正面測試）
    /// </summary>
    [DataTestMethod]
    [DataRow("#F0A", 255, 255, 0, 170, ColorCodeFormat.Hex3)]
    [DataRow("#0078D4", 255, 0, 120, 212, ColorCodeFormat.Hex6)]
    [DataRow("#80123456", 128, 18, 52, 86, ColorCodeFormat.Hex8Argb)]
    [DataRow("rgb(12, 34, 56)", 255, 12, 34, 56, ColorCodeFormat.Rgb)]
    [DataRow("rgba(12 34 56 / 50%)", 128, 12, 34, 56, ColorCodeFormat.Rgba)]
    [DataRow("hsl(0.5turn, 100%, 50%)", 255, 0, 255, 255, ColorCodeFormat.Hsl)]
    [DataRow("hsla(120deg, 100%, 50%, 0.5)", 128, 0, 255, 0, ColorCodeFormat.Hsla)]
    public void Given_ValidColorCodes_When_TryParseExact_Then_ReturnsExpectedChannelsAndContract(
        string raw,
        int expectedA,
        int expectedR,
        int expectedG,
        int expectedB,
        ColorCodeFormat expectedFormat)
    {
        // Arrange
        _ = raw;

        // Act
        bool ok = MarkdownColorCodeEngine.TryParseExact(raw.AsSpan(), out ColorCodeMatch match);

        // Assert
        Assert.IsTrue(ok);
        Assert.AreEqual((byte)expectedA, match.A);
        Assert.AreEqual((byte)expectedR, match.R);
        Assert.AreEqual((byte)expectedG, match.G);
        Assert.AreEqual((byte)expectedB, match.B);
        Assert.AreEqual(expectedFormat, match.Format);
        Assert.IsTrue(match.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>
    /// 測試掃描含圍欄程式碼區塊與網址錨點之 Markdown 時應略過非色碼片段並僅擷取真實行內色碼（反面過濾測試）
    /// </summary>
    [TestMethod]
    public void Given_MarkdownWithCodeFencesAndUrls_When_ScanningSkippingCodeFences_Then_ExcludesNonColorTokens()
    {
        // Arrange
        const string markdown = """
            Use `#0078D4` or https://example.com/#112233 and `foo#112233`.
            ```css
            .ignored { color: #FF0000; }
            ```
            Final accent: rgb(10, 20, 30)
            """;

        // Act
        IReadOnlyList<ColorCodeMatch> matches = MarkdownColorCodeEngine.FindMatchesSkippingCodeFences(markdown);

        // Assert
        Assert.AreEqual(2, matches.Count);
        Assert.AreEqual("#0078D4", matches[0].RawText);
        Assert.AreEqual("rgb(10, 20, 30)", matches[1].RawText);
        Assert.IsTrue(MarkdownColorCodeEngine.ContainsColorCodeSkippingCodeFences(markdown));
    }

    /// <summary>
    /// 測試 HTML 色碼膠囊後處理器應正確跳脫自訂屬性字元並保留 <c>&lt;pre&gt;</c> 與連結標籤不受污染（正面與安全測試）
    /// </summary>
    [TestMethod]
    public void Given_HtmlWithProtectedBlocksAndCopyLabels_When_EnhanceCalled_Then_EscapesAttributesAndPreservesCodeBlocks()
    {
        // Arrange
        const string html = "<p>Primary <code>#0078D4</code> &amp; text rgba(0, 120, 212, 0.5)</p><pre><code>#ABCDEF</code></pre><a href=\"#123456\">#123456</a>";

        // Act
        string enhanced = MarkdownColorPillHtmlRenderer.Enhance(html, copyLabel: "Copy \"&\"", copiedLabel: "Done");

        // Assert
        StringAssert.Contains(enhanced, "class=\"morion-color-pill\"");
        StringAssert.Contains(enhanced, "background-color:rgb(0, 120, 212);");
        StringAssert.Contains(enhanced, "background-color:rgba(0, 120, 212, 0.502);");
        StringAssert.Contains(enhanced, "data-label-copy=\"Copy &quot;&amp;&quot;\"");
        StringAssert.Contains(enhanced, "<pre><code>#ABCDEF</code></pre>");
        StringAssert.Contains(enhanced, "<a href=\"#123456\">#123456</a>");
    }
}
