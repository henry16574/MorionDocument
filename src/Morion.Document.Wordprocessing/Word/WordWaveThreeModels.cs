using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Word;

/// <summary>
/// Represents a Word Building Block / AutoText entry written into <c>word/glossary/document.xml</c> (<c>w:docPart</c>).
/// </summary>
public sealed class WordGlossaryEntry
{
    private readonly List<WordParagraphBuilder> _paragraphs = [];

    /// <summary>Initializes a new <see cref="WordGlossaryEntry"/>.</summary>
    public WordGlossaryEntry(string name, string category = "General", string gallery = "autoTxt")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
        Gallery = string.IsNullOrWhiteSpace(gallery) ? "autoTxt" : gallery.Trim();
    }

    /// <summary>Gets or sets the Building Block entry name (<c>w:docPartPr/w:name/@w:val</c>).</summary>
    public string Name { get; set; }

    /// <summary>Gets or sets the Building Block category name (<c>w:category/w:name/@w:val</c>).</summary>
    public string Category { get; set; }

    /// <summary>Gets or sets the Building Block gallery identifier (<c>w:category/w:gallery/@w:val</c>, e.g., <c>"autoTxt"</c>, <c>"docParts"</c>, <c>"coverPg"</c>).</summary>
    public string Gallery { get; set; }

    /// <summary>Gets or sets an optional entry description (<c>w:docPartPr/w:description/@w:val</c>).</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets an optional explicit GUID for <c>w:docPartPr/w:guid/@w:val</c>.</summary>
    public Guid? EntryGuid { get; set; }

    /// <summary>Gets the ordered paragraphs emitted inside <c>w:docPartBody</c>.</summary>
    public IReadOnlyList<WordParagraphBuilder> Paragraphs => _paragraphs;

    /// <summary>Appends a plain-text paragraph to this glossary entry.</summary>
    public WordGlossaryEntry AddParagraph(string text)
    {
        var p = new WordParagraphBuilder();
        p.AddText(text ?? string.Empty);
        _paragraphs.Add(p);
        return this;
    }

    /// <summary>Appends a configured paragraph to this glossary entry.</summary>
    public WordGlossaryEntry AddParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        _paragraphs.Add(p);
        return this;
    }
}

/// <summary>
/// Represents an offline Office 2021+ Word task written to <c>word/tasks.xml</c> (<c>DocumentTasksPart</c>).
/// </summary>
public sealed class WordDocumentTask
{
    /// <summary>Gets or sets the task identifier GUID string (braced uppercase GUID generated automatically when omitted).</summary>
    public string? TaskId { get; set; }

    /// <summary>Gets or sets the task title (<c>t:SetTitle/@title</c>).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the creator/author display name (<c>t:Attribution/@userName</c>).</summary>
    public string AuthorName { get; set; } = "Morion";

    /// <summary>Gets or sets the creator/author user ID (<c>t:Attribution/@userId</c>).</summary>
    public string AuthorUserId { get; set; } = "morion@local";

    /// <summary>Gets or sets the user provider identifier (default <c>"None"</c>).</summary>
    public string UserProvider { get; set; } = "None";

    /// <summary>Gets or sets the optional assignee display name (<c>t:Assign/@userName</c>).</summary>
    public string? AssigneeName { get; set; }

    /// <summary>Gets or sets the optional assignee user ID (<c>t:Assign/@userId</c>).</summary>
    public string? AssigneeUserId { get; set; }

    /// <summary>Gets or sets the task completion percentage (<c>0..100</c>, emitted via <c>t:Progress/@percentComplete</c>).</summary>
    public int? PercentComplete { get; set; }

    /// <summary>Gets or sets the optional UTC creation timestamp for task history events.</summary>
    public DateTime? CreatedUtc { get; set; }

    /// <summary>Gets or sets the optional UTC scheduled start date (<c>t:Schedule/@startDate</c>).</summary>
    public DateTime? StartDateUtc { get; set; }

    /// <summary>Gets or sets the optional UTC scheduled due date (<c>t:Schedule/@dueDate</c>).</summary>
    public DateTime? DueDateUtc { get; set; }

    /// <summary>Gets or sets the optional comment ID anchoring this task (<c>t:Anchor/t:Comment/@id</c>).</summary>
    public string? CommentAnchorId { get; set; }

