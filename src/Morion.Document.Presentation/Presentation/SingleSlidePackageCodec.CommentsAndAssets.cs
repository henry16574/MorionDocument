using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

public static partial class SingleSlidePackageCodec
{
    private static readonly XNamespace P188 = PresentationEnterpriseXmlWriter.P188;

    internal static Dictionary<int, int> MergeLegacyCommentAuthors(TemplatePackage srcPkg, TemplatePackage destPkg)
    {
        var idMap = new Dictionary<int, int>();
        string? srcAuthorsPart = FindRelTarget(srcPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelCommentAuthors, StringComparison.Ordinal)
            ?? (srcPkg.XmlParts.ContainsKey("ppt/commentAuthors.xml") ? "ppt/commentAuthors.xml" : null);
        if (string.IsNullOrEmpty(srcAuthorsPart) ||
            !srcPkg.XmlParts.TryGetValue(srcAuthorsPart, out XDocument? srcDoc) ||
            srcDoc.Root is null)
        {
            return idMap;
        }

        XDocument destDoc = GetOrCreateLegacyCommentAuthorsPart(destPkg);
        int maxId = -1;
        var existingByKey = new Dictionary<(string Name, string Initials), int>();
        foreach (XElement a in destDoc.Root!.Elements(P + "cmAuthor"))
        {
            int id = int.TryParse((string?)a.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
            if (id > maxId) maxId = id;
            string name = ((string?)a.Attribute("name") ?? string.Empty).Trim().ToUpperInvariant();
            string initials = ((string?)a.Attribute("initials") ?? string.Empty).Trim().ToUpperInvariant();
            existingByKey.TryAdd((name, initials), id);
        }

        foreach (XElement srcAuthor in srcDoc.Root.Elements(P + "cmAuthor"))
        {
            if (!int.TryParse((string?)srcAuthor.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int srcId))
                continue;

            string rawName = ((string?)srcAuthor.Attribute("name") ?? "Author").Trim();
            string rawInitials = ((string?)srcAuthor.Attribute("initials") ?? PresentationSlideBuilder.DeriveInitials(rawName)).Trim();
            var key = (rawName.ToUpperInvariant(), rawInitials.ToUpperInvariant());

            if (existingByKey.TryGetValue(key, out int existingId))
            {
                idMap[srcId] = existingId;
                continue;
            }

            int newId = ++maxId;
            existingByKey[key] = newId;
            idMap[srcId] = newId;
            destDoc.Root.Add(new XElement(P + "cmAuthor",
                new XAttribute("id", newId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("name", rawName),
                new XAttribute("initials", rawInitials),
                new XAttribute("lastIdx", "0"),
                new XAttribute("clrIdx", (newId % 8).ToString(CultureInfo.InvariantCulture))));
        }

        return idMap;
    }

    internal static void RemapLegacyCommentAuthorIds(XDocument commentDoc, Dictionary<int, int> authorIdMap, TemplatePackage destPkg)
    {
        if (commentDoc.Root is null) return;
        XDocument destAuthorsDoc = GetOrCreateLegacyCommentAuthorsPart(destPkg);
        var authorElemById = new Dictionary<int, XElement>();
        foreach (XElement a in destAuthorsDoc.Root!.Elements(P + "cmAuthor"))
        {
            if (int.TryParse((string?)a.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                authorElemById[id] = a;
        }

        foreach (XElement cm in commentDoc.Root.Elements(P + "cm"))
        {
            int oldId = int.TryParse((string?)cm.Attribute("authorId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
            int newId = authorIdMap.TryGetValue(oldId, out int mapped) ? mapped : oldId;

            if (!authorElemById.TryGetValue(newId, out XElement? authorElem))
            {
                int fallbackId = authorElemById.Count == 0 ? 0 : authorElemById.Keys.Max() + 1;
                authorElem = new XElement(P + "cmAuthor",
                    new XAttribute("id", fallbackId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", "Author"),
                    new XAttribute("initials", "A"),
                    new XAttribute("lastIdx", "0"),
                    new XAttribute("clrIdx", (fallbackId % 8).ToString(CultureInfo.InvariantCulture)));
                destAuthorsDoc.Root.Add(authorElem);
                authorElemById[fallbackId] = authorElem;
                newId = fallbackId;
            }

            int nextIdx = (int.TryParse((string?)authorElem.Attribute("lastIdx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int li) ? li : 0) + 1;
            authorElem.SetAttributeValue("lastIdx", nextIdx.ToString(CultureInfo.InvariantCulture));
            cm.SetAttributeValue("authorId", newId.ToString(CultureInfo.InvariantCulture));
            cm.SetAttributeValue("idx", nextIdx.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal static Dictionary<string, string> MergeModernCommentAuthors(TemplatePackage srcPkg, TemplatePackage destPkg)
    {
        var guidMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? srcAuthorsPart = FindRelTarget(srcPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelModernAuthors, StringComparison.Ordinal)
            ?? (srcPkg.XmlParts.ContainsKey("ppt/authors.xml") ? "ppt/authors.xml" : null);
        if (string.IsNullOrEmpty(srcAuthorsPart) ||
            !srcPkg.XmlParts.TryGetValue(srcAuthorsPart, out XDocument? srcDoc) ||
            srcDoc.Root is null)
        {
            return guidMap;
        }

        XDocument destDoc = GetOrCreateModernCommentAuthorsPart(destPkg);
        var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingByName = new Dictionary<(string Name, string Initials), string>();
        foreach (XElement a in destDoc.Root!.Elements(P188 + "author"))
        {
            string? id = (string?)a.Attribute("id");
            if (string.IsNullOrEmpty(id)) continue;
            existingIds.Add(id);
            string name = ((string?)a.Attribute("name") ?? string.Empty).Trim().ToUpperInvariant();
            string initials = ((string?)a.Attribute("initials") ?? string.Empty).Trim().ToUpperInvariant();
            existingByName.TryAdd((name, initials), id);
        }

        foreach (XElement srcAuthor in srcDoc.Root.Elements(P188 + "author"))
        {
            string? srcId = (string?)srcAuthor.Attribute("id");
            if (string.IsNullOrEmpty(srcId)) continue;

            string name = ((string?)srcAuthor.Attribute("name") ?? string.Empty).Trim().ToUpperInvariant();
            string initials = ((string?)srcAuthor.Attribute("initials") ?? string.Empty).Trim().ToUpperInvariant();

            if (existingIds.Contains(srcId))
            {
                guidMap[srcId] = srcId;
                continue;
            }

            if (existingByName.TryGetValue((name, initials), out string? matchedId))
            {
                guidMap[srcId] = matchedId;
                continue;
            }

            destDoc.Root.Add(new XElement(srcAuthor));
            existingIds.Add(srcId);
            existingByName[(name, initials)] = srcId;
            guidMap[srcId] = srcId;
        }

        return guidMap;
    }

    internal static void RemapModernCommentAuthorIds(XDocument modernCommentDoc, Dictionary<string, string> authorGuidMap)
    {
        if (modernCommentDoc.Root is null || authorGuidMap.Count == 0) return;
        foreach (XElement elem in modernCommentDoc.Root.Descendants())
        {
            if (elem.Name != P188 + "cm" && elem.Name != P188 + "reply") continue;
            string? oldId = (string?)elem.Attribute("authorId");
            if (!string.IsNullOrEmpty(oldId) && authorGuidMap.TryGetValue(oldId, out string? mapped))
            {
                elem.SetAttributeValue("authorId", mapped);
            }
        }
    }

    internal static HashSet<string> CollectExistingModernCommentIds(TemplatePackage pkg)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, XDocument> kvp in pkg.XmlParts)
        {
            if (kvp.Value.Root is null || kvp.Value.Root.Name != P188 + "cmLst") continue;
            foreach (XElement el in kvp.Value.Root.Descendants())
            {
                if (el.Name != P188 + "cm" && el.Name != P188 + "reply") continue;
                string? id = (string?)el.Attribute("id");
                if (!string.IsNullOrEmpty(id))
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }

    internal static void DeduplicateModernCommentIds(XDocument modernCommentDoc, HashSet<string> existingIds)
    {
        if (modernCommentDoc.Root is null) return;
        int seq = 0;
        foreach (XElement el in modernCommentDoc.Root.Descendants())
        {
            if (el.Name != P188 + "cm" && el.Name != P188 + "reply") continue;
            string? currentId = (string?)el.Attribute("id");
            if (!string.IsNullOrEmpty(currentId) && existingIds.Add(currentId))
            {
                continue;
            }

            string freshId;
            do
            {
                seq++;
                freshId = DrawingMlEnumMaps.CreateDeterministicGuid(
                    $"dedup-p188-{existingIds.Count}-{seq}-{currentId ?? string.Empty}");
            }
            while (!existingIds.Add(freshId));

            el.SetAttributeValue("id", freshId);
        }
    }

    private static XDocument GetOrCreateLegacyCommentAuthorsPart(TemplatePackage destPkg)
    {
        string? existingPart = FindRelTarget(destPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelCommentAuthors, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(existingPart) && destPkg.XmlParts.TryGetValue(existingPart, out XDocument? existingDoc) && existingDoc.Root is not null)
        {
            return existingDoc;
        }

        const string part = "ppt/commentAuthors.xml";
        if (!destPkg.XmlParts.TryGetValue(part, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(P + "cmAuthorLst", new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName)));
            destPkg.XmlParts[part] = doc;
            destPkg.SetOverrideContentType(part, PresentationEnterpriseXmlWriter.CtCommentAuthors);
        }

        EnsureMainRelationship(destPkg, PresentationEnterpriseXmlWriter.RelCommentAuthors, "commentAuthors.xml");
        return doc;
    }

    private static XDocument GetOrCreateModernCommentAuthorsPart(TemplatePackage destPkg)
    {
        string? existingPart = FindRelTarget(destPkg, MainPart, "Type", PresentationEnterpriseXmlWriter.RelModernAuthors, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(existingPart) && destPkg.XmlParts.TryGetValue(existingPart, out XDocument? existingDoc) && existingDoc.Root is not null)
        {
            return existingDoc;
        }

        const string part = "ppt/authors.xml";
        if (!destPkg.XmlParts.TryGetValue(part, out XDocument? doc) || doc.Root is null)
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(P188 + "authorLst", new XAttribute(XNamespace.Xmlns + "p188", P188.NamespaceName)));
            destPkg.XmlParts[part] = doc;
            destPkg.SetOverrideContentType(part, PresentationEnterpriseXmlWriter.CtModernAuthors);
        }

        EnsureMainRelationship(destPkg, PresentationEnterpriseXmlWriter.RelModernAuthors, "authors.xml");
        return doc;
    }

    private static void EnsureMainRelationship(TemplatePackage pkg, string relType, string target)
    {
        XDocument rels = pkg.GetOrCreateRels(MainPart);
        if (!rels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal)))
        {
            pkg.AddRelationship(MainPart, relType, target);
        }
    }

    private static string CopyChartToWriter(
        TemplatePackage srcPkg,
        OpcPackageWriter dst,
        string srcChartPath,
        Dictionary<string, string> copiedPartMap,
        ref int chartCounter,
        ref int mediaCounter,
        ref int genericCounter)
    {
        string dstChart = string.Create(CultureInfo.InvariantCulture, $"ppt/charts/chart{++chartCounter}.xml");
        dst.AddXmlPart(dstChart, new XDocument(srcPkg.GetRequiredXml(srcChartPath)), CtChart);

        string srcChartRels = TemplatePackage.BuildRelsPath(srcChartPath);
        if (srcPkg.XmlParts.TryGetValue(srcChartRels, out XDocument? relsDoc) && relsDoc.Root is not null)
        {
            string chartDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcChartRels);
            foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string id = (string?)rel.Attribute("Id") ?? string.Empty;
                string type = (string?)rel.Attribute("Type") ?? string.Empty;
                string target = (string?)rel.Attribute("Target") ?? string.Empty;
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                {
                    dst.AddRelationshipWithId(dstChart, id, type, target, true);
                    continue;
                }

                string resolved = OoxmlPackageValidator.ResolveTargetPath(chartDir, target);
                if (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved))
                {
                    string dstSub = CopyArbitraryPartRecursiveToWriter(
                        srcPkg, dst, resolved, string.Empty, copiedPartMap, ref mediaCounter, ref genericCounter);
                    dst.AddRelationshipWithId(dstChart, id, type, TemplatePackage.BuildRelativeTarget("ppt/charts", dstSub));
                }
            }
        }

        return dstChart;
    }

    internal static string CopyChartToTemplatePackage(TemplatePackage srcPkg, TemplatePackage dstPkg, string srcChartPath)
    {
        int chartNum = FindNextUnusedPartNumber(dstPkg, "ppt/charts/chart", ".xml");
        string dstChart = string.Create(CultureInfo.InvariantCulture, $"ppt/charts/chart{chartNum}.xml");
        dstPkg.XmlParts[dstChart] = new XDocument(srcPkg.GetRequiredXml(srcChartPath));
        dstPkg.SetOverrideContentType(dstChart, CtChart);

        string srcChartRels = TemplatePackage.BuildRelsPath(srcChartPath);
        if (srcPkg.XmlParts.TryGetValue(srcChartRels, out XDocument? relsDoc) && relsDoc.Root is not null)
        {
            var dstRelsDoc = new XDocument(relsDoc);
            var subMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string chartDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcChartRels);
            foreach (XElement rel in dstRelsDoc.Root!.Elements().Where(e => e.Name.LocalName == "Relationship").ToList())
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
                string? target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(target)) continue;

                string resolved = OoxmlPackageValidator.ResolveTargetPath(chartDir, target);
                if (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved))
                {
                    string dstSub = CopyArbitraryPartRecursiveToTemplatePackage(srcPkg, dstPkg, resolved, subMap);
                    rel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget("ppt/charts", dstSub));
                }
                else
                {
                    rel.Remove();
                }
            }

            dstPkg.XmlParts[TemplatePackage.BuildRelsPath(dstChart)] = dstRelsDoc;
        }

        return dstChart;
    }

