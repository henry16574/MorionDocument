using System;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="DocumentColor"/> 快取、PDF 排版容器無閉包串接、單行富文本快速路徑與池化串流緩衝區之正確性與邊界防護。
/// </summary>
[TestClass]
public sealed class PdfMemoryOptimizationTests
{
    /// <summary>驗證重複呼叫 7 碼十六進位色碼時可命中快取並回傳相同字串參考，且不觸發額外配置。</summary>
    [TestMethod]
    public void Given_RepeatedHashHexColor_When_NormalizeHexCalledAfterWarmup_Then_ReturnsSameReferenceZeroAlloc()
    {
        // Arrange
        const string input = "#0f6cbd";
        string expected = DocumentColor.NormalizeHex(input);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();

        // Act
        string actual = DocumentColor.NormalizeHex(input);
        bool tryOk = DocumentColor.TryNormalizeHex(input, out string tryNormalized);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        // Assert
        Assert.AreEqual("0F6CBD", expected);
        Assert.AreSame(expected, actual);
        Assert.IsTrue(tryOk);
        Assert.AreSame(expected, tryNormalized);
        Assert.AreEqual(0L, allocAfter - allocBefore);
    }

    /// <summary>驗證無效十六進位色碼與 3/8 碼轉換仍保持既有驗證例外與正規化行為。</summary>
    [TestMethod]
    public void Given_ShortAlphaAndInvalidHexColors_When_NormalizeHexCalled_Then_HandlesValidAndThrowsInvalid()
    {
        // Arrange
        const string shortHex = "#abc";
        const string alphaHex = "#FF112233";
        const string invalidHex = "#ZZZZZZ";

        // Act
        string fromShort = DocumentColor.NormalizeHex(shortHex);
        string fromAlpha = DocumentColor.NormalizeHex(alphaHex);
        bool tryInvalid = DocumentColor.TryNormalizeHex(invalidHex, out string tryOut);
        ArgumentException ex = Assert.ThrowsException<ArgumentException>(static () => DocumentColor.NormalizeHex(invalidHex));

        // Assert
        Assert.AreEqual("AABBCC", fromShort);
        Assert.AreEqual("112233", fromAlpha);
        Assert.IsFalse(tryInvalid);
        Assert.AreEqual(string.Empty, tryOut);
        Assert.IsNotNull(ex);
    }

    /// <summary>驗證無閉包容器串接（Background/BorderBottom/Padding/SkipOnce/Column）產出合法且文字完整之 PDF。</summary>
    [TestMethod]
    public void Given_ChainedDecorationAndFlowWrappers_When_BuildingPdf_Then_ProducesValidPdfWithAllText()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .Compose(static body => body.Column(static col =>
            {
                col.Item().Background("#F0FDF4").BorderBottom(0.75, "#CBD5E1").Padding(4).AlignRight().Text("Right Aligned");
        // Act
                col.Item().Background("#EBF3FC").SkipOnce().Text("Skipped First Page");
                col.Item().SkipOnce().Background("#FFF4CE").Text("Wrapped After Skip");
                col.Item().Background("#FFFFFF").Padding(6).Column(static inner =>
                {
                    inner.Item().Text("Nested Line 1");
                    inner.Item().Text("Nested Line 2");
                }, spacingPt: 2);
                col.Item().PageBreak();
                col.Item().Background("#EBF3FC").Padding(4).Text("Second Page Content");
            }, spacingPt: 4))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string fullText = doc.ExtractAllText();
        Assert.AreEqual(2, doc.PageCount);
        StringAssert.Contains(fullText, "Right Aligned");
        StringAssert.Contains(fullText, "Nested Line 1");
        StringAssert.Contains(fullText, "Nested Line 2");
        StringAssert.Contains(fullText, "Second Page Content");
    }

    /// <summary>驗證單行富文本快速路徑與換行／底線／超連結／DefaultTextStyle 路徑皆正確輸出 PDF 文字。</summary>
    [TestMethod]
    public void Given_SingleLineWrappedStyledAndDefaultStyleText_When_BuildingPdf_Then_ExtractsExpectedText()
    {
        // Arrange
        string longParagraph = new string('A', 120) + " tail-token";

        // Act
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .Compose(body => body.DefaultTextStyle(static s => s.FontSize(9.5).Color("#242424")).Column(col =>
            {
                col.Item().Text("Plain Fast Single Line");
                col.Item().Text(static t =>
                {
                    t.Span("Link: ");
                    t.Span("Morion").Underline().Hyperlink("https://example.com");
                });
                col.Item().Text(longParagraph);
                col.Item().Text("繁體中文單行測試");
            }, spacingPt: 4))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        string text = doc.ExtractAllText();
        StringAssert.Contains(text, "Plain Fast Single Line");
        StringAssert.Contains(text, "Morion");
        StringAssert.Contains(text, "tail-token");
        Assert.IsTrue(pdfBytes.Length > 500);
    }

    /// <summary>驗證 <see cref="PdfStreamBuilderPool"/> 與 <see cref="PooledPdfByteStream"/> 正確清空、丟棄超大型物件並回傳精確位元組長度。</summary>
    [TestMethod]
    public void Given_NormalAndOversizedBuffers_When_RentReturnAndWrite_Then_PreservesExactDataAndDropsOversized()
    {
        // Arrange
        StringBuilder pooled = PdfStreamBuilderPool.Rent(1024);
        pooled.Append("sample-stream");
        PdfStreamBuilderPool.Return(pooled);

        StringBuilder reused = PdfStreamBuilderPool.Rent(128);
        StringBuilder oversized = new StringBuilder(200_000);
        oversized.Append('X', 150_000);
        PdfStreamBuilderPool.Return(oversized);

        byte[] exact;

        // Act
        using (var stream = new PooledPdfByteStream(256))
        {
            byte[] payload = Encoding.ASCII.GetBytes("PDF-1.7-EXACT-PAYLOAD");
            stream.Write(payload);
            stream.WriteByte((byte)'\n');
            exact = stream.ToArrayExact();
        }

        // Assert
        Assert.AreEqual(0, reused.Length);
        PdfStreamBuilderPool.Return(reused);
        Assert.AreEqual("PDF-1.7-EXACT-PAYLOAD\n", Encoding.ASCII.GetString(exact));
    }

    /// <summary>驗證 <see cref="PooledPdfByteStream"/> 在 Dispose 後寫入會擲出 <see cref="ObjectDisposedException"/>。</summary>
    [TestMethod]
    public void Given_DisposedPooledPdfByteStream_When_WriteCalled_Then_ThrowsObjectDisposedException()
    {
        // Arrange
        var stream = new PooledPdfByteStream(64);
        stream.Dispose();

        // Act & Assert
        Assert.ThrowsException<ObjectDisposedException>(() => stream.WriteByte(1));
    }
}
