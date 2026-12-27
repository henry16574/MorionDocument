using System;
using System.Diagnostics.CodeAnalysis;
using Morion.Document.Media;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics;

/// <summary>
/// 預設以純託管 <c>Morion.Graphics</c> 實作之 <see cref="IDocumentImageCodecProvider"/>，
/// 提供 PNG / JPEG / BMP / GIF / WebP（及已註冊之次世代外掛格式）解碼、雙線性縮放與 PNG/JPEG 編碼能力。
/// </summary>
public sealed class MorionGraphicsImageCodecProvider : IDocumentImageCodecProvider
{
    /// <summary>取得預設共用的 <see cref="MorionGraphicsImageCodecProvider"/> 單例。</summary>
    public static MorionGraphicsImageCodecProvider Default { get; } = new();

    /// <summary>嘗試使用 <c>Morion.Graphics.Imaging.ImageCodec</c> 解碼點陣影像為未預乘 RGBA8888。</summary>
    /// <param name="encodedBytes">原始編碼影像位元組。</param>
    /// <param name="image">解碼成功時回傳之 RGBA 影像。</param>
    /// <returns>解碼成功回傳 <see langword="true"/>，否則回傳 <see langword="false"/>。</returns>
    public bool TryDecode(ReadOnlySpan<byte> encodedBytes, [NotNullWhen(true)] out DocumentRgbaImage? image)
    {
        if (ImageCodec.TryDecode(encodedBytes, out RgbaImage? decoded, out _))
        {
            image = new DocumentRgbaImage(decoded.Width, decoded.Height, decoded.RgbaPixels, decoded.HasNonOpaqueAlpha);
            return true;
        }

        image = null;
        return false;
    }

    /// <summary>使用 <c>Morion.Graphics.Imaging.ImageResizer</c> 執行雙線性縮放。</summary>
    /// <param name="source">來源 RGBA 影像。</param>
    /// <param name="targetWidth">目標寬度（像素）。</param>
    /// <param name="targetHeight">目標高度（像素）。</param>
    /// <returns>縮放後的 RGBA 影像。</returns>
    public DocumentRgbaImage Resize(DocumentRgbaImage source, int targetWidth, int targetHeight)
    {
        ValidateRgbaImage(source, nameof(source));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetWidth, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetHeight, 0);

        var src = new RgbaImage(source.Width, source.Height, source.RgbaPixels, source.HasNonOpaqueAlpha);
        RgbaImage resized = ImageResizer.ResizeBilinear(src, targetWidth, targetHeight);
        return new DocumentRgbaImage(resized.Width, resized.Height, resized.RgbaPixels, resized.HasNonOpaqueAlpha);
    }

    /// <summary>使用 <c>Morion.Graphics.Imaging.ImageCodec.EncodePng</c> 編碼為無損 PNG。</summary>
    /// <param name="image">來源 RGBA 影像。</param>
    /// <returns>PNG 編碼位元組陣列。</returns>
    public byte[] EncodePng(DocumentRgbaImage image)
    {
        ValidateRgbaImage(image, nameof(image));
        return ImageCodec.EncodePng(image.RgbaPixels, image.Width, image.Height);
    }

    /// <summary>使用 <c>Morion.Graphics.Imaging.ImageCodec.EncodeJpeg</c> 編碼為基準 JPEG。</summary>
    /// <param name="image">來源 RGBA 影像。</param>
    /// <param name="quality">JPEG 品質（1–100）。</param>
    /// <returns>JPEG 編碼位元組陣列。</returns>
    public byte[] EncodeJpeg(DocumentRgbaImage image, int quality)
    {
        ValidateRgbaImage(image, nameof(image));
        return ImageCodec.EncodeJpeg(image.RgbaPixels, image.Width, image.Height, Math.Clamp(quality, 1, 100));
    }

    private static void ValidateRgbaImage(DocumentRgbaImage image, string paramName)
    {
        ArgumentNullException.ThrowIfNull(image, paramName);
        if (image.Width <= 0 || image.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, "DocumentRgbaImage dimensions must be positive.");
        }

        if (image.RgbaPixels is null || image.RgbaPixels.LongLength < (long)image.Width * image.Height * 4L)
        {
            throw new ArgumentException("DocumentRgbaImage pixel buffer is null or smaller than Width * Height * 4.", paramName);
        }
    }
}