    private static string AllocateWriterPartPath(string normSrc, bool isMedia, ref int mediaCounter, ref int genericCounter)
    {
        int lastSlash = normSrc.LastIndexOf('/');
        string dir = lastSlash >= 0 ? normSrc[..(lastSlash + 1)] : string.Empty;
        string file = lastSlash >= 0 ? normSrc[(lastSlash + 1)..] : normSrc;
        int dot = file.LastIndexOf('.');
        string stem = dot >= 0 ? file[..dot] : file;
        string ext = dot >= 0 ? file[dot..] : string.Empty;

        int stemEnd = stem.Length;
        while (stemEnd > 0 && char.IsAsciiDigit(stem[stemEnd - 1])) stemEnd--;
        string baseStem = stemEnd > 0 ? stem[..stemEnd] : stem;
        int num = isMedia ? ++mediaCounter : ++genericCounter;
        return string.Create(CultureInfo.InvariantCulture, $"{dir}{baseStem}{num}{ext}");
    }

    private static string? GetSourceDefaultContentType(TemplatePackage srcPkg, string extension)
    {
        if (string.IsNullOrEmpty(extension) ||
            !srcPkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) ||
            ctDoc.Root is null)
        {
            return null;
        }

        return (string?)ctDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Default" &&
                                 string.Equals((string?)e.Attribute("Extension"), extension, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType");
    }

