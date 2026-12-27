using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;

namespace Morion.Document.Tests;

[TestClass]
public sealed class MediaExtractCompressTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_MediaTests_Deterministic");
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試從 DOCX 擷取媒體時應依 PartPath 排序並安全略過非圖片與毀損二進位項目。
    /// </summary>
    [TestMethod]
    public void Given_DocxWithImagesAndMalformedParts_When_Extracting_Then_ReturnsSortedValidImages()
    {
        // Arrange
        byte[] pngA = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        byte[] bmpB = CreateDeterministicBmp24(10, 8);
        byte[] baseDocx = MorionDocument.CreateWord().AddImage(pngA).ToBytes();
        byte[] packageBytes = AddZipEntries(baseDocx, new Dictionary<string, byte[]>
        {
            ["word/media/image0_extra.bmp"] = bmpB,
            ["word/media/readme.bin"] = Encoding.UTF8.GetBytes("not-an-image"),
            ["word/media/corrupt.png"] = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00 }
        });

        // Act
        IReadOnlyList<OoxmlExtractedImage> extracted = OoxmlImageExtractor.Extract(packageBytes);

        // Assert
        Assert.AreEqual(2, extracted.Count);
        Assert.AreEqual("word/media/image0_extra.bmp", extracted[0].PartPath);
        Assert.AreEqual(OoxmlImageFormat.Bmp, extracted[0].Format);
        Assert.AreEqual("word/media/image1.png", extracted[1].PartPath);
        Assert.AreEqual(OoxmlImageFormat.Png, extracted[1].Format);
    }

    /// <summary>
    /// 測試從 PPTX 擷取 ppt/media/* 媒體圖片時能正確回傳圖片資訊。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithEmbeddedImage_When_Extracting_Then_ExtractsFromPptMedia()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 18);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddImage(png, 1.0, 1.0, 3.0, 2.0))
            .ToBytes();

        // Act
        IReadOnlyList<OoxmlExtractedImage> extracted = OoxmlImageExtractor.Extract(pptx);

        // Assert
        Assert.AreEqual(1, extracted.Count);
        Assert.AreEqual("ppt/media/image1.png", extracted[0].PartPath);
        Assert.AreEqual(24, extracted[0].WidthPx);
        Assert.AreEqual(18, extracted[0].HeightPx);
    }

    /// <summary>
    /// 測試從 XLSX 擷取 xl/media/* 媒體圖片時能正確回傳圖片資訊。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithEmbeddedImage_When_Extracting_Then_ExtractsFromXlMedia()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 16);
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Data", s => s.AddImage(png, 1, 1))
            .ToBytes();

        // Act
        IReadOnlyList<OoxmlExtractedImage> extracted = OoxmlImageExtractor.Extract(xlsx);

        // Assert
        Assert.AreEqual(1, extracted.Count);
        Assert.AreEqual("xl/media/image1.png", extracted[0].PartPath);
        Assert.AreEqual(32, extracted[0].WidthPx);
        Assert.AreEqual(16, extracted[0].HeightPx);
    }

    /// <summary>
    /// 測試 ExtractToDirectory 在多個子目錄存在同名檔案時應進行去重命名且防止路徑遍歷。
    /// </summary>
    [TestMethod]
    public void Given_PackageWithCollidingSubdirFilenames_When_ExtractingToDirectory_Then_DeduplicatesSafely()
    {
        // Arrange
        byte[] img1 = OoxmlTestFixtures.CreateDeterministicPng(10, 10);
        byte[] img2 = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Media").ToBytes();
        byte[] pkg = AddZipEntries(baseDocx, new Dictionary<string, byte[]>
        {
            ["word/media/subA/logo.png"] = img1,
            ["word/media/subB/logo.png"] = img2
        });
        string pkgPath = Path.Combine(_tempDir, "collide.docx");
        string outDir = Path.Combine(_tempDir, "out");
        File.WriteAllBytes(pkgPath, pkg);

        // Act
        IReadOnlyList<OoxmlExtractedImageFile> files = OoxmlImageExtractor.ExtractToDirectory(pkgPath, outDir, overwrite: true);

        // Assert
        Assert.AreEqual(2, files.Count);
        Assert.AreEqual("logo.png", Path.GetFileName(files[0].OutputFilePath));
        Assert.AreEqual("logo_2.png", Path.GetFileName(files[1].OutputFilePath));
        Assert.IsTrue(File.Exists(files[0].OutputFilePath));
        Assert.IsTrue(File.Exists(files[1].OutputFilePath));
    }

    /// <summary>
    /// 測試 ExtractToDirectory 在 overwrite=false 且目標檔案已存在時應擲出 IOException。
    /// </summary>
    [TestMethod]
    public void Given_ExistingOutputFile_When_ExtractingToDirectoryWithoutOverwrite_Then_ThrowsIOException()
    {
        // Arrange
        byte[] img = OoxmlTestFixtures.CreateDeterministicPng(12, 12);
        byte[] docx = MorionDocument.CreateWord().AddImage(img).ToBytes();
        string pkgPath = Path.Combine(_tempDir, "existing.docx");
        string outDir = Path.Combine(_tempDir, "out_no_overwrite");
        File.WriteAllBytes(pkgPath, docx);
        Directory.CreateDirectory(outDir);
        File.WriteAllBytes(Path.Combine(outDir, "image1.png"), new byte[] { 1, 2, 3 });

        // Act
        Action act = () => OoxmlImageExtractor.ExtractToDirectory(pkgPath, outDir, overwrite: false);

        // Assert
        Assert.ThrowsException<IOException>(act);
    }

    /// <summary>
    /// 測試解碼具 4 位元組列對齊填充之 24-bit BMP 並重新編碼為 PNG 後應保留精確尺寸與像素。
    /// </summary>
    [TestMethod]
    public void Given_24BitBmpWithRowPadding_When_DecodingAndEncodingPng_Then_PreservesExactPixels()
    {
        // Arrange
        byte[] bmp = CreateDeterministicBmp24(13, 9);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp, out DecodedRgbaImage? decoded);
        byte[] png = PureManagedImageCodec.EncodePng(decoded!);
        bool roundTripOk = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? redecoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(roundTripOk);
        Assert.AreEqual(13, redecoded!.Width);
        Assert.AreEqual(9, redecoded.Height);
        Assert.IsFalse(redecoded.HasNonOpaqueAlpha);
        CollectionAssert.AreEqual(decoded!.RgbaPixels, redecoded.RgbaPixels);
    }

    /// <summary>
    /// 測試負高度 Top-Down 32-bit RGBA BMP 解碼時應正確保留非不透明 Alpha 通道與像素順序。
    /// </summary>
    [TestMethod]
    public void Given_TopDown32BitRgbaBmp_When_Decoding_Then_PreservesAlphaAndTopDownOrder()
    {
        // Arrange
        byte[] bmp32 = CreateTopDownBmp32(4, 3);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(bmp32, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.IsTrue(decoded!.HasNonOpaqueAlpha);
        Assert.AreEqual(200, decoded.RgbaPixels[0]);
        Assert.AreEqual(100, decoded.RgbaPixels[1]);
        Assert.AreEqual(50, decoded.RgbaPixels[2]);
        Assert.AreEqual(128, decoded.RgbaPixels[3]);
    }

    /// <summary>
    /// 測試 PNG 解碼器支援色彩類型 0/2/3(+tRNS)/4/6 與全部 5 種掃描線濾波器 (None/Sub/Up/Average/Paeth)。
    /// </summary>
    [TestMethod]
    [DataRow((byte)0)]
    [DataRow((byte)2)]
    [DataRow((byte)3)]
    [DataRow((byte)4)]
    [DataRow((byte)6)]
    public void Given_PngColorTypesWithAllFilters_When_Decoding_Then_ProducesValidRgbaPixels(byte colorType)
    {
        // Arrange
        byte[] png = CreateFilteredPng(colorType);

        // Act
        bool ok = PureManagedImageCodec.TryDecodePngOrBmp(png, out DecodedRgbaImage? decoded);

        // Assert
        Assert.IsTrue(ok);
        Assert.AreEqual(4, decoded!.Width);
        Assert.AreEqual(5, decoded.Height);
        Assert.AreEqual(4 * 5 * 4, decoded.RgbaPixels.Length);
    }

    /// <summary>
    /// 測試純託管 Baseline JPEG 編碼器處理非 8 倍數尺寸時能產出可被 OoxmlImageHelper 解析之有效 JPEG。
    /// </summary>
    [TestMethod]
    public void Given_NonMultipleOf8RgbaImage_When_EncodingBaselineJpeg_Then_InspectSucceedsWithExactDimensions()
    {
        // Arrange
        var img = CreateNoisyDecodedImage(25, 19);

        // Act
        byte[] jpeg = PureManagedImageCodec.EncodeJpeg(img, quality: 75);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(jpeg);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Jpeg, info.Format);
        Assert.AreEqual(25, info.WidthPx);
        Assert.AreEqual(19, info.HeightPx);
        Assert.AreEqual(0xFF, jpeg[0]);
        Assert.AreEqual(0xD8, jpeg[1]);
        Assert.AreEqual(0xFF, jpeg[^2]);
        Assert.AreEqual(0xD9, jpeg[^1]);
    }

    /// <summary>
    /// 測試 JPEG 元資料清除器能移除 APP1 EXIF 與 COM 註解同時保留 APP0 與含 FF 00 / FF D0 重啟標記之熵資料。
    /// </summary>
    [TestMethod]
    public void Given_JpegWithApp1ComAndRestartMarkers_When_StrippingMetadata_Then_RemovesMetadataAndPreservesEntropy()
    {
        // Arrange
        byte[] jpegWithMeta = new byte[]
        {
            0xFF, 0xD8,
            0xFF, 0xE0, 0x00, 0x06, (byte)'J', (byte)'F', (byte)'I', (byte)'F',
            0xFF, 0xE1, 0x00, 0x06, (byte)'E', (byte)'X', (byte)'I', (byte)'F',
            0xFF, 0xFE, 0x00, 0x05, (byte)'C', (byte)'O', (byte)'M',
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x10, 0x00, 0x20, 0x03, 0x01, 0x11, 0x00,
            0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00,
            0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56,
            0xFF, 0xD9
        };

        // Act
        byte[] stripped = PureManagedImageCodec.StripJpegMetadata(jpegWithMeta);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(stripped);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Jpeg, info.Format);
        Assert.AreEqual(32, info.WidthPx);
        Assert.AreEqual(16, info.HeightPx);
        Assert.IsTrue(stripped.Length < jpegWithMeta.Length);
        Assert.IsFalse(ContainsAscii(stripped, "EXIF"));
        Assert.IsTrue(ContainsAscii(stripped, "JFIF"));
        CollectionAssert.Contains(stripped, (byte)0xD0);
    }

    /// <summary>
    /// 測試 PNG 輔助區塊清除器僅保留 IHDR、PLTE、tRNS、IDAT、IEND 並移除 tEXt 與 pHYs。
    /// </summary>
    [TestMethod]
    public void Given_PngWithAncillaryChunks_When_StrippingAncillaryChunks_Then_RemovesTextAndPhysChunks()
    {
        // Arrange
        byte[] basePng = OoxmlTestFixtures.CreateDeterministicPng(16, 16);
        byte[] bloated = InsertTextChunkBeforeIend(basePng, "tEXt", Encoding.ASCII.GetBytes("Comment\0BloatedPayload123456"));

        // Act
        byte[] stripped = PureManagedImageCodec.StripPngAncillaryChunks(bloated);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(stripped);

        // Assert
        Assert.AreEqual(basePng.Length, stripped.Length);
        Assert.AreEqual(16, info.WidthPx);
        Assert.IsFalse(ContainsAscii(stripped, "BloatedPayload123456"));
    }

    /// <summary>
    /// 測試壓縮含 24-bit BMP 之 DOCX 時應自動轉為 PNG、更新 .rels 與 ContentTypes 並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_DocxWith24BitBmp_When_Compressing_Then_ConvertsToPngUpdatesRelsAndValidatesZeroErrors()
    {
        // Arrange
        byte[] bmp = CreateDeterministicBmp24(64, 64);
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("BMP compression test")
            .AddImage(bmp)
            .ToBytes();

        // Act
        (byte[] compressed, OoxmlImageCompressionReport report) = OoxmlImageCompressor.Compress(docx);
        using var validateMs = new MemoryStream(compressed);
        OoxmlValidationReport ownReport = MorionDocument.Validate(validateMs);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(compressed, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(1, report.ImagesProcessed);
        Assert.AreEqual(1, report.ImagesCompressed);
        Assert.AreEqual(OoxmlImageFormat.Bmp, report.Entries[0].OriginalFormat);
        Assert.AreEqual(OoxmlImageFormat.Png, report.Entries[0].NewFormat);
        Assert.AreEqual("word/media/image1.png", report.Entries[0].NewPartPath);
        Assert.IsTrue(report.SavedMediaBytes > 0);
        Assert.IsTrue(ownReport.IsValid, ownReport.ToString());
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試壓縮含臃腫 PNG 之 PPTX 時應縮小圖片並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithBloatedPng_When_CompressingToCompactPng_Then_ShrinksImageAndValidatesZeroErrors()
    {
        // Arrange
        byte[] cleanPng = OoxmlTestFixtures.CreateDeterministicPng(48, 48);
        byte[] bloatedPng = InsertTextChunkBeforeIend(cleanPng, "tEXt", new byte[1024]);
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.AddImage(bloatedPng, 1.0, 1.0, 4.0, 4.0))
            .ToBytes();

        // Act
        (byte[] compressed, OoxmlImageCompressionReport report) = OoxmlImageCompressor.Compress(pptx);
        using var validateMs = new MemoryStream(compressed);
        OoxmlValidationReport ownReport = MorionDocument.Validate(validateMs);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(compressed, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(1, report.ImagesCompressed);
        Assert.AreEqual(OoxmlImageFormat.Png, report.Entries[0].NewFormat);
        Assert.IsTrue(report.SavedMediaBytes > 500);
        Assert.IsTrue(ownReport.IsValid, ownReport.ToString());
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試啟用 ConvertOpaquePngToJpeg 時能將不透明 PNG 轉為 Baseline JPEG 並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_PptxWithOpaquePng_When_CompressingWithConvertOpaquePngToJpeg_Then_ConvertsToJpegAndValidatesZeroErrors()
    {
        // Arrange
        byte[] noisyPng = CreateNoisyOpaquePng(128, 128);
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.AddImage(noisyPng, 1.0, 1.0, 4.0, 4.0))
            .ToBytes();
        var opts = new OoxmlImageCompressionOptions()
            .WithConvertOpaquePngToJpeg(true)
            .WithJpegQuality(70);

        // Act
        (byte[] compressed, OoxmlImageCompressionReport report) = OoxmlImageCompressor.Compress(pptx, opts);
        using var validateMs = new MemoryStream(compressed);
        OoxmlValidationReport ownReport = MorionDocument.Validate(validateMs);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(compressed, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(1, report.ImagesCompressed);
        Assert.AreEqual(OoxmlImageFormat.Jpeg, report.Entries[0].NewFormat);
        Assert.AreEqual("ppt/media/image1.jpg", report.Entries[0].NewPartPath);
        Assert.IsTrue(ownReport.IsValid, ownReport.ToString());
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試啟用 MaxDimensions 縮放 XLSX 內嵌大圖時應維持長寬比縮圖並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_XlsxWithLargeImage_When_CompressingWithMaxDimensions_Then_DownscalesProportionallyAndValidatesZeroErrors()
    {
        // Arrange
        byte[] largePng = CreateNoisyOpaquePng(120, 60);
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Charts", s => s.AddImage(largePng, 1, 1))
            .ToBytes();
        string inputPath = Path.Combine(_tempDir, "input.xlsx");
        string outputPath = Path.Combine(_tempDir, "output.xlsx");
        File.WriteAllBytes(inputPath, xlsx);
        var opts = new OoxmlImageCompressionOptions().MaxDimensions(40, 40);

        // Act
        OoxmlImageCompressionReport report = OoxmlImageCompressor.Compress(inputPath, outputPath, opts);
        IReadOnlyList<OoxmlExtractedImage> outImages = OoxmlImageExtractor.Extract(outputPath);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(File.ReadAllBytes(outputPath), OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(1, report.ImagesCompressed);
        Assert.AreEqual(1, outImages.Count);
        Assert.AreEqual(40, outImages[0].WidthPx);
        Assert.AreEqual(20, outImages[0].HeightPx);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試 KeepOnlyIfSmaller=true 時若 CustomCompressor 產出較大位元組則應保留原始圖片。
    /// </summary>
    [TestMethod]
    public void Given_LargerCustomCompressionResult_When_KeepOnlyIfSmallerIsTrue_Then_KeepsOriginalImage()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(8, 8);
        byte[] docx = MorionDocument.CreateWord().AddImage(png).ToBytes();
        var opts = new OoxmlImageCompressionOptions
        {
            KeepOnlyIfSmaller = true,
            CustomCompressor = _ => (OoxmlTestFixtures.CreateDeterministicPng(64, 64), OoxmlImageFormat.Png)
        };

        // Act
        (_, OoxmlImageCompressionReport report) = OoxmlImageCompressor.Compress(docx, opts);

        // Assert
        Assert.AreEqual(1, report.ImagesProcessed);
        Assert.AreEqual(0, report.ImagesCompressed);
        Assert.AreEqual(0L, report.SavedMediaBytes);
    }

    private static byte[] CreateDeterministicBmp24(int width, int height)
    {
        int stride = ((width * 3) + 3) & ~3;
        byte[] bmp = new byte[54 + stride * height];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), height);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(28, 2), 24);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int idx = 54 + y * stride + x * 3;
                bmp[idx] = (byte)((x * 17) & 0xFF);
                bmp[idx + 1] = (byte)((y * 23) & 0xFF);
                bmp[idx + 2] = (byte)(((x + y) * 11) & 0xFF);
            }
        return bmp;
    }

    private static byte[] CreateTopDownBmp32(int width, int height)
    {
        byte[] bmp = new byte[54 + width * height * 4];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), 54);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), -height);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(28, 2), 32);
        for (int i = 54; i < bmp.Length; i += 4)
        {
            bmp[i] = 50; bmp[i + 1] = 100; bmp[i + 2] = 200; bmp[i + 3] = 128;
        }
        return bmp;
    }

    private static DecodedRgbaImage CreateNoisyDecodedImage(int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                uint h = unchecked((uint)(x * 374761393 + y * 668265263));
                h = (h ^ (h >> 13)) * 1274126177u;
                int jitter = (int)((h >> 24) % 33) - 16;
                rgba[i] = (byte)Math.Clamp((int)(128 + 90 * Math.Sin(x * 0.14) * Math.Cos(y * 0.11)) + jitter, 0, 255);
                rgba[i + 1] = (byte)Math.Clamp((int)(128 + 90 * Math.Cos(x * 0.11) * Math.Sin(y * 0.15)) - jitter, 0, 255);
                rgba[i + 2] = (byte)Math.Clamp((int)(128 + 90 * Math.Sin((x + y) * 0.09)) + (jitter / 2), 0, 255);
                rgba[i + 3] = 255;
            }
        return new DecodedRgbaImage(width, height, rgba, HasNonOpaqueAlpha: false);
    }

    private static byte[] CreateNoisyOpaquePng(int width, int height) =>
        PureManagedImageCodec.EncodePng(CreateNoisyDecodedImage(width, height));

    private static byte[] CreateFilteredPng(byte colorType)
    {
        const int w = 4, h = 5;
        int ch = colorType switch { 0 or 3 => 1, 4 => 2, 2 => 3, _ => 4 };
        byte[] raw = new byte[h * (1 + w * ch)];
        for (int y = 0; y < h; y++)
        {
            int rowOff = y * (1 + w * ch);
            raw[rowOff] = (byte)y;
            for (int x = 0; x < w * ch; x++)
                raw[rowOff + 1 + x] = colorType == 3 ? (byte)((x + y) % 2) : (byte)((x * 13 + y * 7) & 0xFF);
        }

        byte[] idat;
        using (var msZ = new MemoryStream())
        {
            using (var z = new ZLibStream(msZ, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw, 0, raw.Length);
            idat = msZ.ToArray();
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), h);
        ihdr[8] = 8; ihdr[9] = colorType;
        WriteChunk(ms, "IHDR"u8, ihdr);
        if (colorType == 3)
        {
            byte[] palette = new byte[256 * 3];
            for (int i = 0; i < 256; i++)
            {
                palette[i * 3] = (byte)i;
                palette[i * 3 + 1] = (byte)((i * 3) & 0xFF);
                palette[i * 3 + 2] = (byte)((i * 7) & 0xFF);
            }
            WriteChunk(ms, "PLTE"u8, palette);
            WriteChunk(ms, "tRNS"u8, [0, 255]);
        }
        WriteChunk(ms, "IDAT"u8, idat);
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static byte[] InsertTextChunkBeforeIend(byte[] png, string chunkType, byte[] payload)
    {
        using var ms = new MemoryStream();
        ms.Write(png, 0, png.Length - 12);
        WriteChunk(ms, Encoding.ASCII.GetBytes(chunkType), payload);
        ms.Write(png, png.Length - 12, 12);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        s.Write(type);
        s.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, PureManagedImageCodec.ComputeCrc32(type, data));
        s.Write(crc);
    }

    private static byte[] AddZipEntries(byte[] zipBytes, Dictionary<string, byte[]> extraEntries)
    {
        using var inMs = new MemoryStream(zipBytes);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                ZipArchiveEntry dest = outZip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using Stream s = entry.Open();
                using Stream d = dest.Open();
                s.CopyTo(d);
            }

            foreach (KeyValuePair<string, byte[]> kvp in extraEntries)
            {
                ZipArchiveEntry dest = outZip.CreateEntry(kvp.Key, CompressionLevel.Optimal);
                using Stream d = dest.Open();
                d.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }

        return outMs.ToArray();
    }

    private static bool ContainsAscii(byte[] haystack, string needle)
    {
        byte[] pattern = Encoding.ASCII.GetBytes(needle);
        return haystack.AsSpan().IndexOf(pattern) >= 0;
    }
}
