using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics.Tests;

/// <summary>
/// 驗證 <see cref="DocumentGraphicsRegistry"/>、<see cref="MorionDocumentGraphicsBootstrap"/>、
/// 未註冊外掛時拋出 <see cref="NotSupportedException"/>，以及自訂介面抽換機制。
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class DocumentGraphicsProviderTests
{
    private static byte[] CreateSamplePngBytes(int width = 8, int height = 8)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = 30;
            rgba[i * 4 + 1] = 144;
            rgba[i * 4 + 2] = 255;
            rgba[i * 4 + 3] = 255;
        }
        return ImageCodec.EncodePng(rgba, width, height);
    }

    /// <summary>驗證未註冊影像外掛時呼叫 DocumentImageEffectProcessor.Apply 會拋出明確的 NotSupportedException。</summary>
    [TestMethod]
    public void Given_UnregisteredProviders_When_ApplyingImageEffects_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] png = CreateSamplePngBytes();
        var options = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard);
        DocumentGraphicsRegistry.Reset();

        try
        {
            // Act & Assert
            var ex = Assert.ThrowsException<NotSupportedException>(() => DocumentImageEffectProcessor.Apply(png, options));
            StringAssert.Contains(ex.Message, "Morion.Document.Graphics");
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證未註冊影像外掛時呼叫 OoxmlImageCompressor.Compress 會拋出明確的 NotSupportedException。</summary>
    [TestMethod]
    public void Given_UnregisteredProviders_When_CompressingPackageImages_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] png = CreateSamplePngBytes(16, 16);
        byte[] docx = MorionDocument.CreateWord()
            .AddImage(png)
            .ToBytes();
        DocumentGraphicsRegistry.Reset();

        try
        {
            // Act & Assert
            var ex = Assert.ThrowsException<NotSupportedException>(() => OoxmlImageCompressor.Compress(docx));
            StringAssert.Contains(ex.Message, "Morion.Document.Graphics");
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證未註冊影像外掛時將 PNG 嵌入 PDF 會拋出明確的 NotSupportedException。</summary>
    [TestMethod]
    public void Given_UnregisteredProviders_When_EmbeddingPngInPdf_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] png = CreateSamplePngBytes(8, 8);
        DocumentGraphicsRegistry.Reset();

        try
        {
            // Act & Assert
            var ex = Assert.ThrowsException<NotSupportedException>(() =>
                MorionDocument.CreatePdf().AddImage(png, 64, 64).ToBytes());
            StringAssert.Contains(ex.Message, "Morion.Document.Graphics");
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證 MorionDocumentGraphicsBootstrap.Register 預設註冊 Morion.Graphics 三項實作並可正常編解碼與套用特效。</summary>
    [TestMethod]
    public void Given_DefaultBootstrap_When_DecodingEncodingAndApplyingEffects_Then_UsesMorionGraphicsProviders()
    {
        // Arrange
        MorionDocumentGraphicsBootstrap.ResetToDefaults();
        byte[] png = CreateSamplePngBytes(16, 16);
        var options = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge);

        // Act
        byte[] processed = DocumentImageEffectProcessor.Apply(png, options);

        // Assert
        Assert.AreSame(MorionGraphicsImageCodecProvider.Default, DocumentGraphicsRegistry.ImageCodecProvider);
        Assert.AreSame(MorionGraphicsImageEffectProvider.Default, DocumentGraphicsRegistry.ImageEffectProvider);
        Assert.AreSame(MorionPdfRasterizer.Default, MorionDocumentGraphicsBootstrap.PageRasterizer);
        Assert.IsTrue(processed.Length > 8);
        Assert.AreEqual((byte)0x89, processed[0]);
    }

    /// <summary>驗證透過 MorionDocumentGraphicsBootstrap.Register 抽換自訂 IDocumentImageEffectProvider 後實際改走自訂實作。</summary>
    [TestMethod]
    public void Given_CustomEffectProvider_When_ApplyingEffects_Then_DelegatesToCustomProvider()
    {
        // Arrange
        byte[] png = CreateSamplePngBytes(4, 4);
        byte[] sentinel = [1, 2, 3, 4];
        var customEffects = new StubEffectProvider(sentinel);
        var options = new DocumentImageEffectOptions { Brightness = 20 };

        try
        {
            MorionDocumentGraphicsBootstrap.Register(imageEffects: customEffects);

            // Act
            byte[] result = DocumentImageEffectProcessor.Apply(png, options);

            // Assert
            Assert.AreEqual(1, customEffects.ApplyCallCount);
            CollectionAssert.AreEqual(sentinel, result);
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證透過 MorionDocumentGraphicsBootstrap.Register 抽換自訂 IDocumentImageCodecProvider 後 PDF 嵌入影像實際呼叫自訂實作。</summary>
    [TestMethod]
    public void Given_CustomCodecProvider_When_DecodingViaRegistry_Then_DelegatesToCustomCodec()
    {
        // Arrange
        var customCodec = new StubCodecProvider();
        try
        {
            MorionDocumentGraphicsBootstrap.Register(imageCodec: customCodec);

            // Act
            bool ok = DocumentGraphicsRegistry.ImageCodecProvider!.TryDecode([0x89, 0x50, 0x4E, 0x47], out DocumentRgbaImage? img);

            // Assert
            Assert.IsTrue(ok);
            Assert.AreEqual(1, customCodec.DecodeCallCount);
            Assert.IsNotNull(img);
            Assert.AreEqual(1, img.Width);
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    /// <summary>驗證透過 MorionDocumentGraphicsBootstrap.Register 抽換自訂 IPdfPageRasterizer 後 PdfGraphics.RasterizePageAsync 改走自訂實作。</summary>
    [TestMethod]
    public async Task Given_CustomPageRasterizer_When_CallingPdfGraphicsRasterize_Then_UsesCustomRasterizer()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Text("SwapTest"))
            .ToBytes();
        var customRasterizer = new StubPdfRasterizer();

        try
        {
            MorionDocumentGraphicsBootstrap.Register(pageRasterizer: customRasterizer);

            // Act
            PdfRasterizedPage rendered = await PdfGraphics.RasterizePageAsync(pdf, page: 1);

            // Assert
            Assert.AreEqual(1, customRasterizer.CallCount);
            Assert.AreEqual(2, rendered.WidthPx);
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    private sealed class StubEffectProvider(byte[] output) : IDocumentImageEffectProvider
    {
        public int ApplyCallCount { get; private set; }
        public bool CanProcess(ReadOnlySpan<byte> sourceImageBytes) => true;
        public byte[] Apply(byte[] sourceImageBytes, DocumentImageEffectOptions options)
        {
            ApplyCallCount++;
            return output;
        }
    }

    private sealed class StubCodecProvider : IDocumentImageCodecProvider
    {
        public int DecodeCallCount { get; private set; }
        public bool TryDecode(ReadOnlySpan<byte> encodedBytes, [NotNullWhen(true)] out DocumentRgbaImage? image)
        {
            DecodeCallCount++;
            image = new DocumentRgbaImage(1, 1, [255, 0, 0, 255], false);
            return true;
        }
        public DocumentRgbaImage Resize(DocumentRgbaImage source, int targetWidth, int targetHeight) => source;
        public byte[] EncodePng(DocumentRgbaImage image) => [0x89, 0x50, 0x4E, 0x47];
        public byte[] EncodeJpeg(DocumentRgbaImage image, int quality) => [0xFF, 0xD8, 0xFF, 0xD9];
    }

    /// <summary>驗證 RegisterIfUnset 會保留使用者已註冊的自訂實作，且在清除後能補回預設實作。</summary>
    [TestMethod]
    public void Given_CustomProvidersRegistered_When_CallingRegisterIfUnset_Then_PreservesCustomProviders()
    {
        // Arrange
        var customCodec = new StubCodecProvider();
        var customEffects = new StubEffectProvider([1, 2, 3, 4]);
        var customRasterizer = new StubPdfRasterizer();
        MorionDocumentGraphicsBootstrap.Register(customCodec, customEffects, customRasterizer);

        try
        {
            // Act
            MorionDocumentGraphicsBootstrap.RegisterIfUnset();

            // Assert
            Assert.AreSame(customCodec, DocumentGraphicsRegistry.ImageCodecProvider);
            Assert.AreSame(customEffects, DocumentGraphicsRegistry.ImageEffectProvider);
            Assert.AreSame(customRasterizer, MorionDocumentGraphicsBootstrap.PageRasterizer);

            DocumentGraphicsRegistry.Reset();
            MorionDocumentGraphicsBootstrap.RegisterIfUnset();
            Assert.AreSame(MorionGraphicsImageCodecProvider.Default, DocumentGraphicsRegistry.ImageCodecProvider);
            Assert.AreSame(MorionGraphicsImageEffectProvider.Default, DocumentGraphicsRegistry.ImageEffectProvider);
        }
        finally
        {
            MorionDocumentGraphicsBootstrap.ResetToDefaults();
        }
    }

    private sealed class StubPdfRasterizer : IPdfPageRasterizer
    {
        public int CallCount { get; private set; }
        public Task<PdfRasterizedPage> RasterizePageAsync(PdfPageRenderInput input, PdfRasterizationOptions options, CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(new PdfRasterizedPage(
                input.PageNumber,
                2,
                2,
                options.Dpi,
                PdfRasterImageFormat.RawRgba32,
                new byte[16]));
        }
    }
}
