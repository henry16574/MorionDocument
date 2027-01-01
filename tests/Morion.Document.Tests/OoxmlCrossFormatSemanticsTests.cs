using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Cycle 1 深度稽核所修復之跨套件 OOXML、PDF 匯出與試算表數值格式化缺陷，並涵蓋 OpenXML SDK 結構驗收。
/// </summary>
[TestClass]
public sealed class OoxmlCrossFormatSemanticsTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>
    /// 驗證 OoxmlSpreadsheetNumberFormatter 在日期格式遇到 NaN 時安全回退而不拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_NaNSerialWithExcelDateFormat_When_FormattingNumeric_Then_DoesNotThrow()
    {
        // Arrange
        var customFmts = new Dictionary<int, string>();

        // Act
        string formatted = OoxmlSpreadsheetNumberFormatter.FormatNumeric(double.NaN, 14, customFmts, isDate1904: false);

        // Assert
        Assert.IsNotNull(formatted);
    }

    /// <summary>
    /// 驗證 1900 日期系統中序號 60（Lotus 1-2-3 閏年相容日期）正確格式化為 1900-02-29 而非與序號 59 衝突。
    /// </summary>
    [TestMethod]
    public void Given_Excel1900Serial60_When_FormattingDate_Then_FormatsAs19000229()
    {
        // Arrange
        var customFmts = new Dictionary<int, string>();

        // Act
        string formatted = OoxmlSpreadsheetNumberFormatter.FormatNumeric(60.0, 14, customFmts, isDate1904: false);

        // Assert
        Assert.AreEqual("1900-02-29", formatted);
    }

    /// <summary>
    /// 驗證小數點後千分位縮放逗號（#,##0.0,）、純縮放無千分位（0,）及引號內含 #（#,##0,"#1"）皆精準套用縮放。
    /// </summary>
    [TestMethod]
    public void Given_ScalingCommaFormats_When_FormattingNumeric_Then_ScalesAndPreservesSuffixAccurately()
    {
        // Arrange
        var customFmts = new Dictionary<int, string>
        {
            [164] = "#,##0.0,",
            [165] = "0,",
            [166] = "#,##0,\"#1\""
        };

        // Act
        string decScaled = OoxmlSpreadsheetNumberFormatter.FormatNumeric(1_500_000.0, 164, customFmts, isDate1904: false);
        string plainScaled = OoxmlSpreadsheetNumberFormatter.FormatNumeric(1_500_000.0, 165, customFmts, isDate1904: false);
        string quotedHashScaled = OoxmlSpreadsheetNumberFormatter.FormatNumeric(2_000.0, 166, customFmts, isDate1904: false);

        // Assert
        Assert.AreEqual("1,500.0", decScaled);
        Assert.AreEqual("1500", plainScaled);
        Assert.AreEqual("2#1", quotedHashScaled);
    }

    /// <summary>
    /// 驗證 Word 文件包含已刪除追蹤修訂（w:del）時，匯出至 PDF 不得將已刪除文字納入段落內容。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithTrackedDeletion_When_ExportedToPdf_Then_ExcludesDeletedTextFromPdf()
    {
        // Arrange
        byte[] original = MorionDocument.CreateWord()
            .AddParagraph("LegacySecretPhrase")
            .ToBytes();
        byte[] tracked = MorionWord.RecordTrackedParagraphChange(
            original,
            0,
            "ApprovedPublicPhrase",
            "Auditor",
            new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero));

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(tracked);
        string extractedText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(extractedText, "ApprovedPublicPhrase");
        Assert.IsFalse(extractedText.Contains("LegacySecretPhrase", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證投影片含 mc:AlternateContent 包裹之文字方塊時，匯出至 PDF 仍能正確繪製 Choice 分支文字。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithAlternateContentShape_When_ExportedToPdf_Then_RendersChoiceText()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddTextBox("AlternateContentPdfMarker", 1.0, 1.0, 5.0, 1.2))
            .ToBytes();
        byte[] wrappedPptx = PatchZipXmlEntry(basePptx, "ppt/slides/slide1.xml", doc =>
        {
            XElement sp = doc.Descendants(P + "sp").First();
            XElement spTree = sp.Parent!;
            sp.Remove();
            spTree.Add(new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice", new XAttribute("Requires", "p14"), sp),
                new XElement(Mc + "Fallback")));
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(wrappedPptx);
        string extractedText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(extractedText, "AlternateContentPdfMarker");
    }

    /// <summary>
    /// 驗證工作表存在稀疏空列且垂直合併跨越省略空列（A1:A3 且第 2 列為空）時，匯出 PDF 不發生合併列數錯位。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithSparseVerticalMerge_When_ExportedToPdf_Then_RendersAllCellsCleanly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("SparseMerge", ws =>
            {
                ws.Cell("A1", c => c.Text("MergedGroup"));
                ws.Cell("B1", c => c.Text("RowOneVal"));
                ws.Cell("B3", c => c.Text("RowThreeVal"));
                ws.Cell("A4", c => c.Text("RowFourColA"));
                ws.Cell("B4", c => c.Text("RowFourColB"));
                ws.MergeCells("A1:A3");
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(xlsx);
        string extractedText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(extractedText, "MergedGroup");
        StringAssert.Contains(extractedText, "RowOneVal");
        StringAssert.Contains(extractedText, "RowThreeVal");
        StringAssert.Contains(extractedText, "RowFourColA");
        StringAssert.Contains(extractedText, "RowFourColB");
    }

    /// <summary>
    /// 驗證 1904 日期系統活頁簿之日期公式於匯出 PDF 時遵循 1904 紀元計算，不產生 +4 年偏差。
    /// </summary>
    [TestMethod]
    public void Given_Date1904WorkbookWithYearFormula_When_ExportedToPdf_Then_EvaluatesYearUsing1904Epoch()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .UseDate1904(true)
            .AddSheet("Dates", ws =>
            {
                ws.Cell("A1", c => c.Date(new DateTime(2026, 6, 15)));
                ws.Cell("B1", c => c.Formula("=YEAR(A1)"));
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(xlsx);
        string extractedText = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(extractedText, "2026");
        Assert.IsFalse(extractedText.Contains("2022", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證修正後之標準轉場 DurationMs/ThroughBlack、NextSlide 動作與 SVG 形狀填滿通過 OpenXML SDK 零錯誤結構驗證。
    /// </summary>
    [TestMethod]
    public void Given_FixedPresentationTransitionsActionAndSvgFill_When_ValidatedWithOpenXmlSdk_Then_ZeroSchemaErrors()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"64\" viewBox=\"0 0 64 64\"><rect x=\"0\" y=\"0\" width=\"64\" height=\"64\" fill=\"#0F6CBD\"/></svg>");
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("SDK Validated Fixes")
                .WithTransition(SlideTransitionKind.Fade, o => o.DurationMs(1200).ThroughBlack(true))
                .AddShape(ShapeKind.Rectangle, 1.0, 2.0, 3.0, 1.5, sh => sh
                    .ImageFill(svgBytes)
                    .ClickAction(SlideShowJumpAction.NextSlide, "Advance"))
                .AddAnimationForLastElement(SlideAnimationEffect.Fade, o => o.RepeatCount(2).AutoReverse(true)))
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 驗證跨過 16 KiB UTF-8 緩衝區擴容與回退之大型 Word 文件通過 OpenXML SDK 零錯誤結構驗證。
    /// </summary>
    [TestMethod]
    public void Given_LargeWordDocumentCrossingUtf8BufferGrowth_When_ValidatedWithOpenXmlSdk_Then_ZeroSchemaErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m
                .Title("UTF-8 Arena SDK Compliance")
                .Author("Audit Suite")
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc));
        for (int i = 0; i < 400; i++)
        {
            builder.AddParagraph($"Line {i:D4}: plain paragraph payload crossing PooledUtf8XmlWriter Grow boundary.");
        }

        byte[] docx = builder.ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.Entries.First(e =>
                string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open())
            {
                doc = XDocument.Load(s);
            }

            mutator(doc);
            entry.Delete();
            ZipArchiveEntry replacement = archive.CreateEntry(entryPath);
            using Stream outStream = replacement.Open();
            doc.Save(outStream);
        }

        return ms.ToArray();
    }
}
