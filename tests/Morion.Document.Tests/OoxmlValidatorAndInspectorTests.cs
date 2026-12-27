using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OoxmlValidatorAndInspectorTests
{
    private static readonly string[] AgendaBullets = { "Item Alpha", "Item Beta" };
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentTests_Deterministic");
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

    /// <summary>
    /// 測試對已儲存至磁碟的 Word 檔案執行 Inspect 與 ExtractText，應正確讀回中繼資料與文字內容。
    /// </summary>
    [TestMethod]
    public void Given_SavedDocxFile_When_InspectingAndExtractingText_Then_ReturnsMetadataAndText()
    {
        // Arrange
        string path = Path.Combine(_tempDir, "sample.docx");
        MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Spec Title").Author("Alice").Subject("Testing"))
            .AddTitle("Hello Word")
            .AddParagraph("Body paragraph line.")
            .Save(path);

        // Act
        OoxmlInspectionReport report = MorionDocument.Inspect(path);
        string text = MorionDocument.ExtractText(path);

        // Assert
        Assert.AreEqual(OoxmlDocumentKind.Word, report.Kind);
        Assert.AreEqual("Spec Title", report.Title);
        Assert.AreEqual("Alice", report.Author);
        StringAssert.Contains(text, "Hello Word");
        StringAssert.Contains(text, "Body paragraph line.");
    }

    /// <summary>
    /// 測試對簡報串流執行 Inspect 與 ExtractText，應回傳投影片與備忘稿統計及文字內容。
    /// </summary>
    [TestMethod]
    public void Given_PptxStream_When_Inspecting_Then_ReturnsSlideStatisticsAndText()
    {
        // Arrange
        byte[] bytes = MorionDocument.CreatePresentation()
            .AddTitleSlide(s => s.Title("Deck Cover").WithSpeakerNotes("Opening note"))
            .AddSlide(s => s.Title("Agenda").AddBullets(AgendaBullets))
            .ToBytes();
        using var ms = new MemoryStream(bytes);

        // Act
        OoxmlInspectionReport report = MorionDocument.Inspect(ms);

        // Assert
        Assert.AreEqual(OoxmlDocumentKind.Presentation, report.Kind);
        Assert.AreEqual("2", report.Statistics["Slides"]);
        Assert.AreEqual("1", report.Statistics["NotesSlides"]);
        StringAssert.Contains(report.ExtractedTextPreview, "Deck Cover");
        StringAssert.Contains(report.ExtractedTextPreview, "Item Alpha");
    }

    /// <summary>
    /// 測試對試算表串流執行 ExtractText，應解析共享字串並輸出工作表內容。
    /// </summary>
    [TestMethod]
    public void Given_XlsxStream_When_ExtractingText_Then_ReturnsSheetAndSharedStrings()
    {
        // Arrange
        byte[] bytes = MorionDocument.CreateWorkbook()
            .AddSheet("Budget", ws => ws.AddHeaderRow("Category", "Value").AddRow("Cloud", 500))
            .ToBytes();
        using var ms = new MemoryStream(bytes);

        // Act
        string text = MorionDocument.ExtractText(ms);

        // Assert
        StringAssert.Contains(text, "Budget");
        StringAssert.Contains(text, "Category");
        StringAssert.Contains(text, "Cloud");
        StringAssert.Contains(text, "500");
    }

    /// <summary>
    /// 測試傳入非 ZIP 格式損毀位元組時，MorionDocument.Validate 應回報無效 ZIP 錯誤而非擲出未處理例外。
    /// </summary>
    [TestMethod]
    public void Given_CorruptedNonZipBytes_When_Validating_Then_ReportsInvalidZipError()
    {
        // Arrange
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes("not a zip archive"));

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OPC_INVALID_ZIP"));
    }

    /// <summary>
    /// 測試驗證檔案類型與預期不符時，MorionDocument.Validate 應回報 OPC_KIND_MISMATCH 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_WordPackageValidatedAsSpreadsheet_When_Validating_Then_ReportsKindMismatchError()
    {
        // Arrange
        byte[] bytes = MorionDocument.CreateWord().AddParagraph("Test").ToBytes();
        using var ms = new MemoryStream(bytes);

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OPC_KIND_MISMATCH"));
    }

    /// <summary>
    /// 測試 Excel 工作表含前導等號公式或空 cols 標籤時，MorionDocument.Validate 應精確偵測並回報錯誤。
    /// </summary>
    [TestMethod]
    public void Given_MalformedXlsxWithEmptyColsAndEqualsFormula_When_Validating_Then_ReportsBothErrors()
    {
        // Arrange
        byte[] validBytes = MorionDocument.CreateWorkbook()
            .AddSheet("S1", ws => ws.Cell("A1", c => c.Formula("SUM(1,2)")))
            .ToBytes();

        using var patchedMs = new MemoryStream();
        using (var srcMs = new MemoryStream(validBytes))
        using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(patchedMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry dstEntry = dstZip.CreateEntry(entry.FullName);
                using Stream inStream = entry.Open();
                using Stream outStream = dstEntry.Open();
                if (entry.FullName.Equals("xl/worksheets/sheet1.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument xdoc = OoxmlXmlSecurity.LoadSecureXDocument(inStream);
                    XNamespace s = xdoc.Root!.Name.Namespace;
                    XElement sheetData = xdoc.Root.Element(s + "sheetData")!;
                    sheetData.AddBeforeSelf(new XElement(s + "cols"));
                    xdoc.Descendants(s + "f").First().Value = "=SUM(1,2)";
                    byte[] replaced = new UTF8Encoding(false).GetBytes(xdoc.ToString(SaveOptions.DisableFormatting));
                    outStream.Write(replaced, 0, replaced.Length);
                }
                else
                {
                    inStream.CopyTo(outStream);
                }
            }
        }

        patchedMs.Position = 0;

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(patchedMs, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_EMPTY_COLS"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_FORMULA_LEADING_EQUALS"));
    }

    /// <summary>
    /// 測試套件缺少 [Content_Types].xml 與 _rels/.rels 時，MorionDocument.Validate 應回報對應 OPC 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_EmptyZipArchive_When_Validating_Then_ReportsMissingOpcParts()
    {
        // Arrange
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry e = zip.CreateEntry("dummy.txt");
            using Stream s = e.Open();
            s.WriteByte(65);
        }
        ms.Position = 0;

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(ms);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OPC_MISSING_CONTENT_TYPES"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == "OPC_MISSING_ROOT_RELS"));
    }

    /// <summary>
    /// 測試 PPTX 投影片 ID 小於 256 時，MorionDocument.Validate 應回報 PPTX_INVALID_SLIDE_ID 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithSlideIdBelow256_When_Validating_Then_ReportsInvalidSlideId()
    {
        // Arrange
        byte[] validBytes = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Slide 1"))
            .ToBytes();

        using var patchedMs = new MemoryStream();
        using (var srcMs = new MemoryStream(validBytes))
        using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(patchedMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                ZipArchiveEntry dstEntry = dstZip.CreateEntry(entry.FullName);
                using Stream inStream = entry.Open();
                using Stream outStream = dstEntry.Open();
                if (entry.FullName.Equals("ppt/presentation.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument xdoc = OoxmlXmlSecurity.LoadSecureXDocument(inStream);
                    XElement sldId = xdoc.Descendants().First(e => e.Name.LocalName == "sldId");
                    sldId.SetAttributeValue("id", "100");
                    byte[] replaced = new UTF8Encoding(false).GetBytes(xdoc.ToString(SaveOptions.DisableFormatting));
                    outStream.Write(replaced, 0, replaced.Length);
                }
                else
                {
                    inStream.CopyTo(outStream);
                }
            }
        }
        patchedMs.Position = 0;

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(patchedMs, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "PPTX_INVALID_SLIDE_ID"));
    }
}