    /// <summary>Gets or sets the optional numeric task priority (<c>t:Priority/@value</c>, <c>0..10</c>).</summary>
    public int? Priority { get; set; }
}

/// <summary>
/// Represents an HTML <c>&lt;div&gt;</c> container entry inside <c>word/webSettings.xml</c> (<c>w:divs/w:div</c>).
/// </summary>
public sealed class WordWebDivOptions
{
    /// <summary>Gets or sets the positive integer div identifier (<c>w:div/@w:id</c>).</summary>
    public int Id { get; set; } = 1001;

    /// <summary>Gets or sets the left margin in twips (<c>w:marLeft/@w:val</c>).</summary>
    public int MarginLeftTwips { get; set; }

    /// <summary>Gets or sets the right margin in twips (<c>w:marRight/@w:val</c>).</summary>
    public int MarginRightTwips { get; set; }

    /// <summary>Gets or sets the top margin in twips (<c>w:marTop/@w:val</c>).</summary>
    public int MarginTopTwips { get; set; }

    /// <summary>Gets or sets the bottom margin in twips (<c>w:marBottom/@w:val</c>).</summary>
    public int MarginBottomTwips { get; set; }

    /// <summary>Gets or sets whether this div represents a blockquote (<c>w:blockQuote</c>).</summary>
    public bool BlockQuote { get; set; }

    /// <summary>Gets or sets whether this div represents the document body div (<c>w:bodyDiv</c>).</summary>
    public bool BodyDiv { get; set; }
}

/// <summary>
/// Configuration for <c>word/webSettings.xml</c> (<c>WebSettingsPart</c>).
/// </summary>
public sealed class WordWebSettingsOptions
{
    /// <summary>Gets or sets whether output is optimized for web browsers (<c>w:optimizeForBrowser</c>).</summary>
    public bool OptimizeForBrowser { get; set; } = true;

    /// <summary>Gets or sets whether PNG graphics are allowed when saving as web page (<c>w:allowPNG</c>).</summary>
    public bool AllowPng { get; set; } = true;

    /// <summary>Gets or sets whether VML is relied upon for graphics (<c>w:relyOnVML</c>).</summary>
    public bool? RelyOnVml { get; set; }

    /// <summary>Gets or sets whether saving as a single MHTML file is disabled (<c>w:doNotSaveAsSingleFile</c>).</summary>
    public bool DoNotSaveAsSingleFile { get; set; }

    /// <summary>Gets or sets whether CSS reliance is disabled (<c>w:doNotRelyOnCSS</c>).</summary>
    public bool DoNotRelyOnCss { get; set; }

    /// <summary>Gets or sets whether supporting files should not be organized in a folder (<c>w:doNotOrganizeInFolder</c>).</summary>
    public bool DoNotOrganizeInFolder { get; set; }

    /// <summary>Gets or sets whether long file names should be avoided (<c>w:doNotUseLongFileNames</c>).</summary>
    public bool DoNotUseLongFileNames { get; set; }

    /// <summary>Gets or sets the character encoding name (<c>w:encoding/@w:val</c>, e.g., <c>"utf-8"</c>).</summary>
    public string? Encoding { get; set; }

    /// <summary>Gets or sets the target pixels-per-inch resolution (<c>w:pixelsPerInch/@w:val</c>, e.g., <c>96</c>).</summary>
    public int? PixelsPerInch { get; set; }

    /// <summary>Gets the optional list of <c>w:divs/w:div</c> web container definitions.</summary>
    public List<WordWebDivOptions> Divs { get; } = [];

    /// <summary>Adds a <c>w:div</c> element to <see cref="Divs"/>.</summary>
    public WordWebSettingsOptions AddDiv(
        int id,
        int marginLeftTwips = 0,
        int marginRightTwips = 0,
        int marginTopTwips = 0,
        int marginBottomTwips = 0,
        bool blockQuote = false,
        bool bodyDiv = false)
    {
        Divs.Add(new WordWebDivOptions
        {
            Id = id,
            MarginLeftTwips = marginLeftTwips,
            MarginRightTwips = marginRightTwips,
            MarginTopTwips = marginTopTwips,
            MarginBottomTwips = marginBottomTwips,
            BlockQuote = blockQuote,
            BodyDiv = bodyDiv
        });
        return this;
    }
}

