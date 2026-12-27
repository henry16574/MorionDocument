using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Word;

/// <summary>
/// Identifies the variant of a Word section header or footer (<c>w:headerReference</c> / <c>w:footerReference</c>).
/// </summary>
public enum WordHeaderFooterType
{
    /// <summary>Default (odd/all pages) header or footer (<c>w:type="default"</c>).</summary>
    Default = 0,

    /// <summary>First-page header or footer (<c>w:type="first"</c>; enables <c>w:titlePg</c>).</summary>
    First = 1,

    /// <summary>Even-page header or footer (<c>w:type="even"</c>; enables <c>w:evenAndOddHeaders</c>).</summary>
    Even = 2
}

/// <summary>
/// Identifies the type of a Word Structured Document Tag content control (<c>w:sdt</c>).
/// </summary>
public enum WordContentControlKind
{
    /// <summary>Plain text content control (<c>w:text</c>).</summary>
    PlainText = 0,

    /// <summary>Rich text content control (<c>w:richText</c>).</summary>
    RichText = 1,

    /// <summary>Drop-down list content control (<c>w:dropDownList</c>).</summary>
    DropDownList = 2,

    /// <summary>Combo box content control (<c>w:comboBox</c>).</summary>
    ComboBox = 3,

    /// <summary>Date picker content control (<c>w:date</c>).</summary>
    DatePicker = 4,

    /// <summary>Office 2010+ checkbox content control (<c>w14:checkbox</c>).</summary>
    CheckBox = 5,

    /// <summary>Picture content control (<c>w:picture</c>).</summary>
    Picture = 6,

    /// <summary>Office 2013+ repeating section content control (<c>w15:repeatingSection</c>).</summary>
    RepeatingSection = 7
}

/// <summary>
/// Controls deletion and content editing locks on a Word content control (<c>w:sdtPr/w:lock</c>).
/// </summary>
public enum WordContentControlLock
{
    /// <summary>No locking is applied.</summary>
    Unlocked = 0,

    /// <summary>The content control cannot be deleted, but its contents can be edited (<c>sdtLocked</c>).</summary>
    SdtLocked = 1,

    /// <summary>The contents cannot be edited, but the control can be deleted (<c>contentLocked</c>).</summary>
    ContentLocked = 2,

    /// <summary>Neither the control nor its contents can be deleted or edited (<c>sdtContentLocked</c>).</summary>
    SdtContentLocked = 3
}

/// <summary>
/// Represents a display/value option inside a <c>w:dropDownList</c> or <c>w:comboBox</c> content control.
/// </summary>
/// <param name="DisplayText">Visible text shown in the list.</param>
/// <param name="Value">Underlying value stored for the list item.</param>
public sealed record WordContentControlListItem(string DisplayText, string Value);

/// <summary>
/// Model describing a Word Structured Document Tag content control (<c>w:sdt</c>) with optional Custom XML data binding.
/// </summary>
public sealed class WordContentControlModel
{
    /// <summary>Gets or sets the content control kind.</summary>
    public WordContentControlKind Kind { get; set; } = WordContentControlKind.PlainText;

    /// <summary>Gets or sets the programmatic tag (<c>w:tag/@w:val</c>).</summary>
    public string? Tag { get; set; }

    /// <summary>Gets or sets the user-friendly display alias/title (<c>w:alias/@w:val</c>).</summary>
    public string? Alias { get; set; }

    /// <summary>Gets or sets the optional explicit numeric identifier (<c>w:id/@w:val</c>).</summary>
    public int? Id { get; set; }

    /// <summary>Gets or sets the locking mode (<c>w:lock/@w:val</c>).</summary>
    public WordContentControlLock Lock { get; set; } = WordContentControlLock.Unlocked;

    /// <summary>Gets or sets the visible text value (or selected item value).</summary>
    public string TextValue { get; set; } = string.Empty;

    /// <summary>Gets or sets whether a <see cref="WordContentControlKind.PlainText"/> control allows line breaks (<c>w:multiLine="1"</c>).</summary>
    public bool AllowMultiLine { get; set; }

    /// <summary>Gets or sets the checked state for <see cref="WordContentControlKind.CheckBox"/> controls.</summary>
    public bool Checked { get; set; }

    /// <summary>Gets or sets the 4-digit hex Unicode code point for the checked glyph (default <c>"2612"</c>).</summary>
    public string CheckedSymbolHex { get; set; } = "2612";

    /// <summary>Gets or sets the 4-digit hex Unicode code point for the unchecked glyph (default <c>"2610"</c>).</summary>
    public string UncheckedSymbolHex { get; set; } = "2610";

