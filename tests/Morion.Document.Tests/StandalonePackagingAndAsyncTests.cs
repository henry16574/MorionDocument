using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Presentation;

namespace Morion.Document.Tests;

[TestClass]
public sealed class StandalonePackagingAndAsyncTests
{
    private static readonly string[] ChartCategories = ["Q1", "Q2"];
    private static readonly double[] ChartSeriesValues = [10, 20];
    private static readonly string[] TableHeaders = ["K", "V"];
    private static readonly string[] TableRow = ["1", "2"];
    private static readonly object?[] SheetRow = ["A", 1];
    private static readonly object?[] SingleARow = ["A"];
    private static readonly object?[] SingleValRow = ["Val"];
    private static readonly object?[] FirstRow = ["A1Val"];
    private static readonly object?[] SecondRow = ["B1Val"];
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_StandaloneAsyncTests_Deterministic");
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

    #region Async Facade Tests

    /// <summary>
    /// 測試對磁碟上的合法 Word 檔案執行 ValidateAsync，應非同步通過驗證並回傳 Word 文件類型。
    /// </summary>
    [TestMethod]
    public async Task Given_ValidDocxOnDisk_When_ValidateAsync_Then_ReturnsValidWordReport()
    {
        // Arrange
        string path = Path.Combine(_tempDir, "valid.docx");
        MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Async Validation").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitle("Hello Async")
            .AddParagraph("Deterministic async validation body.")
            .Save(path);

        // Act
        OoxmlValidationReport report = await MorionDocument.ValidateAsync(path, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues.Select(i => $"{i.Code}:{i.Message}")));
        Assert.AreEqual(OoxmlDocumentKind.Word, report.DetectedKind);
    }

    /// <summary>
    /// 測試對記憶體串流執行 InspectAsync 與 ExtractTextAsync，應正確回傳中繼資料與文字內容。
    /// </summary>
    [TestMethod]
    public async Task Given_DocxStream_When_InspectAsync_Then_ReturnsExpectedMetadataAndText()
    {
        // Arrange
        byte[] bytes = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Stream Spec").Author("Tester"))
            .AddParagraph("Async stream inspection payload.")
            .ToBytes();
        using var ms = new MemoryStream(bytes, writable: false);

        // Act
        OoxmlInspectionReport report = await MorionDocument.InspectAsync(ms);

        // Assert
        Assert.AreEqual(OoxmlDocumentKind.Word, report.Kind);
        Assert.AreEqual("Stream Spec", report.Title);
        Assert.AreEqual("Tester", report.Author);
        StringAssert.Contains(report.ExtractedTextPreview, "Async stream inspection payload.");
    }

    /// <summary>
    /// 測試對磁碟 Word 檔案執行 ExtractTextAsync，應正確擷取段落文字。
    /// </summary>
    [TestMethod]
    public async Task Given_SavedDocxFile_When_ExtractTextAsync_Then_ReturnsExtractedText()
    {
        // Arrange
        string path = Path.Combine(_tempDir, "extract.docx");
        MorionDocument.CreateWord().AddParagraph("Extracted async line.").Save(path);

        // Act
        string text = await MorionDocument.ExtractTextAsync(path);

        // Assert
        StringAssert.Contains(text, "Extracted async line.");
    }

    /// <summary>
    /// 測試透過 SaveAsPdfAsync 將 Word 檔案非同步轉存為 PDF，應寫入合法 PDF 標頭並通過 PDF 檢查。
    /// </summary>
    [TestMethod]
    public async Task Given_SavedDocxFile_When_SaveAsPdfAsync_Then_WritesValidPdfFile()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "source.docx");
        string outputPdf = Path.Combine(_tempDir, "out", "converted.pdf");
        MorionDocument.CreateWord().AddHeading("Async PDF Export", 1).AddParagraph("PDF content.").Save(inputPath);

        // Act
        await MorionDocument.SaveAsPdfAsync(inputPath, outputPdf);

        // Assert
        Assert.IsTrue(File.Exists(outputPdf));
        PdfInspectionReport inspection = MorionDocument.InspectPdf(outputPdf);
        Assert.IsTrue(inspection.IsValid, string.Join("; ", inspection.Issues));
        Assert.IsTrue(inspection.PageCount >= 1);
    }

    /// <summary>
    /// 測試透過 SaveAsHtmlAsync 將 Word 檔案非同步轉存為 HTML5，應寫入含內容之 HTML 檔案。
    /// </summary>
    [TestMethod]
    public async Task Given_SavedDocxFile_When_SaveAsHtmlAsync_Then_WritesHtml5Document()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "source_html.docx");
        string outputHtml = Path.Combine(_tempDir, "html_out", "converted.html");
        MorionDocument.CreateWord().AddParagraph("Async HTML5 body text.").Save(inputPath);

        // Act
        await MorionDocument.SaveAsHtmlAsync(inputPath, outputHtml);

        // Assert
        Assert.IsTrue(File.Exists(outputHtml));
        string html = await File.ReadAllTextAsync(outputHtml, Encoding.UTF8);
        StringAssert.Contains(html, "Async HTML5 body text.");
    }

    /// <summary>
    /// 測試透過 MergeWordAsync 合併兩份 Word 檔案，應產出包含兩者文字之合法合併文件。
    /// </summary>
    [TestMethod]
    public async Task Given_TwoDocxFiles_When_MergeWordAsync_Then_CombinesBothDocuments()
    {
        // Arrange
        string docA = Path.Combine(_tempDir, "a.docx");
        string docB = Path.Combine(_tempDir, "b.docx");
        MorionDocument.CreateWord().AddParagraph("Alpha Doc Content").Save(docA);
        MorionDocument.CreateWord().AddParagraph("Beta Doc Content").Save(docB);
        string[] paths = [docA, docB];

        // Act
        byte[] merged = await MorionDocument.MergeWordAsync(paths);

        // Assert
        string text = await MorionDocument.ExtractTextAsync(merged);
        StringAssert.Contains(text, "Alpha Doc Content");
        StringAssert.Contains(text, "Beta Doc Content");
    }

    /// <summary>
    /// 測試透過 MergePresentationsAsync 合併兩份簡報，應產出包含兩張投影片之合併簡報。
    /// </summary>
    [TestMethod]
    public async Task Given_TwoPresentations_When_MergePresentationsAsync_Then_CombinesSlides()
    {
        // Arrange
        byte[] deckA = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Deck One")).ToBytes();
        byte[] deckB = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Deck Two")).ToBytes();
        byte[][] decks = [deckA, deckB];

        // Act
        byte[] merged = await MorionDocument.MergePresentationsAsync(decks);

        // Assert
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(merged);
        Assert.AreEqual(2, report.SlideCount);
    }

    /// <summary>
    /// 測試透過 MergeWorkbooksAsync 合併兩份活頁簿，應保留兩份來源工作表。
    /// </summary>
    [TestMethod]
    public async Task Given_TwoWorkbooks_When_MergeWorkbooksAsync_Then_CombinesSheets()
    {
        // Arrange
        byte[] wbA = MorionDocument.CreateWorkbook().AddSheet("First", ws => ws.AddRow(FirstRow)).ToBytes();
        byte[] wbB = MorionDocument.CreateWorkbook().AddSheet("Second", ws => ws.AddRow(SecondRow)).ToBytes();
        byte[][] workbooks = [wbA, wbB];

        // Act
        byte[] merged = await MorionDocument.MergeWorkbooksAsync(workbooks);

        // Assert
        string text = await MorionDocument.ExtractTextAsync(merged);
        StringAssert.Contains(text, "A1Val");
        StringAssert.Contains(text, "B1Val");
    }

    /// <summary>
    /// 測試透過 CompressImagesAsync 壓縮內嵌 24-bit BMP 之 Word 套件，應自動轉為 PNG 並節省位元組。
    /// </summary>
    [TestMethod]
    public async Task Given_DocxWithBmp_When_CompressImagesAsync_Then_ConvertsBmpToPng()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "bmp_in.docx");
        string outputPath = Path.Combine(_tempDir, "bmp_out.docx");
        byte[] bmp = CreateDeterministicBmp24(32, 32);
        MorionDocument.CreateWord().AddImage(bmp).Save(inputPath);

        // Act
        OoxmlImageCompressionReport report = await MorionDocument.CompressImagesAsync(inputPath, outputPath);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        Assert.AreEqual(1, report.ImagesCompressed);
        Assert.AreEqual(OoxmlImageFormat.Png, report.Entries[0].NewFormat);
    }

    /// <summary>
    /// 測試透過 FillPdfFormToFileAsync 非同步填寫 PDF AcroForm 並輸出至檔案，應可還原新填寫值。
    /// </summary>
    [TestMethod]
    public async Task Given_PdfWithAcroForm_When_FillPdfFormToFileAsync_Then_WritesFilledFieldValues()
    {
        // Arrange
        string inputPdf = Path.Combine(_tempDir, "form_in.pdf");
        string outputPdf = Path.Combine(_tempDir, "form_out.pdf");
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddTextField("customer_name", "Customer", "Initial")
            .ToBytes();
        await File.WriteAllBytesAsync(inputPdf, sourcePdf);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["customer_name"] = "Contoso" };

        // Act
        await MorionDocument.FillPdfFormToFileAsync(inputPdf, outputPdf, values);

        // Assert
        Assert.IsTrue(File.Exists(outputPdf));
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(outputPdf);
        Assert.AreEqual("Contoso", fields.Single(f => f.FullName == "customer_name").Value);
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 ValidateAsync(string)，應拋出 OperationCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ValidateAsyncWithPath_Then_ThrowsOperationCanceledException()
    {
        // Arrange
        string path = Path.Combine(_tempDir, "cancel.docx");
        MorionDocument.CreateWord().AddParagraph("Cancel test").Save(path);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ValidateAsync(path, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(act);
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 ConvertToPdfAsync(byte[])，應拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ConvertToPdfAsyncWithBytes_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Cancel PDF").ToBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ConvertToPdfAsync(docx, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    /// <summary>
    /// 測試傳入已取消之 CancellationToken 呼叫 ConvertToHtmlAsync(Stream)，應拋出 OperationCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ConvertToHtmlAsyncWithStream_Then_ThrowsOperationCanceledException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Cancel HTML").ToBytes();
        using var ms = new MemoryStream(docx, writable: false);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ConvertToHtmlAsync(ms, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(act);
    }

    #endregion

    #region Deepened ECMA-376 AOT Schema Validator Tests

    /// <summary>
    /// 測試 Word 段落屬性 w:pPr 子元素順序違反 ECMA-376（w:jc 位於 w:pStyle 之前）時，驗證器應回報 DOCX_SCHEMA_ORDER_PPR。
    /// </summary>
    [TestMethod]
    public void Given_WordWithOutOfOrderPPrChildren_When_Validating_Then_ReportsSchemaOrderPPrError()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddHeading("Heading", 1).ToBytes();
        byte[] tampered = PatchZipXmlPart(docx, "word/document.xml", doc =>
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XElement pPr = doc.Descendants(w + "pPr").First();
            pPr.AddFirst(new XElement(w + "jc", new XAttribute(w + "val", "center")));
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "DOCX_SCHEMA_ORDER_PPR"));
    }

    /// <summary>
    /// 測試 Word 文字屬性 w:rPr 子元素順序違反 ECMA-376（w:color 位於 w:b 之前）時，驗證器應回報 DOCX_SCHEMA_ORDER_RPR。
    /// </summary>
    [TestMethod]
    public void Given_WordWithOutOfOrderRPrChildren_When_Validating_Then_ReportsSchemaOrderRPrError()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddRun("Bold Colored", r => r.Bold().Color("0F6CBD")))
            .ToBytes();
        byte[] tampered = PatchZipXmlPart(docx, "word/document.xml", doc =>
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XElement rPr = doc.Descendants(w + "rPr").First();
            XElement color = rPr.Element(w + "color")!;
            color.Remove();
            rPr.AddFirst(color);
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "DOCX_SCHEMA_ORDER_RPR"));
    }

    /// <summary>
    /// 測試 Word 表格屬性 w:tblPr 與章節屬性 w:sectPr 子元素亂序時，驗證器應同時回報對應之 Schema 順序錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WordWithOutOfOrderTblPrAndSectPr_When_Validating_Then_ReportsBothSchemaOrderErrors()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddTable(t => t.AddHeaderRow(TableHeaders).AddRow(TableRow))
            .ToBytes();
        byte[] tampered = PatchZipXmlPart(docx, "word/document.xml", doc =>
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XElement tblPr = doc.Descendants(w + "tblPr").First();
            XElement tblLayout = tblPr.Element(w + "tblLayout")!;
            tblLayout.Remove();
            tblPr.AddFirst(tblLayout);

            XElement sectPr = doc.Descendants(w + "sectPr").First();
            XElement docGrid = sectPr.Element(w + "docGrid")!;
            docGrid.Remove();
            sectPr.AddFirst(docGrid);
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "DOCX_SCHEMA_ORDER_TBLPR"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == "DOCX_SCHEMA_ORDER_SECTPR"));
    }

    /// <summary>
    /// 測試 Excel 工作表子元素順序錯誤（dimension 置於 sheetData 之後）時，驗證器應回報 XLSX_SCHEMA_ORDER_WORKSHEET。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithOutOfOrderWorksheetChildren_When_Validating_Then_ReportsWorksheetOrderError()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("S1", ws => ws.AddRow(SheetRow)).ToBytes();
        byte[] tampered = PatchZipXmlPart(xlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XNamespace s = doc.Root!.Name.Namespace;
            XElement dim = doc.Root.Element(s + "dimension")!;
            dim.Remove();
            doc.Root.Add(dim);
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_SCHEMA_ORDER_WORKSHEET"));
    }

    /// <summary>
    /// 測試 Excel 活頁簿子元素亂序且 sheetId 為 0 時，驗證器應回報 XLSX_SCHEMA_ORDER_WORKBOOK 與 XLSX_INVALID_SHEET_ID。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithOutOfOrderWorkbookAndZeroSheetId_When_Validating_Then_ReportsWorkbookAndSheetIdErrors()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("S1", ws => ws.AddRow(SingleARow)).ToBytes();
        byte[] tampered = PatchZipXmlPart(xlsx, "xl/workbook.xml", doc =>
        {
            XNamespace s = doc.Root!.Name.Namespace;
            XElement bookViews = doc.Root.Element(s + "bookViews")!;
            bookViews.Remove();
            doc.Root.Add(bookViews);
            doc.Descendants(s + "sheet").First().SetAttributeValue("sheetId", "0");
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_SCHEMA_ORDER_WORKBOOK"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_INVALID_SHEET_ID"));
    }

    /// <summary>
    /// 測試 Excel 儲存格參照格式不合法（例如 "1A" 或超出 XFD）時，驗證器應回報 XLSX_INVALID_CELL_REF。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithInvalidCellReference_When_Validating_Then_ReportsInvalidCellRefError()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("S1", ws => ws.AddRow(SingleValRow)).ToBytes();
        byte[] tampered = PatchZipXmlPart(xlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XNamespace s = doc.Root!.Name.Namespace;
            doc.Descendants(s + "c").First().SetAttributeValue("r", "1A");
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_INVALID_CELL_REF"));
    }

    /// <summary>
    /// 測試 PPTX 出現重複之 p:sldId 編號時，驗證器應回報 PPTX_DUPLICATE_SLIDE_ID。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithDuplicateSlideId_When_Validating_Then_ReportsDuplicateSlideIdError()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Slide 1"))
            .AddSlide(s => s.Title("Slide 2"))
            .ToBytes();
        byte[] tampered = PatchZipXmlPart(pptx, "ppt/presentation.xml", doc =>
        {
            List<XElement> sldIds = doc.Descendants().Where(e => e.Name.LocalName == "sldId").ToList();
            sldIds[1].SetAttributeValue("id", sldIds[0].Attribute("id")!.Value);
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "PPTX_DUPLICATE_SLIDE_ID"));
    }

    /// <summary>
    /// 測試 PPTX 投影片圖形包含負數 cx 範圍時，驗證器應回報 OOXML_NEGATIVE_EXTENT。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithNegativeShapeExtent_When_Validating_Then_ReportsNegativeExtentError()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Negative Extent"))
            .ToBytes();
        byte[] tampered = PatchZipXmlPart(pptx, "ppt/slides/slide1.xml", doc =>
        {
            XElement ext = doc.Descendants().First(e => e.Name.LocalName == "ext");
            ext.SetAttributeValue("cx", "-91440");
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OOXML_NEGATIVE_EXTENT"));
    }

    /// <summary>
    /// 測試圖表 c:chartSpace 子元素順序違反 ECMA-376（c:lang 置於 c:chart 之後）時，驗證器應回報 CHART_SCHEMA_ORDER_SPACE。
    /// </summary>
    [TestMethod]
    public void Given_ChartWithOutOfOrderChartSpace_When_Validating_Then_ReportsChartOrderError()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddChart(c => c.Type(ChartType.Column).Title("Sales").Categories(ChartCategories).AddSeries("2026", ChartSeriesValues))
            .ToBytes();
        byte[] tampered = PatchZipXmlPart(docx, "word/charts/chart1.xml", doc =>
        {
            XElement lang = doc.Root!.Elements().First(e => e.Name.LocalName == "lang");
            lang.Remove();
            doc.Root.Add(lang);
        });
        using var ms = new MemoryStream(tampered, writable: false);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "CHART_SCHEMA_ORDER_SPACE"));
    }

    #endregion

    #region Presentation Inspector p:grpSp Recursive Walking Test

    /// <summary>
    /// 測試投影片包含巢狀 p:grpSp 群組圖形時，InspectPresentationSlides 應遞迴解析並套用群組座標縮放與偏移轉換。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithGroupedCardShapes_When_InspectingPresentationSlides_Then_ResolvesTransformedChildBoundsAndText()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Grouped Deck")).ToBytes();
        byte[] groupedPptx = PatchZipXmlPart(basePptx, "ppt/slides/slide1.xml", doc =>
        {
            XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
            XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            XElement spTree = doc.Descendants(p + "spTree").First();
            spTree.Add(new XElement(p + "grpSp",
                new XElement(p + "nvGrpSpPr",
                    new XElement(p + "cNvPr", new XAttribute("id", "900"), new XAttribute("name", "Card Group")),
                    new XElement(p + "cNvGrpSpPr"),
                    new XElement(p + "nvPr")),
                new XElement(p + "grpSpPr",
                    new XElement(a + "xfrm",
                        new XElement(a + "off", new XAttribute("x", "914400"), new XAttribute("y", "1828800")),
                        new XElement(a + "ext", new XAttribute("cx", "3657600"), new XAttribute("cy", "1828800")),
                        new XElement(a + "chOff", new XAttribute("x", "0"), new XAttribute("y", "0")),
                        new XElement(a + "chExt", new XAttribute("cx", "1828800"), new XAttribute("cy", "914400")))),
                new XElement(p + "sp",
                    new XElement(p + "nvSpPr",
                        new XElement(p + "cNvPr", new XAttribute("id", "901"), new XAttribute("name", "Grouped Metric")),
                        new XElement(p + "cNvSpPr"),
                        new XElement(p + "nvPr")),
                    new XElement(p + "spPr",
                        new XElement(a + "xfrm",
                            new XElement(a + "off", new XAttribute("x", "457200"), new XAttribute("y", "228600")),
                            new XElement(a + "ext", new XAttribute("cx", "914400"), new XAttribute("cy", "457200"))),
                        new XElement(a + "prstGeom", new XAttribute("prst", "rect"), new XElement(a + "avLst"))),
                    new XElement(p + "txBody",
                        new XElement(a + "bodyPr"),
                        new XElement(a + "lstStyle"),
                        new XElement(a + "p",
                            new XElement(a + "r",
                                new XElement(a + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1600")),
                                new XElement(a + "t", "Grouped KPI 99.9%")))))));
        });

        // Act
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(groupedPptx);

        // Assert
        PresentationSlideInfo slide = report.Slides[0];
        Assert.IsTrue(slide.TextLines.Contains("Grouped KPI 99.9%"));
        SlideElementBoundsInfo metricBounds = slide.ShapeBounds.Single(b => b.Name == "Grouped Metric");
        Assert.AreEqual(2.0, metricBounds.XInches, 0.01);
        Assert.AreEqual(2.5, metricBounds.YInches, 0.01);
        Assert.AreEqual(2.0, metricBounds.WInches, 0.01);
        Assert.AreEqual(1.0, metricBounds.HInches, 0.01);
    }

    #endregion

    #region SVG / WebP / GIF Media Header & Dimension Tests

    /// <summary>
    /// 測試解析具明確寬高 px 屬性之 SVG 位元組，應回傳 OoxmlImageFormat.Svg、正確 MIME 與像素尺寸。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithExplicitPxDimensions_When_Inspecting_Then_ReturnsSvgFormatAndExactDimensions()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"640px\" height=\"360px\" viewBox=\"0 0 640 360\"><rect width=\"640\" height=\"360\"/></svg>");

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(svg);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Svg, info.Format);
        Assert.AreEqual(640, info.WidthPx);
        Assert.AreEqual(360, info.HeightPx);
        Assert.AreEqual("image/svg+xml", info.ContentType);
        Assert.AreEqual("svg", info.Extension);
    }

    /// <summary>
    /// 測試僅包含 viewBox 屬性之 SVG（含 UTF-8 BOM 與 XML 宣告），應從 viewBox 推導像素寬高。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithViewBoxOnlyAndBom_When_Inspecting_Then_DerivesDimensionsFromViewBox()
    {
        // Arrange
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] body = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0, 0, 512, 256\"/>");
        byte[] svg = [.. bom, .. body];

        // Act
        SvgImageMetadata meta = SvgMediaHelper.ParseMetadata(svg);

        // Assert
        Assert.IsTrue(meta.HasViewBox);
        Assert.IsFalse(meta.HasExplicitDimensions);
        Assert.AreEqual(512, meta.WidthPx);
        Assert.AreEqual(256, meta.HeightPx);
    }

    /// <summary>
    /// 測試使用英吋 (in) 與點數 (pt) 單位之 SVG 尺寸，應正確換算為 96 DPI CSS 像素。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithPhysicalUnits_When_Inspecting_Then_ConvertsUnitsTo96DpiPixels()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2in\" height=\"72pt\"/>");

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(svg);

        // Assert
        Assert.AreEqual(192, info.WidthPx);
        Assert.AreEqual(96, info.HeightPx);
    }

    /// <summary>
    /// 測試僅指定單軸寬度搭配 viewBox 之 SVG，應依 viewBox 長寬比自動推算高度。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithWidthAndViewBox_When_Inspecting_Then_PreservesAspectRatio()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" viewBox=\"0 0 400 100\"/>");

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(svg);

        // Assert
        Assert.AreEqual(200, info.WidthPx);
        Assert.AreEqual(50, info.HeightPx);
    }

    /// <summary>
    /// 測試包含 DOCTYPE DTD 宣告之惡意 SVG，應基於 XXE 防護機制拒絕解析並回傳 false。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithDtdEntity_When_TryParseMetadata_Then_ReturnsFalseForXxeSafety()
    {
        // Arrange
        byte[] maliciousSvg = Encoding.UTF8.GetBytes(
            "<!DOCTYPE svg [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"/>");

        // Act
        bool parsed = SvgMediaHelper.TryParseMetadata(maliciousSvg, out _);

        // Assert
        Assert.IsFalse(parsed);
    }

    /// <summary>
    /// 測試解析失真壓縮 WebP (VP8) 標頭，應回傳 OoxmlImageFormat.WebP、image/webp 與精確寬高。
    /// </summary>
    [TestMethod]
    public void Given_WebPVp8LossyHeader_When_Inspecting_Then_ReturnsWebPFormatAndDimensions()
    {
        // Arrange
        byte[] webp = CreateDeterministicWebPVp8(320, 240);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(webp);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.WebP, info.Format);
        Assert.AreEqual(320, info.WidthPx);
        Assert.AreEqual(240, info.HeightPx);
        Assert.AreEqual("image/webp", info.ContentType);
        Assert.AreEqual("webp", info.Extension);
    }

    /// <summary>
    /// 測試解析無損壓縮 WebP (VP8L) 標頭，應正確解碼 14-bit 寬高欄位。
    /// </summary>
    [TestMethod]
    public void Given_WebPVp8LLosslessHeader_When_Inspecting_Then_ReturnsWebPFormatAndDimensions()
    {
        // Arrange
        byte[] webp = CreateDeterministicWebPVp8L(800, 450);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(webp);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.WebP, info.Format);
        Assert.AreEqual(800, info.WidthPx);
        Assert.AreEqual(450, info.HeightPx);
    }

    /// <summary>
    /// 測試解析擴充容器 WebP (VP8X) 標頭，應正確解碼 24-bit 畫布寬高。
    /// </summary>
    [TestMethod]
    public void Given_WebPVp8XExtendedHeader_When_Inspecting_Then_ReturnsWebPFormatAndDimensions()
    {
        // Arrange
        byte[] webp = CreateDeterministicWebPVp8X(1920, 1080);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(webp);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.WebP, info.Format);
        Assert.AreEqual(1920, info.WidthPx);
        Assert.AreEqual(1080, info.HeightPx);
    }

    /// <summary>
    /// 測試解析損毀之 WebP 容器標頭，應擲出 InvalidDataException。
    /// </summary>
    [TestMethod]
    public void Given_CorruptedWebPContainer_When_Inspecting_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] corrupt = Encoding.ASCII.GetBytes("RIFF\x10\x00\x00\x00WEBPJUNK\x04\x00\x00\x00\x00\x00\x00\x00");

        // Act
        Action act = () => OoxmlImageHelper.Inspect(corrupt);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 測試解析 GIF87a 與 GIF89a 邏輯畫布標頭，應正確識別格式與寬高。
    /// </summary>
    [TestMethod]
    [DataRow("GIF87a", 120, 90)]
    [DataRow("GIF89a", 480, 270)]
    public void Given_GifHeader_When_Inspecting_Then_ReturnsGifFormatAndLogicalScreenDimensions(string version, int width, int height)
    {
        // Arrange
        byte[] gif = CreateDeterministicGif(version, width, height);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(gif);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Gif, info.Format);
        Assert.AreEqual(width, info.WidthPx);
        Assert.AreEqual(height, info.HeightPx);
        Assert.AreEqual("image/gif", info.ContentType);
        Assert.AreEqual("gif", info.Extension);
    }

    /// <summary>
    /// 測試從內嵌 WebP 與 SVG 媒體之 DOCX 擷取圖片時，OoxmlImageExtractor 應正確識別兩者並保留尺寸與格式。
    /// </summary>
    [TestMethod]
    public void Given_DocxContainingWebPAndSvgMedia_When_ExtractingImages_Then_ExtractsBothWithExactMetadata()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Vector and WebP").ToBytes();
        byte[] webp = CreateDeterministicWebPVp8X(256, 128);
        byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 50\"/>");
        byte[] package = AddExtraZipEntries(baseDocx, new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["word/media/hero.webp"] = webp,
            ["word/media/icon.svg"] = svg
        });

        // Act
        IReadOnlyList<OoxmlExtractedImage> extracted = MorionDocument.ExtractImages(package);

        // Assert
        Assert.AreEqual(2, extracted.Count);
        Assert.AreEqual(OoxmlImageFormat.WebP, extracted[0].Format);
        Assert.AreEqual(256, extracted[0].WidthPx);
        Assert.AreEqual(128, extracted[0].HeightPx);
        Assert.AreEqual(OoxmlImageFormat.Svg, extracted[1].Format);
        Assert.AreEqual(100, extracted[1].WidthPx);
        Assert.AreEqual(50, extracted[1].HeightPx);
    }

    #endregion

    #region Deterministic Test Helpers

    private static byte[] PatchZipXmlPart(byte[] zipBytes, string targetPartPath, Action<XDocument> mutate)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var srcZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry dstEntry = dstZip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using Stream srcStream = entry.Open();
                using Stream dstStream = dstEntry.Open();
                if (entry.FullName.Replace('\\', '/').TrimStart('/').Equals(targetPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument xdoc = OoxmlXmlSecurity.LoadSecureXDocument(srcStream);
                    mutate(xdoc);
                    byte[] replaced = new UTF8Encoding(false).GetBytes(xdoc.ToString(SaveOptions.DisableFormatting));
                    dstStream.Write(replaced, 0, replaced.Length);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }
        }

        return outMs.ToArray();
    }

    private static byte[] AddExtraZipEntries(byte[] zipBytes, Dictionary<string, byte[]> extraEntries)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var srcZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry dstEntry = dstZip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using Stream s = entry.Open();
                using Stream d = dstEntry.Open();
                s.CopyTo(d);
            }

            foreach (KeyValuePair<string, byte[]> kvp in extraEntries)
            {
                ZipArchiveEntry dstEntry = dstZip.CreateEntry(kvp.Key, CompressionLevel.Optimal);
                using Stream d = dstEntry.Open();
                d.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }

        return outMs.ToArray();
    }

    private static byte[] CreateDeterministicWebPVp8(int width, int height)
    {
        byte[] data = new byte[30];
        "RIFF"u8.CopyTo(data.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), 22u);
        "WEBP"u8.CopyTo(data.AsSpan(8, 4));
        "VP8 "u8.CopyTo(data.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16, 4), 10u);
        data[23] = 0x9D; data[24] = 0x01; data[25] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(26, 2), (ushort)(width & 0x3FFF));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(28, 2), (ushort)(height & 0x3FFF));
        return data;
    }

    private static byte[] CreateDeterministicWebPVp8L(int width, int height)
    {
        byte[] data = new byte[26];
        "RIFF"u8.CopyTo(data.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), 18u);
        "WEBP"u8.CopyTo(data.AsSpan(8, 4));
        "VP8L"u8.CopyTo(data.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16, 4), 5u);
        data[20] = 0x2F;
        uint packed = ((uint)(width - 1) & 0x3FFFu) | (((uint)(height - 1) & 0x3FFFu) << 14);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(21, 4), packed);
        return data;
    }

    private static byte[] CreateDeterministicWebPVp8X(int width, int height)
    {
        byte[] data = new byte[30];
        "RIFF"u8.CopyTo(data.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), 22u);
        "WEBP"u8.CopyTo(data.AsSpan(8, 4));
        "VP8X"u8.CopyTo(data.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16, 4), 10u);
        data[20] = 0x10;
        int wm1 = width - 1, hm1 = height - 1;
        data[24] = (byte)(wm1 & 0xFF); data[25] = (byte)((wm1 >> 8) & 0xFF); data[26] = (byte)((wm1 >> 16) & 0xFF);
        data[27] = (byte)(hm1 & 0xFF); data[28] = (byte)((hm1 >> 8) & 0xFF); data[29] = (byte)((hm1 >> 16) & 0xFF);
        return data;
    }

    private static byte[] CreateDeterministicGif(string version, int width, int height)
    {
        byte[] data = new byte[14];
        Encoding.ASCII.GetBytes(version, data.AsSpan(0, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(6, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8, 2), (ushort)height);
        data[13] = 0x3B;
        return data;
    }

    private static byte[] CreateDeterministicBmp24(int width, int height)
    {
        int stride = ((width * 3) + 3) & ~3;
        byte[] bmp = new byte[54 + (stride * height)];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), height);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(28, 2), 24);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int idx = 54 + (y * stride) + (x * 3);
                bmp[idx] = (byte)((x * 13) & 0xFF);
                bmp[idx + 1] = (byte)((y * 19) & 0xFF);
                bmp[idx + 2] = (byte)(((x + y) * 7) & 0xFF);
            }

        return bmp;
    }

    #endregion
}
