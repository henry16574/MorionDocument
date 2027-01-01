using System;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// OOXML XML and pooled UTF-8 serialization helpers for <see cref="DocumentMetadata"/>.
/// </summary>
internal static class DocumentMetadataOoxmlCodec
{
    internal static void WriteCorePropertiesUtf8(this DocumentMetadata metadata, ref PooledUtf8XmlWriter w)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"u8);

        WriteOptionalElementUtf8(ref w, "<dc:title>"u8, "</dc:title>"u8, metadata.TitleValue);
        WriteOptionalElementUtf8(ref w, "<dc:subject>"u8, "</dc:subject>"u8, metadata.SubjectValue);
        WriteOptionalElementUtf8(ref w, "<dc:creator>"u8, "</dc:creator>"u8, metadata.AuthorValue);
        WriteOptionalElementUtf8(ref w, "<cp:keywords>"u8, "</cp:keywords>"u8, metadata.KeywordsValue);
        WriteOptionalElementUtf8(ref w, "<dc:description>"u8, "</dc:description>"u8, metadata.DescriptionValue);
        WriteOptionalElementUtf8(ref w, "<cp:lastModifiedBy>"u8, "</cp:lastModifiedBy>"u8, metadata.LastModifiedByValue ?? metadata.AuthorValue);
        WriteOptionalElementUtf8(ref w, "<cp:revision>"u8, "</cp:revision>"u8, metadata.RevisionValue);
        WriteOptionalElementUtf8(ref w, "<cp:category>"u8, "</cp:category>"u8, metadata.CategoryValue);
        WriteOptionalElementUtf8(ref w, "<cp:contentStatus>"u8, "</cp:contentStatus>"u8, metadata.ContentStatusValue);
        WriteOptionalElementUtf8(ref w, "<cp:version>"u8, "</cp:version>"u8, metadata.VersionValue);
        WriteOptionalElementUtf8(ref w, "<dc:language>"u8, "</dc:language>"u8, metadata.LanguageValue);
        WriteOptionalElementUtf8(ref w, "<dc:identifier>"u8, "</dc:identifier>"u8, metadata.IdentifierValue);

        if (metadata.LastPrintedUtcValue.HasValue)
        {
            w.WriteRaw("<cp:lastPrinted>"u8);
            w.WriteTrustedUtf8String(metadata.LastPrintedUtcValue.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            w.WriteRaw("</cp:lastPrinted>"u8);
        }

        w.WriteRaw("<dcterms:created xsi:type=\"dcterms:W3CDTF\">"u8);
        if (metadata.CreatedUtcValue == DocumentMetadata.DefaultTimestamp)
        {
            w.WriteRaw("2026-01-01T00:00:00Z"u8);
        }
        else
        {
            w.WriteTrustedUtf8String(metadata.CreatedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        }

        w.WriteRaw("</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">"u8);
        if (metadata.ModifiedUtcValue == DocumentMetadata.DefaultTimestamp)
        {
            w.WriteRaw("2026-01-01T00:00:00Z"u8);
        }
        else
        {
            w.WriteTrustedUtf8String(metadata.ModifiedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        }

        w.WriteRaw("</dcterms:modified></cp:coreProperties>"u8);
    }

    internal static void WritePresentationAppPropertiesUtf8(ref PooledUtf8XmlWriter w, int slideCount)
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Properties xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\" xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Morion.Document</Application><AppVersion>1.2.0</AppVersion><Slides>"u8);
        w.WriteInt(slideCount);
        w.WriteRaw("</Slides></Properties>"u8);
    }

    internal static XDocument BuildCorePropertiesXml(this DocumentMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var root = new XElement(DocumentMetadata.CpCoreProperties,
            new XAttribute(DocumentMetadata.XmlnsCp, DocumentMetadata.CpNs.NamespaceName),
            new XAttribute(DocumentMetadata.XmlnsDc, DocumentMetadata.DcNs.NamespaceName),
            new XAttribute(DocumentMetadata.XmlnsDcterms, DocumentMetadata.DctermsNs.NamespaceName),
            new XAttribute(DocumentMetadata.XmlnsXsi, DocumentMetadata.XsiNs.NamespaceName));

        AddIfNotEmpty(root, DocumentMetadata.DcTitle, metadata.TitleValue);
        AddIfNotEmpty(root, DocumentMetadata.DcSubject, metadata.SubjectValue);
        AddIfNotEmpty(root, DocumentMetadata.DcCreator, metadata.AuthorValue);
        AddIfNotEmpty(root, DocumentMetadata.CpKeywords, metadata.KeywordsValue);
        AddIfNotEmpty(root, DocumentMetadata.DcDescription, metadata.DescriptionValue);
        AddIfNotEmpty(root, DocumentMetadata.CpLastModifiedBy, metadata.LastModifiedByValue ?? metadata.AuthorValue);
        AddIfNotEmpty(root, DocumentMetadata.CpRevision, metadata.RevisionValue);
        AddIfNotEmpty(root, DocumentMetadata.CpCategory, metadata.CategoryValue);
        AddIfNotEmpty(root, DocumentMetadata.CpContentStatus, metadata.ContentStatusValue);
        AddIfNotEmpty(root, DocumentMetadata.CpVersion, metadata.VersionValue);
        AddIfNotEmpty(root, DocumentMetadata.DcLanguage, metadata.LanguageValue);
        AddIfNotEmpty(root, DocumentMetadata.DcIdentifier, metadata.IdentifierValue);

        if (metadata.LastPrintedUtcValue.HasValue)
        {
            root.Add(new XElement(DocumentMetadata.CpLastPrinted,
                metadata.LastPrintedUtcValue.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
        }

        var createdEl = new XElement(DocumentMetadata.DctermsCreated, metadata.CreatedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        createdEl.Add(new XAttribute(DocumentMetadata.XsiType, "dcterms:W3CDTF"));
        root.Add(createdEl);

        var modifiedEl = new XElement(DocumentMetadata.DctermsModified, metadata.ModifiedUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        modifiedEl.Add(new XAttribute(DocumentMetadata.XsiType, "dcterms:W3CDTF"));
        root.Add(modifiedEl);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildAppPropertiesXml(this DocumentMetadata metadata, OoxmlDocumentKind kind, int? slideCount = null) =>
        OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(
            metadata,
            kind == OoxmlDocumentKind.Presentation ? slideCount : null);

    private static void WriteOptionalElementUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> openTag,
        ReadOnlySpan<byte> closeTag,
        string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            w.WriteRaw(openTag);
            w.WriteXmlTextSanitized(value);
            w.WriteRaw(closeTag);
        }
    }

    private static void AddIfNotEmpty(XElement parent, XName name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            parent.Add(new XElement(name, OoxmlXmlSecurity.StripInvalidXmlChars(value)));
        }
    }
}
