using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Media;

/// <summary>
/// Pure managed OOXML package media compressor supporting BMP-to-PNG conversion, PNG recompression,
/// optional opaque PNG-to-JPEG conversion, aspect-ratio downscaling, and metadata stripping.
/// </summary>
public static class OoxmlImageCompressor
{
    /// <summary>Compresses raster media inside an in-memory OOXML package (<c>.docx</c>, <c>.pptx</c>, <c>.xlsx</c>).</summary>
    public static (byte[] Bytes, OoxmlImageCompressionReport Report) Compress(
        byte[] packageBytes,
        OoxmlImageCompressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(packageBytes);

        TemplatePackage pkg = TemplatePackage.Open(packageBytes, "[Content_Types].xml");
        OoxmlImageCompressionReport innerReport = CompressPackageInPlace(pkg, options);
        byte[] compressedBytes = pkg.ToBytes();

        OoxmlImageCompressionReport finalReport = innerReport with
        {
            OriginalPackageBytes = packageBytes.LongLength,
            CompressedPackageBytes = compressedBytes.LongLength
        };

        return (compressedBytes, finalReport);
    }

    /// <summary>Compresses raster media inside <paramref name="inputPath"/> and writes the resulting package to <paramref name="outputPath"/>.</summary>
    public static OoxmlImageCompressionReport Compress(
        string inputPath,
        string outputPath,
        OoxmlImageCompressionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        byte[] inputBytes = File.ReadAllBytes(inputPath);
        (byte[] outputBytes, OoxmlImageCompressionReport report) = Compress(inputBytes, options);

        string fullOutput = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullOutput, outputBytes);
        return report;
    }

    /// <summary>
    /// Compresses raster media parts directly inside an open <see cref="TemplatePackage"/>,
    /// updating binary parts, <c>.rels</c> targets, and <c>[Content_Types].xml</c>.
    /// </summary>
    internal static OoxmlImageCompressionReport CompressPackageInPlace(
        TemplatePackage pkg,
        OoxmlImageCompressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pkg);
        options ??= new OoxmlImageCompressionOptions();

        List<string> mediaParts = pkg.BinaryParts.Keys
            .Where(OoxmlImageExtractor.IsMediaPartPath)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var entries = new List<OoxmlCompressedImageEntry>(mediaParts.Count);
        int imagesProcessed = 0;
        int imagesCompressed = 0;
        long originalMediaBytes = 0;
        long compressedMediaBytes = 0;

        foreach (string partPath in mediaParts)
        {
            byte[] originalBytes = pkg.BinaryParts[partPath];
            OoxmlImageInfo info;
            try
            {
                info = OoxmlImageHelper.Inspect(originalBytes);
            }
            catch (InvalidDataException)
            {
                continue;
            }

            imagesProcessed++;
            originalMediaBytes += originalBytes.LongLength;

            (byte[] Bytes, OoxmlImageFormat Format)? candidate = TryCompressImage(partPath, originalBytes, info, options);
            OoxmlImageInfo? candidateInfo = null;
            bool validCandidate = candidate is not null && candidate.Value.Bytes.Length > 0;
            if (validCandidate)
            {
                try
                {
                    candidateInfo = OoxmlImageHelper.Inspect(candidate!.Value.Bytes);
                }
                catch (InvalidDataException)
                {
                    validCandidate = false;
                }
            }

            bool changed = validCandidate && (
                candidate!.Value.Format != info.Format ||
                !candidate.Value.Bytes.AsSpan().SequenceEqual(originalBytes));

            bool accepted = changed && (!options.KeepOnlyIfSmaller || candidate!.Value.Bytes.Length < originalBytes.Length);
            if (accepted && candidateInfo is not null)
            {
                byte[] newBytes = candidate!.Value.Bytes;
                OoxmlImageFormat newFormat = candidateInfo.Value.Format;
                string newPartPath = ApplyCompressedMediaPart(pkg, partPath, info.Format, newFormat, candidateInfo.Value, newBytes);

                imagesCompressed++;
                compressedMediaBytes += newBytes.LongLength;
                entries.Add(new OoxmlCompressedImageEntry(
                    partPath,
                    newPartPath,
                    info.Format,
                    newFormat,
                    originalBytes.LongLength,
                    newBytes.LongLength));
            }
            else
            {
                compressedMediaBytes += originalBytes.LongLength;
                entries.Add(new OoxmlCompressedImageEntry(
                    partPath,
                    partPath,
                    info.Format,
                    info.Format,
                    originalBytes.LongLength,
                    originalBytes.LongLength));
            }
        }

        return new OoxmlImageCompressionReport(
            0,
            0,
            imagesProcessed,
            imagesCompressed,
            originalMediaBytes,
            compressedMediaBytes,
            entries);
    }

    private static (byte[] Bytes, OoxmlImageFormat Format)? TryCompressImage(
        string partPath,
        byte[] originalBytes,
        OoxmlImageInfo info,
        OoxmlImageCompressionOptions options)
    {
        if (options.CustomCompressor is not null)
        {
            var extracted = new OoxmlExtractedImage(
                partPath,
                Path.GetFileName(partPath),
                info.Format,
                info.ContentType,
                info.WidthPx,
                info.HeightPx,
                originalBytes.LongLength,
                originalBytes);
            return options.CustomCompressor(extracted);
        }

        (int targetW, int targetH, bool needsResize) = ComputeTargetDimensions(
            info.WidthPx,
            info.HeightPx,
            options.MaxWidthPx,
            options.MaxHeightPx);

        switch (info.Format)
        {
            case OoxmlImageFormat.Bmp:
                if (!options.ConvertBmpToPng && !needsResize && !options.ConvertOpaquePngToJpeg)
                {
                    return null;
                }

                if (!PureManagedImageCodec.TryDecodePngOrBmp(originalBytes, out DecodedRgbaImage? bmpImg))
                {
                    return null;
                }

                if (needsResize)
                {
                    bmpImg = PureManagedImageCodec.ResizeBilinear(bmpImg, targetW, targetH);
                }

                if (options.ConvertOpaquePngToJpeg && !bmpImg.HasNonOpaqueAlpha)
                {
                    return (PureManagedImageCodec.EncodeJpeg(bmpImg, options.JpegQuality), OoxmlImageFormat.Jpeg);
                }

                return (PureManagedImageCodec.EncodePng(bmpImg), OoxmlImageFormat.Png);

            case OoxmlImageFormat.Png:
                if ((needsResize || options.ConvertOpaquePngToJpeg || options.RecompressPng) &&
                    PureManagedImageCodec.TryDecodePngOrBmp(originalBytes, out DecodedRgbaImage? pngImg))
                {
                    if (needsResize)
                    {
                        pngImg = PureManagedImageCodec.ResizeBilinear(pngImg, targetW, targetH);
                    }

                    if (options.ConvertOpaquePngToJpeg && !pngImg.HasNonOpaqueAlpha)
                    {
                        return (PureManagedImageCodec.EncodeJpeg(pngImg, options.JpegQuality), OoxmlImageFormat.Jpeg);
                    }

                    if (needsResize || options.RecompressPng)
                    {
                        return (PureManagedImageCodec.EncodePng(pngImg), OoxmlImageFormat.Png);
                    }
                }

                if (options.StripMetadata)
                {
                    return (PureManagedImageCodec.StripPngAncillaryChunks(originalBytes), OoxmlImageFormat.Png);
                }

                return null;

            case OoxmlImageFormat.Jpeg:
                if ((needsResize || DocumentGraphicsRegistry.ImageCodecProvider is not null) &&
                    PureManagedImageCodec.TryDecodePngOrBmp(originalBytes, out DecodedRgbaImage? jpgImg))
                {
                    if (needsResize)
                    {
                        jpgImg = PureManagedImageCodec.ResizeBilinear(jpgImg, targetW, targetH);
                        return (PureManagedImageCodec.EncodeJpeg(jpgImg, options.JpegQuality), OoxmlImageFormat.Jpeg);
                    }

                    byte[] reencoded = PureManagedImageCodec.EncodeJpeg(jpgImg, options.JpegQuality);
                    if (options.StripMetadata)
                    {
                        byte[] stripped = PureManagedImageCodec.StripJpegMetadata(originalBytes);
                        if (options.KeepOnlyIfSmaller)
                        {
                            return (reencoded.Length < stripped.Length ? reencoded : stripped, OoxmlImageFormat.Jpeg);
                        }
                    }

                    return (reencoded, OoxmlImageFormat.Jpeg);
                }

                if (options.StripMetadata)
                {
                    return (PureManagedImageCodec.StripJpegMetadata(originalBytes), OoxmlImageFormat.Jpeg);
                }

                _ = DocumentGraphicsRegistry.RequireImageCodec();
                return null;

            default:
                return null;
        }
    }

    private static (int Width, int Height, bool NeedsResize) ComputeTargetDimensions(
        int width,
        int height,
        int? maxWidth,
        int? maxHeight)
    {
        double scaleW = maxWidth.HasValue && maxWidth.Value > 0 && width > maxWidth.Value
            ? (double)maxWidth.Value / width
            : 1.0;
        double scaleH = maxHeight.HasValue && maxHeight.Value > 0 && height > maxHeight.Value
            ? (double)maxHeight.Value / height
            : 1.0;
        double scale = Math.Min(scaleW, scaleH);
        if (scale >= 1.0)
        {
            return (width, height, false);
        }

        int targetW = Math.Max(1, (int)Math.Round(width * scale));
        int targetH = Math.Max(1, (int)Math.Round(height * scale));
        return (targetW, targetH, targetW != width || targetH != height);
    }

    private static string ApplyCompressedMediaPart(
        TemplatePackage pkg,
        string oldPartPath,
        OoxmlImageFormat oldFormat,
        OoxmlImageFormat newFormat,
        OoxmlImageInfo newInfo,
        byte[] newBytes)
    {
        if (newFormat == oldFormat)
        {
            pkg.BinaryParts[oldPartPath] = newBytes;
            string existingExt = Path.GetExtension(oldPartPath).TrimStart('.');
            if (!string.IsNullOrEmpty(existingExt))
            {
                pkg.EnsureDefaultContentType(existingExt, newInfo.ContentType);
            }

            return oldPartPath;
        }

        string newExt = newInfo.Extension;
        pkg.EnsureDefaultContentType(newExt, newInfo.ContentType);

        int lastSlash = oldPartPath.LastIndexOf('/');
        string dir = lastSlash < 0 ? string.Empty : oldPartPath[..lastSlash];
        string stem = Path.GetFileNameWithoutExtension(oldPartPath);
        string newPartPath = string.IsNullOrEmpty(dir) ? $"{stem}.{newExt}" : $"{dir}/{stem}.{newExt}";

        int suffix = 1;
        while (pkg.BinaryParts.ContainsKey(newPartPath) &&
               !string.Equals(newPartPath, oldPartPath, StringComparison.OrdinalIgnoreCase))
        {
            string candidateName = $"{stem}_c{suffix.ToString(CultureInfo.InvariantCulture)}.{newExt}";
            newPartPath = string.IsNullOrEmpty(dir) ? candidateName : $"{dir}/{candidateName}";
            suffix++;
        }

        pkg.BinaryParts.Remove(oldPartPath);
        pkg.BinaryParts[newPartPath] = newBytes;
        pkg.RemoveOverrideContentType(oldPartPath);
        UpdateRelationshipTargets(pkg, oldPartPath, newPartPath);
        return newPartPath;
    }

    private static void UpdateRelationshipTargets(TemplatePackage pkg, string oldPartPath, string newPartPath)
    {
        foreach (KeyValuePair<string, XDocument> kvp in pkg.XmlParts)
        {
            if (!kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(target))
                {
                    string resolved = OoxmlPackageValidator.ResolveTargetPath(sourceDir, target);
                    if (string.Equals(resolved, oldPartPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Uri.UnescapeDataString(resolved), oldPartPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(resolved, Uri.UnescapeDataString(oldPartPath), StringComparison.OrdinalIgnoreCase))
                    {
                        string updatedTarget = target.StartsWith('/') ? "/" + newPartPath : TemplatePackage.BuildRelativeTarget(sourceDir, newPartPath);
                        if (target.Contains('%', StringComparison.Ordinal))
                        {
                            updatedTarget = EscapeTargetUriSegments(updatedTarget);
                        }

                        rel.SetAttributeValue("Target", updatedTarget);
                    }
                }
            }
        }
    }

    private static string EscapeTargetUriSegments(string target)
    {
        string[] segments = target.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            if (segments[i].Length > 0 && segments[i] != "." && segments[i] != "..")
            {
                segments[i] = Uri.EscapeDataString(segments[i]);
            }
        }

        return string.Join('/', segments);
    }
}
