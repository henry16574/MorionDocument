using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Read model for OPC Extended File Properties (<c>docProps/app.xml</c>).
/// </summary>
public sealed class DocumentExtendedProperties
{
    /// <summary>Gets the creating application name (<c>Application</c>).</summary>
    public string? Application { get; init; }

    /// <summary>Gets the creating application version (<c>AppVersion</c>).</summary>
    public string? AppVersion { get; init; }

    /// <summary>Gets the company or organization name (<c>Company</c>).</summary>
    public string? Company { get; init; }

    /// <summary>Gets the manager name (<c>Manager</c>).</summary>
    public string? Manager { get; init; }

    /// <summary>Gets the template name (<c>Template</c>).</summary>
    public string? Template { get; init; }

    /// <summary>Gets the base URI for relative hyperlinks (<c>HyperlinkBase</c>).</summary>
    public string? HyperlinkBase { get; init; }

    /// <summary>Gets the document security bitmask (<c>DocSecurity</c>).</summary>
    public int? DocSecurity { get; init; }

    /// <summary>Gets the slide count (<c>Slides</c>), when present.</summary>
    public int? Slides { get; init; }

    /// <summary>Gets the page count (<c>Pages</c>), when present.</summary>
    public int? Pages { get; init; }

    /// <summary>Gets the word count (<c>Words</c>), when present.</summary>
    public int? Words { get; init; }

    /// <summary>Gets the paragraph count (<c>Paragraphs</c>), when present.</summary>
    public int? Paragraphs { get; init; }

    /// <summary>Gets the line count (<c>Lines</c>), when present.</summary>
    public int? Lines { get; init; }
}

/// <summary>
/// Pure-BCL codec for ECMA-376 Custom File Properties (<c>docProps/custom.xml</c>),
/// Extended File Properties (<c>docProps/app.xml</c>), and lossless Core Properties (<c>docProps/core.xml</c>) patching.
/// </summary>
public static class OoxmlCustomPropertiesCodec
{
    /// <summary>Standard OPC part path for Custom File Properties.</summary>
    public const string CustomPropertiesPartPath = "docProps/custom.xml";

    /// <summary>Standard OPC content type for Custom File Properties.</summary>
    public const string CustomPropertiesContentType =
        "application/vnd.openxmlformats-officedocument.custom-properties+xml";

    /// <summary>Standard OPC relationship type for Custom File Properties.</summary>
    public const string CustomPropertiesRelationshipType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/custom-properties";

    /// <summary>Standard OPC part path for Extended File Properties.</summary>
    public const string ExtendedPropertiesPartPath = "docProps/app.xml";

    /// <summary>Standard OPC content type for Extended File Properties.</summary>
    public const string ExtendedPropertiesContentType =
        "application/vnd.openxmlformats-officedocument.extended-properties+xml";

    /// <summary>Standard OPC relationship type for Extended File Properties.</summary>
    public const string ExtendedPropertiesRelationshipType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";

    /// <summary>Standard OPC part path for Core File Properties.</summary>
    public const string CorePropertiesPartPath = "docProps/core.xml";

    /// <summary>Standard OPC content type for Core File Properties.</summary>
    public const string CorePropertiesContentType =
        "application/vnd.openxmlformats-package.core-properties+xml";

    /// <summary>Standard OPC relationship type for Core File Properties.</summary>
    public const string CorePropertiesRelationshipType =
        "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";

