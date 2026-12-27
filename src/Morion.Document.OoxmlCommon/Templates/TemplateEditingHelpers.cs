using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Templates;

internal static class TemplateEditingHelpers
{
    private static readonly XNamespace CpNs = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace DcNs = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace DctermsNs = "http://purl.org/dc/terms/";
    private static readonly XNamespace XsiNs = "http://www.w3.org/2001/XMLSchema-instance";

    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string CorePropsContentType = "application/vnd.openxmlformats-package.core-properties+xml";

    public static void ApplyMetadata(TemplatePackage package, Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var meta = new DocumentMetadata();

        bool hadExistingCore = package.XmlParts.TryGetValue("docProps/core.xml", out XDocument? coreDoc) && coreDoc.Root is not null;
        if (hadExistingCore)
        {
            XElement root = coreDoc!.Root!;
            meta.Title(GetVal(root, "title"))
                .Author(GetVal(root, "creator"))
                .Subject(GetVal(root, "subject"))
                .Keywords(GetVal(root, "keywords"))
                .Description(GetVal(root, "description"))
                .Category(GetVal(root, "category"));

            if (DateTime.TryParse(GetVal(root, "created"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime created))
                meta.CreatedUtc(created);
            if (DateTime.TryParse(GetVal(root, "modified"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime modified))
                meta.ModifiedUtc(modified);
        }

        string? prevTitle = meta.TitleValue;
        string? prevAuthor = meta.AuthorValue;
        string? prevSubject = meta.SubjectValue;
        string? prevKeywords = meta.KeywordsValue;
        string? prevDescription = meta.DescriptionValue;
        string? prevCategory = meta.CategoryValue;
        DateTime prevCreated = meta.CreatedUtcValue;
        DateTime prevModified = meta.ModifiedUtcValue;

        configure(meta);

        if (hadExistingCore)
        {
            XElement root = coreDoc!.Root!;
            EnsureNs(root, "cp", CpNs);
            EnsureNs(root, "dc", DcNs);
            EnsureNs(root, "dcterms", DctermsNs);
            EnsureNs(root, "xsi", XsiNs);

            PatchCoreTextField(root, DcNs + "title", "title", prevTitle, meta.TitleValue);
            PatchCoreTextField(root, DcNs + "subject", "subject", prevSubject, meta.SubjectValue);
            PatchCoreTextField(root, DcNs + "creator", "creator", prevAuthor, meta.AuthorValue);
            PatchCoreTextField(root, CpNs + "keywords", "keywords", prevKeywords, meta.KeywordsValue);
            PatchCoreTextField(root, DcNs + "description", "description", prevDescription, meta.DescriptionValue);
            PatchCoreTextField(root, CpNs + "category", "category", prevCategory, meta.CategoryValue);

            if (meta.CreatedUtcValue != prevCreated)
            {
                UpsertCoreDateField(root, DctermsNs + "created", "created", meta.CreatedUtcValue);
            }

            if (meta.ModifiedUtcValue != prevModified)
            {
                UpsertCoreDateField(root, DctermsNs + "modified", "modified", meta.ModifiedUtcValue);
            }
        }
        else
        {
            package.XmlParts["docProps/core.xml"] = DocumentMetadataOoxmlCodec.BuildCorePropertiesXml(meta);
        }

        package.SetOverrideContentType("docProps/core.xml", CorePropsContentType);

        XDocument rootRels = package.GetOrCreateRels(string.Empty);
        if (!rootRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), RelCoreProps, StringComparison.Ordinal)))
        {
            package.AddRelationship(string.Empty, RelCoreProps, "docProps/core.xml");
        }

        if (meta.CustomProperties.Count > 0)
        {
            MergeCustomProperties(package, meta.CustomProperties);
        }

