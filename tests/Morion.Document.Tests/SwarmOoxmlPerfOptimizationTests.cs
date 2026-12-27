using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 OOXML 核心封裝、Word/PowerPoint 直接 UTF-8 串流寫入、不變套件部件快取與 LaTeX/OMML Span 解析最佳化之正確性與 Schema 相容性單元測試。
/// </summary>
[TestClass]
public sealed class SwarmOoxmlPerfOptimizationTests
{
    private static readonly string[] SampleBullets =
    [
        "Throughput > 10,000 ops/s & < 1 ms latency",
        " UTF-8 XML escaping \"quotes\" & <tags> preserved ",
        "繁體中文 CJK 字型與段落自動縮放檢查"
    ];

    private static readonly string[] TableHeaders = ["Component", "Module", "Status", "Latency"];
    private static readonly string[] TableRowAlpha = ["Core", "OpcPackageWriter & UTF-8", "Active", "< 0.05 ms"];
    private static readonly string[] TableRowBeta = ["Math", "OMML <m:oMathPara>", "Verified", "0.01 ms"];
    private static readonly char[] CanonicalHexChars = ['0', 'F', '6', 'C', 'B', 'D'];

    /// <summary>
    /// 測試包含封面、多頁項目符號、幾何圖形、表格與 XML 特殊跳脫字元之簡報經直接 UTF-8 串流建置後，應通過 Microsoft 365 OpenXmlValidator 零錯誤驗證並完整保留文字。
    /// </summary>
    [TestMethod]
    public void Given_TenSlidesWithTitleBulletsShapesTableAndXmlSpecialChars_When_BuildingPresentation_Then_PassesMicrosoft365OpenXmlValidatorAndPreservesText()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .AddTitleSlide(static ts => ts
                .Title("Morion R&D <Performance> Deck")
                .Subtitle("Zero-DOM UTF-8 Streaming & Invariant Part Cache"));
        for (int i = 1; i <= 9; i++)
        {
            int idx = i;
            builder.AddSlide(s =>
            {
                s.Title($"Slide {idx}: Architecture & Metrics");
                s.AddBullets(SampleBullets);
                if (idx == 1)
                {
                    s.AddShape(ShapeKind.RoundedRectangle, 8.5, 1.5, 3.8, 0.9, static sh =>
                        sh.Fill("0F6CBD").CornerRadiusPt(8.0).Text("Badge <1> & \"Fast\"", "FFFFFF", 14.0, bold: true));
                }
                else if (idx == 2)
                {
                    s.AddTable(static t => t.AddHeaderRow(TableHeaders).AddRow(TableRowAlpha).AddRow(TableRowBeta));
                }
            });
        }

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> schemaErrors = ValidateWithMicrosoft365(pptxBytes, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(pptxBytes);

        // Assert
        Assert.AreEqual(0, schemaErrors.Count, string.Join(Environment.NewLine, schemaErrors));
        Assert.AreEqual(10, report.SlideCount);
        Assert.IsTrue(report.Slides[0].Title!.Contains("Morion R&D <Performance> Deck", StringComparison.Ordinal));
        Assert.IsTrue(report.Slides[1].TextLines.Any(static l => l.Contains("Badge <1> & \"Fast\"", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試套用內建深色主題、4:3 投影片比例、轉場動畫、頁尾與頁碼之簡報建置後，應通過 Microsoft 365 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_Standard4x3ThemedPresentationWithTransitionsFooterAndSlideNumbers_When_BuildingPresentation_Then_PassesMicrosoft365OpenXmlValidator()
    {
        // Arrange
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentDark)
            .WithSlideSize(SlideSizePreset.Standard4x3)
            .AddTitleSlide(static ts => ts.Title("Dark 4:3 Cover").WithTransition(SlideTransitionKind.Fade))
            .AddSlide(static s => s
                .Title("Content With Footer & Number")
                .WithFooter("Confidential & Proprietary")
                .WithSlideNumber(true)
                .WithTransition(SlideTransitionKind.Push, SlideTransitionSpeed.Fast, advanceAfterMs: 3000)
                .AddCard("Metric A", "Latency < 50us & 0 errors", 0.8, 1.6, 4.0, 2.2));

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> schemaErrors = ValidateWithMicrosoft365(pptxBytes, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, schemaErrors.Count, string.Join(Environment.NewLine, schemaErrors));
    }

    /// <summary>
    /// 測試包含標題、多層清單、格式化文字段落、表格與前後空白保留字元之 Word 報表經直接 UTF-8 串流建置後，應通過 Microsoft 365 OpenXmlValidator 零錯誤驗證並精確還原文字。
    /// </summary>
    [TestMethod]
    public void Given_WordReportWithHeadingsFormattedRunsBulletsTableAndSpecialXmlChars_When_BuildingWord_Then_PassesMicrosoft365OpenXmlValidatorAndRoundTripsText()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddTitle("Quarterly R&D <Report> 2026")
            .AddSubtitle("UTF-8 Direct Streaming & Cached Styles")
            .AddHeading("1. Executive Summary", level: 1)
            .AddParagraph(static p => p
                .AddRun(" Leading & trailing spaces ", static r => r.Bold().Color("0F6CBD").Highlight(WordHighlightColor.Yellow))
                .AddLineBreak()
                .AddRun("x", static r => r.Italic())
                .AddRun("2", static r => r.Superscript().Underline()))
            .AddBulletList(SampleBullets)
            .AddTable(static t => t
                .Style(WordTablePreset.Striped)
                .AddHeaderRow(TableHeaders)
                .AddRow(TableRowAlpha)
                .AddRow(TableRowBeta));

        // Act
        byte[] docxBytes = builder.ToBytes();
        List<string> schemaErrors = ValidateWithMicrosoft365(docxBytes, OoxmlDocumentKind.Word);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docxBytes);

        // Assert
        Assert.AreEqual(0, schemaErrors.Count, string.Join(Environment.NewLine, schemaErrors));
        Assert.IsTrue(readDoc.FullText.Contains("Quarterly R&D <Report> 2026", StringComparison.Ordinal));
        Assert.IsTrue(readDoc.FullText.Contains(" Leading & trailing spaces ", StringComparison.Ordinal));
        Assert.AreEqual(1, readDoc.Tables.Count);
        Assert.AreEqual(3, readDoc.Tables[0].Rows.Count);
    }

    /// <summary>
    /// 測試套用內建主題並包含自訂中繼資料、書籤、OMML 數學公式與分頁符號之 Word 文件建置後，應通過 Microsoft 365 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_ThemedWordDocumentWithBookmarksEquationAndPageBreak_When_BuildingWord_Then_PassesMicrosoft365OpenXmlValidator()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithTheme(OoxmlThemePresets.CorporateNavy)
            .WithMetadata(static m => m.Title("Corporate Math Spec").Author("Morion Engine").Subject("OOXML & OMML"))
            .WithBackgroundColor("F7F9FC")
            .AddHeading("Section A", level: 1, bookmarkName: "sec_a")
            .AddEquation(@"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}")
            .AddPageBreak()
            .AddParagraph(static p => p.AddInternalLink("Back to Section A", "sec_a"));

        // Act
        byte[] docxBytes = builder.ToBytes();
        List<string> schemaErrors = ValidateWithMicrosoft365(docxBytes, OoxmlDocumentKind.Word);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(new MemoryStream(docxBytes, writable: false));

        // Assert
        Assert.AreEqual(0, schemaErrors.Count, string.Join(Environment.NewLine, schemaErrors));
        Assert.AreEqual("Corporate Math Spec", inspection.Title);
        Assert.AreEqual("Morion Engine", inspection.Author);
    }

