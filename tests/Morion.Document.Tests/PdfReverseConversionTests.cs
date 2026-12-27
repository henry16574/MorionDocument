using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfReverseConversionTests
{
    private static readonly string[] WordTableHeaders = ["模組", "語言", "狀態"];
    private static readonly string[] WordTableRow1 = ["PDF Core", "C# 14", "Ready"];
    private static readonly string[] WordTableRow2 = ["OOXML", "net10.0", "Stable"];

    private static readonly string[] SheetHeaders = ["產品名稱", "數量", "營收", "成長率", "啟用", "日期"];
    private static readonly object?[] SheetRow1 = ["雲端套件", 42, 12500.5, "18.5%", true, "2026-06-01"];
    private static readonly object?[] SheetRow2 = ["桌面引擎", 15, 8400, "12%", false, "2026-07-15"];

    private static readonly string[] EncryptedTableHeaders = ["Item", "Amount"];
    private static readonly string[] EncryptedTableRow = ["License", "2500"];
    private static readonly string[] AlphaTableRow = ["Alpha", "100"];
    private static readonly string[] BetaTableRow = ["Beta", "200"];
    private static readonly string[] DataBarSheetHeaders = ["部門", "營收", "目標", "達成率"];
    private static readonly string[] MergedWordColHeaders = ["模組", "指標", "狀態"];

    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_PdfReverseTests_Deterministic");
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    #region PDF to Word (.docx) Round-Trip Tests

    /// <summary>
    /// 測試 Word 文件轉 PDF 後再逆向還原為 Word，應完整保留標題、段落、多欄表格、繁體中文、內嵌圖片且通過 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithHeadingParagraphTableImageAndCjk_When_RoundTrippedViaPdfToWord_Then_PreservesContentTableAndPassesOpenXmlValidator()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] sourceDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Morion Reverse Report").Author("QA Bot").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddHeading("Morion 系統架構報告", 1)
            .AddHeading("效能與可靠性", 2)
            .AddParagraph("純託管 NativeAOT 引擎支援繁體中文與 Latin 雙語文件。")
            .AddTable(t => t
                .AddHeaderRow(WordTableHeaders)
                .AddRow(WordTableRow1)
                .AddRow(WordTableRow2))
            .AddImage(png, img => img.WidthInches(1.5))
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourceDocx);

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes);

        // Assert
        using var ms = new MemoryStream(reversedDocx, writable: false);
        OoxmlValidationReport validation = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        ms.Position = 0;
        string extractedText = MorionDocument.ExtractText(ms);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        IReadOnlyList<OoxmlExtractedImage> images = MorionDocument.ExtractImages(reversedDocx);

        Assert.IsTrue(validation.IsValid, string.Join("; ", validation.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsTrue(extractedText.Contains("Morion", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(extractedText.Contains("系統架構報告", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(extractedText.Contains("效能與可靠性", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(extractedText.Contains("NativeAOT", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(extractedText.Contains("PDF Core", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(extractedText.Contains("Stable", StringComparison.Ordinal), extractedText);
        Assert.IsTrue(docXml.Descendants().Any(e => e.Name.LocalName == "tbl"), "Expected reconstructed editable Word table (<w:tbl>).");
        Assert.IsTrue(docXml.Descendants().Any(e => e.Name.LocalName == "pStyle" && (string?)e.Attribute(e.Name.Namespace + "val") == "Heading1"),
            "Expected inferred Heading1 style in reconstructed Word document.");
        Assert.IsTrue(images.Count >= 1, "Expected embedded PNG image to survive PDF -> Word reverse conversion.");
    }

    /// <summary>
    /// 測試多頁 PDF 啟用 InsertPageBreaks 轉換為 Word 時，應在頁間插入明確分頁符號並通過驗證。
    /// </summary>
    [TestMethod]
    public void Given_MultiPagePdf_When_ConvertedToWordWithInsertPageBreaksTrue_Then_InsertsPageBreakElement()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddHeading("Page One Title", 1)
            .AddParagraph("First page paragraph content.")
            .AddPageBreak()
            .AddHeading("Page Two Title", 1)
            .AddParagraph("Second page paragraph content.")
            .ToBytes();

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes, new PdfToWordOptions { InsertPageBreaks = true });

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        bool hasPageBreak = docXml.Descendants().Any(e =>
            e.Name.LocalName == "br" &&
            string.Equals((string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "type"), "page", StringComparison.Ordinal));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsTrue(hasPageBreak, "Expected explicit <w:br w:type=\"page\"/> between PDF pages.");
    }

    /// <summary>
    /// 測試多頁 PDF 關閉 InsertPageBreaks 轉換為 Word 時，應省略頁間分頁符號但完整保留兩頁文字。
    /// </summary>
    [TestMethod]
    public void Given_MultiPagePdf_When_ConvertedToWordWithInsertPageBreaksFalse_Then_OmitsPageBreakElement()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Alpha first page line.")
            .AddPageBreak()
            .AddParagraph("Beta second page line.")
            .ToBytes();

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes, new PdfToWordOptions { InsertPageBreaks = false });

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        bool hasPageBreak = docXml.Descendants().Any(e =>
            e.Name.LocalName == "br" &&
            string.Equals((string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "type"), "page", StringComparison.Ordinal));
        using var ms = new MemoryStream(reversedDocx, writable: false);
        string text = MorionDocument.ExtractText(ms);

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsFalse(hasPageBreak, "Expected no explicit page break when InsertPageBreaks is false.");
        Assert.IsTrue(text.Contains("Alpha first page line.", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("Beta second page line.", StringComparison.Ordinal));
    }

    #endregion

    #region PDF to PowerPoint (.pptx) Round-Trip Tests

    /// <summary>
    /// 測試 16:9 簡報轉 PDF 後再逆向還原為 PowerPoint，應保留精確投影片數量、16:9 尺寸、中英文內容、卡片與連接線、圖片及誤差小於 0.25 吋之精準座標，且通過 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WidescreenPresentationWithCjkCardsConnectorsAndImage_When_RoundTrippedViaPdfToPresentation_Then_PreservesSlidesDimensionsCoordinatesAndPassesOpenXmlValidator()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(40, 30);
        byte[] sourcePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Morion Deck").Author("QA Bot").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithSlideSize(SlideSizePreset.Widescreen16x9)
            .AddSlide(s =>
            {
                s.BackgroundColor("F5F5F5");
                s.AddTextBox("Morion 簡報架構 Overview", 0.8, 0.5, 11.5, 0.8, tb => tb.FontSize(28).Bold().Color("0F6CBD"));
                s.AddShape(ShapeKind.RoundedRectangle, 0.8, 1.8, 5.4, 2.6, sh => sh.Fill("FFFFFF").Border("0F6CBD", 1.2));
                s.AddTextBox("左側重點 Left Metric", 1.1, 2.1, 4.8, 0.7, tb => tb.FontSize(16).Bold().Color("242424"));
                s.AddConnector(6.3, 3.1, 7.0, 3.1, "0F6CBD", 1.5, endArrow: true);
                s.AddShape(ShapeKind.RoundedRectangle, 7.1, 1.8, 5.4, 2.6, sh => sh.Fill("EBF3FC").Border("115EA3", 1.0));
                s.AddTextBox("右側摘要 Right Summary", 7.4, 2.1, 4.8, 0.7, tb => tb.FontSize(16).Color("242424"));
            })
            .AddSlide(s =>
            {
                s.BackgroundColor("FFFFFF");
                s.AddTextBox("第二頁圖片 Slide Two", 0.8, 0.5, 11.5, 0.8, tb => tb.FontSize(24).Bold().Color("242424"));
                s.AddImage(png, 1.0, 1.8, 3.2, 2.4);
            })
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourcePptx, new OoxmlPdfExportOptions { IncludeSpeakerNotes = false });

        // Act
        byte[] reversedPptx = MorionDocument.ConvertPdfToPresentation(pdfBytes);

        // Assert
        using var ms = new MemoryStream(reversedPptx, writable: false);
        OoxmlValidationReport validation = MorionDocument.Validate(ms, OoxmlDocumentKind.Presentation);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedPptx, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(reversedPptx);

        Assert.IsTrue(validation.IsValid, string.Join("; ", validation.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(2, report.SlideCount);
        Assert.AreEqual(13.3333, report.SlideWidthInches, 0.02);
        Assert.AreEqual(7.5, report.SlideHeightInches, 0.02);

        PresentationSlideInfo slide1 = report.Slides[0];
        PresentationSlideInfo slide2 = report.Slides[1];
        string slide1Text = string.Join(" | ", slide1.TextLines);
        string slide2Text = string.Join(" | ", slide2.TextLines);

        Assert.IsTrue(slide1Text.Contains("Morion", StringComparison.Ordinal) && slide1Text.Contains("簡報架構", StringComparison.Ordinal), slide1Text);
        Assert.IsTrue(slide1Text.Contains("左側重點", StringComparison.Ordinal) && slide1Text.Contains("Left Metric", StringComparison.Ordinal), slide1Text);
        Assert.IsTrue(slide1Text.Contains("右側摘要", StringComparison.Ordinal) && slide1Text.Contains("Right Summary", StringComparison.Ordinal), slide1Text);
        Assert.IsTrue(slide1.ConnectorCount >= 1, "Expected slide 1 connector arrow to be reconstructed.");
        Assert.IsTrue(slide2Text.Contains("第二頁圖片", StringComparison.Ordinal) && slide2Text.Contains("Slide Two", StringComparison.Ordinal), slide2Text);
        Assert.IsTrue(slide2.ImageCount >= 1, "Expected slide 2 image to be reconstructed.");

        SlideElementBoundsInfo titleBox = slide1.ShapeBounds.First(b => b.TextPreview?.Contains("Morion", StringComparison.Ordinal) == true);
        SlideElementBoundsInfo leftTextBox = slide1.ShapeBounds.First(b => b.TextPreview?.Contains("Left Metric", StringComparison.Ordinal) == true);
        SlideElementBoundsInfo rightTextBox = slide1.ShapeBounds.First(b => b.TextPreview?.Contains("Right Summary", StringComparison.Ordinal) == true);
        SlideElementBoundsInfo leftCard = slide1.ShapeBounds.First(b => b.Kind == "shape" && b.TextPreview is null && b.WInches >= 4.5 && b.XInches < 2.0);
        SlideElementBoundsInfo slide2Image = slide2.ShapeBounds.First(b => b.Kind == "image");

        Assert.AreEqual(0.8, titleBox.XInches, 0.25);
        Assert.AreEqual(0.5, titleBox.YInches, 0.25);
        Assert.AreEqual(1.1, leftTextBox.XInches, 0.25);
        Assert.AreEqual(2.1, leftTextBox.YInches, 0.25);
        Assert.AreEqual(7.4, rightTextBox.XInches, 0.25);
        Assert.AreEqual(2.1, rightTextBox.YInches, 0.25);
        Assert.AreEqual(0.8, leftCard.XInches, 0.25);
        Assert.AreEqual(1.8, leftCard.YInches, 0.25);
        Assert.AreEqual(5.4, leftCard.WInches, 0.25);
        Assert.AreEqual(2.6, leftCard.HInches, 0.25);
        Assert.AreEqual(1.0, slide2Image.XInches, 0.25);
        Assert.AreEqual(1.8, slide2Image.YInches, 0.25);
    }

    /// <summary>
    /// 測試標準 4:3 PDF 頁面逆向轉換為 PowerPoint 時，應還原為 Standard 4:3 (10 x 7.5 吋) 投影片尺寸且零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_Standard4x3Pdf_When_ConvertedToPresentation_Then_Preserves4x3SlideDimensions()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.Slide4x3, p => p.AddPositionedText(72, 72, 400, 40, "Standard 4:3 Slide", 20, true))
            .ToBytes();

        // Act
        byte[] pptxBytes = MorionDocument.ConvertPdfToPresentation(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(pptxBytes);

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, report.SlideCount);
        Assert.AreEqual(10.0, report.SlideWidthInches, 0.02);
        Assert.AreEqual(7.5, report.SlideHeightInches, 0.02);
        Assert.IsTrue(report.Slides[0].TextLines.Any(l => l.Contains("Standard 4:3 Slide", StringComparison.Ordinal)));
    }

    #endregion

    #region PDF to Excel (.xlsx) Round-Trip Tests

    /// <summary>
    /// 測試 Excel 活頁簿轉 PDF 後再逆向還原為 Excel，應還原標頭列與數值/百分比/布林/日期/中文儲存格格線並通過 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithHeadersNumbersPercentagesBooleansDatesAndCjk_When_RoundTrippedViaPdfToWorkbook_Then_ReconstructsTypedGridAndPassesOpenXmlValidator()
    {
        // Arrange
        byte[] sourceXlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Quarterly Sheet").Author("QA Bot").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("季度營收", ws =>
            {
                ws.AddHeaderRow(SheetHeaders);
                ws.AddRow(SheetRow1);
                ws.AddRow(SheetRow2);
            })
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourceXlsx);

        // Act
        byte[] reversedXlsx = MorionDocument.ConvertPdfToWorkbook(pdfBytes);

        // Assert
        using var ms = new MemoryStream(reversedXlsx, writable: false);
        OoxmlValidationReport validation = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedXlsx, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = WorkbookReader.Read(reversedXlsx);

        Assert.IsTrue(validation.IsValid, string.Join("; ", validation.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, wb.Sheets.Count);

        WorksheetReadData sheet = wb.Sheets[0];
        SpreadsheetRowData? headerRow = sheet.Rows.FirstOrDefault(r => r.Cells.Any(c => c.AsString().Contains("產品名稱", StringComparison.Ordinal)));
        SpreadsheetRowData? dataRow1 = sheet.Rows.FirstOrDefault(r => r.Cells.Any(c => c.AsString().Contains("雲端套件", StringComparison.Ordinal)));
        SpreadsheetRowData? dataRow2 = sheet.Rows.FirstOrDefault(r => r.Cells.Any(c => c.AsString().Contains("桌面引擎", StringComparison.Ordinal)));

        Assert.IsNotNull(headerRow, "Expected reconstructed header row.");
        Assert.IsNotNull(dataRow1, "Expected reconstructed first data row.");
        Assert.IsNotNull(dataRow2, "Expected reconstructed second data row.");

        Assert.IsTrue(dataRow1.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Number && c.TryGetDouble(out double q) && Math.Abs(q - 42.0) < 0.001));
        Assert.IsTrue(dataRow1.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Number && c.TryGetDouble(out double rev) && Math.Abs(rev - 12500.5) < 0.01));
        Assert.IsTrue(dataRow1.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Number && c.TryGetDouble(out double pct) && Math.Abs(pct - 0.185) < 0.001));
        Assert.IsTrue(dataRow1.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Boolean && c.TryGetBoolean(out bool b) && b));
        Assert.IsTrue(dataRow1.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Date && c.TryGetDateTime(out DateTime dt) && dt.Year == 2026 && dt.Month == 6 && dt.Day == 1));
        Assert.IsTrue(dataRow2.Cells.Any(c => c.ValueType == SpreadsheetReadValueType.Boolean && c.TryGetBoolean(out bool b) && !b));
    }

    /// <summary>
    /// 測試多頁 PDF 以 OneSheetPerPage=false 轉換為 Excel 時，應將所有頁面合併至單一工作表並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_MultiPagePdf_When_ConvertedToWorkbookWithOneSheetPerPageFalse_Then_MergesPagesIntoSingleWorksheet()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddTable(t => t.AddHeaderRow(EncryptedTableHeaders).AddRow(AlphaTableRow))
            .AddPageBreak()
            .AddTable(t => t.AddHeaderRow(EncryptedTableHeaders).AddRow(BetaTableRow))
            .ToBytes();

        // Act
        byte[] xlsxBytes = MorionDocument.ConvertPdfToWorkbook(pdfBytes, new PdfToWorkbookOptions
        {
            OneSheetPerPage = false,
            SheetNamePrefix = "MergedData"
        });

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = WorkbookReader.Read(xlsxBytes);
        string allText = string.Join(" ", wb.Sheets[0].Rows.SelectMany(r => r.Cells.Select(c => c.AsString())));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, wb.Sheets.Count);
        Assert.AreEqual("MergedData", wb.Sheets[0].Name);
        Assert.IsTrue(allText.Contains("Alpha", StringComparison.Ordinal));
        Assert.IsTrue(allText.Contains("Beta", StringComparison.Ordinal));
    }

    #endregion

    #region Async Save, CancellationToken, Encrypted PDF & Guard Tests

    /// <summary>
    /// 測試 SavePdfAsWordAsync 非同步將磁碟 PDF 轉存為 Word，應寫出合法 .docx 且文字完整保留。
    /// </summary>
    [TestMethod]
    public async Task Given_PdfOnDisk_When_SavePdfAsWordAsync_Then_WritesValidDocxFile()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "word_src.pdf");
        string outputDocx = Path.Combine(_tempDir, "word_out.docx");
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddHeading("Async Word Heading", 1)
            .AddParagraph("Async reverse word payload.")
            .ToBytes();
        await File.WriteAllBytesAsync(inputPdf, pdfBytes);

        // Act
        await MorionDocument.SavePdfAsWordAsync(inputPdf, outputDocx);

        // Assert
        Assert.IsTrue(File.Exists(outputDocx));
        byte[] saved = await File.ReadAllBytesAsync(outputDocx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(saved, OoxmlDocumentKind.Word);
        string text = MorionDocument.ExtractText(outputDocx);

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsTrue(text.Contains("Async Word Heading", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("Async reverse word payload.", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 SavePdfAsPresentationAsync 非同步將磁碟 PDF 轉存為 PowerPoint，應寫出合法 .pptx 且保留投影片內容。
    /// </summary>
    [TestMethod]
    public async Task Given_PdfOnDisk_When_SavePdfAsPresentationAsync_Then_WritesValidPptxFile()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "ppt_src.pdf");
        string outputPptx = Path.Combine(_tempDir, "ppt_out.pptx");
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.Slide16x9, p => p.AddPositionedText(72, 72, 500, 48, "Async Slide Title", 24, true))
            .ToBytes();
        await File.WriteAllBytesAsync(inputPdf, pdfBytes);

        // Act
        await MorionDocument.SavePdfAsPresentationAsync(inputPdf, outputPptx);

        // Assert
        Assert.IsTrue(File.Exists(outputPptx));
        byte[] saved = await File.ReadAllBytesAsync(outputPptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(saved, OoxmlDocumentKind.Presentation);
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(outputPptx);

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, report.SlideCount);
        Assert.IsTrue(report.Slides[0].TextLines.Any(l => l.Contains("Async Slide Title", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試 SavePdfAsWorkbookAsync 非同步將磁碟 PDF 轉存為 Excel，應寫出合法 .xlsx 且保留欄位資料。
    /// </summary>
    [TestMethod]
    public async Task Given_PdfOnDisk_When_SavePdfAsWorkbookAsync_Then_WritesValidXlsxFile()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "xls_src.pdf");
        string outputXlsx = Path.Combine(_tempDir, "xls_out.xlsx");
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddTable(t => t.AddHeaderRow(EncryptedTableHeaders).AddRow(EncryptedTableRow))
            .ToBytes();
        await File.WriteAllBytesAsync(inputPdf, pdfBytes);

        // Act
        await MorionDocument.SavePdfAsWorkbookAsync(inputPdf, outputXlsx);

        // Assert
        Assert.IsTrue(File.Exists(outputXlsx));
        byte[] saved = await File.ReadAllBytesAsync(outputXlsx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(saved, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = WorkbookReader.Read(outputXlsx);
        string allText = string.Join(" ", wb.Sheets[0].Rows.SelectMany(r => r.Cells.Select(c => c.AsString())));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsTrue(allText.Contains("License", StringComparison.Ordinal));
        Assert.IsTrue(allText.Contains("2500", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 ConvertPdfToWordAsync(byte[])，應拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ConvertPdfToWordAsyncWithBytes_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Cancel test").ToBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ConvertPdfToWordAsync(pdfBytes, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 SavePdfAsPresentationAsync，應拋出 OperationCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_SavePdfAsPresentationAsync_Then_ThrowsOperationCanceledException()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "cancel_ppt.pdf");
        string outputPptx = Path.Combine(_tempDir, "cancel_ppt.pptx");
        byte[] pdfBytes = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Cancel PPT").ToBytes();
        await File.WriteAllBytesAsync(inputPdf, pdfBytes);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.SavePdfAsPresentationAsync(inputPdf, outputPptx, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(act);
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 ConvertPdfToWorkbookAsync(Stream)，應拋出 OperationCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ConvertPdfToWorkbookAsyncWithStream_Then_ThrowsOperationCanceledException()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Cancel XLS").ToBytes();
        using var ms = new MemoryStream(pdfBytes, writable: false);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ConvertPdfToWorkbookAsync(ms, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(act);
    }

    /// <summary>
    /// 測試對受 AES-256 密碼保護的 PDF 傳入正確 PdfReadOptions 執行 Word/PowerPoint/Excel 逆向轉換，應成功解密並輸出合法 OOXML。
    /// </summary>
    [TestMethod]
    public void Given_PasswordProtectedPdf_When_ConvertedWithValidPassword_Then_DecryptsAndProducesValidWordPptxAndXlsx()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("secret-user-2026", "secret-owner-2026", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddHeading("Confidential Brief", 1)
            .AddTable(t => t.AddHeaderRow(EncryptedTableHeaders).AddRow(EncryptedTableRow))
            .ToBytes();
        var readOpts = new PdfReadOptions("secret-user-2026");

        // Act
        byte[] docx = MorionDocument.ConvertPdfToWord(encryptedPdf, new PdfToWordOptions { ReadOptions = readOpts });
        byte[] pptx = MorionDocument.ConvertPdfToPresentation(encryptedPdf, new PdfToPresentationOptions { ReadOptions = readOpts });
        byte[] xlsx = MorionDocument.ConvertPdfToWorkbook(encryptedPdf, new PdfToWorkbookOptions { ReadOptions = readOpts });

        // Assert
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word).Count);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation).Count);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet).Count);
        using var wordMs = new MemoryStream(docx, writable: false);
        Assert.IsTrue(MorionDocument.ExtractText(wordMs).Contains("Confidential Brief", StringComparison.Ordinal));
        PresentationSlidesInspectionReport pptReport = MorionDocument.InspectPresentationSlides(pptx);
        Assert.IsTrue(pptReport.Slides[0].TextLines.Any(l => l.Contains("Confidential Brief", StringComparison.Ordinal)));
        WorkbookReadData wb = WorkbookReader.Read(xlsx);
        Assert.IsTrue(wb.Sheets[0].Rows.SelectMany(r => r.Cells).Any(c => c.AsString().Contains("License", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試對受密碼保護的 PDF 傳入錯誤密碼執行逆向轉換時，應拋出 PdfEncryptionException。
    /// </summary>
    [TestMethod]
    public void Given_PasswordProtectedPdf_When_ConvertedWithWrongPassword_Then_ThrowsPdfEncryptionException()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("correct-pass", "owner-pass", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddParagraph("Protected text.")
            .ToBytes();

        // Act
        Action act = () => MorionDocument.ConvertPdfToWord(encryptedPdf, new PdfToWordOptions { Password = "wrong-password" });

        // Assert
        Assert.ThrowsException<PdfEncryptionException>(act);
    }

    /// <summary>
    /// 測試嘗試將 PDF 逆向存檔為含巨集副檔名 (.docm) 時，應立即拒絕並拋出 NotSupportedException。
    /// </summary>
    [TestMethod]
    public void Given_MacroEnabledOutputExtension_When_SavePdfAsWord_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "macro_src.pdf");
        string outputDocm = Path.Combine(_tempDir, "forbidden.docm");
        File.WriteAllBytes(inputPdf, MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Guard").ToBytes());

        // Act
        Action act = () => MorionDocument.SavePdfAsWord(inputPdf, outputDocm);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    #endregion

    #region Visual QA Regression Tests (DataBar/Merges/Landscape, PPT Alignment, Word Inline Bold & Spans)

    /// <summary>
    /// 測試含全寬合併標題列、條件格式 DataBar、合併合計列與橫向版面之 Excel 經 PDF 逆向還原後，
    /// 不應因 DataBar 產生幽靈欄位、應保留合併儲存格與橫向 FitToWidth 設定且 A 欄不膨脹。
    /// </summary>
    [TestMethod]
    public void Given_LandscapeWorkbookWithMergedBannerAndDataBars_When_RoundTrippedViaPdfToWorkbook_Then_PreservesExactColumnsMergesAndLandscapePageSetup()
    {
        // Arrange
        byte[] sourceXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("營運總表", ws =>
            {
                ws.MergeCells("A1:D1")
                    .Cell("A1", c => c.Text("2026 Q2 企業部門營運績效總表 Summary Banner").Bold().Fill("0F6CBD").FontColor("FFFFFF").Align(TextAlignment.Center))
                    .RowHeight(1, 26.0);
                ws.Cell(2, 1, c => c.Text(DataBarSheetHeaders[0]).Bold().Fill("EBF3FC"))
                    .Cell(2, 2, c => c.Text(DataBarSheetHeaders[1]).Bold().Fill("EBF3FC"))
                    .Cell(2, 3, c => c.Text(DataBarSheetHeaders[2]).Bold().Fill("EBF3FC"))
                    .Cell(2, 4, c => c.Text(DataBarSheetHeaders[3]).Bold().Fill("EBF3FC"));
                ws.Cell(3, 1, c => c.Text("雲端研發部"))
                    .Cell(3, 2, c => c.Number(1450000).NumberFormat("NT$#,##0"))
                    .Cell(3, 3, c => c.Number(1200000).NumberFormat("NT$#,##0"))
                    .Cell(3, 4, c => c.Number(1.208).NumberFormat("0.0%"));
                ws.Cell(4, 1, c => c.Text("企業解決方案"))
                    .Cell(4, 2, c => c.Number(980000).NumberFormat("NT$#,##0"))
                    .Cell(4, 3, c => c.Number(1000000).NumberFormat("NT$#,##0"))
                    .Cell(4, 4, c => c.Number(0.98).NumberFormat("0.0%"));
                ws.Cell(5, 1, c => c.Text("平台維運部"))
                    .Cell(5, 2, c => c.Number(640000).NumberFormat("NT$#,##0"))
                    .Cell(5, 3, c => c.Number(700000).NumberFormat("NT$#,##0"))
                    .Cell(5, 4, c => c.Number(0.914).NumberFormat("0.0%"));
                ws.MergeCells("A6:B6")
                    .Cell(6, 1, c => c.Text("總計").Bold().Fill("F5F5F5").Align(TextAlignment.Center))
                    .Cell(6, 3, c => c.Number(2900000).Bold().NumberFormat("NT$#,##0").Fill("F5F5F5"))
                    .Cell(6, 4, c => c.Number(1.059).Bold().NumberFormat("0.0%").Fill("F5F5F5"));
                ws.AddConditionalFormatting("B3:B5", cf => cf.DataBar("0F6CBD"));
                ws.PageSetup(ps => ps.Landscape().FitToWidth(1, 0));
            })
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourceXlsx);

        // Act
        byte[] reversedXlsx = MorionDocument.ConvertPdfToWorkbook(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedXlsx, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = WorkbookReader.Read(reversedXlsx);
        WorksheetReadData sheet = wb.Sheets[0];
        XDocument sheetXml = ReadZipXmlPart(reversedXlsx, "xl/worksheets/sheet1.xml");
        List<string> mergedRefs = sheetXml.Descendants()
            .Where(e => e.Name.LocalName == "mergeCell")
            .Select(e => (string?)e.Attribute("ref") ?? string.Empty)
            .ToList();
        XElement? pageSetup = sheetXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "pageSetup");
        XElement? pageSetUpPr = sheetXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "pageSetUpPr");
        XElement? col1 = sheetXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "col" && (string?)e.Attribute("min") == "1");
        SpreadsheetRowData? cloudRow = sheet.Rows.FirstOrDefault(r => r.Cells.Any(c => c.AsString().Contains("雲端研發部", StringComparison.Ordinal)));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsNotNull(cloudRow, "Expected reconstructed data row for 雲端研發部.");
        Assert.AreEqual(4, cloudRow.Cells.Max(c => c.Column1Based), "DataBar overlays must not create phantom columns beyond column D (4).");
        Assert.IsTrue(mergedRefs.Contains("A2:D2"), $"Expected full-width banner merge A2:D2, got: {string.Join(", ", mergedRefs)}");
        Assert.IsTrue(mergedRefs.Contains("A7:B7"), $"Expected summary merge A7:B7, got: {string.Join(", ", mergedRefs)}");
        Assert.IsNotNull(pageSetup);
        Assert.AreEqual("landscape", (string?)pageSetup.Attribute("orientation"));
        Assert.AreEqual("1", (string?)pageSetup.Attribute("fitToWidth"));
        Assert.IsNotNull(pageSetUpPr);
        Assert.AreEqual("1", (string?)pageSetUpPr.Attribute("fitToPage"));
        Assert.IsNotNull(col1);
        double col1Width = double.Parse((string)col1.Attribute("width")!, CultureInfo.InvariantCulture);
        Assert.IsTrue(col1Width < 30.0, string.Create(CultureInfo.InvariantCulture, $"Merged banner should distribute width instead of inflating column A to {col1Width:0.##}."));
    }

    /// <summary>
    /// 測試簡報圓角卡片內之置中徽章與多行靠左換行內文/條列經 PDF 逆向還原為 PPTX 後，
    /// 卡片內文與條列應維持靠左對齊 (algn="l") 而置中徽章仍保留置中 (algn="ctr")。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithRoundedCardLeftWrappedBodyAndCenteredBadge_When_RoundTrippedViaPdfToPresentation_Then_PreservesLeftAlignedBodyAndCenteredBadge()
    {
        // Arrange
        byte[] sourcePptx = MorionDocument.CreatePresentation()
            .WithSlideSize(SlideSizePreset.Widescreen16x9)
            .AddSlide(s =>
            {
                s.BackgroundColor("F5F5F5");
                s.AddShape(ShapeKind.RoundedRectangle, 0.8, 1.2, 5.8, 4.4, sh => sh.Fill("FFFFFF").Border("0F6CBD", 1.0));
                s.AddShape(ShapeKind.RoundedRectangle, 2.5, 1.45, 2.4, 0.42, sh => sh.Fill("EBF3FC").Border("0F6CBD", 0.75));
                s.AddTextBox("CORE ENGINE", 2.5, 1.48, 2.4, 0.36, tb => tb.FontSize(12).Bold().Color("0F6CBD").Align(TextAlignment.Center));
                s.AddTextBox(
                    "Pure managed NativeAOT pipeline designed for deterministic enterprise documents with zero external native dependencies.",
                    1.05, 2.15, 5.2, 1.3,
                    tb => tb.FontSize(13).Color("242424").Align(TextAlignment.Left));
                s.AddTextBox(
                    "• Full bidirectional OOXML and PDF conversion\n• Zero third-party packages and strict schema validation",
                    1.05, 3.6, 5.2, 1.5,
                    tb => tb.FontSize(12.5).Color("242424").Align(TextAlignment.Left));
            })
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourcePptx, new OoxmlPdfExportOptions { IncludeSpeakerNotes = false });

        // Act
        byte[] reversedPptx = MorionDocument.ConvertPdfToPresentation(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedPptx, OoxmlDocumentKind.Presentation);
        XDocument slideXml = ReadZipXmlPart(reversedPptx, "ppt/slides/slide1.xml");
        List<XElement> paragraphs = slideXml.Descendants().Where(e => e.Name.LocalName == "p").ToList();
        XElement? badgePara = paragraphs.FirstOrDefault(p => string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)).Contains("CORE ENGINE", StringComparison.Ordinal));
        List<XElement> bodyParas = paragraphs.Where(p =>
        {
            string t = string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
            return t.Contains("NativeAOT", StringComparison.Ordinal) ||
                   t.Contains("bidirectional", StringComparison.Ordinal) ||
                   t.Contains("schema validation", StringComparison.Ordinal);
        }).ToList();

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsNotNull(badgePara, "Expected reconstructed centered badge text.");
        string? badgeAlign = (string?)badgePara.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")?.Attribute("algn");
        Assert.AreEqual("ctr", badgeAlign, "Centered pill badge should retain center alignment.");
        Assert.IsTrue(bodyParas.Count >= 2, "Expected reconstructed wrapped body and bullet paragraphs.");
        foreach (XElement bp in bodyParas)
        {
            string? algn = (string?)bp.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")?.Attribute("algn");
            Assert.AreNotEqual("ctr", algn, $"Left-aligned card body/bullet must not be center-aligned: {bp.Value}");
        }
    }

    /// <summary>
    /// 測試含兩行折行標題與含 ColSpan/RowSpan 合併儲存格表格之 Word 文件經 PDF 逆向還原後，
    /// 應合併為單一折行 Heading1 標題、維持統一內文段落並正確還原表格 gridSpan 與 vMerge。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithWrappedHeadingAndMergedTable_When_RoundTrippedViaPdfToWord_Then_PreservesWrappedHeadingAndTableSpans()
    {
        // Arrange
        byte[] sourceDocx = MorionDocument.CreateWord()
            .AddHeading("2. 跨頁合併儲存格表格與重複表頭完整驗證說明 (Multi-Page Merged Table Verification Guide)", 1)
            .AddParagraph("本報告完整驗證 Morion.Document 1.2.0 原生純託管引擎於中英雙語排版與跨平台文件輸出流程，並全程維持零外部相依與決定性輸出。")
            .AddTable(t => t
                .AddHeaderRow(r => r.AddCell("季度評估摘要 Banner", cb => cb.ColSpan(3).Shading("0F6CBD").Color("FFFFFF").Bold().Align(TextAlignment.Center)))
                .AddRow(MergedWordColHeaders)
                .AddRow(r => r
                    .AddCell("核心引擎", cb => cb.RowSpan(2).Bold())
                    .AddCell("建置速度")
                    .AddCell("Pass"))
                .AddRow(r => r
                    .AddCell("記憶體用量")
                    .AddCell("Pass")))
            .ToBytes();
        byte[] pdfBytes = MorionDocument.ConvertToPdf(sourceDocx);

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        XElement body = docXml.Root!.Elements().First(e => e.Name.LocalName == "body");
        List<XElement> topLevelParas = body.Elements().Where(e => e.Name.LocalName == "p").ToList();
        List<XElement> h1Paras = topLevelParas.Where(p =>
            p.Descendants().Any(e => e.Name.LocalName == "pStyle" && (string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "val") == "Heading1")).ToList();
        XElement? bodyPara = topLevelParas.FirstOrDefault(p =>
            string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)).Contains("本報告完整驗證", StringComparison.Ordinal));
        bool hasGridSpan3 = docXml.Descendants().Any(e =>
            e.Name.LocalName == "gridSpan" &&
            string.Equals((string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "val"), "3", StringComparison.Ordinal));
        bool hasVMergeRestart = docXml.Descendants().Any(e =>
            e.Name.LocalName == "vMerge" &&
            string.Equals((string?)e.Attributes().FirstOrDefault(a => a.Name.LocalName == "val"), "restart", StringComparison.Ordinal));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, h1Paras.Count, $"Expected wrapped 2-line heading to stay merged as one Heading1, got {h1Paras.Count}.");
        string h1Text = string.Concat(h1Paras[0].Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
        Assert.IsTrue(h1Text.Contains("跨頁合併儲存格表格", StringComparison.Ordinal) && h1Text.Contains("Verification Guide", StringComparison.Ordinal), h1Text);
        Assert.IsNotNull(bodyPara, "Expected unified wrapped body paragraph.");
        string bodyText = string.Concat(bodyPara.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
        Assert.IsTrue(bodyText.Contains("Morion.Document 1.2.0", StringComparison.Ordinal) && bodyText.Contains("決定性輸出", StringComparison.Ordinal), bodyText);
        Assert.IsTrue(hasGridSpan3, "Expected reconstructed Word table full-width banner to preserve <w:gridSpan w:val=\"3\"/>.");
        Assert.IsTrue(hasVMergeRestart, "Expected reconstructed Word table RowSpan cell to preserve <w:vMerge w:val=\"restart\"/>.");
    }

    /// <summary>
    /// 測試含行內粗體英文片語與正常字重混排之多行折行 PDF 段落逆向轉為 Word 時，
    /// 應維持為單一完整段落（不得裂解為多個全粗體段落），並忠實保留行內粗體與正常字重 run。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithMixedInlineBoldWrappedLines_When_ConvertedToWord_Then_KeepsSingleParagraphWithMixedBoldAndRegularRuns()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.FontSize(10.5);
                    t.Span("This specification verifies ");
                    t.Span("Morion.Document 1.2.0").Bold();
                    t.Span(" pure managed NativeAOT conversion for mixed ");
                    t.Span("(CJK + Latin Typography)").Bold();
                    t.Span(" layouts with standard page margins configured as ");
                    t.Span("Top/Bottom = 0.85 in").Bold();
                    t.Span(" across deterministic regression suites.");
                });
            }))
            .ToBytes();

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        XElement body = docXml.Root!.Elements().First(e => e.Name.LocalName == "body");
        List<XElement> contentParas = body.Elements()
            .Where(e => e.Name.LocalName == "p" && !string.IsNullOrWhiteSpace(string.Concat(e.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value))))
            .ToList();

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.AreEqual(1, contentParas.Count, $"Expected wrapped mixed-bold paragraph to stay unified as 1 paragraph, got {contentParas.Count}: {string.Join(" || ", contentParas.Select(p => p.Value))}");
        List<XElement> runs = contentParas[0].Elements().Where(e => e.Name.LocalName == "r").ToList();
        string fullText = string.Concat(runs.SelectMany(r => r.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)));
        List<string> boldRunTexts = runs
            .Where(r => r.Descendants().Any(e => e.Name.LocalName == "b"))
            .Select(r => string.Concat(r.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)))
            .ToList();
        List<string> regularRunTexts = runs
            .Where(r => !r.Descendants().Any(e => e.Name.LocalName == "b"))
            .Select(r => string.Concat(r.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)))
            .ToList();

        Assert.IsTrue(fullText.Contains("Morion.Document 1.2.0", StringComparison.Ordinal), fullText);
        Assert.IsTrue(fullText.Contains("Top/Bottom = 0.85 in", StringComparison.Ordinal), fullText);
        Assert.IsTrue(fullText.Contains("deterministic regression suites.", StringComparison.Ordinal), fullText);
        Assert.IsTrue(boldRunTexts.Any(t => t.Contains("Morion.Document 1.2.0", StringComparison.Ordinal)), string.Join(" | ", boldRunTexts));
        Assert.IsTrue(boldRunTexts.Any(t => t.Contains("Top/Bottom = 0.85 in", StringComparison.Ordinal)), string.Join(" | ", boldRunTexts));
        Assert.IsTrue(regularRunTexts.Any(t => t.Contains("This specification verifies", StringComparison.Ordinal)), string.Join(" | ", regularRunTexts));
        Assert.IsTrue(regularRunTexts.Any(t => t.Contains("deterministic regression suites.", StringComparison.Ordinal)), string.Join(" | ", regularRunTexts));
    }

    /// <summary>
    /// 測試 PDF 中含孤立多區段水平列（如左右對齊金額、左右簽章欄、水平軸標籤）逆向轉換為 Word 時，
    /// MergeRowSegmentsToLine 必須完整合併所有區段之 Runs，絕不遺失右側區段文字與粗體樣式。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithIsolatedMultiSegmentHorizontalRows_When_ConvertedToWord_Then_PreservesAllRightSideSegmentsAndStyles()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithFooter(string.Empty, includePageNumbers: false)
            .AddPage(PdfPageSize.A4Portrait, p =>
            {
                p.AddPositionedText(54, 72, 160, 22, "總計金額：", 11, bold: false);
                p.AddPositionedText(390, 72, 150, 22, "NT$ 462,000", 11, bold: true, colorHex: "0F6CBD");
                p.AddPositionedText(54, 130, 480, 22, "以上金額經雙方確認無誤並依約定條款辦理結算。", 10.5, bold: false);
                p.AddPositionedText(54, 210, 180, 22, "甲方授權簽章", 10.5, bold: true);
                p.AddPositionedText(310, 210, 230, 22, "乙方財務核章 (Morion Finance)", 10.5, bold: true);
                p.AddPositionedText(54, 270, 480, 22, "本單據一式兩份並作為財務稽核歸檔憑證。", 10.5, bold: false);
                p.AddPositionedText(60, 350, 100, 20, "Q1 基準", 9.5, bold: false);
                p.AddPositionedText(220, 350, 100, 20, "Q2 最佳化", 9.5, bold: false);
                p.AddPositionedText(380, 350, 100, 20, "Q3 串流化", 9.5, bold: false);
            })
            .ToBytes();

        // Act
        byte[] reversedDocx = MorionDocument.ConvertPdfToWord(pdfBytes);

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(reversedDocx, OoxmlDocumentKind.Word);
        XDocument docXml = ReadZipXmlPart(reversedDocx, "word/document.xml");
        List<XElement> paras = docXml.Root!.Elements().First(e => e.Name.LocalName == "body")
            .Elements().Where(e => e.Name.LocalName == "p").ToList();
        XElement? totalPara = paras.FirstOrDefault(p =>
            string.Concat(p.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)).Contains("總計金額：", StringComparison.Ordinal));
        XElement? signPara = paras.FirstOrDefault(p =>
            string.Concat(p.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)).Contains("甲方授權簽章", StringComparison.Ordinal));
        XElement? axisPara = paras.FirstOrDefault(p =>
            string.Concat(p.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)).Contains("Q1 基準", StringComparison.Ordinal));

        Assert.AreEqual(0, sdkErrors.Count, string.Join("\n", sdkErrors));
        Assert.IsNotNull(totalPara, "Expected total amount row paragraph.");
        string totalText = string.Concat(totalPara.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value));
        Assert.IsTrue(totalText.Contains("NT$ 462,000", StringComparison.Ordinal), $"Right-side amount dropped: {totalText}");
        bool amountBold = totalPara.Elements().Where(e => e.Name.LocalName == "r")
            .Any(r => r.Descendants().Any(e => e.Name.LocalName == "b") &&
                      string.Concat(r.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)).Contains("462,000", StringComparison.Ordinal));
        Assert.IsTrue(amountBold, "Expected right-side bold amount run to preserve <w:b/>.");

        Assert.IsNotNull(signPara, "Expected signature row paragraph.");
        string signText = string.Concat(signPara.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value));
        Assert.IsTrue(signText.Contains("乙方財務核章", StringComparison.Ordinal) && signText.Contains("Morion Finance", StringComparison.Ordinal),
            $"Right-side signature dropped: {signText}");

        Assert.IsNotNull(axisPara, "Expected horizontal axis row paragraph.");
        string axisText = string.Concat(axisPara.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value));
        Assert.IsTrue(axisText.Contains("Q2 最佳化", StringComparison.Ordinal) && axisText.Contains("Q3 串流化", StringComparison.Ordinal),
            $"Middle/right horizontal axis labels dropped: {axisText}");
    }

    #endregion

    private static XDocument ReadZipXmlPart(byte[] zipBytes, string partPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        ZipArchiveEntry? entry = archive.GetEntry(partPath);
        Assert.IsNotNull(entry, $"Expected OPC part '{partPath}' in package.");
        using Stream stream = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(stream);
    }
}
