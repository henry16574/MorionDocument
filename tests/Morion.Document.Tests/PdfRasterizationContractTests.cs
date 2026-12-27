using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf.Rendering;
using NSubstitute;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="IPdfPageRasterizer"/>、<see cref="IPdfRenderCanvas"/>、<see cref="PdfPageScenePainter"/>
/// 與 <see cref="MorionDocument"/> 頁面光柵化抽象契約及管線行為。
/// </summary>
[TestClass]
public sealed class PdfRasterizationContractTests
{
    private static readonly string[] ExpectedZOrder = ["Clear", "Gradient", "Rect:1", "Image:3", "Line:2", "Text:TopLabel"];

    /// <summary>驗證 ExtractPdfPageRenderScenes 可由雙頁 PDF 抽取出各頁尺寸、向量矩形與文字執行項。</summary>
    [TestMethod]
    public void Given_TwoPageStyledPdf_When_ExtractPdfPageRenderScenes_Then_ExtractsScenesWithGeometryAndText()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Background("EFF6FF").Padding(8).Text(t => t.Span("RasterPageOne").Bold());
                col.Item().PageBreak();
                col.Item().Text("RasterPageTwo");
            }))
            .ToBytes();

        // Act
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdf);

        // Assert
        Assert.AreEqual(2, scenes.Count);
        Assert.AreEqual(1, scenes[0].PageNumber);
        Assert.IsTrue(scenes[0].WidthPt > 400.0 && scenes[0].HeightPt > 600.0);
        Assert.IsTrue(scenes[0].Rectangles.Count >= 1);
        Assert.AreEqual("RasterPageOne", scenes[0].TextRuns[0].Text);
        Assert.AreEqual("RasterPageTwo", scenes[1].TextRuns[0].Text);
    }

    /// <summary>驗證 RasterizePdfPagesAsync 依頁碼篩選與 IncludeSvgMarkup 旗標正確呼叫可插拔 IPdfPageRasterizer。</summary>
    [TestMethod]
    public async Task Given_TwoPagePdf_When_RasterizePdfPagesAsyncWithSubsetAndSvg_Then_PassesSceneAndSvgMarkupForRequestedPageOnly()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("Page1");
                col.Item().PageBreak();
                col.Item().Text("Page2");
            }))
            .ToBytes();
        var rasterizer = Substitute.For<IPdfPageRasterizer>();
        rasterizer.RasterizePageAsync(Arg.Any<PdfPageRenderInput>(), Arg.Any<PdfRasterizationOptions>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                PdfPageRenderInput input = ci.Arg<PdfPageRenderInput>();
                return new PdfRasterizedPage(input.PageNumber, 620, 877, 75.0, PdfRasterImageFormat.Png, [137, 80, 78, 71]);
            });
        var options = new PdfRasterizationOptions
        {
            Dpi = 75.0,
            IncludeSvgMarkup = true,
            PageNumbers = [2]
        };

        // Act
        IReadOnlyList<PdfRasterizedPage> result = await MorionDocument.RasterizePdfPagesAsync(pdf, rasterizer, options);

        // Assert
        Assert.AreEqual(1, result.Count);
        Assert.AreEqual(2, result[0].PageNumber);
        await rasterizer.Received(1).RasterizePageAsync(
            Arg.Is<PdfPageRenderInput>(i =>
                i.PageNumber == 2 &&
                i.TotalPages == 2 &&
                i.SourcePdfBytes.Length == pdf.Length &&
                i.SvgMarkup != null &&
                i.SvgMarkup.Contains("<svg", StringComparison.Ordinal)),
            options,
            Arg.Any<CancellationToken>());
    }

    /// <summary>驗證 RasterizePdfPageAsync 可針對單一頁碼呼叫並回傳該頁結果。</summary>
    [TestMethod]
    public async Task Given_SinglePageRequest_When_RasterizePdfPageAsync_Then_ReturnsTargetRasterizedPage()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("Single").ToBytes();
        var rasterizer = Substitute.For<IPdfPageRasterizer>();
        rasterizer.RasterizePageAsync(Arg.Any<PdfPageRenderInput>(), Arg.Any<PdfRasterizationOptions>(), Arg.Any<CancellationToken>())
            .Returns(new PdfRasterizedPage(1, 300, 400, 150.0, PdfRasterImageFormat.Png, [1, 2, 3]));

        // Act
        PdfRasterizedPage page = await MorionDocument.RasterizePdfPageAsync(pdf, 1, rasterizer);

        // Assert
        Assert.AreEqual(1, page.PageNumber);
        Assert.AreEqual(300, page.WidthPx);
    }

    /// <summary>驗證 PdfPageScenePainter.Paint 會先清除背景、繪製漸層，並嚴格依 DrawOrder 由小到大重放圖形、圖片、線段與文字。</summary>
    [TestMethod]
    public void Given_SceneWithMixedDrawOrder_When_PaintingOnRenderCanvas_Then_DispatchesCommandsInStrictZOrder()
    {
        // Arrange
        var callLog = new List<string>();
        IPdfRenderCanvas canvas = new RecordingRenderCanvas(callLog);

        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 200,
            HeightPt: 300,
            BackgroundColorHex: "F8FAFC",
            BackgroundGradientEndHex: "E2E8F0",
            BackgroundGradientAngle: 90,
            BackgroundImage: null,
            TextRuns: [new PdfRenderTextRun("TopLabel", 10, 10, 80, 22, 20, 12, false, false, false, "111827", "Helvetica", 1.0, 0.0, DrawOrder: 4)],
            Rectangles: [new PdfRenderRect(1, 5, 100, 50, "2563EB", null, 0, 4, 1.0, DrawOrder: 1)],
            Rules: [new PdfRenderRule(2, 60, 100, 60, "0F172A", 1.0, false, DrawOrder: 3)],
            Images: [new PdfRenderImage([1, 2, 3], "image/png", 10, 10, 3, 15, 30, 30, 1.0, DrawOrder: 2)]);

        // Act
        PdfPageScenePainter.Paint(scene, canvas);

        // Assert
        CollectionAssert.AreEqual(ExpectedZOrder, callLog);
    }

    /// <summary>驗證 ComputeTargetPixelSize 在設定 MaxWidthPx / MaxHeightPx 時會等比例縮放尺寸。</summary>
    [TestMethod]
    public void Given_MaxDimensionsInOptions_When_ComputeTargetPixelSize_Then_ScalesDownUniformlyPreservingAspectRatio()
    {
        // Arrange
        var options = new PdfRasterizationOptions
        {
            Dpi = 300.0,
            MaxWidthPx = 1000,
            MaxHeightPx = 1000
        };

        // Act
        (int w, int h, double scale) = options.ComputeTargetPixelSize(500.0, 1000.0);

        // Assert
        Assert.AreEqual(500, w);
        Assert.AreEqual(1000, h);
        Assert.AreEqual(1.0, scale, 0.0001);
    }

    /// <summary>驗證不合法的 DPI 設定（小於等於 0）會擲出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NonPositiveDpi_When_ComputeTargetPixelSize_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var options = new PdfRasterizationOptions { Dpi = 0.0 };

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => options.ComputeTargetPixelSize(595.0, 842.0));
    }

    /// <summary>驗證超出 1..100 範圍的編碼品質設定會擲出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_OutOfRangeQuality_When_ComputeTargetPixelSize_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var options = new PdfRasterizationOptions { Quality = 105 };

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => options.ComputeTargetPixelSize(595.0, 842.0));
    }

    /// <summary>驗證 SavePdfPagesAsImagesAsync 在 Png 格式時會將輸出檔案寫為 .png 副檔名。</summary>
    [TestMethod]
    public async Task Given_PngFormat_When_SavePdfPagesAsImagesAsync_Then_WritesPngFileToDisk()
    {
        // Arrange
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-raster-png-{Guid.NewGuid():N}");
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("PngFile").ToBytes();
        var rasterizer = CreateStubRasterizer(PdfRasterImageFormat.Png, [137, 80, 78, 71]);

        try
        {
            // Act
            IReadOnlyList<string> paths = await MorionDocument.SavePdfPagesAsImagesAsync(
                pdf, outDir, rasterizer, new PdfRasterizationOptions { Format = PdfRasterImageFormat.Png }, "doc");

            // Assert
            Assert.AreEqual(1, paths.Count);
            StringAssert.EndsWith(paths[0], "doc-1.png");
            CollectionAssert.AreEqual(new byte[] { 137, 80, 78, 71 }, await File.ReadAllBytesAsync(paths[0]));
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        }
    }

    /// <summary>驗證 SavePdfPagesAsImagesAsync 在 Jpeg 格式時會將輸出檔案寫為 .jpg 副檔名。</summary>
    [TestMethod]
    public async Task Given_JpegFormat_When_SavePdfPagesAsImagesAsync_Then_WritesJpgFileToDisk()
    {
        // Arrange
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-raster-jpg-{Guid.NewGuid():N}");
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("JpgFile").ToBytes();
        var rasterizer = CreateStubRasterizer(PdfRasterImageFormat.Jpeg, [0xFF, 0xD8, 0xFF]);

        try
        {
            // Act
            IReadOnlyList<string> paths = await MorionDocument.SavePdfPagesAsImagesAsync(
                pdf, outDir, rasterizer, new PdfRasterizationOptions { Format = PdfRasterImageFormat.Jpeg }, "doc");

            // Assert
            Assert.AreEqual(1, paths.Count);
            StringAssert.EndsWith(paths[0], "doc-1.jpg");
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        }
    }

    /// <summary>驗證 SavePdfPagesAsImagesAsync 在 Webp 格式時會將輸出檔案寫為 .webp 副檔名。</summary>
    [TestMethod]
    public async Task Given_WebpFormat_When_SavePdfPagesAsImagesAsync_Then_WritesWebpFileToDisk()
    {
        // Arrange
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-raster-webp-{Guid.NewGuid():N}");
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("WebpFile").ToBytes();
        var rasterizer = CreateStubRasterizer(PdfRasterImageFormat.Webp, [0x52, 0x49, 0x46, 0x46]);

        try
        {
            // Act
            IReadOnlyList<string> paths = await MorionDocument.SavePdfPagesAsImagesAsync(
                pdf, outDir, rasterizer, new PdfRasterizationOptions { Format = PdfRasterImageFormat.Webp }, "doc");

            // Assert
            Assert.AreEqual(1, paths.Count);
            StringAssert.EndsWith(paths[0], "doc-1.webp");
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        }
    }

    /// <summary>驗證 SavePdfPagesAsImagesAsync 在 RawRgba32 格式時會將輸出檔案寫為 .rgba 副檔名。</summary>
    [TestMethod]
    public async Task Given_RawRgba32Format_When_SavePdfPagesAsImagesAsync_Then_WritesRgbaFileToDisk()
    {
        // Arrange
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-raster-rgba-{Guid.NewGuid():N}");
        byte[] pdf = MorionDocument.CreatePdf().WithAutoSystemFontEmbedding(false).AddParagraph("RgbaFile").ToBytes();
        var rasterizer = CreateStubRasterizer(PdfRasterImageFormat.RawRgba32, [255, 0, 0, 255]);

        try
        {
            // Act
            IReadOnlyList<string> paths = await MorionDocument.SavePdfPagesAsImagesAsync(
                pdf, outDir, rasterizer, new PdfRasterizationOptions { Format = PdfRasterImageFormat.RawRgba32 }, "doc");

            // Assert
            Assert.AreEqual(1, paths.Count);
            StringAssert.EndsWith(paths[0], "doc-1.rgba");
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        }
    }

    private static IPdfPageRasterizer CreateStubRasterizer(PdfRasterImageFormat format, byte[] payload)
    {
        var rasterizer = Substitute.For<IPdfPageRasterizer>();
        rasterizer.RasterizePageAsync(Arg.Any<PdfPageRenderInput>(), Arg.Any<PdfRasterizationOptions>(), Arg.Any<CancellationToken>())
            .Returns(ci => new PdfRasterizedPage(ci.Arg<PdfPageRenderInput>().PageNumber, 100, 100, 72.0, format, payload));
        return rasterizer;
    }

    private sealed class RecordingRenderCanvas(List<string> callLog) : IPdfRenderCanvas
    {
        public void Clear(string backgroundColorHex) => callLog.Add("Clear");

        public void FillLinearGradientRect(double xPt, double yPt, double widthPt, double heightPt, string startColorHex, string endColorHex, double angleDegrees) =>
            callLog.Add("Gradient");

        public void DrawRectangle(double xPt, double yPt, double widthPt, double heightPt, double cornerRadiusPt, string? fillColorHex, string? strokeColorHex, double strokeWidthPt, double opacity) =>
            callLog.Add($"Rect:{xPt}");

        public void DrawLine(double x1Pt, double y1Pt, double x2Pt, double y2Pt, string colorHex, double widthPt, bool hasArrowHead) =>
            callLog.Add($"Line:{x1Pt}");

        public void DrawImage(ReadOnlySpan<byte> encodedImageBytes, string mimeType, double xPt, double yPt, double widthPt, double heightPt, double opacity) =>
            callLog.Add($"Image:{xPt}");

        public void DrawText(PdfRenderTextRun run) => callLog.Add($"Text:{run.Text}");
    }
}
