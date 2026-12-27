using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PngBmpTransparencyPdfTests
{
    private static readonly int[] Adam7StartX = [0, 4, 0, 2, 0, 1, 0];
    private static readonly int[] Adam7StartY = [0, 0, 4, 0, 2, 0, 1];
    private static readonly int[] Adam7StepX = [8, 8, 4, 4, 2, 2, 1];
    private static readonly int[] Adam7StepY = [8, 8, 8, 4, 4, 2, 2];

    /// <summary>測試 16-bit 灰階 PNG 在降採樣為 8-bit 前先比對 16-bit tRNS 鍵值，僅精確相符之像素透明。</summary>
    [TestMethod]
    public void Given_16BitGrayPngWithTrns_When_Decoding_Then_Matches16BitKeyBeforeDownsampling()
    {
        // Arrange
        byte[] png = BuildRawPng(3, 1, 16, 0, 0, [0, 0x12, 0x34, 0x12, 0x35, 0xAB, 0xCD], trns: [0x12, 0x34]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(
            new byte[] { 0x12, 0x12, 0x12, 0, 0x12, 0x12, 0x12, 255, 0xAB, 0xAB, 0xAB, 255 },
            decoded.RgbaPixels);
    }

    /// <summary>測試 16-bit RGB PNG 在降採樣前先比對 16-bit tRNS 色彩鍵，避免僅高位移相符時誤判透明。</summary>
    [TestMethod]
    public void Given_16BitRgbPngWithTrns_When_Decoding_Then_Matches16BitRgbBeforeDownsampling()
    {
        // Arrange
        byte[] raw = [0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x10, 0x21, 0x30, 0x40, 0x50, 0x60];
        byte[] png = BuildRawPng(2, 1, 16, 2, 0, raw, trns: [0x10, 0x20, 0x30, 0x40, 0x50, 0x60]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0x10, 0x30, 0x50, 0, 0x10, 0x30, 0x50, 255 }, decoded.RgbaPixels);
    }

    /// <summary>測試 16-bit 灰階含 Alpha PNG 能正確右移 8 位元降採樣並保留半透明旗標。</summary>
    [TestMethod]
    public void Given_16BitGrayAlphaPng_When_Decoding_Then_DownsamplesGrayAndAlpha()
    {
        // Arrange
        byte[] png = BuildRawPng(2, 1, 16, 4, 0, [0, 0xC8, 0x11, 0x80, 0x22, 0x40, 0x99, 0xFF, 0xFF]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0xC8, 0xC8, 0xC8, 0x80, 0x40, 0x40, 0x40, 0xFF }, decoded.RgbaPixels);
    }

    /// <summary>測試 16-bit RGBA PNG 能正確解碼四通道並支援濾波器步距 (filterBpp=8)。</summary>
    [TestMethod]
    public void Given_16BitRgbaPng_When_Decoding_Then_DownsamplesAllFourChannels()
    {
        // Arrange
        byte[] raw = [1, 0xF0, 0x12, 0x80, 0x34, 0x40, 0x56, 0x7F, 0x80, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x01, 0x00];
        byte[] png = BuildRawPng(2, 1, 16, 6, 0, raw);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0xF0, 0x80, 0x40, 0x7F, 0xF1, 0x82, 0x43, 0x80 }, decoded.RgbaPixels);
    }

    /// <summary>測試 1-bit 灰階 PNG（非 8 倍數寬度且含 Sub 濾波器與 tRNS）能正確解包位元與透明鍵。</summary>
    [TestMethod]
    public void Given_1BitGrayPngWithTrnsAndSubFilter_When_Decoding_Then_UnpacksBitsAndPreservesTransparency()
    {
        // Arrange: width=9 => stride=2; unfilter=[0xAA, 0x80], Sub(bpp=1) => [1, 0xAA, (byte)(0x80 - 0xAA)]
        byte[] png = BuildRawPng(9, 1, 1, 0, 0, [1, 0xAA, unchecked((byte)(0x80 - 0xAA))], trns: [0x00, 0x00]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        Assert.AreEqual(255, decoded.RgbaPixels[0]);
        Assert.AreEqual(255, decoded.RgbaPixels[3]);
        Assert.AreEqual(0, decoded.RgbaPixels[4]);
        Assert.AreEqual(0, decoded.RgbaPixels[7]);
        Assert.AreEqual(255, decoded.RgbaPixels[8 * 4]);
        Assert.AreEqual(255, decoded.RgbaPixels[8 * 4 + 3]);
    }

    /// <summary>測試 2-bit 灰階 PNG 搭配 tRNS 應依原生樣本值比對透明並將 0..3 精確縮放至 0/85/170/255。</summary>
    [TestMethod]
    public void Given_2BitGrayPngWithTrns_When_Decoding_Then_MatchesNativeSampleAndScalesBy85()
    {
        // Arrange: width=5 => stride=2; samples [0, 1, 2, 3, 1] => [0x1B, 0x40]
        byte[] png = BuildRawPng(5, 1, 2, 0, 0, [0, 0x1B, 0x40], trns: [0x00, 0x02]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(
            new byte[] { 0, 0, 0, 255, 85, 85, 85, 255, 170, 170, 170, 0, 255, 255, 255, 255, 85, 85, 85, 255 },
            decoded.RgbaPixels);
    }

    /// <summary>測試 4-bit 灰階 PNG 搭配 tRNS 應依原生 0..15 樣本比對透明並精確縮放至 8-bit 灰階。</summary>
    [TestMethod]
    public void Given_4BitGrayPngWithTrns_When_Decoding_Then_MatchesNativeSampleAndScalesBy17()
    {
        // Arrange: width=3 => stride=2; samples [0, 7, 15] => [0x07, 0xF0]
        byte[] png = BuildRawPng(3, 1, 4, 0, 0, [0, 0x07, 0xF0], trns: [0x00, 0x07]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 255, 119, 119, 119, 0, 255, 255, 255, 255 }, decoded.RgbaPixels);
    }

    /// <summary>測試 1-bit 索引色 PNG (PLTE + tRNS) 能正確查表還原色彩與透明通道。</summary>
    [TestMethod]
    public void Given_1BitIndexedPngWithTrns_When_Decoding_Then_ResolvesPaletteAndAlpha()
    {
        // Arrange: width=3, indices [0, 1, 0] => 0x40
        byte[] png = BuildRawPng(3, 1, 1, 3, 0, [0, 0x40], plte: [10, 20, 30, 200, 150, 100], trns: [0, 255]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 10, 20, 30, 0, 200, 150, 100, 255, 10, 20, 30, 0 }, decoded.RgbaPixels);
    }

    /// <summary>測試 2-bit 索引色 PNG (PLTE + 部分長度 tRNS) 能正確套用半透明與預設不透明。</summary>
    [TestMethod]
    public void Given_2BitIndexedPngWithTrns_When_Decoding_Then_ResolvesPaletteAndPartialAlpha()
    {
        // Arrange: width=4, indices [0, 1, 2, 3] => 0x1B
        byte[] plte = [1, 2, 3, 11, 22, 33, 44, 55, 66, 77, 88, 99];
        byte[] png = BuildRawPng(4, 1, 2, 3, 0, [0, 0x1B], plte: plte, trns: [0, 128]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(
            new byte[] { 1, 2, 3, 0, 11, 22, 33, 128, 44, 55, 66, 255, 77, 88, 99, 255 },
            decoded.RgbaPixels);
    }

    /// <summary>測試 4-bit 索引色 PNG 搭配 Paeth 濾波器 (bpp=1) 與 tRNS 能精確還原每個像素與透明度。</summary>
    [TestMethod]
    public void Given_4BitIndexedPngWithTrnsAndPaethFilter_When_Decoding_Then_ResolvesPaletteAndAlpha()
    {
        // Arrange: 5x2 (stride=3), row0=[0,1,2,3,4], row1=[4,3,2,1,0]
        byte[] plte = [10, 0, 0, 20, 0, 0, 30, 0, 0, 40, 0, 0, 50, 0, 0];
        byte[] row0 = [0x01, 0x23, 0x40], row1 = [0x43, 0x21, 0x00];
        byte[] filt1 = ApplyFilter(4, row1, row0, 1);
        byte[] png = BuildRawPng(5, 2, 4, 3, 0, [0, row0[0], row0[1], row0[2], 4, filt1[0], filt1[1], filt1[2]], plte, [0, 64, 192]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        Assert.AreEqual(10, decoded.RgbaPixels[0]);
        Assert.AreEqual(0, decoded.RgbaPixels[3]);
        Assert.AreEqual(20, decoded.RgbaPixels[4]);
        Assert.AreEqual(64, decoded.RgbaPixels[7]);
        Assert.AreEqual(50, decoded.RgbaPixels[5 * 4]);
        Assert.AreEqual(255, decoded.RgbaPixels[5 * 4 + 3]);
        Assert.AreEqual(10, decoded.RgbaPixels[9 * 4]);
        Assert.AreEqual(0, decoded.RgbaPixels[9 * 4 + 3]);
    }

    /// <summary>測試 Adam7 交錯式 8-bit RGBA PNG (9x9) 在全部 7 個 pass 與多種濾波器下皆精確散佈還原。</summary>
    [TestMethod]
    public void Given_Adam7InterlacedRgbaPng_When_Decoding_Then_ScattersAllSevenPassesAccurately()
    {
        // Arrange
        byte[] expected = CreateDeterministicRgba(9, 9);
        byte[] adam7Png = BuildAdam7RgbaPng(9, 9, expected);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(adam7Png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.AreEqual(9, decoded!.Width);
        Assert.AreEqual(9, decoded.Height);
        Assert.IsTrue(decoded.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(expected, decoded.RgbaPixels);
    }

    /// <summary>測試小尺寸 (3x2) Adam7 交錯式 4-bit 索引透明 PNG 能正確跳過空 pass 並還原所有像素。</summary>
    [TestMethod]
    public void Given_SmallAdam7Sub8BitIndexedPng_When_Decoding_Then_SkipsEmptyPassesAndPreservesAlpha()
    {
        // Arrange: row0=[0,1,2], row1=[3,2,1]; active passes 0, 3, 5, 6
        byte[,] grid = { { 0, 1, 2 }, { 3, 2, 1 } };
        byte[] plte = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120];
        byte[] trns = [0, 128, 255, 64];
        byte[] png = BuildRawPng(3, 2, 4, 3, 1, [0, 0x00, 0, 0x20, 0, 0x10, 0, 0x32, 0x10], plte, trns);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
            {
                int idx = grid[y, x], di = (y * 3 + x) * 4;
                Assert.AreEqual(plte[idx * 3], decoded.RgbaPixels[di]);
                Assert.AreEqual(plte[idx * 3 + 1], decoded.RgbaPixels[di + 1]);
                Assert.AreEqual(plte[idx * 3 + 2], decoded.RgbaPixels[di + 2]);
                Assert.AreEqual(trns[idx], decoded.RgbaPixels[di + 3]);
            }
    }

    /// <summary>測試 32-bit BMP 採用 BI_ALPHABITFIELDS (compression=6) 時應正確解碼色彩遮罩與 Alpha 通道。</summary>
    [TestMethod]
    public void Given_32BitBmpBiAlphaBitfields_When_Decoding_Then_DecodesChannelsAndAlpha()
    {
        // Arrange
        uint px0 = (128u << 24) | (60u << 16) | (120u << 8) | 240u;
        uint px1 = (255u << 24) | (10u << 16) | (20u << 8) | 30u;
        byte[] bmp = BuildBitfieldsBmp32(2, 1, 40, 6, 70, 0x000000FFu, 0x0000FF00u, 0x00FF0000u, 0xFF000000u, [px0, px1]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 240, 120, 60, 128, 30, 20, 10, 255 }, decoded.RgbaPixels);
    }

    /// <summary>測試 32-bit R10G10B10A2 BMP 應依 PopCount 精確縮放 10-bit 色彩與 2-bit Alpha 而不截斷。</summary>
    [TestMethod]
    public void Given_32BitBmpR10G10B10A2_When_Decoding_Then_Scales10BitColorAnd2BitAlphaAccurately()
    {
        // Arrange
        uint px0 = (2u << 30) | (1023u << 20) | (512u << 10) | 256u;
        uint px1 = (1u << 30) | (0u << 20) | (768u << 10) | 511u;
        byte[] bmp = BuildBitfieldsBmp32(2, 1, 56, 3, 70, 0x3FF00000u, 0x000FFC00u, 0x000003FFu, 0xC0000000u, [px0, px1]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 255, 128, 64, 170, 0, 191, 127, 85 }, decoded.RgbaPixels);
    }

    /// <summary>測試 R5G6B5 BI_BITFIELDS BMP 應將 5-bit/6-bit 通道精確縮放至 8-bit 並維持不透明。</summary>
    [TestMethod]
    public void Given_32BitBmpR5G6B5Bitfields_When_Decoding_Then_Scales5And6BitChannelsAccurately()
    {
        // Arrange: R=31 (255), G=32 (130), B=16 (132)
        byte[] bmp = BuildBitfieldsBmp32(1, 1, 40, 3, 66, 0x0000F800u, 0x000007E0u, 0x0000001Fu, null, [(31u << 11) | (32u << 5) | 16u]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsFalse(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 255, 130, 132, 255 }, decoded.RgbaPixels);
    }

    /// <summary>測試 dibSize=40 且 compression=3 (BI_BITFIELDS) 含額外填充位元組時不得誤讀 offset 66 作為 Alpha 遮罩。</summary>
    [TestMethod]
    public void Given_32BitBmpDib40BiBitfieldsWithPaddingBytes_When_Decoding_Then_IgnoresPaddingAndStaysOpaque()
    {
        // Arrange: pixelOffset=70 with 0xFF000000 padding at bytes 66..69, pixel high byte is 0x00
        byte[] bmp = BuildBitfieldsBmp32(1, 1, 40, 3, 70, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u, [0x00112233u]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsFalse(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0x11, 0x22, 0x33, 255 }, decoded.RgbaPixels);
    }

    /// <summary>測試 dibSize=56 (BITMAPV3INFOHEADER) 且 compression=3 時應正確讀取 offset 66 之 Alpha 遮罩。</summary>
    [TestMethod]
    public void Given_32BitBmpDib56BiBitfieldsWithAlphaMask_When_Decoding_Then_ReadsAlphaMaskAtOffset66()
    {
        // Arrange
        byte[] bmp = BuildBitfieldsBmp32(1, 1, 56, 3, 70, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u, [0x40112233u]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(new byte[] { 0x11, 0x22, 0x33, 0x40 }, decoded.RgbaPixels);
    }

    /// <summary>測試無效 PNG 色彩類型與位元深度組合（RGBA 搭配 4-bit）應拒絕解碼並回傳 false。</summary>
    [TestMethod]
    public void Given_InvalidPngBitDepthForColorType_When_Decoding_Then_ReturnsFalse()
    {
        // Arrange
        byte[] invalidPng = BuildRawPng(2, 1, 4, 6, 0, [0, 0x12, 0x34, 0x56, 0x78]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(invalidPng, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsFalse(ok);
        Assert.IsNull(decoded);
    }

    /// <summary>測試具非連續位元遮罩之 BI_BITFIELDS BMP 應安全拒絕並回傳 false。</summary>
    [TestMethod]
    public void Given_BmpWithNonContiguousBitMask_When_Decoding_Then_ReturnsFalse()
    {
        // Arrange
        byte[] bmp = BuildBitfieldsBmp32(1, 1, 40, 3, 66, 0x00F0F000u, 0x000000F0u, 0x0000000Fu, null, [0x00F0F0FFu]);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsFalse(ok);
        Assert.IsNull(decoded);
    }

    /// <summary>測試將 6 種已修復格式之 PNG/BMP 圖片內嵌至 PDF 時，完整輸出真實解析度 XObject 與 /SMask 且無 1x1 灰點退化。</summary>
    [TestMethod]
    public void Given_AllSixFixedPngAndBmpFormats_When_EmbeddedInPdf_Then_EmitsFullResolutionXObjectsAndSmasksWithoutFallback()
    {
        // Arrange
        byte[] png16Rgba = Build16BitRgbaPng(4, 3);
        byte[] png4BitIndexed = Build4BitIndexedTrnsPng(5, 3);
        byte[] pngAdam7 = BuildAdam7RgbaPng(6, 5, CreateDeterministicRgba(6, 5));
        byte[] bmpAlphaBitfields = BuildBitfieldsBmp32(4, 3, 40, 6, 70, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u, RepeatPixel(0x80102030u, 12));
        byte[] bmpR10G10B10A2 = BuildBitfieldsBmp32(4, 3, 56, 3, 70, 0x3FF00000u, 0x000FFC00u, 0x000003FFu, 0xC0000000u, RepeatPixel((2u << 30) | (1023u << 20) | (512u << 10) | 256u, 12));
        byte[] bmpDib40Opaque = BuildBitfieldsBmp32(4, 3, 40, 3, 70, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u, RepeatPixel(0x00405060u, 12));

        // Act
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .AddImage(png16Rgba, 80, 60)
            .AddImage(png4BitIndexed, 80, 60)
            .AddImage(pngAdam7, 80, 60)
            .AddImage(bmpAlphaBitfields, 80, 60)
            .AddImage(bmpR10G10B10A2, 80, 60)
            .AddImage(bmpDib40Opaque, 80, 60)
            .ToBytes();
        string rawLatin = Encoding.Latin1.GetString(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsFalse(rawLatin.Contains("/Width 1 /Height 1", StringComparison.Ordinal));
        Assert.AreEqual(5, CountOccurrences(rawLatin, "/SMask "));
        Assert.AreEqual(11, report.ImageCount);
        Assert.IsTrue(rawLatin.Contains("/Width 4 /Height 3", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Width 5 /Height 3", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Width 6 /Height 5", StringComparison.Ordinal));
    }

    private static byte[] Build16BitRgbaPng(int w, int h)
    {
        int stride = w * 8;
        byte[] raw = new byte[h * (1 + stride)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = y * (1 + stride) + 1 + x * 8;
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(o, 2), (ushort)((x * 60 + 20) << 8));
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(o + 2, 2), (ushort)((y * 80 + 10) << 8));
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(o + 4, 2), 0x8000);
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(o + 6, 2), x == 0 ? (ushort)0x4000 : (ushort)0xFFFF);
            }
        return BuildRawPng(w, h, 16, 6, 0, raw);
    }

    private static byte[] Build4BitIndexedTrnsPng(int w, int h)
    {
        int stride = (w * 4 + 7) / 8;
        byte[] raw = new byte[h * (1 + stride)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int idx = (x + y) % 4;
                raw[y * (1 + stride) + 1 + (x >> 1)] |= (byte)((x & 1) == 0 ? idx << 4 : idx);
            }
        return BuildRawPng(w, h, 4, 3, 0, raw, [15, 108, 189, 40, 160, 80, 220, 120, 30, 180, 40, 90], [0, 160, 255, 255]);
    }

    private static byte[] BuildAdam7RgbaPng(int width, int height, byte[] rgba)
    {
        using var rawMs = new MemoryStream();
        for (int pass = 0; pass < 7; pass++)
        {
            int sx = Adam7StartX[pass], sy = Adam7StartY[pass], dx = Adam7StepX[pass], dy = Adam7StepY[pass];
            if (width <= sx || height <= sy) continue;
            int passW = (width - sx + dx - 1) / dx, passH = (height - sy + dy - 1) / dy, stride = passW * 4;
            byte[] prev = new byte[stride], curr = new byte[stride];
            for (int py = 0; py < passH; py++)
            {
                for (int px = 0; px < passW; px++)
                    Buffer.BlockCopy(rgba, ((sy + py * dy) * width + (sx + px * dx)) * 4, curr, px * 4, 4);
                byte filter = (byte)((pass + py) % 5);
                rawMs.WriteByte(filter);
                rawMs.Write(ApplyFilter(filter, curr, prev, 4));
                Buffer.BlockCopy(curr, 0, prev, 0, stride);
            }
        }
        return BuildRawPng(width, height, 8, 6, 1, rawMs.ToArray());
    }

    private static byte[] BuildRawPng(int w, int h, byte depth, byte colorType, byte interlace, byte[] raw, byte[]? plte = null, byte[]? trns = null)
    {
        byte[] idat;
        using (var zms = new MemoryStream())
        {
            using (var z = new ZLibStream(zms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw, 0, raw.Length);
            idat = zms.ToArray();
        }
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), h);
        ihdr[8] = depth; ihdr[9] = colorType; ihdr[12] = interlace;
        WriteChunk(ms, "IHDR"u8, ihdr);
        if (plte is not null) WriteChunk(ms, "PLTE"u8, plte);
        if (trns is not null) WriteChunk(ms, "tRNS"u8, trns);
        WriteChunk(ms, "IDAT"u8, idat);
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static byte[] BuildBitfieldsBmp32(
        int w, int h, int dibSize, int compression, int pixelOffset, uint rM, uint gM, uint bM, uint? aM, uint[] pixels)
    {
        byte[] bmp = new byte[pixelOffset + w * h * 4];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), pixelOffset);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), dibSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), w);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), -h);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(28, 2), 32);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(30, 4), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(54, 4), rM);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(58, 4), gM);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(62, 4), bM);
        if (aM.HasValue) BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(66, 4), aM.Value);
        for (int i = 0; i < pixels.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(pixelOffset + i * 4, 4), pixels[i]);
        return bmp;
    }

    private static byte[] CreateDeterministicRgba(int w, int h)
    {
        byte[] rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                rgba[i] = (byte)(x * 25 + 10);
                rgba[i + 1] = (byte)(y * 25 + 5);
                rgba[i + 2] = (byte)((x + y) * 12);
                rgba[i + 3] = (byte)(x == y ? 96 : 255);
            }
        return rgba;
    }

    private static uint[] RepeatPixel(uint px, int count) { uint[] a = new uint[count]; Array.Fill(a, px); return a; }

    private static byte[] ApplyFilter(byte filter, ReadOnlySpan<byte> curr, ReadOnlySpan<byte> prev, int bpp)
    {
        byte[] res = new byte[curr.Length];
        for (int i = 0; i < curr.Length; i++) res[i] = (byte)(curr[i] - PredictPngByte(filter, curr, prev, i, bpp));
        return res;
    }

    private static byte PredictPngByte(byte filter, ReadOnlySpan<byte> row, ReadOnlySpan<byte> prev, int i, int bpp)
    {
        int a = i >= bpp ? row[i - bpp] : 0;
        int b = prev[i];
        int c = i >= bpp ? prev[i - bpp] : 0;
        return filter switch
        {
            0 => 0,
            1 => (byte)a,
            2 => (byte)b,
            3 => (byte)((a + b) >> 1),
            4 => (byte)Paeth(a, b, c),
            _ => 0
        };
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
    }

    private static void WriteChunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        s.Write(buf); s.Write(type);
        if (!data.IsEmpty) s.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(buf, PureManagedImageCodec.ComputeCrc32(type, data));
        s.Write(buf);
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0) { count++; idx += pattern.Length; }
        return count;
    }
}
