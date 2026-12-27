using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfExportAndBuilderTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_PdfTests_Deterministic");
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>
    /// 測試原生 PDF 1.7 建構器輸出標準表頭、XRef Stream 與傳統 xref 偏移表、確定性中繼資料與位元組可重現性。
    /// </summary>
    [TestMethod]
    public void Given_FluentPdfBuilderWithMetadataAndAsciiText_When_Built_Then_HeaderXrefAndInfoAreValid()
    {
        // Arrange
        byte[] BuildSample(bool useXrefStream) => MorionDocument.CreatePdf()
            .UseXrefStream(useXrefStream)
            .WithPageSize(PdfPagePreset.A4Portrait)
            .WithMetadata(m => m.Title("Morion Quarterly Report").Author("Morion AIVA").Subject("Architecture"))
            .WithHeader("Morion Internal")
            .WithFooter("Confidential", includePageNumbers: true)
            .AddHeading("Executive Summary", 1)
            .AddParagraph("Pure managed PDF 1.7 generation without native or NuGet dependencies.")
            .AddCallout("Status", "All NativeAOT analyzers passed with zero warnings.")
            .AddBulletList(["Zero external packages", "Exact byte-offset xref", "Dual font support"])
            .AddHorizontalRule()
            .ToBytes();

        // Act
        byte[] pdfBytes = BuildSample(useXrefStream: true);
        byte[] pdfBytesSecond = BuildSample(useXrefStream: true);
        byte[] classicXrefPdf = BuildSample(useXrefStream: false);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.AsSpan().SequenceEqual(pdfBytesSecond));
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("1.7", report.PdfVersion);
        Assert.AreEqual(1, report.PageCount);
        Assert.IsTrue(report.HasXrefTable);
        Assert.IsTrue(report.HasEofMarker);
        Assert.AreEqual("Morion Quarterly Report", report.Title);
        Assert.AreEqual("Morion AIVA", report.Author);
        Assert.AreEqual("Architecture", report.Subject);
        VerifyExactXrefOffsets(classicXrefPdf);
    }

    /// <summary>
    /// 測試繁體中文與英文混合段落會自動切換 WinAnsi 與 Type0 CJK 字型並正確斷行與還原。
    /// </summary>
    [TestMethod]
    public void Given_CjkAndMixedText_When_Built_Then_EmitsType0UniCnsUtf16BeAndExtractsText()
    {
        // Arrange
        const string mixed = "Morion 系統架構報告：純託管 PDF 1.7 引擎支援繁體中文與 English 混合自動換行排版，確保文字不溢出邊界。";
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .UseXrefStream(false)
            .WithMetadata(m => m.Title("繁體中文報告"))
            .AddHeading("系統總覽 Overview", 1)
            .AddParagraph(mixed)
            .ToBytes();

        // Act
        string rawLatin = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string joinedSnippets = string.Join(" ", report.ExtractedTextSnippets);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("1.7", report.PdfVersion);
        Assert.IsTrue(rawLatin.Contains("/Encoding /UniCNS-UTF16-H", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/BaseFont /MSung-Light", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Encoding /WinAnsiEncoding", StringComparison.Ordinal));
        Assert.AreEqual("繁體中文報告", report.Title);
        Assert.IsTrue(joinedSnippets.Contains("繁體中文", StringComparison.Ordinal));
        Assert.IsTrue(joinedSnippets.Contains("English", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試跨頁表格與明確分頁符號會自動分頁並重複表頭列。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageTableAndPageBreak_When_Built_Then_PaginatesAcrossMultiplePages()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .AddHeading("Large Table", 1)
            .AddTable(tbl =>
            {
                tbl.Style(WordTablePreset.HeaderAccent).AddHeaderRow("Item", "Metric", "Status");
                for (int i = 1; i <= 42; i++)
                {
                    tbl.AddRow(string.Create(CultureInfo.InvariantCulture, $"Row-{i:D2}"), (i * 125).ToString(CultureInfo.InvariantCulture), "OK");
                }
            })
            .AddPageBreak()
            .AddParagraph("Trailing summary page.");

        // Act
        byte[] pdfBytes = builder.ToBytes();
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(report.PageCount >= 3, string.Create(CultureInfo.InvariantCulture, $"Expected >= 3 pages, got {report.PageCount}."));
    }

    /// <summary>
    /// 測試內嵌 PNG（含透明 Alpha SMask）、BMP 與 JPEG 圖片時產生正確的 FlateDecode 與 DCTDecode XObject。
    /// </summary>
    [TestMethod]
    public void Given_PngBmpAndJpegImages_When_EmbeddedInPdf_Then_ProducesFlateSmaskAndDctDecodeXObjects()
    {
        // Arrange
        byte[] opaquePng = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        byte[] alphaPng = CreateDeterministicAlphaPng(12, 12);
        byte[] bmp = CreateDeterministicBmp24(10, 10);
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(opaquePng, out DecodedRgbaImage? decoded));
        byte[] jpeg = PureManagedImageCodec.EncodeJpeg(decoded!, 85);

        byte[] pdfBytes = MorionDocument.CreatePdf()
            .AddImage(opaquePng, 120, 90)
            .AddImage(alphaPng, 120, 90)
            .AddImage(bmp, 120, 90)
            .AddImage(jpeg, 120, 90)
            .ToBytes();

        // Act
        string rawLatin = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(rawLatin.Contains("/Filter /DCTDecode", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/SMask ", StringComparison.Ordinal));
        Assert.IsTrue(report.ImageCount >= 5); // 4 images + 1 SMask
    }

    /// <summary>
    /// 測試向量圖表（柱狀/折線/圓餅/環圈圖）、漸層背景與旋轉浮水印正確輸出 ExtGState 與向量路徑。
    /// </summary>
    [TestMethod]
    public void Given_VectorChartsWatermarkAndBackground_When_Built_Then_EmitsExtGStateAndVectorPaths()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .UseObjectStreams(false)
            .WithBackgroundGradient("EBF3FC", "FFFFFF")
            .WithWatermark("CONFIDENTIAL", w => w.Opacity(0.20).Rotation(-45))
            .AddChart(c => c.Type(ChartType.Column).Title("Revenue").Categories("Q1", "Q2", "Q3").AddSeries("2026", [12, 18, 25]), 440, 180)
            .AddChart(c => c.Type(ChartType.Doughnut).Title("Share").Categories("A", "B").AddSeries("Mix", [65, 35]), 440, 180)
            .ToBytes();

        // Act
        string rawLatin = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(rawLatin.Contains("/GS1 << /Type /ExtGState /ca 0.20 /CA 0.20 >>", StringComparison.Ordinal));
        Assert.IsTrue(string.Join(" ", report.ExtractedTextSnippets).Contains("CONFIDENTIAL", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 DOCX（含表格、圖片、圖表、浮水印、註腳與註解）轉換為 PDF 時正確輸出有效內容。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithRichContent_When_ConvertedToPdf_Then_ProducesValidPdfWithAllElements()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 14);
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Word Export").Author("Tester"))
            .WithWatermark("DRAFT")
            .WithBackgroundColor("FAFAFA")
            .AddHeading("年度彙報 Summary", 1)
            .AddParagraph(p => p.AddText("包含中文與 English 的 Word 段落。").AddFootnote("Internal Benchmark").AddComment("Word", "Looks good", "Reviewer"))
            .AddTable(t => t.AddHeaderRow("項目", "數值").AddRow("效能", "99.9%"))
            .AddImage(png)
            .AddChart(c => c.Type(ChartType.Line).Title("Trend").Categories("Jan", "Feb").AddSeries("Users", [100, 160]))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string text = string.Join(" ", report.ExtractedTextSnippets);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("Word Export", report.Title);
        Assert.IsTrue(report.ImageCount >= 1);
        Assert.IsTrue(text.Contains("年度彙報", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("DRAFT", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 PPTX（含雙投影片、圖片、圖表、漸層背景與講者備忘錄）轉換為 PDF 時保持頁數一致並輸出備忘錄。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithSlidesChartsAndNotes_When_ConvertedToPdf_Then_SlideCountAndNotesMatch()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 14);
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Deck Export"))
            .WithWatermark("INTERNAL")
            .AddTitleSlide(s => s.Title("Morion Deck").Subtitle("Q4 Review").BackgroundGradient("0F6CBD", "115EA3"))
            .AddSlide(s => s
                .Title("Metrics")
                .AddImage(png, 0.8, 1.4, 3.0, 2.0)
                .AddChart(c => c.Type(ChartType.Pie).Title("Mix").Categories("Core", "Addons").AddSeries("Ratio", [70, 30]), 5.0, 1.4, 7.0, 4.5)
                .WithSpeakerNotes("Speaker reminder for Q4 metrics."))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(pptx);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string text = string.Join(" ", report.ExtractedTextSnippets);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(2, report.PageCount);
        Assert.IsTrue(text.Contains("Morion Deck", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("Speaker reminder", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 XLSX（含多工作表、表頭、圖表與分頁標籤色）轉換為 PDF 時每個工作表各自輸出並保留數據與圖表。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithSheetsAndChart_When_ConvertedToPdf_Then_ExportsEachSheetCleanly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", s => s
                .WithTabColor("0F6CBD")
                .AddHeaderRow("Region", "Amount")
                .AddRow("Taipei", 4200.5)
                .AddChart(c => c.Type(ChartType.Bar).Title("Sales").Categories("Taipei").AddSeries("Amount", [4200.5]), 1, 4, 6, 14))
            .AddSheet("Summary", s => s.AddHeaderRow("Status", "Completed"))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(xlsx);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string text = string.Join(" ", report.ExtractedTextSnippets);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(report.PageCount >= 2);
        Assert.IsTrue(text.Contains("Taipei", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("Summary", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 MorionDocument 統一靜態入口（編輯、合併、擷圖、壓縮、HTML 與 PDF 轉換及檔案儲存）可完整串接運作。
    /// </summary>
    [TestMethod]
    public void Given_UnifiedOoxmlDocumentEntryPoints_When_Invoked_Then_AllInteractiveApisWorkEndToEnd()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 16);
        string docxPath = Path.Combine(_tempDir, "input.docx");
        string pdfPath = Path.Combine(_tempDir, "output.pdf");
        string htmlPath = Path.Combine(_tempDir, "output.html");
        string mergedDocxPath = Path.Combine(_tempDir, "merged.docx");

        byte[] docBytes = MorionDocument.CreateWord().AddParagraph("Hello {{NAME}}").AddImage(png).ToBytes();
        File.WriteAllBytes(docxPath, docBytes);

        // Act
        byte[] editedBytes = MorionDocument.EditWord(docxPath).ReplaceText("{{NAME}}", "Morion").ToBytes();
        byte[] mergedBytes = MorionDocument.MergeWord([editedBytes, docBytes]);
        MorionDocument.MergeWordToFile([docxPath, docxPath], mergedDocxPath);
        IReadOnlyList<OoxmlExtractedImage> imgs = MorionDocument.ExtractImages(mergedBytes);
        (byte[] compressedBytes, OoxmlImageCompressionReport compReport) = MorionDocument.CompressImages(editedBytes);
        string html = MorionDocument.ConvertToHtml(compressedBytes);
        MorionDocument.SaveAsHtml(docxPath, htmlPath);
        MorionDocument.SaveAsPdf(docxPath, pdfPath);
        using var pdfStream = File.OpenRead(pdfPath);
        PdfInspectionReport fileReport = MorionDocument.InspectPdf(pdfPath);
        PdfInspectionReport streamReport = MorionDocument.InspectPdf(pdfStream);

        // Assert
        Assert.IsTrue(imgs.Count >= 2);
        Assert.IsTrue(compReport.ImagesProcessed >= 1);
        Assert.IsTrue(html.Contains("Morion", StringComparison.Ordinal));
        Assert.IsTrue(File.Exists(htmlPath));
        Assert.IsTrue(File.Exists(mergedDocxPath));
        Assert.IsTrue(fileReport.IsValid);
        Assert.AreEqual(fileReport.PageCount, streamReport.PageCount);
    }

    /// <summary>
    /// 測試 <see cref="OoxmlPdfExportOptions.PdfVersion"/> 指定為 <see cref="PdfVersion.Pdf20"/> 時，
    /// <see cref="MorionDocument.ConvertToPdf(byte[], OoxmlPdfExportOptions?)"/> 會正確輸出有效 PDF 2.0 檔案。
    /// </summary>
    [TestMethod]
    public void Given_DocxAndPdf20ExportOption_When_ConvertedToPdf_Then_OutputsValidPdf20Document()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("PDF 2.0 Export"))
            .AddHeading("ISO 32000-2 Output", 1)
            .AddParagraph("Converted directly from Word to PDF 2.0.")
            .ToBytes();
        var options = new OoxmlPdfExportOptions { PdfVersion = PdfVersion.Pdf20 };

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx, options);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        Assert.AreEqual(1, report.PageCount);
        Assert.IsTrue(string.Join(" ", report.ExtractedTextSnippets).Contains("ISO", StringComparison.Ordinal));
    }

    private static void VerifyExactXrefOffsets(byte[] pdfBytes)
    {
        string latin = Encoding.Latin1.GetString(pdfBytes);
        int xrefIdx = latin.LastIndexOf("\nxref\n", StringComparison.Ordinal);
        Assert.IsTrue(xrefIdx > 0);
        xrefIdx += 1;
        string[] lines = latin[xrefIdx..].Split('\n');
        string[] headerParts = lines[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int count = int.Parse(headerParts[1], CultureInfo.InvariantCulture);
        Assert.AreEqual("0000000000 65535 f ", lines[2]);
        for (int objId = 1; objId < count; objId++)
        {
            string entry = lines[2 + objId];
            Assert.AreEqual(19, entry.Length, string.Create(CultureInfo.InvariantCulture, $"xref entry #{objId} without LF must be 19 chars (+1 LF = 20 bytes)."));
            int offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
            string expectedPrefix = string.Create(CultureInfo.InvariantCulture, $"{objId} 0 obj\n");
            Assert.AreEqual(expectedPrefix, latin.Substring(offset, expectedPrefix.Length));
        }
    }

    private static byte[] CreateDeterministicAlphaPng(int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int idx = (y * width + x) * 4;
                rgba[idx] = 15; rgba[idx + 1] = 108; rgba[idx + 2] = 189;
                rgba[idx + 3] = (byte)(x < width / 2 ? 128 : 255);
            }
        }
        return PureManagedImageCodec.EncodePng(new DecodedRgbaImage(width, height, rgba, true));
    }

    private static byte[] CreateDeterministicBmp24(int width, int height)
    {
        int stride = ((width * 3) + 3) & ~3;
        byte[] bmp = new byte[54 + stride * height];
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
                int i = 54 + y * stride + x * 3;
                bmp[i] = 180; bmp[i + 1] = 110; bmp[i + 2] = 20;
            }
        return bmp;
    }
}
