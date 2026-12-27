using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證純託管雙色漸變疊層、色調微調濾鏡、純託管外發光合成以及 PDF 旋轉／翻轉影像蓋印之決定性行為。
/// </summary>
[TestClass]
public sealed class ImageGradientToneGlowAndRotatedPdfTests
{
    private static byte[] CreateDeterministicPng(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = r;
            rgba[(i * 4) + 1] = g;
            rgba[(i * 4) + 2] = b;
            rgba[(i * 4) + 3] = a;
        }

        return PureManagedImageCodec.EncodePng(new DecodedRgbaImage(width, height, rgba, a < 255));
    }

    /// <summary>驗證線性雙色漸變疊層能平滑從起始色（#000000）過渡至終止色（#FFFFFF）並維持原生透明邊界。</summary>
    [TestMethod]
    public void Given_LinearGradientOverlay_When_AppliedToPng_Then_InterpolatesStartToEndDeterministicPixels()
    {
        // Arrange
        byte[] src = CreateDeterministicPng(32, 16, 120, 120, 120, 255);
        var opts = new DocumentImageEffectOptions
        {
            GradientOverlayStyle = ImageGradientOverlayStyle.Linear,
            GradientStartColorHex = "#000000",
            GradientEndColorHex = "#FFFFFF",
            GradientAngleDegrees = 0.0,
            GradientOpacity = 1.0
        };

        // Act
        byte[] result = DocumentImageEffectProcessor.Apply(src, opts);
        bool decoded = PureManagedImageCodec.TryDecodePngOrBmp(result, out DecodedRgbaImage? img);

        // Assert
        Assert.IsTrue(decoded);
        Assert.IsNotNull(img);
        Assert.AreEqual(32, img.Width);
        byte leftR = img.RgbaPixels[0];
        byte rightR = img.RgbaPixels[(31 * 4)];
        Assert.IsTrue(leftR < 15, $"Expected dark left start color, actual R={leftR}.");
        Assert.IsTrue(rightR > 240, $"Expected bright right end color, actual R={rightR}.");
    }

    /// <summary>驗證灰階、負片、亮度對比與純託管外發光擴張邊界與透明度之確定性計算。</summary>
    [TestMethod]
    [DataRow(ImageColorTonePreset.Grayscale, DisplayName = "GrayscaleTone")]
    [DataRow(ImageColorTonePreset.Invert, DisplayName = "InvertTone")]
    [DataRow(ImageColorTonePreset.Sepia, DisplayName = "SepiaTone")]
    public void Given_TonePresetAndOuterGlow_When_Applied_Then_ProducesExpandedGlowingPng(ImageColorTonePreset preset)
    {
        // Arrange
        byte[] src = CreateDeterministicPng(24, 24, 200, 80, 40, 255);
        var opts = new DocumentImageEffectOptions
        {
            ColorTonePreset = preset,
            Brightness = 5.0,
            Contrast = 10.0,
            GlowColorHex = "#0F6CBD",
            GlowRadiusPt = 6.0
        };

        // Act
        byte[] result = DocumentImageEffectProcessor.Apply(src, opts);
        bool decoded = PureManagedImageCodec.TryDecodePngOrBmp(result, out DecodedRgbaImage? img);

        // Assert (Morion.Graphics outer glow uses 3x blurR smooth Gaussian-approx padding: 24 + 2*(6*3) = 60)
        Assert.IsTrue(decoded);
        Assert.IsNotNull(img);
        int expectedPad = 6 * 3;
        int expectedSize = 24 + (expectedPad * 2);
        Assert.AreEqual(expectedSize, img.Width);
        Assert.AreEqual(expectedSize, img.Height);
        byte cornerA = img.RgbaPixels[3];
        int haloCoord = expectedPad - 2;
        byte glowSampleA = img.RgbaPixels[((haloCoord * img.Width) + haloCoord) * 4 + 3];
        Assert.IsTrue(glowSampleA > 0, "Expected non-zero alpha inside outer glow halo.");
        Assert.IsTrue(cornerA < glowSampleA, $"Outer corner alpha ({cornerA}) should be dimmer than inner glow halo ({glowSampleA}).");
    }

    /// <summary>驗證無效漸變色碼或超界色調調整於語意檢查時明確失敗。</summary>
    [TestMethod]
    public void Given_InvalidGradientOrAdjustmentBounds_When_Validated_Then_ReturnsFalse()
    {
        // Arrange
        var invalidGrad = new DocumentImageEffectOptions { GradientStartColorHex = "NOTHEX", GradientOverlayStyle = ImageGradientOverlayStyle.Linear };
        var invalidBright = new DocumentImageEffectOptions { Brightness = 150.0 };

        // Act
        bool okGrad = invalidGrad.IsValid(out string? gradErr);
        bool okBright = invalidBright.IsValid(out string? brightErr);

        // Assert
        Assert.IsFalse(okGrad);
        Assert.IsFalse(string.IsNullOrWhiteSpace(gradErr));
        Assert.IsFalse(okBright);
        Assert.IsFalse(string.IsNullOrWhiteSpace(brightErr));
    }

    /// <summary>驗證 <see cref="MorionDocument.StampPdfImage"/> 支援旋轉角度、水平/垂直翻轉與陰影漸變特效且不破壞既有 PDF 結構。</summary>
    [TestMethod]
    public void Given_RotatedAndFlippedStampPdfImage_When_StampedOnPdf_Then_EmitsTransformMatrixAndValidPdf()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .AddHeading("Stamp Target", 1)
            .ToBytes();
        byte[] img = CreateDeterministicPng(20, 20, 15, 108, 189);
        var opts = new DocumentImageEffectOptions
        {
            GradientOverlayStyle = ImageGradientOverlayStyle.Radial,
            GradientStartColorHex = "#FFFFFF",
            GradientEndColorHex = "#000000",
            GradientOpacity = 0.45
        };

        // Act
        byte[] stamped = MorionDocument.StampPdfImage(
            pdf, img, page1Based: 1, xPt: 120.0, yPt: 200.0, maxWidthPt: 80.0, maxHeightPt: 80.0,
            effects: opts, rotationDegrees: 45.0, flipHorizontal: true, flipVertical: false);
        using PdfReaderDocument reader = PdfReaderDocument.Open(stamped);
        string rawStream = ReadAllPageContentText(reader, reader.GetPage(1).PageDict);

        // Assert
        Assert.AreEqual(1, reader.PageCount);
        StringAssert.Contains(rawStream, "0.707");
        StringAssert.Contains(rawStream, "/ImStamp1 Do");
    }

    private static string ReadAllPageContentText(PdfReaderDocument reader, PdfDict pageDict)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents))
        {
            return string.Empty;
        }

        PdfObject? resolved = reader.Resolve(rawContents);
        if (resolved is PdfStream single)
        {
            return Encoding.Latin1.GetString(reader.GetStreamBytes(single));
        }

        if (resolved is PdfArray arr)
        {
            var sb = new StringBuilder();
            foreach (PdfObject item in arr.Items)
            {
                if (reader.Resolve(item) is PdfStream part)
                {
                    sb.Append(Encoding.Latin1.GetString(reader.GetStreamBytes(part)));
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        return string.Empty;
    }
}