/// <summary>
/// Represents a single recipient inclusion/exclusion record written to <c>word/recipientData.xml</c> (<c>w:recipientData</c>).
/// </summary>
public sealed class WordMailMergeRecipient
{
    /// <summary>Initializes a new <see cref="WordMailMergeRecipient"/> from raw unique tag bytes.</summary>
    public WordMailMergeRecipient(byte[] uniqueTagBytes, int columnIndex = 0, bool active = true)
    {
        ArgumentNullException.ThrowIfNull(uniqueTagBytes);
        if (uniqueTagBytes.Length == 0)
        {
            throw new ArgumentException("Recipient unique tag bytes cannot be empty.", nameof(uniqueTagBytes));
        }

        if (columnIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(columnIndex), columnIndex, "Column index must be non-negative.");
        }

        UniqueTagBytes = (byte[])uniqueTagBytes.Clone();
        ColumnIndex = columnIndex;
        Active = active;
    }

    /// <summary>Initializes a new <see cref="WordMailMergeRecipient"/> from a UTF-8 unique tag string.</summary>
    public WordMailMergeRecipient(string uniqueTag, int columnIndex = 0, bool active = true)
        : this(Encoding.UTF8.GetBytes(string.IsNullOrEmpty(uniqueTag)
            ? throw new ArgumentException("Recipient unique tag cannot be null or empty.", nameof(uniqueTag))
            : uniqueTag), columnIndex, active)
    {
    }

    /// <summary>Gets whether this recipient record is active for mail merge (<c>w:active/@w:val</c>).</summary>
    public bool Active { get; }

    /// <summary>Gets the zero-based key column index (<c>w:column/@w:val</c>).</summary>
    public int ColumnIndex { get; }

    /// <summary>Gets the raw binary unique tag encoded as Base64 in <c>w:uniqueTag/@w:val</c>.</summary>
    public byte[] UniqueTagBytes { get; }
}

/// <summary>
/// Font style weight/slope slot for Word embedded fonts (<c>w:embedRegular</c>, <c>w:embedBold</c>, <c>w:embedItalic</c>, <c>w:embedBoldItalic</c>).
/// </summary>
public enum WordEmbeddedFontVariant
{
    /// <summary>Regular face (<c>w:embedRegular</c>).</summary>
    Regular = 0,

    /// <summary>Bold face (<c>w:embedBold</c>).</summary>
    Bold = 1,

    /// <summary>Italic face (<c>w:embedItalic</c>).</summary>
    Italic = 2,

    /// <summary>Bold italic face (<c>w:embedBoldItalic</c>).</summary>
    BoldItalic = 3
}

/// <summary>
/// Represents an embedded TrueType/OpenType font to obfuscate and store as a <c>FontPart</c> (<c>word/fonts/fontN.odttf</c>).
/// </summary>
public sealed class WordEmbeddedFontEntry
{
    /// <summary>Initializes a new <see cref="WordEmbeddedFontEntry"/>.</summary>
    public WordEmbeddedFontEntry(
        string fontName,
        byte[] fontBytes,
        WordEmbeddedFontVariant variant = WordEmbeddedFontVariant.Regular,
        Guid? fontKey = null,
        bool subsetted = false,
        string charsetHex = "00",
        string family = "swiss",
        string pitch = "variable")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontName);
        ArgumentNullException.ThrowIfNull(fontBytes);
        if (fontBytes.Length == 0)
        {
            throw new ArgumentException("Embedded font bytes cannot be empty.", nameof(fontBytes));
        }

        if (!Enum.IsDefined(variant))
        {
            throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unsupported embedded font variant.");
        }

        FontName = fontName.Trim();
        FontBytes = (byte[])fontBytes.Clone();
        Variant = variant;
        FontKey = fontKey ?? Guid.NewGuid();
        Subsetted = subsetted;
        CharsetHex = string.IsNullOrWhiteSpace(charsetHex) ? "00" : charsetHex.Trim();
        Family = string.IsNullOrWhiteSpace(family) ? "swiss" : family.Trim();
        Pitch = string.IsNullOrWhiteSpace(pitch) ? "variable" : pitch.Trim();
    }

    /// <summary>Gets the font family name (<c>w:font/@w:name</c>).</summary>
    public string FontName { get; }

    /// <summary>Gets the un-obfuscated raw TrueType/OpenType font bytes.</summary>
    public byte[] FontBytes { get; }

    /// <summary>Gets the face variant slot (<c>Regular</c>, <c>Bold</c>, <c>Italic</c>, or <c>BoldItalic</c>).</summary>
    public WordEmbeddedFontVariant Variant { get; }

    /// <summary>Gets the GUID key used for ECMA-376 Part 2 §14.2.7 XOR obfuscation (<c>w:fontKey</c>).</summary>
    public Guid FontKey { get; }

    /// <summary>Gets whether the embedded font is subsetted (<c>w:subsetted="1"</c>).</summary>
    public bool Subsetted { get; }

    /// <summary>Gets the two-hex-digit charset code (<c>w:charset/@w:val</c>).</summary>
    public string CharsetHex { get; }

    /// <summary>Gets the font family category (<c>w:family/@w:val</c>).</summary>
    public string Family { get; }

    /// <summary>Gets the font pitch (<c>w:pitch/@w:val</c>).</summary>
    public string Pitch { get; }
}