    private static string GuessFallbackContentType(string ext) => ext switch
    {
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        "webp" => "image/webp",
        "svg" => "image/svg+xml",
        "mp4" => "video/mp4",
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "m4a" => "audio/mp4",
        "wmv" => "video/x-ms-wmv",
        "vml" => "application/vnd.openxmlformats-officedocument.vmlDrawing",
        "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "xml" => "application/xml",
        _ => "application/octet-stream"
    };

    private static string FindAvailableSubPartPath(TemplatePackage dstPkg, string desiredPath)
    {
        if (!dstPkg.XmlParts.ContainsKey(desiredPath) && !dstPkg.BinaryParts.ContainsKey(desiredPath))
        {
            return desiredPath;
        }

        int lastSlash = desiredPath.LastIndexOf('/');
        string dir = lastSlash >= 0 ? desiredPath[..(lastSlash + 1)] : string.Empty;
        string file = lastSlash >= 0 ? desiredPath[(lastSlash + 1)..] : desiredPath;
        int dot = file.LastIndexOf('.');
        string stem = dot >= 0 ? file[..dot] : file;
        string ext = dot >= 0 ? file[dot..] : string.Empty;

        int stemEnd = stem.Length;
        while (stemEnd > 0 && char.IsAsciiDigit(stem[stemEnd - 1])) stemEnd--;
        string baseStem = stemEnd > 0 ? stem[..stemEnd] : stem;
        int num = 1;
        while (true)
        {
            string candidate = string.Create(CultureInfo.InvariantCulture, $"{dir}{baseStem}{num}{ext}");
            if (!dstPkg.XmlParts.ContainsKey(candidate) && !dstPkg.BinaryParts.ContainsKey(candidate))
            {
                return candidate;
            }

            num++;
        }
    }

