using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class VisualsWatermarkBackgroundTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly string[] ExpectedWordDocOrderWithBg = ["background", "body"];
    private static readonly string[] ExpectedSettingsOrder = ["displayBackgroundShape", "updateFields"];
    private static readonly string[] ExpectedSheetPrOrder = ["tabColor", "pageSetUpPr"];

    /// <summary>
    /// 測試 Word 文字浮水印搭配頁首與分節符號時，應於 header1.xml 產出 VML 浮水印、保留頁首文字、套用至全區段並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithTextWatermarkHeaderAndSectionBreak_When_Validating_Then_EmitsValidVmlAndZeroErrors()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Watermark Spec").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Official Header")
            .WithWatermark("CONFIDENTIAL", w => w
                .Color("#B0B8C4")
                .Font("Segoe UI", 48.0)
                .Rotation(-30.0)
                .Opacity(0.30)
                .Scale(110.0))
            .AddParagraph("Section 1 content.")
            .AddSectionBreak(next => next.Letter().Landscape())
            .AddParagraph("Section 2 content.");

        // Act
        byte[] bytes = doc.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("word/header1.xml"));

        XDocument headerXml = xmlParts["word/header1.xml"];
        XElement vShape = headerXml.Descendants(V + "shape").Single();
        Assert.AreEqual("#B0B8C4", vShape.Attribute("fillcolor")?.Value);
        Assert.AreEqual("0.3", vShape.Element(V + "fill")?.Attribute("opacity")?.Value);
        Assert.AreEqual("CONFIDENTIAL", vShape.Element(V + "textpath")?.Attribute("string")?.Value);
        StringAssert.Contains(string.Concat(headerXml.Descendants(W + "t").Select(t => t.Value)), "Official Header");

        List<XElement> sectPrs = xmlParts["word/document.xml"].Descendants(W + "sectPr").ToList();
        Assert.AreEqual(2, sectPrs.Count);
        Assert.IsTrue(sectPrs.All(sp => sp.Element(W + "headerReference") is not null));
    }

    /// <summary>
    /// 測試 Word 圖片浮水印搭配內文圖片時，頁首與內文媒體編號應循序遞增避免碰撞，並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithImageWatermarkAndBodyImage_When_Validating_Then_AvoidsMediaCollisionAndZeroErrors()
    {
        // Arrange
        byte[] wmPng = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] bodyPng = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithImageWatermark(wmPng, w => w.Opacity(0.20).Rotation(-45.0).Scale(120.0))
            .AddParagraph("Body paragraph before image.")
            .AddImage(bodyPng);

        // Act
        byte[] bytes = doc.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);
        List<string> entryNames = ReadAllEntryNames(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        CollectionAssert.Contains(entryNames, "word/media/image1.png");
        CollectionAssert.Contains(entryNames, "word/media/image2.png");

        XElement anchor = xmlParts["word/header1.xml"].Descendants(Wp + "anchor").Single();
        Assert.AreEqual("1", anchor.Attribute("behindDoc")?.Value);
        Assert.AreEqual("20000", anchor.Descendants(A + "alphaModFix").Single().Attribute("amt")?.Value);
    }

    /// <summary>
    /// 測試 Word 頁面背景色搭配目錄時，應於 body 之前輸出 w:background，並於 settings.xml 中在 updateFields 之前輸出 displayBackgroundShape。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithBackgroundColorAndToc_When_Validating_Then_EmitsOrderedBackgroundAndSettingsWithZeroErrors()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithBackgroundColor("#EBF3FC")
            .AddTableOfContents("目錄")
            .AddHeading("1. Overview", 1)
            .AddParagraph("Content with colored page background.");

        // Act
        byte[] bytes = doc.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));

        XElement docRoot = xmlParts["word/document.xml"].Root!;
        CollectionAssert.AreEqual(ExpectedWordDocOrderWithBg, docRoot.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.AreEqual("EBF3FC", docRoot.Element(W + "background")?.Attribute(W + "color")?.Value);

        XElement settingsRoot = xmlParts["word/settings.xml"].Root!;
        CollectionAssert.AreEqual(ExpectedSettingsOrder, settingsRoot.Elements().Select(e => e.Name.LocalName).ToArray());
    }

    /// <summary>
    /// 測試 Word 全頁背景圖片透過檔案路徑載入並搭配頁首文字時，應以頁面完整尺寸置於文字後方且不覆蓋頁首文字。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithBackgroundImagePathAndHeader_When_Validating_Then_EmitsFullPageAnchorAndZeroErrors()
    {
        // Arrange
        string tempPngPath = Path.Combine(Path.GetTempPath(), "MorionDocument_VisualsTest_WordBg.png");
        File.WriteAllBytes(tempPngPath, OoxmlTestFixtures.CreateDeterministicPng(24, 36));
        try
        {
            var doc = MorionDocument.CreateWord()
                .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
                .WithPageSetup(p => p.Letter().Portrait())
                .WithHeader("Header Remains Intact")
                .WithBackgroundImage(tempPngPath, opacity: 0.40)
                .AddParagraph("Body text over background image.");

            // Act
            byte[] bytes = doc.ToBytes();
            using var ms = new MemoryStream(bytes);
            OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
            List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
            Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

            // Assert
            Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
            Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
            Assert.IsTrue(xmlParts.ContainsKey("word/settings.xml"));
            Assert.IsNotNull(xmlParts["word/settings.xml"].Root?.Element(W + "displayBackgroundShape"));

            XDocument headerXml = xmlParts["word/header1.xml"];
            XElement anchor = headerXml.Descendants(Wp + "anchor").Single();
            XElement extent = anchor.Element(Wp + "extent")!;
            Assert.AreEqual((8.5 * 1440 * 635).ToString(CultureInfo.InvariantCulture), extent.Attribute("cx")?.Value);
            Assert.AreEqual((11.0 * 1440 * 635).ToString(CultureInfo.InvariantCulture), extent.Attribute("cy")?.Value);
            Assert.AreEqual("40000", anchor.Descendants(A + "alphaModFix").Single().Attribute("amt")?.Value);
            StringAssert.Contains(string.Concat(headerXml.Descendants(W + "t").Select(t => t.Value)), "Header Remains Intact");
        }
        finally
        {
            if (File.Exists(tempPngPath))
            {
                File.Delete(tempPngPath);
            }
        }
    }

    /// <summary>
    /// 測試 PowerPoint 簡報全域浮水印、單頁文字／圖片浮水印覆寫與漸層／圖片背景於封面及內容投影片皆應置於內容圖形後方並通過零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithGradientImageBackgroundsAndWatermarks_When_Validating_Then_OrdersLayersCorrectlyWithZeroErrors()
    {
        // Arrange
        byte[] bgPng = OoxmlTestFixtures.CreateDeterministicPng(32, 18);
        byte[] wmPng = OoxmlTestFixtures.CreateDeterministicPng(20, 20);

        var pres = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Visuals Deck").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithWatermark("DECK DRAFT", w => w.Color("8A8A8A").Opacity(0.20).Rotation(-45.0))
            .AddTitleSlide(ts => ts
                .Title("Cover Gradient")
                .Subtitle("Q4 Executive Brief")
                .BackgroundGradient("#0F6CBD", "#115EA3", angleDegrees: -45.0))
            .AddSlide(s => s
                .Title("Image Background + Inherited Watermark")
                .BackgroundImage(bgPng, opacity: 0.65)
                .AddTextBox("Foreground text box", 1.0, 2.0, 5.0, 1.0))
            .AddSlide(s => s
                .Title("Slide Image Watermark Override")
                .WithImageWatermark(wmPng, w => w.Opacity(0.18).Rotation(30.0).Scale(80.0))
                .AddShape(ShapeKind.RoundedRectangle, 1.0, 2.0, 4.0, 1.5, sh => sh.Fill(DocumentFluentPalette.SurfaceCard)));

        // Act
        byte[] bytes = pres.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Presentation);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));

        XElement slide1Bg = xmlParts["ppt/slides/slide1.xml"].Descendants(P + "bgPr").Single();
        XElement lin = slide1Bg.Descendants(A + "lin").Single();
        Assert.AreEqual("18900000", lin.Attribute("ang")?.Value);

        XElement slide2Bg = xmlParts["ppt/slides/slide2.xml"].Descendants(P + "bgPr").Single();
        Assert.IsNotNull(slide2Bg.Element(A + "blipFill"));
        Assert.AreEqual("65000", slide2Bg.Descendants(A + "alphaModFix").Single().Attribute("amt")?.Value);

        XElement slide2SpTree = xmlParts["ppt/slides/slide2.xml"].Descendants(P + "spTree").Single();
        XElement firstShapeAfterGrp = slide2SpTree.Elements().Skip(2).First();
        Assert.AreEqual("Watermark 2", firstShapeAfterGrp.Descendants(P + "cNvPr").First().Attribute("name")?.Value);

        XElement slide3SpTree = xmlParts["ppt/slides/slide3.xml"].Descendants(P + "spTree").Single();
        XElement slide3First = slide3SpTree.Elements().Skip(2).First();
        Assert.AreEqual("pic", slide3First.Name.LocalName);
        Assert.AreEqual("18000", slide3First.Descendants(A + "alphaModFix").Single().Attribute("amt")?.Value);
    }

    /// <summary>
    /// 測試 Excel 分頁標籤顏色、列印頁首文字浮水印、背景圖片搭配一般圖片與 Excel 表格時，應依嚴格 XSD 順序輸出並通過零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithTabColorWatermarkBackgroundImageAndTable_When_Validating_Then_EmitsStrictXsdOrderAndZeroErrors()
    {
        // Arrange
        byte[] bgPng = OoxmlTestFixtures.CreateDeterministicPng(24, 24);
        byte[] cellPng = OoxmlTestFixtures.CreateDeterministicPng(16, 16);

        var wb = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("VisualSheet", ws => ws
                .WithTabColor("#0F6CBD")
                .PageSetup(p => p.FitToWidth(1))
                .WithWatermark("INTERNAL ONLY", w => w.Color("D13438").Font("Segoe UI", 36.0))
                .WithBackgroundImage(bgPng)
                .AddHeaderRow("Item", "Amount")
                .AddRow("License", 1200)
                .AddImage(cellPng, fromCol1Based: 4, fromRow1Based: 2)
                .AddExcelTable("VisualTbl", "A1:B2"));

        // Act
        byte[] bytes = wb.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);
        List<string> entryNames = ReadAllEntryNames(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        CollectionAssert.Contains(entryNames, "xl/media/image1.png");
        CollectionAssert.Contains(entryNames, "xl/media/image2.png");

        XElement sheetRoot = xmlParts["xl/worksheets/sheet1.xml"].Root!;
        XElement sheetPr = sheetRoot.Element(S + "sheetPr")!;
        CollectionAssert.AreEqual(ExpectedSheetPrOrder, sheetPr.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.AreEqual("FF0F6CBD", sheetPr.Element(S + "tabColor")?.Attribute("rgb")?.Value);

        string oddHeader = sheetRoot.Element(S + "headerFooter")?.Element(S + "oddHeader")?.Value ?? string.Empty;
        StringAssert.Contains(oddHeader, "INTERNAL ONLY");
        StringAssert.Contains(oddHeader, "&KD13438");

        List<string> rootElementNames = sheetRoot.Elements().Select(e => e.Name.LocalName).ToList();
        int pageSetupIdx = rootElementNames.IndexOf("pageSetup");
        int headerFooterIdx = rootElementNames.IndexOf("headerFooter");
        int drawingIdx = rootElementNames.IndexOf("drawing");
        int pictureIdx = rootElementNames.IndexOf("picture");
        int tablePartsIdx = rootElementNames.IndexOf("tableParts");
        Assert.IsTrue(pageSetupIdx >= 0 && pageSetupIdx < headerFooterIdx);
        Assert.IsTrue(headerFooterIdx < drawingIdx);
        Assert.IsTrue(drawingIdx < pictureIdx);
        Assert.IsTrue(pictureIdx < tablePartsIdx);
    }

    /// <summary>
    /// 測試 Excel 圖片浮水印 (byte[] 與檔案路徑多載) 應輸出有效工作表 picture 關聯並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithImageWatermark_When_Validating_Then_EmitsValidPictureAndZeroErrors()
    {
        // Arrange
        string tempPngPath = Path.Combine(Path.GetTempPath(), "MorionDocument_VisualsTest_SheetWm.png");
        File.WriteAllBytes(tempPngPath, OoxmlTestFixtures.CreateDeterministicPng(28, 18));
        try
        {
            var wb = MorionDocument.CreateWorkbook()
                .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
                .AddSheet("BytesWm", ws => ws
                    .WithTabColor("80107C10")
                    .WithImageWatermark(OoxmlTestFixtures.CreateDeterministicPng(16, 16))
                    .AddRow("A", 1))
                .AddSheet("PathWm", ws => ws
                    .WithImageWatermark(tempPngPath)
                    .AddRow("B", 2));

            // Act
            byte[] bytes = wb.ToBytes();
            using var ms = new MemoryStream(bytes);
            OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);
            List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
            Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

            // Assert
            Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
            Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
            Assert.IsNotNull(xmlParts["xl/worksheets/sheet1.xml"].Root?.Element(S + "picture"));
            Assert.IsNotNull(xmlParts["xl/worksheets/sheet2.xml"].Root?.Element(S + "picture"));
            Assert.AreEqual("80107C10", xmlParts["xl/worksheets/sheet1.xml"].Descendants(S + "tabColor").Single().Attribute("rgb")?.Value);
        }
        finally
        {
            if (File.Exists(tempPngPath))
            {
                File.Delete(tempPngPath);
            }
        }
    }

    /// <summary>
    /// 測試 DocumentWatermarkOptions 的透明度上下限夾緊與無效尺寸參數防禦。
    /// </summary>
    [TestMethod]
    [DataRow(0.0, 0.05)]
    [DataRow(0.02, 0.05)]
    [DataRow(0.45, 0.45)]
    [DataRow(1.5, 1.0)]
    public void Given_WatermarkOpacity_When_Configuring_Then_ClampsWithinValidRange(double inputOpacity, double expectedOpacity)
    {
        // Arrange
        var options = new DocumentWatermarkOptions();

        // Act
        options.Opacity(inputOpacity);

        // Assert
        Assert.AreEqual(expectedOpacity, options.OpacityValue, 1e-9);
    }

    private static Dictionary<string, XDocument> ReadAllXmlParts(byte[] packageBytes)
    {
        var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(packageBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                result[entry.FullName.Replace('\\', '/')] = OoxmlXmlSecurity.LoadSecureXDocument(s);
            }
        }

        return result;
    }

    private static List<string> ReadAllEntryNames(byte[] packageBytes)
    {
        using var ms = new MemoryStream(packageBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
    }
}
