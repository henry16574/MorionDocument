using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.ColorCodes;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown.Core</c> 之 <see cref="MarkdownColorCodeEngine"/>、<see cref="ColorCodeMatch"/> 與 <see cref="MorionMarkdownPipeline"/> 正反面與熱路徑零配置測試。
/// </summary>
[TestClass]
public sealed class MarkdownColorCodeAndPipelineTests
{
    /// <summary>
    /// 測試 <see cref="MarkdownColorCodeEngine.ContainsColorCode"/>、<see cref="MarkdownColorCodeEngine.FindMatches"/> 與 <see cref="ColorCodeMatch.ToStandardHex"/> 能正確解析行內色碼（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_TextWithHexAndRgbColorCodes_When_ContainsColorCodeAndFindMatches_Then_ExtractsNormalizedHexColors()
    {
        // Arrange
        const string input = "Primary `#2563EB` and accent `rgb(16, 185, 129)` tokens.";

        // Act
        bool hasColors = MarkdownColorCodeEngine.ContainsColorCode(input);
        IReadOnlyList<ColorCodeMatch> matches = MarkdownColorCodeEngine.FindMatches(input);

        // Assert
        Assert.IsTrue(hasColors);
        Assert.AreEqual(2, matches.Count);
        Assert.AreEqual("#2563EB", matches[0].ToStandardHex());
        Assert.AreEqual("#10B981", matches[1].ToStandardHex());
        Assert.IsTrue(matches[0].IsValidSemanticContract(out _));
    }

    /// <summary>
    /// 測試 <see cref="MarkdownColorCodeEngine.TryParseExact"/> 面對非法色碼字串時於暖機後達成 0 bytes 託管配置並安全回傳 false（反面與零配置測試）
    /// </summary>
    [TestMethod]
    public void Given_InvalidColorSpan_When_TryParseExactAfterWarmup_Then_ReturnsFalseWithZeroAllocation()
    {
        // Arrange
        ReadOnlySpan<char> invalidSpan = "#GGGGGG".AsSpan();
        _ = MarkdownColorCodeEngine.TryParseExact(invalidSpan, out _);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool ok = MarkdownColorCodeEngine.TryParseExact(invalidSpan, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        bool containsInPlain = MarkdownColorCodeEngine.ContainsColorCode("Plain text without any color codes.");

        // Assert
        Assert.IsFalse(ok);
        Assert.IsFalse(containsInPlain);
        Assert.AreEqual(0L, allocated, "TryParseExact 失敗退回熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="MorionMarkdownPipeline"/> 的 <c>Default</c> 與 <c>CommonMarkStrict</c> 執行個體呼叫 <c>ToHtml</c> 與 <c>ToPlainText</c> 之行為差異（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_GfmTableMarkdown_When_RenderedByDefaultAndCommonMarkStrictPipelines_Then_DefaultRendersTableAndStrictTreatsAsParagraph()
    {
        // Arrange
        const string gfmTable = "| ColA | ColB |\n| --- | --- |\n| 1 | 2 |";
        MorionMarkdownPipeline defaultPipeline = MorionMarkdownPipeline.Default;
        MorionMarkdownPipeline strictPipeline = MorionMarkdownPipeline.CommonMarkStrict;

        // Act
        MarkdownDocument parsedDoc = defaultPipeline.Parse(gfmTable);
        string htmlFromString = defaultPipeline.ToHtml(gfmTable);
        string htmlFromDoc = defaultPipeline.ToHtml(parsedDoc);
        string strictHtml = strictPipeline.ToHtml(gfmTable);
        string plain = defaultPipeline.ToPlainText(parsedDoc);

        // Assert
        StringAssert.Contains(htmlFromString, "<table");
        Assert.AreEqual(htmlFromString, htmlFromDoc);
        Assert.IsFalse(strictHtml.Contains("<table", StringComparison.Ordinal));
        StringAssert.Contains(plain, "ColA");
    }

    /// <summary>
    /// 測試文件同時包含參考連結定義與 25,000 層平衡無目標方括號時，解析器不會產生二次方子字串配置且於線性時間完成（反面 DoS 與記憶體回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithReferenceDefinitionsAndDeepBalancedBrackets_When_Parsed_Then_CompletesInLinearTimeWithoutQuadraticAllocation()
    {
        // Arrange
        string markdown = "[spec]: /docs/architecture\n\n" + new string('[', 25_000) + new string(']', 25_000) + "\n\nSee [spec].";
        _ = MorionMarkdown.Parse("[warm]: /w\n\n[[x]] [warm]");

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();

        // Act
        MarkdownDocument doc = MorionMarkdown.Parse(markdown);
        double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        // Assert
        Assert.AreEqual(2, doc.Blocks.Count);
        Assert.IsTrue(elapsedMs < 500.0, $"預期線性時間 (<500ms)，實際耗時 {elapsedMs:F1}ms。");
        Assert.IsTrue(allocatedBytes < 20_000_000L, $"不得產生 O(N^2) 子字串配置，實際配置 {allocatedBytes} bytes。");
    }
}