/// <summary>
/// Pure-BCL implementation of ECMA-376 Part 2 §14.2.7 (<c>.odttf</c>) embedded font XOR GUID obfuscation and de-obfuscation.
/// </summary>
public static class WordFontObfuscator
{
    private const int ObfuscationHeaderLength = 32;
    private const int KeyLength = 16;

    /// <summary>
    /// Obfuscates (or symmetrically de-obfuscates) font bytes in place on the first 32 bytes using the reversed big-endian
    /// byte representation of <paramref name="fontKey"/> XORed twice across bytes <c>0..15</c> and <c>16..31</c>.
    /// </summary>
    public static void TransformInPlace(Span<byte> fontBytes, Guid fontKey)
    {
        if (fontBytes.IsEmpty)
        {
            return;
        }

        Span<byte> key = stackalloc byte[KeyLength];
        fontKey.TryWriteBytes(key, bigEndian: true, out _);
        key.Reverse();

        int count = Math.Min(ObfuscationHeaderLength, fontBytes.Length);
        for (int i = 0; i < count; i++)
        {
            fontBytes[i] ^= key[i & 15];
        }
    }

    /// <summary>
    /// Returns a newly allocated obfuscated copy of <paramref name="rawFontBytes"/> using <paramref name="fontKey"/>.
    /// </summary>
    public static byte[] Obfuscate(ReadOnlySpan<byte> rawFontBytes, Guid fontKey)
    {
        byte[] result = GC.AllocateUninitializedArray<byte>(rawFontBytes.Length);
        rawFontBytes.CopyTo(result);
        TransformInPlace(result, fontKey);
        return result;
    }

    /// <summary>
    /// Returns a newly allocated de-obfuscated copy of <paramref name="obfuscatedFontBytes"/> using <paramref name="fontKey"/>.
    /// </summary>
    public static byte[] Deobfuscate(ReadOnlySpan<byte> obfuscatedFontBytes, Guid fontKey) =>
        Obfuscate(obfuscatedFontBytes, fontKey);

    /// <summary>
    /// Formats a <see cref="Guid"/> as an uppercase braced OOXML <c>w:fontKey</c> value (<c>{XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}</c>).
    /// </summary>
    public static string FormatFontKey(Guid fontKey) =>
        fontKey.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant();
}

/// <summary>
/// Represents a single custom property attribute (<c>w:attr</c>) inside <c>w:smartTagPr</c>.
/// </summary>
/// <param name="Name">Attribute name (<c>w:attr/@w:name</c>).</param>
/// <param name="Value">Attribute value (<c>w:attr/@w:val</c>).</param>
/// <param name="Uri">Optional namespace URI (<c>w:attr/@w:uri</c>).</param>
public sealed record WordSmartTagProperty(string Name, string Value, string? Uri = null);

