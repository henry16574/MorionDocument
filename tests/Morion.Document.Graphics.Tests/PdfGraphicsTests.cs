using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證以純託管零 SkiaSharp <c>Morion.Graphics</c> 為算圖後端之 <see cref="MorionPdfRasterizer"/>、
/// <see cref="PdfGraphics"/>、<see cref="PdfPixelDiffEngine"/> 與 <see cref="PdfAtomicPngWriter"/>。
/// </summary>
[TestClass]
public sealed class PdfGraphicsTests
{
    /// <summary>驗證 PdfGraphics.ToPngAsync 可透過 Morion.Graphics 將樣式化 PDF 輸出為有效 PNG。</summary>
    [TestMethod]
    public async Task Given_StyledPdf_When_ToPngAsync_Then_ProducesValidNonBlankPngBytes()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("1E40AF").Padding(20).Text(t => t.Span("MorionGraphicsPng").Color("FFFFFF").FontSize(18).Bold()))
            .ToBytes();

        // Act
        byte[] png = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 144.0);

        // Assert
        Assert.IsTrue(png.Length > 100);
        Assert.AreEqual((byte)0x89, png[0]);
        Assert.AreEqual((byte)'P', png[1]);
        Assert.AreEqual((byte)'N', png[2]);
        Assert.AreEqual((byte)'G', png[3]);
    }

    /// <summary>驗證 PdfGraphics.ToJpegAsync 可透過 Morion.Graphics 將 PDF 轉出有效 JPEG 影像。</summary>
    [TestMethod]
    public async Task Given_StyledPdf_When_ToJpegAsync_Then_ProducesValidJpegBytes()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("0F172A").Padding(16).Text(t => t.Span("MorionGraphicsJpg").Color("FFFFFF")))
            .ToBytes();

        // Act
        byte[] jpeg = await PdfGraphics.ToJpegAsync(pdf, page: 1, dpi: 96.0, quality: 88);

        // Assert
        Assert.IsTrue(jpeg.Length > 100);
        Assert.AreEqual((byte)0xFF, jpeg[0]);
        Assert.AreEqual((byte)0xD8, jpeg[1]);
        Assert.AreEqual((byte)0xFF, jpeg[2]);
    }

    /// <summary>驗證 PdfGraphics.RasterizePageAsync 指定 Webp 格式時會產生有效 RIFF/WEBP 容器位元組。</summary>
    [TestMethod]
    public async Task Given_StyledPdf_When_RasterizeToWebpFormat_Then_ProducesValidWebpBytes()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("047857").Padding(16).Text(t => t.Span("WebpExport").Color("FFFFFF")))
            .ToBytes();
        var options = new PdfRasterizationOptions { Dpi = 96.0, Format = PdfRasterImageFormat.Webp, Quality = 85 };

        // Act
        PdfRasterizedPage rendered = await PdfGraphics.RasterizePageAsync(pdf, 1, options);

        // Assert
        Assert.AreEqual(PdfRasterImageFormat.Webp, rendered.Format);
        Assert.IsTrue(rendered.ImageBytes.Length > 12);
        Assert.AreEqual((byte)'R', rendered.ImageBytes[0]);
        Assert.AreEqual((byte)'I', rendered.ImageBytes[1]);
        Assert.AreEqual((byte)'F', rendered.ImageBytes[2]);
        Assert.AreEqual((byte)'F', rendered.ImageBytes[3]);
        Assert.AreEqual((byte)'W', rendered.ImageBytes[8]);
        Assert.AreEqual((byte)'E', rendered.ImageBytes[9]);
        Assert.AreEqual((byte)'B', rendered.ImageBytes[10]);
        Assert.AreEqual((byte)'P', rendered.ImageBytes[11]);
    }

    /// <summary>驗證 PdfGraphics.RasterizePageAsync 指定 RawRgba32 格式時會輸出完整 RGBA8888 像素緩衝。</summary>
    [TestMethod]
    public async Task Given_StyledPdf_When_RasterizeToRawRgba32Format_Then_ReturnsExactRgbaLengthAndOpaqueAlpha()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("15803D").Padding(12).Text("RgbaRaw"))
            .ToBytes();
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        PdfRasterizedPage rendered = await PdfGraphics.RasterizePageAsync(pdf, 1, options);

        // Assert
        Assert.AreEqual(PdfRasterImageFormat.RawRgba32, rendered.Format);
        Assert.AreEqual(rendered.WidthPx * rendered.HeightPx * 4, rendered.ImageBytes.Length);
        Assert.AreEqual((byte)255, rendered.ImageBytes[3]);
    }

    /// <summary>驗證 MorionPdfRasterizer.RenderSceneToRgba 可直接輸出 RGBA 像素與 PdfPixelRect。</summary>
    [TestMethod]
    public void Given_PdfScene_When_RenderSceneToRgba_Then_ReturnsPdfPixelRectAndRgbaBuffer()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("DirectSceneRgba")
            .ToBytes();
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdf);
        var options = new PdfRasterizationOptions { Dpi = 72.0 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scenes[0], options);

        // Assert
        Assert.IsFalse(bounds.IsEmpty);
        Assert.AreEqual(bounds.Width * bounds.Height * 4, rgba.Length);
    }

    /// <summary>驗證 PdfGraphics.SaveImagesAsync 會透過 PdfAtomicPngWriter 原子寫出多頁 PNG 檔並能成功讀回解碼。</summary>
    [TestMethod]
    public async Task Given_TwoPagePdf_When_SaveImagesAsyncPng_Then_WritesDecodablePngFilesToDisk()
    {
        // Arrange
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-gfx-save-{Guid.NewGuid():N}");
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("PageOne");
                col.Item().PageBreak();
                col.Item().Text("PageTwo");
            }))
            .ToBytes();
        var options = new PdfRasterizationOptions { Dpi = 96.0, Format = PdfRasterImageFormat.Png };

        try
        {
            // Act
            IReadOnlyList<string> files = await PdfGraphics.SaveImagesAsync(pdf, outDir, options, "render");
            bool decoded = PdfAtomicPngWriter.TryDecodeRgbaFromPngFile(files[0], out byte[] rgba0, out int width0, out int height0);

            // Assert
            Assert.AreEqual(2, files.Count);
            StringAssert.EndsWith(files[0], "render-1.png");
            StringAssert.EndsWith(files[1], "render-2.png");
            Assert.IsTrue(decoded);
            Assert.IsTrue(width0 > 100 && height0 > 100);
            Assert.AreEqual(width0 * height0 * 4, rgba0.Length);
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        }
    }

    /// <summary>驗證兩份內容完全相同之 PDF 經 PdfGraphics.ComparePagesAsync 比對後變更像素數為 0。</summary>
    [TestMethod]
    public async Task Given_TwoIdenticalPdfs_When_ComparePagesAsync_Then_ReportsZeroChangedPixels()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("F8FAFC").Padding(16).Text("DeterministicMatch"))
            .ToBytes();

        // Act
        PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 96.0);

        // Assert
        Assert.IsTrue(diff.DimensionsMatch);
        Assert.AreEqual(0L, diff.ChangedPixels);
        Assert.AreEqual(0.0, diff.DiffPercentage, 0.0001);
    }

    /// <summary>驗證兩份版面顏色不同的 PDF 經 PdfGraphics.ComparePagesAsync 比對後可偵測變更像素並產生熱力圖 PNG。</summary>
    [TestMethod]
    public async Task Given_TwoDifferentPdfs_When_ComparePagesAsync_Then_DetectsDiffPixelsAndEmitsHeatmapPng()
    {
        // Arrange
        byte[] leftPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("1D4ED8").Padding(20).Text(t => t.Span("VersionA").Color("FFFFFF")))
            .ToBytes();
        byte[] rightPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("B91C1C").Padding(20).Text(t => t.Span("VersionB").Color("FFFFFF")))
            .ToBytes();

        // Act
        PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(leftPdf, rightPdf, page: 1, dpi: 96.0);

        // Assert
        Assert.IsTrue(diff.DimensionsMatch);
        Assert.IsTrue(diff.ChangedPixels > 1000L);
        Assert.IsTrue(diff.DiffPercentage > 0.5);
        Assert.IsNotNull(diff.HeatmapPngBytes);
        Assert.IsTrue(diff.HeatmapPngBytes.Length > 100);
        Assert.AreEqual((byte)0x89, diff.HeatmapPngBytes[0]);
    }

    /// <summary>驗證搭配 MaxWidthPx 選項執行 PdfGraphics.RasterizePagesAsync 時會依長寬比縮小輸出像素。</summary>
    [TestMethod]
    public async Task Given_MaxWidthPxConstraint_When_RasterizingWithPdfGraphics_Then_ClampsDimensionsUniformly()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Thumbnail").ToBytes();
        var options = new PdfRasterizationOptions { Dpi = 300.0, MaxWidthPx = 320, Format = PdfRasterImageFormat.Png };

        // Act
        IReadOnlyList<PdfRasterizedPage> pages = await PdfGraphics.RasterizePagesAsync(pdf, options);

        // Assert
        Assert.AreEqual(1, pages.Count);
        Assert.IsTrue(pages[0].WidthPx <= 320);
        Assert.IsTrue(pages[0].HeightPx > pages[0].WidthPx);
    }

    /// <summary>驗證 PdfGraphics.ToPngAsync 於 144 DPI 可為多頁 PDF 各自輸出有效 PNG 位元組（對應背景底圖光柵化流程）。</summary>
    [TestMethod]
    public async Task Given_MultiPagePdf_When_ToPngAsyncBackdropAt144Dpi_Then_EmitsDistinctValidPngPerPage()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Background("1E3A8A").Padding(24).Text(t => t.Span("BackdropPage1").Color("FFFFFF"));
                col.Item().PageBreak();
                col.Item().Background("065F46").Padding(24).Text(t => t.Span("BackdropPage2").Color("FFFFFF"));
            }))
            .ToBytes();

        // Act
        byte[] page1Png = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 144.0);
        byte[] page2Png = await PdfGraphics.ToPngAsync(pdf, page: 2, dpi: 144.0);

        // Assert
        Assert.IsTrue(page1Png.Length > 100);
        Assert.IsTrue(page2Png.Length > 100);
        Assert.AreEqual((byte)0x89, page1Png[0]);
        Assert.AreEqual((byte)0x50, page1Png[1]);
        Assert.AreEqual((byte)0x89, page2Png[0]);
        Assert.AreEqual((byte)0x50, page2Png[1]);
        CollectionAssert.AreNotEqual(page1Png, page2Png);
    }

    /// <summary>驗證超出頁碼或損毀位元組呼叫 PdfGraphics.ToPngAsync 時會確定性地拋出例外而不會擱置。</summary>
    [TestMethod]
    public async Task Given_OutOfRangePageOrInvalidBytes_When_ToPngAsync_Then_ThrowsDeterministically()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("OnlyOnePage").ToBytes();

        // Act & Assert
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(() => PdfGraphics.ToPngAsync(pdf, page: 99, dpi: 144.0));
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(() => PdfGraphics.ToPngAsync(new byte[] { 1, 2, 3, 4 }, page: 1, dpi: 144.0));
    }

    /// <summary>驗證混排英文與繁體中文之文字場景可透過純託管 Morion.Graphics 正常渲染為有效 PNG。</summary>
    [TestMethod]
    public async Task Given_MixedLatinAndCjkScene_When_ToPngAsync_Then_RendersVisibleNonBlankPixels()
    {
        // Arrange
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 360.0,
            HeightPt: 140.0,
            BackgroundColorHex: "#FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0.0,
            BackgroundImage: null,
            TextRuns:
            [
                new PdfRenderTextRun(
                    Text: "Hello 繁體中文 Report 2026",
                    LeftPt: 16.0,
                    TopPt: 36.0,
                    RightPt: 340.0,
                    BottomPt: 72.0,
                    BaselineTopDownPt: 60.0,
                    FontSizePt: 18.0,
                    IsBold: false,
                    IsItalic: false,
                    IsMonospace: false,
                    ColorHex: "#111827",
                    FontName: "Helvetica",
                    Opacity: 1.0,
                    RotationDegrees: 0.0,
                    DrawOrder: 1)
            ],
            Rectangles: [],
            Rules: [],
            Images: []);
        var input = new PdfPageRenderInput(1, 1, scene, ReadOnlyMemory<byte>.Empty);
        var options = new PdfRasterizationOptions { Dpi = 96.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        PdfRasterizedPage rendered = await MorionPdfRasterizer.Default.RasterizePageAsync(input, options);
        bool hasNonWhitePixel = false;
        for (int i = 0; i < rendered.ImageBytes.Length; i += 4)
        {
            if (rendered.ImageBytes[i] < 245 || rendered.ImageBytes[i + 1] < 245 || rendered.ImageBytes[i + 2] < 245)
            {
                hasNonWhitePixel = true;
                break;
            }
        }

        // Assert
        Assert.AreEqual(rendered.WidthPx * rendered.HeightPx * 4, rendered.ImageBytes.Length);
        Assert.IsTrue(hasNonWhitePixel);
    }

    /// <summary>驗證 ComparePagesAsync 傳入超出頁數之頁碼時會拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public async Task Given_OutOfRangePage_When_ComparePagesAsync_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("SinglePage").ToBytes();

        // Act & Assert
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(() => PdfGraphics.ComparePagesAsync(pdf, pdf, page: 42, dpi: 72.0));
    }
}
