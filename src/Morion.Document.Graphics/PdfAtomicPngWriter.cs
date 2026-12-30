using System;
using System.IO;
using Morion.Document.Media;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics;

/// <summary>
/// 提供純託管 RGBA8888 與 PNG 之間的編解碼及原子覆寫磁碟檔案輔助方法（基於 <see cref="PngCodec"/> 與 <see cref="ImageCodec"/>）。
/// </summary>
public static class PdfAtomicPngWriter
{
    /// <summary>
    /// 將 RGBA8888 像素緩衝區編碼為無損 PNG 位元組陣列。
    /// </summary>
    /// <param name="rgbaBytes">來源 RGBA8888 像素陣列。</param>
    /// <param name="width">影像寬度（像素）。</param>
    /// <param name="height">影像高度（像素）。</param>
    /// <returns>編碼完成之 PNG 位元組陣列。</returns>
    public static byte[] EncodeRgbaToPngBytes(byte[] rgbaBytes, int width, int height)
    {
        int byteLen = ValidateRgbaBuffer(rgbaBytes, width, height);
        return PngCodec.Encode(rgbaBytes.AsSpan(0, byteLen), width, height);
    }

    /// <summary>
    /// 將 RGBA8888 像素緩衝區編碼為 PNG 並透過同目錄暫存檔原子移動寫入目標路徑。
    /// </summary>
    /// <param name="rgbaBytes">來源 RGBA8888 像素陣列。</param>
    /// <param name="width">影像寬度（像素）。</param>
    /// <param name="height">影像高度（像素）。</param>
    /// <param name="targetPath">目標 PNG 檔案路徑。</param>
    /// <returns>已寫入的目標檔案完整路徑。</returns>
    public static string SaveRgbaToPngFile(byte[] rgbaBytes, int width, int height, string targetPath)
    {
        int byteLen = ValidateRgbaBuffer(rgbaBytes, width, height);
        return SaveRgbaSpanToPngFile(rgbaBytes.AsSpan(0, byteLen), width, height, targetPath);
    }

    internal static string SaveRgbaSpanToPngFile(ReadOnlySpan<byte> rgbaBytes, int width, int height, string targetPath)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(height, 0);
        long required = (long)width * height * 4L;
        if (rgbaBytes.Length < required)
        {
            throw new ArgumentException($"RGBA buffer length ({rgbaBytes.Length}) is smaller than required ({required}).", nameof(rgbaBytes));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        using var pngWriter = new PooledByteBufferWriter();
        PngCodec.Encode(rgbaBytes[..(int)required], width, height, pngWriter);
        string fullPath = Path.GetFullPath(targetPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = string.IsNullOrEmpty(directory)
            ? $".morion-tmp-{Guid.NewGuid():N}.png"
            : Path.Combine(directory, $".morion-tmp-{Guid.NewGuid():N}.png");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(pngWriter.WrittenSpan);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return fullPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>
    /// 從磁碟讀取 PNG（或 <see cref="ImageCodec"/> 支援之影像檔）並解碼為 RGBA8888 像素緩衝區。
    /// </summary>
    /// <param name="filePath">影像檔案路徑。</param>
    /// <param name="rgbaBytes">成功時輸出解碼後的 RGBA8888 像素陣列。</param>
    /// <param name="width">成功時輸出影像寬度（像素）。</param>
    /// <param name="height">成功時輸出影像高度（像素）。</param>
    /// <returns>解碼成功時回傳 <see langword="true"/>，否則回傳 <see langword="false"/>。</returns>
    public static bool TryDecodeRgbaFromPngFile(string filePath, out byte[] rgbaBytes, out int width, out int height)
    {
        rgbaBytes = [];
        width = 0;
        height = 0;

        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        try
        {
            if (!File.Exists(filePath))
                return false;

            byte[] encoded = File.ReadAllBytes(filePath);
            IDocumentImageCodecProvider? customCodec = DocumentGraphicsRegistry.ImageCodecProvider;
            if (customCodec is not null and not MorionGraphicsImageCodecProvider &&
                customCodec.TryDecode(encoded, out DocumentRgbaImage? customImg) &&
                customImg.Width > 0 && customImg.Height > 0 &&
                customImg.RgbaPixels is { } customPixels &&
                customPixels.LongLength >= (long)customImg.Width * customImg.Height * 4L)
            {
                rgbaBytes = customPixels;
                width = customImg.Width;
                height = customImg.Height;
                return true;
            }

            if (!ImageCodec.TryDecode(encoded, out RgbaImage? image, out _))
                return false;

            rgbaBytes = image.RgbaPixels;
            width = image.Width;
            height = image.Height;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static int ValidateRgbaBuffer(byte[] rgbaBytes, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(rgbaBytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(height, 0);
        long required = (long)width * height * 4L;
        if (required > int.MaxValue || rgbaBytes.LongLength < required)
        {
            throw new ArgumentException($"RGBA buffer length ({rgbaBytes.Length}) is smaller than required ({required}).", nameof(rgbaBytes));
        }

        return (int)required;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors while propagating the original I/O failure.
        }
    }
}