    private static string CopyMediaToWriterDedup(
        OpcPackageWriter dst,
        byte[] bytes,
        string srcMediaPath,
        Dictionary<string, string> copiedPartMap,
        ref int mediaCounter)
    {
        string normSrc = TemplatePackage.NormalizePartPath(srcMediaPath);
        if (copiedPartMap.TryGetValue(normSrc, out string? existing)) return existing;

        (string ext, string ct) = InspectMediaMetadata(bytes, normSrc);
        string dstMedia = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{++mediaCounter}.{ext}");
        dst.AddBinaryPart(dstMedia, bytes, ext, ct);
        copiedPartMap[normSrc] = dstMedia;
        return dstMedia;
    }

    private static string CopyMediaToTemplatePackageDedup(
        TemplatePackage dstPkg,
        byte[] bytes,
        string srcMediaPath,
        Dictionary<string, string> copiedPartMap)
    {
        string normSrc = TemplatePackage.NormalizePartPath(srcMediaPath);
        if (copiedPartMap.TryGetValue(normSrc, out string? existing)) return existing;

        (string ext, string ct) = InspectMediaMetadata(bytes, normSrc);
        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(dstPkg, "ppt/media/");
        string dstMedia = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaNum}.{ext}");
        dstPkg.BinaryParts[dstMedia] = (byte[])bytes.Clone();
        dstPkg.EnsureDefaultContentType(ext, ct);
        copiedPartMap[normSrc] = dstMedia;
        return dstMedia;
    }

    private static (string Ext, string ContentType) InspectMediaMetadata(byte[] bytes, string fallbackPath)
    {
        try { OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes); return (info.Extension, info.ContentType); }
        catch (InvalidDataException)
        {
            string ext = Path.GetExtension(fallbackPath).TrimStart('.').ToLowerInvariant();
            return (string.IsNullOrEmpty(ext) ? "bin" : ext, GuessFallbackContentType(ext));
        }
    }

    private static string? FindRelTarget(TemplatePackage pkg, string sourcePart, string attrName, string attrVal, StringComparison comp)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sourcePart);
        if (!pkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc)) return null;
        string? target = relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute(attrName), attrVal, comp))
            ?.Attribute("Target")?.Value;
        return string.IsNullOrEmpty(target)
            ? null : OoxmlPackageValidator.ResolveTargetPath(OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath), target);
    }

    internal static string ResolveMatchingSlideLayout(TemplatePackage srcPkg, string srcSlidePart, TemplatePackage dstPkg)
    {
        string? srcLayoutPart = FindRelTarget(srcPkg, srcSlidePart, "Type", RelSlideLayout, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(srcLayoutPart) && srcPkg.XmlParts.TryGetValue(srcLayoutPart, out XDocument? srcLayoutDoc) && srcLayoutDoc.Root is not null)
        {
            string? srcType = (string?)srcLayoutDoc.Root.Attribute("type");
            string? srcName = (string?)srcLayoutDoc.Root.Element(P + "cSld")?.Attribute("name");
            List<string> dstLayouts = dstPkg.XmlParts.Keys
                .Where(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!string.IsNullOrEmpty(srcType))
            {
                string? byType = dstLayouts.FirstOrDefault(k =>
                    string.Equals((string?)dstPkg.XmlParts[k].Root?.Attribute("type"), srcType, StringComparison.OrdinalIgnoreCase));
                if (byType is not null) return byType;
            }

            if (!string.IsNullOrEmpty(srcName))
            {
                string? byName = dstLayouts.FirstOrDefault(k =>
                    string.Equals((string?)dstPkg.XmlParts[k].Root?.Element(P + "cSld")?.Attribute("name"), srcName, StringComparison.OrdinalIgnoreCase));
                if (byName is not null) return byName;
            }
        }

        return dstPkg.XmlParts.Keys
            .Where(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "ppt/slideLayouts/slideLayout1.xml";
    }

    private static string EnsureNotesMasterExists(TemplatePackage pkg)
    {
        string? existing = FindRelTarget(pkg, MainPart, "Type", RelNotesMaster, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(existing)) return existing;

        string notesTheme = string.Create(CultureInfo.InvariantCulture, $"ppt/theme/theme{FindNextUnusedPartNumber(pkg, "ppt/theme/theme", ".xml")}.xml");
        pkg.XmlParts[notesTheme] = PresentationSupportXmlWriter.BuildThemeXml(new PresentationThemeBuilder());
        pkg.SetOverrideContentType(notesTheme, CtTheme);

        string notesMaster = string.Create(CultureInfo.InvariantCulture, $"ppt/notesMasters/notesMaster{FindNextUnusedPartNumber(pkg, "ppt/notesMasters/notesMaster", ".xml")}.xml");
        pkg.XmlParts[notesMaster] = PresentationSupportXmlWriter.BuildNotesMasterXml();
        pkg.SetOverrideContentType(notesMaster, CtNotesMaster);

        pkg.AddRelationship(notesMaster, RelTheme, TemplatePackage.BuildRelativeTarget("ppt/notesMasters", notesTheme));
        string rid = pkg.AddRelationship(MainPart, RelNotesMaster, TemplatePackage.BuildRelativeTarget("ppt", notesMaster));

        XElement presRoot = pkg.GetRequiredXml(MainPart).Root!;
        XElement? masterIdLst = presRoot.Element(P + "notesMasterIdLst");
        if (masterIdLst is null)
        {
            masterIdLst = new XElement(P + "notesMasterIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, masterIdLst, PresOrder);
        }
        masterIdLst.Add(new XElement(P + "notesMasterId", new XAttribute(R + "id", rid)));
        return notesMaster;
    }

    private static XElement GetOrCreateSlideIdList(XElement presRoot)
    {
        XElement? sldIdLst = presRoot.Element(P + "sldIdLst");
        if (sldIdLst is null)
        {
            sldIdLst = new XElement(P + "sldIdLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(presRoot, sldIdLst, PresOrder);
        }
        return sldIdLst;
    }

    private static int FindNextUnusedPartNumber(TemplatePackage pkg, string prefix, string suffix)
    {
        int num = 1;
        while (pkg.XmlParts.ContainsKey(string.Create(CultureInfo.InvariantCulture, $"{prefix}{num}{suffix}"))) num++;
        return num;
    }

    private static void RemapRelIdsSinglePass(XElement root, Dictionary<string, string> ridMap)
    {
        foreach (XElement el in root.DescendantsAndSelf())
            foreach (XAttribute attr in el.Attributes())
                if (attr.Name.Namespace == R && ridMap.TryGetValue(attr.Value, out string? mapped)) attr.Value = mapped;
    }

    internal static void RemoveHyperlinksByRelId(XElement root, string relId)
    {
        foreach (XElement hl in root.Descendants()
            .Where(e => (e.Name == A + "hlinkClick" || e.Name == A + "hlinkHover" || e.Name == A + "hlinkMouseOver") &&
                        string.Equals((string?)e.Attribute(R + "id"), relId, StringComparison.Ordinal)).ToList())
            hl.Remove();
    }

    private static void WriteBytesEnsureDir(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(full, bytes);
    }
}
