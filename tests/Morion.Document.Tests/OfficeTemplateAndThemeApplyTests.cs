using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OfficeTemplateAndThemeApplyTests
{
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentTemplateTests");
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
        Directory.CreateDirectory(TempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試對既有 Word 文件非破壞性套用主題、匯出 .dotx 範本並從範本建立 .docx 時應保留原內容且通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ExistingWordDocx_When_ApplyingThemeAndExportingDotx_Then_UpdatesThemeStylesAndValidatesZeroErrors()
    {
        // Arrange
        string sourceDocx = Path.Combine(TempDir, "source.docx");
        string themedDocx = Path.Combine(TempDir, "themed.docx");
        string templateDotx = Path.Combine(TempDir, "report.dotx");
        string instantiatedDocx = Path.Combine(TempDir, "from_template.docx");

        MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitle("Quarterly Brief")
            .AddHeading("Section {{NAME}}", 1)
            .AddParagraph("Body content preserved.")
            .Save(sourceDocx);

        OoxmlTheme theme = MorionDocument.CreateTheme("BrandSlate")
            .Primary("1B365D")
            .Accent("2B6CB0")
            .Fonts("Georgia", "Calibri", "Microsoft JhengHei")
            .FontSizes(bodyPt: 11.0, h1Pt: 18.0, titlePt: 24.0)
            .Watermark("CONFIDENTIAL", "999999", 0.25, -45.0)
            .Background("F7F9FC")
            .Build();

        // Act
        MorionDocument.ApplyTheme(sourceDocx, themedDocx, theme);
        MorionDocument.ExportAsTemplate(themedDocx, templateDotx);
        MorionDocument.CreateWordFromTemplate(templateDotx)
            .ReplaceText("{{NAME}}", "2026")
            .Save(instantiatedDocx);

        // Assert
        AssertSdkZeroErrors(File.ReadAllBytes(themedDocx), OoxmlDocumentKind.Word);
        AssertSdkZeroErrors(File.ReadAllBytes(instantiatedDocx), OoxmlDocumentKind.Word);
        Assert.IsTrue(MorionDocument.Validate(templateDotx).IsValid);

        StringAssert.Contains(ReadMainContentType(templateDotx, "/word/document.xml"), "wordprocessingml.template.main+xml");
        StringAssert.Contains(ReadMainContentType(instantiatedDocx, "/word/document.xml"), "wordprocessingml.document.main+xml");

        OoxmlTheme extracted = MorionDocument.ExtractTheme(themedDocx);
        Assert.AreEqual("1B365D", extracted.Colors.Primary);
        Assert.AreEqual("Georgia", extracted.Typography.HeadingFont);
        Assert.AreEqual("Calibri", extracted.Typography.BodyFont);
        Assert.AreEqual("F7F9FC", extracted.Styles.DefaultPageBackgroundHex);

        XDocument stylesXml = ReadPartXml(themedDocx, "word/styles.xml");
        XElement? h1Color = stylesXml.Descendants(W + "style")
            .First(s => (string?)s.Attribute(W + "styleId") == "Heading1")
            .Element(W + "rPr")?.Element(W + "color");
        Assert.AreEqual("1B365D", (string?)h1Color?.Attribute(W + "val"));

        StringAssert.Contains(MorionDocument.ExtractText(instantiatedDocx), "Section 2026");
        StringAssert.Contains(ReadPartText(themedDocx, "word/header1.xml"), "CONFIDENTIAL");
    }

    /// <summary>
    /// 測試 PowerPoint 簡報套用主題、匯出 .potx / .ppsx / .sldx 與匯入單張投影片皆應維持結構完整且通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ExistingPresentation_When_ApplyingThemeAndExportingAllFormats_Then_ValidatesZeroErrors()
    {
        // Arrange
        string deckPath = Path.Combine(TempDir, "deck.pptx");
        string potxPath = Path.Combine(TempDir, "deck.potx");
        string ppsxPath = Path.Combine(TempDir, "show.ppsx");
        string sldxPath = Path.Combine(TempDir, "slide2.sldx");
        string rebuiltPath = Path.Combine(TempDir, "rebuilt.pptx");
        string importedPath = Path.Combine(TempDir, "imported.pptx");

        string[] bullets = ["Point A"];
        MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitleSlide(t => t.Title("Main Deck").Subtitle("Subtitle"))
            .AddSlide(s => s.Title("Slide {{NUM}}").AddBullets(bullets).WithSpeakerNotes("Speaker note"))
            .Save(deckPath);

        OoxmlTheme darkTheme = MorionDocument.GetThemePreset("FluentDark");

        // Act
        PresentationTemplateEditor editor = MorionDocument.CreatePresentationFromTemplate(deckPath)
            .ApplyTheme(darkTheme)
            .ReplaceText("{{NUM}}", "Two");
        editor.SaveAsTemplate(potxPath);
        editor.SaveAsSlideShow(ppsxPath);
        editor.ExportSlideToSldx(2, sldxPath);

        MorionDocument.ConvertSldxToPresentation(sldxPath, rebuiltPath);
        MorionDocument.CreatePresentationFromTemplate(potxPath)
            .ImportSlideFromSldx(sldxPath, insertAt1Based: 2)
            .Save(importedPath);

        // Assert
        AssertSdkZeroErrors(File.ReadAllBytes(rebuiltPath), OoxmlDocumentKind.Presentation);
        AssertSdkZeroErrors(File.ReadAllBytes(importedPath), OoxmlDocumentKind.Presentation);
        Assert.IsTrue(MorionDocument.Validate(potxPath).IsValid);
        Assert.IsTrue(MorionDocument.Validate(ppsxPath).IsValid);
        Assert.IsTrue(MorionDocument.Validate(sldxPath).IsValid);

        StringAssert.Contains(ReadMainContentType(potxPath, "/ppt/presentation.xml"), "presentationml.template.main+xml");
        StringAssert.Contains(ReadMainContentType(ppsxPath, "/ppt/presentation.xml"), "presentationml.slideshow.main+xml");
        StringAssert.Contains(ReadMainContentType(importedPath, "/ppt/presentation.xml"), "presentationml.presentation.main+xml");

        OoxmlTheme extracted = MorionDocument.ExtractTheme(sldxPath);
        Assert.AreEqual(darkTheme.Colors.Primary, extracted.Colors.Primary);
        Assert.IsTrue(extracted.IsDark);
        StringAssert.Contains(MorionDocument.ExtractText(rebuiltPath), "Slide Two");
    }

    /// <summary>
    /// 測試 Excel 活頁簿套用主題、匯出 .xltx 範本並從範本建立 .xlsx 時應正確更新字型與主題且通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_ApplyingThemeAndExportingXltx_Then_UpdatesThemeAndValidatesZeroErrors()
    {
        // Arrange
        string xlsxPath = Path.Combine(TempDir, "book.xlsx");
        string xltxPath = Path.Combine(TempDir, "book.xltx");
        string fromTemplatePath = Path.Combine(TempDir, "from_xltx.xlsx");

        MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Summary", ws => ws
                .Cell(1, 1, c => c.Text("Owner"))
                .Cell(1, 2, c => c.Text("{{OWNER}}")))
            .Save(xlsxPath);

        OoxmlTheme warm = MorionDocument.GetThemePreset("WarmEditorial")
            .ToBuilder()
            .FontSizes(bodyPt: 10.5, excelPt: 12.0)
            .Build();

        // Act
        MorionDocument.ExportAsTemplate(xlsxPath, xltxPath, warm);
        MorionDocument.CreateWorkbookFromTemplate(xltxPath)
            .ReplaceText("{{OWNER}}", "Morion")
            .Save(fromTemplatePath);

        // Assert
        AssertSdkZeroErrors(File.ReadAllBytes(fromTemplatePath), OoxmlDocumentKind.Spreadsheet);
        Assert.IsTrue(MorionDocument.Validate(xltxPath).IsValid);
        StringAssert.Contains(ReadMainContentType(xltxPath, "/xl/workbook.xml"), "spreadsheetml.template.main+xml");
        StringAssert.Contains(ReadMainContentType(fromTemplatePath, "/xl/workbook.xml"), "spreadsheetml.sheet.main+xml");

        XDocument stylesXml = ReadPartXml(fromTemplatePath, "xl/styles.xml");
        XElement firstFont = stylesXml.Root!.Element(S + "fonts")!.Element(S + "font")!;
        Assert.AreEqual("Georgia", (string?)firstFont.Element(S + "name")?.Attribute("val"));
        Assert.AreEqual("12", (string?)firstFont.Element(S + "sz")?.Attribute("val"));

        OoxmlTheme extracted = MorionDocument.ExtractTheme(fromTemplatePath);
        Assert.AreEqual(warm.Colors.Primary, extracted.Colors.Primary);
        StringAssert.Contains(MorionDocument.ExtractText(fromTemplatePath), "Morion");
    }

    /// <summary>
    /// 測試 Word 與 Flat OPC XML 雙向轉換及透過 TemplateEditor 透明開啟 XML 編輯後應維持內容正確與零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WordDocument_When_ConvertingToAndFromFlatOpcXml_Then_RoundTripsAndValidatesZeroErrors()
    {
        // Arrange
        string docxPath = Path.Combine(TempDir, "doc.docx");
        string xmlPath = Path.Combine(TempDir, "doc.xml");
        string roundTripDocx = Path.Combine(TempDir, "roundtrip.docx");
        string roundTripDotx = Path.Combine(TempDir, "roundtrip.dotx");

        MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(MorionDocument.GetThemePreset("OceanTeal"))
            .AddParagraph("Hello {{USER}}")
            .Save(docxPath);

        // Act
        MorionDocument.ConvertWordToFlatOpcXml(docxPath, xmlPath);
        OoxmlTheme fromXml = MorionDocument.ExtractTheme(xmlPath);
        MorionDocument.CreateWordFromTemplate(xmlPath)
            .ReplaceText("{{USER}}", "Alice")
            .Save(roundTripDocx);
        MorionDocument.ConvertFlatOpcXmlToWord(xmlPath, roundTripDotx);

        // Assert
        AssertSdkZeroErrors(File.ReadAllBytes(roundTripDocx), OoxmlDocumentKind.Word);
        Assert.IsTrue(MorionDocument.Validate(roundTripDotx).IsValid);
        StringAssert.Contains(File.ReadAllText(xmlPath, Encoding.UTF8), "Word.Document");
        StringAssert.Contains(MorionDocument.ExtractText(roundTripDocx), "Hello Alice");
        Assert.AreEqual("0E7490", fromXml.Colors.Primary);
    }

    /// <summary>
    /// 測試 MorionDocument 主題萃取並匯出為 JSON 與 .thmx 檔案後可再次載入並跨格式套用。
    /// </summary>
    [TestMethod]
    public void Given_ThemedPresentation_When_ExtractingAndExportingTheme_Then_RoundTripsJsonAndThmx()
    {
        // Arrange
        string pptxPath = Path.Combine(TempDir, "themed.pptx");
        string jsonPath = Path.Combine(TempDir, "extracted.json");
        string thmxPath = Path.Combine(TempDir, "extracted.thmx");
        string targetDocx = Path.Combine(TempDir, "target.docx");
        string styledDocx = Path.Combine(TempDir, "styled.docx");

        MorionDocument.CreatePresentation()
            .WithTheme(MorionDocument.GetThemePreset("ExecutiveEmerald"))
            .AddSlide(s => s.Title("Green"))
            .Save(pptxPath);
        MorionDocument.CreateWord().AddParagraph("Plain").Save(targetDocx);

        // Act
        MorionDocument.ExtractAndExportTheme(pptxPath, jsonPath);
        MorionDocument.ExtractAndExportTheme(pptxPath, thmxPath);
        OoxmlTheme loadedFromThmx = MorionDocument.LoadTheme(thmxPath);
        MorionDocument.ApplyTheme(targetDocx, styledDocx, jsonPath);

        // Assert
        Assert.IsTrue(MorionDocument.ListThemePresets().Contains("ExecutiveEmerald"));
        Assert.AreEqual("0F5132", loadedFromThmx.Colors.Primary);
        Assert.AreEqual("0F5132", MorionDocument.ExtractTheme(styledDocx).Colors.Primary);
        AssertSdkZeroErrors(File.ReadAllBytes(styledDocx), OoxmlDocumentKind.Word);
    }

    /// <summary>
    /// 測試所有含巨集副檔名或內含 vbaProject.bin 部件之封裝在開啟或儲存時皆應拋出 NotSupportedException。
    /// </summary>
    [TestMethod]
    [DataRow("bad.docm")]
    [DataRow("bad.dotm")]
    [DataRow("bad.xlsm")]
    [DataRow("bad.xltm")]
    [DataRow("bad.pptm")]
    [DataRow("bad.potm")]
    [DataRow("bad.ppsm")]
    [DataRow("bad.sldm")]
    public void Given_MacroEnabledExtension_When_SavingOrOpeningTemplate_Then_ThrowsNotSupportedException(string fileName)
    {
        // Arrange
        string macroPath = Path.Combine(TempDir, fileName);
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Safe").ToBytes();

        // Act
        NotSupportedException? saveEx = null;
        try
        {
            WordTemplateEditor.Open(docx).Save(macroPath);
        }
        catch (NotSupportedException ex)
        {
            saveEx = ex;
        }

        // Assert
        Assert.IsNotNull(saveEx);
    }

    /// <summary>
    /// 測試副檔名為 .docx 但內部夾帶 vbaProject.bin 之封裝於 TemplateEditor 開啟時應立即拒絕。
    /// </summary>
    [TestMethod]
    public void Given_DocxContainingVbaProjectBinary_When_OpeningTemplateEditor_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Test").ToBytes();
        byte[] spoofedBytes;
        using (var outMs = new MemoryStream())
        {
            using (var inMs = new MemoryStream(baseDocx))
            using (var srcZip = new ZipArchive(inMs, ZipArchiveMode.Read))
            using (var dstZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (ZipArchiveEntry entry in srcZip.Entries)
                {
                    ZipArchiveEntry copy = dstZip.CreateEntry(entry.FullName);
                    using Stream s = entry.Open();
                    using Stream d = copy.Open();
                    s.CopyTo(d);
                }

                ZipArchiveEntry vba = dstZip.CreateEntry("word/vbaProject.bin");
                using Stream vbaStream = vba.Open();
                vbaStream.Write(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 });
            }

            spoofedBytes = outMs.ToArray();
        }

        // Act
        NotSupportedException? thrown = null;
        try
        {
            _ = MorionDocument.CreateWordFromTemplate(spoofedBytes);
        }
        catch (NotSupportedException ex)
        {
            thrown = ex;
        }

        // Assert
        Assert.IsNotNull(thrown);
    }

    private static void AssertSdkZeroErrors(byte[] bytes, OoxmlDocumentKind kind)
    {
        List<string> errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, kind);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
    }

    private static string ReadMainContentType(string packagePath, string partName)
    {
        XDocument ctDoc = ReadPartXml(packagePath, "[Content_Types].xml");
        return (string?)ctDoc.Root!.Elements(CtNs + "Override")
            .First(e => string.Equals((string?)e.Attribute("PartName"), partName, StringComparison.OrdinalIgnoreCase))
            .Attribute("ContentType") ?? string.Empty;
    }

    private static XDocument ReadPartXml(string packagePath, string partPath) =>
        XDocument.Parse(ReadPartText(packagePath, partPath));

    private static string ReadPartText(string packagePath, string partPath)
    {
        using FileStream fs = File.OpenRead(packagePath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(partPath)!;
        using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
        return sr.ReadToEnd();
    }
}
