using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 PDF 單次開檔（Single-Open）萃取 API、跨頁字型與緊湊 CMap bfrange 快取、以及 LayoutTable 單通道／雙通道輸出一致性。
/// </summary>
[TestClass]
public sealed class SwarmPdfPerfOptimizationTests
{
    private static readonly int[] OutOfRangePages = [2];
    /// <summary>
    /// 測試透過已開啟之 PdfReaderDocument 單次實例擷取視覺場景、超連結、表單欄位與公式中繼資料時，應與位元組入口結果一致（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OpenedPdfWithLinksEquationsAndFormFields_When_ExtractedViaSingleReaderInstance_Then_MatchesAllSemanticPayloads()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text(rt =>
                {
                    rt.Span("Visit ");
                    rt.Span("Morion Docs").Hyperlink("https://morion.dev/docs");
                });
            }))
            .AddLinkAnnotation(1, new PdfRect(36, 700, 180, 724), "https://morion.dev/portal")
            .ToBytes();
        byte[] pdfWithEq = MorionDocument.ApplyPdfEquations(
            basePdf,
            [new PdfEquationAnnotation(1, 0.1, 0.3, 0.5, 0.08, @"E = mc^2")]);

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfWithEq);
        IReadOnlyList<PdfPageRenderScene> scenes = doc.ExtractPageRenderScenes();
        IReadOnlyList<PdfEquationAnnotation> equations = doc.ExtractEquationMetadata();
        IReadOnlyList<PdfLinkAnnotationDefinition> links = doc.GetLinkAnnotations();
        IReadOnlyList<PdfFormFieldDefinition> fields = doc.GetFormFields();

        // Assert
        Assert.AreEqual(1, scenes.Count);
        Assert.IsTrue(scenes[0].TextRuns.Count > 0);
        Assert.AreEqual(1, equations.Count);
        Assert.AreEqual(@"E = mc^2", equations[0].Latex);
        Assert.IsTrue(links.Count >= 2);
        Assert.AreEqual(0, fields.Count);
    }

    /// <summary>
    /// 測試當 PDF 頁面不含任何 /Annots 標註字典時，頁面與文件層級 GetLinkAnnotations 應回傳空集合而不拋出例外（反面邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfPageWithoutAnnotations_When_GetLinkAnnotationsCalled_Then_ReturnsEmptyCollection()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(static body => body.Text("Plain page without links"))
            .ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);

        // Act
        IReadOnlyList<PdfLinkAnnotationDefinition> pageLinks = doc.GetPage(1).GetLinkAnnotations();
        IReadOnlyList<PdfLinkAnnotationDefinition> docLinks = doc.GetLinkAnnotations();

        // Assert
        Assert.AreEqual(0, pageLinks.Count);
        Assert.AreEqual(0, docLinks.Count);
    }

    /// <summary>
    /// 測試對 ExtractPageRenderScenes 傳入超出頁數範圍之頁碼時，應拋出 ArgumentOutOfRangeException（反面參數防禦測試）。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangePageNumber_When_ExtractPageRenderScenesCalled_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .Compose(static body => body.Text("Single page"))
            .ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);

        // Act
        Action act = () => _ = doc.ExtractPageRenderScenes(OutOfRangePages);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 2-byte ToUnicode CMap 含連續線性 bfrange 與後置 bfchar 覆寫時，緊湊區間索引應精準還原字元並遵守後置覆寫優先順序（正面邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_TwoByteToUnicodeCMapWithBfrangeAndBfcharOverride_When_DecodeStringCalled_Then_ResolvesExactUnicodeSequence()
    {
        // Arrange
        const string cmapText =
            "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
            "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n" +
            "1 beginbfrange\n<0100> <01FF> <4E00>\nendbfrange\n" +
            "1 beginbfchar\n<0102> <6F22>\nendbfchar\n" +
            "endcmap\nend\nend\n";
        var cmapStream = new PdfStream(PdfDict.Empty, Encoding.ASCII.GetBytes(cmapText));
        var fontDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Subtype"] = new PdfName("Type0"),
            ["BaseFont"] = new PdfName("CustomCjk"),
            ["Encoding"] = new PdfName("Identity-H"),
            ["ToUnicode"] = cmapStream
        });
        PdfFontDecoder decoder = PdfFontDecoder.FromFontDict(fontDict, static o => o, static s => s.RawData);
        byte[] rawCodes = [0x01, 0x00, 0x01, 0x01, 0x01, 0x02];

        // Act
        (string decoded, double widthEm) = decoder.DecodeString(rawCodes);

        // Assert
        Assert.AreEqual("\u4E00\u4E01\u6F22", decoded);
        Assert.AreEqual(3000.0, widthEm, 0.01);
    }

    /// <summary>
    /// 測試多頁 LayoutTable 報表（含單通道儲存格與頁尾總頁數標記）能跨頁穩定產生並完整擷取首尾列文字（正面整合測試）。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageComposableLayoutTable_When_RenderedAndReadBack_Then_PreservesAllRowsAndPagination()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .WithFooter(static f => f.AlignCenter().Text("Page {PageNumber} / {TotalPages}"))
            .Compose(static body => body.LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(static c =>
                {
                    c.ConstantColumn(50);
                    c.RelativeColumn(2);
                    c.ConstantColumn(80);
                });
                tbl.Header(static h =>
                {
                    h.Cell().Background("#047857").Padding(4).Text("ID", static t => t.Bold().Color("#FFFFFF"));
                    h.Cell().Background("#047857").Padding(4).Text("Item", static t => t.Bold().Color("#FFFFFF"));
                    h.Cell().Background("#047857").Padding(4).AlignRight().Text("Total", static t => t.Bold().Color("#FFFFFF"));
                });
                for (int i = 1; i <= 120; i++)
                {
                    string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(i.ToString(CultureInfo.InvariantCulture));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(string.Create(CultureInfo.InvariantCulture, $"RowItem-{i:000}"));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${i * 12.5:F2}"));
                }
            }))
            .ToBytes();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        string fullText = doc.ExtractAllText();

        // Assert
        Assert.IsTrue(doc.PageCount >= 3);
        Assert.IsTrue(fullText.Contains("RowItem-001", StringComparison.Ordinal));
        Assert.IsTrue(fullText.Contains("RowItem-120", StringComparison.Ordinal));
        Assert.IsTrue(fullText.Contains(string.Create(CultureInfo.InvariantCulture, $"1 / {doc.PageCount}"), StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 LayoutTable 內部儲存格本身包含 {TotalPages} 動態標記時，仍會自動啟用雙通道排版並解析正確總頁數（條件分支覆蓋）。
    /// </summary>
    [TestMethod]
    public void Given_LayoutTableWithTotalPagesTokenInsideBodyCell_When_Rendered_Then_TriggersTwoPassAndResolvesTotalPages()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .Compose(static body => body.LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(static c => c.RelativeColumn());
                tbl.Cell().Padding(4).Text("Summary across {TotalPages} pages");
                for (int i = 0; i < 80; i++)
                {
                    tbl.Cell().Padding(4).Text(string.Create(CultureInfo.InvariantCulture, $"Detail line {i + 1}"));
                }
            }))
            .ToBytes();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        string firstPageText = doc.GetPage(1).ExtractText();

        // Assert
        Assert.IsTrue(doc.PageCount >= 2);
        Assert.IsTrue(firstPageText.Contains(string.Create(CultureInfo.InvariantCulture, $"Summary across {doc.PageCount} pages"), StringComparison.Ordinal));
    }
}
