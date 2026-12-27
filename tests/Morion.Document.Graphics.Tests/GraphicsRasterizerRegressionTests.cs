using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證 Plan B 圖形光柵化修正：三次貝茲向量路徑、ISO 32000-1 隱形文字模式（3 Tr）、
/// 旋轉文字角度方向、自訂 <see cref="IPdfPageRasterizer"/> 委派比對與 SVG 真實算圖。
/// </summary>
[TestClass]
public sealed class GraphicsRasterizerRegressionTests
{
    /// <summary>驗證 MorionPdfRasterizer 可將三次貝茲閉合圓形向量路徑算圖為真實紅色像素而非留白。</summary>
    [TestMethod]
    public void Given_SceneWithRedCubicBezierCircle_When_RenderSceneToRgba_Then_DrawsNonWhiteRedPixels()
    {
        // Arrange
        const double cx = 50.0;
        const double cy = 50.0;
        const double r = 30.0;
        const double k = 0.5522847498 * r;
        var circlePath = new PdfRenderPath(
            Segments:
            [
                new PdfPathSegment(PdfPathVerb.MoveTo, cx, cy - r),
                new PdfPathSegment(PdfPathVerb.CubicTo, cx + k, cy - r, cx + r, cy - k, cx + r, cy),
                new PdfPathSegment(PdfPathVerb.CubicTo, cx + r, cy + k, cx + k, cy + r, cx, cy + r),
                new PdfPathSegment(PdfPathVerb.CubicTo, cx - k, cy + r, cx - r, cy + k, cx - r, cy),
                new PdfPathSegment(PdfPathVerb.CubicTo, cx - r, cy - k, cx - k, cy - r, cx, cy - r),
                new PdfPathSegment(PdfPathVerb.Close, 0, 0)
            ],
            FillColorHex: "#E53935",
            StrokeColorHex: null,
            StrokeWidthPt: 0,
            EvenOddFill: false,
            FillOpacity: 1.0,
            StrokeOpacity: 1.0,
            DrawOrder: 1);
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 100,
            HeightPt: 100,
            BackgroundColorHex: "#FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0,
            BackgroundImage: null,
            TextRuns: [],
            Rectangles: [],
            Rules: [],
            Images: [],
            Paths: [circlePath]);
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        Assert.AreEqual(100, bounds.Width);
        Assert.AreEqual(100, bounds.Height);
        int centerIdx = (50 * bounds.Width + 50) * 4;
        Assert.IsTrue(rgba[centerIdx] > 180, "Center pixel red channel should reflect filled Bezier circle.");
        Assert.IsTrue(rgba[centerIdx + 1] < 80, "Center pixel green channel should be low for red fill.");
        Assert.IsTrue(rgba[centerIdx + 2] < 80, "Center pixel blue channel should be low for red fill.");
    }

    /// <summary>驗證 PDF 內容串流使用 3 Tr（隱形文字渲染模式）時，場景抽取與光柵化均不得繪出可見文字像素。</summary>
    [TestMethod]
    public void Given_PdfWithInvisibleTextRenderMode3_When_ExtractedAndRendered_Then_ProducesBlankWhiteCanvas()
    {
        // Arrange
        byte[] pdfBytes = BuildMinimalPdfWithContentStream("BT /F1 24 Tf 3 Tr 1 0 0 1 20 50 Tm (INVISIBLE) Tj ET");
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdfBytes);
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scenes[0], options);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        Assert.AreEqual(0, scenes[0].TextRuns.Count);
        bool anyNonWhite = false;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 255 || rgba[i + 1] != 255 || rgba[i + 2] != 255)
            {
                anyNonWhite = true;
                break;
            }
        }

        Assert.IsFalse(anyNonWhite, "Invisible text (3 Tr) must not paint dark ink onto the rasterized canvas.");
        Assert.IsTrue(bounds.Width > 0);
    }

    /// <summary>驗證正角度（逆時針 +45 度）旋轉文字在由上而下畫布中往右上方延伸，而非錯誤反轉往右下方旋轉。</summary>
    [TestMethod]
    public void Given_PositiveCounterClockwiseRotatedTextRun_When_RenderSceneToRgba_Then_InkExtendsUpwardRight()
    {
        // Arrange
        var run = new PdfRenderTextRun(
            Text: "MMMMMM",
            LeftPt: 40,
            TopPt: 112,
            RightPt: 180,
            BottomPt: 132,
            BaselineTopDownPt: 128,
            FontSizePt: 18,
            IsBold: true,
            IsItalic: false,
            IsMonospace: false,
            ColorHex: "#111827",
            FontName: "Segoe UI",
            Opacity: 1.0,
            RotationDegrees: 45.0,
            DrawOrder: 1);
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 200,
            HeightPt: 200,
            BackgroundColorHex: "#FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0,
            BackgroundImage: null,
            TextRuns: [run],
            Rectangles: [],
            Rules: [],
            Images: []);
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        int upperRightInk = CountDarkPixels(rgba, bounds.Width, xMin: 55, xMax: 160, yMin: 20, yMax: 110);
        int lowerRightInk = CountDarkPixels(rgba, bounds.Width, xMin: 55, xMax: 160, yMin: 135, yMax: 195);
        Assert.IsTrue(upperRightInk > 0, "Positive CCW PDF rotation (+45 deg) must paint ink in the upper-right region.");
        Assert.IsTrue(upperRightInk > lowerRightInk, "Upper-right ink count must exceed lower-right ink count.");
    }

    /// <summary>驗證當註冊自訂 IPdfPageRasterizer 時，PdfGraphics.ComparePagesAsync 會改用該自訂光柵化器而非硬編預設實作。</summary>
    [TestMethod]
    [DoNotParallelize]
    public async Task Given_CustomPageRasterizer_When_ComparePagesAsyncInvoked_Then_DelegatesToRegisteredRasterizer()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Compare custom rasterizer")
            .ToBytes();
        var stubRasterizer = new AlternatingSolidColorRasterizer(widthPx: 16, heightPx: 16);
        MorionDocumentGraphicsBootstrap.PageRasterizer = stubRasterizer;

        try
        {
            // Act
            PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 72.0);

            // Assert
            Assert.AreEqual(2, stubRasterizer.InvocationCount);
            Assert.IsTrue(diff.DimensionsMatch);
            Assert.AreEqual(16L * 16L, diff.ChangedPixels);
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證 MorionSvgRasterizerProvider 可將實際彩色 SVG 算圖為具真實色彩像素的 PNG 影像。</summary>
    [TestMethod]
    public void Given_BlueRectSvg_When_TryRasterizeToPng_Then_ProducesPngWithBluePixels()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes(
            "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='64' viewBox='0 0 64 64'>" +
            "<rect x='0' y='0' width='64' height='64' fill='#1D4ED8'/></svg>");

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, 64, 64, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int center = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.IsTrue(decoded.RgbaPixels[center + 2] > 170, "Rasterized SVG center pixel should have strong blue channel.");
        Assert.IsTrue(decoded.RgbaPixels[center] < 80, "Rasterized SVG center pixel should have low red channel.");
    }

    /// <summary>驗證傳入空 SVG 位元組或無效尺寸時，MorionSvgRasterizerProvider 應安全回傳 false。</summary>
    [TestMethod]
    public void Given_EmptySvgBytes_When_TryRasterizeToPng_Then_ReturnsFalse()
    {
        // Arrange
        ReadOnlySpan<byte> emptySvg = [];

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(emptySvg, 64, 64, out byte[]? pngBytes);

        // Assert
        Assert.IsFalse(ok);
        Assert.IsNull(pngBytes);
    }

    /// <summary>驗證 PdfGraphics.SaveImagesAsync 傳入含路徑穿越片段的檔名前綴時應拋出 ArgumentException。</summary>
    [TestMethod]
    public async Task Given_PathTraversalFileNamePrefix_When_SaveImagesAsyncInvoked_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Prefix guard")
            .ToBytes();
        string outDir = Path.Combine(Path.GetTempPath(), $"morion-gfx-guard-{Guid.NewGuid():N}");

        try
        {
            // Act
            Func<Task> act = async () => await PdfGraphics.SaveImagesAsync(pdf, outDir, fileNamePrefix: "../escape");

            // Assert
            await Assert.ThrowsExceptionAsync<ArgumentException>(act);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    private static int CountDarkPixels(byte[] rgba, int width, int xMin, int xMax, int yMin, int yMax)
    {
        int count = 0;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                int idx = (y * width + x) * 4;
                if (rgba[idx] < 200 || rgba[idx + 1] < 200 || rgba[idx + 2] < 200)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static byte[] BuildMinimalPdfWithContentStream(string contentStream)
    {
        byte[] streamBytes = Encoding.ASCII.GetBytes(contentStream);
        var sb = new StringBuilder();
        var offsets = new List<int> { 0 };
        sb.Append("%PDF-1.4\n");

        void AddObj(int id, string body)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(id).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }

        AddObj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        AddObj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        AddObj(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>");
        AddObj(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        AddObj(5, $"<< /Length {streamBytes.Length} >>\nstream\n{contentStream}\nendstream");

        int xrefPos = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append("xref\n0 ").Append(offsets.Count).Append('\n');
        sb.Append("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
        {
            sb.Append(offsets[i].ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size ").Append(offsets.Count).Append(" /Root 1 0 R >>\nstartxref\n")
          .Append(xrefPos).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private sealed class AlternatingSolidColorRasterizer(int widthPx, int heightPx) : IPdfPageRasterizer
    {
        public int InvocationCount { get; private set; }

        public Task<PdfRasterizedPage> RasterizePageAsync(
            PdfPageRenderInput input,
            PdfRasterizationOptions options,
            CancellationToken ct = default)
        {
            InvocationCount++;
            bool firstCall = (InvocationCount & 1) == 1;
            byte[] rgba = new byte[widthPx * heightPx * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = firstCall ? (byte)20 : (byte)200;
                rgba[i + 1] = firstCall ? (byte)180 : (byte)40;
                rgba[i + 2] = firstCall ? (byte)240 : (byte)20;
                rgba[i + 3] = 255;
            }

            return Task.FromResult(new PdfRasterizedPage(
                input.PageNumber,
                widthPx,
                heightPx,
                options.Dpi,
                PdfRasterImageFormat.RawRgba32,
                rgba));
        }
    }
}
