using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Templates;

/// <summary>
/// Shared XML and OPC package helpers for non-destructive OOXML template editing.
/// </summary>
public static class TemplateXmlHelpers
{
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// Replaces all occurrences of <paramref name="placeholder"/> inside <paramref name="container"/>,
    /// safely handling placeholders split across multiple runs while preserving formatting on the starting run.
    /// </summary>
    public static int ReplaceTextAcrossRuns(
        XElement container,
        XName runName,
        XName textName,
        string placeholder,
        string replacement)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(runName);
        ArgumentNullException.ThrowIfNull(textName);
        ArgumentException.ThrowIfNullOrEmpty(placeholder);

        string safeReplacement = replacement ?? string.Empty;
        List<XElement> textElements = CollectTextElements(container, runName, textName);
        if (textElements.Count == 0)
        {
            return 0;
        }

        (string fullText, int[] starts, string[] values) = BuildTextMap(textElements);
        var matches = new List<(int Start, int Length, string Replacement)>();
        int searchFrom = 0;
        while (searchFrom <= fullText.Length - placeholder.Length)
        {
            int idx = fullText.IndexOf(placeholder, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                break;
            }

            matches.Add((idx, placeholder.Length, safeReplacement));
            searchFrom = idx + placeholder.Length;
        }

        return ApplyMatchesAndWriteBack(textElements, starts, values, matches);
    }

    /// <summary>
    /// Replaces all placeholders from <paramref name="replacements"/> inside <paramref name="container"/>
    /// in a single non-recursive pass across split runs.
    /// </summary>
    public static int ReplaceAllAcrossRuns(
        XElement container,
        XName runName,
        XName textName,
        IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(runName);
        ArgumentNullException.ThrowIfNull(textName);
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
        {
            return 0;
        }

        List<XElement> textElements = CollectTextElements(container, runName, textName);
        if (textElements.Count == 0)
        {
            return 0;
        }

        var orderedKeys = new List<KeyValuePair<string, string>>(replacements.Count);
        foreach (KeyValuePair<string, string> kvp in replacements)
        {
            if (!string.IsNullOrEmpty(kvp.Key))
            {
                orderedKeys.Add(kvp);
            }
        }

        if (orderedKeys.Count == 0)
        {
            return 0;
        }

        orderedKeys.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
        (string fullText, int[] starts, string[] values) = BuildTextMap(textElements);

        var matches = new List<(int Start, int Length, string Replacement)>();
        int pos = 0;
        while (pos < fullText.Length)
        {
            int bestIdx = -1;
            int bestLen = 0;
            string bestRep = string.Empty;

            foreach (KeyValuePair<string, string> kvp in orderedKeys)
            {
                int idx = fullText.IndexOf(kvp.Key, pos, StringComparison.Ordinal);
                if (idx >= 0 && (bestIdx < 0 || idx < bestIdx || (idx == bestIdx && kvp.Key.Length > bestLen)))
                {
                    bestIdx = idx;
                    bestLen = kvp.Key.Length;
                    bestRep = kvp.Value ?? string.Empty;
                }
            }

            if (bestIdx < 0)
            {
                break;
            }

            matches.Add((bestIdx, bestLen, bestRep));
            pos = bestIdx + bestLen;
        }

        return ApplyMatchesAndWriteBack(textElements, starts, values, matches);
    }

    internal static void SetTextPreservingWhitespace(XElement textElement, string value)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(value);
        textElement.Value = clean;
        XAttribute? spaceAttr = textElement.Attribute(XNamespace.Xml + "space");
        if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
        {
            if (spaceAttr is null)
            {
                textElement.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
            }
            else
            {
                spaceAttr.Value = "preserve";
            }
        }
        else
        {
            spaceAttr?.Remove();
        }
    }

    internal static void InsertElementInSchemaOrder(XElement parent, XElement child, string[] orderedLocalNames)
    {
        int targetOrder = Array.IndexOf(orderedLocalNames, child.Name.LocalName);
        if (targetOrder < 0)
        {
            parent.Add(child);
            return;
        }

        foreach (XElement existing in parent.Elements())
        {
            if (Array.IndexOf(orderedLocalNames, existing.Name.LocalName) > targetOrder)
            {
                existing.AddBeforeSelf(child);
                return;
            }
        }

        parent.Add(child);
    }

    private static int ApplyMatchesAndWriteBack(
        List<XElement> textElements,
        int[] starts,
        string[] values,
        List<(int Start, int Length, string Replacement)> matches)
    {
        if (matches.Count == 0)
        {
            return 0;
        }

        for (int m = matches.Count - 1; m >= 0; m--)
        {
            ApplyReplacementAt(starts, values, matches[m].Start, matches[m].Length, matches[m].Replacement);
        }

        for (int i = 0; i < textElements.Count; i++)
        {
            SetTextPreservingWhitespace(textElements[i], values[i]);
        }

        return matches.Count;
    }

    private static List<XElement> CollectTextElements(XElement container, XName runName, XName textName)
    {
        var result = new List<XElement>();
        CollectRecursive(container, container.Name, runName, textName, isRoot: true, result);
        return result;
    }

    private static void CollectRecursive(
        XElement current,
        XName containerName,
        XName runName,
        XName textName,
        bool isRoot,
        List<XElement> result)
    {
        foreach (XElement child in current.Elements())
        {
            if (!isRoot && child.Name == containerName)
            {
                continue;
            }

            if (child.Name == textName)
            {
                XName? parentName = child.Parent?.Name;
                bool validParent = parentName == runName
                    || (containerName == SpreadsheetNs + "si" && parentName == containerName)
                    || (containerName == SpreadsheetNs + "is" && parentName == containerName)
                    || (runName == DrawingNs + "r" && parentName == DrawingNs + "fld");
                if (validParent)
                {
                    result.Add(child);
                }
            }
            else
            {
                CollectRecursive(child, containerName, runName, textName, isRoot: false, result);
            }
        }
    }

    private static (string FullText, int[] Starts, string[] Values) BuildTextMap(List<XElement> textElements)
    {
        int count = textElements.Count;
        var starts = new int[count];
        var values = new string[count];
        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            starts[i] = sb.Length;
            string val = textElements[i].Value;
            values[i] = val;
            sb.Append(val);
        }

        return (sb.ToString(), starts, values);
    }

    private static void ApplyReplacementAt(int[] starts, string[] values, int matchStart, int matchLength, string replacement)
    {
        int matchEnd = matchStart + matchLength;
        for (int i = 0; i < values.Length; i++)
        {
            int elemStart = starts[i];
            int elemLen = values[i].Length;
            int elemEnd = elemStart + elemLen;
            if (elemEnd <= matchStart || elemStart >= matchEnd)
            {
                continue;
            }

            int localStart = Math.Max(0, matchStart - elemStart);
            int localEnd = Math.Min(elemLen, matchEnd - elemStart);
            values[i] = elemStart <= matchStart
                ? values[i][..localStart] + replacement + values[i][localEnd..]
                : values[i][localEnd..];
        }
    }
}