    /// <summary>Gets or sets the font used for checkbox glyphs (default <c>"MS Gothic"</c>).</summary>
    public string CheckBoxFont { get; set; } = "MS Gothic";

    /// <summary>Gets or sets the selected date/time for <see cref="WordContentControlKind.DatePicker"/> controls.</summary>
    public DateTime? DateValue { get; set; }

    /// <summary>Gets or sets the date format pattern (<c>w:dateFormat/@w:val</c>, default <c>"yyyy-MM-dd"</c>).</summary>
    public string DateFormat { get; set; } = "yyyy-MM-dd";

    /// <summary>Gets or sets the locale identifier for date formatting (<c>w:lid/@w:val</c>, default <c>"en-US"</c>).</summary>
    public string DateLocale { get; set; } = "en-US";

    /// <summary>Gets the list items for <see cref="WordContentControlKind.DropDownList"/> and <see cref="WordContentControlKind.ComboBox"/> controls.</summary>
    public List<WordContentControlListItem> ListItems { get; } = new();

    /// <summary>Gets or sets the XPath expression for <c>w:dataBinding/@w:xpath</c>.</summary>
    public string? DataBindingXPath { get; set; }

    /// <summary>Gets or sets the Custom XML store item GUID (<c>w:dataBinding/@w:storeItemID</c>).</summary>
    public string? DataBindingStoreItemId { get; set; }

    /// <summary>Gets or sets optional namespace prefix mappings (<c>w:dataBinding/@w:prefixMappings</c>).</summary>
    public string? DataBindingPrefixMappings { get; set; }

    /// <summary>Gets or sets optional image bytes for <see cref="WordContentControlKind.Picture"/> controls.</summary>
    public byte[]? PictureBytes { get; set; }

    /// <summary>Gets or sets the optional image display width in inches for <see cref="WordContentControlKind.Picture"/> controls.</summary>
    public double? PictureWidthInches { get; set; }

    /// <summary>Gets or sets the optional image display height in inches for <see cref="WordContentControlKind.Picture"/> controls.</summary>
    public double? PictureHeightInches { get; set; }

    /// <summary>Gets or sets the section title for <see cref="WordContentControlKind.RepeatingSection"/> controls (<c>w15:sectionTitle</c>).</summary>
    public string? RepeatingSectionTitle { get; set; }

    /// <summary>Gets or sets whether inserting or deleting repeating section items is disallowed (<c>w15:doNotAllowInsertDeleteSection</c>).</summary>
    public bool DoNotAllowInsertDeleteSection { get; set; }

    /// <summary>Gets the repeating section item paragraphs (each emitted inside its own <c>w15:repeatingSectionItem</c>).</summary>
    public List<WordParagraphBuilder> RepeatingItemParagraphs { get; } = new();

    /// <summary>Gets rich paragraphs emitted inside <see cref="WordContentControlKind.RichText"/> controls when populated.</summary>
    public List<WordParagraphBuilder> RichParagraphs { get; } = new();

    /// <summary>Adds a selectable option to <see cref="ListItems"/>.</summary>
    public WordContentControlModel AddListItem(string displayText, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(displayText);
        ListItems.Add(new WordContentControlListItem(displayText, value ?? displayText));
        return this;
    }

    /// <summary>Configures Custom XML data binding attributes (<c>w:dataBinding</c>).</summary>
    public WordContentControlModel WithDataBinding(string xpath, string storeItemId, string? prefixMappings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xpath);
        ArgumentException.ThrowIfNullOrWhiteSpace(storeItemId);
        DataBindingXPath = xpath;
        DataBindingStoreItemId = NormalizeStoreItemId(storeItemId);
        DataBindingPrefixMappings = prefixMappings;
        return this;
    }

    /// <summary>Adds a formatted paragraph inside a <see cref="WordContentControlKind.RichText"/> control.</summary>
    public WordContentControlModel AddRichParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        RichParagraphs.Add(p);
        return this;
    }

    /// <summary>Adds a repeating item paragraph inside a <see cref="WordContentControlKind.RepeatingSection"/> control.</summary>
    public WordContentControlModel AddRepeatingItem(string text)
    {
        var p = new WordParagraphBuilder();
        p.AddText(text ?? string.Empty);
        RepeatingItemParagraphs.Add(p);
        return this;
    }

    /// <summary>Adds a configured repeating item paragraph inside a <see cref="WordContentControlKind.RepeatingSection"/> control.</summary>
    public WordContentControlModel AddRepeatingItem(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        RepeatingItemParagraphs.Add(p);
        return this;
    }

    internal static string NormalizeStoreItemId(string rawItemId)
    {
        string trimmed = rawItemId.Trim();
        if (Guid.TryParse(trimmed, out Guid parsed))
        {
            return parsed.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant();
        }

        if (!trimmed.StartsWith('{'))
        {
            trimmed = "{" + trimmed;
        }

        if (!trimmed.EndsWith('}'))
        {
            trimmed += "}";
        }

        return trimmed.ToUpperInvariant();
    }
}

