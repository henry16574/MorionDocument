using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Writes OPC (Open Packaging Conventions) ZIP archives with UTF-8 no-BOM XML,
/// <c>[Content_Types].xml</c>, and <c>.rels</c> relationship parts.
/// </summary>
internal sealed class OpcPackageWriter
{
    private const int NoCompressionThresholdBytes = 1024;
    private const int MaxThreadLocalZipBufferCapacity = 262_144;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly XmlWriterSettings SharedXmlSettings = new()
    {
        Encoding = Utf8NoBom,
        Indent = false,
        OmitXmlDeclaration = false,
        CloseOutput = false
    };

    private static readonly string[] CachedRelIds = BuildCachedRelIds();

    [ThreadStatic]
    private static MemoryStream? t_reusableZipStream;

    private readonly List<Utf8PartEntry> _utf8Parts = new(8);
    private readonly List<RelationshipGroup> _relationships = new(4);
    private Dictionary<string, byte[]>? _binaryParts;
    private Dictionary<string, XDocument>? _xmlParts;
    private Dictionary<string, string>? _extraDefaultContentTypes;
    private Dictionary<string, string>? _extraOverrideContentTypes;
    private readonly DateTimeOffset _entryTimestamp;

    public OpcPackageWriter(DateTime? entryTimestampUtc = null)
    {
        DateTime utc = entryTimestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        if (utc.Year < 1980)
        {
            utc = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        _entryTimestamp = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
    }

    public void AddDefaultContentType(string extension, string contentType)
    {
        string ext = extension.Length > 0 && extension[0] == '.'
            ? extension[1..].ToLowerInvariant()
            : extension.ToLowerInvariant();
        if (string.Equals(ext, "rels", StringComparison.Ordinal) &&
            string.Equals(contentType, "application/vnd.openxmlformats-package.relationships+xml", StringComparison.Ordinal))
        {
            return;
        }

        if (string.Equals(ext, "xml", StringComparison.Ordinal) &&
            string.Equals(contentType, "application/xml", StringComparison.Ordinal))
        {
            return;
        }

        (_extraDefaultContentTypes ??= new Dictionary<string, string>(4, StringComparer.OrdinalIgnoreCase))[ext] = contentType;
    }

    public void AddOverrideContentType(string partUri, string contentType)
    {
        string normalized = partUri.Length > 0 && partUri[0] == '/'
            ? partUri
            : "/" + partUri;
        (_extraOverrideContentTypes ??= new Dictionary<string, string>(8, StringComparer.OrdinalIgnoreCase))[normalized] = contentType;
    }

    public void AddXmlPart(string partPath, XDocument document, string? contentType = null)
    {
        string normalized = NormalizePartPath(partPath);
        RemoveUtf8Part(normalized);
        _binaryParts?.Remove(normalized);
        (_xmlParts ??= new Dictionary<string, XDocument>(4, StringComparer.OrdinalIgnoreCase))[normalized] = document;
        if (!string.IsNullOrEmpty(contentType))
        {
            AddOverrideContentType(normalized, contentType);
        }
    }

    public void AddUtf8XmlPart(string partPath, ReadOnlyMemory<byte> utf8XmlBytes, string? contentType = null)
    {
        string normalized = NormalizePartPath(partPath);
        _xmlParts?.Remove(normalized);
        _binaryParts?.Remove(normalized);
        string? slashUri = string.IsNullOrEmpty(contentType) ? null : "/" + normalized;
        UpsertUtf8Part(normalized, utf8XmlBytes, slashUri, contentType);
    }

    public void AddTrustedUtf8XmlPart(
        string normalizedPartPath,
        ReadOnlyMemory<byte> utf8XmlBytes,
        string? slashPrefixedPartUri = null,
        string? contentType = null)
    {
        _xmlParts?.Remove(normalizedPartPath);
        _binaryParts?.Remove(normalizedPartPath);
        string? slashUri = string.IsNullOrEmpty(contentType)
            ? null
            : (slashPrefixedPartUri ?? ("/" + normalizedPartPath));
        UpsertUtf8Part(normalizedPartPath, utf8XmlBytes, slashUri, contentType);
    }

    public void AddBinaryPart(string partPath, byte[] bytes, string? defaultExtension = null, string? contentType = null)
    {
        string normalized = NormalizePartPath(partPath);
        _xmlParts?.Remove(normalized);
        RemoveUtf8Part(normalized);
        (_binaryParts ??= new Dictionary<string, byte[]>(4, StringComparer.OrdinalIgnoreCase))[normalized] = bytes;
        if (!string.IsNullOrEmpty(defaultExtension) && !string.IsNullOrEmpty(contentType))
        {
            AddDefaultContentType(defaultExtension, contentType);
        }
    }

    public string AddRelationship(string sourcePartPath, string relationshipType, string target, bool isExternal = false)
    {
        string relsPath = string.IsNullOrEmpty(sourcePartPath)
            ? "_rels/.rels"
            : BuildRelsPath(sourcePartPath);
        return AddTrustedRelationship(relsPath, relationshipType, target, isExternal);
    }

    public string AddTrustedRelationship(string relsPath, string relationshipType, string target, bool isExternal = false)
    {
        List<OpcRelationship> list = GetOrCreateRelationshipList(relsPath);
        int next = list.Count + 1;
        string id;
        while (true)
        {
            id = (uint)next < (uint)CachedRelIds.Length
                ? CachedRelIds[next]
                : string.Create(CultureInfo.InvariantCulture, $"rId{next}");
            next++;
            if (!ContainsRelId(list, id))
            {
                break;
            }
        }

        list.Add(new OpcRelationship(id, relationshipType, target, isExternal));
        return id;
    }

    public void AddRelationshipWithId(string sourcePartPath, string id, string relationshipType, string target, bool isExternal = false)
    {
        string relsPath = string.IsNullOrEmpty(sourcePartPath)
            ? "_rels/.rels"
            : BuildRelsPath(sourcePartPath);

        List<OpcRelationship> list = GetOrCreateRelationshipList(relsPath);
        var rel = new OpcRelationship(id, relationshipType, target, isExternal);
        int existingIdx = FindRelIdIndex(list, id);
        if (existingIdx >= 0)
        {
            list[existingIdx] = rel;
        }
        else
        {
            list.Add(rel);
        }
    }

    public byte[] ToBytes()
    {
        MemoryStream? ms = t_reusableZipStream;
        if (ms is not null)
        {
            t_reusableZipStream = null;
            ms.SetLength(0);
        }
        else
        {
            int estimatedBytes = 4096 + ((_utf8Parts.Count + (_xmlParts?.Count ?? 0) + _relationships.Count) * 1024);
            if (_binaryParts is not null)
            {
                foreach (byte[] bin in _binaryParts.Values)
                {
                    estimatedBytes += bin.Length + 128;
                }
            }

            ms = new MemoryStream(Math.Clamp(estimatedBytes, 8192, MaxThreadLocalZipBufferCapacity));
        }

        try
        {
            WriteTo(ms);
            int len = checked((int)ms.Length);
            if (len == 0)
            {
                return [];
            }

            byte[] result = GC.AllocateUninitializedArray<byte>(len);
            ms.GetBuffer().AsSpan(0, len).CopyTo(result);
            return result;
        }
        finally
        {
            if (ms.Capacity <= MaxThreadLocalZipBufferCapacity)
            {
                ms.SetLength(0);
                t_reusableZipStream = ms;
            }
        }
    }

    public void WriteTo(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var scratch = new PooledUtf8XmlWriter(4096);
        try
        {
            WriteContentTypesEntry(archive, ref scratch);

            for (int i = 0; i < _relationships.Count; i++)
            {
                RelationshipGroup group = _relationships[i];
                WriteRelationshipsEntry(archive, group.RelsPath, group.Items, ref scratch);
            }
        }
        finally
        {
            scratch.Dispose();
        }

        for (int i = 0; i < _utf8Parts.Count; i++)
        {
            Utf8PartEntry part = _utf8Parts[i];
            CompressionLevel level = part.Bytes.Length <= NoCompressionThresholdBytes
                ? CompressionLevel.NoCompression
                : CompressionLevel.Fastest;
            ZipArchiveEntry entry = archive.CreateEntry(part.PartPath, level);
            entry.LastWriteTime = _entryTimestamp;
            using Stream entryStream = entry.Open();
            entryStream.Write(part.Bytes.Span);
        }

        if (_xmlParts is not null)
        {
            foreach (KeyValuePair<string, XDocument> kvp in _xmlParts)
            {
                WriteXmlEntry(archive, kvp.Key, kvp.Value);
            }
        }

        if (_binaryParts is not null)
        {
            foreach (KeyValuePair<string, byte[]> kvp in _binaryParts)
            {
                CompressionLevel level = kvp.Value.Length <= NoCompressionThresholdBytes || IsPrecompressedMediaPath(kvp.Key)
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Fastest;
                ZipArchiveEntry entry = archive.CreateEntry(kvp.Key, level);
                entry.LastWriteTime = _entryTimestamp;
                using Stream entryStream = entry.Open();
                entryStream.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }
    }

    private static bool IsPrecompressedMediaPath(string path) =>
        path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

    private void WriteContentTypesEntry(ZipArchive archive, ref PooledUtf8XmlWriter scratch)
    {
        scratch.ResetScratch();
        scratch.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"u8);

        if (_extraDefaultContentTypes is null)
        {
            scratch.WriteRaw("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"u8);
        }
        else
        {
            if (!_extraDefaultContentTypes.ContainsKey("rels"))
            {
                scratch.WriteRaw("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"u8);
            }

            if (!_extraDefaultContentTypes.ContainsKey("xml"))
            {
                scratch.WriteRaw("<Default Extension=\"xml\" ContentType=\"application/xml\"/>"u8);
            }

            foreach (KeyValuePair<string, string> kvp in _extraDefaultContentTypes)
            {
                scratch.WriteRaw("<Default Extension=\""u8);
                scratch.WriteXmlAttrSanitized(kvp.Key);
                scratch.WriteRaw("\" ContentType=\""u8);
                scratch.WriteXmlAttrSanitized(kvp.Value);
                scratch.WriteRaw("\"/>"u8);
            }
        }

        for (int i = 0; i < _utf8Parts.Count; i++)
        {
            Utf8PartEntry part = _utf8Parts[i];
            if (part.SlashUri is not null &&
                part.ContentType is not null &&
                (_extraOverrideContentTypes is null || !_extraOverrideContentTypes.ContainsKey(part.SlashUri)))
            {
                scratch.WriteRaw("<Override PartName=\""u8);
                scratch.WriteXmlAttrSanitized(part.SlashUri);
                scratch.WriteRaw("\" ContentType=\""u8);
                scratch.WriteXmlAttrSanitized(part.ContentType);
                scratch.WriteRaw("\"/>"u8);
            }
        }

        if (_extraOverrideContentTypes is not null)
        {
            foreach (KeyValuePair<string, string> kvp in _extraOverrideContentTypes)
            {
                scratch.WriteRaw("<Override PartName=\""u8);
                scratch.WriteXmlAttrSanitized(kvp.Key);
                scratch.WriteRaw("\" ContentType=\""u8);
                scratch.WriteXmlAttrSanitized(kvp.Value);
                scratch.WriteRaw("\"/>"u8);
            }
        }

        scratch.WriteRaw("</Types>"u8);

        CompressionLevel level = scratch.Position <= NoCompressionThresholdBytes
            ? CompressionLevel.NoCompression
            : CompressionLevel.Fastest;
        ZipArchiveEntry entry = archive.CreateEntry("[Content_Types].xml", level);
        entry.LastWriteTime = _entryTimestamp;
        using Stream entryStream = entry.Open();
        scratch.CopyTo(entryStream);
    }

    private void WriteRelationshipsEntry(
        ZipArchive archive,
        string relsPath,
        List<OpcRelationship> rels,
        ref PooledUtf8XmlWriter scratch)
    {
        scratch.ResetScratch();
        scratch.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"u8);

        for (int i = 0; i < rels.Count; i++)
        {
            OpcRelationship rel = rels[i];
            scratch.WriteRaw("<Relationship Id=\""u8);
            scratch.WriteXmlAttrSanitized(rel.Id);
            scratch.WriteRaw("\" Type=\""u8);
            scratch.WriteXmlAttrSanitized(rel.Type);
            scratch.WriteRaw("\" Target=\""u8);
            scratch.WriteXmlAttrSanitized(rel.Target);
            if (rel.IsExternal)
            {
                scratch.WriteRaw("\" TargetMode=\"External\"/>"u8);
            }
            else
            {
                scratch.WriteRaw("\"/>"u8);
            }
        }

        scratch.WriteRaw("</Relationships>"u8);

        CompressionLevel level = scratch.Position <= NoCompressionThresholdBytes
            ? CompressionLevel.NoCompression
            : CompressionLevel.Fastest;
        ZipArchiveEntry entry = archive.CreateEntry(relsPath, level);
        entry.LastWriteTime = _entryTimestamp;
        using Stream entryStream = entry.Open();
        scratch.CopyTo(entryStream);
    }

    private void WriteXmlEntry(ZipArchive archive, string entryPath, XDocument document)
    {
        ZipArchiveEntry entry = archive.CreateEntry(entryPath, CompressionLevel.Fastest);
        entry.LastWriteTime = _entryTimestamp;
        using Stream entryStream = entry.Open();
        using var writer = XmlWriter.Create(entryStream, SharedXmlSettings);
        document.Save(writer);
    }

    private void UpsertUtf8Part(string partPath, ReadOnlyMemory<byte> bytes, string? slashUri, string? contentType)
    {
        var entry = new Utf8PartEntry(partPath, bytes, slashUri, contentType);
        for (int i = 0; i < _utf8Parts.Count; i++)
        {
            if (string.Equals(_utf8Parts[i].PartPath, partPath, StringComparison.OrdinalIgnoreCase))
            {
                _utf8Parts[i] = entry;
                return;
            }
        }

        _utf8Parts.Add(entry);
    }

    private void RemoveUtf8Part(string partPath)
    {
        for (int i = 0; i < _utf8Parts.Count; i++)
        {
            if (string.Equals(_utf8Parts[i].PartPath, partPath, StringComparison.OrdinalIgnoreCase))
            {
                _utf8Parts.RemoveAt(i);
                return;
            }
        }
    }

    private List<OpcRelationship> GetOrCreateRelationshipList(string relsPath)
    {
        for (int i = 0; i < _relationships.Count; i++)
        {
            if (string.Equals(_relationships[i].RelsPath, relsPath, StringComparison.OrdinalIgnoreCase))
            {
                return _relationships[i].Items;
            }
        }

        var list = new List<OpcRelationship>(6);
        _relationships.Add(new RelationshipGroup(relsPath, list));
        return list;
    }

    private static bool ContainsRelId(List<OpcRelationship> list, string id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static int FindRelIdIndex(List<OpcRelationship> list, string id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static string[] BuildCachedRelIds()
    {
        var ids = new string[65];
        ids[0] = "rId0";
        for (int i = 1; i < ids.Length; i++)
        {
            ids[i] = string.Create(CultureInfo.InvariantCulture, $"rId{i}");
        }

        return ids;
    }

    private static string NormalizePartPath(string path) => OoxmlXmlSecurity.NormalizeAndValidatePartPath(path);

    private static string BuildRelsPath(string sourcePartPath)
    {
        string normalized = NormalizePartPath(sourcePartPath);
        int lastSlash = normalized.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return string.Concat("_rels/", normalized, ".rels");
        }

        return string.Concat(
            normalized.AsSpan(0, lastSlash),
            "/_rels/",
            normalized.AsSpan(lastSlash + 1),
            ".rels");
    }

    private readonly record struct Utf8PartEntry(
        string PartPath,
        ReadOnlyMemory<byte> Bytes,
        string? SlashUri,
        string? ContentType);

    private readonly record struct RelationshipGroup(string RelsPath, List<OpcRelationship> Items);

    private readonly record struct OpcRelationship(string Id, string Type, string Target, bool IsExternal);
}
