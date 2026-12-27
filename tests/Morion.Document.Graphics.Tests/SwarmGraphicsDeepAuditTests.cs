using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Graphics</c> 全模組深度稽核修正之回歸單元測試套件：
/// 涵蓋 <see cref="MorionDocumentGraphicsBootstrap"/>、<see cref="MorionGraphicsImageCodecProvider"/>、
/// <see cref="MorionGraphicsImageEffectProvider"/>、<see cref="MorionSvgRasterizerProvider"/>、
/// <see cref="MorionPdfRasterizer"/>、<see cref="PdfAtomicPngWriter"/>、<see cref="PdfPixelDiffEngine"/> 與 <see cref="PdfGraphics"/>。
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SwarmGraphicsDeepAuditTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "SwarmGraphicsDeepAuditTests");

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

    #region Bootstrap 與 Provider 契約驗證

    /// <summary>測試 MorionDocumentGraphicsBootstrap.Register 傳入自訂 IDocumentSvgRasterizerProvider 時能成功抽換 SVG 光柵化器（正面測試）。</summary>
    [TestMethod]
    public void Given_CustomSvgRasterizer_When_RegisterOnBootstrap_Then_ReplacesRegisteredSvgRasterizerProvider()
    {
        // Arrange
        var customSvgProvider = new StubSvgRasterizerProvider();

        // Act
        MorionDocumentGraphicsBootstrap.Register(svgRasterizer: customSvgProvider);

        // Assert
        Assert.AreSame(customSvgProvider, DocumentGraphicsRegistry.SvgRasterizerProvider);
    }

    /// <summary>測試 MorionGraphicsImageCodecProvider.Resize 收到長度不足之 RGBA 緩衝區時應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_TruncatedRgbaBuffer_When_CodecProviderResize_Then_ThrowsArgumentException()
    {
        // Arrange
        var brokenImage = new DocumentRgbaImage(Width: 10, Height: 10, RgbaPixels: new byte[64], HasNonOpaqueAlpha: false);
        MorionGraphicsImageCodecProvider sut = MorionGraphicsImageCodecProvider.Default;

        // Act
        Action act = () => sut.Resize(brokenImage, targetWidth: 5, targetHeight: 5);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 MorionGraphicsImageCodecProvider.EncodePng 收到非正數寬度時應拋出 ArgumentOutOfRangeException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_ZeroWidthRgbaImage_When_CodecProviderEncodePng_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var invalidImage = new DocumentRgbaImage(Width: 0, Height: 8, RgbaPixels: new byte[32], HasNonOpaqueAlpha: false);
        MorionGraphicsImageCodecProvider sut = MorionGraphicsImageCodecProvider.Default;

        // Act
        Action act = () => sut.EncodePng(invalidImage);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 MorionGraphicsImageCodecProvider.EncodeJpeg 對純紅影像編碼再解碼後保持正確紅藍通道順序（正面色彩保真測試）。</summary>
    [TestMethod]
    public void Given_PureRedRgbaImage_When_CodecProviderEncodeJpegAndTryDecode_Then_PreservesRedChannelWithoutSwap()
    {
        // Arrange
        DocumentRgbaImage redImage = CreateSolidDocumentRgba(16, 16, r: 240, g: 20, b: 15, a: 255);
        MorionGraphicsImageCodecProvider sut = MorionGraphicsImageCodecProvider.Default;

        // Act
        byte[] jpegBytes = sut.EncodeJpeg(redImage, quality: 95);

        // Assert
        Assert.IsTrue(sut.TryDecode(jpegBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int centerOffset = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.IsTrue(decoded.RgbaPixels[centerOffset] > 200, "Red channel should stay high.");
        Assert.IsTrue(decoded.RgbaPixels[centerOffset + 2] < 50, "Blue channel should stay low.");
    }

    #endregion

    #region 影像特效 MorionGraphicsImageEffectProvider 驗證

    /// <summary>測試 MorionGraphicsImageEffectProvider.Apply 收到無效 Opacity 選項時應拋出 ArgumentException（反面驗證測試）。</summary>
    [TestMethod]
    public void Given_InvalidOpacityOption_When_ImageEffectProviderApply_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(16, 16, 100, 150, 200, 255);
        var invalidOptions = new DocumentImageEffectOptions { Opacity = 1.8 };
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        Action act = () => sut.Apply(sourcePng, invalidOptions);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 MorionGraphicsImageEffectProvider.Apply 收到無法解碼的位元組時應安全回傳原陣列而不拋出例外（邊界防禦測試）。</summary>
    [TestMethod]
    public void Given_UndecodableBytes_When_ImageEffectProviderApply_Then_ReturnsOriginalBytesUnchanged()
    {
        // Arrange
        byte[] arbitraryBytes = [0x01, 0x02, 0x03, 0x04, 0x05];
        var options = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard);
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        byte[] result = sut.Apply(arbitraryBytes, options);

        // Assert
        Assert.AreSame(arbitraryBytes, result);
    }

    /// <summary>測試 MorionGraphicsImageEffectProvider.Apply 在大陰影偏移量（超出 144px）時能自動夾限並成功輸出含陰影 PNG（回歸測試）。</summary>
    [TestMethod]
    public void Given_LargeShadowOffsets_When_ImageEffectProviderApply_Then_ClampsOffsetsAndProducesExpandedShadowPng()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(24, 24, 30, 120, 220, 255);
        var options = new DocumentImageEffectOptions
        {
            DropShadow = true,
            ShadowBlurPx = 6.0,
            ShadowOffsetX = 240,
            ShadowOffsetY = -240,
            ShadowOpacity = 0.5
        };
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        byte[] outputPng = sut.Apply(sourcePng, options);

        // Assert
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(outputPng, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.IsTrue(decoded.Width > 24 && decoded.Height > 24);
    }

    /// <summary>測試圓形遮罩（ImageShapeMask.Circle）能將四角裁切為透明並保留中心原始色彩通道（Switch 分支與非空操作驗證）。</summary>
    [TestMethod]
    public void Given_CircleShapeMask_When_ImageEffectProviderApply_Then_CornersBecomeTransparentAndCenterPreservesColor()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(32, 32, r: 220, g: 40, b: 60, a: 255);
        var options = new DocumentImageEffectOptions { ShapeMask = ImageShapeMask.Circle };
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        byte[] outputPng = sut.Apply(sourcePng, options);

        // Assert
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(outputPng, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.AreEqual((byte)0, decoded.RgbaPixels[3], "Top-left corner alpha must be 0.");
        int center = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.AreEqual((byte)220, decoded.RgbaPixels[center]);
        Assert.AreEqual((byte)40, decoded.RgbaPixels[center + 1]);
        Assert.AreEqual((byte)60, decoded.RgbaPixels[center + 2]);
        Assert.AreEqual((byte)255, decoded.RgbaPixels[center + 3]);
    }

    /// <summary>測試手撕紙邊緣（ImageRoughEdgeStyle.TornPaper）能實際擾動邊緣像素透明度而非空操作（特效真實性驗證）。</summary>
    [TestMethod]
    public void Given_TornPaperRoughEdge_When_ImageEffectProviderApply_Then_ProducesNonUniformEdgeTransparency()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(48, 48, r: 40, g: 160, b: 90, a: 255);
        var options = new DocumentImageEffectOptions
        {
            RoughEdgeStyle = ImageRoughEdgeStyle.TornPaper,
            RoughEdgeAmplitudePx = 8.0,
            RoughEdgeFrequency = 4.0,
            NoiseSeed = 42
        };
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        byte[] outputPng = sut.Apply(sourcePng, options);

        // Assert
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(outputPng, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        bool hasTransparentBorderPixel = false;
        for (int x = 0; x < decoded.Width; x++)
        {
            if (decoded.RgbaPixels[(x * 4) + 3] < 255)
            {
                hasTransparentBorderPixel = true;
                break;
            }
        }

        Assert.IsTrue(hasTransparentBorderPixel, "TornPaper rough edge must modulate border alpha.");
    }

    /// <summary>測試雙色線性漸層疊加與懷舊色調（Sepia）及半透明度能正確改變像素 RGB 與 Alpha（特效色彩與透明度驗證）。</summary>
    [TestMethod]
    public void Given_LinearGradientSepiaAndHalfOpacity_When_ImageEffectProviderApply_Then_ModifiesRgbAndHalvesAlpha()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPng(20, 20, r: 40, g: 100, b: 210, a: 255);
        var options = new DocumentImageEffectOptions
        {
            ColorTonePreset = ImageColorTonePreset.Sepia,
            GradientOverlayStyle = ImageGradientOverlayStyle.Linear,
            GradientStartColorHex = "#FF6600",
            GradientEndColorHex = "#0033CC",
            GradientOpacity = 0.35,
            Opacity = 0.5
        };
        MorionGraphicsImageEffectProvider sut = MorionGraphicsImageEffectProvider.Default;

        // Act
        byte[] outputPng = sut.Apply(sourcePng, options);

        // Assert
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(outputPng, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        int center = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.AreNotEqual((byte)210, decoded.RgbaPixels[center + 2], "Sepia + gradient must transform original blue channel.");
        Assert.IsTrue(decoded.RgbaPixels[center + 3] is >= 120 and <= 135, "Alpha should be scaled to ~50%.");
    }

    #endregion

    #region SVG 光柵化 MorionSvgRasterizerProvider 驗證

    /// <summary>測試 MorionSvgRasterizerProvider.TryRasterizeToPng 收到非 SVG 位元組時應回傳 false 而非空白 PNG（反面回歸測試）。</summary>
    [TestMethod]
    public void Given_MalformedNonSvgBytes_When_TryRasterizeToPng_Then_ReturnsFalseAndNullOutput()
    {
        // Arrange
        byte[] invalidBytes = Encoding.UTF8.GetBytes("<html><body>not an svg</body></html>");
        MorionSvgRasterizerProvider sut = MorionSvgRasterizerProvider.Default;

        // Act
        bool ok = sut.TryRasterizeToPng(invalidBytes, widthPx: 128, heightPx: 128, out byte[]? pngBytes);

        // Assert
        Assert.IsFalse(ok);
        Assert.IsNull(pngBytes);
    }

    /// <summary>測試無背景之圓形 SVG 光柵化為 PNG 時能保留四角透明 Alpha，且維持原始長寬比（透明背景與比例回歸測試）。</summary>
    [TestMethod]
    public void Given_TransparentWideSvg_When_TryRasterizeToPng_Then_PreservesTransparentCornersAndAspectRatio()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100" viewBox="0 0 200 100">
              <circle cx="100" cy="50" r="40" fill="#10B981" />
            </svg>
            """;
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);
        MorionSvgRasterizerProvider sut = MorionSvgRasterizerProvider.Default;

        // Act
        bool ok = sut.TryRasterizeToPng(svgBytes, widthPx: 200, heightPx: 100, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.AreEqual(200, decoded.Width);
        Assert.AreEqual(100, decoded.Height);
        Assert.AreEqual((byte)0, decoded.RgbaPixels[3], "Corner outside SVG circle must stay transparent.");
        int center = ((decoded.Height / 2) * decoded.Width + (decoded.Width / 2)) * 4;
        Assert.AreEqual((byte)255, decoded.RgbaPixels[center + 3], "Circle center must be opaque.");
    }

    /// <summary>測試小尺寸圖示 SVG（12x12）不會被強制放大為 16x16（小尺寸圖示精確度回歸測試）。</summary>
    [TestMethod]
    public void Given_SmallTwelvePixelIconSvg_When_TryRasterizeToPng_Then_PreservesExactTwelveByTwelveDimensions()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="12" height="12" viewBox="0 0 12 12">
              <rect x="1" y="1" width="10" height="10" fill="#0F6CBD" />
            </svg>
            """;
        MorionSvgRasterizerProvider sut = MorionSvgRasterizerProvider.Default;

        // Act
        bool ok = sut.TryRasterizeToPng(Encoding.UTF8.GetBytes(svg), widthPx: 12, heightPx: 12, out byte[]? pngBytes);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsNotNull(pngBytes);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(pngBytes, out DocumentRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.AreEqual(12, decoded.Width);
        Assert.AreEqual(12, decoded.Height);
    }

    #endregion

    #region MorionPdfRasterizer 場景渲染回歸驗證

    /// <summary>測試 PdfPageRenderScene 背景設為 "#transparent" 且內嵌 SVG 影像時，能保留透明背景並繪出向量 SVG 圖元（回歸測試）。</summary>
    [TestMethod]
    public void Given_SceneWithHashTransparentBackgroundAndEmbeddedSvgImage_When_RenderSceneToRgba_Then_RendersSvgOverTransparentCanvas()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes(
            """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 80 80"><rect x="10" y="10" width="60" height="60" fill="#DC2626"/></svg>""");
        var svgImage = new PdfRenderImage(
            EncodedBytes: svgBytes,
            MimeType: "image/svg+xml",
            NaturalWidthPx: 80,
            NaturalHeightPx: 80,
            LeftPt: 10,
            TopPt: 10,
            WidthPt: 60,
            HeightPt: 60,
            Opacity: 1.0,
            DrawOrder: 1);
        var scene = new PdfPageRenderScene(
            PageNumber: 1,
            WidthPt: 100,
            HeightPt: 100,
            BackgroundColorHex: "#transparent",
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
        Assert.AreEqual(100, bounds.Width);
        Assert.AreEqual(100, bounds.Height);
        Assert.AreEqual((byte)0, rgba[3], "Top-left background pixel must remain transparent.");
        int center = ((50 * bounds.Width) + 50) * 4;
        Assert.IsTrue(rgba[center] > 180 && rgba[center + 3] == 255, "Embedded SVG red square must be rendered.");
    }

    /// <summary>測試含 PDF 子集前綴字型名稱、CJK 字元、旋轉角度與箭頭線段之場景能正確繪製非空白筆畫（文字旋轉與字型正規化回歸測試）。</summary>
    [TestMethod]
    public void Given_RotatedSubsetFontAndCjkRunsWithThickArrow_When_RenderSceneToRgba_Then_DrawsInkPixelsWithoutCrash()
    {
        // Arrange
        var runs = new[]
        {
            new PdfRenderTextRun("ABCDEF+Helvetica Title", 20, 20, 160, 36, 33, 14, true, false, false, "0F172A", "ABCDEF+Helvetica-Bold", 1.0, 0.0, 1),
            new PdfRenderTextRun("旋轉繁體中文水印", 60, 90, 170, 108, 104, 15, false, false, false, "1D4ED8", "ABCDEF+Times-Roman", 0.9, -45.0, 2)
        };
        var arrow = new PdfRenderRule(20, 150, 160, 150, "DC2626", WidthPt: 6.0, HasArrowHead: true, DrawOrder: 3);
        var scene = new PdfPageRenderScene(1, 200, 200, "FFFFFF", null, 0, null, runs, [], [arrow], [], []);
        var options = new PdfRasterizationOptions { Dpi = 96.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        int nonWhitePixels = CountNonWhitePixels(rgba, bounds.Width, bounds.Height);
        Assert.IsTrue(nonWhitePixels > 250, $"Expected >250 non-white ink pixels, actual={nonWhitePixels}.");
    }

    /// <summary>測試極低縮圖解析度（18 DPI，字級小於 4px）時仍能透過向量字形路徑縮放輸出可見文字筆畫（極端 DPI 回歸測試）。</summary>
    [TestMethod]
    public void Given_ThumbnailLowDpiScene_When_RenderSceneToRgba_Then_VectorOutlineScalingProducesVisibleText()
    {
        // Arrange
        var run = new PdfRenderTextRun("MicroText", 12, 20, 140, 34, 31, 12.0, true, false, false, "000000", "Helvetica-Bold", 1.0, 0.0, 1);
        var scene = new PdfPageRenderScene(1, 200, 100, "FFFFFF", null, 0, null, [run], [], [], [], []);
        var options = new PdfRasterizationOptions { Dpi = 18.0, Format = PdfRasterImageFormat.RawRgba32 };

        // Act
        (byte[] rgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(scene, options);

        // Assert
        Assert.IsTrue(CountNonWhitePixels(rgba, bounds.Width, bounds.Height) > 0, "Thumbnail DPI text should still produce visible anti-aliased pixels.");
    }

    #endregion

    #region PdfAtomicPngWriter、PdfPixelDiffEngine 與 PdfGraphics 邊界驗證

    /// <summary>測試 PdfAtomicPngWriter.TryDecodeRgbaFromPngFile 讀取不存在路徑時回傳 false 且不拋出例外（Try* 無例外規範測試）。</summary>
    [TestMethod]
    public void Given_NonExistentFilePath_When_TryDecodeRgbaFromPngFile_Then_ReturnsFalseWithoutThrowing()
    {
        // Arrange
        string missingPath = Path.Combine(TempRoot, "does_not_exist.png");

        // Act
        bool decoded = PdfAtomicPngWriter.TryDecodeRgbaFromPngFile(missingPath, out byte[] rgba, out int width, out int height);

        // Assert
        Assert.IsFalse(decoded);
        Assert.AreEqual(0, rgba.Length);
        Assert.AreEqual(0, width);
        Assert.AreEqual(0, height);
    }

    /// <summary>測試 PdfPixelDiffEngine.ComputeDiff 在極端長寬比與超大 maxHeatmapEdgePx 時不會發生 32 位元整數溢位（溢位回歸測試）。</summary>
    [TestMethod]
    public void Given_ExtremeAspectMismatchAndHugeMaxHeatmapEdge_When_ComputeDiff_Then_ClampsSafelyWithoutOverflow()
    {
        // Arrange
        byte[] wideLeft = new byte[5000 * 1 * 4];
        byte[] tallRight = new byte[1 * 5000 * 4];

        // Act
        PdfImagePixelDiffResult diff = PdfPixelDiffEngine.ComputeDiff(
            wideLeft, leftW: 5000, leftH: 1,
            tallRight, rightW: 1, rightH: 5000,
            pixelDeltaThreshold: 4,
            maxHeatmapEdgePx: 100_000);

        // Assert
        Assert.IsFalse(diff.DimensionsMatch);
        Assert.AreEqual(5000L, diff.ChangedPixels);
        Assert.IsTrue(MorionGraphicsImageCodecProvider.Default.TryDecode(diff.HeatmapPngBytes, out DocumentRgbaImage? heatmap));
        Assert.IsNotNull(heatmap);
        Assert.IsTrue(heatmap.Width <= 4096 && heatmap.Height <= 4096);
    }

    /// <summary>測試 PdfPixelDiffEngine.ComputeDiff 能精確偵測僅 Alpha 通道差異的像素（Alpha 差異比對測試）。</summary>
    [TestMethod]
    public void Given_ImagesDifferingOnlyInAlphaChannel_When_ComputeDiff_Then_ReportsExactChangedPixelCount()
    {
        // Arrange
        byte[] left = CreateSolidDocumentRgba(4, 4, 120, 120, 120, 255).RgbaPixels;
        byte[] right = (byte[])left.Clone();
        right[3] = 128;
        right[7] = 64;

        // Act
        PdfImagePixelDiffResult diff = PdfPixelDiffEngine.ComputeDiff(left, 4, 4, right, 4, 4, pixelDeltaThreshold: 4);

        // Assert
        Assert.IsTrue(diff.DimensionsMatch);
        Assert.AreEqual(2L, diff.ChangedPixels);
        Assert.AreEqual(12.5, diff.DiffPercentage, delta: 0.001);
    }

    /// <summary>測試 PdfGraphics.ComparePagesAsync 傳入非正數 maxHeatmapEdgePx 時應立即拋出 ArgumentOutOfRangeException（反面參數防禦測試）。</summary>
    [TestMethod]
    public async Task Given_NonPositiveMaxHeatmapEdge_When_ComparePagesAsync_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Text("Page"))
            .ToBytes();

        // Act
        Func<Task> act = async () => await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, maxHeatmapEdgePx: 0);

        // Assert
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region 測試輔助方法與替身

    private static DocumentRgbaImage CreateSolidDocumentRgba(int width, int height, byte r, byte g, byte b, byte a)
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

        return new DocumentRgbaImage(width, height, pixels, HasNonOpaqueAlpha: a < 255);
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a) =>
        MorionGraphicsImageCodecProvider.Default.EncodePng(CreateSolidDocumentRgba(width, height, r, g, b, a));

    private static int CountNonWhitePixels(byte[] rgba, int width, int height)
    {
        int count = 0;
        int total = width * height * 4;
        for (int i = 0; i < total; i += 4)
        {
            if (rgba[i] < 248 || rgba[i + 1] < 248 || rgba[i + 2] < 248)
            {
                count++;
            }
        }

        return count;
    }

    private sealed class StubSvgRasterizerProvider : IDocumentSvgRasterizerProvider
    {
        public bool TryRasterizeToPng(ReadOnlySpan<byte> svgBytes, int widthPx, int heightPx, [NotNullWhen(true)] out byte[]? pngBytes)
        {
            pngBytes = CreateSolidPng(Math.Max(1, widthPx), Math.Max(1, heightPx), 0, 200, 100, 255);
            return true;
        }
    }

    #endregion
}
