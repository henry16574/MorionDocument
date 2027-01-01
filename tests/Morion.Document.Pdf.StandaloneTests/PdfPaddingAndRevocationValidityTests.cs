using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第三輪 Core 與 PDF 稽核（#281）之 8 項已確認缺陷回歸測試，驗證內部 GoTo 連結多簽驗證、
/// <see cref="PdfObjectSerializer"/> 實數精度與有限性、非有限版面與向量畫布驗證、PDF/UA 向量圖標記、
/// <c>BlockDecoration.After</c> 搭配 <c>SkipOnce</c> 之跨頁高度預留、<c>ShowIf(false).Lazy</c> 與 <c>{NUMPAGES}</c>、
/// 不可信 SVG <c>NaN</c> 防護以及阿拉伯-印度數字 BiDi 方向判斷。
/// </summary>
[TestClass]
public sealed class PdfPaddingAndRevocationValidityTests
{
    /// <summary>
    /// 驗證含第 1 頁內部 <c>/GoTo</c> 連結之 PDF 經首次簽署後，再於第 1 頁附加第二枚簽章時，
    /// 首枚簽章不會因 <c>CollectReferencedObjectIds</c> 誤追入 <c>/Type /Page</c> 而遭誤判無效（#281 #1）。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdfWithInternalGoToLinkToPage1_When_AppendingSecondSignatureOnPage1_Then_FirstSignatureRemainsValid()
    {
        // Arrange
        DateTime now = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        using RSA rsa1 = RSA.Create(2048);
        using RSA rsa2 = RSA.Create(2048);
        using X509Certificate2 cert1 = CreateSelfSignedCert(rsa1, "CN=SignerOne", now);
        using X509Certificate2 cert2 = CreateSelfSignedCert(rsa2, "CN=SignerTwo", now);
        byte[] basePdf = MorionPdf.Create()
            .UseObjectStreams(false)
            .Compose(body => body.Column(col =>
            {
                col.Item().Section("top").Text("Top Anchor");
                col.Item().SectionLink("top").Text("Jump To Top");
            }))
            .ToBytes();
        byte[] signedOnce = PdfSignatureVerifier.SignWithCertificate(basePdf, cert1, new PdfCertificateSignOptions
        {
            FieldName = "Sig1",
            SigningTimeUtc = now,
            PageNumber1Based = 1
        });
        byte[] signedTwice = PdfSignatureVerifier.SignWithCertificate(signedOnce, cert2, new PdfCertificateSignOptions
        {
            FieldName = "Sig2",
            SigningTimeUtc = now.AddMinutes(1),
            PageNumber1Based = 1
        });
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [cert1, cert2],
            VerificationTimeUtc = now.AddMinutes(2)
        };

        // Act
        PdfDocumentSignatureVerificationReport report = PdfSignatureVerifier.Verify(signedTwice, verifyOpts);

