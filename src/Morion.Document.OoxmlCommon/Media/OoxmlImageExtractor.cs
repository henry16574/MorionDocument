using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace Morion.Document.Media;

/// <summary>
/// Extracts embedded raster media parts (<c>word/media/*</c>, <c>ppt/media/*</c>, <c>xl/media/*</c>) from OOXML packages.
/// </summary>
public static class OoxmlImageExtractor
{
    /// <summary>Extracts all valid raster media images from an OOXML file on disk, sorted by <see cref="OoxmlExtractedImage.PartPath"/>.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> Extract(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return Extract(fs);
    }

    /// <summary>Extracts all valid raster media images from an in-memory OOXML package, sorted by <see cref="OoxmlExtractedImage.PartPath"/>.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> Extract(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        using var ms = new MemoryStream(opcBytes, writable: false);
        return ExtractFromValidatedOpcStream(ms);
    }

    /// <summary>Extracts all valid raster media images from an OOXML package stream, sorted by <see cref="OoxmlExtractedImage.PartPath"/>.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> Extract(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        using var ms = new MemoryStream(opcBytes, writable: false);
        return ExtractFromValidatedOpcStream(ms);
    }

    private static List<OoxmlExtractedImage> ExtractFromValidatedOpcStream(Stream stream)
    {
        var results = new List<OoxmlExtractedImage>();
        var partNames = new List<string>();
        System.Xml.Linq.XDocument? ctDoc = null;
        long totalUncompressed = 0;

        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/'))
            {
                continue;
            }

            partNames.Add(norm);
            if (string.Equals(norm, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
            {
                using Stream ctStream = entry.Open();
                ctDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(ctStream, ref totalUncompressed, norm);
                continue;
            }

            if (!IsMediaPartPath(norm))
            {
                continue;
            }

            byte[] data;
            using (Stream entryStream = entry.Open())
            {
                data = OoxmlXmlSecurity.ReadBoundedBytes(entryStream, ref totalUncompressed, norm);
            }

            OoxmlImageInfo info;
            try
            {
                info = OoxmlImageHelper.Inspect(data);
            }
            catch (InvalidDataException)
            {
                continue;
            }

            string fileName = Path.GetFileName(norm);
            results.Add(new OoxmlExtractedImage(
                norm,
                fileName,
                info.Format,
                info.ContentType,
                info.WidthPx,
                info.HeightPx,
                data.LongLength,
                data));
        }

        if (OoxmlFormatCatalog.HasMacroParts(partNames, ctDoc))
        {
            throw new NotSupportedException("Macro-enabled Open XML packages are not supported.");
        }

        results.Sort((a, b) => string.Compare(a.PartPath, b.PartPath, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    /// <summary>
    /// Extracts all valid raster media images from <paramref name="packagePath"/> into <paramref name="outputDirectory"/>,
    /// sanitizing filenames, preventing directory traversal, and deduplicating colliding names across subdirectories.
    /// </summary>
    public static IReadOnlyList<OoxmlExtractedImageFile> ExtractToDirectory(
        string packagePath,
        string outputDirectory,
        bool overwrite = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        IReadOnlyList<OoxmlExtractedImage> images = Extract(packagePath);
        string fullRoot = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullRoot);

        string rootWithSeparator = fullRoot.EndsWith(Path.DirectorySeparatorChar) || fullRoot.EndsWith(Path.AltDirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var savedFiles = new List<OoxmlExtractedImageFile>(images.Count);

        for (int i = 0; i < images.Count; i++)
        {
            OoxmlExtractedImage img = images[i];
            string sanitized = SanitizeFileName(img.FileName, img.Format, i + 1);
            string uniqueName = EnsureUniqueName(sanitized, usedNames);

            string candidatePath = Path.GetFullPath(Path.Combine(fullRoot, uniqueName));
            if (!candidatePath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Refusing to write extracted image outside output directory: '{img.PartPath}'.");
            }

            FileMode mode = overwrite ? FileMode.Create : FileMode.CreateNew;
            using (var fs = new FileStream(candidatePath, mode, FileAccess.Write, FileShare.None))
            {
                fs.Write(img.Bytes, 0, img.Bytes.Length);
            }

            savedFiles.Add(new OoxmlExtractedImageFile(
                img.PartPath,
                candidatePath,
                img.Format,
                img.WidthPx,
                img.HeightPx,
                img.SizeBytes));
        }

        return savedFiles;
    }

    internal static bool IsMediaPartPath(string normalizedPath) =>
        normalizedPath.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase)
        || normalizedPath.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase)
        || normalizedPath.StartsWith("xl/media/", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeFileName(string rawName, OoxmlImageFormat format, int fallbackIndex)
    {
        string baseName = Path.GetFileName(rawName).Replace('/', '_').Replace('\\', '_');
        char[] invalid = Path.GetInvalidFileNameChars();
        if (baseName.IndexOfAny(invalid) >= 0)
        {
            char[] chars = baseName.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0)
                {
                    chars[i] = '_';
                }
            }

            baseName = new string(chars);
        }

        baseName = baseName.Trim();
        if (string.IsNullOrEmpty(baseName) || baseName is "." or "..")
        {
            return $"image_{fallbackIndex.ToString(CultureInfo.InvariantCulture)}.{GetDefaultExtension(format)}";
        }

        return baseName;
    }

    private static string EnsureUniqueName(string fileName, HashSet<string> usedNames)
    {
        if (usedNames.Add(fileName))
        {
            return fileName;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int suffix = 2;
        while (true)
        {
            string candidate = $"{stem}_{suffix.ToString(CultureInfo.InvariantCulture)}{ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }

            suffix++;
        }
    }

    private static string GetDefaultExtension(OoxmlImageFormat format) => format switch
    {
        OoxmlImageFormat.Png => "png",
        OoxmlImageFormat.Jpeg => "jpg",
        OoxmlImageFormat.Bmp => "bmp",
        OoxmlImageFormat.Gif => "gif",
        OoxmlImageFormat.WebP => "webp",
        OoxmlImageFormat.Svg => "svg",
        _ => "bin"
    };
}
