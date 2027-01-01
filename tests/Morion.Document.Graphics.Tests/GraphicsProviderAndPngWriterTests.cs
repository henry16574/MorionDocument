using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Graphics</c> 之 <see cref="MorionGraphicsImageEffectProvider"/>、<see cref="PdfAtomicPngWriter"/> 與 <see cref="PdfGraphics.ReleasePooledWorkspaces"/> 正反面與資源釋放行為。
/// </summary>
[TestClass]
public sealed class GraphicsProviderAndPngWriterTests
{
    /// <summary>
    /// 測試 <see cref="MorionGraphicsImageEffectProvider.CanProcess"/> 傳入合法 PNG 位元組時應回傳 true，並可套用色調效果（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidPngBytes_When_MorionGraphicsImageEffectProviderCanProcessAndApply_Then_ReturnsTrueAndProducesProcessedImage()
    {
        // Arrange
        byte[] rgba =
        [
            255, 0, 0, 255,   0, 255, 0, 255,
            0, 0, 255, 255,   255, 255, 255, 255
        ];
        byte[] png = PdfAtomicPngWriter.EncodeRgbaToPngBytes(rgba, 2, 2);
        var provider = new MorionGraphicsImageEffectProvider();
        var options = new DocumentImageEffectOptions { Brightness = 0.05, Contrast = 0.05 };

        // Act
        bool canProcess = provider.CanProcess(png);
        byte[] processed = provider.Apply(png, options);

        // Assert
        Assert.IsTrue(canProcess);
        Assert.IsNotNull(processed);
        Assert.IsTrue(processed.Length > 20);
    }

    /// <summary>
    /// 測試 <see cref="MorionGraphicsImageEffectProvider.CanProcess"/> 傳入空白或損毀標頭位元組時應安全回傳 false（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_EmptyOrInvalidImageHeader_When_MorionGraphicsImageEffectProviderCanProcess_Then_ReturnsFalse()
    {
        // Arrange
        var provider = new MorionGraphicsImageEffectProvider();
        byte[] invalid = [0x01, 0x02, 0x03];

        // Act
        bool canEmpty = provider.CanProcess(ReadOnlySpan<byte>.Empty);
        bool canInvalid = provider.CanProcess(invalid);

        // Assert
        Assert.IsFalse(canEmpty);
        Assert.IsFalse(canInvalid);
    }

    /// <summary>
    /// 測試 <see cref="PdfAtomicPngWriter"/> 將 RGBA 緩衝區編碼為 PNG 位元組、原子寫入檔案並完整解碼往返（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidRgbaBuffer_When_EncodeSaveAndTryDecodeRgbaFromPngFile_Then_RoundTripsExactDimensionsAndPixels()
    {
        // Arrange
        byte[] rgba =
        [
            16, 32, 64, 255,
            128, 160, 192, 255
        ];
        string tempPng = Path.Combine(Path.GetTempPath(), $"morion-atomic-{Guid.NewGuid():N}.png");

        try
        {
            // Act
            byte[] encoded = PdfAtomicPngWriter.EncodeRgbaToPngBytes(rgba, width: 2, height: 1);
            string savedPath = PdfAtomicPngWriter.SaveRgbaToPngFile(rgba, width: 2, height: 1, tempPng);
            bool decodedOk = PdfAtomicPngWriter.TryDecodeRgbaFromPngFile(savedPath, out byte[] decodedRgba, out int w, out int h);

            // Assert
            Assert.IsTrue(encoded.Length > 20);
            Assert.IsTrue(File.Exists(savedPath));
            Assert.IsTrue(decodedOk);
            Assert.AreEqual(2, w);
            Assert.AreEqual(1, h);
            CollectionAssert.AreEqual(rgba, decodedRgba);
        }
        finally
        {
            if (File.Exists(tempPng)) File.Delete(tempPng);
        }
    }

