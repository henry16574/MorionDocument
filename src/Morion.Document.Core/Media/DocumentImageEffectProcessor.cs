using System;

namespace Morion.Document.Media;

/// <summary>
/// Public facade for applying visual image blending and artistic effects.
/// Delegates raster processing to the registered <see cref="IDocumentImageEffectProvider"/> (<c>Morion.Document.Graphics</c>)
/// and throws <see cref="NotSupportedException"/> when no provider is loaded.
/// </summary>
public static class DocumentImageEffectProcessor
{
    /// <summary>
    /// Applies the specified visual <paramref name="options"/> to <paramref name="sourceImageBytes"/>
    /// via the registered <see cref="IDocumentImageEffectProvider"/>.
    /// Returns <paramref name="sourceImageBytes"/> unchanged when <paramref name="options"/> is <see langword="null"/> or has no active effects.
    /// </summary>
    /// <param name="sourceImageBytes">Raw source image bytes.</param>
    /// <param name="options">Effect configuration to apply, or <see langword="null"/> for no-op.</param>
    /// <returns>Processed encoded image bytes, or the original <paramref name="sourceImageBytes"/> when unchanged.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sourceImageBytes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="options"/> fails semantic validation.</exception>
    /// <exception cref="NotSupportedException">Thrown when <c>Morion.Document.Graphics</c> (or a custom provider) is not registered.</exception>
    public static byte[] Apply(byte[] sourceImageBytes, DocumentImageEffectOptions? options)
    {
        ArgumentNullException.ThrowIfNull(sourceImageBytes);
        if (options is null)
        {
            return sourceImageBytes;
        }

        if (!options.IsValid(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        DocumentImageEffectOptions eff = options.ResolveEffective();
        if (!eff.HasAnyEffect)
        {
            return sourceImageBytes;
        }

        return DocumentGraphicsRegistry.RequireImageEffects().Apply(sourceImageBytes, eff);
    }

    internal static bool CanDecodeToRgba(byte[] sourceImageBytes) =>
        sourceImageBytes is { Length: > 0 } && DocumentGraphicsRegistry.RequireImageCodec().TryDecode(sourceImageBytes, out _);

    internal static bool IsRasterEffectProcessed(byte[] sourceImageBytes, DocumentImageEffectOptions? options)
    {
        if (options is null || sourceImageBytes is not { Length: > 0 })
        {
            return false;
        }

        DocumentImageEffectOptions eff = options.ResolveEffective();
        return eff.HasAnyEffect && DocumentGraphicsRegistry.RequireImageEffects().CanProcess(sourceImageBytes);
    }
}