/// <summary>
/// Represents a Custom XML data store part (<c>customXml/itemN.xml</c> + <c>customXml/itemPropsN.xml</c>).
/// </summary>
/// <param name="ItemId">Store item GUID (<c>ds:itemID</c>, normalized with braces).</param>
/// <param name="XmlContent">Well-formed XML payload stored in <c>customXml/itemN.xml</c>.</param>
/// <param name="SchemaUris">Optional schema URIs emitted under <c>ds:schemaRefs</c>.</param>
public sealed record WordCustomXmlPartModel(
    string ItemId,
    string XmlContent,
    IReadOnlyList<string>? SchemaUris = null);

/// <summary>
/// Per-section header and footer configuration supporting Default, First, and Even page variants plus link-to-previous behavior.
/// </summary>
public sealed class WordSectionHeadersFooters
{
    internal WordParagraphBuilder? DefaultHeader { get; set; }
    internal WordParagraphBuilder? FirstHeader { get; set; }
    internal WordParagraphBuilder? EvenHeader { get; set; }
    internal WordParagraphBuilder? DefaultFooter { get; set; }
    internal WordParagraphBuilder? FirstFooter { get; set; }
    internal WordParagraphBuilder? EvenFooter { get; set; }

    /// <summary>Gets or sets whether this section links its headers to the previous section when no section-specific header is configured.</summary>
    public bool LinkHeaderToPrevious { get; set; }

    /// <summary>Gets or sets whether this section links its footers to the previous section when no section-specific footer is configured.</summary>
    public bool LinkFooterToPrevious { get; set; }

    /// <summary>Gets whether any explicit header variant is configured on this section.</summary>
    public bool HasAnyHeader => DefaultHeader is not null || FirstHeader is not null || EvenHeader is not null;

    /// <summary>Gets whether any explicit footer variant is configured on this section.</summary>
    public bool HasAnyFooter => DefaultFooter is not null || FirstFooter is not null || EvenFooter is not null;

    /// <summary>Gets whether a first-page header or footer variant is configured (<c>w:titlePg</c>).</summary>
    public bool HasFirstPageVariant => FirstHeader is not null || FirstFooter is not null;

    /// <summary>Gets whether an even-page header or footer variant is configured (<c>w:evenAndOddHeaders</c>).</summary>
    public bool HasEvenPageVariant => EvenHeader is not null || EvenFooter is not null;

    /// <summary>Sets a text header for the specified header variant on this section.</summary>
    public WordSectionHeadersFooters Header(
        string text,
        TextAlignment align = TextAlignment.Right,
        WordHeaderFooterType type = WordHeaderFooterType.Default)
    {
        var p = new WordParagraphBuilder().Align(align);
        WordDocumentBuilder.AppendHeaderFooterTokens(p, text ?? string.Empty, 9.0, DocumentFluentPalette.TextSecondary);
        return SetHeaderParagraph(type, p);
    }

    /// <summary>Sets a custom paragraph header for the specified header variant on this section.</summary>
    public WordSectionHeadersFooters Header(
        Action<WordParagraphBuilder> configure,
        WordHeaderFooterType type = WordHeaderFooterType.Default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetHeaderParagraph(type, p);
    }

    /// <summary>Sets a text footer for the specified footer variant on this section.</summary>
    public WordSectionHeadersFooters Footer(
        string text,
        TextAlignment align = TextAlignment.Center,
        bool includePageNumbers = false,
        WordHeaderFooterType type = WordHeaderFooterType.Default)
    {
        var p = WordDocumentBuilder.BuildStandardFooterParagraph(text ?? string.Empty, align, includePageNumbers, null);
        return SetFooterParagraph(type, p);
    }

    /// <summary>Sets a custom paragraph footer for the specified footer variant on this section.</summary>
    public WordSectionHeadersFooters Footer(
        Action<WordParagraphBuilder> configure,
        WordHeaderFooterType type = WordHeaderFooterType.Default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetFooterParagraph(type, p);
    }

    /// <summary>Configures link-to-previous behavior for this section's headers and footers.</summary>
    public WordSectionHeadersFooters LinkToPrevious(bool headers = true, bool footers = true)
    {
        LinkHeaderToPrevious = headers;
        LinkFooterToPrevious = footers;
        return this;
    }

