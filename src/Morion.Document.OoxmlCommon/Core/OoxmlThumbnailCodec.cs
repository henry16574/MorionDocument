using System;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace Morion.Document.Core;

/// <summary>
/// Pure-BCL codec for reading and resolving OPC package thumbnails (<c>docProps/thumbnail.*</c>)
/// linked via the standard package relationship type.
/// </summary>
public static class OoxmlThumbnailCodec
{
    /// <summary>
    /// Standard OPC relationship type linking a package root (<c>_rels/.rels</c>) to its thumbnail part.
    /// </summary>
    public const string ThumbnailRelType =
        "http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail";

    private const string JpegPartPath = "docProps/thumbnail.jpeg";
    private const string PngPartPath = "docProps/thumbnail.png";
    private const string GifPartPath = "docProps/thumbnail.gif";
    private const string BmpPartPath = "docProps/thumbnail.bmp";

    private const string JpegContentType = "image/jpeg";
    private const string PngContentType = "image/png";
    private const string GifContentType = "image/gif";
    private const string BmpContentType = "image/bmp";

    private const string PackageRelsPath = "_rels/.rels";
    private const string ThumbnailPathPrefix = "docProps/thumbnail.";

    /// <summary>
    /// Inspects raw image header bytes and resolves the canonical OPC thumbnail part path
    /// (<c>docProps/thumbnail.*</c>) and MIME content type.
    /// Detects JPEG, PNG, GIF, and BMP signatures; defaults to PNG when the signature is unrecognized.
    /// </summary>
    /// <param name="imageBytes">Raw encoded image bytes.</param>
    /// <param name="contentType">Receives the resolved MIME content type (for example, <c>image/jpeg</c> or <c>image/png</c>).</param>
    /// <returns>The canonical OPC part path for the thumbnail.</returns>
    public static string ResolveThumbnailPartPath(ReadOnlySpan<byte> imageBytes, out string contentType)
    {
        if (IsJpegHeader(imageBytes))
        {
            contentType = JpegContentType;
            return JpegPartPath;
        }

        if (IsPngHeader(imageBytes))
        {
            contentType = PngContentType;
            return PngPartPath;
        }

        if (IsGifHeader(imageBytes))
        {
            contentType = GifContentType;
            return GifPartPath;
        }

        if (IsBmpHeader(imageBytes))
        {
            contentType = BmpContentType;
            return BmpPartPath;
        }

        contentType = PngContentType;
        return PngPartPath;
    }

    /// <summary>
    /// Reads the raw thumbnail image bytes from an OPC <see cref="ZipArchive"/>, resolving the target
    /// from <c>_rels/.rels</c> (<see cref="ThumbnailRelType"/>) or falling back to <c>docProps/thumbnail.*</c>.
    /// </summary>
    /// <param name="archive">The open OPC ZIP archive to inspect.</param>
    /// <returns>The raw thumbnail image bytes, or <see langword="null"/> if the package contains no thumbnail.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="archive"/> is <see langword="null"/>.</exception>
    public static byte[]? ReadThumbnail(ZipArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        long totalReadBytes = 0;

        string? relTarget = TryResolveThumbnailTargetFromPackageRels(archive, ref totalReadBytes);
        if (!string.IsNullOrEmpty(relTarget))
        {
            ZipArchiveEntry? targetEntry = FindEntryIgnoreCase(archive, relTarget);
            if (targetEntry is not null)
            {
                return ReadEntryBytes(targetEntry, ref totalReadBytes);
            }
        }

        ZipArchiveEntry? fallbackEntry = FindFallbackThumbnailEntry(archive);
        return fallbackEntry is not null
            ? ReadEntryBytes(fallbackEntry, ref totalReadBytes)
            : null;
    }

    private static string? TryResolveThumbnailTargetFromPackageRels(ZipArchive archive, ref long totalReadBytes)
    {
        ZipArchiveEntry? relsEntry = FindEntryIgnoreCase(archive, PackageRelsPath);
        if (relsEntry is null)
        {
            return null;
        }

        XDocument relsDoc;
        try
        {
            using Stream relsStream = relsEntry.Open();
            relsDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(relsStream, ref totalReadBytes, PackageRelsPath);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            return null;
        }

        XElement? root = relsDoc.Root;
        if (root is null)
        {
            return null;
        }

        foreach (XElement rel in root.Elements())
        {
            if (!string.Equals(rel.Name.LocalName, "Relationship", StringComparison.Ordinal))
            {
                continue;
            }

            string? type = (string?)rel.Attribute("Type");
            if (!string.Equals(type, ThumbnailRelType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? targetMode = (string?)rel.Attribute("TargetMode");
            if (string.Equals(targetMode, "External", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? rawTarget = (string?)rel.Attribute("Target");
            if (string.IsNullOrWhiteSpace(rawTarget))
            {
                continue;
            }

            try
            {
                string normalized = OoxmlXmlSecurity.NormalizeAndValidatePartPath(rawTarget);
                if (!string.IsNullOrEmpty(normalized))
                {
                    return normalized;
                }
            }
            catch (InvalidDataException)
            {
                continue;
            }
        }

        return null;
    }

    private static ZipArchiveEntry? FindFallbackThumbnailEntry(ZipArchive archive)
    {
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string path = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (path.StartsWith(ThumbnailPathPrefix, StringComparison.OrdinalIgnoreCase) &&
                path.Length > ThumbnailPathPrefix.Length &&
                path.IndexOf('/', ThumbnailPathPrefix.Length) < 0)
            {
                return entry;
            }
        }

        return null;
    }

    private static ZipArchiveEntry? FindEntryIgnoreCase(ZipArchive archive, string normalizedPath)
    {
        ZipArchiveEntry? direct = archive.GetEntry(normalizedPath);
        if (direct is not null)
        {
            return direct;
        }

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string candidate = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.Equals(candidate, normalizedPath, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry, ref long totalReadBytes)
    {
        using Stream stream = entry.Open();
        return OoxmlXmlSecurity.ReadBoundedBytes(stream, ref totalReadBytes, entry.FullName);
    }

    private static bool IsJpegHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    private static bool IsPngHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 8 &&
        data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
        data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A;

    private static bool IsGifHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 6 &&
        data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
        data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') &&
        data[5] == (byte)'a';

    private static bool IsBmpHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M';
}