        if (meta.HasExtendedAppProperties)
        {
            WriteExtendedProperties(package, meta);
        }
    }

    internal static void MergeCustomProperties(TemplatePackage package, IEnumerable<DocumentCustomProperty> incoming)
    {
        var merged = new List<DocumentCustomProperty>();
        if (package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out XDocument? existingDoc))
        {
            merged.AddRange(OoxmlCustomPropertiesCodec.ReadCustomProperties(existingDoc));
        }

        foreach (DocumentCustomProperty prop in incoming)
        {
            ArgumentNullException.ThrowIfNull(prop);
            int idx = merged.FindIndex(p => string.Equals(p.Name, prop.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) merged[idx] = prop;
            else merged.Add(prop);
        }

        package.XmlParts[OoxmlCustomPropertiesCodec.CustomPropertiesPartPath] =
            OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(merged);
        package.SetOverrideContentType(
            OoxmlCustomPropertiesCodec.CustomPropertiesPartPath,
            OoxmlCustomPropertiesCodec.CustomPropertiesContentType);

        XDocument rootRels = package.GetOrCreateRels(string.Empty);
        if (!rootRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType, StringComparison.Ordinal)))
        {
            package.AddRelationship(
                string.Empty,
                OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType,
                OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
        }
    }

    internal static void WriteExtendedProperties(TemplatePackage package, DocumentMetadata meta)
    {
        int? existingSlides = null;
        if (package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath, out XDocument? existingApp))
        {
            existingSlides = OoxmlCustomPropertiesCodec.ReadExtendedProperties(existingApp).Slides;
        }

        package.XmlParts[OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath] =
            OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(meta, existingSlides);
        package.SetOverrideContentType(
            OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath,
            OoxmlCustomPropertiesCodec.ExtendedPropertiesContentType);

        XDocument rootRels = package.GetOrCreateRels(string.Empty);
        if (!rootRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), OoxmlCustomPropertiesCodec.ExtendedPropertiesRelationshipType, StringComparison.Ordinal)))
        {
            package.AddRelationship(
                string.Empty,
                OoxmlCustomPropertiesCodec.ExtendedPropertiesRelationshipType,
                OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath);
        }
    }

    private static void EnsureNs(XElement root, string prefix, XNamespace ns)
    {
        if (root.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, ns.NamespaceName));
        }
    }

    private static void PatchCoreTextField(XElement root, XName fullName, string localName, string? prevVal, string? newVal)
    {
        if (string.Equals(prevVal, newVal, StringComparison.Ordinal))
        {
            return;
        }

        XElement? existing = root.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        if (string.IsNullOrEmpty(newVal))
        {
            existing?.Remove();
            return;
        }

        string safeVal = OoxmlXmlSecurity.StripInvalidXmlChars(newVal);
        if (existing is not null)
        {
            existing.Value = safeVal;
        }
        else
        {
            root.Add(new XElement(fullName, safeVal));
        }
    }

    private static void UpsertCoreDateField(XElement root, XName fullName, string localName, DateTime utc)
    {
        string formatted = utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        XElement? existing = root.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        if (existing is not null)
        {
            existing.Value = formatted;
            if (existing.Attribute(XsiNs + "type") is null)
            {
                existing.SetAttributeValue(XsiNs + "type", "dcterms:W3CDTF");
            }
        }
        else
        {
            root.Add(new XElement(fullName, new XAttribute(XsiNs + "type", "dcterms:W3CDTF"), formatted));
        }
    }

    public static int FindNextUnusedMediaNumber(TemplatePackage package, string folderPrefix)
    {
        int max = 0;
        foreach (string key in package.BinaryParts.Keys)
        {
            if (!key.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            string stem = Path.GetFileNameWithoutExtension(key);
            if (stem.StartsWith("image", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(stem.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num) && num > max)
            {
                max = num;
            }
        }
        return max + 1;
    }

    private static string? GetVal(XElement root, string localName)
    {
        string? val = root.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
        return string.IsNullOrEmpty(val) ? null : val;
    }
}
