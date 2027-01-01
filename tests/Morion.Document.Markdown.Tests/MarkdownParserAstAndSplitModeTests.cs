using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 Markdown 區塊／行內語法解析器、具體 AST 語法節點與簡報投影片切分策略列舉之正反面行為。
/// </summary>
[TestClass]
public sealed class MarkdownParserAstAndSplitModeTests
{
    /// <summary>
    /// 測試包含縮排程式碼區塊、引用區塊與原始 HTML 區塊之 Markdown 輸入經 MarkdownBlockParser 解析後，應產生對應強型別區塊節點（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MarkdownWithIndentedCodeQuoteAndHtmlBlock_When_BlockParserParses_Then_EmitsConcreteBlockAstNodes()
    {
        // Arrange
        const string markdown = """
                var x = 42;

            > Quoted note

            <div>custom-block</div>
            """;

        // Act
        MarkdownDocument doc = MarkdownBlockParser.Parse(markdown, MarkdownParseOptions.Default);

        // Assert
        Assert.IsTrue(doc.Blocks.OfType<MarkdownIndentedCodeBlock>().Any(b => b.Code.Contains("var x = 42;", StringComparison.Ordinal)));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownQuoteBlock>().Any(q => q.Blocks.Count == 1));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownHtmlBlock>().Any(h => h.RawHtml.Contains("<div>custom-block</div>", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試傳入違反語意契約之 MaxNestingDepth 選項時，MarkdownBlockParser.Parse 應擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidParseOptions_When_BlockParserParses_Then_ThrowsArgumentException()
    {
        // Arrange
        var invalidOptions = new MarkdownParseOptions { MaxNestingDepth = 0 };

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => MarkdownBlockParser.Parse("# Title", invalidOptions));
    }

    /// <summary>
    /// 測試包含硬換行、原始行內 HTML 與腳註參照之行內文字與語法節點，應能由 MarkdownInlineParser 解析並由 HTML 渲染器安全輸出（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InlineBreakHtmlAndFootnoteNodes_When_ParsedAndRendered_Then_PreservesConcreteInlineAstSemantics()
    {
        // Arrange
        const string inlineSource = "First  \nSecond <span>tag</span>";
        var manualDoc = new MarkdownDocument(
            [
                new MarkdownParagraphBlock(
                [
                    new MarkdownTextInline("Ref"),
                    new MarkdownFootnoteReferenceInline("fn1", Index: 1),
                    new MarkdownLineBreakInline(IsHard: true),
                    new MarkdownHtmlInline("<b>raw</b>")
                ])
            ]);

        // Act
        IReadOnlyList<MarkdownInline> parsed = MarkdownInlineParser.ParseInlines(inlineSource, MarkdownParseOptions.Default);
        string renderedHtml = MarkdownHtmlRenderer.RenderHtml(manualDoc);

        // Assert
        Assert.IsTrue(parsed.OfType<MarkdownLineBreakInline>().Any(b => b.IsHard));
        Assert.IsTrue(parsed.OfType<MarkdownHtmlInline>().Any(h => h.RawHtml == "<span>"));
        Assert.IsTrue(renderedHtml.Contains("<br", StringComparison.Ordinal));
        Assert.IsTrue(renderedHtml.Contains("fnref", StringComparison.OrdinalIgnoreCase) || renderedHtml.Contains("[1]", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試傳入違反語意契約之 MaxInputLength 選項時，MarkdownInlineParser.ParseInlines 應擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidParseOptions_When_InlineParserParses_Then_ThrowsArgumentException()
    {
        // Arrange
        var invalidOptions = new MarkdownParseOptions { MaxInputLength = 0 };

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => MarkdownInlineParser.ParseInlines("hello", invalidOptions));
    }

    /// <summary>
    /// 測試三種 MarkdownSlideSplitMode 切分策略在含一階、二階標題與分隔線之文件上應產生對應數量之投影片（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MultiHeadingMarkdown_When_ConvertedWithEachSlideSplitMode_Then_ProducesExpectedSlideCounts()
    {
        // Arrange
        const string markdown = """
            # Deck Title
            Intro paragraph

            ## Section A
            - Item 1

            ---

            # Closing Slide
            Final summary
            """;

        // Act
        byte[] autoPptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(
            markdown, new MarkdownToPresentationOptions { SplitMode = MarkdownSlideSplitMode.AutoHeadingsOrRule });
        byte[] ruleOnlyPptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(
            markdown, new MarkdownToPresentationOptions { SplitMode = MarkdownSlideSplitMode.HorizontalRuleOnly });
        byte[] h1OnlyPptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(
            markdown, new MarkdownToPresentationOptions { SplitMode = MarkdownSlideSplitMode.TopLevelHeadings });

        // Assert
        int autoSlides = CountPptxSlides(autoPptx);
        int ruleSlides = CountPptxSlides(ruleOnlyPptx);
        int h1Slides = CountPptxSlides(h1OnlyPptx);
        Assert.IsTrue(autoSlides >= h1Slides, $"Auto ({autoSlides}) 應大於或等於 TopLevelHeadings ({h1Slides})。");
        Assert.IsTrue(ruleSlides >= 2, $"HorizontalRuleOnly ({ruleSlides}) 應至少切分為 2 張投影片。");
    }

    /// <summary>
    /// 測試傳入未定義之 MarkdownSlideSplitMode 列舉值時，語意契約驗證與轉換入口應拒絕並擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_UndefinedSlideSplitMode_When_ConvertingToPresentation_Then_FailsContractAndThrowsArgumentException()
    {
        // Arrange
        var invalidOptions = new MarkdownToPresentationOptions { SplitMode = (MarkdownSlideSplitMode)999 };

        // Act
        bool valid = invalidOptions.IsValidSemanticContract(out string? violation);

        // Assert
        Assert.IsFalse(valid);
        Assert.IsNotNull(violation);
        Assert.ThrowsException<ArgumentException>(() =>
            MorionMarkdownDocument.ConvertMarkdownToPresentation("# Slide", invalidOptions));
    }

    private static int CountPptxSlides(byte[] pptxBytes)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return zip.Entries.Count(static e =>
            e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal) &&
            e.FullName.EndsWith(".xml", StringComparison.Ordinal));
    }
}
