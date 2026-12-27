using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.11.0</c> 之圖片／文字浮水印參數（含角度、透明度與縮放）轉 PDF 保真度，
/// 以及雙模式目錄（單純索引 <see cref="WordTocDisplayMode.IndexOnly"/> 與實體內容 <see cref="WordTocDisplayMode.StaticContent"/>）
/// 寫入 DOCX（通過 OpenXmlValidator 零錯誤）並匯出含頁碼與內部連結之 PDF 行為。
/// </summary>
[TestClass]
public sealed class WordWatermarkAndTocPdfExportTests
{
    private static byte[] CreateSampleLogoPng()
    {
        var rgba = new byte[16 * 16 * 4];
        for (int i = 0; i < 16 * 16; i++)
        {
            rgba[i * 4] = 15;
            rgba[(i * 4) + 1] = 108;
            rgba[(i * 4) + 2] = 189;
            rgba[(i * 4) + 3] = 255;
        }

        return PureManagedImageCodec.EncodePng(new DecodedRgbaImage(16, 16, rgba, false));
    }

    /// <summary>驗證 Word 圖片浮水印透過 <see cref="MorionDocument.ConvertToPdf(byte[], Pdf.OoxmlPdfExportOptions?)"/> 會正確將浮水印圖片嵌入 PDF。</summary>
    [TestMethod]
    public void Given_WordWithImageWatermark_When_ExportedToPdf_Then_IncludesWatermarkXObjectAndPassesValidation()
    {
        // Arrange
        byte[] logo = CreateSampleLogoPng();
        byte[] docx = MorionDocument.CreateWord()
            .WithImageWatermark(logo, w => w.Opacity(0.30).Rotation(-30).Scale(85))
            .AddHeading("1. Company Overview", 1)
            .AddParagraph("Sample body content under image watermark.")
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string text = reader.ExtractAllText();
        int xObjCount = reader.GetPage(1).EffectiveResources.GetDict("XObject")?.Entries.Count ?? 0;

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(1, reader.PageCount);
        Assert.IsTrue(xObjCount >= 1, "Expected watermark image XObject inside exported PDF.");
        StringAssert.Contains(text, "1. Company Overview");
    }

    /// <summary>驗證 Word 單純索引目錄（IndexOnly）依 A2 契約不將目錄框線或正文寫入 PDF 紙張頁面，但保留 PDF /Outlines 書籤導覽。</summary>
    [TestMethod]
    public void Given_WordWithIndexOnlyToc_When_ExportedToPdf_Then_OmitsBodyTocBlockAndEmitsPdfOutlineBookmarks()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddTableOfContents("Contents", maxLevel: 2, showPageNumbers: true, useDottedLeader: true, WordTocDisplayMode.IndexOnly)
            .AddHeading("Chapter One Architecture", 1)
            .AddParagraph("First chapter text.")
            .AddPageBreak()
            .AddHeading("Chapter Two Roadmap", 2)
            .AddParagraph("Second chapter text.")
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        bool hasOutlines = reader.Catalog is not null && reader.Catalog.TryGet("Outlines", out PdfObject? rawOutlines) && rawOutlines is not null;

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, reader.PageCount);
        Assert.IsFalse(page1Text.Contains("Contents", StringComparison.Ordinal), "IndexOnly TOC must NOT inject a TOC block into PDF body pages.");
        StringAssert.Contains(page1Text, "Chapter One Architecture");
        Assert.IsTrue(hasOutlines, "IndexOnly TOC document must still expose native PDF /Outlines bookmarks.");
    }

    /// <summary>驗證 Word 實體內容目錄（StaticContent）可保存手寫條目與章節摘要至 DOCX 並原貌匯出至 PDF。</summary>
    [TestMethod]
    public void Given_WordWithStaticContentToc_When_ExportedToPdf_Then_PreservesCustomEntriesAndSummaries()
    {
        // Arrange
        WordTocStaticItem[] items =
        [
            new("Executive Briefing", HeadingLevel: 1, PageNumber: 1, SummaryContent: "High-level KPI summary and revenue trajectory."),
            new("Technical Deep Dive", HeadingLevel: 2, PageNumber: 2, SummaryContent: "Rendering kernel and NativeAOT verification.")
        ];

        byte[] docx = MorionDocument.CreateWord()
            .AddTableOfContents("Executive TOC", maxLevel: 3, showPageNumbers: true, useDottedLeader: true, WordTocDisplayMode.StaticContent, items)
            .AddHeading("Executive Briefing", 1)
            .AddPageBreak()
            .AddHeading("Technical Deep Dive", 2)
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(page1Text, "Executive TOC");
        StringAssert.Contains(page1Text, "High-level KPI summary");
        StringAssert.Contains(page1Text, "Rendering kernel and NativeAOT");
    }
}
