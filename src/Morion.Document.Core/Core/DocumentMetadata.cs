using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Supported OOXML custom file property value types (<c>docProps/custom.xml</c> <c>vt:*</c> variants).
/// </summary>
public enum DocumentCustomPropertyType
{
    /// <summary>Unicode text string (<c>vt:lpwstr</c>).</summary>
    String = 0,

    /// <summary>Signed 32-bit integer (<c>vt:i4</c>).</summary>
    Int32 = 1,

    /// <summary>64-bit IEEE-754 floating-point number (<c>vt:r8</c>).</summary>
    Double = 2,

    /// <summary>Boolean flag (<c>vt:bool</c>).</summary>
    Boolean = 3,

    /// <summary>UTC timestamp (<c>vt:filetime</c>).</summary>
    DateTime = 4
}

/// <summary>
/// Immutable typed custom file property stored in <c>docProps/custom.xml</c>.
/// </summary>
public sealed class DocumentCustomProperty : IEquatable<DocumentCustomProperty>
{
    /// <summary>Initializes a string custom file property (<c>vt:lpwstr</c>).</summary>
    public DocumentCustomProperty(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        Type = DocumentCustomPropertyType.String;
        StringValue = OoxmlXmlSecurity.StripInvalidXmlChars(value);
    }

    /// <summary>Initializes a 32-bit integer custom file property (<c>vt:i4</c>).</summary>
    public DocumentCustomProperty(string name, int value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        Type = DocumentCustomPropertyType.Int32;
        Int32Value = value;
    }

    /// <summary>Initializes a floating-point custom file property (<c>vt:r8</c>).</summary>
    public DocumentCustomProperty(string name, double value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Custom property double value must be finite.");
        }

        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        Type = DocumentCustomPropertyType.Double;
        DoubleValue = value;
    }

    /// <summary>Initializes a boolean custom file property (<c>vt:bool</c>).</summary>
    public DocumentCustomProperty(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        Type = DocumentCustomPropertyType.Boolean;
        BooleanValue = value;
    }

    /// <summary>Initializes a UTC timestamp custom file property (<c>vt:filetime</c>).</summary>
    public DocumentCustomProperty(string name, DateTime value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        Type = DocumentCustomPropertyType.DateTime;
        DateTimeValue = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
    }

    /// <summary>Gets the custom property name.</summary>
    public string Name { get; }

    /// <summary>Gets the custom property variant type.</summary>
    public DocumentCustomPropertyType Type { get; }

    /// <summary>Gets the string value when <see cref="Type"/> is <see cref="DocumentCustomPropertyType.String"/>.</summary>
    public string? StringValue { get; }

    /// <summary>Gets the 32-bit integer value when <see cref="Type"/> is <see cref="DocumentCustomPropertyType.Int32"/>.</summary>
    public int? Int32Value { get; }

    /// <summary>Gets the floating-point value when <see cref="Type"/> is <see cref="DocumentCustomPropertyType.Double"/>.</summary>
    public double? DoubleValue { get; }

    /// <summary>Gets the boolean value when <see cref="Type"/> is <see cref="DocumentCustomPropertyType.Boolean"/>.</summary>
    public bool? BooleanValue { get; }

    /// <summary>Gets the UTC timestamp value when <see cref="Type"/> is <see cref="DocumentCustomPropertyType.DateTime"/>.</summary>
    public DateTime? DateTimeValue { get; }

    /// <summary>Gets the boxed typed property value.</summary>
    public object Value => Type switch
    {
        DocumentCustomPropertyType.String => StringValue!,
        DocumentCustomPropertyType.Int32 => Int32Value!.Value,
        DocumentCustomPropertyType.Double => DoubleValue!.Value,
        DocumentCustomPropertyType.Boolean => BooleanValue!.Value,
        DocumentCustomPropertyType.DateTime => DateTimeValue!.Value,
        _ => throw new InvalidOperationException($"Unsupported custom property type '{Type}'.")
    };

    /// <summary>Creates a string custom file property.</summary>
    public static DocumentCustomProperty FromString(string name, string value) => new(name, value);

    /// <summary>Creates a 32-bit integer custom file property.</summary>
    public static DocumentCustomProperty FromInt32(string name, int value) => new(name, value);

    /// <summary>Creates a floating-point custom file property.</summary>
    public static DocumentCustomProperty FromDouble(string name, double value) => new(name, value);

    /// <summary>Creates a boolean custom file property.</summary>
    public static DocumentCustomProperty FromBoolean(string name, bool value) => new(name, value);

    /// <summary>Creates a UTC timestamp custom file property.</summary>
    public static DocumentCustomProperty FromDateTime(string name, DateTime value) => new(name, value);

    /// <inheritdoc/>
    public bool Equals(DocumentCustomProperty? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || Type != other.Type || !string.Equals(Name, other.Name, StringComparison.Ordinal))
        {
            return false;
        }

        return Type switch
        {
            DocumentCustomPropertyType.String => string.Equals(StringValue, other.StringValue, StringComparison.Ordinal),
            DocumentCustomPropertyType.Int32 => Int32Value == other.Int32Value,
            DocumentCustomPropertyType.Double => DoubleValue.GetValueOrDefault().Equals(other.DoubleValue.GetValueOrDefault()),
            DocumentCustomPropertyType.Boolean => BooleanValue == other.BooleanValue,
            DocumentCustomPropertyType.DateTime => DateTimeValue == other.DateTimeValue,
            _ => false
        };
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is DocumentCustomProperty other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Name, Type, StringValue, Int32Value, DoubleValue, BooleanValue, DateTimeValue);
}