    /// <summary>
    /// 測試 <see cref="PdfAtomicPngWriter.EncodeRgbaToPngBytes"/> 傳入長度不足的 RGBA 陣列或非法寬高時應拋出例外（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_UndersizedRgbaBufferOrZeroDimension_When_EncodeRgbaToPngBytes_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] tooShort = [255, 0, 0];

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => PdfAtomicPngWriter.EncodeRgbaToPngBytes(new byte[16], 0, 2));
        Assert.ThrowsException<ArgumentException>(() => PdfAtomicPngWriter.EncodeRgbaToPngBytes(tooShort, 2, 2));
    }

    /// <summary>
    /// 測試呼叫 <see cref="PdfGraphics.ReleasePooledWorkspaces"/> 後，後續光柵化仍能正常重新租借並輸出 JPEG/PNG（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_WarmWorkspacePool_When_ReleasePooledWorkspacesAndToJpegAsyncCalled_Then_RendersCleanlyAfterRelease()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Padding(12).Text("PoolReleaseCheck"))
            .ToBytes();
        _ = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 72.0);

        // Act
        PdfGraphics.ReleasePooledWorkspaces();
        byte[] jpeg = await PdfGraphics.ToJpegAsync(pdf, page: 1, dpi: 72.0, quality: 85);

        // Assert
        Assert.IsTrue(jpeg.Length > 100);
        Assert.AreEqual((byte)0xFF, jpeg[0]);
        Assert.AreEqual((byte)0xD8, jpeg[1]);
    }

    /// <summary>
    /// 測試 <see cref="PdfPixelDiffEngine.CountChangedPixels"/> 於各種 SIMD 向量與純量尾端像素長度下與純量基準完全一致，且暖機後維持 0 bytes 託管配置（正面 SIMD 與零配置測試）
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(7)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(19)]
    public void Given_RgbaBuffersAcrossSimdTailLengths_When_CountChangedPixelsAfterWarmup_Then_MatchesScalarOracleWithZeroAllocation(int pixelCount)
    {
        // Arrange
        byte[] left = new byte[pixelCount * 4];
        byte[] right = new byte[pixelCount * 4];
        long expectedChanged = 0;
        for (int p = 0; p < pixelCount; p++)
        {
            int o = p * 4;
            left[o] = 50;
            left[o + 1] = 100;
            left[o + 2] = 150;
            left[o + 3] = 255;
            right[o] = (byte)(50 + (p % 7));
            right[o + 1] = 100;
            right[o + 2] = 150;
            right[o + 3] = 255;
            if (Math.Abs(left[o] - right[o]) > 4)
            {
                expectedChanged++;
            }
        }

        _ = PdfPixelDiffEngine.CountChangedPixels(left, right, pixelDeltaThreshold: 4);
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        long actualChanged = PdfPixelDiffEngine.CountChangedPixels(left, right, pixelDeltaThreshold: 4);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreEqual(expectedChanged, actualChanged);
        Assert.AreEqual(0L, allocated, "PdfPixelDiffEngine.CountChangedPixels SIMD 熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="PdfPixelDiffEngine.CountChangedPixels"/> 傳入長度不一致或非 4 倍數之 RGBA 緩衝區時應拋出 <see cref="ArgumentException"/>（反面邊界測試）
    /// </summary>
    [TestMethod]
    [DataRow(8, 12)]
    [DataRow(6, 6)]
    public void Given_MismatchedOrUnalignedRgbaSpans_When_CountChangedPixels_Then_ThrowsArgumentException(int leftBytes, int rightBytes)
    {
        // Arrange
        byte[] left = new byte[leftBytes];
        byte[] right = new byte[rightBytes];

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => PdfPixelDiffEngine.CountChangedPixels(left, right));
    }

    /// <summary>
    /// 測試具 <see cref="SynchronizationContext"/> 之前景 UI 執行緒呼叫 <see cref="MorionPdfRasterizer.RasterizePageAsync"/> 時卸載至背景執行緒且正確處理預先取消權杖（正反面非同步治理測試）
    /// </summary>
    [TestMethod]
    public void Given_ForegroundUiSynchronizationContext_When_RasterizePageAsyncCalled_Then_OffloadsAndHonorsPreCanceledToken()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Padding(8).Text("UiRasterOffload"))
            .ToBytes();
        var scenes = MorionDocument.ExtractPdfPageRenderScenes(pdf, [1]);
        var input = new PdfPageRenderInput(1, 1, scenes[0], pdf);
        var opts = new PdfRasterizationOptions { Dpi = 72.0, Format = PdfRasterImageFormat.Png };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        PdfRasterizedPage? rendered = null;
        bool preCanceledOk = false;
        Exception? err = null;

        var uiThread = new Thread(() =>
        {
            SynchronizationContext? prev = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                Task<PdfRasterizedPage> canceled = MorionPdfRasterizer.Default.RasterizePageAsync(input, opts, cts.Token);
                preCanceledOk = canceled.IsCanceled;
                rendered = MorionPdfRasterizer.Default.RasterizePageAsync(input, opts).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                err = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prev);
            }
        })
        {
            IsBackground = true
        };

        // Act
        uiThread.Start();
        bool joined = uiThread.Join(TimeSpan.FromSeconds(15));

        // Assert
        Assert.IsTrue(joined);
        Assert.IsNull(err, err?.ToString());
        Assert.IsTrue(preCanceledOk);
        Assert.IsNotNull(rendered);
        Assert.IsTrue(rendered.ImageBytes.Length > 50);
    }
}