/// <summary>
/// Definition of an inline Word Smart Tag (<c>w:smartTag</c> with <c>w:smartTagPr/w:attr</c>).
/// </summary>
public sealed class WordSmartTagDefinition
{
    private readonly List<WordSmartTagProperty> _attributes = [];

    /// <summary>Initializes a new <see cref="WordSmartTagDefinition"/>.</summary>
    public WordSmartTagDefinition(string uri, string element, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(element);
        ArgumentNullException.ThrowIfNull(text);
        Uri = uri.Trim();
        Element = element.Trim();
        Text = text;
    }

    /// <summary>Gets the Smart Tag namespace URI (<c>w:smartTag/@w:uri</c>).</summary>
    public string Uri { get; }

    /// <summary>Gets the Smart Tag element name (<c>w:smartTag/@w:element</c>).</summary>
    public string Element { get; }

    /// <summary>Gets the visible run text wrapped by the Smart Tag.</summary>
    public string Text { get; }

    /// <summary>Gets the property attributes emitted inside <c>w:smartTagPr</c>.</summary>
    public IReadOnlyList<WordSmartTagProperty> Attributes => _attributes;

    /// <summary>Adds a <c>w:attr</c> entry to <c>w:smartTagPr</c>.</summary>
    public WordSmartTagDefinition AddAttribute(string name, string value, string? uri = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        _attributes.Add(new WordSmartTagProperty(name.Trim(), value, uri));
        return this;
    }
}

/// <summary>
/// Represents Microsoft Word Cover Page Properties Custom XML (<c>http://schemas.microsoft.com/office/2006/coverPageProps</c>).
/// </summary>
public sealed class WordCoverPageProperties
{
    /// <summary>Gets or sets the cover page publish date (<c>PublishDate</c>).</summary>
    public string? PublishDate { get; set; }

    /// <summary>Gets or sets the cover page document abstract (<c>Abstract</c>).</summary>
    public string? Abstract { get; set; }

    /// <summary>Gets or sets the company address (<c>CompanyAddress</c>).</summary>
    public string? CompanyAddress { get; set; }

    /// <summary>Gets or sets the company phone number (<c>CompanyPhone</c>).</summary>
    public string? CompanyPhone { get; set; }

    /// <summary>Gets or sets the company fax number (<c>CompanyFax</c>).</summary>
    public string? CompanyFax { get; set; }

    /// <summary>Gets or sets the company email address (<c>CompanyEmail</c>).</summary>
    public string? CompanyEmail { get; set; }

    internal bool HasAnyValue =>
        !string.IsNullOrEmpty(PublishDate) ||
        !string.IsNullOrEmpty(Abstract) ||
        !string.IsNullOrEmpty(CompanyAddress) ||
        !string.IsNullOrEmpty(CompanyPhone) ||
        !string.IsNullOrEmpty(CompanyFax) ||
        !string.IsNullOrEmpty(CompanyEmail);
}

/// <summary>
/// Line numbering restart mode for <c>w:sectPr/w:lnNumType/@w:restart</c>.
/// </summary>
public enum WordLineNumberRestart
{
    /// <summary>Restart numbering on each new page (<c>newPage</c>).</summary>
    NewPage = 0,

    /// <summary>Restart numbering on each new section (<c>newSection</c>).</summary>
    NewSection = 1,

    /// <summary>Continuous line numbering across sections (<c>continuous</c>).</summary>
    Continuous = 2
}

/// <summary>
/// Configures section line numbering (<c>w:sectPr/w:lnNumType</c>).
/// </summary>
public sealed class WordLineNumberingOptions
{
    /// <summary>Gets or sets the line number increment (<c>w:countBy</c>, default <c>1</c>).</summary>
    public int CountBy { get; set; } = 1;

    /// <summary>Gets or sets the starting line number (<c>w:start</c>, default <c>1</c>).</summary>
    public int Start { get; set; } = 1;

    /// <summary>Gets or sets the optional distance between text and line numbers in twips (<c>w:distance</c>).</summary>
    public int? DistanceTwips { get; set; }

    /// <summary>Gets or sets the line numbering restart behavior (<c>w:restart</c>).</summary>
    public WordLineNumberRestart Restart { get; set; } = WordLineNumberRestart.NewPage;