/// <summary>
/// Fluent builder for OPC Core Properties (<c>docProps/core.xml</c>),
/// Extended Application Properties (<c>docProps/app.xml</c>),
/// and Custom File Properties (<c>docProps/custom.xml</c>).
/// </summary>
public sealed class DocumentMetadata
{
    internal static readonly DateTime DefaultTimestamp = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static readonly XNamespace CpNs = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    internal static readonly XNamespace DcNs = "http://purl.org/dc/elements/1.1/";
    internal static readonly XNamespace DctermsNs = "http://purl.org/dc/terms/";
    internal static readonly XNamespace XsiNs = "http://www.w3.org/2001/XMLSchema-instance";
    internal static readonly XNamespace EpNs = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    internal static readonly XNamespace VtNs = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    internal static readonly XName CpCoreProperties = CpNs + "coreProperties";
    internal static readonly XName DcTitle = DcNs + "title";
    internal static readonly XName DcSubject = DcNs + "subject";
    internal static readonly XName DcCreator = DcNs + "creator";
    internal static readonly XName CpKeywords = CpNs + "keywords";
    internal static readonly XName DcDescription = DcNs + "description";
    internal static readonly XName CpLastModifiedBy = CpNs + "lastModifiedBy";
    internal static readonly XName CpCategory = CpNs + "category";
    internal static readonly XName CpRevision = CpNs + "revision";
    internal static readonly XName CpLastPrinted = CpNs + "lastPrinted";
    internal static readonly XName CpContentStatus = CpNs + "contentStatus";
    internal static readonly XName CpVersion = CpNs + "version";
    internal static readonly XName DcLanguage = DcNs + "language";
    internal static readonly XName DcIdentifier = DcNs + "identifier";
    internal static readonly XName DctermsCreated = DctermsNs + "created";
    internal static readonly XName DctermsModified = DctermsNs + "modified";
    internal static readonly XName XsiType = XsiNs + "type";

    internal static readonly XName XmlnsCp = XNamespace.Xmlns + "cp";
    internal static readonly XName XmlnsDc = XNamespace.Xmlns + "dc";
    internal static readonly XName XmlnsDcterms = XNamespace.Xmlns + "dcterms";
    internal static readonly XName XmlnsXsi = XNamespace.Xmlns + "xsi";
    internal static readonly XName XmlnsVt = XNamespace.Xmlns + "vt";

    internal static readonly byte[] DefaultCorePropertiesUtf8 =
        "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dcterms:created xsi:type=\"dcterms:W3CDTF\">2026-01-01T00:00:00Z</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">2026-01-01T00:00:00Z</dcterms:modified></cp:coreProperties>"u8.ToArray();

    internal static readonly byte[] DefaultAppPropertiesUtf8 =
        "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><Properties xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\" xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Morion.Document</Application><AppVersion>1.2.0</AppVersion></Properties>"u8.ToArray();

    private List<DocumentCustomProperty>? _customProperties;

    /// <summary>Gets the document title (<c>dc:title</c>).</summary>
    public string? TitleValue { get; private set; }

    /// <summary>Gets the document author (<c>dc:creator</c>).</summary>
    public string? AuthorValue { get; private set; }

    /// <summary>Gets the document subject (<c>dc:subject</c>).</summary>
    public string? SubjectValue { get; private set; }

    /// <summary>Gets the document keywords (<c>cp:keywords</c>).</summary>
    public string? KeywordsValue { get; private set; }

    /// <summary>Gets the document description (<c>dc:description</c>).</summary>
    public string? DescriptionValue { get; private set; }

    /// <summary>Gets the document category (<c>cp:category</c>).</summary>
    public string? CategoryValue { get; private set; }

    /// <summary>Gets the optional last-modified-by user (<c>cp:lastModifiedBy</c>).</summary>
    public string? LastModifiedByValue { get; private set; }

