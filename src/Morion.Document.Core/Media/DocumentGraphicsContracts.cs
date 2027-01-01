using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace Morion.Document.Media;

/// <summary>
/// Represents an uncompressed 8-bit-per-channel RGBA image buffer exchanged with pluggable
/// <see cref="IDocumentImageCodecProvider"/> implementations (such as <c>Morion.Document.Graphics</c>).
/// </summary>
/// <param name="Width">Image width in pixels (must be positive).</param>
/// <param name="Height">Image height in pixels (must be positive).</param>
/// <param name="RgbaPixels">Row-major straight RGBA8888 pixel buffer of length at least <c>Width * Height * 4</c>.</param>
/// <param name="HasNonOpaqueAlpha">Whether any pixel has an alpha value strictly less than 255.</param>
public sealed record DocumentRgbaImage(
    int Width,
    int Height,
    byte[] RgbaPixels,
    bool HasNonOpaqueAlpha);

/// <summary>
/// Pluggable image codec contract for decoding, resizing, and encoding raster images inside <c>Morion.Document</c>.
/// Install <c>Morion.Document.Graphics</c> for the default <c>Morion.Graphics</c> implementation, or register a custom provider via <see cref="DocumentGraphicsRegistry"/>.
/// </summary>
public interface IDocumentImageCodecProvider
{
    /// <summary>Attempts to decode encoded raster bytes into a straight RGBA8888 image.</summary>
    /// <param name="encodedBytes">Encoded image payload (PNG, JPEG, BMP, GIF, WebP, or plugin format).</param>
    /// <param name="image">Decoded RGBA image when successful.</param>
    /// <returns><see langword="true"/> when decoding succeeds; otherwise <see langword="false"/>.</returns>
    bool TryDecode(ReadOnlySpan<byte> encodedBytes, [NotNullWhen(true)] out DocumentRgbaImage? image);

    /// <summary>Resizes an RGBA image to the requested pixel dimensions.</summary>
    /// <param name="source">Source RGBA image.</param>
    /// <param name="targetWidth">Target width in pixels.</param>
    /// <param name="targetHeight">Target height in pixels.</param>
    /// <returns>Resized RGBA image.</returns>
    DocumentRgbaImage Resize(DocumentRgbaImage source, int targetWidth, int targetHeight);

    /// <summary>Encodes an RGBA image into lossless PNG bytes.</summary>
    /// <param name="image">Source RGBA image.</param>
    /// <returns>PNG-encoded byte array.</returns>
    byte[] EncodePng(DocumentRgbaImage image);

    /// <summary>Encodes an RGBA image into baseline JPEG bytes.</summary>
    /// <param name="image">Source RGBA image.</param>
    /// <param name="quality">JPEG quality level (<c>1..100</c>).</param>
    /// <returns>JPEG-encoded byte array.</returns>
    byte[] EncodeJpeg(DocumentRgbaImage image, int quality);
}

/// <summary>
/// Pluggable raster image effects processor contract used by <see cref="DocumentImageEffectProcessor"/>.
/// Install <c>Morion.Document.Graphics</c> for the default <c>Morion.Graphics</c> implementation, or register a custom provider via <see cref="DocumentGraphicsRegistry"/>.
/// </summary>
public interface IDocumentImageEffectProvider
{
    /// <summary>Determines whether the supplied encoded image bytes can be decoded and processed for raster effects.</summary>
    /// <param name="sourceImageBytes">Raw encoded image bytes.</param>
    /// <returns><see langword="true"/> when supported for raster effect processing; otherwise <see langword="false"/>.</returns>
    bool CanProcess(ReadOnlySpan<byte> sourceImageBytes);

    /// <summary>Applies resolved visual <paramref name="options"/> to <paramref name="sourceImageBytes"/>.</summary>
    /// <param name="sourceImageBytes">Raw encoded image bytes.</param>
    /// <param name="options">Validated, effective effect options.</param>
    /// <returns>Processed encoded image bytes (typically RGBA PNG), or the original bytes if unchanged.</returns>
    byte[] Apply(byte[] sourceImageBytes, DocumentImageEffectOptions options);
}

/// <summary>
/// Pluggable SVG-to-PNG rasterizer contract used when embedding Office fallback raster thumbnails for SVG drawings.
/// Install <c>Morion.Document.Graphics</c> for the default <c>Morion.Graphics</c> implementation, or register a custom provider via <see cref="DocumentGraphicsRegistry"/>.
/// </summary>
public interface IDocumentSvgRasterizerProvider
{
    /// <summary>Attempts to rasterize raw UTF-8 SVG markup into a PNG byte array at the requested pixel dimensions.</summary>
    /// <param name="svgBytes">Raw SVG payload bytes.</param>
    /// <param name="widthPx">Target width in pixels.</param>
    /// <param name="heightPx">Target height in pixels.</param>
    /// <param name="pngBytes">Encoded PNG bytes when rasterization succeeds.</param>
    /// <returns><see langword="true"/> when rasterization succeeds; otherwise <see langword="false"/>.</returns>
    bool TryRasterizeToPng(ReadOnlySpan<byte> svgBytes, int widthPx, int heightPx, [NotNullWhen(true)] out byte[]? pngBytes);
}

