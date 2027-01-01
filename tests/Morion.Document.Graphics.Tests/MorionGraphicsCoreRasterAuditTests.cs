using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 針對升級至 <c>Morion.Graphics 1.1.0</c> 並深度稽核修正後之回歸測試套件：
/// 驗證 SVG 多 <c>&lt;tspan&gt;</c> Z 軸順序、獨立樣式與混排文字、PDF 內嵌 SVG 正規化、
/// 單次解碼影像特效路徑、工作區租借例外防護與池化 PNG 原子寫檔。
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MorionGraphicsCoreRasterAuditTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "MorionGraphicsCoreRasterAuditTests");

    /// <summary>每個測試執行前建立乾淨暫存資料夾並還原預設圖形提供者。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
        if (Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }

        Directory.CreateDirectory(TempRoot);
    }

    /// <summary>每個測試結束後還原預設圖形提供者並清理暫存目錄。</summary>
    [TestCleanup]
    public void Cleanup()
    {
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
        if (!Directory.Exists(TempRoot))
        {
            return;
        }

        try
        {
            Directory.Delete(TempRoot, recursive: true);
        }
        catch
        {
            // Ignore transient OS handle release delays during test cleanup.
        }
    }

    /// <summary>測試多 <c>&lt;tspan&gt;</c> 的 <c>&lt;text&gt;</c> 後方接續遮蔽矩形時，展開後仍維持原始 Z 軸順序並被藍色矩形完全遮蔽。</summary>
    [TestMethod]
    public void Given_MultiTspanTextFollowedByOccludingRect_When_TryRasterizeToPng_Then_PreservesZOrderAndOccludesText()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="120" viewBox="0 0 200 120">
              <text x="20" y="50" font-size="24" fill="#DC2626">
                <tspan x="20" dy="0">RED</tspan>
                <tspan x="20" dy="28">LINE2</tspan>
              </text>
              <rect x="0" y="0" width="200" height="120" fill="#1D4ED8" />
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 120, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int nonBluePixels = 0;
        for (int i = 0; i < decoded.RgbaPixels.Length; i += 4)
        {
            if (decoded.RgbaPixels[i] > 60 || decoded.RgbaPixels[i + 2] < 180)
            {
                nonBluePixels++;
            }
        }

        Assert.AreEqual(0, nonBluePixels, $"Expanded tspan nodes must stay behind the occluding blue rect (leaked={nonBluePixels}).");
    }

    /// <summary>測試各 <c>&lt;tspan&gt;</c> 具獨立 <c>fill</c> 與字級時，展開後仍能保留各自色彩並繪製上下兩行文字。</summary>
    [TestMethod]
    public void Given_MultiTspanTextWithPerSpanFillAndOwnFontSize_When_TryRasterizeToPng_Then_PreservesSpanColorsAndRendersBothLines()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="160" height="100" viewBox="0 0 160 100">
              <text x="10" y="36" font-size="24">
                <tspan x="10" dy="0" fill="#DC2626" font-size="22">AAA</tspan>
                <tspan x="10" dy="36" fill="#16A34A" font-size="26">BBB</tspan>
              </text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 160, heightPx: 100, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int topRedPixels = CountMatchingPixels(decoded, 0, decoded.Height / 2, static (r, g, b, a) => a > 128 && r > 180 && g < 80);
        int bottomGreenPixels = CountMatchingPixels(decoded, decoded.Height / 2, decoded.Height, static (r, g, b, a) => a > 128 && g > 130 && r < 80);
        Assert.IsTrue(topRedPixels > 10, $"Expected red pixels in top half for first tspan, actual={topRedPixels}.");
        Assert.IsTrue(bottomGreenPixels > 10, $"Expected green pixels in bottom half for second tspan, actual={bottomGreenPixels}.");
    }

    /// <summary>測試 <c>&lt;text&gt;</c> 同時含有前置文字內容與子 <c>&lt;tspan&gt;</c> 節點時，兩者皆會被保留並正確光柵化。</summary>
    [TestMethod]
    public void Given_MixedTextContentAndTspanChild_When_TryRasterizeToPng_Then_RendersBothLeadTextAndTspan()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="180" height="80" viewBox="0 0 180 80">
              <text x="10" y="45" font-size="22" fill="#1D4ED8">Lead <tspan fill="#DC2626">Tail</tspan></text>
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        bool ok = MorionSvgRasterizerProvider.Default.TryRasterizeToPng(svgBytes, widthPx: 180, heightPx: 80, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int bluePixels = CountMatchingPixels(decoded, 0, decoded.Height, static (r, g, b, a) => a > 128 && b > 170 && r < 80);
        int redPixels = CountMatchingPixels(decoded, 0, decoded.Height, static (r, g, b, a) => a > 128 && r > 170 && b < 80);
        Assert.IsTrue(bluePixels > 10, $"Expected blue lead text pixels, actual={bluePixels}.");
        Assert.IsTrue(redPixels > 10, $"Expected red tspan text pixels, actual={redPixels}.");
    }

    /// <summary>測試 PDF 場景內嵌含 <c>text-anchor="middle"</c> 與多 <c>&lt;tspan&gt;</c> 的 SVG 影像時，會先正規化文字節點並繪出紅色筆畫。</summary>
    [TestMethod]
    public void Given_EmbeddedSvgWithTspanAndTextAnchorMiddleInPdfScene_When_RenderSceneToRgba_Then_RendersNormalizedSvgText()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes(
            """<svg xmlns="http://www.w3.org/2000/svg" width="120" height="90" viewBox="0 0 120 90"><text x="60" y="36" text-anchor="middle" font-size="20" fill="#DC2626"><tspan x="60" dy="0">SVG</tspan><tspan x="60" dy="26">PDF</tspan></text></svg>""");
        var svgImage = new PdfRenderImage(
            EncodedBytes: svgBytes,
            MimeType: "image/svg+xml",
            NaturalWidthPx: 120,
            NaturalHeightPx: 90,
            LeftPt: 10,
            TopPt: 10,
            WidthPt: 120,
            HeightPt: 90,
            Opacity: 1.0,
            DrawOrder: 1);
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 140,
            HeightPt: 110,
            BackgroundColorHex: "FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0,
            BackgroundImage: null,
            TextRuns: [],
            Rectangles: [],
            Rules: [],
            Images: [svgImage],
            Paths: []);
        var options = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        int redInkPixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 180 && rgba[i + 1] < 90 && rgba[i + 2] < 90)
            {
                redInkPixels++;
            }
        }

        Assert.AreEqual(140, bounds.Width);
        Assert.AreEqual(110, bounds.Height);
        Assert.IsTrue(redInkPixels > 20, $"Expected >20 normalized SVG red ink pixels inside PDF scene, actual={redInkPixels}.");
    }

    /// <summary>測試單次解碼路徑套用圓角卡片預設後，仍能產生具透明圓角邊界的有效 PNG。</summary>
    [TestMethod]
    public void Given_ValidPngAndRoundedCardPreset_When_ImageEffectProviderApplySingleDecode_Then_ProducesTransparentCornerPng()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(32, 32, r: 30, g: 120, b: 220, a: 255);
        var options = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard);

        // Act
        byte[] outputPng = MorionGraphicsImageEffectProvider.Default.Apply(sourcePng, options);

        // Assert
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(outputPng, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.AreEqual((byte)0, decoded.RgbaPixels[3], "Top-left corner pixel must be transparent after RoundedCard mask.");
        Assert.IsTrue(decoded.Width >= 32 && decoded.Height >= 32);
    }

    /// <summary>測試 <see cref="MorionGraphicsImageEffectProvider.Apply"/> 收到空陣列時，應直接回傳同一參考物件而不拋出例外。</summary>
    [TestMethod]
    public void Given_EmptyByteArray_When_ImageEffectProviderApply_Then_ReturnsSameEmptyArray()
    {
        // Arrange
        byte[] empty = [];
        var options = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard);

        // Act
        byte[] result = MorionGraphicsImageEffectProvider.Default.Apply(empty, options);

        // Assert
        Assert.AreSame(empty, result);
    }

    /// <summary>測試執行緒區域 PDF 工作區於非法超大尺寸租借拋出例外後，後續正常租借仍可成功取得可用緩衝區。</summary>
    [TestMethod]
    public void Given_OversizedWorkspaceRentFailure_When_RentPdfCalledAgain_Then_WorkspaceRemainsUsable()
    {
        // Arrange
        using (WorkspaceLease warmup = GraphicsRenderWorkspacePool.RentPdf(16, 16))
        {
            Assert.AreEqual(16, warmup.Backend.Width);
        }

        // Act
        InvalidOperationException ex = Assert.ThrowsException<InvalidOperationException>(
            static () => GraphicsRenderWorkspacePool.RentPdf(int.MaxValue, int.MaxValue));
        using WorkspaceLease recovered = GraphicsRenderWorkspacePool.RentPdf(24, 18);

        // Assert
        Assert.IsNotNull(ex);
        Assert.AreEqual(24, recovered.Backend.Width);
        Assert.AreEqual(18, recovered.Backend.Height);
    }

    /// <summary>測試 <see cref="PdfAtomicPngWriter.SaveRgbaToPngFile"/> 透過池化緩衝寫入器原子寫檔後可完整往返解碼。</summary>
    [TestMethod]
    public void Given_SolidRgbaBuffer_When_SaveRgbaToPngFile_Then_AtomicallyWritesDecodablePng()
    {
        // Arrange
        byte[] rgba = CreateSolidRgba(12, 10, r: 24, g: 144, b: 255, a: 255);
        string targetPath = Path.Combine(TempRoot, "pooled-atomic.png");

        // Act
        string savedPath = PdfAtomicPngWriter.SaveRgbaToPngFile(rgba, width: 12, height: 10, targetPath);

        // Assert
        Assert.AreEqual(Path.GetFullPath(targetPath), savedPath);
        Assert.IsTrue(PdfAtomicPngWriter.TryDecodeRgbaFromPngFile(savedPath, out byte[] decoded, out int w, out int h));
        Assert.AreEqual(12, w);
        Assert.AreEqual(10, h);
        Assert.AreEqual((byte)24, decoded[0]);
        Assert.AreEqual((byte)144, decoded[1]);
        Assert.AreEqual((byte)255, decoded[2]);
        Assert.AreEqual((byte)255, decoded[3]);
    }

    private static int CountMatchingPixels(
        DocumentRgbaImage image,
        int yStartInclusive,
        int yEndExclusive,
        Func<byte, byte, byte, byte, bool> predicate)
    {
        int count = 0;
        byte[] pixels = image.RgbaPixels;
        for (int y = yStartInclusive; y < yEndExclusive; y++)
        {
            int rowBase = y * image.Width * 4;
            for (int x = 0; x < image.Width; x++)
            {
                int o = rowBase + (x * 4);
                if (predicate(pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static byte[] CreateSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            int o = i * 4;
            pixels[o] = r;
            pixels[o + 1] = g;
            pixels[o + 2] = b;
            pixels[o + 3] = a;
        }

        return pixels;
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a) =>
        MorionGraphicsImageCodecProvider.Default.EncodePng(
            new DocumentRgbaImage(width, height, CreateSolidRgba(width, height, r, g, b, a), HasNonOpaqueAlpha: a < 255));
}