    /// <summary>Gets the optional revision identifier (<c>cp:revision</c>).</summary>
    public string? RevisionValue { get; private set; }

    /// <summary>Gets the optional content status (<c>cp:contentStatus</c>).</summary>
    public string? ContentStatusValue { get; private set; }

    /// <summary>Gets the optional version label (<c>cp:version</c>).</summary>
    public string? VersionValue { get; private set; }

    /// <summary>Gets the optional language tag (<c>dc:language</c>).</summary>
    public string? LanguageValue { get; private set; }

    /// <summary>Gets the optional unique document identifier (<c>dc:identifier</c>).</summary>
    public string? IdentifierValue { get; private set; }

    /// <summary>Gets the optional last-printed UTC timestamp (<c>cp:lastPrinted</c>).</summary>
    public DateTime? LastPrintedUtcValue { get; private set; }

    /// <summary>Gets the creation UTC timestamp (<c>dcterms:created</c>).</summary>
    public DateTime CreatedUtcValue { get; private set; } = DefaultTimestamp;

    /// <summary>Gets the last-modified UTC timestamp (<c>dcterms:modified</c>).</summary>
    public DateTime ModifiedUtcValue { get; private set; } = DefaultTimestamp;

    /// <summary>Gets or sets the extended application name (<c>docProps/app.xml</c> <c>Application</c>).</summary>
    public string? Application { get; set; }

    /// <summary>Gets or sets the extended application version (<c>docProps/app.xml</c> <c>AppVersion</c>).</summary>
    public string? AppVersion { get; set; }

    /// <summary>Gets or sets the organization or company name (<c>docProps/app.xml</c> <c>Company</c>).</summary>
    public string? Company { get; set; }

    /// <summary>Gets or sets the manager name (<c>docProps/app.xml</c> <c>Manager</c>).</summary>
    public string? Manager { get; set; }

    /// <summary>Gets or sets the attached template name (<c>docProps/app.xml</c> <c>Template</c>).</summary>
    public string? Template { get; set; }

    /// <summary>Gets or sets the base URI for relative hyperlinks (<c>docProps/app.xml</c> <c>HyperlinkBase</c>).</summary>
    public string? HyperlinkBase { get; set; }

    /// <summary>Gets or sets the document security bitmask (<c>docProps/app.xml</c> <c>DocSecurity</c>).</summary>
    public int? DocSecurity { get; set; }

    /// <summary>Gets the optional list of typed custom file properties (<c>docProps/custom.xml</c>).</summary>
    public IReadOnlyList<DocumentCustomProperty> CustomProperties =>
        _customProperties is null ? Array.Empty<DocumentCustomProperty>() : _customProperties;

    internal bool HasExplicitCreatedUtc { get; private set; }
    internal bool HasExplicitModifiedUtc { get; private set; }

    internal bool HasExtendedAppProperties =>
        !string.IsNullOrEmpty(Application) ||
        !string.IsNullOrEmpty(AppVersion) ||
        !string.IsNullOrEmpty(Company) ||
        !string.IsNullOrEmpty(Manager) ||
        !string.IsNullOrEmpty(Template) ||
        !string.IsNullOrEmpty(HyperlinkBase) ||
        DocSecurity.HasValue;

    internal bool IsDefault =>
        CreatedUtcValue == DefaultTimestamp &&
        ModifiedUtcValue == DefaultTimestamp &&
        string.IsNullOrEmpty(TitleValue) &&
        string.IsNullOrEmpty(SubjectValue) &&
        string.IsNullOrEmpty(AuthorValue) &&
        string.IsNullOrEmpty(KeywordsValue) &&
        string.IsNullOrEmpty(DescriptionValue) &&
        string.IsNullOrEmpty(CategoryValue) &&
        string.IsNullOrEmpty(LastModifiedByValue) &&
        string.IsNullOrEmpty(RevisionValue) &&
        string.IsNullOrEmpty(ContentStatusValue) &&
        string.IsNullOrEmpty(VersionValue) &&
        string.IsNullOrEmpty(LanguageValue) &&
        string.IsNullOrEmpty(IdentifierValue) &&
        !LastPrintedUtcValue.HasValue;

    /// <summary>Sets the document title (<c>dc:title</c>).</summary>
    public DocumentMetadata Title(string? title) { TitleValue = title; return this; }

    /// <summary>Sets the document author (<c>dc:creator</c>).</summary>
    public DocumentMetadata Author(string? author) { AuthorValue = author; return this; }

    /// <summary>Sets the document subject (<c>dc:subject</c>).</summary>
    public DocumentMetadata Subject(string? subject) { SubjectValue = subject; return this; }