/// <summary>
/// Thread-safe, reflection-free registry holding active imaging codec and raster-effect providers for <c>Morion.Document</c>.
/// When <c>Morion.Document.Graphics</c> is referenced, its module initializer registers the default <c>Morion.Graphics</c> providers automatically.
/// </summary>
public static class DocumentGraphicsRegistry
{
    private const string MissingGraphicsPackageMessage =
        "Raster image processing requires Morion.Document.Graphics (v1.2.0) to be installed and loaded, " +
        "or a custom provider to be registered via DocumentGraphicsRegistry.Register(...).";

    private static IDocumentImageCodecProvider? _imageCodecProvider;
    private static IDocumentImageEffectProvider? _imageEffectProvider;
    private static IDocumentSvgRasterizerProvider? _svgRasterizerProvider;

    /// <summary>Gets the currently registered <see cref="IDocumentImageCodecProvider"/>, or <see langword="null"/> if none is registered.</summary>
    public static IDocumentImageCodecProvider? ImageCodecProvider => Volatile.Read(ref _imageCodecProvider);

    /// <summary>Gets the currently registered <see cref="IDocumentImageEffectProvider"/>, or <see langword="null"/> if none is registered.</summary>
    public static IDocumentImageEffectProvider? ImageEffectProvider => Volatile.Read(ref _imageEffectProvider);

    /// <summary>Gets the currently registered <see cref="IDocumentSvgRasterizerProvider"/>, or <see langword="null"/> if none is registered.</summary>
    public static IDocumentSvgRasterizerProvider? SvgRasterizerProvider => Volatile.Read(ref _svgRasterizerProvider);

    /// <summary>Gets a value indicating whether an image codec provider is currently registered.</summary>
    public static bool IsImageCodecRegistered => ImageCodecProvider is not null;

    /// <summary>Gets a value indicating whether a raster image-effect provider is currently registered.</summary>
    public static bool IsImageEffectsRegistered => ImageEffectProvider is not null;

    /// <summary>Gets a value indicating whether an SVG rasterizer provider is currently registered.</summary>
    public static bool IsSvgRasterizerRegistered => SvgRasterizerProvider is not null;

    /// <summary>
    /// Registers or replaces the active image codec and/or image-effect providers.
    /// Passing <see langword="null"/> for a parameter clears that slot.
    /// </summary>
    /// <param name="imageCodec">Image codec provider implementation, or <see langword="null"/> to unregister.</param>
    /// <param name="imageEffects">Image-effect provider implementation, or <see langword="null"/> to unregister.</param>
    public static void Register(IDocumentImageCodecProvider? imageCodec, IDocumentImageEffectProvider? imageEffects)
    {
        Volatile.Write(ref _imageCodecProvider, imageCodec);
        Volatile.Write(ref _imageEffectProvider, imageEffects);
    }

    /// <summary>Registers or replaces the active SVG-to-PNG rasterizer provider.</summary>
    /// <param name="svgRasterizer">SVG rasterizer provider implementation, or <see langword="null"/> to unregister.</param>
    public static void RegisterSvgRasterizer(IDocumentSvgRasterizerProvider? svgRasterizer) =>
        Volatile.Write(ref _svgRasterizerProvider, svgRasterizer);

    /// <summary>
    /// Registers each provider only when its slot is currently <see langword="null"/>,
    /// ensuring compile-time auto-initialization never overwrites custom user registrations.
    /// </summary>
    /// <param name="imageCodec">Default image codec provider to fill when unset, or <see langword="null"/> to leave unchanged.</param>
    /// <param name="imageEffects">Default image-effect provider to fill when unset, or <see langword="null"/> to leave unchanged.</param>
    public static void RegisterIfUnset(IDocumentImageCodecProvider? imageCodec, IDocumentImageEffectProvider? imageEffects)
    {
        if (imageCodec is not null)
        {
            Interlocked.CompareExchange(ref _imageCodecProvider, imageCodec, null);
        }

        if (imageEffects is not null)
        {
            Interlocked.CompareExchange(ref _imageEffectProvider, imageEffects, null);
        }
    }

    /// <summary>Registers an SVG rasterizer provider only when the slot is currently unset.</summary>
    /// <param name="svgRasterizer">Default SVG rasterizer provider to fill when unset, or <see langword="null"/> to leave unchanged.</param>
    public static void RegisterSvgRasterizerIfUnset(IDocumentSvgRasterizerProvider? svgRasterizer)
    {
        if (svgRasterizer is not null)
        {
            Interlocked.CompareExchange(ref _svgRasterizerProvider, svgRasterizer, null);
        }
    }

    /// <summary>Clears all registered imaging providers so subsequent raster operations throw <see cref="NotSupportedException"/>.</summary>
    public static void Reset()
    {
        Volatile.Write(ref _imageCodecProvider, null);
        Volatile.Write(ref _imageEffectProvider, null);
        Volatile.Write(ref _svgRasterizerProvider, null);
    }

    internal static IDocumentImageCodecProvider RequireImageCodec() =>
        Volatile.Read(ref _imageCodecProvider) ?? throw new NotSupportedException(MissingGraphicsPackageMessage);

    internal static IDocumentImageEffectProvider RequireImageEffects() =>
        Volatile.Read(ref _imageEffectProvider) ?? throw new NotSupportedException(MissingGraphicsPackageMessage);
}