    /// <summary>
    /// 測試 Word 範本資料綁定展開純文字表格列迴圈與純量標籤時，應產出正確列數並通過 Microsoft 365 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithTableRowLoopAndScalars_When_BindingData_Then_ExpandsAllRowsAndPassesMicrosoft365OpenXmlValidator()
    {
        // Arrange
        byte[] templateBytes = MorionDocument.CreateWord()
            .AddTitle("{{Title}}")
            .AddTable(static t => t
                .AddHeaderRow("SKU", "Name", "Amount")
                .AddRow("{{#Items}}{{Sku}}", "{{Name}}", "{{Amount}}{{/Items}}"))
            .ToBytes();
        TemplateDataModel model = TemplateDataModel.Create()
            .Set("Title", "Fulfillment & Billing Statement")
            .SetList("Items", static list => list
                .AddItem(static i => i.Set("Sku", "SKU-01").Set("Name", "Core Engine").Set("Amount", "$100.00"))
                .AddItem(static i => i.Set("Sku", "SKU-02").Set("Name", "Math Codec").Set("Amount", "$250.00"))
                .AddItem(static i => i.Set("Sku", "SKU-03").Set("Name", "OPC Writer").Set("Amount", "$175.00")));

        // Act
        byte[] boundBytes = MorionDocument.BindWordTemplate(templateBytes, model);
        List<string> schemaErrors = ValidateWithMicrosoft365(boundBytes, OoxmlDocumentKind.Word);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(boundBytes);

        // Assert
        Assert.AreEqual(0, schemaErrors.Count, string.Join(Environment.NewLine, schemaErrors));
        Assert.AreEqual(1, readDoc.Tables.Count);
        Assert.AreEqual(4, readDoc.Tables[0].Rows.Count);
        Assert.IsTrue(readDoc.FullText.Contains("Fulfillment & Billing Statement", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試全部 12 組內建經典 LaTeX 數學公式經 Span 解析器與 OMML 編解碼器往返轉換後，皆保持冪等之標準 LaTeX 輸出。
    /// </summary>
    [TestMethod]
    public void Given_TwelveBuiltinLatexPresets_When_EncodingAndDecodingOmml_Then_AllProduceIdempotentCanonicalLatex()
    {
        // Arrange
        IReadOnlyList<MathEquationPreset> presets = MorionDocument.GetMathPresets();
        var mismatches = new List<string>();

        // Act
        for (int i = 0; i < presets.Count; i++)
        {
            XElement omml1 = MorionDocument.LatexToOmml(presets[i].Latex, MathDisplayMode.Display);
            string latex1 = MorionDocument.OmmlToLatex(omml1);
            XElement omml2 = MorionDocument.LatexToOmml(latex1, MathDisplayMode.Display);
            string latex2 = MorionDocument.OmmlToLatex(omml2);
            if (string.IsNullOrWhiteSpace(latex1) || !string.Equals(latex1, latex2, StringComparison.Ordinal))
            {
                mismatches.Add($"{presets[i].Id}: '{latex1}' != '{latex2}'");
            }
        }

        // Assert
        Assert.AreEqual(12, presets.Count);
        Assert.AreEqual(0, mismatches.Count, string.Join("; ", mismatches));
    }

    /// <summary>
    /// 測試包含黑板粗體、雙撇號導數、多數位小數與單原子大括號之 LaTeX 表達式，解析與線性化後應完整保留對應 Unicode 數學符號。
    /// </summary>
    [TestMethod]
    public void Given_LatexWithBlackboardBoldMultiPrimesNumbersAndNestedBraces_When_ParsingAndSerializing_Then_PreservesExactSymbolsAndStructure()
    {
        // Arrange
        const string latex = @"$$f''(x) + 3.14 \in \mathbb{R} \cup \mathbb{E}^{2}$$";

        // Act
        XElement omml = MorionDocument.LatexToOmml(latex, MathDisplayMode.Inline);
        string roundTripped = MorionDocument.OmmlToLatex(omml);
        string linear = MorionDocument.LatexToUnicodeLinear(latex);

        // Assert
        Assert.AreEqual("oMath", omml.Name.LocalName);
        Assert.IsTrue(linear.Contains("\u2032\u2032", StringComparison.Ordinal));
        Assert.IsTrue(linear.Contains("3.14", StringComparison.Ordinal));
        Assert.IsTrue(linear.Contains('\u211D', StringComparison.Ordinal));
        Assert.IsTrue(linear.Contains("\uD835\uDD3C", StringComparison.Ordinal));
        Assert.IsTrue(roundTripped.Contains("3.14", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試單遍零語法樹配置之 LatexToOmml 直接輸出與經由 MathLatexParser 語法樹轉換之 OMML XML 完全深層等價，且未指定選項時不產生多餘 w:rPr 節點。
    /// </summary>
    [TestMethod]
    public void Given_TwelvePresetsAndComplexConstructs_When_ComparingDirectLatexToOmmlWithAstPipeline_Then_ProducesDeepEqualOmmlXml()
    {
        // Arrange
        IReadOnlyList<MathEquationPreset> presets = MorionDocument.GetMathPresets();
        var mismatches = new List<string>();
        XNamespace wNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var explicitWordOpts = new MathEquationOptions(FontSizePt: 16.0, ColorHex: "0F6CBD");

        // Act
        for (int i = 0; i < presets.Count; i++)
        {
            XElement direct = OmmlXmlCodec.ParseLatexToOmmlDirect(presets[i].Latex, MathDisplayMode.Display);
            XElement viaAst = MorionDocument.LatexToOmml(presets[i].Latex, MathDisplayMode.Display);
            if (!XNode.DeepEquals(viaAst, direct))
            {
                mismatches.Add($"{presets[i].Id} mismatch:\nEXPECTED: {viaAst}\nACTUAL:   {direct}");
            }
        }

        XElement standaloneOmml = MorionDocument.LatexToOmml(@"E = mc^2", MathDisplayMode.Display);
        XElement wordStyledOmml = MorionDocument.LatexToOmml(@"E = mc^2", MathDisplayMode.Display, explicitWordOpts);

        // Assert
        Assert.AreEqual(0, mismatches.Count, string.Join(Environment.NewLine, mismatches));
        Assert.IsFalse(standaloneOmml.Descendants(wNs + "rPr").Any());
        Assert.IsTrue(wordStyledOmml.Descendants(wNs + "rPr").Any());
    }

    /// <summary>
    /// 測試對 OmmlXmlCodec.ToOmmlElement 傳入 null 語法樹節點時，應拋出 ArgumentNullException（反面參數防禦測試）。
    /// </summary>
    [TestMethod]
    public void Given_NullMathNode_When_CallingToOmmlElement_Then_ThrowsArgumentNullException()
    {
        // Arrange
        MathNode? invalidRoot = null;

        // Act
        Action act = () => OmmlXmlCodec.ToOmmlElement(invalidRoot!);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>
    /// 測試已正規化之 6 碼大寫十六進位色碼呼叫 DocumentColor.NormalizeHex 時，應走零配置快路徑直接回傳原字串參考。
    /// </summary>
    [TestMethod]
    public void Given_AlreadyNormalizedSixDigitUpperHex_When_NormalizingHex_Then_ReturnsSameStringReference()
    {
        // Arrange
        string canonicalHex = new(CanonicalHexChars);

        // Act
        string normalized = DocumentColor.NormalizeHex(canonicalHex);

        // Assert
        Assert.AreSame(canonicalHex, normalized);
    }

    /// <summary>
    /// 測試傳入非法十六進位字元色碼呼叫 DocumentColor.NormalizeHex 時，應拋出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MalformedHexColorString_When_NormalizingHex_Then_ThrowsArgumentException()
    {
        // Arrange
        const string invalidHex = "0F6CGZ";

        // Act
        Action act = () => DocumentColor.NormalizeHex(invalidHex);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試傳入含相對路徑穿越區段之部件路徑呼叫 OoxmlXmlSecurity.NormalizeAndValidatePartPath 時，應拋出 InvalidDataException（反面安全測試）。
    /// </summary>
    [TestMethod]
    public void Given_TraversalPartPath_When_NormalizingAndValidatingPartPath_Then_ThrowsInvalidDataException()
    {
        // Arrange
        const string maliciousPath = "word/slides/../../secret.xml";

        // Act
        Action act = () => OoxmlXmlSecurity.NormalizeAndValidatePartPath(maliciousPath);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    private static List<string> ValidateWithMicrosoft365(byte[] packageBytes, OoxmlDocumentKind kind)
    {
        using var ms = new MemoryStream(packageBytes, writable: false);
        OpenXmlPackage pkg = kind switch
        {
            OoxmlDocumentKind.Word => WordprocessingDocument.Open(ms, isEditable: false),
            OoxmlDocumentKind.Presentation => PresentationDocument.Open(ms, isEditable: false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        using (pkg)
        {
            var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
            var errors = new List<string>();
            foreach (ValidationErrorInfo err in validator.Validate(pkg))
            {
                errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
            }

            return errors;
        }
    }
}
