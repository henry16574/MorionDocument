using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// <see cref="Morion.Document.Markdown.Core"/> 契約選項驗證、System.Text.Json NativeAOT 序列化與黃金樣本之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownContractAndGoldenSampleTests
{
    /// <summary>驗證預設選項與嚴格 CommonMark 選項皆通過語義契約驗證。</summary>
    [TestMethod]
    public void Given_DefaultAndStrictOptions_When_ValidatingContracts_Then_AllReturnValid()
    {
        // Arrange
        MarkdownParseOptions defaultParse = MarkdownParseOptions.Default;
        MarkdownParseOptions strictParse = MarkdownParseOptions.CommonMarkStrict;
        MarkdownHtmlRenderOptions defaultRender = MarkdownHtmlRenderOptions.Default;
        MermaidLayoutOptions defaultLayout = MermaidLayoutOptions.Default;

        // Act
        bool parseOk = defaultParse.IsValidSemanticContract(out string? parseViolation);
        bool strictOk = strictParse.IsValidSemanticContract(out string? strictViolation);
        bool renderOk = defaultRender.IsValidSemanticContract(out string? renderViolation);
        bool layoutOk = defaultLayout.IsValidSemanticContract(out string? layoutViolation);

        // Assert
        Assert.IsTrue(parseOk, parseViolation);
        Assert.IsTrue(strictOk, strictViolation);
        Assert.IsTrue(renderOk, renderViolation);
        Assert.IsTrue(layoutOk, layoutViolation);
    }

    /// <summary>驗證無效之解析與排版邊界參數會回傳明確契約錯誤碼。</summary>
    [DataTestMethod]
    [DataRow(0, 1000, "MARKDOWN_PARSE_INVALID_NESTING_DEPTH")]
    [DataRow(513, 1000, "MARKDOWN_PARSE_INVALID_NESTING_DEPTH")]
    [DataRow(64, 0, "MARKDOWN_PARSE_INVALID_INPUT_LENGTH")]
    [DataRow(64, 64_000_001, "MARKDOWN_PARSE_INVALID_INPUT_LENGTH")]
    public void Given_OutOfRangeParseOptions_When_ValidatingContract_Then_ReturnsExpectedErrorCode(
        int maxNestingDepth,
        int maxInputLength,
        string expectedCode)
    {
        // Arrange
        var options = new MarkdownParseOptions
        {
            MaxNestingDepth = maxNestingDepth,
            MaxInputLength = maxInputLength
        };

        // Act
        bool valid = options.IsValidSemanticContract(out string? violation);

        // Assert
        Assert.IsFalse(valid);
        Assert.IsNotNull(violation);
        StringAssert.Contains(violation, expectedCode);
    }

    /// <summary>驗證無效的 HTML 算繪選項會導致管線建構失敗並擲出 <see cref="ArgumentException"/>。</summary>
    [TestMethod]
    public void Given_InvalidHtmlRenderOptions_When_CreatingPipeline_Then_ThrowsArgumentException()
    {
        // Arrange
        var invalidRender = MarkdownHtmlRenderOptions.Default with
        {
            ColorPillCopyLabel = "   "
        };

        // Act & Assert
        ArgumentException ex = Assert.ThrowsException<ArgumentException>(() =>
            new MorionMarkdownPipeline(MarkdownParseOptions.Default, invalidRender));
        StringAssert.Contains(ex.Message, "MARKDOWN_RENDER_INVALID_COPY_LABEL");
    }

    /// <summary>驗證透過 <see cref="MarkdownCoreJsonContext"/> 執行 NativeAOT 零反射 JSON 往返序列化。</summary>
    [TestMethod]
    public void Given_GoldenContractsAndMermaidModels_When_RoundTrippingWithSourceGenJson_Then_PreservesValues()
    {
        // Arrange
        MarkdownParseOptions parseOptions = MarkdownParseOptions.CommonMarkStrict;
        MermaidDiagramDocument flowDoc = MarkdownContractGoldenSamples.SampleFlowchartDocument;
        MermaidLayoutDiagram flowLayout = MarkdownContractGoldenSamples.SampleFlowchartLayout;

        // Act
        string parseJson = JsonSerializer.Serialize(parseOptions, MarkdownCoreJsonContext.Default.MarkdownParseOptions);
        string docJson = JsonSerializer.Serialize(flowDoc, MarkdownCoreJsonContext.Default.MermaidDiagramDocument);
        string layoutJson = JsonSerializer.Serialize(flowLayout, MarkdownCoreJsonContext.Default.MermaidLayoutDiagram);

        MarkdownParseOptions? restoredParse = JsonSerializer.Deserialize(parseJson, MarkdownCoreJsonContext.Default.MarkdownParseOptions);
        MermaidDiagramDocument? restoredDoc = JsonSerializer.Deserialize(docJson, MarkdownCoreJsonContext.Default.MermaidDiagramDocument);
        MermaidLayoutDiagram? restoredLayout = JsonSerializer.Deserialize(layoutJson, MarkdownCoreJsonContext.Default.MermaidLayoutDiagram);

        // Assert
        Assert.AreEqual(parseOptions, restoredParse);
        Assert.IsNotNull(restoredDoc);
        Assert.AreEqual(flowDoc.Kind, restoredDoc.Kind);
        Assert.AreEqual(flowDoc.Nodes.Count, restoredDoc.Nodes.Count);
        Assert.IsNotNull(restoredLayout);
        Assert.AreEqual(flowLayout.Width, restoredLayout.Width);
        Assert.IsTrue(restoredLayout.IsValidSemanticContract(out string? violation), violation);
    }

    /// <summary>驗證完整 Markdown 與 XSS 黃金向量能正確解析全語法 AST、安全算繪 HTML 並輸出純文字。</summary>
    [TestMethod]
    public void Given_FullMarkdownWithXssSample_When_ParsedAndRendered_Then_ProducesExpectedAstAndSafeHtml()
    {
        // Arrange
        MorionMarkdownPipeline pipeline = new(
            MarkdownParseOptions.Default,
            MarkdownHtmlRenderOptions.Default with { EnableColorPills = true });

        // Act
        MarkdownDocument doc = pipeline.Parse(MarkdownContractGoldenSamples.FullMarkdownWithXssSample);
        string html = pipeline.RenderHtml(doc);
        string plain = pipeline.ToPlainText(doc);

        // Assert
        Assert.IsNotNull(doc.YamlFrontMatter);
        StringAssert.Contains(doc.YamlFrontMatter, "Morion Markdown Core Golden Vector");
        Assert.IsTrue(doc.LinkDefinitions.ContainsKey("ref-doc"));
        Assert.IsTrue(doc.FootnoteDefinitions.ContainsKey("1"));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownAlertBlock>().Any(a => a.Kind == MarkdownAlertKind.Note));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownAlertBlock>().Any(a => a.Kind == MarkdownAlertKind.Warning));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownTableBlock>().Any());
        Assert.IsTrue(doc.Blocks.OfType<MarkdownDefinitionListBlock>().Any());
        Assert.IsTrue(doc.Blocks.OfType<MarkdownFencedCodeBlock>().Any(c => c.StartLineNumber == 42));
        Assert.IsTrue(doc.Blocks.OfType<MarkdownDiagramBlock>().Any());

        Assert.IsFalse(html.Contains("<script>", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("onerror=\"alert(1)\"", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("href=\"javascript:", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("href=\"vbscript:", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("href=\"data:text/html", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "class=\"morion-color-pill\"");
        StringAssert.Contains(html, "morion-mermaid-card");
        StringAssert.Contains(html, "data-startline=\"42\"");
        StringAssert.Contains(plain, "Morion Markdown 1.1.0");
    }
}