    /// <summary>Sets the document keywords (<c>cp:keywords</c>).</summary>
    public DocumentMetadata Keywords(string? keywords) { KeywordsValue = keywords; return this; }

    /// <summary>Sets the document description (<c>dc:description</c>).</summary>
    public DocumentMetadata Description(string? description) { DescriptionValue = description; return this; }

    /// <summary>Sets the document category (<c>cp:category</c>).</summary>
    public DocumentMetadata Category(string? category) { CategoryValue = category; return this; }

    /// <summary>Sets the last-modified-by user (<c>cp:lastModifiedBy</c>).</summary>
    public DocumentMetadata LastModifiedBy(string? lastModifiedBy) { LastModifiedByValue = lastModifiedBy; return this; }

    /// <summary>Sets the revision identifier (<c>cp:revision</c>).</summary>
    public DocumentMetadata Revision(string? revision) { RevisionValue = revision; return this; }

    /// <summary>Sets the content status (<c>cp:contentStatus</c>).</summary>
    public DocumentMetadata ContentStatus(string? contentStatus) { ContentStatusValue = contentStatus; return this; }

    /// <summary>Sets the version label (<c>cp:version</c>).</summary>
    public DocumentMetadata Version(string? version) { VersionValue = version; return this; }

    /// <summary>Sets the language tag (<c>dc:language</c>).</summary>
    public DocumentMetadata Language(string? language) { LanguageValue = language; return this; }

    /// <summary>Sets the unique document identifier (<c>dc:identifier</c>).</summary>
    public DocumentMetadata Identifier(string? identifier) { IdentifierValue = identifier; return this; }

    /// <summary>Sets the last-printed UTC timestamp (<c>cp:lastPrinted</c>).</summary>
    public DocumentMetadata LastPrintedUtc(DateTime utc)
    {
        LastPrintedUtcValue = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
        return this;
    }

    /// <summary>Sets the creation UTC timestamp (<c>dcterms:created</c>).</summary>
    public DocumentMetadata CreatedUtc(DateTime utc)
    {
        CreatedUtcValue = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
        HasExplicitCreatedUtc = true;
        return this;
    }

    /// <summary>Sets the last-modified UTC timestamp (<c>dcterms:modified</c>).</summary>
    public DocumentMetadata ModifiedUtc(DateTime utc)
    {
        ModifiedUtcValue = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
        HasExplicitModifiedUtc = true;
        return this;
    }

    /// <summary>Sets the extended application name (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithApplication(string? application) { Application = application; return this; }

    /// <summary>Sets the extended application version (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithAppVersion(string? appVersion) { AppVersion = appVersion; return this; }

    /// <summary>Sets the company name (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithCompany(string? company) { Company = company; return this; }

    /// <summary>Sets the manager name (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithManager(string? manager) { Manager = manager; return this; }

    /// <summary>Sets the attached template name (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithTemplate(string? template) { Template = template; return this; }

    /// <summary>Sets the hyperlink base URI (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithHyperlinkBase(string? hyperlinkBase) { HyperlinkBase = hyperlinkBase; return this; }

    /// <summary>Sets the document security flags (<c>docProps/app.xml</c>).</summary>
    public DocumentMetadata WithDocSecurity(int? docSecurity) { DocSecurity = docSecurity; return this; }

    /// <summary>Adds or replaces a custom file property by name.</summary>
    public DocumentMetadata AddCustomProperty(DocumentCustomProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        _customProperties ??= new List<DocumentCustomProperty>(4);
        for (int i = 0; i < _customProperties.Count; i++)
        {
            if (string.Equals(_customProperties[i].Name, property.Name, StringComparison.OrdinalIgnoreCase))
            {
                _customProperties[i] = property;
                return this;
            }
        }

        _customProperties.Add(property);
        return this;
    }

    /// <summary>Adds or replaces a string custom file property.</summary>
    public DocumentMetadata AddCustomProperty(string name, string value) =>
        AddCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or replaces an integer custom file property.</summary>
    public DocumentMetadata AddCustomProperty(string name, int value) =>
        AddCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or replaces a floating-point custom file property.</summary>
    public DocumentMetadata AddCustomProperty(string name, double value) =>
        AddCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or replaces a boolean custom file property.</summary>
    public DocumentMetadata AddCustomProperty(string name, bool value) =>
        AddCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or replaces a UTC timestamp custom file property.</summary>
    public DocumentMetadata AddCustomProperty(string name, DateTime value) =>
        AddCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Replaces the custom file properties list with the provided entries.</summary>
    public DocumentMetadata WithCustomProperties(IEnumerable<DocumentCustomProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        _customProperties?.Clear();
        foreach (DocumentCustomProperty prop in properties)
        {
            AddCustomProperty(prop);
        }

        return this;
    }
}
