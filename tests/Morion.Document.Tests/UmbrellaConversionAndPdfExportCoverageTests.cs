using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Ocr;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Word;
using NSubstitute;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> 跨格式轉換（含 Excel <c>WrapText</c> 轉 PDF 回歸、<see cref="PdfReverseConversionOptions"/> 頁碼範圍與密碼保護、
/// <see cref="NSubstitute"/> 隔離之 <see cref="IPdfOcrEngine"/> 搜尋化 PDF 以及 Umbrella 門面方法）之正反面測試。
/// </summary>
[TestClass]
public sealed class UmbrellaConversionAndPdfExportCoverageTests
{
    /// <summary>
    /// 測試 Excel 儲存格啟用 <c>WrapText</c> 且含多行換行文字時，轉出 PDF 應正確保留各行文字並限制折行欄自動寬度（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_ExcelSheetWithWrappedMultiLineCell_When_ConvertedToPdf_Then_PreservesAllWrappedParagraphLines()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Spec", ws =>
            {
                ws.AddRow("Item", "Notes");
                ws.Cell("A2", c => c.Text("Wafer-01"));
                ws.Cell("B2", c => c.Text("FirstLineToken\nSecondLineToken\nThirdLineToken").WrapText(true));
            })
            .ToBytes();

        // Act
        byte[] pdf = MorionDocument.ConvertToPdf(xlsx);
        string extracted = MorionPdf.ExtractText(pdf);

        // Assert
        StringAssert.Contains(extracted, "Wafer-01");
        StringAssert.Contains(extracted, "FirstLineToken");
        StringAssert.Contains(extracted, "SecondLineToken");
        StringAssert.Contains(extracted, "ThirdLineToken");
    }

    /// <summary>
    /// 測試 <see cref="PdfToWordConverter"/>、<see cref="PdfToPresentationConverter"/> 與 <see cref="PdfToWorkbookConverter"/> 支援指定頁碼範圍（<c>StartPage</c>/<c>EndPage</c>）與標題覆寫（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_MultiPagePdfWithPageRangeAndMetadataOverrides_When_ReverseConvertedToWordPptAndExcel_Then_ConvertsOnlySelectedPages()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("PageOneExcluded"))
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("PageTwoBodyIncluded").AddTable(["Metric", "Val"], [["Yield", "99.4"]]))
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("PageThreeExcluded"))
            .ToBytes();

        var wordOpts = new PdfToWordOptions { StartPage = 2, EndPage = 2, TitleOverride = "WordSubset" };
        var pptOpts = new PdfToPresentationOptions { StartPage = 2, EndPage = 2, AuthorOverride = "MorionBot" };
        var xlsxOpts = new PdfToWorkbookOptions { StartPage = 2, EndPage = 2 };

        // Act
        byte[] docx = PdfToWordConverter.Convert(pdf, wordOpts);
        byte[] pptx = PdfToPresentationConverter.Convert(pdf, pptOpts);
        byte[] xlsx = PdfToWorkbookConverter.Convert(pdf, xlsxOpts);
        WordReadDocument wordDoc = MorionWord.Read(docx);
        string wordText = wordDoc.FullText;
        PresentationReadDocument pptRead = MorionPresentation.Read(pptx);
        WorkbookReadData wbRead = MorionSpreadsheet.Read(xlsx);

        // Assert
        StringAssert.Contains(wordText, "PageTwoBodyIncluded");
        Assert.IsTrue(wordDoc.Tables.Count >= 1);
        Assert.IsFalse(wordText.Contains("PageOneExcluded", StringComparison.Ordinal));
        Assert.IsFalse(wordText.Contains("PageThreeExcluded", StringComparison.Ordinal));
        Assert.AreEqual(1, pptRead.Slides.Count);
        Assert.IsTrue(wbRead.Sheets.Count >= 1);
    }

    /// <summary>
    /// 測試當傳入受密碼保護的 PDF 卻提供錯誤密碼給 <see cref="PdfToWordConverter"/> 時應拒絕解密並拋出例外（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdfWithWrongPassword_When_PdfToWordConverterCalled_Then_ThrowsDecryptionException()
    {
        // Arrange
        byte[] encryptedPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("CorrectUserPass", "CorrectOwnerPass")
            .AddParagraph("ConfidentialPayload")
            .ToBytes();
        var wrongOpts = new PdfToWordOptions { Password = "WrongPassword!" };

        // Act & Assert
        Assert.ThrowsException<PdfEncryptionException>(() => PdfToWordConverter.Convert(encryptedPdf, wrongOpts));
    }

    /// <summary>
    /// 測試透過 <see cref="NSubstitute"/> 模擬 <see cref="IPdfOcrEngine"/> 注入 <see cref="MorionPdf.MakeSearchableAsync"/> 時應將辨識詞彙寫入隱藏可搜尋文字層（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_MockedOcrEngineReturningRecognizedWords_When_MakeSearchableAsyncCalled_Then_EmbedsSearchableOverlayAndCallsEngineOnce()
    {
        // Arrange
        byte[] tinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        byte[] scannedPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddImage(tinyPng, 200, 100))
            .ToBytes();

        IPdfOcrEngine ocrEngine = Substitute.For<IPdfOcrEngine>();
        var ocrResult = new PdfOcrPageResult(
            1,
            [
                new PdfOcrWord("SemiconductorInspectionToken", 0.10, 0.15, 0.45, 0.05, 0.99)
            ]);
        ocrEngine.RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ocrResult));
        var ocrOptions = new PdfOcrSearchableOptions { SkipPagesWithExistingText = false };

        // Act
        byte[] searchablePdf = await MorionPdf.MakeSearchableAsync(scannedPdf, ocrEngine, ocrOptions);
        string extracted = MorionPdf.ExtractText(searchablePdf);

        // Assert
        await ocrEngine.Received(1).RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>());
        StringAssert.Contains(extracted, "SemiconductorInspectionToken");
    }

    /// <summary>
    /// 測試 <see cref="MorionPdf.MakeSearchableAsync"/> 傳入 null OCR 引擎時應立即拋出 <see cref="ArgumentNullException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_NullOcrEngine_When_MakeSearchableAsyncCalled_Then_ThrowsArgumentNullException()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create().WithAutoSystemFontEmbedding(false).AddParagraph("Text").ToBytes();

        // Act & Assert
        await Assert.ThrowsExceptionAsync<ArgumentNullException>(() => MorionPdf.MakeSearchableAsync(pdf, null!));
    }

    /// <summary>
    /// 測試 <see cref="MorionDocument"/> 整合門面之主題匯出（JSON / THMX）、簡報播放檔（PPSX / SLDX）、C# 匯出與影像擷取（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_OfficePackagesWithImagesAndThemes_When_ExportedViaMorionDocumentUmbrella_Then_GeneratesAllExpectedArtifacts()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-umbrella-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        byte[] tinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        string pptxPath = Path.Combine(tempDir, "deck.pptx");
        string ppsxPath = Path.Combine(tempDir, "show.ppsx");
        string sldxPath = Path.Combine(tempDir, "slide1.sldx");
        string themeJsonPath = Path.Combine(tempDir, "theme.json");
        string themeThmxPath = Path.Combine(tempDir, "theme.thmx");
        string csPath = Path.Combine(tempDir, "deck.cs");
        string imgDir = Path.Combine(tempDir, "images");

        MorionDocument.CreatePresentation()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddSlide(s =>
            {
                s.AddTextBox("UmbrellaSlide", 1, 1, 4, 1);
                s.AddImage(tinyPng, 1, 2.5, 2, 2);
            })
            .Save(pptxPath);

        try
        {
            // Act
            MorionDocument.ExportThemeToJson(OoxmlThemePresets.FluentLight, themeJsonPath);
            MorionDocument.ExportThemeToThmx(OoxmlThemePresets.FluentLight, themeThmxPath);
            MorionDocument.ExportPresentationAsSlideShow(pptxPath, ppsxPath);
            MorionDocument.ExportSlideAsSldx(pptxPath, 1, sldxPath);
            var extractedImgs = MorionDocument.ExtractImagesToDirectory(pptxPath, imgDir);
            var csExport = MorionDocument.SaveAsCSharp(pptxPath, csPath);

            // Assert
            Assert.IsTrue(File.Exists(themeJsonPath));
            Assert.IsTrue(File.Exists(themeThmxPath));
            Assert.IsTrue(File.Exists(ppsxPath));
            Assert.IsTrue(File.Exists(sldxPath));
            Assert.IsTrue(extractedImgs.Count >= 1);
            Assert.IsTrue(File.Exists(csPath) && csExport.Code.Length > 50);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
