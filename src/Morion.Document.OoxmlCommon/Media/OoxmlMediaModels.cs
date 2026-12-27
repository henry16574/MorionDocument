using System;
using System.Collections.Generic;

namespace Morion.Document.Media;

/// <summary>
/// Raster image binary and metadata extracted from an OOXML package media part.
/// </summary>
public sealed record OoxmlExtractedImage(
    string PartPath,
    string FileName,
    OoxmlImageFormat Format,
    string ContentType,
    int WidthPx,
    int HeightPx,
    long SizeBytes,
    byte[] Bytes);

/// <summary>
/// Metadata describing an extracted OOXML media image saved to disk.
/// </summary>
public sealed record OoxmlExtractedImageFile(
    string PartPath,
    string OutputFilePath,
    OoxmlImageFormat Format,
    int WidthPx,
    int HeightPx,
    long SizeBytes);

/// <summary>
/// Configuration options controlling pure-managed OOXML media image compression.
/// </summary>
public sealed class OoxmlImageCompressionOptions
{
    private int _jpegQuality = 80;

    /// <summary>Maximum target width in pixels when downscaling; null keeps original width unless constrained by <see cref="MaxHeightPx"/>.</summary>
    public int? MaxWidthPx { get; set; }

    /// <summary>Maximum target height in pixels when downscaling; null keeps original height unless constrained by <see cref="MaxWidthPx"/>.</summary>
    public int? MaxHeightPx { get; set; }

    /// <summary>JPEG encoding quality in range 1..100 (default 80).</summary>
    public int JpegQuality
    {
        get => _jpegQuality;
        set => _jpegQuality = Math.Clamp(value, 1, 100);
    }

    /// <summary>Converts 24-bit and 32-bit BMP images to lossless PNG (default true).</summary>
    public bool ConvertBmpToPng { get; set; } = true;

    /// <summary>Converts opaque PNG images (no non-opaque alpha pixels) to baseline JPEG (default false).</summary>
    public bool ConvertOpaquePngToJpeg { get; set; }

    /// <summary>Recompresses decoded PNG images with smallest zlib compression and optimal scanline filtering (default true).</summary>
    public bool RecompressPng { get; set; } = true;

    /// <summary>Strips ancillary PNG chunks and JPEG EXIF/APP1..APP15/COM metadata (default true).</summary>
    public bool StripMetadata { get; set; } = true;

    /// <summary>Keeps compressed bytes only when strictly smaller than original bytes (default true).</summary>
    public bool KeepOnlyIfSmaller { get; set; } = true;

    /// <summary>Optional custom compressor delegate invoked instead of built-in compression.</summary>
    public Func<OoxmlExtractedImage, (byte[] Bytes, OoxmlImageFormat Format)?>? CustomCompressor { get; set; }

    /// <summary>Sets maximum bounding dimensions in pixels while preserving aspect ratio.</summary>
    public OoxmlImageCompressionOptions MaxDimensions(int maxWidthPx, int maxHeightPx)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxWidthPx, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxHeightPx, 0);
        MaxWidthPx = maxWidthPx;
        MaxHeightPx = maxHeightPx;
        return this;
    }

    /// <summary>Sets JPEG compression quality (clamped to 1..100).</summary>
    public OoxmlImageCompressionOptions WithJpegQuality(int quality)
    {
        JpegQuality = quality;
        return this;
    }

    /// <summary>Controls whether BMP images are converted to PNG.</summary>
    public OoxmlImageCompressionOptions WithConvertBmpToPng(bool enabled = true)
    {
        ConvertBmpToPng = enabled;
        return this;
    }

    /// <summary>Controls whether opaque PNG images are converted to baseline JPEG.</summary>
    public OoxmlImageCompressionOptions WithConvertOpaquePngToJpeg(bool enabled = true)
    {
        ConvertOpaquePngToJpeg = enabled;
        return this;
    }

    /// <summary>Controls whether ancillary PNG chunks and JPEG metadata markers are stripped.</summary>
    public OoxmlImageCompressionOptions WithStripMetadata(bool enabled = true)
    {
        StripMetadata = enabled;
        return this;
    }
}

/// <summary>
/// Per-image compression outcome within an OOXML package.
/// </summary>
public sealed record OoxmlCompressedImageEntry(
    string OriginalPartPath,
    string NewPartPath,
    OoxmlImageFormat OriginalFormat,
    OoxmlImageFormat NewFormat,
    long OriginalBytes,
    long CompressedBytes);

/// <summary>
/// Summary report produced by <see cref="OoxmlImageCompressor"/>.
/// </summary>
public sealed record OoxmlImageCompressionReport(
    long OriginalPackageBytes,
    long CompressedPackageBytes,
    int ImagesProcessed,
    int ImagesCompressed,
    long OriginalMediaBytes,
    long CompressedMediaBytes,
    IReadOnlyList<OoxmlCompressedImageEntry> Entries)
{
    /// <summary>Total bytes saved across media parts.</summary>
    public long SavedMediaBytes => OriginalMediaBytes - CompressedMediaBytes;

    /// <summary>Total bytes saved across the serialized OPC package.</summary>
    public long SavedPackageBytes => OriginalPackageBytes - CompressedPackageBytes;
}