    internal WordLineNumberingOptions Clone() => new()
    {
        CountBy = CountBy,
        Start = Start,
        DistanceTwips = DistanceTwips,
        Restart = Restart
    };
}

/// <summary>
/// Configures printer paper tray selections for a section (<c>w:sectPr/w:paperSrc</c>).
/// </summary>
public sealed class WordPaperSourceOptions
{
    /// <summary>Gets or sets the printer tray code for the first page of the section (<c>w:first</c>).</summary>
    public int? FirstPageTray { get; set; }

    /// <summary>Gets or sets the printer tray code for subsequent pages of the section (<c>w:other</c>).</summary>
    public int? OtherPagesTray { get; set; }

    internal WordPaperSourceOptions Clone() => new()
    {
        FirstPageTray = FirstPageTray,
        OtherPagesTray = OtherPagesTray
    };
}

/// <summary>
/// Document viewing mode values for <c>w:settings/w:view/@w:val</c>.
/// </summary>
public enum WordDocumentViewKind
{
    /// <summary>Default / unspecified view (<c>none</c>).</summary>
    None = 0,

    /// <summary>Print layout view (<c>print</c>).</summary>
    Print = 1,

    /// <summary>Outline view (<c>outline</c>).</summary>
    Outline = 2,

    /// <summary>Master document view (<c>masterPages</c>).</summary>
    MasterPages = 3,

    /// <summary>Draft / normal view (<c>normal</c>).</summary>
    Normal = 4,

    /// <summary>Web layout view (<c>web</c>).</summary>
    Web = 5
}

/// <summary>
/// Preset zoom modes for <c>w:settings/w:zoom/@w:val</c>.
/// </summary>
public enum WordZoomPreset
{
    /// <summary>No preset zoom (<c>none</c>).</summary>
    None = 0,

    /// <summary>Display one full page (<c>fullPage</c>).</summary>
    FullPage = 1,

    /// <summary>Fit page width (<c>bestFit</c>).</summary>
    BestFit = 2,

    /// <summary>Fit text width (<c>textFit</c>).</summary>
    TextFit = 3
}

/// <summary>
/// Proofing completion state for <c>w:settings/w:proofState</c>.
/// </summary>
public enum WordProofingState
{
    /// <summary>Proofing is clean/complete (<c>clean</c>).</summary>
    Clean = 0,

    /// <summary>Proofing is dirty/incomplete (<c>dirty</c>).</summary>
    Dirty = 1
}

/// <summary>
/// East Asian character-level whitespace compression mode (<c>w:settings/w:characterSpacingControl/@w:val</c>).
/// </summary>
public enum WordCharacterSpacingControl
{
    /// <summary>Do not compress any characters (<c>doNotCompress</c>).</summary>
    DoNotCompress = 0,

    /// <summary>Compress punctuation whitespace (<c>compressPunctuation</c>).</summary>
    CompressPunctuation = 1,

    /// <summary>Compress punctuation and Japanese kana whitespace (<c>compressPunctuationAndJapaneseKana</c>).</summary>
    CompressPunctuationAndJapaneseKana = 2
}

/// <summary>
/// Configures write-reservation protection (<c>w:settings/w:writeProtection</c>) with optional SHA-512 Agile password hashing.
/// </summary>
public sealed class WordWriteProtectionOptions
{
    /// <summary>Gets or sets whether read-only opening is recommended (<c>w:recommended="1"</c>).</summary>
    public bool Recommended { get; set; } = true;

    /// <summary>Gets or sets the optional cleartext write-protection password hashed via <see cref="OoxmlProtectionCrypto"/>.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the hash iteration spin count (default <c>100000</c>).</summary>
    public int SpinCount { get; set; } = OoxmlProtectionCrypto.DefaultSpinCount;

    /// <summary>Gets or sets an optional explicit salt byte array.</summary>
    public byte[]? Salt { get; set; }

    /// <summary>Gets or sets the hash algorithm name (default <c>"SHA-512"</c>).</summary>
    public string AlgorithmName { get; set; } = OoxmlProtectionCrypto.DefaultAlgorithmName;
}