internal sealed class TemplatePackage
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly XmlWriterSettings SharedXmlSettings = new()
    {
        Encoding = Utf8NoBom,
        Indent = false,
        OmitXmlDeclaration = false,
        CloseOutput = false
    };
    private static readonly DateTimeOffset DeterministicTimestamp =
        new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    internal static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    internal static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const int MaxThreadLocalSaveBufferCapacity = 512 * 1024;

    [ThreadStatic]
    private static MemoryStream? t_reusableSaveStream;

    public Dictionary<string, XDocument> XmlParts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, byte[]> BinaryParts { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, OriginalXmlPart> _originalXmlParts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OriginalBinaryPart> _originalBinaryParts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dirtyXmlParts = new(StringComparer.OrdinalIgnoreCase);

    public static TemplatePackage Open(string path, string requiredMainPart) =>
        Open(path, requiredMainPart, trackOriginalBytes: true);

    public static TemplatePackage Open(string path, string requiredMainPart, bool trackOriginalBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        return Open(File.ReadAllBytes(path), requiredMainPart, trackOriginalBytes);
    }

    public static TemplatePackage Open(byte[] bytes, string requiredMainPart) =>
        Open(bytes, requiredMainPart, trackOriginalBytes: true);

    public static TemplatePackage Open(byte[] bytes, string requiredMainPart, bool trackOriginalBytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] packageBytes = FlatOpcXmlConverter.IsFlatOpcXml(bytes)
            ? FlatOpcXmlConverter.FromFlatOpcXml(bytes)
            : bytes;
        using var ms = new MemoryStream(packageBytes, writable: false);
        return OpenArchive(ms, requiredMainPart, trackOriginalBytes);
    }

    public static TemplatePackage Open(Stream stream, string requiredMainPart) =>
        Open(stream, requiredMainPart, trackOriginalBytes: true);

    public static TemplatePackage Open(Stream stream, string requiredMainPart, bool trackOriginalBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Open(FlatOpcXmlConverter.ReadStreamBytes(stream), requiredMainPart, trackOriginalBytes);
    }

    private static TemplatePackage OpenArchive(Stream stream, string requiredMainPart, bool trackOriginalBytes)
    {
        var pkg = new TemplatePackage();

        long totalUncompressed = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/'))
                {
                    continue;
                }

                using Stream entryStream = entry.Open();
                if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                    norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                {
                    if (trackOriginalBytes)
                    {
                        byte[] rawBytes = OoxmlXmlSecurity.ReadBoundedBytes(entryStream, ref totalUncompressed, norm);
                        using var xmlMs = new MemoryStream(rawBytes, writable: false);
                        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(xmlMs);
                        pkg.XmlParts[norm] = doc;
                        pkg.TrackOriginalXmlPart(norm, doc, rawBytes, entry.LastWriteTime);
                    }
                    else
                    {
                        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(entryStream, ref totalUncompressed, norm);
                        pkg.XmlParts[norm] = doc;
                    }
                }
                else
                {
                    byte[] rawBytes = OoxmlXmlSecurity.ReadBoundedBytes(entryStream, ref totalUncompressed, norm);
                    pkg.BinaryParts[norm] = rawBytes;
                    if (trackOriginalBytes)
                    {
                        pkg._originalBinaryParts[norm] = new OriginalBinaryPart(rawBytes, entry.LastWriteTime);
                    }
                }
            }
        }

        pkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc);
        if (OoxmlFormatCatalog.HasMacroParts(pkg.BinaryParts.Keys, ctDoc) ||
            OoxmlFormatCatalog.HasMacroParts(pkg.XmlParts.Keys, null))
        {
            throw new NotSupportedException("Macro-enabled Open XML packages are not supported.");
        }

        if (!string.IsNullOrEmpty(requiredMainPart) && !pkg.XmlParts.ContainsKey(requiredMainPart))
        {
            throw new InvalidDataException($"Package is missing required main part '{requiredMainPart}'.");
        }

        return pkg;
    }

    /// <summary>
    /// Explicitly marks an XML part as dirty so it is deterministically re-serialized on save instead of emitting original bytes.
    /// </summary>
    public void MarkDirty(string partPath)
    {
        string norm = NormalizePartPath(partPath);
        _dirtyXmlParts.Add(norm);
    }

    /// <summary>
    /// Returns <see langword="true"/> when the specified XML part has been created, removed, replaced, mutated, or explicitly marked dirty.
    /// </summary>
    public bool IsDirty(string partPath)
    {
        string norm = NormalizePartPath(partPath);
        if (!XmlParts.TryGetValue(norm, out XDocument? currentDoc))
        {
            return _originalXmlParts.ContainsKey(norm);
        }

        return !IsXmlPartClean(norm, currentDoc, out _);
    }

    /// <summary>
    /// Attempts to retrieve the exact original raw bytes retained for an XML part loaded from an archive.
    /// </summary>
    public bool TryGetOriginalXmlBytes(string partPath, out byte[] originalBytes)
    {
        string norm = NormalizePartPath(partPath);
        if (_originalXmlParts.TryGetValue(norm, out OriginalXmlPart original))
        {
            originalBytes = original.RawBytes;
            return true;
        }

        originalBytes = Array.Empty<byte>();
        return false;
    }

    public XDocument GetRequiredXml(string partPath)
    {
        string norm = NormalizePartPath(partPath);
        return XmlParts.TryGetValue(norm, out XDocument? doc)
            ? doc
            : throw new InvalidDataException($"Required XML part '{norm}' was not found in package.");
    }

    public XDocument GetOrCreateRels(string partPath)
    {
        string relsPath = string.IsNullOrEmpty(partPath) ? "_rels/.rels" : BuildRelsPath(partPath);
        if (!XmlParts.TryGetValue(relsPath, out XDocument? doc))
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), new XElement(RelNs + "Relationships"));
            XmlParts[relsPath] = doc;
        }

        return doc;
    }

    public string AddRelationship(string sourcePartPath, string relType, string target, bool isExternal = false)
    {
        XDocument relsDoc = GetOrCreateRels(sourcePartPath);
        string id = GetNextRelId(relsDoc);
        var elem = new XElement(RelNs + "Relationship",
            new XAttribute("Id", id),
            new XAttribute("Type", relType),
            new XAttribute("Target", target));
        if (isExternal)
        {
            elem.Add(new XAttribute("TargetMode", "External"));
        }

        relsDoc.Root!.Add(elem);
        return id;
    }

    public static string GetNextRelId(XDocument relsDoc)
    {
        int maxId = 0;
        foreach (XElement rel in relsDoc.Root?.Elements().Where(e => e.Name.LocalName == "Relationship") ?? Enumerable.Empty<XElement>())
        {
            string? id = (string?)rel.Attribute("Id");
            if (id is not null && id.StartsWith("rId", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num) &&
                num > maxId)
            {
                maxId = num;
            }
        }

        return $"rId{maxId + 1}";
    }

    public string ResolveMediaPart(string folderPrefix, string mediaTargetOrFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaTargetOrFileName);
        string query = NormalizePartPath(mediaTargetOrFileName);
        List<string> mediaParts = BinaryParts.Keys
            .Where(k => k.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (string part in mediaParts)
        {
            if (string.Equals(part, query, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(part), query, StringComparison.OrdinalIgnoreCase))
            {
                return part;
            }
        }

        if (int.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oneBased) && oneBased >= 1)
        {
            string preferredStem = $"image{oneBased}";
            string? byStem = mediaParts.FirstOrDefault(p =>
                string.Equals(Path.GetFileNameWithoutExtension(p), preferredStem, StringComparison.OrdinalIgnoreCase));
            if (byStem is not null)
            {
                return byStem;
            }

            mediaParts.Sort(CompareNaturalMediaNames);
            if (oneBased <= mediaParts.Count)
            {
                return mediaParts[oneBased - 1];
            }
        }

        throw new FileNotFoundException($"Media part '{mediaTargetOrFileName}' was not found under '{folderPrefix}'.");
    }

    public void ReplaceMedia(string folderPrefix, string mediaTargetOrFileName, byte[] newBytes)
    {
        ArgumentNullException.ThrowIfNull(newBytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(newBytes);
        string oldPartPath = ResolveMediaPart(folderPrefix, mediaTargetOrFileName);
        string oldExt = Path.GetExtension(oldPartPath).TrimStart('.');

        EnsureDefaultContentType(info.Extension, info.ContentType);

        if (string.Equals(oldExt, info.Extension, StringComparison.OrdinalIgnoreCase))
        {
            BinaryParts[oldPartPath] = newBytes;
            return;
        }

        string dir = Path.GetDirectoryName(oldPartPath)?.Replace('\\', '/') ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(oldPartPath);
        string newPartPath = string.IsNullOrEmpty(dir) ? $"{stem}.{info.Extension}" : $"{dir}/{stem}.{info.Extension}";
        int suffix = 1;
        while (BinaryParts.ContainsKey(newPartPath) && !string.Equals(newPartPath, oldPartPath, StringComparison.OrdinalIgnoreCase))
        {
            newPartPath = string.IsNullOrEmpty(dir)
                ? $"{stem}_r{suffix}.{info.Extension}"
                : $"{dir}/{stem}_r{suffix}.{info.Extension}";
            suffix++;
        }

        BinaryParts.Remove(oldPartPath);
        BinaryParts[newPartPath] = newBytes;
        RemoveOverrideContentType(oldPartPath);

        foreach (KeyValuePair<string, XDocument> kvp in XmlParts)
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
                        string updatedTarget = target.StartsWith('/') ? "/" + newPartPath : BuildRelativeTarget(sourceDir, newPartPath);
                        if (target.Contains('%', StringComparison.Ordinal))
                        {
                            string[] segments = updatedTarget.Split('/');
                            for (int i = 0; i < segments.Length; i++)
                            {
                                if (segments[i].Length > 0 && segments[i] != "." && segments[i] != "..")
                                {
                                    segments[i] = Uri.EscapeDataString(segments[i]);
                                }
                            }

                            updatedTarget = string.Join('/', segments);
                        }

                        rel.SetAttributeValue("Target", updatedTarget);
                    }
                }
            }
        }
    }

    public void EnsureDefaultContentType(string extension, string contentType)
    {
        if (!XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null)
        {
            return;
        }

        string ext = extension.TrimStart('.').ToLowerInvariant();
        XElement? existing = ctDoc.Root.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "Default" &&
            string.Equals((string?)e.Attribute("Extension"), ext, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!string.Equals((string?)existing.Attribute("ContentType"), contentType, StringComparison.Ordinal))
            {
                existing.SetAttributeValue("ContentType", contentType);
            }

            return;
        }

        var newDef = new XElement(CtNs + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", contentType));
        XElement? firstOverride = ctDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Override");
        if (firstOverride is not null)
        {
            firstOverride.AddBeforeSelf(newDef);
        }
        else
        {
            ctDoc.Root.Add(newDef);
        }
    }

    internal string? GetOverrideContentType(string partPath)
    {
        if (!XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null)
        {
            return null;
        }

        string partName = "/" + NormalizePartPath(partPath);
        return (string?)ctDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Override" &&
                                 string.Equals((string?)e.Attribute("PartName"), partName, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType");
    }

    internal void SetMainPartContentType(string mainPartPath, string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainPartPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        SetOverrideContentType(mainPartPath, contentType);
    }

    public void SetOverrideContentType(string partPath, string contentType)
    {
        if (!XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null)
        {
            return;
        }

        string partName = "/" + NormalizePartPath(partPath);
        XElement? existing = ctDoc.Root.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "Override" &&
            string.Equals((string?)e.Attribute("PartName"), partName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!string.Equals((string?)existing.Attribute("ContentType"), contentType, StringComparison.Ordinal))
            {
                existing.SetAttributeValue("ContentType", contentType);
            }

            return;
        }

        ctDoc.Root.Add(new XElement(CtNs + "Override", new XAttribute("PartName", partName), new XAttribute("ContentType", contentType)));
    }

    public void RemoveOverrideContentType(string partPath)
    {
        if (!XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null)
        {
            return;
        }

        string partName = "/" + NormalizePartPath(partPath);
        foreach (XElement ov in ctDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Override" &&
                        string.Equals((string?)e.Attribute("PartName"), partName, StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            ov.Remove();
        }
    }

    public byte[] ToBytes()
    {
        MemoryStream? ms = t_reusableSaveStream;
        if (ms is not null)
        {
            t_reusableSaveStream = null;
            ms.SetLength(0);
        }
        else
        {
            int estimated = 4096;
            foreach (OriginalXmlPart orig in _originalXmlParts.Values)
            {
                estimated += orig.RawBytes.Length / 2 + 128;
            }

            foreach (byte[] bin in BinaryParts.Values)
            {
                estimated += bin.Length + 128;
            }

            ms = new MemoryStream(Math.Clamp(estimated, 16384, MaxThreadLocalSaveBufferCapacity));
        }

        try
        {
            Save(ms);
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
            if (ms.Capacity <= MaxThreadLocalSaveBufferCapacity)
            {
                ms.SetLength(0);
                t_reusableSaveStream = ms;
            }
        }
    }

    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream fs = File.Create(path);
        Save(fs);
    }

    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

        string[] xmlKeys = new string[XmlParts.Count];
        XmlParts.Keys.CopyTo(xmlKeys, 0);
        Array.Sort(xmlKeys, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < xmlKeys.Length; i++)
        {
            string key = xmlKeys[i];
            XDocument doc = XmlParts[key];
            ZipArchiveEntry entry = archive.CreateEntry(key, CompressionLevel.Fastest);
            if (IsXmlPartClean(key, doc, out OriginalXmlPart original))
            {
                entry.LastWriteTime = NormalizeZipTimestamp(original.LastWriteTime);
                using Stream entryStream = entry.Open();
                entryStream.Write(original.RawBytes, 0, original.RawBytes.Length);
            }
            else
            {
                entry.LastWriteTime = DeterministicTimestamp;
                using Stream entryStream = entry.Open();
                using var writer = XmlWriter.Create(entryStream, SharedXmlSettings);
                doc.Save(writer);
            }
        }

        if (BinaryParts.Count == 0)
        {
            return;
        }

        string[] binKeys = new string[BinaryParts.Count];
        BinaryParts.Keys.CopyTo(binKeys, 0);
        Array.Sort(binKeys, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < binKeys.Length; i++)
        {
            string key = binKeys[i];
            byte[] bytes = BinaryParts[key];
            ZipArchiveEntry entry = archive.CreateEntry(key, CompressionLevel.Fastest);
            entry.LastWriteTime = _originalBinaryParts.TryGetValue(key, out OriginalBinaryPart origBin) &&
                                  ReferenceEquals(bytes, origBin.RawBytes)
                ? NormalizeZipTimestamp(origBin.LastWriteTime)
                : DeterministicTimestamp;
            using Stream entryStream = entry.Open();
            entryStream.Write(bytes, 0, bytes.Length);
        }
    }

    public static string NormalizePartPath(string path) => OoxmlXmlSecurity.NormalizeAndValidatePartPath(path);

    public static string BuildRelsPath(string sourcePartPath)
    {
        string normalized = NormalizePartPath(sourcePartPath);
        int lastSlash = normalized.LastIndexOf('/');
        return lastSlash < 0
            ? $"_rels/{normalized}.rels"
            : $"{normalized[..lastSlash]}/_rels/{normalized[(lastSlash + 1)..]}.rels";
    }

    public static string BuildRelativeTarget(string sourceDir, string targetPartPath)
    {
        string normSource = sourceDir.Replace('\\', '/').Trim('/');
        string normTarget = targetPartPath.Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(normSource))
        {
            return normTarget;
        }

        string[] srcSegs = normSource.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string[] dstSegs = normTarget.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int common = 0;
        while (common < srcSegs.Length && common < dstSegs.Length &&
               string.Equals(srcSegs[common], dstSegs[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        var parts = new List<string>();
        for (int i = common; i < srcSegs.Length; i++) parts.Add("..");
        for (int i = common; i < dstSegs.Length; i++) parts.Add(dstSegs[i]);
        return string.Join('/', parts);
    }

    private void TrackOriginalXmlPart(string partPath, XDocument doc, byte[] rawBytes, DateTimeOffset lastWriteTime)
    {
        XDeclaration? decl = doc.Declaration;
        _originalXmlParts[partPath] = new OriginalXmlPart(
            doc,
            rawBytes,
            lastWriteTime,
            decl?.Version,
            decl?.Encoding,
            decl?.Standalone);

        bool marked = false;
        doc.Changed += (_, _) =>
        {
            if (!marked)
            {
                marked = true;
                _dirtyXmlParts.Add(partPath);
            }
        };
    }

    private bool IsXmlPartClean(string partPath, XDocument currentDoc, out OriginalXmlPart original)
    {
        if (_dirtyXmlParts.Contains(partPath) ||
            !_originalXmlParts.TryGetValue(partPath, out original) ||
            !ReferenceEquals(currentDoc, original.Document))
        {
            original = default;
            return false;
        }

        XDeclaration? decl = currentDoc.Declaration;
        return string.Equals(decl?.Version, original.DeclVersion, StringComparison.Ordinal) &&
               string.Equals(decl?.Encoding, original.DeclEncoding, StringComparison.Ordinal) &&
               string.Equals(decl?.Standalone, original.DeclStandalone, StringComparison.Ordinal);
    }

    private static DateTimeOffset NormalizeZipTimestamp(DateTimeOffset timestamp) =>
        timestamp.Year is < 1980 or > 2107 ? DeterministicTimestamp : timestamp;

    private readonly record struct OriginalXmlPart(
        XDocument Document,
        byte[] RawBytes,
        DateTimeOffset LastWriteTime,
        string? DeclVersion,
        string? DeclEncoding,
        string? DeclStandalone);

    private readonly record struct OriginalBinaryPart(
        byte[] RawBytes,
        DateTimeOffset LastWriteTime);

    private static int CompareNaturalMediaNames(string a, string b)
    {
        if (TryExtractTrailingInt(Path.GetFileNameWithoutExtension(a), out int numA) &&
            TryExtractTrailingInt(Path.GetFileNameWithoutExtension(b), out int numB) &&
            numA != numB)
        {
            return numA.CompareTo(numB);
        }

        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryExtractTrailingInt(string name, out int number)
    {
        int i = name.Length;
        while (i > 0 && char.IsDigit(name[i - 1])) i--;
        if (i < name.Length)
        {
            return int.TryParse(name.AsSpan(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        number = 0;
        return false;
    }
}
