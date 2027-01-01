using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

internal static class MergePackageHelpers
{
    internal const string RelHyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    internal const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    internal const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    internal const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    public static List<TemplatePackage> OpenPackages(IEnumerable<string> paths, string requiredMainPart, string paramName)
    {
        ArgumentNullException.ThrowIfNull(paths, paramName);
        var list = new List<TemplatePackage>();
        foreach (string path in paths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path, paramName);
            list.Add(TemplatePackage.Open(path, requiredMainPart, trackOriginalBytes: list.Count == 0));
        }

        return list.Count > 0
            ? list
            : throw new ArgumentException("At least one input document is required for merging.", paramName);
    }

    public static List<TemplatePackage> OpenPackages(IEnumerable<byte[]> documents, string requiredMainPart, string paramName)
    {
        ArgumentNullException.ThrowIfNull(documents, paramName);
        var list = new List<TemplatePackage>();
        foreach (byte[] docBytes in documents)
        {
            ArgumentNullException.ThrowIfNull(docBytes, paramName);
            list.Add(TemplatePackage.Open(docBytes, requiredMainPart, trackOriginalBytes: list.Count == 0));
        }

        return list.Count > 0
            ? list
            : throw new ArgumentException("At least one input document is required for merging.", paramName);
    }

    public static List<TemplatePackage> OpenPackages(IEnumerable<Stream> streams, string requiredMainPart, string paramName)
    {
        ArgumentNullException.ThrowIfNull(streams, paramName);
        var list = new List<TemplatePackage>();
        foreach (Stream stream in streams)
        {
            ArgumentNullException.ThrowIfNull(stream, paramName);
            list.Add(TemplatePackage.Open(stream, requiredMainPart, trackOriginalBytes: list.Count == 0));
        }

        return list.Count > 0
            ? list
            : throw new ArgumentException("At least one input document is required for merging.", paramName);
    }

    public static string CopyMediaPart(
        TemplatePackage srcPkg, TemplatePackage destPkg, string srcPartPath,
        string destFolder, string prefix, ref int counter)
    {
        string normSrc = TryResolveSourcePartKey(srcPkg, srcPartPath, out string matchedKey)
            ? matchedKey
            : TemplatePackage.NormalizePartPath(srcPartPath);
        string fileName = Path.GetFileName(normSrc);
        if (string.IsNullOrEmpty(fileName)) fileName = "media.bin";

        string destPath = AllocateUniquePartPath(destPkg, destFolder, $"{prefix}_{++counter}_{fileName}");
        if (srcPkg.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            destPkg.BinaryParts[destPath] = (byte[])binBytes.Clone();
            RegisterContentTypeForCopiedPart(srcPkg, destPkg, normSrc, destPath, binBytes);
            return destPath;
        }

        if (srcPkg.XmlParts.TryGetValue(normSrc, out XDocument? xmlDoc))
        {
            destPkg.XmlParts[destPath] = new XDocument(xmlDoc);
            RegisterContentTypeForCopiedPart(srcPkg, destPkg, normSrc, destPath, null);
            return destPath;
        }

        throw new InvalidDataException($"Referenced media part '{normSrc}' was not found in source package.");
    }

    public static string CopyChartPart(
        TemplatePackage srcPkg, TemplatePackage destPkg, string srcChartPath,
        string destChartFolder, string prefix, ref int chartCounter, ref int extraCounter)
    {
        string normSrc = TryResolveSourcePartKey(srcPkg, srcChartPath, out string matchedChart)
            ? matchedChart
            : TemplatePackage.NormalizePartPath(srcChartPath);
        XDocument srcChartDoc = srcPkg.GetRequiredXml(normSrc);
        string fileName = Path.GetFileName(normSrc);
        if (string.IsNullOrEmpty(fileName)) fileName = "chart.xml";

        string destChartPath = AllocateUniquePartPath(destPkg, destChartFolder, $"{prefix}_{++chartCounter}_{fileName}");
        destPkg.XmlParts[destChartPath] = new XDocument(srcChartDoc);
        destPkg.SetOverrideContentType(destChartPath, TryGetCtElement(srcPkg, "Override", "PartName", "/" + normSrc) ?? ChartContentType);

        string srcChartRelsPath = TemplatePackage.BuildRelsPath(normSrc);
        if (srcPkg.XmlParts.TryGetValue(srcChartRelsPath, out XDocument? srcChartRels))
        {
            string srcChartDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcChartRelsPath);
            string destChartDir = destChartFolder.Trim('/');
            foreach (XElement rel in srcChartRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? relId = (string?)rel.Attribute("Id");
                string? relType = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(relId) || string.IsNullOrEmpty(relType) || string.IsNullOrEmpty(target)) continue;

                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    AddRelationshipWithExactId(destPkg, destChartPath, relId, relType, target, isExternal: true);
                    continue;
                }

                string rawSub = OoxmlPackageValidator.ResolveTargetPath(srcChartDir, target);
                if (!TryResolveSourcePartKey(srcPkg, rawSub, out string resolvedSub)) continue;

                string destSubFolder = destChartFolder;
                if (srcPkg.XmlParts.TryGetValue(resolvedSub, out XDocument? subXml))
                {
                    if (subXml.Root is { Name.LocalName: "userShapes" } &&
                        destChartDir.EndsWith("/charts", StringComparison.OrdinalIgnoreCase))
                    {
                        destSubFolder = destChartDir[..^"/charts".Length] + "/drawings";
                    }

                    string destSubPath = AllocateUniquePartPath(destPkg, destSubFolder, $"{prefix}_sub_{++extraCounter}_{Path.GetFileName(resolvedSub)}");
                    destPkg.XmlParts[destSubPath] = new XDocument(subXml);
                    RegisterContentTypeForCopiedPart(srcPkg, destPkg, resolvedSub, destSubPath, null);
                    AddRelationshipWithExactId(destPkg, destChartPath, relId, relType,
                        TemplatePackage.BuildRelativeTarget(destChartDir, destSubPath), isExternal: false);
                }
                else if (srcPkg.BinaryParts.TryGetValue(resolvedSub, out byte[]? subBin))
                {
                    string destSubPath = AllocateUniquePartPath(destPkg, destSubFolder, $"{prefix}_sub_{++extraCounter}_{Path.GetFileName(resolvedSub)}");
                    destPkg.BinaryParts[destSubPath] = (byte[])subBin.Clone();
                    RegisterContentTypeForCopiedPart(srcPkg, destPkg, resolvedSub, destSubPath, subBin);
                    AddRelationshipWithExactId(destPkg, destChartPath, relId, relType,
                        TemplatePackage.BuildRelativeTarget(destChartDir, destSubPath), isExternal: false);
                }
            }
        }

        return destChartPath;
    }

    public static string CopyGenericPart(
        TemplatePackage srcPkg,
        TemplatePackage destPkg,
        string srcPartPath,
        string prefix,
        ref int counter,
        Dictionary<string, string>? copiedParts = null)
    {
        string normSrc = TryResolveSourcePartKey(srcPkg, srcPartPath, out string matchedPart)
            ? matchedPart
            : TemplatePackage.NormalizePartPath(srcPartPath);
        copiedParts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (copiedParts.TryGetValue(normSrc, out string? existingDestPath))
        {
            return existingDestPath;
        }

        string srcDir = Path.GetDirectoryName(normSrc)?.Replace('\\', '/') ?? string.Empty;
        string fileName = Path.GetFileName(normSrc);
        if (string.IsNullOrEmpty(fileName)) fileName = "part.bin";

        string destPath = AllocateUniquePartPath(destPkg, srcDir, $"{prefix}_{++counter}_{fileName}");
        if (srcPkg.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            destPkg.BinaryParts[destPath] = (byte[])binBytes.Clone();
            RegisterContentTypeForCopiedPart(srcPkg, destPkg, normSrc, destPath, binBytes);
        }
        else if (srcPkg.XmlParts.TryGetValue(normSrc, out XDocument? xmlDoc))
        {
            destPkg.XmlParts[destPath] = new XDocument(xmlDoc);
            RegisterContentTypeForCopiedPart(srcPkg, destPkg, normSrc, destPath, null);
        }
        else
        {
            throw new InvalidDataException($"Referenced part '{normSrc}' was not found in source package.");
        }

        copiedParts[normSrc] = destPath;

        string srcRelsPath = TemplatePackage.BuildRelsPath(normSrc);
        if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels))
        {
            string relSourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
            string destPartDir = Path.GetDirectoryName(destPath)?.Replace('\\', '/') ?? string.Empty;
            foreach (XElement rel in srcRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? relId = (string?)rel.Attribute("Id");
                string? relType = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(relId) || string.IsNullOrEmpty(relType) || string.IsNullOrEmpty(target)) continue;

                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    AddRelationshipWithExactId(destPkg, destPath, relId, relType, target, isExternal: true);
                    continue;
                }

                string rawSub = OoxmlPackageValidator.ResolveTargetPath(relSourceDir, target);
                if (!TryResolveSourcePartKey(srcPkg, rawSub, out string resolvedSub))
                {
                    continue;
                }

                string copiedSub = CopyGenericPart(srcPkg, destPkg, resolvedSub, prefix, ref counter, copiedParts);
                AddRelationshipWithExactId(
                    destPkg,
                    destPath,
                    relId,
                    relType,
                    TemplatePackage.BuildRelativeTarget(destPartDir, copiedSub),
                    isExternal: false);
            }
        }

        return destPath;
    }

    private static bool TryResolveSourcePartKey(TemplatePackage srcPkg, string rawPath, out string resolvedKey)
    {
        try
        {
            string norm = TemplatePackage.NormalizePartPath(rawPath);
            if (srcPkg.BinaryParts.ContainsKey(norm) || srcPkg.XmlParts.ContainsKey(norm))
            {
                resolvedKey = norm;
                return true;
            }
        }
        catch (InvalidDataException)
        {
        }

        if (rawPath.Contains('%', StringComparison.Ordinal))
        {
            try
            {
                string unescaped = TemplatePackage.NormalizePartPath(Uri.UnescapeDataString(rawPath));
                if (srcPkg.BinaryParts.ContainsKey(unescaped) || srcPkg.XmlParts.ContainsKey(unescaped))
                {
                    resolvedKey = unescaped;
                    return true;
                }
            }
            catch (InvalidDataException)
            {
            }
        }

        resolvedKey = string.Empty;
        return false;
    }

    public static void RemapRelAttributes(XElement root, Dictionary<string, string> ridMap, XNamespace rNs)
    {
        if (ridMap.Count == 0) return;
        foreach (XElement el in root.DescendantsAndSelf())
        {
            foreach (XAttribute attr in el.Attributes())
            {
                if (attr.Name.Namespace == rNs && ridMap.TryGetValue(attr.Value, out string? newRid))
                {
                    attr.Value = newRid;
                }
            }
        }
    }

    public static void RemapIntAttribute(XElement el, XName attrName, Dictionary<int, int> map)
    {
        if (map.Count == 0) return;
        XAttribute? attr = el.Attribute(attrName);
        if (attr is not null &&
            int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldVal) &&
            map.TryGetValue(oldVal, out int newVal))
        {
            attr.Value = newVal.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static void EnsureRelationship(TemplatePackage pkg, string sourcePartPath, string relType, string target)
    {
        XDocument rels = pkg.GetOrCreateRels(sourcePartPath);
        if (!rels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal)))
        {
            pkg.AddRelationship(sourcePartPath, relType, target);
        }
    }

    public static int FindMaxNumericPartSuffix(TemplatePackage pkg, string prefix, string suffix)
    {
        int max = 0;
        foreach (string key in pkg.XmlParts.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> mid = key.AsSpan(prefix.Length, key.Length - prefix.Length - suffix.Length);
                if (int.TryParse(mid, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) && val > max) max = val;
            }
        }

        return max;
    }

    public static string CanonicalXmlKey(XElement el)
    {
        var sb = new StringBuilder();
        AppendCanonicalKey(el, sb);
        return sb.ToString();
    }

    private static void AppendCanonicalKey(XElement el, StringBuilder sb)
    {
        sb.Append('<').Append(el.Name.LocalName);
        foreach (XAttribute attr in el.Attributes()
            .Where(a => !a.IsNamespaceDeclaration)
            .OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))
        {
            sb.Append(' ').Append(attr.Name.LocalName).Append("=\"").Append(attr.Value).Append('"');
        }

        sb.Append('>');
        if (!el.HasElements) sb.Append(el.Value);
        else foreach (XElement child in el.Elements()) AppendCanonicalKey(child, sb);
        sb.Append("</").Append(el.Name.LocalName).Append('>');
    }

    private static string AllocateUniquePartPath(TemplatePackage pkg, string folder, string fileName)
    {
        string normFolder = folder.Replace('\\', '/').Trim('/');
        string candidate = string.IsNullOrEmpty(normFolder) ? fileName : $"{normFolder}/{fileName}";
        if (!pkg.XmlParts.ContainsKey(candidate) && !pkg.BinaryParts.ContainsKey(candidate)) return candidate;

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 1; ; i++)
        {
            string alt = string.IsNullOrEmpty(normFolder) ? $"{stem}_{i}{ext}" : $"{normFolder}/{stem}_{i}{ext}";
            if (!pkg.XmlParts.ContainsKey(alt) && !pkg.BinaryParts.ContainsKey(alt)) return alt;
        }
    }

    private static void RegisterContentTypeForCopiedPart(
        TemplatePackage srcPkg, TemplatePackage destPkg, string srcPartPath, string destPartPath, byte[]? binaryBytes)
    {
        string? overrideCt = TryGetCtElement(srcPkg, "Override", "PartName", "/" + TemplatePackage.NormalizePartPath(srcPartPath));
        if (!string.IsNullOrEmpty(overrideCt))
        {
            destPkg.SetOverrideContentType(destPartPath, overrideCt);
            return;
        }

        string ext = Path.GetExtension(destPartPath).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) return;

        string? defaultCt = TryGetCtElement(srcPkg, "Default", "Extension", ext);
        if (string.IsNullOrEmpty(defaultCt) && binaryBytes is not null)
        {
            try { defaultCt = OoxmlImageHelper.Inspect(binaryBytes).ContentType; }
            catch (InvalidDataException) { defaultCt = GuessFallbackContentType(ext); }
        }

        defaultCt ??= GuessFallbackContentType(ext);
        if (!string.IsNullOrEmpty(defaultCt)) destPkg.EnsureDefaultContentType(ext, defaultCt);
    }

    private static void AddRelationshipWithExactId(
        TemplatePackage pkg, string sourcePartPath, string id, string relType, string target, bool isExternal)
    {
        XDocument relsDoc = pkg.GetOrCreateRels(sourcePartPath);
        XElement? existing = relsDoc.Root!.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), id, StringComparison.Ordinal));
        existing?.Remove();

        var elem = new XElement(TemplatePackage.RelNs + "Relationship",
            new XAttribute("Id", id), new XAttribute("Type", relType), new XAttribute("Target", target));
        if (isExternal) elem.Add(new XAttribute("TargetMode", "External"));
        relsDoc.Root!.Add(elem);
    }

    private static string? TryGetCtElement(TemplatePackage srcPkg, string elemName, string attrName, string attrVal)
    {
        if (!srcPkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null) return null;
        return (string?)ctDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == elemName &&
                                 string.Equals((string?)e.Attribute(attrName), attrVal, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType");
    }

    private static string? GuessFallbackContentType(string ext) => ext switch
    {
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        "webp" => "image/webp",
        "svg" => "image/svg+xml",
        "emf" => "image/x-emf",
        "wmf" => "image/x-wmf",
        "vml" => "application/vnd.openxmlformats-officedocument.vmlDrawing",
        "mp4" => "video/mp4",
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "xml" => "application/xml",
        "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => null
    };
}
