using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Graphics</c> 效能與零 LOH 記憶體最佳化之單元測試套件：
/// 涵蓋直接 SVG 光柵化（含 DOCTYPE、XXE 防禦與置中多行文字）、池化繪圖工作區重用，以及 SIMD 像素差異比對精確度。
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SwarmGraphicsPerfOptimizationTests
{
    /// <summary>每個測試前還原預設圖形提供者註冊狀態。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
    }

    /// <summary>每個測試後還原預設圖形提供者註冊狀態。</summary>
    [TestCleanup]
    public void Cleanup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
    }

    /// <summary>測試含置中錨點與多行 tspan 文字之 Mermaid 風格 SVG 可直接光柵化為具彩色圖元與透明外框之 PNG（正面測試）。</summary>
    [TestMethod]
    public void Given_MermaidStyleSvgWithCenteredMultilineTspan_When_TryRasterizeToPng_Then_ProducesDecodedPngWithInkPixels()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 100" width="240" height="100">
              <rect x="20" y="15" width="200" height="70" rx="8" fill="#EFF6FF" stroke="#0F6CBD" stroke-width="2" />
              <text x="120" y="42" font-size="13" font-weight="600" font-family="sans-serif" text-anchor="middle" dominant-baseline="central" fill="#0F172A">
                <tspan x="120" dy="0">Morion</tspan>
                <tspan x="120" dy="17">Graphics</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 240, heightPx: 100, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.AreEqual(240, decoded.Width);
        Assert.AreEqual(100, decoded.Height);
        Assert.AreEqual((byte)0, decoded.RgbaPixels[3], "Outer margin outside card must remain transparent.");
        int centerIdx = ((50 * decoded.Width) + 120) * 4;
        Assert.AreEqual((byte)255, decoded.RgbaPixels[centerIdx + 3], "Card interior must be opaque.");
    }

    /// <summary>測試含無實體 W3C SVG 1.1 DOCTYPE 標頭之 SVG 能正常剝離前置宣告並完成光柵化（DOCTYPE 相容正面測試）。</summary>
    [TestMethod]
    public void Given_SvgWithEntityFreeW3cDoctype_When_TryRasterizeToPng_Then_SucceedsAndPreservesStroke()
    {
        // Arrange
        const string svg =
            "<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">" +
            "<svg xmlns='http://www.w3.org/2000/svg' width='48' height='48' viewBox='0 0 48 48' fill='none' stroke='#DC2626' stroke-width='4'>" +
            "<rect x='6' y='6' width='36' height='36'/></svg>";
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 48, heightPx: 48, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int centerIdx = ((24 * decoded.Width) + 24) * 4;
        Assert.AreEqual((byte)0, decoded.RgbaPixels[centerIdx + 3], "Unfilled interior must stay transparent.");
    }

    /// <summary>測試含 DTD ENTITY 實體宣告之惡意 SVG 於光柵化時應立即拒絕並回傳 false（XXE 安全防禦反面測試）。</summary>
    [TestMethod]
    public void Given_SvgContainingDtdEntityDeclaration_When_TryRasterizeToPng_Then_ReturnsFalseAndNullOutput()
    {
        // Arrange
        const string maliciousSvg =
            "<!DOCTYPE svg [<!ENTITY xxe \"boom\">]>" +
            "<svg xmlns='http://www.w3.org/2000/svg' width='32' height='32'><text x='4' y='16'>&xxe;</text></svg>";
        byte[] svgBytes = Encoding.UTF8.GetBytes(maliciousSvg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 32, heightPx: 32, out byte[]? pngBytes);

        // Assert
        Assert.IsFalse(ok);
        Assert.IsNull(pngBytes);
    }

    /// <summary>測試 150 DPI JPEG 頁面光柵化於暖機後重用執行緒工作區與 ArrayPool，不再配置雙倍 16 MB LOH 像素陣列（記憶體紀律驗證）。</summary>
    [TestMethod]
    public async Task Given_WarmedUpRasterizer_When_RasterizePageAsyncJpeg150Dpi_Then_EliminatesLohRgbaSurfaceAllocations()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("0F172A").Padding(24).Text(t => t.Span("ZeroLohJpegTest").Color("FFFFFF").FontSize(16)))
            .ToBytes();
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdf, [1]);
        var input = new PdfPageRenderInput(1, 1, scenes[0], pdf);
        var opts = new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Jpeg, Quality = 90 };
        _ = await MorionPdfRasterizer.Default.RasterizePageAsync(input, opts);
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        // Act
        PdfRasterizedPage page = await MorionPdfRasterizer.Default.RasterizePageAsync(input, opts);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Assert
        Assert.IsTrue(page.ImageBytes.Length > 100);
        Assert.AreEqual((byte)0xFF, page.ImageBytes[0]);
        Assert.IsTrue(allocatedBytes < 1_500_000L, $"Expected steady-state 150 DPI JPEG allocation < 1.5 MB, actual={allocatedBytes:N0} B.");
    }

    /// <summary>測試非 8 倍數像素寬度（91 像素）影像透過 SIMD 與純量尾端混合掃描時，能精準區分閾值邊界並回傳正確變動像素數（SIMD 邊界測試）。</summary>
    [TestMethod]
    public void Given_OddDimensionsWithThresholdBoundaryDeltas_When_ComputeDiff_Then_CountsExactPixelsAcrossSimdAndScalarTail()
    {
        // Arrange
        const int width = 13;
        const int height = 7;
        byte[] left = new byte[width * height * 4];
        for (int i = 0; i < left.Length; i += 4)
        {
            left[i] = 100;
            left[i + 1] = 120;
            left[i + 2] = 140;
            left[i + 3] = 255;
        }

        byte[] right = (byte[])left.Clone();
        right[0] = 104;
        right[4] = 105;
        right[(40 * 4) + 1] = 115;
        right[(90 * 4) + 2] = 149;

        // Act
        PdfImagePixelDiffResult diff = PdfPixelDiffEngine.ComputeDiff(
            left, width, height,
            right, width, height,
            pixelDeltaThreshold: 4,
            maxHeatmapEdgePx: 64);

        // Assert
        Assert.IsTrue(diff.DimensionsMatch);
        Assert.AreEqual(3L, diff.ChangedPixels);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(diff.HeatmapPngBytes, out DocumentRgbaImage? heatmap));
        Assert.IsNotNull(heatmap);
        Assert.AreEqual(width, heatmap.Width);
        Assert.AreEqual(height, heatmap.Height);
    }
}