    internal WordSectionHeadersFooters SetHeaderParagraph(WordHeaderFooterType type, WordParagraphBuilder paragraph)
    {
        LinkHeaderToPrevious = false;
        switch (type)
        {
            case WordHeaderFooterType.First: FirstHeader = paragraph; break;
            case WordHeaderFooterType.Even: EvenHeader = paragraph; break;
            default: DefaultHeader = paragraph; break;
        }
        return this;
    }

    internal WordSectionHeadersFooters SetFooterParagraph(WordHeaderFooterType type, WordParagraphBuilder paragraph)
    {
        LinkFooterToPrevious = false;
        switch (type)
        {
            case WordHeaderFooterType.First: FirstFooter = paragraph; break;
            case WordHeaderFooterType.Even: EvenFooter = paragraph; break;
            default: DefaultFooter = paragraph; break;
        }
        return this;
    }

    internal WordSectionHeadersFooters CloneSnapshot() => new()
    {
        DefaultHeader = DefaultHeader,
        FirstHeader = FirstHeader,
        EvenHeader = EvenHeader,
        DefaultFooter = DefaultFooter,
        FirstFooter = FirstFooter,
        EvenFooter = EvenFooter,
        LinkHeaderToPrevious = LinkHeaderToPrevious,
        LinkFooterToPrevious = LinkFooterToPrevious
    };
}

/// <summary>
/// Specifies the editing restriction mode for <c>w:documentProtection/@w:edit</c>.
/// </summary>
public enum WordDocumentProtectionEditMode
{
    /// <summary>No editing restrictions (<c>none</c>).</summary>
    None = 0,

    /// <summary>Allow read-only viewing except inside <c>w:permStart</c>/<c>w:permEnd</c> ranges (<c>readOnly</c>).</summary>
    ReadOnly = 1,

    /// <summary>Allow inserting comments only (<c>comments</c>).</summary>
    Comments = 2,

    /// <summary>Force all edits to be recorded as tracked changes (<c>trackedChanges</c>).</summary>
    TrackedChanges = 3,

    /// <summary>Allow filling in form fields / content controls only (<c>forms</c>).</summary>
    Forms = 4
}

/// <summary>
/// Configures Word document editing protection (<c>word/settings.xml</c> <c>w:documentProtection</c>).
/// </summary>
public sealed class WordDocumentProtectionOptions
{
    /// <summary>Gets or sets the editing restriction mode.</summary>
    public WordDocumentProtectionEditMode EditMode { get; set; } = WordDocumentProtectionEditMode.ReadOnly;

    /// <summary>Gets or sets whether protection enforcement is enabled (<c>w:enforcement="1"</c>).</summary>
    public bool Enforce { get; set; } = true;

    /// <summary>Gets or sets whether formatting restrictions are also enabled (<c>w:formatting="1"</c>).</summary>
    public bool FormattingOnly { get; set; }

    /// <summary>Gets or sets the optional plain-text password hashed with SHA-512 and <see cref="SpinCount"/> iterations.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the SHA-512 iteration count (default <c>100000</c>).</summary>
    public int SpinCount { get; set; } = 100_000;

    /// <summary>Gets or sets an optional explicit 16-byte cryptographic salt (random salt generated when <see langword="null"/>).</summary>
    public byte[]? Salt { get; set; }
}

/// <summary>
/// Built-in user group categories for editable range permission markers (<c>w:permStart/@w:edGrp</c>).
/// </summary>
public enum WordRangePermissionGroup
{
    /// <summary>No group restriction (<c>none</c>).</summary>
    None = 0,

    /// <summary>Everyone may edit the range (<c>everyone</c>).</summary>
    Everyone = 1,

    /// <summary>Administrators may edit the range (<c>administrators</c>).</summary>
    Administrators = 2,

    /// <summary>Contributors may edit the range (<c>contributors</c>).</summary>
    Contributors = 3,

    /// <summary>Editors may edit the range (<c>editors</c>).</summary>
    Editors = 4,

    /// <summary>Owners may edit the range (<c>owners</c>).</summary>
    Owners = 5,

    /// <summary>Current user group (<c>current</c>).</summary>
    Current = 6
}

internal sealed record WordContentControlBlock(WordContentControlModel Control) : WordBlock;

internal sealed record WordEditableRangeStartBlock(
    int Id,
    WordRangePermissionGroup EditorGroup,
    string? Editor) : WordBlock;

internal sealed record WordEditableRangeEndBlock(int Id) : WordBlock;

internal sealed record WordListRestartDefinition(int NumId, int AbstractNumId, int Level, int StartAt);

internal sealed record WordResolvedSectionRefs(
    string? DefaultHeaderRid,
    string? FirstHeaderRid,
    string? EvenHeaderRid,
    string? DefaultFooterRid,
    string? FirstFooterRid,
    string? EvenFooterRid,
    string? PrinterSettingsRid = null);