/// <summary>
/// Represents a single <c>w:compat/w:compatSetting</c> entry in <c>word/settings.xml</c>.
/// </summary>
/// <param name="Name">Setting name (<c>w:name</c>, e.g., <c>"compatibilityMode"</c>).</param>
/// <param name="Uri">Setting namespace URI (<c>w:uri</c>, e.g., <c>"http://schemas.microsoft.com/office/word"</c>).</param>
/// <param name="Value">Setting value (<c>w:val</c>, e.g., <c>"15"</c>).</param>
public sealed record WordCompatibilitySetting(string Name, string Uri, string Value);

/// <summary>
/// Comprehensive document settings written to <c>word/settings.xml</c>.
/// </summary>
public sealed class WordDocumentSettingsOptions
{
    /// <summary>Gets or sets optional write-reservation protection (<c>w:writeProtection</c>).</summary>
    public WordWriteProtectionOptions? WriteProtection { get; set; }

    /// <summary>Gets or sets the document view mode (<c>w:view</c>).</summary>
    public WordDocumentViewKind? View { get; set; }

    /// <summary>Gets or sets the zoom magnification percentage (<c>w:zoom/@w:percent</c>, e.g., <c>100</c>).</summary>
    public int? ZoomPercent { get; set; }

    /// <summary>Gets or sets the preset zoom mode (<c>w:zoom/@w:val</c>).</summary>
    public WordZoomPreset? ZoomPreset { get; set; }

    /// <summary>Gets or sets whether change tracking is enabled (<c>w:trackRevisions</c>).</summary>
    public bool TrackRevisions { get; set; }

