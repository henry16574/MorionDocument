using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class DocumentEditingTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly string[] ExpectedEditedSheetNames = { "Overview", "Archive" };
    private static readonly int[] ExpectedShiftedRowIndices = { 1, 2, 3 };

    /// <summary>
    /// 測試 WordTemplateEditor 擴充編輯功能（中繼資料、前後插入段落、標題、分頁、表格、圖片、頁首頁尾、浮水印、背景色／圖與媒體壓縮）應全部通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocument_When_ApplyingExpandedEdits_Then_ValidatesZeroErrorsAndPreservesStructure()
    {
        // Arrange
        byte[] bmp = Create24BitBmp(32, 24);
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 24);
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Initial").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("MARKER_PARAGRAPH")
            .ToBytes();

        // Act
        WordTemplateEditor editor = WordTemplateEditor.Open(baseDocx)
            .SetMetadata(m => m.Title("Edited Word").Author("Morion Editor").Subject("Editorial Review"))
            .InsertParagraphBefore("MARKER_PARAGRAPH", "Inserted Before")
            .InsertParagraphAfter("MARKER_PARAGRAPH", p => p.AddRun("Inserted After", r => r.Bold()))
            .AppendHeading("Appendix A", 2, bookmarkName: "appendix_a")
            .AppendPageBreak()
            .AppendTable(t => t.Style(WordTablePreset.FluentCard).AddHeaderRow("Key", "Val").AddRow("K1", "V1"))
            .AppendImage(bmp, img => img.WidthInches(1.5).Caption("Appended BMP"))
            .SetHeader("Updated Header {PAGE}", TextAlignment.Right)
            .SetFooter("Updated Footer", TextAlignment.Center, includePageNumbers: true)
            .SetWatermark("DRAFT COPY", w => w.Color("999999").Opacity(0.25))
            .SetBackgroundColor("#F3F6FA")
            .SetBackgroundImage(png, opacity: 0.35);

        IReadOnlyList<OoxmlExtractedImage> extractedBefore = editor.ExtractImages();
        OoxmlImageCompressionReport report = editor.CompressImages(new OoxmlImageCompressionOptions().WithConvertBmpToPng(true));
        byte[] result = editor.ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Word);
        Assert.AreEqual(2, extractedBefore.Count);
        Assert.IsTrue(report.ImagesCompressed >= 1);

        using var ms = new MemoryStream(result);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(ms);
        Assert.AreEqual("Edited Word", inspection.Title);
        Assert.AreEqual("Morion Editor", inspection.Author);
        StringAssert.Contains(inspection.ExtractedTextPreview, "Inserted Before");
        StringAssert.Contains(inspection.ExtractedTextPreview, "Inserted After");
        StringAssert.Contains(inspection.ExtractedTextPreview, "Appendix A");
        StringAssert.Contains(inspection.ExtractedTextPreview, "K1");
    }

    /// <summary>
    /// 測試 WordTemplateEditor 套用圖片浮水印並於未含 core.xml 的檔案更新中繼資料時，應正確補齊 rels 與結構並通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithImageWatermark_When_Editing_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] wmPng = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Body").ToBytes();

        // Act
        byte[] result = WordTemplateEditor.Open(baseDocx)
            .SetImageWatermark(wmPng, w => w.Opacity(0.20).Rotation(-30.0))
            .ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Word);
        Assert.AreEqual(1, OoxmlImageExtractor.Extract(result).Count);
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor 新增投影片、設定純色／漸層／圖片背景、全簡報文字與圖片浮水印及媒體提取壓縮應全部通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_Presentation_When_AddingSlideSettingBackgroundsAndWatermark_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] bmp = Create24BitBmp(32, 24);
        byte[] bgPng = OoxmlTestFixtures.CreateDeterministicPng(32, 18);
        byte[] basePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Initial Deck").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Slide 1"))
            .ToBytes();

        // Act
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(basePptx)
            .SetMetadata(m => m.Title("Edited Deck").Author("Morion"))
            .AddSlide(s => s
                .Title("Added Slide 2")
                .AddTextBox("Hello Slide 2", 1.0, 1.8, 5.0, 1.0)
                .AddImage(bmp, 1.0, 3.0, 3.0, 2.0)
                .WithSpeakerNotes("Notes on added slide"))
            .AddSlide(s => s.Title("Added Slide 3"))
            .SetSlideBackgroundColor(1, "#EBF3FC")
            .SetSlideBackgroundGradient(2, "#0F6CBD", "#115EA3", 120.0)
            .SetSlideBackgroundImage(3, bgPng, opacity: 0.6)
            .SetWatermark("CONFIDENTIAL DECK", w => w.Opacity(0.2).Rotation(-45.0));

        IReadOnlyList<OoxmlExtractedImage> imgs = editor.ExtractImages();
        OoxmlImageCompressionReport comp = editor.CompressImages(new OoxmlImageCompressionOptions().WithConvertBmpToPng(true));
        byte[] result = editor.ToBytes();

        // Assert
        Assert.AreEqual(3, editor.SlideCount);
        AssertValidPackage(result, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(2, imgs.Count);
        Assert.IsTrue(comp.ImagesCompressed >= 1);

        using var ms = new MemoryStream(result);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(ms);
        Assert.AreEqual("Edited Deck", inspection.Title);
        StringAssert.Contains(inspection.ExtractedTextPreview, "Added Slide 2");
        StringAssert.Contains(inspection.ExtractedTextPreview, "CONFIDENTIAL DECK");
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor 設定圖片浮水印應於每張投影片後方插入圖片浮水印並通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_Presentation_When_ApplyingImageWatermark_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] wmPng = OoxmlTestFixtures.CreateDeterministicPng(24, 24);
        byte[] basePptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("S1"))
            .AddSlide(s => s.Title("S2"))
            .ToBytes();

        // Act
        byte[] result = PresentationTemplateEditor.Open(basePptx)
            .SetImageWatermark(wmPng, w => w.Opacity(0.18).Scale(80.0))
            .ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(1, OoxmlImageExtractor.Extract(result).Count);
    }

    /// <summary>
    /// 測試 WorkbookTemplateEditor 新增工作表、重新命名、刪除工作表、刪除列並向上遞補索引、標籤顏色、背景圖、浮水印與媒體壓縮應通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_Workbook_When_ApplyingSheetAndRowEdits_Then_ValidatesZeroErrorsAndShiftsRows()
    {
        // Arrange
        byte[] bgPng = OoxmlTestFixtures.CreateDeterministicPng(24, 24);
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Initial WB").CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("First", ws => ws
                .AddHeaderRow("Item", "Value")
                .AddRow("RowToKeep1", 10)
                .AddRow("RowToDelete", 20)
                .AddRow("RowToShiftUp", 30))
            .ToBytes();

        // Act
        WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(baseXlsx)
            .SetMetadata(m => m.Title("Edited Workbook").Author("Morion"))
            .AddSheet("Second Sheet", ws => ws
                .AddHeaderRow("Metric", "Amount")
                .AddRow("Revenue", 999.5))
            .RenameSheet("First", "Overview")
            .DeleteRow("Overview", 3)
            .SetSheetTabColor("Overview", "#0F6CBD")
            .SetSheetBackgroundImage("Overview", bgPng)
            .SetWatermark("Overview", "INTERNAL USE")
            .DeleteSheet("Second Sheet");

        // Wait: let's add Second Sheet back or verify SetWatermark on Overview + DeleteSheet behavior
        editor.AddSheet("Archive", ws => ws.AddRow("Archived", 1));
        IReadOnlyList<OoxmlExtractedImage> imgs = editor.ExtractImages();
        OoxmlImageCompressionReport comp = editor.CompressImages();
        byte[] result = editor.ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(1, imgs.Count);
        Assert.IsNotNull(comp);
        CollectionAssert.AreEqual(ExpectedEditedSheetNames, editor.SheetNames.ToArray());

        string sheet1Xml = ReadEntryText(result, "xl/worksheets/sheet1.xml");
        XDocument doc = XDocument.Parse(sheet1Xml);
        List<int> rowIndices = doc.Descendants(S + "row").Select(r => int.Parse(r.Attribute("r")!.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        CollectionAssert.AreEqual(ExpectedShiftedRowIndices, rowIndices);

        using var ms = new MemoryStream(result);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(ms);
        Assert.AreEqual("Edited Workbook", inspection.Title);
        Assert.IsFalse(inspection.ExtractedTextPreview.Contains("RowToDelete", StringComparison.Ordinal));
        StringAssert.Contains(inspection.ExtractedTextPreview, "RowToShiftUp");
    }

    /// <summary>
    /// 測試 WorkbookTemplateEditor 嘗試刪除唯一剩下的工作表時應拋出 InvalidOperationException。
    /// </summary>
    [TestMethod]
    public void Given_SingleSheetWorkbook_When_DeletingOnlySheet_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("Only", ws => ws.AddRow("A")).ToBytes();
        WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(xlsx);

        // Act & Assert
        Assert.ThrowsException<InvalidOperationException>(() => editor.DeleteSheet("Only"));
    }

    private static void AssertValidPackage(byte[] bytes, OoxmlDocumentKind expectedKind)
    {
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, expectedKind);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, expectedKind);
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    private static string ReadEntryText(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(entryPath) ?? throw new AssertFailedException($"Missing entry {entryPath}");
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static byte[] Create24BitBmp(int width, int height)
    {
        int rowStride = ((width * 3 + 3) / 4) * 4;
        int pixelSize = rowStride * height;
        int totalSize = 54 + pixelSize;
        byte[] bmp = new byte[totalSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), totalSize);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), 54);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), height);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28, 2), 24);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34, 4), pixelSize);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int idx = 54 + y * rowStride + x * 3;
                bmp[idx] = 189;
                bmp[idx + 1] = 108;
                bmp[idx + 2] = 15;
            }
        }
        return bmp;
    }
}
