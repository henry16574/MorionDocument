using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed partial class PdfComposableLayoutAndAdvancedTests
{
    /// <summary>
    /// 測試 QuestPDF 風格可組合版面（Column、Row、Grid、Layers、Padding、Border、Background、CornerRadius、Align、Image、Chart、Table）能正確輸出有效 PDF 並完整保留文字與圖形。
    /// </summary>
    [TestMethod]
    public void Given_ComposableRowColumnGridAndLayers_When_Built_Then_ProducesValidMultiElementPdfWithExactText()
    {
        // Arrange
        byte[] samplePng = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("Composable Layout Showcase").Author("Morion"))
            .Compose(root => root.Padding(8).Column(col =>
            {
                col.Item().Layers(layers =>
                {
                    layers.Layer().Background("EBF3FC").CornerRadius(8).MinHeight(46);
                    layers.PrimaryLayer().Padding(10).AlignCenter().Text("Executive Banner").Bold().FontSize(16).Color("0F6CBD");
                });

                col.Item().Row(row =>
                {
                    row.ConstantItem(110).Background("F5F5F5").Border(1, "D1D1D1").Padding(6).Text("Fixed Left");
                    row.RelativeItem(2).Padding(6).Text("Weighted Middle Column");
                    row.RelativeItem(1).AlignRight().Padding(6).Text("Right Weight");
                }, spacingPt: 8);

                col.Item().Grid(3, grid =>
                {
                    grid.Item().Background("FFFFFF").Border(0.75, "E0E0E0").CornerRadius(4).Padding(6).Text("Card Alpha");
                    grid.Item().Background("FFFFFF").Border(0.75, "E0E0E0").CornerRadius(4).Padding(6).Text("Card Beta");
                    grid.Item().Background("FFFFFF").Border(0.75, "E0E0E0").CornerRadius(4).Padding(6).Text("Card Gamma");
                }, spacingPt: 6);

                col.Item().MaxWidth(320).AlignLeft().Image(samplePng, 80, 60);
                col.Item().Table(t => t.AddHeaderRow("KPI", "Value").AddRow("Uptime", "99.98%"));
                col.Item().Chart(c => c.Type(ChartType.Column).Title("Velocity").Categories("Q1", "Q2").AddSeries("Pts", [40, 65]), 360, 140);
            }, spacingPt: 10));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(1, report.PageCount);
        Assert.IsTrue(report.ImageCount >= 1);
        StringAssert.Contains(text, "Executive Banner", StringComparison.Ordinal);
        StringAssert.Contains(text, "Fixed Left", StringComparison.Ordinal);
        StringAssert.Contains(text, "Card Alpha", StringComparison.Ordinal);
        StringAssert.Contains(text, "Card Gamma", StringComparison.Ordinal);
        StringAssert.Contains(text, "99.98%", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 KeepTogether 分頁守衛在剩餘高度不足時，會將整個區塊完整移至下一頁而不割裂標題與內文。
    /// </summary>
    [TestMethod]
    public void Given_KeepTogetherCardExceedingRemainingHeight_When_Paginated_Then_MovesEntireCardIntactToNextPage()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(new PdfPageSize(500, 300))
            .WithMargins(30)
            .Compose(root => root.Column(col =>
            {
                col.Item().MinHeight(150).Text("PageOneFiller");
                col.Item().KeepTogether(card => card
                    .Background("FAFAFA")
                    .Border(1, "D1D1D1")
                    .Padding(10)
                    .Column(inner =>
                    {
                        inner.Item().Text("AtomicCardTitle").Bold().FontSize(14);
                        inner.Item().MinHeight(95).Text("AtomicCardBody");
                    }, spacingPt: 6));
            }, spacingPt: 8));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string page1Text = doc.GetPage(1).ExtractText();
        string page2Text = doc.PageCount >= 2 ? doc.GetPage(2).ExtractText() : string.Empty;

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(page1Text, "PageOneFiller", StringComparison.Ordinal);
        Assert.IsFalse(page1Text.Contains("AtomicCardTitle", StringComparison.Ordinal), "KeepTogether card title must not orphan on page 1.");
        StringAssert.Contains(page2Text, "AtomicCardTitle", StringComparison.Ordinal);
        StringAssert.Contains(page2Text, "AtomicCardBody", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 EnsureSpace 分頁守衛於剩餘高度低於門檻時強制換頁再渲染子節點。
    /// </summary>
    [TestMethod]
    public void Given_EnsureSpaceGuardExceedingRemainingHeight_When_Paginated_Then_BreaksToNextPageBeforeChild()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(new PdfPageSize(500, 300))
            .WithMargins(30)
            .Compose(root => root.Column(col =>
            {
                col.Item().MinHeight(140).Text("FirstSection");
                col.Item().EnsureSpace(160, next => next.Text("GuardedSectionHeading").Bold());
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.PageCount >= 2 ? doc.GetPage(2).ExtractText() : string.Empty;

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(p1, "FirstSection", StringComparison.Ordinal);
        Assert.IsFalse(p1.Contains("GuardedSectionHeading", StringComparison.Ordinal));
        StringAssert.Contains(p2, "GuardedSectionHeading", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 ShowOnce 在多頁重複頁首中僅會於第一頁輸出，第二頁不再重複顯示。
    /// </summary>
    [TestMethod]
    public void Given_ShowOnceInsideRepeatingHeader_When_RenderedAcrossPages_Then_AppearsOnlyOnFirstPage()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithHeader(h => h.Column(col =>
            {
                col.Item().ShowOnce(once => once.Text("FirstPageOnlyBanner").Bold());
                col.Item().Text("EveryPageHeader");
            }))
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("BodyOne");
                col.Item().PageBreak();
                col.Item().Text("BodyTwo");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(p1, "FirstPageOnlyBanner", StringComparison.Ordinal);
        StringAssert.Contains(p1, "EveryPageHeader", StringComparison.Ordinal);
        Assert.IsFalse(p2.Contains("FirstPageOnlyBanner", StringComparison.Ordinal));
        StringAssert.Contains(p2, "EveryPageHeader", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試可組合頁首與頁尾支援 firstPageDifferent 差異設定，並動態替換 {PageNumber} 與 {TotalPages} 頁碼標記。
    /// </summary>
    [TestMethod]
    public void Given_ComposableHeaderAndFooterWithFirstPageDifferentAndPageTokens_When_Built_Then_ResolvesPageNumberAndTotalPages()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithHeader(
                configure: h => h.AlignRight().Text("RunningHeader {PageNumber}/{TotalPages}"),
                firstPageDifferent: true,
                firstPageConfigure: h => h.AlignCenter().Text("CoverHeader"))
            .WithFooter(f => f.AlignCenter().Text("Page {PageNumber} of {TotalPages}"))
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("IntroContent");
                col.Item().PageBreak();
                col.Item().Text("SecondPageContent");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(p1, "CoverHeader", StringComparison.Ordinal);
        Assert.IsFalse(p1.Contains("RunningHeader", StringComparison.Ordinal));
        StringAssert.Contains(p1, "Page 1 of 2", StringComparison.Ordinal);
        StringAssert.Contains(p2, "RunningHeader 2/2", StringComparison.Ordinal);
        StringAssert.Contains(p2, "Page 2 of 2", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試多字型家族註冊（獨立 TrueType 子集化）與行內富文字樣式（粗體、斜體、色碼、底色、底線、外部 /URI 與內部 /GoTo 超連結）。
    /// </summary>
    [TestMethod]
    public void Given_MultipleRegisteredFontsAndRichSpansWithHyperlinks_When_Built_Then_SubsetsIndependentlyAndEmitsLinkAnnots()
    {
        // Arrange
        byte[] fontAlpha = BuildSyntheticTtf("BrandAlpha", ['A', 'B', 'C', ' ']);
        byte[] fontBeta = BuildSyntheticTtf("BrandBeta", ['X', 'Y', 'Z', ' ']);

        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .UseObjectStreams(false)
            .RegisterFont("BrandAlpha", fontAlpha, bold: false, italic: false)
            .RegisterFont("BrandBeta", fontBeta, bold: true, italic: false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("ABC ").FontFamily("BrandAlpha").FontSize(12);
                    t.Span("XYZ ").FontFamily("BrandBeta").Bold().FontSize(13).Color("D13438").BackgroundColor("FFF4CE");
                    t.Span("ItalicNote ").Italic().Underline();
                    t.Span("DocsLink ").Hyperlink("https://morion.example/pdf");
                    t.Span("JumpP2").InternalLink(2);
                });
                col.Item().PageBreak();
                col.Item().Text("TargetPageTwo");
            }))
            .AddLinkAnnotation(2, new PdfRect(50, 700, 200, 720), "https://morion.example/explicit")
            .AddInternalLinkAnnotation(2, new PdfRect(50, 670, 200, 690), targetPage1Based: 1);

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string raw = Encoding.Latin1.GetString(pdfBytes);
        string extracted = MorionDocument.ExtractPdfText(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(raw, "/FC1 ", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/FC2 ", StringComparison.Ordinal);
        StringAssert.Contains(raw, "+BrandAlpha", StringComparison.Ordinal);
        StringAssert.Contains(raw, "+BrandBeta", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/BaseFont /Helvetica-Oblique", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/Subtype /Link", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/S /URI /URI (https://morion.example/pdf)", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/S /URI /URI (https://morion.example/explicit)", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/S /GoTo /D [", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "ABC", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "XYZ", StringComparison.Ordinal);
        StringAssert.Contains(extracted, "DocsLink", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試純託管 SVG 向量渲染器將 rect、circle、ellipse、line、polyline、polygon 與 path (M/L/H/V/C/Q/Z) 直接輸出至 PDF 內容串流。
    /// </summary>
    [TestMethod]
    public void Given_InlineSvgVectorElements_When_RenderedIntoPdf_Then_EmitsNativePdfVectorOperators()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 80">
              <g transform="translate(4,4)">
                <rect x="2" y="2" width="30" height="20" rx="4" fill="#0F6CBD" stroke="navy" stroke-width="1"/>
                <circle cx="55" cy="15" r="10" fill="teal"/>
                <ellipse cx="90" cy="15" rx="14" ry="8" fill="none" stroke="#D13438" stroke-width="1.5"/>
                <line x1="2" y1="32" x2="110" y2="32" stroke="gray" stroke-width="1"/>
                <polyline points="5,45 25,38 45,48" fill="none" stroke="green" stroke-width="1.2"/>
                <polygon points="60,38 75,55 50,55" fill="orange"/>
                <path d="M85 40 L100 40 H110 V52 C110 62 98 68 90 65 Q80 62 85 40 Z" fill="#107C10" stroke="#000000"/>
              </g>
            </svg>
            """;

        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("VectorSvgHeader");
                col.Item().Svg(svg, 240, 160);
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        PdfStream contentStream = (PdfStream)doc.Resolve(doc.GetPage(1).PageDict.GetRef("Contents"))!;
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(contentStream));

        // Assert
        Assert.AreEqual(1, doc.PageCount);
        StringAssert.Contains(ops, " re W n", StringComparison.Ordinal);
        StringAssert.Contains(ops, " c ", StringComparison.Ordinal);
        StringAssert.Contains(ops, " h ", StringComparison.Ordinal);
        StringAssert.Contains(ops, " S Q", StringComparison.Ordinal);
        StringAssert.Contains(ops, " B Q", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 MorionDocument.MergePdf 能無損合併多個 PDF 文件，保留所有頁面數量與完整文字內容。
    /// </summary>
    [TestMethod]
    public void Given_TwoPdfDocuments_When_Merged_Then_CombinesAllPagesAndPreservesText()
    {
        // Arrange
        byte[] pdfA = CreateSimplePdf("DocAlphaPage1", "DocAlphaPage2");
        byte[] pdfB = CreateSimplePdf("DocBetaPage1");

        // Act
        byte[] merged = MorionDocument.MergePdf(pdfA, pdfB);
        PdfInspectionReport report = MorionDocument.InspectPdf(merged);
        string text = MorionDocument.ExtractPdfText(merged);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(3, report.PageCount);
        StringAssert.Contains(text, "DocAlphaPage1", StringComparison.Ordinal);
        StringAssert.Contains(text, "DocAlphaPage2", StringComparison.Ordinal);
        StringAssert.Contains(text, "DocBetaPage1", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 MorionDocument.SplitPdf 能將多頁 PDF 拆分為各自獨立且有效的單頁 PDF。
    /// </summary>
    [TestMethod]
    public void Given_ThreePagePdf_When_SplitIntoSinglePages_Then_ReturnsThreeStandaloneValidPdfs()
    {
        // Arrange
        byte[] source = CreateSimplePdf("SplitFirst", "SplitSecond", "SplitThird");

        // Act
        IReadOnlyList<byte[]> parts = MorionDocument.SplitPdf(source);

        // Assert
        Assert.AreEqual(3, parts.Count);
        Assert.AreEqual(1, MorionDocument.InspectPdf(parts[0]).PageCount);
        StringAssert.Contains(MorionDocument.ExtractPdfText(parts[0]), "SplitFirst", StringComparison.Ordinal);
        StringAssert.Contains(MorionDocument.ExtractPdfText(parts[1]), "SplitSecond", StringComparison.Ordinal);
        StringAssert.Contains(MorionDocument.ExtractPdfText(parts[2]), "SplitThird", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 MorionDocument.ExtractPdfPages 能依呼叫端指定之任意頁碼順序擷取頁面。
    /// </summary>
    [TestMethod]
    public void Given_ThreePagePdf_When_ExtractingPagesInReverseOrder_Then_PreservesRequestedOrder()
    {
        // Arrange
        byte[] source = CreateSimplePdf("PageOneMarker", "PageTwoMarker", "PageThreeMarker");

        // Act
        byte[] extracted = MorionDocument.ExtractPdfPages(source, 3, 1);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(extracted);

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(doc.GetPage(1).ExtractText(), "PageThreeMarker", StringComparison.Ordinal);
        StringAssert.Contains(doc.GetPage(2).ExtractText(), "PageOneMarker", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 MorionDocument.RotatePdfPages 僅旋轉指定頁碼，其餘頁面維持原始方向。
    /// </summary>
    [TestMethod]
    public void Given_TwoPagePdf_When_RotatingSecondPageBy90Degrees_Then_OnlySecondPageIsRotated()
    {
        // Arrange
        byte[] source = CreateSimplePdf("UprightPage", "RotatedPage");

        // Act
        byte[] rotated = MorionDocument.RotatePdfPages(source, 90, 2);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(rotated);

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        Assert.AreEqual(0, doc.GetPage(1).RotationDegrees);
        Assert.AreEqual(90, doc.GetPage(2).RotationDegrees);
        Assert.IsTrue(doc.GetPage(2).WidthPt > doc.GetPage(2).HeightPt);
    }

    /// <summary>
    /// 測試傳入非 90 度倍數之旋轉角度給 RotatePdfPages 時應拋出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidRotationAngle_When_RotatingPdfPages_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] source = CreateSimplePdf("Sample");

        // Act
        Action act = () => MorionDocument.RotatePdfPages(source, 45);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試寫入階段 AES-256 (V=5, R=6) 加密後能透過使用者與擁有者密碼正常解密還原標題與內容。
    /// </summary>
    [TestMethod]
    public void Given_Aes256EncryptedPdf_When_OpenedWithUserAndOwnerPasswords_Then_DecryptsMetadataAndText()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("Secret AES256 Report").Author("SecurityTeam"))
            .WithEncryption("user-secret-256", "owner-secret-256", PdfPermissions.PrintHighRes | PdfPermissions.CopyContent, PdfEncryptionAlgorithm.Aes256)
            .AddHeading("Classified Payload", 1)
            .AddParagraph("Encrypted round-trip verification text.")
            .ToBytes();

        // Act
        using PdfReaderDocument userDoc = MorionDocument.OpenPdf(encryptedPdf, new PdfReadOptions("user-secret-256"));
        using PdfReaderDocument ownerDoc = MorionDocument.OpenPdf(encryptedPdf, new PdfReadOptions("owner-secret-256"));
        string userText = userDoc.ExtractAllText();
        string ownerText = ownerDoc.ExtractAllText();

        // Assert
        Assert.IsTrue(userDoc.IsEncrypted);
        Assert.AreEqual("Secret AES256 Report", userDoc.Metadata.Title);
        StringAssert.Contains(userText, "Classified Payload", StringComparison.Ordinal);
        StringAssert.Contains(userText, "Encrypted round-trip verification text.", StringComparison.Ordinal);
        StringAssert.Contains(ownerText, "Classified Payload", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試寫入階段 AES-128 (V=4, R=4) 加密搭配傳統 xref 表能正確以密碼解密還原內容。
    /// </summary>
    [TestMethod]
    public void Given_Aes128EncryptedPdf_When_OpenedWithPassword_Then_DecryptsCleanly()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .UseXrefStream(false)
            .WithMetadata(m => m.Title("AES128 Vault"))
            .WithEncryption("pass128", "owner128", PdfPermissions.All, PdfEncryptionAlgorithm.Aes128)
            .AddParagraph("AES-128-CBC round-trip body.")
            .ToBytes();

        // Act
        using PdfReaderDocument doc = MorionDocument.OpenPdf(encryptedPdf, new PdfReadOptions("pass128"));
        string text = doc.ExtractAllText();

        // Assert
        Assert.IsTrue(doc.IsEncrypted);
        Assert.AreEqual("AES128 Vault", doc.Metadata.Title);
        StringAssert.Contains(text, "AES-128-CBC round-trip body.", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試使用錯誤密碼開啟已加密 PDF 時應拋出 PdfEncryptionException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_Aes256EncryptedPdf_When_OpenedWithWrongPassword_Then_ThrowsPdfEncryptionException()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithEncryption("correct-pass", "owner-pass", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddParagraph("Protected text")
            .ToBytes();

        // Act
        Action act = () => MorionDocument.OpenPdf(encryptedPdf, new PdfReadOptions("wrong-pass"));

        // Assert
        Assert.ThrowsException<PdfEncryptionException>(act);
    }

    /// <summary>
    /// 測試自動標題書籤與手動書籤會在 /Catalog 輸出階層式 /Outlines 樹並設定 /PageMode /UseOutlines。
    /// </summary>
    [TestMethod]
    public void Given_AutoAndExplicitBookmarks_When_Built_Then_EmitsValidOutlinesTreeInCatalog()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .UseObjectStreams(false)
            .WithAutoBookmarksFromHeadings(true)
            .AddHeading("Chapter 1 Overview", 1)
            .AddHeading("Section 1.1 Details", 2)
            .AddPageBreak()
            .AddHeading("Chapter 2 Results", 1)
            .AddBookmark("Appendix Notes", page1Based: 2, level: 2);

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string raw = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(raw, "/Outlines ", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/PageMode /UseOutlines", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/Type /Outlines", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/Title (Chapter 1 Overview)", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/Title (Section 1.1 Details)", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/Title (Appendix Notes)", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試啟用 PDF/A-2b 合規輔助時，輸出含 pdfaid:part=2、pdfaid:conformance=B 的 XMP Metadata 及含有效 ICC 檔頭之 sRGB /OutputIntents。
    /// </summary>
    [TestMethod]
    public void Given_PdfA2bConformanceEnabled_When_Built_Then_EmitsPdfAidXmpAndSrgbOutputIntent()
    {
        // Arrange
        byte[] synthFont = BuildSyntheticTtf("PdfAEmbedded", ['P', 'D', 'F', 'A', ' ']);
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .UseObjectStreams(false)
            .WithEmbeddedFont(synthFont)
            .WithPdfAConformance(true)
            .WithMetadata(m => m.Title("Archival Invoice"))
            .AddParagraph("PDFA Archival Document");

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string raw = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);
        byte[] icc = PdfA2bConformanceHelper.BuildCompactSrgbIccProfile();

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        StringAssert.Contains(raw, "<pdfaid:part>2</pdfaid:part>", StringComparison.Ordinal);
        StringAssert.Contains(raw, "<pdfaid:conformance>B</pdfaid:conformance>", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/OutputIntents [", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/S /GTS_PDFA1", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/OutputConditionIdentifier (sRGB IEC61966-2.1)", StringComparison.Ordinal);
        StringAssert.Contains(raw, "/DestOutputProfile ", StringComparison.Ordinal);
        Assert.AreEqual("acsp", Encoding.ASCII.GetString(icc, 36, 4));
    }

    /// <summary>
    /// 測試分離式 PKCS#7 / PAdES 數位簽章管線能產出精確 /ByteRange、將正確待簽位元組傳給回呼並以十六進位寫入 /Contents。
    /// </summary>
    [TestMethod]
    public void Given_ValidPdf_When_PreparedAndSignedWithDetachedCallback_Then_ComputesExactByteRangeAndEmbedsCmsBytes()
    {
        // Arrange
        byte[] sourcePdf = CreateSimplePdf("Contract Agreement 2026");
        byte[] fixedKey = Encoding.UTF8.GetBytes("Morion-Deterministic-Test-Signing-Key");
        byte[]? capturedSignedPayload = null;
        byte[]? returnedMac = null;

        var sigOptions = new PdfDigitalSignatureOptions
        {
            FieldName = "ApprovalSig",
            SignerName = "Morion Signer",
            Reason = "Release Approval",
            Location = "Taipei",
            SigningTimeUtc = new DateTime(2026, 6, 1, 8, 30, 0, DateTimeKind.Utc),
            SignatureReserveBytes = 256
        };

        // Act
        byte[] signedPdf = MorionDocument.PrepareAndSignPdf(sourcePdf, sigOptions, payload =>
        {
            capturedSignedPayload = payload;
            returnedMac = HMACSHA256.HashData(fixedKey, payload);
            return returnedMac;
        });
        IReadOnlyList<PdfDigitalSignatureInfo> sigs = MorionDocument.ReadPdfSignatures(signedPdf);
        PdfInspectionReport report = MorionDocument.InspectPdf(signedPdf);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(1, sigs.Count);
        PdfDigitalSignatureInfo info = sigs[0];
        Assert.AreEqual("ApprovalSig", info.FieldName);
        Assert.AreEqual("Adobe.PPKLite", info.Filter);
        Assert.AreEqual("adbe.pkcs7.detached", info.SubFilter);
        Assert.AreEqual("Morion Signer", info.SignerName);
        Assert.AreEqual("Release Approval", info.Reason);
        Assert.AreEqual(4, info.ByteRange.Count);
        Assert.AreEqual(0L, info.ByteRange[0]);
        Assert.AreEqual((long)signedPdf.Length, info.ByteRange[2] + info.ByteRange[3]);
        Assert.IsNotNull(capturedSignedPayload);
        Assert.IsNotNull(returnedMac);
        CollectionAssert.AreEqual(capturedSignedPayload, info.SignedRangeBytes);
        CollectionAssert.AreEqual(returnedMac, info.SignatureContentsBytes[..returnedMac.Length]);
    }

    /// <summary>
    /// 測試簽章回呼回傳之 CMS 位元組超出 SignatureReserveBytes 容量時應拋出 InvalidOperationException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_SignaturePayloadExceedingReserveBytes_When_PrepareAndSignPdf_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] sourcePdf = CreateSimplePdf("Overflow Test");
        var sigOptions = new PdfDigitalSignatureOptions { SignatureReserveBytes = 64 };

        // Act
        Action act = () => MorionDocument.PrepareAndSignPdf(sourcePdf, sigOptions, _ => new byte[128]);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試 Word 檔案含水平合併 (w:gridSpan)、垂直合併 (w:vMerge)、多頁重複表頭 (w:tblHeader) 與頁首頁尾轉 PDF 時完整保留結構並跨頁重複表頭。
    /// </summary>
    [TestMethod]
    public void Given_WordDocxWithGridSpanVMergeRepeatingHeaderAndHeaderFooter_When_ConvertedToPdf_Then_RepeatsHeaderAndPreservesMergedCells()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithHeader("WordHeaderTag")
            .WithFooter("WordFooterTag")
            .AddHeading("Quarterly Table", 1)
            .AddTable(tbl =>
            {
                tbl.AddHeaderRow("Category", "Metric", "Notes");
                tbl.AddRow(r => r.AddCell("MergedBanner", c => c.ColSpan(3).Bold()));
                tbl.AddRow(r =>
                {
                    r.AddCell("VerticalGroup", c => c.RowSpan(2));
                    r.AddCell("AlphaMetric");
                    r.AddCell("FirstNote");
                });
                tbl.AddRow(r =>
                {
                    r.AddCell("BetaMetric");
                    r.AddCell("SecondNote");
                });
                for (int i = 1; i <= 40; i++)
                {
                    tbl.AddRow(string.Create(CultureInfo.InvariantCulture, $"Cat-{i:D2}"), (i * 10).ToString(CultureInfo.InvariantCulture), "OK");
                }
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string page1Text = doc.GetPage(1).ExtractText();
        string page2Text = doc.PageCount >= 2 ? doc.GetPage(2).ExtractText() : string.Empty;

        // Assert
        Assert.IsTrue(doc.PageCount >= 2, string.Create(CultureInfo.InvariantCulture, $"Expected >= 2 pages, got {doc.PageCount}."));
        StringAssert.Contains(page1Text, "WordHeaderTag", StringComparison.Ordinal);
        StringAssert.Contains(page1Text, "MergedBanner", StringComparison.Ordinal);
        StringAssert.Contains(page1Text, "VerticalGroup", StringComparison.Ordinal);
        StringAssert.Contains(page1Text, "Category", StringComparison.Ordinal);
        StringAssert.Contains(page2Text, "Category", StringComparison.Ordinal);
        StringAssert.Contains(page2Text, "Metric", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 PowerPoint 簡報含遞迴群組形狀 (&lt;p:grpSp&gt; 與 a:chOff/a:chExt 縮放座標轉換) 及主題色 (&lt;a:schemeClr&gt;) 轉 PDF 時正確轉換座標並保留群組內文字。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithGroupShapesAndSchemeColors_When_ConvertedToPdf_Then_ResolvesGroupTransformAndExtractsChildText()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Grouped Deck"))
            .ToBytes();
        byte[] pptxWithGroup = InjectGroupShapeIntoSlide1(basePptx);

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(pptxWithGroup);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        IReadOnlyList<PdfExtractedWord> words = doc.GetPage(1).GetWords();
        PdfExtractedWord? groupedWord = words.FirstOrDefault(w => w.Text.Contains("GroupedMetric", StringComparison.Ordinal));

        // Assert
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsNotNull(groupedWord, "Text inside <p:grpSp> must be exported to PDF.");
        // Group off=(1270000,1270000) -> (100pt,100pt), ext=(5080000,2540000) -> (400pt,200pt)
        // chOff=(0,0), chExt=(2540000,1270000) -> 2x scale; child off=(127000,127000)=(10pt,10pt) => mapped X ~ 120pt
        Assert.IsTrue(groupedWord.BoundingBox.Left >= 115.0 && groupedWord.BoundingBox.Left <= 180.0,
            string.Create(CultureInfo.InvariantCulture, $"Unexpected transformed X coordinate: {groupedWord.BoundingBox.Left}"));
    }

    /// <summary>
    /// 測試 Excel 活頁簿含條件格式（DataBar、ColorScale、CellIs）與橫向列印設定轉 PDF 時套用橫向頁面並繪製資料橫條與色階指示。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithConditionalFormattingAndLandscapeSetup_When_ConvertedToPdf_Then_HonorsLandscapeAndRendersIndicators()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Metrics", s => s
                .PageSetup(ps => ps.Landscape().FitToWidth(1, 1))
                .ColumnWidths(18, 12, 16)
                .AddHeaderRow("Team", "Score", "Progress")
                .AddRow("Alpha", 95, 80)
                .AddRow("Beta", 42, 35)
                .AddConditionalFormatting("B2:B3", cf => cf
                    .ColorScale2("FDE7E9", "DFF6DD")
                    .WhenCellValue(ConditionalOperator.GreaterThan, "80", fillHex: "DFF6DD", fontColorHex: "107C10", bold: true))
                .AddConditionalFormatting("C2:C3", cf => cf.DataBar("0F6CBD")))
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(xlsx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        PdfReaderPage page1 = doc.GetPage(1);
        string text = page1.ExtractText();
        PdfStream contentStm = (PdfStream)doc.Resolve(page1.PageDict.GetRef("Contents"))!;
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(contentStm));

        // Assert
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsTrue(page1.WidthPt > page1.HeightPt, "Landscape pageSetup must produce a landscape PDF page.");
        StringAssert.Contains(text, "Alpha", StringComparison.Ordinal);
        StringAssert.Contains(text, "95", StringComparison.Ordinal);
        StringAssert.Contains(ops, "/GS2 gs", StringComparison.Ordinal); // 0.32 opacity ExtGState emitted for DataBar
    }

    private static byte[] CreateSimplePdf(params ReadOnlySpan<string> pageTexts)
    {
        PdfDocumentBuilder b = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false);
        for (int i = 0; i < pageTexts.Length; i++)
        {
            if (i > 0) b.AddPageBreak();
            b.AddParagraph(pageTexts[i]);
        }
        return b.ToBytes();
    }

    private static byte[] InjectGroupShapeIntoSlide1(byte[] pptxBytes)
    {
        XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";

        using var inMs = new MemoryStream(pptxBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read, leaveOpen: true))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                ZipArchiveEntry dest = outZip.CreateEntry(entry.FullName);
                using Stream srcStream = entry.Open();
                using Stream dstStream = dest.Open();
                if (string.Equals(entry.FullName, "ppt/slides/slide1.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument sldDoc = XDocument.Load(srcStream);
                    XElement spTree = sldDoc.Descendants(p + "spTree").First();
                    spTree.Add(new XElement(p + "grpSp",
                        new XElement(p + "nvGrpSpPr",
                            new XElement(p + "cNvPr", new XAttribute("id", "900"), new XAttribute("name", "CardGroup")),
                            new XElement(p + "cNvGrpSpPr"),
                            new XElement(p + "nvPr")),
                        new XElement(p + "grpSpPr",
                            new XElement(a + "xfrm",
                                new XElement(a + "off", new XAttribute("x", "1270000"), new XAttribute("y", "1270000")),
                                new XElement(a + "ext", new XAttribute("cx", "5080000"), new XAttribute("cy", "2540000")),
                                new XElement(a + "chOff", new XAttribute("x", "0"), new XAttribute("y", "0")),
                                new XElement(a + "chExt", new XAttribute("cx", "2540000"), new XAttribute("cy", "1270000")))),
                        new XElement(p + "sp",
                            new XElement(p + "nvSpPr",
                                new XElement(p + "cNvPr", new XAttribute("id", "901"), new XAttribute("name", "GroupChild")),
                                new XElement(p + "cNvSpPr"),
                                new XElement(p + "nvPr")),
                            new XElement(p + "spPr",
                                new XElement(a + "xfrm",
                                    new XElement(a + "off", new XAttribute("x", "127000"), new XAttribute("y", "127000")),
                                    new XElement(a + "ext", new XAttribute("cx", "1905000"), new XAttribute("cy", "635000"))),
                                new XElement(a + "prstGeom", new XAttribute("prst", "roundRect"), new XElement(a + "avLst")),
                                new XElement(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", "accent1")))),
                            new XElement(p + "txBody",
                                new XElement(a + "bodyPr"),
                                new XElement(a + "lstStyle"),
                                new XElement(a + "p",
                                    new XElement(a + "r",
                                        new XElement(a + "rPr", new XAttribute("sz", "1400"), new XAttribute("b", "1"),
                                            new XElement(a + "solidFill", new XElement(a + "schemeClr", new XAttribute("val", "lt1")))),
                                        new XElement(a + "t", "GroupedMetric")))))));
                    sldDoc.Save(dstStream);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }
        }
        return outMs.ToArray();
    }

    private static byte[] BuildSyntheticTtf(string postScriptName, int[] codePoints)
    {
        static void W16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o, 2), v);
        static void WS16(byte[] b, int o, short v) => BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(o, 2), v);
        static void W32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o, 4), v);

        int[] sorted = [.. codePoints.Distinct().OrderBy(c => c)];
        int numGlyphs = sorted.Length + 1;

        using var glyfMs = new MemoryStream();
        int[] offsets = new int[numGlyphs + 1];
        for (int i = 0; i < numGlyphs; i++)
        {
            offsets[i] = (int)glyfMs.Position;
            byte[] g = new byte[16];
            WS16(g, 0, 1); WS16(g, 2, 20); WS16(g, 4, 0); WS16(g, 6, 580); WS16(g, 8, 720);
            glyfMs.Write(g);
        }
        offsets[numGlyphs] = (int)glyfMs.Position;

        byte[] loca = new byte[offsets.Length * 4];
        for (int i = 0; i < offsets.Length; i++) W32(loca, i * 4, (uint)offsets[i]);

        byte[] head = new byte[54];
        W32(head, 0, 0x00010000u); W32(head, 12, 0x5F0F3CF5u); W16(head, 18, 1000);
        WS16(head, 36, 0); WS16(head, 38, -200); WS16(head, 40, 1000); WS16(head, 42, 900); WS16(head, 50, 1);

        byte[] hhea = new byte[36];
        W32(hhea, 0, 0x00010000u); WS16(hhea, 4, 880); WS16(hhea, 6, -120); W16(hhea, 34, (ushort)numGlyphs);

        byte[] maxp = new byte[32];
        W32(maxp, 0, 0x00010000u); W16(maxp, 4, (ushort)numGlyphs);

        byte[] hmtx = new byte[numGlyphs * 4];
        for (int i = 0; i < numGlyphs; i++) { W16(hmtx, i * 4, 600); WS16(hmtx, i * 4 + 2, 20); }

        byte[] os2 = new byte[96];
        W16(os2, 0, 2); W16(os2, 4, 400); WS16(os2, 68, 880); WS16(os2, 70, -120); WS16(os2, 88, 720);

        byte[] post = new byte[32];
        W32(post, 0, 0x00030000u);

        int segCount = sorted.Length + 1;
        int segCountX2 = segCount * 2, endBase = 14, startBase = endBase + segCountX2 + 2, deltaBase = startBase + segCountX2;
        byte[] fmt4 = new byte[16 + segCountX2 * 4];
        W16(fmt4, 0, 4); W16(fmt4, 2, (ushort)fmt4.Length); W16(fmt4, 6, (ushort)segCountX2);
        for (int i = 0; i < sorted.Length; i++)
        {
            ushort cp = (ushort)sorted[i];
            W16(fmt4, endBase + i * 2, cp);
            W16(fmt4, startBase + i * 2, cp);
            WS16(fmt4, deltaBase + i * 2, unchecked((short)((i + 1) - cp)));
        }
        W16(fmt4, endBase + sorted.Length * 2, 0xFFFF);
        W16(fmt4, startBase + sorted.Length * 2, 0xFFFF);
        WS16(fmt4, deltaBase + sorted.Length * 2, 1);

        byte[] cmap = new byte[12 + fmt4.Length];
        W16(cmap, 2, 1); W16(cmap, 4, 3); W16(cmap, 6, 1); W32(cmap, 8, 12u);
        fmt4.CopyTo(cmap.AsSpan(12));

        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(postScriptName);
        byte[] name = new byte[18 + utf16.Length];
        W16(name, 2, 1); W16(name, 4, 18); W16(name, 6, 3); W16(name, 8, 1); W16(name, 10, 0x0409); W16(name, 12, 6); W16(name, 14, (ushort)utf16.Length);
        utf16.CopyTo(name.AsSpan(18));

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2, ["cmap"] = cmap, ["glyf"] = glyfMs.ToArray(),
            ["head"] = head, ["hhea"] = hhea, ["hmtx"] = hmtx,
            ["loca"] = loca, ["maxp"] = maxp, ["name"] = name, ["post"] = post
        };

        int headerSize = 12 + tables.Count * 16, total = headerSize;
        foreach (byte[] t in tables.Values) total += (t.Length + 3) & ~3;
        byte[] sfnt = new byte[total];
        W32(sfnt, 0, 0x00010000u); W16(sfnt, 4, (ushort)tables.Count);
        int dirPos = 12, dataPos = headerSize, headOff = -1;
        foreach (KeyValuePair<string, byte[]> kvp in tables)
        {
            Encoding.ASCII.GetBytes(kvp.Key).AsSpan(0, 4).CopyTo(sfnt.AsSpan(dirPos, 4));
            W32(sfnt, dirPos + 4, TrueTypeFontSubsetter.ComputeTableChecksum(kvp.Value));
            W32(sfnt, dirPos + 8, (uint)dataPos); W32(sfnt, dirPos + 12, (uint)kvp.Value.Length);
            dirPos += 16;
            if (kvp.Key == "head") headOff = dataPos;
            kvp.Value.CopyTo(sfnt.AsSpan(dataPos));
            dataPos += (kvp.Value.Length + 3) & ~3;
        }
        if (headOff >= 0) W32(sfnt, headOff + 8, unchecked(0xB1B0AFBAu - TrueTypeFontSubsetter.ComputeTableChecksum(sfnt)));
        return sfnt;
    }
}