    /// <summary>Gets or sets the default tab stop interval in points (<c>w:defaultTabStop</c>).</summary>
    public double? DefaultTabStopPt
    {
        get;
        set
        {
            if (value.HasValue && (!double.IsFinite(value.Value) || value.Value < 0.0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Default tab stop must be a non-negative finite number.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets the hyphenation zone width in points (<c>w:hyphenationZone</c>).</summary>
    public double? HyphenationZonePt
    {
        get;
        set
        {
            if (value.HasValue && (!double.IsFinite(value.Value) || value.Value < 0.0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Hyphenation zone must be a non-negative finite number.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets the East Asian character spacing control mode (<c>w:characterSpacingControl</c>).</summary>
    public WordCharacterSpacingControl? CharacterSpacingControl { get; set; }

    /// <summary>Gets or sets whether book fold printing is enabled (<c>w:bookFoldPrinting</c>).</summary>
    public bool BookFoldPrinting { get; set; }

    /// <summary>Gets or sets whether facing-page mirrored margins are enabled (<c>w:mirrorMargins</c>).</summary>
    public bool MirrorMargins { get; set; }

    /// <summary>Gets or sets whether fields are updated automatically on open (<c>w:updateFields</c>).</summary>
    public bool? UpdateFields { get; set; }

    /// <summary>Gets or sets the radix/decimal separator symbol (<c>w:decimalSymbol/@w:val</c>).</summary>
    public string? DecimalSymbol { get; set; }

    /// <summary>Gets or sets the list argument separator character (<c>w:listSeparator/@w:val</c>).</summary>
    public string? ListSeparator { get; set; }

    /// <summary>Gets or sets the spelling check completion state (<c>w:proofState/@w:spelling</c>).</summary>
    public WordProofingState? SpellingProofState { get; set; }

    /// <summary>Gets or sets the grammar check completion state (<c>w:proofState/@w:grammar</c>).</summary>
    public WordProofingState? GrammarProofState { get; set; }

    /// <summary>Gets or sets whether TrueType fonts are marked as embedded (<c>w:embedTrueTypeFonts</c>).</summary>
    public bool EmbedTrueTypeFonts { get; set; }

    /// <summary>Gets or sets whether embedded fonts should be saved as subsets (<c>w:saveSubsetFonts</c>).</summary>
    public bool SaveSubsetFonts { get; set; }

    /// <summary>Gets custom compatibility settings emitted under <c>w:compat/w:compatSetting</c>.</summary>
    public List<WordCompatibilitySetting> CompatibilitySettings { get; } = [];

    /// <summary>Gets document variables emitted under <c>w:docVars/w:docVar</c>.</summary>
    public Dictionary<string, string> DocumentVariables { get; } = new(StringComparer.Ordinal);

    /// <summary>Adds a <c>w:compatSetting</c> entry.</summary>
    public WordDocumentSettingsOptions AddCompatibilitySetting(
        string name,
        string value,
        string uri = "http://schemas.microsoft.com/office/word")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentNullException.ThrowIfNull(value);
        CompatibilitySettings.Add(new WordCompatibilitySetting(name.Trim(), uri.Trim(), value));
        return this;
    }

    /// <summary>Adds or updates a <c>w:docVar</c> entry.</summary>
    public WordDocumentSettingsOptions SetDocumentVariable(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        DocumentVariables[name.Trim()] = value;
        return this;
    }

    internal bool HasAnySetting =>
        WriteProtection is not null ||
        View.HasValue ||
        ZoomPercent.HasValue ||
        ZoomPreset.HasValue ||
        TrackRevisions ||
        DefaultTabStopPt.HasValue ||
        HyphenationZonePt.HasValue ||
        CharacterSpacingControl.HasValue ||
        BookFoldPrinting ||
        MirrorMargins ||
        UpdateFields.HasValue ||
        !string.IsNullOrEmpty(DecimalSymbol) ||
        !string.IsNullOrEmpty(ListSeparator) ||
        SpellingProofState.HasValue ||
        GrammarProofState.HasValue ||
        EmbedTrueTypeFonts ||
        SaveSubsetFonts ||
        CompatibilitySettings.Count > 0 ||
        DocumentVariables.Count > 0;
}

/// <summary>
/// Vertical alignment of characters on a line inside a paragraph (<c>w:pPr/w:textAlignment/@w:val</c>).
/// </summary>
public enum WordParagraphVerticalTextAlignment
{
    /// <summary>Top of line (<c>top</c>).</summary>
    Top = 0,

    /// <summary>Center of line (<c>center</c>).</summary>
    Center = 1,

    /// <summary>Font baseline (<c>baseline</c>).</summary>
    Baseline = 2,

    /// <summary>Bottom of line (<c>bottom</c>).</summary>
    Bottom = 3,

    /// <summary>Automatic alignment (<c>auto</c>).</summary>
    Auto = 4
}

/// <summary>
/// East Asian emphasis mark style for runs (<c>w:rPr/w:em/@w:val</c>).
/// </summary>
public enum WordEmphasisMark
{
    /// <summary>No emphasis mark (<c>none</c>).</summary>
    None = 0,

    /// <summary>Dot above (<c>dot</c>).</summary>
    Dot = 1,

    /// <summary>Comma above (<c>comma</c>).</summary>
    Comma = 2,

    /// <summary>Hollow circle above (<c>circle</c>).</summary>
    Circle = 3,

    /// <summary>Dot below (<c>underDot</c>).</summary>
    UnderDot = 4
}

/// <summary>
/// Text flow direction inside a Word table cell (<c>w:tcPr/w:textDirection/@w:val</c>).
/// </summary>
public enum WordTableCellTextDirection
{
    /// <summary>Horizontal left-to-right, top-to-bottom (<c>lrTb</c>).</summary>
    LeftToRightTopToBottom = 0,

    /// <summary>Vertical top-to-bottom, right-to-left (<c>tbRl</c>).</summary>
    TopToBottomRightToLeft = 1,

    /// <summary>Vertical bottom-to-top, left-to-right (<c>btLr</c>).</summary>
    BottomToTopLeftToRight = 2,

    /// <summary>Horizontal left-to-right rotated (<c>lrTbV</c>).</summary>
    LeftToRightTopToBottomRotated = 3,

    /// <summary>Vertical top-to-bottom right-to-left rotated (<c>tbRlV</c>).</summary>
    TopToBottomRightToLeftRotated = 4,

    /// <summary>Vertical top-to-bottom left-to-right rotated (<c>tbLrV</c>).</summary>
    TopToBottomLeftToRightRotated = 5
}

internal sealed record WordSmartArtBlock(
    SmartArtDiagramModel Diagram,
    double WidthInches,
    double HeightInches,
    TextAlignment Alignment,
    string? Caption) : WordBlock;

internal sealed record WordExtendedChartBlock(
    ExtendedChartModel Chart,
    double WidthInches,
    double HeightInches,
    TextAlignment Alignment,
    string? Caption) : WordBlock;
