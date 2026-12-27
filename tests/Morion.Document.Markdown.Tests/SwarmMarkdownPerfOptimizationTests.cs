using System;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Markdown.Contracts;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown</c> 單通道零中繼字串 HTML5 算繪器與直接 Mermaid SVG/Word 轉換效能最佳化之單元測試套件。
/// </summary>
[TestClass]
public sealed class SwarmMarkdownPerfOptimizationTests
{
    /// <summary>初始化圖形提供者以確保 Word/PPTX 內嵌 SVG 後備 PNG 走真實光柵化路徑。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
    }

    /// <summary>測試獨立 HTML5 轉換於啟用色碼膠囊時，能將正文與獨立行內程式碼色碼轉為膠囊，且不影響超連結內的錨點色碼（正面與邊界測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithProseColorCodeInlineColorAndLinkFragment_When_ConvertMarkdownToHtml_Then_RendersColorPillsOnlyOutsideLinks()
    {
        // Arrange
        const string md = """
            ---
            title: "Fast & Clean HTML5"
            ---

            # Theme Tokens

            Primary accent is #0F6CBD and badge `#10B981`, while [Docs](https://morion.dev/spec#deadbeef) stays a link.
            """;

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(md);

        // Assert
        StringAssert.Contains(html, "<title>Fast &amp; Clean HTML5</title>");
        StringAssert.Contains(html, "data-color-copy=\"#0F6CBD\"");
        StringAssert.Contains(html, "data-color-copy=\"#10B981\"");
        StringAssert.Contains(html, "href=\"https://morion.dev/spec#deadbeef\"");
        Assert.IsFalse(html.Contains("data-color-copy=\"#deadbeef\"", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>測試 WrapStandaloneHtmlDocument 設為 false 時僅輸出乾淨 HTML 片段而不包含 DOCTYPE 與 style 外殼（Switch/條件分支測試）。</summary>
    [TestMethod]
    public void Given_WrapStandaloneHtmlDocumentFalse_When_ConvertMarkdownToHtml_Then_EmitsBodyFragmentWithoutHtmlShell()
    {
        // Arrange
        const string md = "## Fragment Heading\n\nSimple paragraph.";
        var options = new MarkdownToHtmlOptions { WrapStandaloneHtmlDocument = false };

        // Act
        string fragment = MorionMarkdownDocument.ConvertMarkdownToHtml(md, options);

        // Assert
        Assert.IsFalse(fragment.Contains("<!DOCTYPE html>", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(fragment, "<h2>Fragment Heading</h2>");
        StringAssert.Contains(fragment, "<p>Simple paragraph.</p>");
    }

    /// <summary>測試未知語法之 Mermaid 區塊於 HTML5 轉換時安全回退輸出 morion-mermaid-fallback 原始碼區塊（Mermaid Unknown 分支測試）。</summary>
    [TestMethod]
    public void Given_UnknownMermaidDiagramSyntax_When_ConvertMarkdownToHtml_Then_EmitsSafeMermaidFallbackBlock()
    {
        // Arrange
        const string md = """
            ```mermaid
            not_a_known_diagram_type
                foo --> bar
            ```
            """;

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(md);

        // Assert
        StringAssert.Contains(html, "morion-mermaid-fallback");
        StringAssert.Contains(html, "not_a_known_diagram_type");
    }

    /// <summary>測試 RichMarkdownSample 暖機後轉換為獨立 HTML5 的執行緒託管配置大幅低於舊版 144 KB（記憶體配置門檻測試）。</summary>
    [TestMethod]
    public void Given_WarmedUpHtmlConverter_When_ConvertRichMarkdownSampleToHtml_Then_AllocatesUnderSeventyFiveKilobytes()
    {
        // Arrange
        string sample = MarkdownBridgeGoldenSamples.RichMarkdownSample;
        _ = MorionMarkdownDocument.ConvertMarkdownToHtml(sample);
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(sample);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Assert
        StringAssert.Contains(html, "<svg");
        Assert.IsTrue(allocatedBytes < 75_000L, $"Expected steady-state RichDoc HTML allocation < 75 KB, actual={allocatedBytes:N0} B.");
    }

    /// <summary>測試 RichMarkdownSample 暖機後轉換為 Word (.docx) 通過 OpenXmlValidator 零錯誤且消除舊版 6.86 MB PDF 繞路配置（端到端效能與合規測試）。</summary>
    [TestMethod]
    public void Given_WarmedUpWordConverter_When_ConvertRichMarkdownSampleToWord_Then_PassesOpenXmlValidatorUnderOnePointFiveMegabytes()
    {
        // Arrange
        string sample = MarkdownBridgeGoldenSamples.RichMarkdownSample;
        _ = MorionMarkdownDocument.ConvertMarkdownToWord(sample);
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        // Act
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(sample);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Assert
        using var ms = new MemoryStream(docx, writable: false);
        using var doc = WordprocessingDocument.Open(ms, isEditable: false);
        var errors = new OpenXmlValidator().Validate(doc).ToList();
        Assert.AreEqual(0, errors.Count, string.Join(" | ", errors.Select(e => e.Description)));
        Assert.IsTrue(allocatedBytes < 1_500_000L, $"Expected steady-state RichDoc Word allocation < 1.5 MB, actual={allocatedBytes:N0} B.");
    }
}