    /// <summary>ECMA-376 OLE user-defined property set format identifier (<c>FMTID_UserDefinedProperties</c>).</summary>
    public const string CustomPropertyFormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}";

    private const string DefaultApplicationName = "Morion.Document";
    private const string DefaultApplicationVersion = "1.2.0";

    private static readonly XNamespace CustomNs =
        "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    private static readonly XNamespace EpNs = DocumentMetadata.EpNs;
    private static readonly XNamespace VtNs = DocumentMetadata.VtNs;

    private static readonly XName CustomPropertiesRoot = CustomNs + "Properties";
    private static readonly XName CustomPropertyElem = CustomNs + "property";
    private static readonly XName VtLpwstr = VtNs + "lpwstr";
    private static readonly XName VtI4 = VtNs + "i4";
    private static readonly XName VtR8 = VtNs + "r8";
    private static readonly XName VtBool = VtNs + "bool";
    private static readonly XName VtFiletime = VtNs + "filetime";

    private static readonly XName EpProperties = EpNs + "Properties";
    private static readonly XName EpTemplate = EpNs + "Template";
    private static readonly XName EpManager = EpNs + "Manager";
    private static readonly XName EpCompany = EpNs + "Company";
    private static readonly XName EpSlides = EpNs + "Slides";
    private static readonly XName EpHyperlinkBase = EpNs + "HyperlinkBase";
    private static readonly XName EpApplication = EpNs + "Application";
    private static readonly XName EpAppVersion = EpNs + "AppVersion";
    private static readonly XName EpDocSecurity = EpNs + "DocSecurity";

    /// <summary>
    /// Serializes typed custom properties into a valid ECMA-376 <c>docProps/custom.xml</c> document.
    /// Assigns sequential <c>pid</c> identifiers starting at <c>2</c> with <c>fmtid="{D5CDD505-2E9C-101B-9397-08002B2CF9AE}"</c>.
    /// </summary>
    public static XDocument WriteCustomPropertiesXml(IReadOnlyList<DocumentCustomProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        var root = new XElement(CustomPropertiesRoot,
            new XAttribute(DocumentMetadata.XmlnsVt, VtNs.NamespaceName));

        int pid = 2;
        for (int i = 0; i < properties.Count; i++)
        {
            DocumentCustomProperty prop = properties[i]
                ?? throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"Custom property at index {i} cannot be null."),
                    nameof(properties));

            XElement valueElem = prop.Type switch
            {
                DocumentCustomPropertyType.String => new XElement(VtLpwstr, OoxmlXmlSecurity.StripInvalidXmlChars(prop.StringValue)),
                DocumentCustomPropertyType.Int32 => new XElement(VtI4, prop.Int32Value!.Value.ToString(CultureInfo.InvariantCulture)),
                DocumentCustomPropertyType.Double => new XElement(VtR8, prop.DoubleValue!.Value.ToString("G17", CultureInfo.InvariantCulture)),
                DocumentCustomPropertyType.Boolean => new XElement(VtBool, prop.BooleanValue!.Value ? "true" : "false"),
                DocumentCustomPropertyType.DateTime => new XElement(VtFiletime,
                    prop.DateTimeValue!.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                _ => throw new ArgumentOutOfRangeException(nameof(properties), prop.Type, "Unsupported custom property type.")
            };

            root.Add(new XElement(CustomPropertyElem,
                new XAttribute("fmtid", CustomPropertyFormatId),
                new XAttribute("pid", pid.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(prop.Name)),
                valueElem));
            pid++;
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    /// <summary>
    /// Parses typed custom file properties from UTF-8 <c>docProps/custom.xml</c> bytes.
    /// </summary>
    public static IReadOnlyList<DocumentCustomProperty> ReadCustomProperties(ReadOnlySpan<byte> utf8Xml)
    {
        if (utf8Xml.IsEmpty)
        {
            return Array.Empty<DocumentCustomProperty>();
        }

        using var ms = new MemoryStream(utf8Xml.ToArray(), writable: false);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
        return ReadCustomProperties(doc);
    }

    /// <summary>
    /// Parses typed custom file properties from an <see cref="XDocument"/> representing <c>docProps/custom.xml</c>.
    /// </summary>
    public static IReadOnlyList<DocumentCustomProperty> ReadCustomProperties(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Root is null)
        {
            return Array.Empty<DocumentCustomProperty>();
        }

        var result = new List<DocumentCustomProperty>();
        foreach (XElement propEl in document.Root.Elements().Where(e => e.Name.LocalName == "property"))
        {
            string? name = (string?)propEl.Attribute("name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            XElement? valEl = propEl.Elements().FirstOrDefault();
            if (valEl is null)
            {
                continue;
            }

            string raw = valEl.Value;
            switch (valEl.Name.LocalName)
            {
                case "lpwstr" or "lpstr" or "bstr":
                    result.Add(new DocumentCustomProperty(name, raw));
                    break;
                case "i4" or "int" or "i2" or "i1":
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i4))
                    {
                        result.Add(new DocumentCustomProperty(name, i4));
                    }
                    break;
                case "r8" or "r4" or "decimal":
                    if (double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double r8) &&
                        double.IsFinite(r8))
                    {
                        result.Add(new DocumentCustomProperty(name, r8));
                    }
                    break;
                case "bool":
                    if (TryParseOoxmlBool(raw, out bool b))
                    {
                        result.Add(new DocumentCustomProperty(name, b));
                    }
                    break;
                case "filetime" or "date":
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt))
                    {
                        result.Add(new DocumentCustomProperty(name, dt));
                    }
                    break;
            }
        }

        return result;
    }

    /// <summary>
    /// Serializes extended application properties into a valid ECMA-376 <c>docProps/app.xml</c> document.
    /// </summary>
    public static XDocument WriteExtendedPropertiesXml(DocumentMetadata? metadata) =>
        WriteExtendedPropertiesXml(metadata, slideCount: null);

    /// <summary>
    /// Serializes extended application properties (with optional presentation slide count) into <c>docProps/app.xml</c>.
    /// </summary>
    public static XDocument WriteExtendedPropertiesXml(DocumentMetadata? metadata, int? slideCount)
    {
        var root = new XElement(EpProperties,
            new XAttribute(DocumentMetadata.XmlnsVt, VtNs.NamespaceName));

        AddIfNotEmpty(root, EpTemplate, metadata?.Template);
        AddIfNotEmpty(root, EpManager, metadata?.Manager);
        AddIfNotEmpty(root, EpCompany, metadata?.Company);

        if (slideCount.HasValue && slideCount.Value >= 0)
        {
            root.Add(new XElement(EpSlides, slideCount.Value.ToString(CultureInfo.InvariantCulture)));
        }

        AddIfNotEmpty(root, EpHyperlinkBase, metadata?.HyperlinkBase);

        string app = string.IsNullOrWhiteSpace(metadata?.Application)
            ? DefaultApplicationName
            : OoxmlXmlSecurity.StripInvalidXmlChars(metadata!.Application);
        string appVersion = string.IsNullOrWhiteSpace(metadata?.AppVersion)
            ? DefaultApplicationVersion
            : OoxmlXmlSecurity.StripInvalidXmlChars(metadata!.AppVersion);

        root.Add(new XElement(EpApplication, app));
        root.Add(new XElement(EpAppVersion, appVersion));

        if (metadata?.DocSecurity is { } docSecurity)
        {
            root.Add(new XElement(EpDocSecurity, docSecurity.ToString(CultureInfo.InvariantCulture)));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    /// <summary>
    /// Reads extended application properties from UTF-8 <c>docProps/app.xml</c> bytes.
    /// </summary>
    public static DocumentExtendedProperties ReadExtendedProperties(ReadOnlySpan<byte> utf8Xml)
    {
        if (utf8Xml.IsEmpty)
        {
            return new DocumentExtendedProperties();
        }

        using var ms = new MemoryStream(utf8Xml.ToArray(), writable: false);
        return ReadExtendedProperties(OoxmlXmlSecurity.LoadSecureXDocument(ms));
    }

    /// <summary>
    /// Reads extended application properties from an <see cref="XDocument"/> representing <c>docProps/app.xml</c>.
    /// </summary>
    public static DocumentExtendedProperties ReadExtendedProperties(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        XElement? root = document.Root;
        if (root is null)
        {
            return new DocumentExtendedProperties();
        }

        return new DocumentExtendedProperties
        {
            Application = ReadChildString(root, "Application"),
            AppVersion = ReadChildString(root, "AppVersion"),
            Company = ReadChildString(root, "Company"),
            Manager = ReadChildString(root, "Manager"),
            Template = ReadChildString(root, "Template"),
            HyperlinkBase = ReadChildString(root, "HyperlinkBase"),
            DocSecurity = ReadChildInt(root, "DocSecurity"),
            Slides = ReadChildInt(root, "Slides"),
            Pages = ReadChildInt(root, "Pages"),
            Words = ReadChildInt(root, "Words"),
            Paragraphs = ReadChildInt(root, "Paragraphs"),
            Lines = ReadChildInt(root, "Lines")
        };
    }

    /// <summary>
    /// Losslessly patches an existing <c>docProps/core.xml</c> document with only the explicitly set fields in
    /// <paramref name="updates"/>, preserving untouched core elements (<c>cp:lastModifiedBy</c>, <c>cp:revision</c>,
    /// <c>cp:lastPrinted</c>, <c>cp:contentStatus</c>, <c>cp:version</c>, <c>dc:language</c>, <c>dc:identifier</c>)
    /// and any unknown custom elements.
    /// </summary>
    public static void PatchCorePropertiesLosslessly(XDocument existingCore, DocumentMetadata updates)
    {
        ArgumentNullException.ThrowIfNull(existingCore);
        ArgumentNullException.ThrowIfNull(updates);

        XElement root = existingCore.Root
            ?? throw new InvalidDataException("Core properties XML document is missing a root element.");

        EnsureNamespacePrefix(root, "cp", DocumentMetadata.CpNs.NamespaceName);
        EnsureNamespacePrefix(root, "dc", DocumentMetadata.DcNs.NamespaceName);
        EnsureNamespacePrefix(root, "dcterms", DocumentMetadata.DctermsNs.NamespaceName);
        EnsureNamespacePrefix(root, "xsi", DocumentMetadata.XsiNs.NamespaceName);

        UpsertOptionalCoreString(root, DocumentMetadata.DcTitle, updates.TitleValue);
        UpsertOptionalCoreString(root, DocumentMetadata.DcSubject, updates.SubjectValue);
        UpsertOptionalCoreString(root, DocumentMetadata.DcCreator, updates.AuthorValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpKeywords, updates.KeywordsValue);
        UpsertOptionalCoreString(root, DocumentMetadata.DcDescription, updates.DescriptionValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpCategory, updates.CategoryValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpLastModifiedBy, updates.LastModifiedByValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpRevision, updates.RevisionValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpContentStatus, updates.ContentStatusValue);
        UpsertOptionalCoreString(root, DocumentMetadata.CpVersion, updates.VersionValue);
        UpsertOptionalCoreString(root, DocumentMetadata.DcLanguage, updates.LanguageValue);
        UpsertOptionalCoreString(root, DocumentMetadata.DcIdentifier, updates.IdentifierValue);

        if (updates.LastPrintedUtcValue.HasValue)
        {
            string printedStr = updates.LastPrintedUtcValue.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            UpsertCoreElement(root, DocumentMetadata.CpLastPrinted, printedStr, addW3cdtfType: false);
        }

        if (updates.HasExplicitCreatedUtc)
        {
            string createdStr = updates.CreatedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            UpsertCoreElement(root, DocumentMetadata.DctermsCreated, createdStr, addW3cdtfType: true);
        }

        if (updates.HasExplicitModifiedUtc)
        {
            string modifiedStr = updates.ModifiedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            UpsertCoreElement(root, DocumentMetadata.DctermsModified, modifiedStr, addW3cdtfType: true);
        }
    }

    private static void UpsertOptionalCoreString(XElement root, XName elementName, string? value)
    {
        if (value is null)
        {
            return;
        }

        UpsertCoreElement(root, elementName, OoxmlXmlSecurity.StripInvalidXmlChars(value), addW3cdtfType: false);
    }

    private static void UpsertCoreElement(XElement root, XName elementName, string value, bool addW3cdtfType)
    {
        XElement? existing = root.Element(elementName);
        if (existing is null)
        {
            existing = new XElement(elementName, value);
            if (addW3cdtfType)
            {
                existing.Add(new XAttribute(DocumentMetadata.XsiType, "dcterms:W3CDTF"));
            }

            root.Add(existing);
            return;
        }

        if (!string.Equals(existing.Value, value, StringComparison.Ordinal))
        {
            existing.Value = value;
        }

        if (addW3cdtfType && existing.Attribute(DocumentMetadata.XsiType) is null)
        {
            existing.Add(new XAttribute(DocumentMetadata.XsiType, "dcterms:W3CDTF"));
        }
    }

    private static void EnsureNamespacePrefix(XElement root, string prefix, string namespaceUri)
    {
        if (root.GetPrefixOfNamespace(namespaceUri) is null && root.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, namespaceUri));
        }
    }

    private static void AddIfNotEmpty(XElement parent, XName name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            parent.Add(new XElement(name, OoxmlXmlSecurity.StripInvalidXmlChars(value)));
        }
    }

    private static string? ReadChildString(XElement root, string localName)
    {
        XElement? el = root.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        return el is null ? null : el.Value;
    }

    private static int? ReadChildInt(XElement root, string localName)
    {
        string? raw = ReadChildString(root, localName);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) ? val : null;
    }

    private static bool TryParseOoxmlBool(string raw, out bool value)
    {
        ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("1"))
        {
            value = true;
            return true;
        }

        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("0"))
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }
}