        // Assert
        Assert.AreEqual(2, report.TotalSignatures);
        Assert.IsTrue(report.Signatures[0].IsValid, string.Join(" | ", report.Signatures[0].Diagnostics));
        Assert.IsTrue(report.Signatures[1].IsValid, string.Join(" | ", report.Signatures[1].Diagnostics));
    }

    /// <summary>
    /// 驗證 <see cref="PdfObjectSerializer.SerializeStream"/> 序列化絕對值小於 <c>0.0005</c> 之實數矩陣時，
    /// 必須保留高精度數值而非靜默歸零（#281 #2）。
    /// </summary>
    [TestMethod]
    public void Given_StreamDictWithTinyRealMatrixValues_When_SerializeStream_Then_PreservesRealPrecision()
    {
        // Arrange
        var matrix = new PdfArray(
        [
            new PdfNumber(0.0004, IsInteger: false),
            new PdfNumber(0, IsInteger: true),
            new PdfNumber(0, IsInteger: true),
            new PdfNumber(0.00048828125, IsInteger: false),
            new PdfNumber(0, IsInteger: true),
            new PdfNumber(0, IsInteger: true)
        ]);
        var dict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("XObject"),
            ["Subtype"] = new PdfName("Form"),
            ["Matrix"] = matrix
        });

        // Act
        string serialized = Encoding.Latin1.GetString(PdfObjectSerializer.SerializeStream(dict, "0 0 m"u8.ToArray()));

        // Assert
        StringAssert.Contains(serialized, "0.0004 ");
        StringAssert.Contains(serialized, "0.00048828125 ");
    }

    /// <summary>
    /// 驗證 <see cref="PdfObjectSerializer.WritePdfObject"/> 遇到非有限之 <see cref="PdfNumber"/> 時，
    /// 輸出合法的 <c>0</c> 而非無效 PDF 權杖 <c>NaN</c>/<c>Infinity</c>（#281 #2）。
    /// </summary>
    [TestMethod]
    public void Given_NonFinitePdfNumber_When_WritePdfObject_Then_EmitsZero()
    {
        // Arrange
        var sb = new StringBuilder();
        var nanNum = new PdfNumber(double.NaN, IsInteger: false);

        // Act
        PdfObjectSerializer.WritePdfObject(sb, nanNum);

        // Assert
        Assert.AreEqual("0", sb.ToString());
    }

    /// <summary>
    /// 驗證 <see cref="PdfInlinedBuilder.Spacing"/> 接收 <c>double.NaN</c> 時應立即拋出 <see cref="ArgumentOutOfRangeException"/>（#281 #3）。
    /// </summary>
    [TestMethod]
    public void Given_NaNSpacing_When_ConfiguringInlinedBuilder_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var builder = new PdfInlinedBuilder();

        // Act
        Action act = () => builder.Spacing(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 <see cref="PdfMultiColumnBuilder.Spacing"/> 接收 <c>double.PositiveInfinity</c> 時應立即拋出 <see cref="ArgumentOutOfRangeException"/>（#281 #3）。
    /// </summary>
    [TestMethod]
    public void Given_InfinitySpacing_When_ConfiguringMultiColumnBuilder_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var builder = new PdfMultiColumnBuilder();

        // Act
        Action act = () => builder.Spacing(double.PositiveInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 <see cref="PdfVectorCanvas.DashPattern"/> 接收 <c>double.NaN</c> 時應拋出 <see cref="ArgumentOutOfRangeException"/>（#281 #3）。
    /// </summary>
    [TestMethod]
    public void Given_NaNDashPattern_When_DrawingOnPdfVectorCanvas_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(0, 0, 100, 100, 500, registerOpacity: static _ => "/GS0", fontRegistry: null);

        // Act
        Action act = () => canvas.DashPattern(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 <see cref="PdfVectorCanvas.MoveTo"/> 接收 <c>double.NaN</c> 座標時應拋出 <see cref="ArgumentOutOfRangeException"/>（#281 #3）。
    /// </summary>
    [TestMethod]
    public void Given_NaNCoordinates_When_CallingVectorCanvasMoveTo_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(0, 0, 100, 100, 500, registerOpacity: static _ => "/GS0", fontRegistry: null);

        // Act
        Action act = () => canvas.MoveTo(double.NaN, 10.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 PDF/UA 模式下於 <c>SemanticFigure</c> 內繪製 <c>Canvas</c> 向量圖形時，
    /// 內容串流會以 <c>/Figure &lt;&lt; /MCID ... &gt;&gt; BDC ... EMC</c> 包裹且結構樹具有對應 <c>/K</c>（#281 #4）。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithVectorCanvasInSemanticFigure_When_ComposingPdf_Then_EmitsFigureMcid()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Vector Canvas PDF/UA"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(b => b.SemanticFigure("Diagram").Canvas(100, 40, c => c.FillColor("#1D4ED8").Rectangle(0, 0, 100, 40).Fill()));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string streams = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        StringAssert.Contains(streams, "/Figure << /MCID ");
        StringAssert.Contains(streams, "EMC");
    }

    /// <summary>
    /// 驗證 <c>BlockDecoration.After</c> 搭配 <c>SkipOnce</c> 跨頁時，第 2 頁會動態預留 <c>After</c> 高度，
    /// 使第 2 頁內文文字不與底部 <c>After</c> 區塊重疊（#281 #5）。
    /// </summary>
    [TestMethod]
    public void Given_BlockDecorationAfterWithSkipOnce_When_SpanningTwoPages_Then_ReservesPage2FooterWithoutOverlap()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.Decoration(d =>
            {
                d.After().SkipOnce().Height(40).Background("#FF0000").Text("CONT_FOOTER");
                d.Content().Column(c =>
                {
                    for (int i = 0; i < 80; i++)
                        c.Item().Height(20).Text($"ROW_{i:D2}");
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);
        PdfRenderRect? page2Footer = null;
        double page2MaxBodyBottom = 0.0;
        if (scenes.Count >= 2)
        {
            foreach (PdfRenderRect r in scenes[1].Rectangles)
            {
                if (string.Equals(r.FillColorHex, "#FF0000", StringComparison.OrdinalIgnoreCase))
                {
                    page2Footer = r;
                    break;
                }
            }
            foreach (PdfRenderTextRun tr in scenes[1].TextRuns)
            {
                if (tr.Text.StartsWith("ROW_", StringComparison.Ordinal))
                {
                    double bottom = tr.TopPt + tr.FontSizePt;
                    if (bottom > page2MaxBodyBottom) page2MaxBodyBottom = bottom;
                }
            }
        }

        // Assert
        Assert.IsTrue(scenes.Count >= 2);
        Assert.IsNotNull(page2Footer, "Page 2 must render the SkipOnce After footer box.");
        Assert.IsTrue(page2MaxBodyBottom <= page2Footer.TopPt + 2.0,
            $"Page 2 body bottom ({page2MaxBodyBottom}) overlapped After footer top ({page2Footer.TopPt}).");
    }

    /// <summary>
    /// 驗證隱藏之 <c>ShowIf(false).Lazy(...)</c> 在兩階段檢測與排版期間均不會提前執行延遲工廠委派（#281 #6a）。
    /// </summary>
    [TestMethod]
    public void Given_HiddenShowIfFalseLazyNode_When_ComposingPdf_Then_NeverInvokesLazyFactory()
    {
        // Arrange
        bool invoked = false;
        PdfDocumentBuilder builder = MorionPdf.Create()
            .Compose(b => b.ShowIf(false).Lazy(c =>
            {
                invoked = true;
                c.Text("ShouldNotRun");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        Assert.IsFalse(invoked);
    }

    /// <summary>
    /// 驗證組合文件內容使用 <c>{NUMPAGES}</c> 權杖跨兩頁時，<c>TreeNeedsTwoPass</c> 觸發雙階段並於第 1 頁正確輸出總頁數 <c>2</c>（#281 #6b）。
    /// </summary>
    [TestMethod]
    public void Given_ComposedDocumentWithNumPagesToken_When_SpanningTwoPages_Then_ResolvesTotalTwoOnPage1()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .Compose(b => b.Column(c =>
            {
                c.Item().Text("Total={NUMPAGES}");
                c.Item().PageBreak();
                c.Item().Text("PageTwo");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = MorionPdf.Open(pdfBytes);
        string page1Text = doc.GetPage(1).ExtractText();

        // Assert
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(page1Text, "Total=2");
    }

    /// <summary>
    /// 驗證不可信 SVG 含 <c>NaN</c> pattern 尺寸、gradient 座標與 drop-shadow rgba 透明度時，
    /// 輸出之 PDF 內容與物件字典不含任何 <c>NaN</c> 或 <c>Infinity</c> 權杖（#281 #7）。
    /// </summary>
    [TestMethod]
    public void Given_UntrustedSvgWithNaNPatternGradientAndShadowAlpha_When_ComposingPdf_Then_ProducesFinitePdfWithoutNaN()
    {
        // Arrange
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\">" +
            "<defs>" +
            "<pattern id=\"p\" width=\"NaN%\" height=\"10\"><rect width=\"5\" height=\"5\" fill=\"red\"/></pattern>" +
            "<linearGradient id=\"g\" x1=\"NaN\" y1=\"0\" x2=\"100%\" y2=\"0\"><stop offset=\"0%\" stop-color=\"#FF0000\"/><stop offset=\"100%\" stop-color=\"#0000FF\"/></linearGradient>" +
            "<filter id=\"f\"><feDropShadow flood-color=\"rgba(0,0,0,NaN)\"/></filter>" +
            "</defs>" +
            "<rect width=\"100\" height=\"100\" fill=\"url(#p)\"/>" +
            "<rect width=\"100\" height=\"100\" fill=\"url(#g)\"/>" +
            "<rect width=\"50\" height=\"50\" fill=\"#222222\" filter=\"url(#f)\"/>" +
            "</svg>";
        PdfDocumentBuilder builder = MorionPdf.Create()
            .UseObjectStreams(false)
            .Compose(b => b.Svg(svg, 100, 100));
        var canvas = new PdfPageCanvas(595, 842, new PdfMargins(), null, null, isFlowPage: true);

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string decodedStreams = ExtractDecodedFlateStreams(pdfBytes);
        using PdfReaderDocument reopened = MorionPdf.Open(pdfBytes);
        var objText = new StringBuilder();
        foreach (int id in reopened.KnownObjectNumbers)
        {
            PdfObject? obj = reopened.ResolveObject(id);
            if (obj is PdfDict or PdfStream)
                PdfObjectSerializer.WritePdfObject(objText, obj);
        }
        string allText = decodedStreams + "\n" + objText;
        string gsName = canvas.RegisterOpacity(double.NaN);

        // Assert
        Assert.AreEqual("/GS0", gsName);
        Assert.IsFalse(allText.Contains("NaN", StringComparison.Ordinal));
        Assert.IsFalse(allText.Contains("Infinity", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證在預設 <c>Auto</c> 方向下，以阿拉伯-印度數字（<c>٢٠٢٦</c>）起頭並銜接拉丁文之富文本區段，
    /// 不得將數字誤判為強 RTL 而反轉整體區段順序（#281 #8）。
    /// </summary>
    [TestMethod]
    public void Given_AutoDirectionRichTextStartingWithArabicIndicDigitsAndLatin_When_WrappingRichText_Then_PreservesLtrOrder()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.Span("\u0662\u0660\u0662\u0666 ");
        rich.Span("Hello").Bold();

        // Act
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = PdfLayoutRichTextRenderer.WrapRichText(rich, 400.0, registry);

        // Assert
        Assert.AreEqual(1, lines.Count);
        Assert.AreEqual(2, lines[0].Segments.Count);
        Assert.AreEqual("\u0662\u0660\u0662\u0666 ", lines[0].Segments[0].Text);
        Assert.AreEqual("Hello", lines[0].Segments[1].Text);
    }

    private static X509Certificate2 CreateSelfSignedCert(RSA rsa, string subject, DateTime nowUtc)
    {
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        return req.CreateSelfSigned(new DateTimeOffset(nowUtc.AddDays(-1)), new DateTimeOffset(nowUtc.AddYears(1)));
    }

    private static string ExtractDecodedFlateStreams(byte[] pdfBytes)
    {
        ReadOnlySpan<byte> data = pdfBytes;
        ReadOnlySpan<byte> startMarker = "stream"u8;
        ReadOnlySpan<byte> endMarker = "endstream"u8;
        var sb = new StringBuilder();
        int pos = 0;

        while (pos < data.Length)
        {
            int idx = data[pos..].IndexOf(startMarker);
            if (idx < 0) break;
            int bodyStart = pos + idx + startMarker.Length;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\r') bodyStart++;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\n') bodyStart++;

            int endIdx = data[bodyStart..].IndexOf(endMarker);
            if (endIdx < 0) break;
            int bodyLen = endIdx;
            while (bodyLen > 0 && data[bodyStart + bodyLen - 1] is (byte)'\r' or (byte)'\n')
                bodyLen--;

            try
            {
                using var src = new MemoryStream(pdfBytes, bodyStart, bodyLen, writable: false);
                using var zlib = new ZLibStream(src, CompressionMode.Decompress);
                using var dst = new MemoryStream();
                zlib.CopyTo(dst);
                sb.AppendLine(Encoding.Latin1.GetString(dst.ToArray()));
            }
            catch (InvalidDataException)
            {
                // Skip non-zlib streams
            }

            pos = bodyStart + endIdx + endMarker.Length;
        }

        return sb.ToString();
    }
}
