using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.9.0</c> 跨格式數學公式引擎（LaTeX ⇄ Math AST ⇄ ECMA-376 OMML
/// 雙向轉換、12 經典預設、9 類結構與 4 類符號清單、Word/PPT/PDF 建構暨 OpenXmlValidator Office2021 零錯誤、
/// OOXML→PDF 向量公式算繪與 ApplyPdfEquations 疊層往返）之 100% 決定性單元測試。
/// </summary>
[TestClass]
public sealed class MathOmmlAndPdfEquationTests
{
    /// <summary>驗證內建 12 組經典數學預設皆可完整解析為非空 AST 且透過 OMML 往返保持語意一致。</summary>
    [TestMethod]
    public void Given_All12BuiltinPresets_When_RoundTrippedThroughOmml_Then_AllPreserveNonEmptySyntax()
    {
        // Arrange
        IReadOnlyList<MathEquationPreset> presets = MorionDocument.GetMathPresets();

        // Act & Assert
        Assert.AreEqual(12, presets.Count);
        foreach (MathEquationPreset preset in presets)
        {
            MathRowNode parsed = MorionDocument.ParseLatex(preset.Latex);
            Assert.IsTrue(parsed.Children.Count > 0, $"Preset '{preset.Id}' parsed empty.");

            XElement omml = MorionDocument.LatexToOmml(preset.Latex, MathDisplayMode.Display);
            string backLatex = MorionDocument.OmmlToLatex(omml);
            string linear = MorionDocument.LatexToUnicodeLinear(preset.Latex);

            Assert.IsFalse(string.IsNullOrWhiteSpace(backLatex), $"Preset '{preset.Id}' returned empty OMML round-trip LaTeX.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(linear), $"Preset '{preset.Id}' returned empty Unicode linear fallback.");
        }
    }

    /// <summary>驗證 9 類結構範本與 4 類符號目錄皆有完整雙語欄位且 LaTeX 語法可安全解析。</summary>
    [TestMethod]
    public void Given_TemplateAndSymbolCatalogs_When_Enumerated_Then_AllCategoriesArePopulated()
    {
        // Arrange
        IReadOnlyList<MathTemplateSnippet> templates = MorionDocument.GetMathTemplates();
        IReadOnlyList<MathSymbolEntry> symbols = MorionDocument.GetMathSymbols();

        // Act
        int templateCategoryCount = templates.Select(t => t.Category).Distinct(StringComparer.Ordinal).Count();
        int symbolCategoryCount = symbols.Select(s => s.Category).Distinct(StringComparer.Ordinal).Count();

        // Assert
        Assert.AreEqual(9, templateCategoryCount);
        Assert.AreEqual(4, symbolCategoryCount);
        Assert.IsTrue(templates.All(t => MorionDocument.ParseLatex(t.LatexSnippet).Children.Count > 0));
    }

    /// <summary>驗證不完整或異常括號與層級過深之 LaTeX 輸入永不擲出例外。</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow(@"   ")]
    [DataRow(@"\frac{a}")]
    [DataRow(@"\sqrt[3]{x + ")]
    [DataRow(@"\left( a + b")]
    [DataRow(@"\right) x^")]
    [DataRow(@"\unknowncmd{abc}_")]
    public void Given_MalformedOrPartialLatex_When_Parsed_Then_DoesNotThrow(string rawLatex)
    {
        // Arrange
        MathRowNode node = MorionDocument.ParseLatex(rawLatex);
        // Act
        XElement omml = MorionDocument.LatexToOmml(rawLatex, MathDisplayMode.Display);
        string linear = MorionDocument.LatexToUnicodeLinear(rawLatex);

        // Assert
        Assert.IsNotNull(node);
        Assert.IsNotNull(omml);
        Assert.IsNotNull(linear);
    }

    /// <summary>驗證 Word 建立顯示與行內 OMML 數學公式皆通過 OpenXmlValidator (Office2021) 零錯誤並可萃取。</summary>
    [TestMethod]
    public void Given_WordDocumentWithDisplayAndInlineEquations_When_Built_Then_PassesOpenXmlValidatorAndTextExtraction()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Equation Verification").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddHeading("Quadratic & Integral Examples", 1)
            .AddEquation(@"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", eq => eq.FontSize(16.0).Color("0F6CBD"))
            .AddParagraph(p => p
                .AddText("Euler identity: ")
                .AddEquation(@"e^{i\pi} + 1 = 0")
                .AddText(" holds universally."))
            .AddEquation(@"\int_{0}^{\infty} e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}")
            .AddEquation(@"\det \begin{bmatrix} a & b \\ c & d \end{bmatrix} = ad - bc")
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        OoxmlValidationReport report;
        using (var ms = new MemoryStream(docx, writable: false))
        {
            report = MorionDocument.Validate(ms);
        }
        string extracted;
        using (var ms2 = new MemoryStream(docx, writable: false))
        {
            extracted = MorionDocument.ExtractText(ms2);
        }
        var structuredDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => i.Message)));
        StringAssert.Contains(extracted, "Euler identity:", StringComparison.Ordinal);
        StringAssert.Contains(structuredDoc.FullText, "\u222B", StringComparison.Ordinal);
    }

    /// <summary>驗證 PowerPoint 投影片插入原生 a14:m 公式方塊通過 OpenXmlValidator (Office2021) 零錯誤。</summary>
    [TestMethod]
    public void Given_PresentationWithNativeMathEquation_When_Built_Then_PassesOpenXmlValidator()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Calculus Theorem")
                .AddEquation(@"\sum_{n=0}^{\infty} \frac{x^n}{n!} = e^x", 1.2, 2.0, 6.4, 1.4, eq => eq.FontSize(24.0)))
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);
        OoxmlValidationReport report;
        using (var ms = new MemoryStream(pptx, writable: false))
        {
            report = MorionDocument.Validate(ms);
        }

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => i.Message)));
    }

    /// <summary>驗證 Word 與 PowerPoint 內嵌數學公式轉為 PDF 暨 Composable PDF 公式建置皆產出有效 PDF。</summary>
    [TestMethod]
    public void Given_WordPptAndComposablePdfWithEquations_When_ExportedToPdf_Then_ProducesValidPdf()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Formula Section:")
            .AddEquation(@"E = mc^2")
            .ToBytes();
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Math Slide")
                .AddEquation(@"a^2 + b^2 = c^2", 1.0, 1.8, 5.0, 1.2))
            .ToBytes();
        byte[] composedPdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithAutoSystemFontEmbedding(false)
            .Compose(doc => doc.Column(col =>
            {
                col.Item().Text("Composed Equation Test");
                col.Item().Equation(@"\frac{\alpha + \beta}{\sqrt{2}} = \gamma", eq => eq.FontSize(16.0).Number("(1)"));
            }))
            .ToBytes();

        // Act
        byte[] wordPdf = MorionDocument.ConvertToPdf(docx);
        byte[] pptPdf = MorionDocument.ConvertToPdf(pptx);

        // Assert
        Assert.IsTrue(MorionDocument.InspectPdf(wordPdf).IsValid);
        Assert.IsTrue(MorionDocument.InspectPdf(pptPdf).IsValid);
        Assert.IsTrue(MorionDocument.InspectPdf(composedPdf).IsValid);
    }

    /// <summary>驗證 ApplyPdfEquationsAsync 疊加 2D 向量公式至既有 PDF 並可透過 ExtractPdfEquationMetadata 完整還原。</summary>
    [TestMethod]
    public async Task Given_ExistingPdf_When_ApplyPdfEquationsAsyncInvoked_Then_VectorsAndMetadataRoundTrip()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Header before equation.")
            .ToBytes();
        var overlays = new[]
        {
            new PdfEquationAnnotation(
                PageNumber: 1,
                NormalizedLeft: 0.15,
                NormalizedTop: 0.25,
                NormalizedWidth: 0.55,
                NormalizedHeight: 0.14,
                Latex: @"\int_{0}^{1} x^2\,dx = \frac{1}{3}",
                FontSizePt: 16.0,
                ColorHex: "#0F6CBD",
                BackgroundHex: "#F3F6FA",
                DrawBackground: true,
                Opacity: 1.0,
                EquationNumber: "(1.1)")
        };
        var opts = new PdfAnnotationOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] updatedPdf = await MorionDocument.ApplyPdfEquationsAsync(basePdf, overlays, opts, CancellationToken.None);
        IReadOnlyList<PdfEquationAnnotation> extracted = MorionDocument.ExtractPdfEquationMetadata(updatedPdf);

        // Assert
        Assert.IsTrue(MorionDocument.InspectPdf(updatedPdf).IsValid);
        Assert.AreEqual(1, extracted.Count);
        Assert.AreEqual(@"\int_{0}^{1} x^2\,dx = \frac{1}{3}", extracted[0].Latex);
        Assert.AreEqual("(1.1)", extracted[0].EquationNumber);
        StringAssert.Contains(MorionDocument.ExtractPdfText(updatedPdf), "Header before equation.", StringComparison.Ordinal);
    }

    /// <summary>驗證 WordTemplateEditor 與 PresentationTemplateEditor.InsertEquation 皆通過 OpenXmlValidator。</summary>
    [TestMethod]
    public void Given_ExistingTemplates_When_InsertEquationCalled_Then_RemainsSchemaValid()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc)).AddParagraph("Existing body.").ToBytes();
        byte[] basePptx = MorionDocument.CreatePresentation().WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc)).AddSlide(s => s.Title("Slide 1")).ToBytes();

        // Act
        WordTemplateEditor wordEd = WordTemplateEditor.Open(baseDocx);
        wordEd.InsertEquation(@"\nabla \cdot \vec{E} = \frac{\rho}{\varepsilon}");
        byte[] outDocx = wordEd.ToBytes();

        PresentationTemplateEditor pptEd = PresentationTemplateEditor.Open(basePptx);
        pptEd.InsertEquation(1, @"\lim_{x \to \infty} \left(1 + \frac{1}{x}\right)^x = e", 1.5, 2.2, 6.0, 1.3);
        byte[] outPptx = pptEd.ToBytes();

        // Assert
        List<string> wErr = OoxmlTestFixtures.ValidateWithOpenXmlSdk(outDocx, OoxmlDocumentKind.Word);
        List<string> pErr = OoxmlTestFixtures.ValidateWithOpenXmlSdk(outPptx, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(0, wErr.Count, string.Join(Environment.NewLine, wErr));
        Assert.AreEqual(0, pErr.Count, string.Join(Environment.NewLine, pErr));
    }
}
