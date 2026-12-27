using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.6.0</c> 真正內容剝離式 PDF 遮蔽引擎 (<see cref="MorionDocument.ApplyPdfRedactions(byte[], IReadOnlyList{PdfRedactionBox}, PdfRedactionOptions?)"/>)
/// 與向量手繪筆跡／旋轉半透明印章標註引擎 (<see cref="MorionDocument.ApplyPdfAnnotations(byte[], IReadOnlyList{PdfInkStroke}?, IReadOnlyList{PdfStampAnnotation}?, PdfAnnotationOptions?)"/>)
/// 之零殘留字元剝離、CJK TrueType 子集、旋轉頁面、巢狀 Form XObject、向量／圖片／AcroForm 保留、非同步多載與邊界異常防禦。
/// </summary>
[TestClass]
public sealed class PdfRedactionAndAnnotationsTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_PdfRedactionAndAnnotationsTests_Deterministic");
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>
    /// 測試於單行含機密詞彙之 PDF 套用內容剝離遮蔽後，OpenPdf 抽取文字與解壓所有原始內容串流皆完全不含機密字元，且未遮蔽詞彙完整保留。
    /// </summary>
    [TestMethod]
    public void Given_SingleLineWithSecretWord_When_ApplyPdfRedactions_Then_StripsSecretFromExtractedTextAndRawContentStreams()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(60, 120, 440, 22, "PublicPrefix TOPSECRET99 PublicSuffix", fontSizePt: 12))
            .ToBytes();
        PdfRedactionBox box = BuildNormalizedRedactionBox(sourcePdf, pageNumber: 1, targetWord: "TOPSECRET99");
        var options = new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(sourcePdf, [box], options);

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(redactedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        string allStreams = DumpAllDecompressedStreams(doc);
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(extracted, "PublicPrefix");
        StringAssert.Contains(extracted, "PublicSuffix");
        Assert.IsFalse(extracted.Contains("TOPSECRET99", StringComparison.Ordinal), $"Extracted text leaked redacted token: {extracted}");
        Assert.IsFalse(allStreams.Contains("TOPSECRET99", StringComparison.Ordinal), "Raw decompressed PDF streams must contain zero redacted characters.");
    }

    /// <summary>
    /// 測試設定紅化遮蔽框覆蓋文字 (OverlayText) 時，能徹底剝離原始機密字元並正確繪出可抽取之 REDACTED 標籤。
    /// </summary>
    [TestMethod]
    public void Given_RedactionBoxWithOverlayText_When_ApplyPdfRedactions_Then_StripsSecretAndDrawsOverlayText()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(60, 140, 420, 24, "Account SSN123456789 Verified", fontSizePt: 12))
            .ToBytes();
        PdfRedactionBox rawBox = BuildNormalizedRedactionBox(sourcePdf, 1, "SSN123456789");
        PdfRedactionBox box = rawBox with
        {
            FillColorHex = "#111111",
            OverlayText = "REDACTED",
            OverlayTextColorHex = "#FFFFFF",
            OverlayFontSizePt = 8.5
        };
        var options = new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(sourcePdf, [box], options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        string allStreams = DumpAllDecompressedStreams(doc);
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        StringAssert.Contains(extracted, "Account");
        StringAssert.Contains(extracted, "Verified");
        StringAssert.Contains(extracted, "REDACTED");
        Assert.IsFalse(extracted.Contains("SSN123456789", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("SSN123456789", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試對含 2-byte Type0/CIDFontType2 TrueType 中文字型之 PDF 進行部分遮蔽，能精準剝離被遮蔽之 CJK 字形並保留未遮蔽中文與 CJK 覆蓋標籤。
    /// </summary>
    [TestMethod]
    public void Given_CjkType0TrueTypePdf_When_ApplyPdfRedactions_Then_StripsOnlyOccludedCjkGlyphsAndDrawsCjkOverlay()
    {
        // Arrange
        const string fullLine = "公開摘要 機密條款 備註說明";
        const string overlayLabel = "已遮蔽";
        byte[] ttf = CreateDeterministicMinimalTtf(CollectUniqueCodePoints(fullLine + overlayLabel));
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithEmbeddedFont(ttf)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(60, 120, 420, 24, fullLine, fontSizePt: 14))
            .ToBytes();
        PdfRedactionBox box = BuildNormalizedRedactionBox(sourcePdf, 1, "機密條款") with
        {
            OverlayText = overlayLabel,
            OverlayFontSizePt = 9.0
        };
        var options = new PdfRedactionOptions
        {
            AutoDiscoverSystemCjkFont = false,
            FallbackCjkFontBytes = ttf
        };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(sourcePdf, [box], options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        StringAssert.Contains(extracted, "公開摘要");
        StringAssert.Contains(extracted, "備註說明");
        StringAssert.Contains(extracted, "已遮蔽");
        Assert.IsFalse(extracted.Contains("機密條款", StringComparison.Ordinal), $"Occluded CJK glyphs should be stripped. Extracted: '{extracted}'");
    }

    /// <summary>
    /// 測試包含 TJ 字距陣列、單引號 (') 與雙引號 (") 文字運算子之 PDF 內容串流，在遮蔽後能完全剝離機密字元並維持後續行定位。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithTjArrayAndQuoteOperators_When_ApplyPdfRedactions_Then_StripsAllOccludedOperatorsCleanly()
    {
        // Arrange
        const string streamContent =
            "BT\n/F1 12 Tf\n20 TL\n1 0 0 1 60 720 Tm\n" +
            "[(KeepA ) -20 (SECRET_TJ) -20 ( KeepB)] TJ\n" +
            "(SECRET_QUOTE) '\n" +
            "1 0.2 (SECRET_DQUOTE) \"\n" +
            "(FinalSafeLine) '\nET\n";
        byte[] sourcePdf = BuildMinimalRawContentPdf(streamContent);
        IReadOnlyList<PdfRedactionBox> boxes =
        [
            BuildNormalizedRedactionBox(sourcePdf, 1, "SECRET_TJ"),
            BuildNormalizedRedactionBox(sourcePdf, 1, "SECRET_QUOTE"),
            BuildNormalizedRedactionBox(sourcePdf, 1, "SECRET_DQUOTE")
        ];
        var options = new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(sourcePdf, boxes, options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        string allStreams = DumpAllDecompressedStreams(doc);
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        StringAssert.Contains(extracted, "KeepA");
        StringAssert.Contains(extracted, "KeepB");
        StringAssert.Contains(extracted, "FinalSafeLine");
        Assert.IsFalse(extracted.Contains("SECRET_TJ", StringComparison.Ordinal));
        Assert.IsFalse(extracted.Contains("SECRET_QUOTE", StringComparison.Ordinal));
        Assert.IsFalse(extracted.Contains("SECRET_DQUOTE", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("SECRET_TJ", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("SECRET_QUOTE", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("SECRET_DQUOTE", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試對含巢狀 Form XObject（由 ApplyPdfTextPatches 產生）之 PDF 套用遮蔽時，能遞迴剝離 Form XObject 內被遮蔽文字且不殘留舊串流物件。
    /// </summary>
    [TestMethod]
    public void Given_NestedFormXObjectContainingSecret_When_ApplyPdfRedactions_Then_StripsFormXObjectAndPrunesOldStream()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddPositionedText(60, 200, 300, 20, "SafeBottomText", 12))
            .ToBytes();
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(
            basePdf,
            [new PdfTextPatch(1, 0.10, 0.10, 0.45, 0.05, "FormSecretXYZ", FontSizePt: 12.0)],
            new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });
        var redactions = new List<PdfRedactionBox> { new(1, 0.08, 0.08, 0.50, 0.08) };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(
            patchedPdf, redactions, new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        string allStreams = DumpAllDecompressedStreams(doc);
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        StringAssert.Contains(extracted, "SafeBottomText");
        Assert.IsFalse(extracted.Contains("FormSecretXYZ", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("FormSecretXYZ", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試對順時針旋轉 90 度之頁面套用正規化遮蔽框時，能正確透過顯示座標對應並剝離目標文字且保留頁面旋轉屬性。
    /// </summary>
    [TestMethod]
    public void Given_Rotated90DegreePage_When_ApplyPdfRedactions_Then_StripsOccludedWordAndPreservesRotation()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p
                .AddPositionedText(60, 120, 420, 24, "AlphaSecret90 BetaVisible90", fontSizePt: 12))
            .ToBytes();
        byte[] rotatedPdf = MorionDocument.RotatePdfPages(basePdf, 90);
        PdfRedactionBox box = BuildNormalizedRedactionBox(rotatedPdf, 1, "AlphaSecret90");

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(
            rotatedPdf, [box], new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        string allStreams = DumpAllDecompressedStreams(doc);
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        Assert.AreEqual(90, doc.GetPage(1).RotationDegrees);
        StringAssert.Contains(extracted, "BetaVisible90");
        Assert.IsFalse(extracted.Contains("AlphaSecret90", StringComparison.Ordinal));
        Assert.IsFalse(allStreams.Contains("AlphaSecret90", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試對含向量方框、箭頭線段、內嵌 PNG 圖片與互動式 AcroForm 欄位之 PDF 2.0 套用遮蔽後，原始向量、圖片、XRef/ObjStm 與表單欄位皆完整保留。
    /// </summary>
    [TestMethod]
    public void Given_Pdf20WithVectorsImagesAndAcroForm_When_ApplyPdfRedactions_Then_PreservesNonRedactedContentAndAcroForm()
    {
        // Arrange
        byte[] samplePng = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithPdfVersion(PdfVersion.Pdf20)
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedBox(48, 48, 220, 42, fillHex: "EBF3FC", borderHex: "0F6CBD", borderWidthPt: 1.0)
                .AddPositionedLine(48, 110, 520, 110, colorHex: "0F6CBD", widthPt: 1.5, endArrow: true)
                .AddPositionedText(56, 58, 200, 24, "KeepTitle ClassifiedCode", fontSizePt: 12)
                .AddPositionedImage(420, 48, 96, 72, samplePng)
                .AddTextField("ApplicantName", 48, 160, 240, 24, defaultValue: "Alice"))
            .ToBytes();
        PdfRedactionBox box = BuildNormalizedRedactionBox(sourcePdf, 1, "ClassifiedCode");

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(
            sourcePdf, [box], new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(redactedPdf);
        string rawLatin = Encoding.Latin1.GetString(redactedPdf);
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(redactedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        StringAssert.Contains(rawLatin, "/Type /XRef");
        StringAssert.Contains(rawLatin, "/Type /ObjStm");
        Assert.AreEqual(1, fields.Count);
        Assert.AreEqual("Alice", fields[0].Value);
        Assert.IsTrue(doc.GetPage(1).GetImages().Count >= 1, "Expected embedded image to be preserved.");
        Assert.IsTrue(layout.Rules.Count >= 1, "Expected vector rules/lines to be preserved.");
        StringAssert.Contains(extracted, "KeepTitle");
        Assert.IsFalse(extracted.Contains("ClassifiedCode", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試對 AES-256 加密 PDF 提供密碼進行遮蔽，能正確解密並徹底剝離機密字元。
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdfWithPassword_When_ApplyPdfRedactions_Then_DecryptsAndStripsSecretCleanly()
    {
        // Arrange
        byte[] encPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("open-pass", "owner-pass", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(60, 100, 380, 24, "PublicHeader SecretPin777", fontSizePt: 12))
            .ToBytes();
        var readOpts = new PdfReadOptions("open-pass");
        PdfRedactionBox box = BuildNormalizedRedactionBox(encPdf, 1, "SecretPin777", readOpts);
        var options = new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false, ReadOptions = readOpts };

        // Act
        byte[] redactedPdf = MorionDocument.ApplyPdfRedactions(encPdf, [box], options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redactedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(MorionDocument.InspectPdf(redactedPdf).IsValid);
        StringAssert.Contains(extracted, "PublicHeader");
        Assert.IsFalse(extracted.Contains("SecretPin777", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 ApplyPdfRedactionsAsync 檔案路徑多載能非同步寫出有效遮蔽 PDF 且零機密洩漏。
    /// </summary>
    [TestMethod]
    public async Task Given_FilePaths_When_ApplyPdfRedactionsAsync_Then_WritesValidRedactedFile()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "redact_in.pdf");
        string outputPath = Path.Combine(_tempDir, "sub", "redact_out.pdf");
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddPositionedText(60, 120, 360, 22, "KeepFile SecretFileToken", 12))
            .ToBytes();
        await File.WriteAllBytesAsync(inputPath, sourcePdf);
        PdfRedactionBox box = BuildNormalizedRedactionBox(sourcePdf, 1, "SecretFileToken");

        // Act
        await MorionDocument.ApplyPdfRedactionsAsync(
            inputPath, outputPath, [box], new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        string extracted = MorionDocument.ExtractPdfText(outputPath);
        StringAssert.Contains(extracted, "KeepFile");
        Assert.IsFalse(extracted.Contains("SecretFileToken", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試遮蔽參數為空清單時回傳來源位元組複本且不更動原陣列。
    /// </summary>
    [TestMethod]
    public void Given_EmptyRedactions_When_ApplyPdfRedactions_Then_ReturnsClonedBytes()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Unchanged").ToBytes();

        // Act
        byte[] result = MorionDocument.ApplyPdfRedactions(sourcePdf, []);

        // Assert
        Assert.AreNotSame(sourcePdf, result);
        CollectionAssert.AreEqual(sourcePdf, result);
    }

    /// <summary>
    /// 測試遮蔽輸入越界頁碼或非法正規化範圍時拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    [DataRow(0, 0.1, 0.1, 0.2, 0.05)]
    [DataRow(2, 0.1, 0.1, 0.2, 0.05)]
    [DataRow(1, -0.1, 0.1, 0.2, 0.05)]
    [DataRow(1, 0.1, 0.1, 0.0, 0.05)]
    public void Given_InvalidRedactionBox_When_ApplyPdfRedactions_Then_ThrowsArgumentOutOfRangeException(
        int page, double left, double top, double width, double height)
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Single").ToBytes();
        IReadOnlyList<PdfRedactionBox> bad = [new PdfRedactionBox(page, left, top, width, height)];

        // Act
        Action act = () => MorionDocument.ApplyPdfRedactions(sourcePdf, bad);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試已取消 CancellationToken 呼叫 ApplyPdfRedactionsAsync 時立即拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ApplyPdfRedactionsAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Cancel").ToBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = () => MorionDocument.ApplyPdfRedactionsAsync(
            sourcePdf, [new PdfRedactionBox(1, 0.1, 0.1, 0.2, 0.05)], cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    /// <summary>
    /// 測試單點與多點向量手繪筆跡（含半透明 ExtGState）透過隔離 Form XObject 疊加至 PDF 時，完整保留原文字、向量與 AcroForm 欄位。
    /// </summary>
    [TestMethod]
    public void Given_SingleAndMultiPointInkStrokes_When_ApplyPdfAnnotations_Then_EmitsVectorInkOverlayAndPreservesAcroForm()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(50, 60, 260, 22, "Ink Base Document", fontSizePt: 12)
                .AddTextField("ReviewerNote", 50, 120, 200, 24, defaultValue: "Pending"))
            .ToBytes();
        IReadOnlyList<PdfInkStroke> strokes =
        [
            new PdfInkStroke(1, [new PdfInkPoint(0.10, 0.20), new PdfInkPoint(0.25, 0.22), new PdfInkPoint(0.40, 0.18)], "#D13438", 2.5, 0.65),
            new PdfInkStroke(1, [new PdfInkPoint(0.50, 0.30)], "#0F6CBD", 4.0, 1.0)
        ];

        // Act
        byte[] annotatedPdf = MorionDocument.ApplyPdfAnnotations(
            sourcePdf, strokes, stamps: null, new PdfAnnotationOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(annotatedPdf);
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(annotatedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(annotatedPdf);
        string overlayText = DecodeNamedOverlayStream(doc, 1, "MorionAnnot1");
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(1, fields.Count);
        Assert.AreEqual("Pending", fields[0].Value);
        StringAssert.Contains(overlayText, "/MorionInk BMC");
        StringAssert.Contains(overlayText, "/GSAnnot1 gs");
        StringAssert.Contains(overlayText, "1 J 1 j");
        StringAssert.Contains(doc.ExtractAllText(), "Ink Base Document");
    }

    /// <summary>
    /// 測試旋轉半透明橡皮印章（含外框與 SubText 副標）套用後能輸出旋轉矩陣、透明度與可抽取之主副印章文字。
    /// </summary>
    [TestMethod]
    public void Given_RotatedTranslucentStampWithBorderAndSubText_When_ApplyPdfAnnotations_Then_RendersRotatedStampAndExtractsText()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Contract Approval Page")
            .ToBytes();
        IReadOnlyList<PdfStampAnnotation> stamps =
        [
            new PdfStampAnnotation(
                PageNumber: 1,
                NormalizedLeft: 0.55,
                NormalizedTop: 0.12,
                NormalizedWidth: 0.32,
                NormalizedHeight: 0.10,
                Text: "APPROVED",
                ColorHex: "#107C10",
                Opacity: 0.78,
                RotationDegrees: -18.0,
                DrawBorder: true,
                SubText: "2026-06-01")
        ];

        // Act
        byte[] annotatedPdf = MorionDocument.ApplyPdfAnnotations(
            sourcePdf, inkStrokes: null, stamps, new PdfAnnotationOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(annotatedPdf);
        string overlayText = DecodeNamedOverlayStream(doc, 1, "MorionAnnot1");
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(MorionDocument.InspectPdf(annotatedPdf).IsValid);
        StringAssert.Contains(overlayText, "/MorionStamp BMC");
        StringAssert.Contains(overlayText, "/GSAnnot1 gs");
        StringAssert.Contains(overlayText, "cm");
        StringAssert.Contains(extracted, "APPROVED");
        StringAssert.Contains(extracted, "2026-06-01");
        StringAssert.Contains(extracted, "Contract Approval Page");
    }

    /// <summary>
    /// 測試無外框之 CJK 印章搭配自訂 TrueType 字型時，能嵌入 CIDFontType2 子集與 ToUnicode CMap 且正確抽取中文印章文字。
    /// </summary>
    [TestMethod]
    public void Given_BorderlessCjkStampWithTrueTypeFont_When_ApplyPdfAnnotations_Then_EmbedsCjkSubsetWithToUnicode()
    {
        // Arrange
        const string stampLabel = "正式核准印";
        byte[] ttf = CreateDeterministicMinimalTtf(CollectUniqueCodePoints(stampLabel));
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Stamp CJK Test")
            .ToBytes();
        IReadOnlyList<PdfStampAnnotation> stamps =
        [
            new PdfStampAnnotation(1, 0.30, 0.30, 0.35, 0.10, stampLabel, "#C42B1C", 0.80, -15.0, DrawBorder: false)
        ];
        var options = new PdfAnnotationOptions
        {
            AutoDiscoverSystemCjkFont = false,
            FallbackCjkFontBytes = ttf
        };

        // Act
        byte[] annotatedPdf = MorionDocument.ApplyPdfAnnotations(sourcePdf, null, stamps, options);

        // Assert
        string rawLatin = Encoding.Latin1.GetString(annotatedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(annotatedPdf);
        string overlayText = DecodeNamedOverlayStream(doc, 1, "MorionAnnot1");
        Assert.IsTrue(MorionDocument.InspectPdf(annotatedPdf).IsValid);
        StringAssert.Contains(rawLatin, "/Subtype /CIDFontType2");
        StringAssert.Contains(rawLatin, "/ToUnicode ");
        Assert.IsFalse(overlayText.Contains(" S\n", StringComparison.Ordinal), "Borderless stamp should not emit border stroke.");
        StringAssert.Contains(doc.ExtractAllText(), stampLabel);
    }

    /// <summary>
    /// 測試同時套用筆跡與印章於旋轉 90 度 PDF 並透過 ApplyPdfAnnotationsAsync 寫檔，輸出檔案有效且保留兩者。
    /// </summary>
    [TestMethod]
    public async Task Given_InkAndStampOnRotatedPage_When_ApplyPdfAnnotationsAsyncToFile_Then_WritesValidPdf()
    {
        // Arrange
        string inPath = Path.Combine(_tempDir, "annot_in.pdf");
        string outPath = Path.Combine(_tempDir, "annot_out.pdf");
        byte[] rotated = MorionDocument.RotatePdfPages(
            MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Rotated Page").ToBytes(),
            90);
        await File.WriteAllBytesAsync(inPath, rotated);
        IReadOnlyList<PdfInkStroke> strokes = [new PdfInkStroke(1, [new PdfInkPoint(0.2, 0.2), new PdfInkPoint(0.4, 0.4)])];
        IReadOnlyList<PdfStampAnnotation> stamps = [new PdfStampAnnotation(1, 0.5, 0.5, 0.3, 0.1, "CONFIDENTIAL")];

        // Act
        await MorionDocument.ApplyPdfAnnotationsAsync(
            inPath, outPath, strokes, stamps, new PdfAnnotationOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        Assert.IsTrue(File.Exists(outPath));
        PdfInspectionReport report = MorionDocument.InspectPdf(outPath);
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(MorionDocument.ExtractPdfText(outPath), "CONFIDENTIAL");
    }

    /// <summary>
    /// 測試傳入空點集合之筆跡應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_EmptyInkPoints_When_ApplyPdfAnnotations_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Test").ToBytes();
        IReadOnlyList<PdfInkStroke> bad = [new PdfInkStroke(1, [])];

        // Act
        Action act = () => MorionDocument.ApplyPdfAnnotations(sourcePdf, bad, null);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試傳入非法透明度或空白印章文字時應拋出對應驗證例外。
    /// </summary>
    [TestMethod]
    public void Given_InvalidStampOpacity_When_ApplyPdfAnnotations_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Test").ToBytes();
        IReadOnlyList<PdfStampAnnotation> bad = [new PdfStampAnnotation(1, 0.1, 0.1, 0.2, 0.1, "STAMP", Opacity: 1.5)];

        // Act
        Action act = () => MorionDocument.ApplyPdfAnnotations(sourcePdf, null, bad);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試已取消 CancellationToken 呼叫 ApplyPdfAnnotationsAsync 時應拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ApplyPdfAnnotationsAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Test").ToBytes();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = () => MorionDocument.ApplyPdfAnnotationsAsync(
            sourcePdf, null, [new PdfStampAnnotation(1, 0.1, 0.1, 0.2, 0.1, "DRAFT")], cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    private static PdfRedactionBox BuildNormalizedRedactionBox(
        byte[] pdfBytes, int pageNumber, string targetWord, PdfReadOptions? readOpts = null)
    {
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes, readOpts);
        PdfReaderPage page = doc.GetPage(pageNumber);
        PdfExtractedWord word = page.GetWords().Single(w => w.Text == targetWord);

        (double dx0, double dy0) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, word.BoundingBox.Left, word.BoundingBox.Bottom);
        (double dx1, double dy1) = PdfOverlaySupport.PdfPointToDisplayTopDown(page, word.BoundingBox.Right, word.BoundingBox.Top);
        double left = Math.Min(dx0, dx1);
        double right = Math.Max(dx0, dx1);
        double top = Math.Min(dy0, dy1);
        double bottom = Math.Max(dy0, dy1);

        return new PdfRedactionBox(
            pageNumber,
            Math.Clamp(left / page.WidthPt, 0.0, 1.0),
            Math.Clamp(top / page.HeightPt, 0.0, 1.0),
            Math.Clamp((right - left) / page.WidthPt, 0.001, 1.0),
            Math.Clamp((bottom - top) / page.HeightPt, 0.001, 1.0));
    }

    private static string DumpAllDecompressedStreams(PdfReaderDocument doc)
    {
        var sb = new StringBuilder();
        foreach (int id in doc.KnownObjectNumbers)
        {
            if (doc.ResolveObject(id) is PdfStream stm)
            {
                string? type = stm.Dict.GetName("Type");
                if (type is "XRef" or "ObjStm") continue;
                byte[] decoded = doc.GetStreamBytes(stm);
                if (decoded.Length > 0)
                {
                    sb.Append(Encoding.Latin1.GetString(decoded)).Append('\n');
                }
            }
        }
        return sb.ToString();
    }

    private static string DecodeNamedOverlayStream(PdfReaderDocument doc, int pageNumber1Based, string xObjectName)
    {
        PdfReaderPage page = doc.GetPage(pageNumber1Based);
        if (page.EffectiveResources.TryGet("XObject", out PdfObject? rawXo) &&
            doc.ResolveDict(rawXo) is { } xoDict &&
            xoDict.TryGet(xObjectName, out PdfObject? rawForm) &&
            doc.ResolveStream(rawForm) is { } formStream)
        {
            return Encoding.Latin1.GetString(doc.GetStreamBytes(formStream));
        }
        return string.Empty;
    }

    private static byte[] BuildMinimalRawContentPdf(string contentStream)
    {
        var objects = new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            [5] = PdfWriterEngine.BuildStreamObject(
                $"<< /Filter /FlateDecode /Length {PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(contentStream)).Length} >>",
                PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(contentStream))),
            [6] = Encoding.ASCII.GetBytes("<< /Producer (Morion.Document Test) >>")
        };
        int nextId = 7;
        return PdfWriterEngine.AssemblePdfBinary(objects, catalogId: 1, infoId: 6, PdfVersion.Pdf17, useXrefStream: true, useObjectStreams: true, ref nextId);
    }

    private static int[] CollectUniqueCodePoints(string text)
    {
        var set = new SortedSet<int>();
        foreach (Rune rune in text.EnumerateRunes())
            if (rune.Value >= 0x20) set.Add(rune.Value);
        return [.. set];
    }

    private static byte[] CreateDeterministicMinimalTtf(int[] codePoints)
    {
        int[] sorted = [.. codePoints.Distinct().OrderBy(x => x)];
        int numGlyphs = 1 + sorted.Length;

        byte[] simpleGlyph = new byte[12];
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(6, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(8, 2), 800);

        byte[] glyf = new byte[numGlyphs * 12];
        byte[] loca = new byte[(numGlyphs + 1) * 4];
        byte[] hmtx = new byte[numGlyphs * 4];
        for (int g = 0; g < numGlyphs; g++)
        {
            Buffer.BlockCopy(simpleGlyph, 0, glyf, g * 12, 12);
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4, 4), (uint)(g * 12));
            ushort advWidth = (g > 0 && sorted[g - 1] < 0x80) ? (ushort)550 : (ushort)1000;
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), advWidth);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(numGlyphs * 4, 4), (uint)glyf.Length);

        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12, 4), 0x5F0F3CF5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38, 2), -200);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 900);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50, 2), 1);

        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 880);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -120);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), (ushort)numGlyphs);

        byte[] maxp = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), (ushort)numGlyphs);

        byte[] os2 = new byte[78];
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(0, 2), 2);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(68, 2), 880);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(70, 2), -120);

        byte[] post = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(post.AsSpan(0, 4), 0x00030000);

        byte[] psNameBytes = Encoding.BigEndianUnicode.GetBytes("MorionEmbeddedTestFont");
        byte[] name = new byte[6 + 12 + psNameBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(4, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(6, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(8, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(10, 2), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(12, 2), 6);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(14, 2), (ushort)psNameBytes.Length);
        Buffer.BlockCopy(psNameBytes, 0, name, 18, psNameBytes.Length);

        int f12Len = 16 + sorted.Length * 12;
        byte[] cmap = new byte[12 + f12Len];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 10);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12, 2), 12);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(16, 4), (uint)f12Len);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(24, 4), (uint)sorted.Length);
        for (int i = 0; i < sorted.Length; i++)
        {
            int off = 28 + i * 12;
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off, 4), (uint)sorted[i]);
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off + 4, 4), (uint)sorted[i]);
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off + 8, 4), (uint)(i + 1));
        }

        (string Tag, byte[] Data)[] tables =
        [
            ("OS/2", os2), ("cmap", cmap), ("glyf", glyf), ("head", head), ("hhea", hhea),
            ("hmtx", hmtx), ("loca", loca), ("maxp", maxp), ("name", name), ("post", post)
        ];

        int dirSize = 12 + tables.Length * 16;
        int totalSize = dirSize;
        foreach ((_, byte[] d) in tables) totalSize += (d.Length + 3) & ~3;

        byte[] ttf = new byte[totalSize];
        BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(ttf.AsSpan(4, 2), (ushort)tables.Length);

        int dataOff = dirSize;
        for (int i = 0; i < tables.Length; i++)
        {
            (string tag, byte[] data) = tables[i];
            int recOff = 12 + i * 16;
            Encoding.ASCII.GetBytes(tag, ttf.AsSpan(recOff, 4));
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 4, 4), ComputeChecksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 8, 4), (uint)dataOff);
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 12, 4), (uint)data.Length);
            Buffer.BlockCopy(data, 0, ttf, dataOff, data.Length);
            dataOff += (data.Length + 3) & ~3;
        }
        return ttf;
    }

    private static uint ComputeChecksum(byte[] data)
    {
        uint sum = 0;
        int i = 0;
        while (i + 4 <= data.Length) { sum += BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i, 4)); i += 4; }
        if (i < data.Length)
        {
            Span<byte> tail = stackalloc byte[4];
            data.AsSpan(i).CopyTo(tail);
            sum += BinaryPrimitives.ReadUInt32BigEndian(tail);
        }
        return sum;
    }
}
