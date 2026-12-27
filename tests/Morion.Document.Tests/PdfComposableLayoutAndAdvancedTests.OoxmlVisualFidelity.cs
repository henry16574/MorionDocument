using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

public sealed partial class PdfComposableLayoutAndAdvancedTests
{
    /// <summary>
    /// 測試 Word 頁尾含 PAGE 與 NUMPAGES 功能變數（附快取顯示值 1）轉 PDF 時僅輸出動態頁碼而不重複附加快取數字。
    /// </summary>
    [TestMethod]
    public void Given_WordFooterWithPageAndNumPagesFields_When_ConvertedToPdf_Then_DoesNotDuplicateCachedFieldDigits()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithFooter("ReportFooter", TextAlignment.Center, includePageNumbers: true)
            .AddParagraph("FirstPageBody")
            .AddPageBreak()
            .AddParagraph("SecondPageBody")
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(p1, "1 / 2", StringComparison.Ordinal);
        StringAssert.Contains(p2, "2 / 2", StringComparison.Ordinal);
        Assert.IsFalse(p1.Contains("11", StringComparison.Ordinal), $"Footer page 1 duplicated cached digit: {p1}");
        Assert.IsFalse(p1.Contains("21", StringComparison.Ordinal), $"Footer page 1 duplicated total pages cached digit: {p1}");
        Assert.IsFalse(p2.Contains("21", StringComparison.Ordinal), $"Footer page 2 duplicated cached digit: {p2}");
    }

    /// <summary>
    /// 測試 Excel 日期、幣別千分位與百分比數值格式於轉 PDF 時精準格式化顯示，且不影響條件格式 DataBar 之原始數值計算。
    /// </summary>
    [TestMethod]
    public void Given_ExcelCellsWithDateCurrencyAndPercentageNumFmts_When_ConvertedToPdf_Then_FormatsDisplayValuesAndPreservesDataBar()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("SalesFmt", s => s
                .AddHeaderRow("Date", "Revenue", "Achievement")
                .Cell(2, 1, c => c.Number(46310).NumberFormat("yyyy-mm-dd"))
                .Cell(2, 2, c => c.Number(1450000).NumberFormat("NT$#,##0"))
                .Cell(2, 3, c => c.Number(1.208333333333333).NumberFormat("0.0%"))
                .Cell(3, 1, c => c.Number(46311).NumberFormat("yyyy-mm-dd"))
                .Cell(3, 2, c => c.Number(980000).NumberFormat("NT$#,##0"))
                .Cell(3, 3, c => c.Number(0.85).NumberFormat("0.0%"))
                .AddConditionalFormatting("B2:B3", cf => cf.DataBar("0F6CBD")))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(xlsx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        PdfReaderPage page1 = doc.GetPage(1);
        string text = page1.ExtractText();
        PdfStream contentStm = (PdfStream)doc.Resolve(page1.PageDict.GetRef("Contents"))!;
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(contentStm));

        // Assert
        StringAssert.Contains(text, "2026-10-15", StringComparison.Ordinal);
        StringAssert.Contains(text, "NT$1,450,000", StringComparison.Ordinal);
        StringAssert.Contains(text, "120.8%", StringComparison.Ordinal);
        Assert.IsFalse(text.Contains("46310", StringComparison.Ordinal), "Raw Excel date serial should be formatted.");
        Assert.IsFalse(text.Contains("1.208333333", StringComparison.Ordinal), "Raw percentage float should be formatted.");
        StringAssert.Contains(ops, "/GS2 gs", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 Word 置中圖片、Subtitle 副標題樣式與含粗體標題之 Callout 轉 PDF 時正確置中圖片並保留副標題與醒目標題。
    /// </summary>
    [TestMethod]
    public void Given_WordCenteredImageSubtitleAndCallout_When_ConvertedToPdf_Then_CentersImageAndPreservesSubtitleAndCalloutTitle()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 14);
        byte[] docx = MorionDocument.CreateWord()
            .AddHeading("MainReportTitle", 1)
            .AddSubtitle("MutedSubtitleText")
            .AddCallout("ImportantNotice", "CalloutBodyDetail")
            .AddImage(png, img => img.WidthInches(2.0).HeightInches(1.4).Align(TextAlignment.Center))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        PdfReaderPage p1 = doc.GetPage(1);
        IReadOnlyList<PdfExtractedWord> words = p1.GetWords();
        IReadOnlyList<PdfExtractedImage> images = p1.GetImages();
        PdfExtractedWord? subWord = words.FirstOrDefault(w => w.Text.Contains("MutedSubtitleText", StringComparison.Ordinal));
        PdfExtractedWord? titleWord = words.FirstOrDefault(w => w.Text.Contains("ImportantNotice", StringComparison.Ordinal));

        // Assert
        Assert.IsNotNull(subWord);
        Assert.IsTrue(subWord.FontSizePt <= 13.0, string.Create(CultureInfo.InvariantCulture, $"Subtitle should not be 15pt H2, got {subWord.FontSizePt}pt."));
        Assert.IsNotNull(titleWord);
        Assert.AreEqual(1, images.Count);
        double imgCenterX = (images[0].BoundingBox.Left + images[0].BoundingBox.Right) * 0.5;
        double pageCenterX = p1.WidthPt * 0.5;
        Assert.IsTrue(Math.Abs(imgCenterX - pageCenterX) <= 12.0,
            string.Create(CultureInfo.InvariantCulture, $"Centered image should align near page center {pageCenterX:0.#}pt, got {imgCenterX:0.#}pt."));
    }

    /// <summary>
    /// 測試 PowerPoint 定位表格轉 PDF 時會遵循 a:tr 高度與 graphicFrame 外框總高度伸展列高而非壓縮成預設單行高度。
    /// </summary>
    [TestMethod]
    public void Given_PptxTableWithTallFrameHeight_When_ConvertedToPdf_Then_ExpandsRowsToMatchFrameHeight()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Comparison")
                .AddTable(
                    t => t
                        .AddHeaderRow("Item", "Score")
                        .AddRow("RowAlpha", "98")
                        .AddRow("RowBeta", "92")
                        .AddRow("RowGamma", "88"),
                    xInches: 0.8, yInches: 1.2, wInches: 10.0, hInches: 4.0))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(pptx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        IReadOnlyList<PdfExtractedWord> words = doc.GetPage(1).GetWords();
        PdfExtractedWord? headerWord = words.FirstOrDefault(w => w.Text.Contains("Item", StringComparison.Ordinal));
        PdfExtractedWord? lastRowWord = words.FirstOrDefault(w => w.Text.Contains("RowGamma", StringComparison.Ordinal));

        // Assert
        Assert.IsNotNull(headerWord);
        Assert.IsNotNull(lastRowWord);
        double verticalSpanPt = headerWord.BoundingBox.Bottom - lastRowWord.BoundingBox.Bottom;
        Assert.IsTrue(verticalSpanPt >= 160.0,
            string.Create(CultureInfo.InvariantCulture, $"Expected tall PPT table rows to span >= 160pt vertically, got {verticalSpanPt:0.#}pt."));
    }
}
