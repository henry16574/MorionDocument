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
/// 驗證 Morion.Document 1.4.0 無損 PDF 文本補丁回寫引擎 (<see cref="MorionDocument.ApplyPdfTextPatches(byte[], IReadOnlyList{PdfTextPatch}, PdfTextPatchOptions?)"/>)
/// 之拉丁／CJK TrueType 子集內嵌與 ToUnicode CMap 往返、向量圖形與 AcroForm 保留、多頁與旋轉座標、
/// 檔案路徑／非同步多載以及異常邊界防禦。
/// </summary>
[TestClass]
public sealed class PdfTextPatchTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_PdfTextPatchTests_Deterministic");
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>
    /// 測試於預設 PDF 1.7 (/Type /XRef + /Type /ObjStm) 套用拉丁文字補丁與背景覆蓋框後，
    /// 能保留原始結構並由 OpenPdf().ExtractAllText() 完整讀回補丁文字。
    /// </summary>
    [TestMethod]
    public void Given_LatinTextPatchWithCover_When_ApplyPdfTextPatches_Then_RoundTripsTextAndPreservesXrefObjStm()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("Original Report").Author("Morion"))
            .AddHeading("Original Draft 2025", 1)
            .AddParagraph("Legacy summary line to override.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(
                PageNumber: 1,
                NormalizedLeft: 0.09,
                NormalizedTop: 0.08,
                NormalizedWidth: 0.65,
                NormalizedHeight: 0.06,
                ReplacementText: "Revised Quarterly Report 2026",
                FontSizePt: 14.0,
                TextColorHex: "#0F6CBD",
                BackgroundColorHex: "#FFF8E1",
                DrawBackgroundCover: true)
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(patchedPdf);
        string rawLatin = Encoding.Latin1.GetString(patchedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsTrue(rawLatin.Contains("/Type /XRef", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Type /ObjStm", StringComparison.Ordinal));
        StringAssert.Contains(extracted, "Revised Quarterly Report 2026", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試以自訂合成 TrueType 字型套用中英混合文字補丁時，能正確內嵌 CIDFontType2 子集、
    /// Identity-H、FontFile2 與 ToUnicode CMap，且 OpenPdf().ExtractAllText() 完整還原中英文字。
    /// </summary>
    [TestMethod]
    public void Given_LatinAndCjkPatchWithCustomTrueTypeFont_When_ApplyPdfTextPatches_Then_EmbedsSubsetWithToUnicodeAndRoundTrips()
    {
        // Arrange
        const string patchedText = "V2 繁體中文修訂版本 2026";
        byte[] syntheticTtf = CreateDeterministicMinimalTtf(CollectUniqueCodePoints(patchedText));
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddHeading("Draft Document", 1)
            .AddParagraph("Original placeholder paragraph.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(
                PageNumber: 1,
                NormalizedLeft: 0.10,
                NormalizedTop: 0.12,
                NormalizedWidth: 0.70,
                NormalizedHeight: 0.06,
                ReplacementText: patchedText,
                FontSizePt: 12.0,
                TextColorHex: "#111111",
                BackgroundColorHex: "#FFFFFF",
                DrawBackgroundCover: true,
                FontFamily: "MorionPatchSans")
        ];
        var options = new PdfTextPatchOptions
        {
            AutoDiscoverSystemCjkFont = false,
            CustomFontFamily = "MorionPatchSans",
            CustomFontBytes = syntheticTtf
        };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(patchedPdf);
        string rawLatin = Encoding.Latin1.GetString(patchedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(rawLatin.Contains("/Subtype /CIDFontType2", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Encoding /Identity-H", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/FontFile2 ", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/ToUnicode ", StringComparison.Ordinal));
        StringAssert.Contains(extracted, "V2", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "繁體中文修訂版本", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "2026", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試透過 FallbackCjkFontPath 指定本機 TrueType 字型檔路徑進行 CJK 補丁回寫，
    /// 能自動載入字型子集並正確讀回中英混合文字。
    /// </summary>
    [TestMethod]
    public void Given_CjkPatchWithFallbackFontPath_When_ApplyPdfTextPatches_Then_EmbedsFallbackFontAndExtractsText()
    {
        // Arrange
        const string cjkText = "Summary 契約條款核定版";
        string fontPath = Path.Combine(_tempDir, "deterministic_cjk_fallback.ttf");
        File.WriteAllBytes(fontPath, CreateDeterministicMinimalTtf(CollectUniqueCodePoints("契約條款核定版")));
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Contract draft text.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.10, 0.10, 0.70, 0.06, cjkText, FontSizePt: 11.5)
        ];
        var options = new PdfTextPatchOptions
        {
            AutoDiscoverSystemCjkFont = false,
            FallbackCjkFontPath = fontPath
        };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        string rawLatin = Encoding.Latin1.GetString(patchedPdf);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(MorionDocument.InspectPdf(patchedPdf).IsValid);
        Assert.IsTrue(rawLatin.Contains("/Subtype /CIDFontType2", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/ToUnicode ", StringComparison.Ordinal));
        StringAssert.Contains(extracted, "Summary", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "契約條款核定版", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試停用系統字型自動探索且未提供外掛字型時，CJK 文字補丁會安全降級至內建 Type0 + ToUnicode CMap 並可完整抽取。
    /// </summary>
    [TestMethod]
    public void Given_CjkPatchWithoutTrueTypeFont_When_ApplyPdfTextPatches_Then_FallsBackToType0ToUnicodeAndExtractsCjk()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Fallback test body.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.10, 0.15, 0.60, 0.06, "中文備援測試 2026")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        string extracted = doc.ExtractAllText();
        Assert.IsTrue(MorionDocument.InspectPdf(patchedPdf).IsValid);
        StringAssert.Contains(extracted, "中文備援測試", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "2026", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試對含向量方框、向量箭頭線段、內嵌 PNG 圖片與互動式 AcroForm 欄位之 PDF 2.0 套用文本補丁後，
    /// 所有原始向量圖形、圖片、/Type /XRef、/Type /ObjStm 與 AcroForm 欄位均 100% 完整保留。
    /// </summary>
    [TestMethod]
    public void Given_Pdf20WithVectorsImagesAndAcroForm_When_ApplyPdfTextPatches_Then_PreservesAllOriginalObjectsAndFields()
    {
        // Arrange
        byte[] samplePng = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithPdfVersion(PdfVersion.Pdf20)
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedBox(48, 48, 220, 42, fillHex: "EBF3FC", borderHex: "0F6CBD", borderWidthPt: 1.0)
                .AddPositionedLine(48, 110, 520, 110, colorHex: "0F6CBD", widthPt: 1.5, endArrow: true)
                .AddPositionedText(56, 58, 200, 24, "Legacy Header", fontSizePt: 12)
                .AddPositionedImage(420, 48, 96, 72, samplePng)
                .AddTextField("ApplicantName", 48, 160, 240, 24, defaultValue: "Alice")
                .AddCheckBox("AgreeTerms", 48, 200, sizePt: 14, isChecked: true))
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.09, 0.065, 0.35, 0.035, "Approved Header", FontSizePt: 12.0, TextColorHex: "#0F6CBD", BackgroundColorHex: "#EBF3FC")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(patchedPdf);
        string rawLatin = Encoding.Latin1.GetString(patchedPdf);
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(patchedPdf);
        Dictionary<string, PdfFormFieldDefinition> fieldMap = fields.ToDictionary(f => f.FullName, StringComparer.Ordinal);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        string extracted = doc.ExtractAllText();

        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        Assert.IsTrue(rawLatin.Contains("/Type /XRef", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Type /ObjStm", StringComparison.Ordinal));
        Assert.AreEqual(2, fields.Count);
        Assert.AreEqual("Alice", fieldMap["ApplicantName"].Value);
        Assert.AreEqual("Yes", fieldMap["AgreeTerms"].Value);
        Assert.IsTrue(doc.GetPage(1).GetImages().Count >= 1);
        Assert.IsTrue(layout.Rectangles.Count >= 2, "Expected original vector box plus painted background cover rect.");
        Assert.IsTrue(layout.Rules.Count >= 1, "Expected original vector line to survive patching.");
        StringAssert.Contains(extracted, "Approved Header", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試在套用文本補丁後接續呼叫 FillPdfForm 進行增量表單填寫，補丁文字與更新後的表單欄位值皆能共存。
    /// </summary>
    [TestMethod]
    public void Given_PatchedPdfWithAcroForm_When_FillingFormAfterPatching_Then_PreservesBothPatchedTextAndNewFieldValue()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(50, 50, 260, 24, "Draft Banner", fontSizePt: 14)
                .AddTextField("CustomerCode", 50, 120, 200, 24, defaultValue: "OLD-001"))
            .ToBytes();
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(
            sourcePdf,
            [new PdfTextPatch(1, 0.08, 0.055, 0.45, 0.035, "Finalized Banner", FontSizePt: 14.0)],
            new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });

        // Act
        byte[] filledPdf = MorionDocument.FillPdfForm(
            patchedPdf,
            new Dictionary<string, string?> { ["CustomerCode"] = "NEW-900" },
            new PdfFormFillOptions { AutoDiscoverSystemFont = false });

        // Assert
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(filledPdf);
        string extracted = MorionDocument.ExtractPdfText(filledPdf);
        Assert.AreEqual(1, fields.Count);
        Assert.AreEqual("NEW-900", fields[0].Value);
        StringAssert.Contains(extracted, "Finalized Banner", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試跨多頁僅對第 1 頁與第 3 頁套用補丁時，第 2 頁內容完全不受影響，目標頁均讀回對應補丁文字。
    /// </summary>
    [TestMethod]
    public void Given_ThreePagePdf_When_PatchingPagesOneAndThree_Then_UpdatesTargetedPagesAndLeavesPageTwoUntouched()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("Page One Original"))
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("Page Two Untouched"))
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("Page Three Original"))
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.08, 0.06, 0.55, 0.05, "Page One Patched"),
            new PdfTextPatch(3, 0.08, 0.06, 0.55, 0.05, "Page Three Patched")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.GetPage(2).ExtractText();
        string p3 = doc.GetPage(3).ExtractText();
        Assert.AreEqual(3, doc.PageCount);
        StringAssert.Contains(p1, "Page One Patched", StringComparison.Ordinal);
        StringAssert.Contains(p2, "Page Two Untouched", StringComparison.Ordinal);
        Assert.IsFalse(p2.Contains("Patched", StringComparison.Ordinal));
        StringAssert.Contains(p3, "Page Three Patched", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試將 DrawBackgroundCover 與 ClipToRect 設為 false 時，不繪製背景遮罩框亦不輸出裁切運算子，但仍正確繪出可選取文字。
    /// </summary>
    [TestMethod]
    public void Given_DrawBackgroundCoverFalseAndClipToRectFalse_When_ApplyPdfTextPatches_Then_OmitsCoverRectAndClipOperators()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Base Content")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(
                PageNumber: 1,
                NormalizedLeft: 0.12,
                NormalizedTop: 0.25,
                NormalizedWidth: 0.50,
                NormalizedHeight: 0.05,
                ReplacementText: "Transparent Overlay Stamp",
                FontSizePt: 11.0,
                TextColorHex: "#D13438",
                BackgroundColorHex: "#FFFFFF",
                DrawBackgroundCover: false)
        ];
        var options = new PdfTextPatchOptions
        {
            AutoDiscoverSystemCjkFont = false,
            ClipToRect = false,
            BackgroundPaddingPt = 0.0
        };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        string overlayStreamText = DecodeOverlayFormStreamText(doc, pageNumber1Based: 1);
        Assert.AreEqual(0, layout.Rectangles.Count, "No background cover rectangle should be painted when DrawBackgroundCover is false.");
        Assert.IsFalse(overlayStreamText.Contains("re W n", StringComparison.Ordinal));
        StringAssert.Contains(doc.ExtractAllText(), "Transparent Overlay Stamp", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試對傳統 ASCII xref 表格式之 PDF 1.7 套用文本補丁時，能以相容之傳統增量 xref + /Prev 寫回並維持結構有效。
    /// </summary>
    [TestMethod]
    public void Given_ClassicXrefPdf_When_ApplyPdfTextPatches_Then_AppendsClassicIncrementalXrefAndExtractsText()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .UseXrefStream(false)
            .AddParagraph("Classic xref paragraph.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.10, 0.10, 0.60, 0.05, "Classic XRef Patched OK", FontFamily: "Courier")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        string rawLatin = Encoding.Latin1.GetString(patchedPdf);
        PdfInspectionReport report = MorionDocument.InspectPdf(patchedPdf);
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(rawLatin.Contains("/Prev ", StringComparison.Ordinal));
        Assert.IsFalse(rawLatin.Contains("/Type /XRef", StringComparison.Ordinal));
        StringAssert.Contains(MorionDocument.ExtractPdfText(patchedPdf), "Classic XRef Patched OK", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試對已順時針旋轉 90 度之頁面套用正規化文本補丁時，能輸出正確 /Matrix 座標變換並讀回補丁文字。
    /// </summary>
    [TestMethod]
    public void Given_RotatedPage90Degrees_When_ApplyPdfTextPatches_Then_AppliesRotationMatrixAndExtractsText()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Rotated base page")
            .ToBytes();
        byte[] rotatedPdf = MorionDocument.RotatePdfPages(basePdf, 90);
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.15, 0.15, 0.45, 0.06, "Rotated Patch 90deg")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(rotatedPdf, patches, options);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patchedPdf);
        Assert.IsTrue(MorionDocument.InspectPdf(patchedPdf).IsValid);
        Assert.AreEqual(90, doc.GetPage(1).RotationDegrees);
        StringAssert.Contains(doc.ExtractAllText(), "Rotated Patch 90deg", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試對 AES-256 加密 PDF 傳入正確密碼套用文本補丁時，能走無損全圖重寫路徑並完整保留 AcroForm 與補丁文字。
    /// </summary>
    [TestMethod]
    public void Given_Aes256EncryptedPdfWithPassword_When_ApplyPdfTextPatches_Then_RewritesLosslesslyWithAcroFormAndPatchedText()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("user-secret", "owner-secret", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(50, 50, 260, 24, "Confidential Draft", fontSizePt: 13)
                .AddTextField("Reviewer", 50, 120, 200, 24, defaultValue: "Bob"))
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.08, 0.055, 0.45, 0.04, "Declassified Release")
        ];
        var options = new PdfTextPatchOptions
        {
            AutoDiscoverSystemCjkFont = false,
            ReadOptions = new PdfReadOptions("user-secret")
        };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(encryptedPdf, patches, options);

        // Assert
        PdfInspectionReport report = MorionDocument.InspectPdf(patchedPdf);
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(patchedPdf);
        string extracted = MorionDocument.ExtractPdfText(patchedPdf);
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(1, fields.Count);
        Assert.AreEqual("Bob", fields[0].Value);
        StringAssert.Contains(extracted, "Declassified Release", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試連續兩次對同一頁套用文本補丁時，能自動分配不衝突之覆蓋層 XObject 名稱且兩次補丁文字皆完整保留。
    /// </summary>
    [TestMethod]
    public void Given_SequentialPatchPasses_When_ApplyPdfTextPatchesTwice_Then_PreservesBothPasses()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Initial Paragraph")
            .ToBytes();
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };
        byte[] firstPass = MorionDocument.ApplyPdfTextPatches(
            sourcePdf,
            [new PdfTextPatch(1, 0.10, 0.15, 0.40, 0.05, "FirstPassToken")],
            options);

        // Act
        byte[] secondPass = MorionDocument.ApplyPdfTextPatches(
            firstPass,
            [new PdfTextPatch(1, 0.10, 0.30, 0.40, 0.05, "SecondPassToken")],
            options);

        // Assert
        string extracted = MorionDocument.ExtractPdfText(secondPass);
        Assert.IsTrue(MorionDocument.InspectPdf(secondPass).IsValid);
        StringAssert.Contains(extracted, "FirstPassToken", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "SecondPassToken", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試直接以 OpenPdf().GetPage(1).GetWords() 取得之正規化座標覆寫舊詞後，
    /// OpenPdf().ExtractAllText() 能乾淨讀回新詞且不再殘留被背景遮罩覆蓋之舊詞。
    /// </summary>
    [TestMethod]
    public void Given_ExactOpenPdfWordNormalizedRect_When_PatchedWithCover_Then_ReplacesCoveredWordWithoutGhostText()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddPositionedText(60, 120, 420, 22, "Invoice ObsoleteAmount Confirmed", fontSizePt: 12))
            .ToBytes();
        using PdfReaderDocument srcDoc = MorionDocument.OpenPdf(sourcePdf);
        PdfReaderPage srcPage = srcDoc.GetPage(1);
        PdfExtractedWord targetWord = srcPage.GetWords().Single(w => w.Text == "ObsoleteAmount");
        double normLeft = (targetWord.BoundingBox.Left - srcPage.CropBox.Left) / srcPage.WidthPt;
        double normTop = (srcPage.CropBox.Top - targetWord.BoundingBox.Top) / srcPage.HeightPt;
        double normWidth = targetWord.BoundingBox.Width / srcPage.WidthPt;
        double normHeight = targetWord.BoundingBox.Height / srcPage.HeightPt;
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, normLeft, normTop, normWidth, normHeight, "UpdatedUSD999", FontSizePt: 11.5)
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        using PdfReaderDocument patchedDoc = MorionDocument.OpenPdf(patchedPdf);
        string extracted = patchedDoc.ExtractAllText();
        StringAssert.Contains(extracted, "Invoice", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "UpdatedUSD999", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "Confirmed", StringComparison.Ordinal);
        Assert.IsFalse(extracted.Contains("ObsoleteAmount", StringComparison.Ordinal), $"Covered word should be occluded. Extracted: '{extracted}'");
    }

    /// <summary>
    /// 測試含明確換行符號與自動折行之多行補丁文字能完整渲染並依序抽取。
    /// </summary>
    [TestMethod]
    public void Given_MultiLineAndWrappedPatchText_When_ApplyPdfTextPatches_Then_ExtractsAllLines()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Base content.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(
                PageNumber: 1,
                NormalizedLeft: 0.10,
                NormalizedTop: 0.20,
                NormalizedWidth: 0.25,
                NormalizedHeight: 0.15,
                ReplacementText: "LineAlpha\nLineBeta GammaDelta EpsilonZeta",
                FontSizePt: 11.0)
            {
                Bold = true,
                Alignment = TextAlignment.Center
            }
        ];
        var options = new PdfTextPatchOptions
        {
            AutoDiscoverSystemCjkFont = false,
            WrapText = true,
            LineHeightMultiplier = 1.25
        };

        // Act
        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, options);

        // Assert
        string extracted = MorionDocument.ExtractPdfText(patchedPdf);
        Assert.IsTrue(MorionDocument.InspectPdf(patchedPdf).IsValid);
        StringAssert.Contains(extracted, "LineAlpha", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "LineBeta", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "EpsilonZeta", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試檔案路徑多載 ApplyPdfTextPatches(inputPath, outputPath, ...) 能自動建立目標目錄並寫出有效補丁 PDF。
    /// </summary>
    [TestMethod]
    public void Given_InputAndOutputFilePaths_When_ApplyPdfTextPatches_Then_WritesValidPatchedPdfFile()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "source.pdf");
        string outputPath = Path.Combine(_tempDir, "nested", "patched.pdf");
        MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Disk source text.")
            .Save(inputPath);
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.10, 0.10, 0.55, 0.05, "Disk File Patched 1.4.0")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        MorionDocument.ApplyPdfTextPatches(inputPath, outputPath, patches, options);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        PdfInspectionReport report = MorionDocument.InspectPdf(outputPath);
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(MorionDocument.ExtractPdfText(outputPath), "Disk File Patched 1.4.0", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試非同步檔案路徑多載 ApplyPdfTextPatchesAsync 能正確執行並產出包含補丁文字之有效 PDF。
    /// </summary>
    [TestMethod]
    public async Task Given_ValidFilePaths_When_ApplyPdfTextPatchesAsync_Then_WritesValidPatchedPdf()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "async_source.pdf");
        string outputPath = Path.Combine(_tempDir, "async_out", "async_patched.pdf");
        MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Async source text.")
            .Save(inputPath);
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.10, 0.10, 0.55, 0.05, "Async Patched Result")
        ];
        var options = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        // Act
        await MorionDocument.ApplyPdfTextPatchesAsync(inputPath, outputPath, patches, options);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        StringAssert.Contains(MorionDocument.ExtractPdfText(outputPath), "Async Patched Result", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試傳入已取消 CancellationToken 呼叫 ApplyPdfTextPatchesAsync 時應立即拋出 TaskCanceledException。
    /// </summary>
    [TestMethod]
    public async Task Given_CancelledToken_When_ApplyPdfTextPatchesAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Cancel check.")
            .ToBytes();
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, 0.10, 0.10, 0.30, 0.05, "Cancelled")];
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = () => MorionDocument.ApplyPdfTextPatchesAsync(sourcePdf, patches, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    /// <summary>
    /// 測試傳入空補丁清單時應回傳來源 PDF 之完整位元組複本且不更動原始陣列。
    /// </summary>
    [TestMethod]
    public void Given_EmptyPatchList_When_ApplyPdfTextPatches_Then_ReturnsIdenticalClonedPdfBytes()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Unchanged content.")
            .ToBytes();

        // Act
        byte[] result = MorionDocument.ApplyPdfTextPatches(sourcePdf, []);

        // Assert
        Assert.AreNotSame(sourcePdf, result);
        CollectionAssert.AreEqual(sourcePdf, result);
    }

    /// <summary>
    /// 測試傳入 null PDF 位元組時應拋出 ArgumentNullException。
    /// </summary>
    [TestMethod]
    public void Given_NullPdfBytes_When_ApplyPdfTextPatches_Then_ThrowsArgumentNullException()
    {
        // Arrange
        byte[] nullBytes = null!;
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, 0.1, 0.1, 0.2, 0.05, "Test")];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(nullBytes, patches);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>
    /// 測試傳入空 PDF 位元組陣列時應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_EmptyPdfBytes_When_ApplyPdfTextPatches_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] emptyBytes = [];
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, 0.1, 0.1, 0.2, 0.05, "Test")];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(emptyBytes, patches);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試傳入 null 補丁清單時應拋出 ArgumentNullException。
    /// </summary>
    [TestMethod]
    public void Given_NullPatchList_When_ApplyPdfTextPatches_Then_ThrowsArgumentNullException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Test").ToBytes();
        IReadOnlyList<PdfTextPatch> nullPatches = null!;

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, nullPatches);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>
    /// 測試頁碼超出 1..PageCount 有效範圍（0、負數或大於總頁數）時應拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(2)]
    public void Given_OutOfRangePageNumber_When_ApplyPdfTextPatches_Then_ThrowsArgumentOutOfRangeException(int invalidPage)
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Single page").ToBytes();
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(invalidPage, 0.1, 0.1, 0.3, 0.05, "Invalid")];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, patches);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試正規化座標或寬高超出合法範圍（負值、大於 1、寬高小於等於 0 或 NaN）時應拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    [DataRow(-0.05, 0.10, 0.30, 0.05)]
    [DataRow(0.10, 1.05, 0.30, 0.05)]
    [DataRow(0.10, 0.10, 0.00, 0.05)]
    [DataRow(0.10, 0.10, 0.30, -0.02)]
    [DataRow(double.NaN, 0.10, 0.30, 0.05)]
    public void Given_InvalidNormalizedBounds_When_ApplyPdfTextPatches_Then_ThrowsArgumentOutOfRangeException(
        double left, double top, double width, double height)
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Bounds test").ToBytes();
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, left, top, width, height, "BadBounds")];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, patches);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試字體大小小於或等於 0 時應拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    [DataRow(0.0)]
    [DataRow(-10.0)]
    public void Given_NonPositiveFontSize_When_ApplyPdfTextPatches_Then_ThrowsArgumentOutOfRangeException(double invalidFontSize)
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Font size test").ToBytes();
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, 0.1, 0.1, 0.3, 0.05, "BadFontSize", FontSizePt: invalidFontSize)];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, patches);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試傳入格式錯誤之十六進位色碼時應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_InvalidColorHex_When_ApplyPdfTextPatches_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Color test").ToBytes();
        IReadOnlyList<PdfTextPatch> patches =
        [
            new PdfTextPatch(1, 0.1, 0.1, 0.3, 0.05, "BadColor", TextColorHex: "#NOTHEX")
        ];

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, patches);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試 PdfTextPatchOptions 傳入負值留白參數時應拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    public void Given_NegativeBackgroundPadding_When_ApplyPdfTextPatches_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Option test").ToBytes();
        IReadOnlyList<PdfTextPatch> patches = [new PdfTextPatch(1, 0.1, 0.1, 0.3, 0.05, "PaddingCheck")];
        var invalidOptions = new PdfTextPatchOptions { BackgroundPaddingPt = -1.5 };

        // Act
        Action act = () => MorionDocument.ApplyPdfTextPatches(sourcePdf, patches, invalidOptions);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    private static string DecodeOverlayFormStreamText(PdfReaderDocument doc, int pageNumber1Based)
    {
        PdfReaderPage page = doc.GetPage(pageNumber1Based);
        if (page.EffectiveResources.TryGet("XObject", out PdfObject? rawXo) &&
            doc.ResolveDict(rawXo) is { } xoDict &&
            xoDict.TryGet("MorionPatch1", out PdfObject? rawForm) &&
            doc.ResolveStream(rawForm) is { } formStream)
        {
            return Encoding.Latin1.GetString(doc.GetStreamBytes(formStream));
        }

        return string.Empty;
    }

    private static int[] CollectUniqueCodePoints(string text)
    {
        var set = new SortedSet<int>();
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value >= 0x20) set.Add(rune.Value);
        }
        return [.. set];
    }

    private static byte[] CreateDeterministicMinimalTtf(int[] codePoints)
    {
        int[] sorted = [.. codePoints.Distinct().OrderBy(x => x)];
        int numGlyphs = 1 + sorted.Length;

        byte[] simpleGlyph = new byte[12];
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(simpleGlyph.AsSpan(4, 2), 0);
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
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36, 2), 0);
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

        byte[] psNameBytes = Encoding.BigEndianUnicode.GetBytes("MorionPatchTestFont");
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
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 4, 4), ComputeTableChecksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 8, 4), (uint)dataOff);
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 12, 4), (uint)data.Length);
            Buffer.BlockCopy(data, 0, ttf, dataOff, data.Length);
            dataOff += (data.Length + 3) & ~3;
        }

        return ttf;
    }

    private static uint ComputeTableChecksum(byte[] data)
    {
        uint sum = 0;
        int i = 0;
        while (i + 4 <= data.Length)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i, 4));
            i += 4;
        }
        if (i < data.Length)
        {
            Span<byte> tail = stackalloc byte[4];
            data.AsSpan(i).CopyTo(tail);
            sum += BinaryPrimitives.ReadUInt32BigEndian(tail);
        }
        return sum;
    }
}
