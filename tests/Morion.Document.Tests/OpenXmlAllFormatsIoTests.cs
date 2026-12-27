using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OpenXmlAllFormatsIoTests
{
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentAllFormatsTests");
    private static readonly double[] ChartSeries = [12.0, 28.0, 44.0];

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true);
        Directory.CreateDirectory(TempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true);
    }

    /// <summary>
    /// 測試目錄支援全部 10 種非巨集 Open XML 副檔名並正確對應 DocumentKind 與主要組件 ContentType。
    /// </summary>
    [TestMethod]
    [DataRow(".docx", OoxmlPackageFormat.Docx, OoxmlDocumentKind.Word, "wordprocessingml.document.main+xml")]
    [DataRow(".dotx", OoxmlPackageFormat.Dotx, OoxmlDocumentKind.Word, "wordprocessingml.template.main+xml")]
    [DataRow(".xml", OoxmlPackageFormat.WordFlatOpcXml, OoxmlDocumentKind.Word, "wordprocessingml.document.main+xml")]
    [DataRow(".xlsx", OoxmlPackageFormat.Xlsx, OoxmlDocumentKind.Spreadsheet, "spreadsheetml.sheet.main+xml")]
    [DataRow(".xltx", OoxmlPackageFormat.Xltx, OoxmlDocumentKind.Spreadsheet, "spreadsheetml.template.main+xml")]
    [DataRow(".pptx", OoxmlPackageFormat.Pptx, OoxmlDocumentKind.Presentation, "presentationml.presentation.main+xml")]
    [DataRow(".potx", OoxmlPackageFormat.Potx, OoxmlDocumentKind.Presentation, "presentationml.template.main+xml")]
    [DataRow(".ppsx", OoxmlPackageFormat.Ppsx, OoxmlDocumentKind.Presentation, "presentationml.slideshow.main+xml")]
    [DataRow(".sldx", OoxmlPackageFormat.Sldx, OoxmlDocumentKind.PresentationSlide, "presentationml.slide+xml")]
    [DataRow(".thmx", OoxmlPackageFormat.Thmx, OoxmlDocumentKind.Theme, "theme+xml")]
    public void Given_NonMacroExtension_When_QueryingCatalog_Then_ResolvesFormatKindAndContentType(
        string ext, OoxmlPackageFormat expectedFormat, OoxmlDocumentKind expectedKind, string contentTypeFragment)
    {
        // Arrange
        Assert.AreEqual(10, OoxmlFormatCatalog.SupportedExtensions.Count);

        // Act
        OoxmlPackageFormat? detected = OoxmlFormatCatalog.DetectFormatFromExtension("sample" + ext.ToUpperInvariant());
        OoxmlDocumentKind kind = OoxmlFormatCatalog.GetDocumentKind(expectedFormat);
        string ct = OoxmlFormatCatalog.GetMainPartContentType(expectedFormat);
        bool isMacro = OoxmlFormatCatalog.IsMacroEnabledExtension(ext);

        // Assert
        Assert.AreEqual(expectedFormat, detected);
        Assert.AreEqual(expectedKind, kind);
        Assert.IsTrue(ct.Contains(contentTypeFragment, StringComparison.Ordinal));
        Assert.IsFalse(isMacro);
        OoxmlFormatCatalog.ThrowIfMacroEnabled("sample" + ext);
    }

    /// <summary>
    /// 測試目錄應嚴格拒絕全部 11 種含巨集或舊版二進位 Office 副檔名並擲出 NotSupportedException。
    /// </summary>
    [TestMethod]
    [DataRow(".docm")]
    [DataRow(".dotm")]
    [DataRow(".xlsm")]
    [DataRow(".xltm")]
    [DataRow(".xlam")]
    [DataRow(".pptm")]
    [DataRow(".potm")]
    [DataRow(".ppam")]
    [DataRow(".ppsm")]
    [DataRow(".sldm")]
    [DataRow(".xlsb")]
    public void Given_MacroOrBinaryExtension_When_CheckingCatalog_Then_RejectsWithNotSupported(string ext)
    {
        // Arrange
        string path = Path.Combine(TempDir, "blocked" + ext);

        // Act & Assert
        Assert.AreEqual(11, OoxmlFormatCatalog.MacroEnabledExtensions.Count);
        Assert.IsTrue(OoxmlFormatCatalog.IsMacroEnabledExtension(ext));
        Assert.IsTrue(OoxmlFormatCatalog.IsMacroEnabledExtension(path));
        Assert.ThrowsException<NotSupportedException>(() => OoxmlFormatCatalog.ThrowIfMacroEnabled(path));
    }

    /// <summary>
    /// 測試包含 vbaProject.bin、vbaData.xml 或 macroEnabled ContentType 的封包在驗證、檢查與轉換時一律遭拒絕。
    /// </summary>
    [TestMethod]
    public void Given_PackageWithVbaMacroParts_When_ValidatingInspectingOrConverting_Then_RejectsMacros()
    {
        // Arrange
        byte[] cleanDocx = MorionDocument.CreateWord().AddParagraph("Clean text").ToBytes();
        byte[] macroDocx = InjectMacroIntoPackage(cleanDocx, "word/vbaProject.bin",
            "application/vnd.ms-word.document.macroEnabled.main+xml");

        // Act
        using var macroMs = new MemoryStream(macroDocx);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(macroMs);
        using var inspectMs = new MemoryStream(macroDocx);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OPC_MACRO_NOT_SUPPORTED"));
        Assert.IsTrue(OoxmlFormatCatalog.HasMacroParts(["word/document.xml", "word/vbaData.xml"]));
        Assert.ThrowsException<NotSupportedException>(() => OoxmlPackageInspector.Inspect(inspectMs));
        Assert.ThrowsException<NotSupportedException>(() => OoxmlHtmlExporter.ConvertToHtml(macroDocx));
        Assert.ThrowsException<NotSupportedException>(() => OoxmlPdfExporter.ConvertToPdf(macroDocx));
        Assert.ThrowsException<NotSupportedException>(() => FlatOpcXmlConverter.ToFlatOpcXml(macroDocx));

        string flatWithMacro = """
            <?xml version="1.0" encoding="utf-8" standalone="yes"?>
            <pkg:package xmlns:pkg="http://schemas.microsoft.com/office/2006/xmlPackage">
              <pkg:part pkg:name="/word/vbaProject.bin" pkg:contentType="application/vnd.ms-office.vbaProject" pkg:compression="store">
                <pkg:binaryData>AQID</pkg:binaryData>
              </pkg:part>
            </pkg:package>
            """;
        Assert.ThrowsException<NotSupportedException>(() => FlatOpcXmlConverter.FromFlatOpcXml(flatWithMacro));
        using var flatMs = new MemoryStream(Encoding.UTF8.GetBytes(flatWithMacro));
        OoxmlValidationReport flatReport = OoxmlPackageValidator.Validate(flatMs);
        Assert.IsFalse(flatReport.IsValid);
        Assert.IsTrue(flatReport.Issues.Any(i => i.Code == "OPC_MACRO_NOT_SUPPORTED"));
    }

    /// <summary>
    /// 測試 Word 檔案轉換為 Flat OPC XML 後應具備 Word progid 與 pkg:package，且還原 .docx 後通過 OpenXmlValidator Office2021 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_RichWordPackage_When_RoundTrippingFlatOpcXml_Then_PreservesWhitespaceMediaAndSdkValidity()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 16);
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("FlatOPC 測試").Author("Alice").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Header Banner")
            .AddHeading("Section One", 1)
            .AddParagraph("  leading and trailing spaces  ")
            .AddTable(t => t.AddHeaderRow("Col1", "Col2").AddRow("A", "B"))
            .AddImage(png)
            .AddChart(c => c.Type(ChartType.Column).Title("Metrics").Categories("Q1", "Q2", "Q3").AddSeries("Val", ChartSeries))
            .ToBytes();

        string xmlPath = Path.Combine(TempDir, "word_flat.xml");
        string roundTripPath = Path.Combine(TempDir, "restored.docx");

        // Act
        string flatXml = FlatOpcXmlConverter.ToFlatOpcXml(docx, OoxmlDocumentKind.Word);
        byte[] utf8WithBom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(flatXml)).ToArray();
        File.WriteAllBytes(xmlPath, utf8WithBom);

        byte[] restoredBytes = FlatOpcXmlConverter.FromFlatOpcXml(flatXml);
        FlatOpcXmlConverter.SaveFromFlatOpcXml(xmlPath, roundTripPath);

        OoxmlValidationReport xmlValidation = OoxmlPackageValidator.Validate(xmlPath);
        OoxmlInspectionReport xmlInspection = OoxmlPackageInspector.Inspect(xmlPath);
        string htmlFromXml = OoxmlHtmlExporter.ConvertToHtml(xmlPath);
        byte[] pdfFromXml = OoxmlPdfExporter.ConvertToPdf(xmlPath);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(restoredBytes, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsTrue(FlatOpcXmlConverter.IsFlatOpcXml(utf8WithBom));
        Assert.IsFalse(FlatOpcXmlConverter.IsFlatOpcXml(docx));
        StringAssert.StartsWith(flatXml, "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>");
        StringAssert.Contains(flatXml, "<?mso-application progid=\"Word.Document\"?>");
        StringAssert.Contains(flatXml, "<pkg:package xmlns:pkg=\"http://schemas.microsoft.com/office/2006/xmlPackage\">");
        StringAssert.Contains(flatXml, "<pkg:binaryData>");
        Assert.IsFalse(flatXml.Contains("[Content_Types].xml", StringComparison.OrdinalIgnoreCase));

        Assert.IsTrue(xmlValidation.IsValid, string.Join("; ", xmlValidation.Issues.Select(i => i.Message)));
        Assert.AreEqual(OoxmlDocumentKind.Word, xmlValidation.DetectedKind);
        Assert.AreEqual(OoxmlDocumentKind.Word, xmlInspection.Kind);
        StringAssert.Contains(xmlInspection.ExtractedTextPreview, "leading and trailing spaces");
        StringAssert.Contains(htmlFromXml, "Section One");
        StringAssert.StartsWith(Encoding.ASCII.GetString(pdfFromXml, 0, 5), "%PDF-");
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(File.Exists(roundTripPath));
    }

    /// <summary>
    /// 測試從簡報匯出單張 .sldx 投影片（含圖片、圖表、超連結與備忘稿），應通過驗證、支援 HTML/PDF 匯出並可還原或匯入回簡報。
    /// </summary>
    [TestMethod]
    public void Given_MultiSlidePresentation_When_ExportingConvertingAndImportingSldx_Then_PreservesAssetsAndPassesSdkValidation()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] deck = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Main Deck").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitleSlide(t => t.Title("Cover").Subtitle("Intro"))
            .AddSlide(s => s
                .Title("Slide Two Detail")
                .BackgroundColor("#F3F6FA")
                .AddTextBox("Visit Portal", 0.8, 1.4, 3.0, 0.5, tb => tb.Hyperlink("https://example.com/portal"))
                .AddImage(png, 0.8, 2.2, 2.5, 2.0)
                .AddChart(c => c.Type(ChartType.Pie).Title("Breakdown").Categories("A", "B", "C").AddSeries("Share", ChartSeries), 4.0, 1.8, 5.5, 3.5)
                .WithSpeakerNotes("Remember to highlight Q3 growth."))
            .ToBytes();

        string sldxPath = Path.Combine(TempDir, "slide2.sldx");
        string wrappedPath = Path.Combine(TempDir, "wrapped.pptx");

        // Act
        byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(deck, 2);
        File.WriteAllBytes(sldxPath, sldxBytes);
        SingleSlidePackageCodec.ConvertSldxToPptxFile(sldxPath, wrappedPath);
        byte[] wrappedBytes = File.ReadAllBytes(wrappedPath);

        OoxmlValidationReport sldxValidation = OoxmlPackageValidator.Validate(sldxPath);
        OoxmlInspectionReport sldxInspection = OoxmlPackageInspector.Inspect(sldxPath);
        string sldxHtml = OoxmlHtmlExporter.ConvertToHtml(sldxPath);
        byte[] sldxPdf = OoxmlPdfExporter.ConvertToPdf(sldxPath);
        List<string> wrappedSdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(wrappedBytes, OoxmlDocumentKind.Presentation);

        byte[] targetDeckBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Target First"))
            .ToBytes();
        TemplatePackage targetPkg = TemplatePackage.Open(targetDeckBytes, "ppt/presentation.xml");
        SingleSlidePackageCodec.ImportSlideIntoPackage(targetPkg, sldxBytes, insertAt1Based: 1);
        byte[] mergedDeckBytes = targetPkg.ToBytes();
        List<string> importedSdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(mergedDeckBytes, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.IsTrue(sldxValidation.IsValid, string.Join("; ", sldxValidation.Issues.Select(i => i.Message)));
        Assert.AreEqual(OoxmlDocumentKind.PresentationSlide, sldxValidation.DetectedKind);
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/slides/slide1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/slideLayouts/slideLayout1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/slideMasters/slideMaster1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/theme/theme1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/notesSlides/notesSlide1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/notesMasters/notesMaster1.xml"));
        Assert.IsTrue(sldxValidation.PartNames.Contains("ppt/theme/theme2.xml"));

        Assert.AreEqual(OoxmlDocumentKind.PresentationSlide, sldxInspection.Kind);
        Assert.AreEqual("1", sldxInspection.Statistics["Slides"]);
        Assert.AreEqual("1", sldxInspection.Statistics["Charts"]);
        Assert.AreEqual("1", sldxInspection.Statistics["NotesSlides"]);
        StringAssert.Contains(sldxInspection.ExtractedTextPreview, "Slide Two Detail");

        StringAssert.Contains(sldxHtml, "Slide Two Detail");
        StringAssert.Contains(sldxHtml, "data:image/png;base64,");
        StringAssert.Contains(sldxHtml, "<svg viewBox=\"0 0 640 360\"");
        StringAssert.Contains(sldxHtml, "Remember to highlight Q3 growth.");
        StringAssert.StartsWith(Encoding.ASCII.GetString(sldxPdf, 0, 5), "%PDF-");

        Assert.AreEqual(0, wrappedSdkErrors.Count, string.Join(Environment.NewLine, wrappedSdkErrors));
        Assert.AreEqual(0, importedSdkErrors.Count, string.Join(Environment.NewLine, importedSdkErrors));
        OoxmlInspectionReport mergedInspect = OoxmlPackageInspector.Inspect(new MemoryStream(mergedDeckBytes));
        Assert.AreEqual("2", mergedInspect.Statistics["Slides"]);
    }

    /// <summary>
    /// 測試全部 10 種非巨集格式（包含範本 .dotx/.xltx/.potx/.ppsx、.sldx、.thmx 與 Flat OPC .xml）皆可通過結構驗證、檢查及 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_AllTenNonMacroFormats_When_ValidatingAndInspecting_Then_AllSucceedWithZeroSdkErrors()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc)).AddParagraph("Word Body").ToBytes();
        byte[] dotx = OverrideMainContentType(docx, "word/document.xml", OoxmlFormatCatalog.GetMainPartContentType(OoxmlPackageFormat.Dotx));
        string wordXml = FlatOpcXmlConverter.ToFlatOpcXml(docx, OoxmlDocumentKind.Word);

        byte[] xlsx = MorionDocument.CreateWorkbook().WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc)).AddSheet("Data", ws => ws.Cell("A1", c => c.Text("Hello"))).ToBytes();
        byte[] xltx = OverrideMainContentType(xlsx, "xl/workbook.xml", OoxmlFormatCatalog.GetMainPartContentType(OoxmlPackageFormat.Xltx));

        byte[] pptx = MorionDocument.CreatePresentation().WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc)).AddSlide(s => s.Title("Slide One")).ToBytes();
        byte[] potx = OverrideMainContentType(pptx, "ppt/presentation.xml", OoxmlFormatCatalog.GetMainPartContentType(OoxmlPackageFormat.Potx));
        byte[] ppsx = OverrideMainContentType(pptx, "ppt/presentation.xml", OoxmlFormatCatalog.GetMainPartContentType(OoxmlPackageFormat.Ppsx));
        byte[] sldx = SingleSlidePackageCodec.ExportSlide(pptx, 1);
        byte[] thmx = OoxmlThemePresets.FluentLight.ToThmxBytes();

        var cases = new (string Name, byte[] Bytes, OoxmlDocumentKind ExpectedKind, OoxmlDocumentKind? SdkKind)[]
        {
            ("sample.docx", docx, OoxmlDocumentKind.Word, OoxmlDocumentKind.Word),
            ("sample.dotx", dotx, OoxmlDocumentKind.Word, OoxmlDocumentKind.Word),
            ("sample.xml", Encoding.UTF8.GetBytes(wordXml), OoxmlDocumentKind.Word, null),
            ("sample.xlsx", xlsx, OoxmlDocumentKind.Spreadsheet, OoxmlDocumentKind.Spreadsheet),
            ("sample.xltx", xltx, OoxmlDocumentKind.Spreadsheet, OoxmlDocumentKind.Spreadsheet),
            ("sample.pptx", pptx, OoxmlDocumentKind.Presentation, OoxmlDocumentKind.Presentation),
            ("sample.potx", potx, OoxmlDocumentKind.Presentation, OoxmlDocumentKind.Presentation),
            ("sample.ppsx", ppsx, OoxmlDocumentKind.Presentation, OoxmlDocumentKind.Presentation),
            ("sample.sldx", sldx, OoxmlDocumentKind.PresentationSlide, null),
            ("sample.thmx", thmx, OoxmlDocumentKind.Theme, null)
        };

        // Act & Assert
        foreach ((string name, byte[] bytes, OoxmlDocumentKind expectedKind, OoxmlDocumentKind? sdkKind) in cases)
        {
            string path = Path.Combine(TempDir, name);
            File.WriteAllBytes(path, bytes);

            OoxmlValidationReport report = OoxmlPackageValidator.Validate(path, expectedKind);
            Assert.IsTrue(report.IsValid, $"{name}: {string.Join("; ", report.Issues.Select(i => i.Message))}");
            Assert.AreEqual(expectedKind, report.DetectedKind, name);

            OoxmlInspectionReport inspection = OoxmlPackageInspector.Inspect(path);
            Assert.AreEqual(expectedKind, inspection.Kind, name);

            if (sdkKind.HasValue)
            {
                List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, sdkKind.Value);
                Assert.AreEqual(0, sdkErrors.Count, $"{name}: {string.Join(Environment.NewLine, sdkErrors)}");
            }
        }

        byte[] unwrappedFromXml = FlatOpcXmlConverter.FromFlatOpcXml(wordXml);
        List<string> xmlSdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(unwrappedFromXml, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, xmlSdkErrors.Count, string.Join(Environment.NewLine, xmlSdkErrors));

        byte[] wrappedSldx = SingleSlidePackageCodec.ConvertSldxToPptx(sldx);
        List<string> sldxSdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(wrappedSldx, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(0, sldxSdkErrors.Count, string.Join(Environment.NewLine, sldxSdkErrors));
    }

    private static byte[] OverrideMainContentType(byte[] bytes, string mainPart, string contentType)
    {
        TemplatePackage pkg = TemplatePackage.Open(bytes, mainPart);
        pkg.SetOverrideContentType(mainPart, contentType);
        return pkg.ToBytes();
    }

    private static byte[] InjectMacroIntoPackage(byte[] bytes, string macroPartPath, string macroContentType)
    {
        TemplatePackage pkg = TemplatePackage.Open(bytes, "word/document.xml");
        pkg.BinaryParts[macroPartPath] = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        pkg.SetOverrideContentType("word/document.xml", macroContentType);
        return pkg.ToBytes();
    }
}
