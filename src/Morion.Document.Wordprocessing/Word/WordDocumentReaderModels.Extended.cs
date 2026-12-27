using System;
using System.Collections.Generic;

namespace Morion.Document.Word;

/// <summary>
/// Represents a single parsed border edge on a paragraph, table, cell, or page.
/// </summary>
/// <param name="Style">OOXML border style (<c>w:val</c>, for example <c>"single"</c>).</param>
/// <param name="ColorHex">Normalized 6-digit RGB hex color or <see langword="null"/> when <c>"auto"</c>.</param>
/// <param name="WidthPt">Border width in points (<c>w:sz / 8.0</c>), if present.</param>
/// <param name="SpacePt">Border spacing in points (<c>w:space</c>), if present.</param>
public sealed record WordReadBorder(
    string Style,
    string? ColorHex,
    double? WidthPt,
    int? SpacePt);

/// <summary>
/// Represents parsed border edges (<c>top</c>, <c>left</c>, <c>bottom</c>, <c>right</c>, and optional diagonals).
/// </summary>
public sealed class WordReadBorders
{
    /// <summary>Initializes a new instance of <see cref="WordReadBorders"/>.</summary>
    public WordReadBorders(
        WordReadBorder? top = null,
        WordReadBorder? left = null,
        WordReadBorder? bottom = null,
        WordReadBorder? right = null,
        WordReadBorder? insideH = null,
        WordReadBorder? insideV = null,
        WordReadBorder? topLeftToBottomRight = null,
        WordReadBorder? topRightToBottomLeft = null)
    {
        Top = top;
        Left = left;
        Bottom = bottom;
        Right = right;
        InsideH = insideH;
        InsideV = insideV;
        TopLeftToBottomRight = topLeftToBottomRight;
        TopRightToBottomLeft = topRightToBottomLeft;
    }

    /// <summary>Gets the top border edge, if present.</summary>
    public WordReadBorder? Top { get; }

    /// <summary>Gets the left/start border edge, if present.</summary>
    public WordReadBorder? Left { get; }

    /// <summary>Gets the bottom border edge, if present.</summary>
    public WordReadBorder? Bottom { get; }

    /// <summary>Gets the right/end border edge, if present.</summary>
    public WordReadBorder? Right { get; }

    /// <summary>Gets the inside horizontal table border edge, if present.</summary>
    public WordReadBorder? InsideH { get; }

    /// <summary>Gets the inside vertical table border edge, if present.</summary>
    public WordReadBorder? InsideV { get; }

    /// <summary>Gets the top-left to bottom-right diagonal cell border (<c>w:tl2br</c>), if present.</summary>
    public WordReadBorder? TopLeftToBottomRight { get; }

    /// <summary>Gets the top-right to bottom-left diagonal cell border (<c>w:tr2bl</c>), if present.</summary>
    public WordReadBorder? TopRightToBottomLeft { get; }
}

/// <summary>
/// Represents a parsed custom paragraph tab stop (<c>w:tabs/w:tab</c>).
/// </summary>
/// <param name="PositionPt">Tab stop position in points.</param>
/// <param name="Alignment">Tab alignment (<c>w:val</c>).</param>
/// <param name="Leader">Optional tab leader (<c>w:leader</c>).</param>
public sealed record WordReadTabStop(
    double PositionPt,
    string Alignment,
    string? Leader);

/// <summary>
/// Represents a parsed footnote entry from <c>word/footnotes.xml</c>.
/// </summary>
public sealed class WordReadFootnote
{
    /// <summary>Initializes a new instance of <see cref="WordReadFootnote"/>.</summary>
    public WordReadFootnote(string id, string text, IReadOnlyList<WordReadParagraph> paragraphs)
    {
        Id = id;
        Text = text;
        Paragraphs = paragraphs;
    }

    /// <summary>Gets the footnote identifier (<c>w:id</c>).</summary>
    public string Id { get; }

    /// <summary>Gets the concatenated plain text of the footnote.</summary>
    public string Text { get; }

    /// <summary>Gets the paragraphs contained in this footnote.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }
}

/// <summary>
/// Represents a parsed endnote entry from <c>word/endnotes.xml</c>.
/// </summary>
public sealed class WordReadEndnote
{
    /// <summary>Initializes a new instance of <see cref="WordReadEndnote"/>.</summary>
    public WordReadEndnote(string id, string text, IReadOnlyList<WordReadParagraph> paragraphs)
    {
        Id = id;
        Text = text;
        Paragraphs = paragraphs;
    }

    /// <summary>Gets the endnote identifier (<c>w:id</c>).</summary>
    public string Id { get; }

    /// <summary>Gets the concatenated plain text of the endnote.</summary>
    public string Text { get; }

    /// <summary>Gets the paragraphs contained in this endnote.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }
}

/// <summary>
/// Represents a parsed Structured Document Tag content control (<c>w:sdt</c>).
/// </summary>
public sealed class WordReadContentControl
{
    /// <summary>Initializes a new instance of <see cref="WordReadContentControl"/>.</summary>
    public WordReadContentControl(
        WordContentControlKind kind,
        string? tag,
        string? alias,
        string? id,
        WordContentControlLock lockMode,
        string text,
        bool? isChecked = null,
        DateTime? dateValue = null,
        string? dateFormat = null,
        IReadOnlyList<WordContentControlListItem>? listItems = null,
        string? dataBindingXPath = null,
        string? dataBindingStoreItemId = null,
        string? dataBindingPrefixMappings = null)
    {
        Kind = kind;
        Tag = tag;
        Alias = alias;
        Id = id;
        Lock = lockMode;
        Text = text;
        Checked = isChecked;
        DateValue = dateValue;
        DateFormat = dateFormat;
        ListItems = listItems ?? Array.Empty<WordContentControlListItem>();
        DataBindingXPath = dataBindingXPath;
        DataBindingStoreItemId = dataBindingStoreItemId;
        DataBindingPrefixMappings = dataBindingPrefixMappings;
    }

    /// <summary>Gets the content control kind.</summary>
    public WordContentControlKind Kind { get; }

    /// <summary>Gets the tag value (<c>w:tag/@w:val</c>), if present.</summary>
    public string? Tag { get; }

    /// <summary>Gets the alias/title (<c>w:alias/@w:val</c>), if present.</summary>
    public string? Alias { get; }

    /// <summary>Gets the numeric identifier (<c>w:id/@w:val</c>), if present.</summary>
    public string? Id { get; }

    /// <summary>Gets the lock state (<c>w:lock/@w:val</c>).</summary>
    public WordContentControlLock Lock { get; }

    /// <summary>Gets the concatenated visible text inside <c>w:sdtContent</c>.</summary>
    public string Text { get; }

    /// <summary>Gets the checkbox checked state (<c>w14:checkbox/w14:checked</c>) when applicable.</summary>
    public bool? Checked { get; }

    /// <summary>Gets the date value (<c>w:date/@w:fullDate</c>) when applicable.</summary>
    public DateTime? DateValue { get; }

    /// <summary>Gets the date format string (<c>w:date/w:dateFormat/@w:val</c>) when applicable.</summary>
    public string? DateFormat { get; }

    /// <summary>Gets the list items declared on a drop-down list or combo box control.</summary>
    public IReadOnlyList<WordContentControlListItem> ListItems { get; }

    /// <summary>Gets the Custom XML binding XPath (<c>w:dataBinding/@w:xpath</c>), if bound.</summary>
    public string? DataBindingXPath { get; }

    /// <summary>Gets the Custom XML store item GUID (<c>w:dataBinding/@w:storeItemID</c>), if bound.</summary>
    public string? DataBindingStoreItemId { get; }

    /// <summary>Gets the Custom XML prefix mappings (<c>w:dataBinding/@w:prefixMappings</c>), if bound.</summary>
    public string? DataBindingPrefixMappings { get; }
}

/// <summary>
/// Represents a Custom XML data part read from <c>customXml/itemN.xml</c>.
/// </summary>
/// <param name="PartPath">Normalized OPC part path (for example, <c>customXml/item1.xml</c>).</param>
/// <param name="ItemId">Associated <c>ds:itemID</c> GUID from <c>customXml/itemPropsN.xml</c>, if present.</param>
/// <param name="XmlContent">Serialized XML content of the custom XML part.</param>
public sealed record WordReadCustomXmlPart(
    string PartPath,
    string? ItemId,
    string XmlContent);

/// <summary>
/// Represents a parsed image/drawing reference (<c>w:drawing</c>) inside a Word document.
/// </summary>
public sealed class WordReadImage
{
    /// <summary>Initializes a new instance of <see cref="WordReadImage"/>.</summary>
    public WordReadImage(
        string relationshipId,
        string? targetPath,
        string? svgRelationshipId,
        string name,
        string? altText,
        long widthEmu,
        long heightEmu,
        bool isFloating,
        string? wrapStyle = null,
        double? cropLeftPercent = null,
        double? cropTopPercent = null,
        double? cropRightPercent = null,
        double? cropBottomPercent = null)
    {
        RelationshipId = relationshipId;
        TargetPath = targetPath;
        SvgRelationshipId = svgRelationshipId;
        Name = name;
        AltText = altText;
        WidthEmu = widthEmu;
        HeightEmu = heightEmu;
        IsFloating = isFloating;
        WrapStyle = wrapStyle;
        CropLeftPercent = cropLeftPercent;
        CropTopPercent = cropTopPercent;
        CropRightPercent = cropRightPercent;
        CropBottomPercent = cropBottomPercent;
    }

    /// <summary>Gets the primary raster/blip relationship identifier (<c>a:blip/@r:embed</c> or <c>@r:link</c>).</summary>
    public string RelationshipId { get; }

    /// <summary>Gets the resolved OPC media target path, if internal.</summary>
    public string? TargetPath { get; }

    /// <summary>Gets the optional SVG blip extension relationship ID (<c>asvg:svgBlip/@r:embed</c>).</summary>
    public string? SvgRelationshipId { get; }

    /// <summary>Gets the drawing name (<c>wp:docPr/@name</c>).</summary>
    public string Name { get; }

    /// <summary>Gets the alternative text description (<c>wp:docPr/@descr</c>), if present.</summary>
    public string? AltText { get; }

    /// <summary>Gets the display width in EMUs (<c>wp:extent/@cx</c>).</summary>
    public long WidthEmu { get; }

    /// <summary>Gets the display height in EMUs (<c>wp:extent/@cy</c>).</summary>
    public long HeightEmu { get; }

    /// <summary>Gets whether the drawing is anchored/floating (<c>wp:anchor</c>) rather than inline (<c>wp:inline</c>).</summary>
    public bool IsFloating { get; }

    /// <summary>Gets the wrapping style (<c>inline</c>, <c>square</c>, <c>tight</c>, <c>topAndBottom</c>, <c>through</c>, <c>behindText</c>, <c>inFrontOfText</c>), if detected.</summary>
    public string? WrapStyle { get; }

    /// <summary>Gets the left crop percentage from <c>a:srcRect/@l</c>, if present.</summary>
    public double? CropLeftPercent { get; }

    /// <summary>Gets the top crop percentage from <c>a:srcRect/@t</c>, if present.</summary>
    public double? CropTopPercent { get; }

    /// <summary>Gets the right crop percentage from <c>a:srcRect/@r</c>, if present.</summary>
    public double? CropRightPercent { get; }

    /// <summary>Gets the bottom crop percentage from <c>a:srcRect/@b</c>, if present.</summary>
    public double? CropBottomPercent { get; }
}

/// <summary>
/// Represents parsed content inside a Word text box (<c>w:txbxContent</c>).
/// </summary>
public sealed class WordReadTextBox
{
    /// <summary>Initializes a new instance of <see cref="WordReadTextBox"/>.</summary>
    public WordReadTextBox(
        string text,
        IReadOnlyList<WordReadParagraph> paragraphs,
        IReadOnlyList<WordReadTable> tables)
    {
        Text = text;
        Paragraphs = paragraphs;
        Tables = tables;
    }

    /// <summary>Gets the concatenated plain text of all paragraphs inside this text box.</summary>
    public string Text { get; }

    /// <summary>Gets the paragraphs contained inside this text box.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }

    /// <summary>Gets any tables contained inside this text box.</summary>
    public IReadOnlyList<WordReadTable> Tables { get; }
}

/// <summary>
/// Represents a parsed Word field (<c>w:fldChar</c>/<c>w:instrText</c> or <c>w:fldSimple</c>).
/// </summary>
/// <param name="Instruction">Normalized field instruction string (for example, <c>"PAGE"</c> or <c>"DATE \\@ \"yyyy-MM-dd\""</c>).</param>
/// <param name="ResultText">Cached visible display result text.</param>
/// <param name="IsSimpleField"><see langword="true"/> if parsed from <c>w:fldSimple</c>; <see langword="false"/> for complex <c>w:fldChar</c> fields.</param>
public sealed record WordReadField(
    string Instruction,
    string ResultText,
    bool IsSimpleField);

/// <summary>
/// Represents a parsed formatting/property revision (<c>*PrChange</c>) found in a Word document.
/// </summary>
/// <param name="ElementName">Local element name (for example, <c>"rPrChange"</c>, <c>"pPrChange"</c>, <c>"sectPrChange"</c>).</param>
/// <param name="Id">Revision identifier (<c>w:id</c>), if present.</param>
/// <param name="Author">Revision author (<c>w:author</c>).</param>
/// <param name="Date">Revision timestamp in UTC (<c>w:date</c>), if present.</param>
public sealed record WordReadFormattingRevision(
    string ElementName,
    string? Id,
    string Author,
    DateTime? Date);

/// <summary>
/// Represents a parsed document section (<c>w:sectPr</c>) including page dimensions, margins, columns, numbering, and headers/footers.
/// </summary>
public sealed class WordReadSection
{
    /// <summary>Initializes a new instance of <see cref="WordReadSection"/>.</summary>
    public WordReadSection(
        int sectionIndex,
        string? breakType,
        int? widthTwips,
        int? heightTwips,
        PageOrientation orientation,
        int? marginTopTwips,
        int? marginRightTwips,
        int? marginBottomTwips,
        int? marginLeftTwips,
        int? headerMarginTwips,
        int? footerMarginTwips,
        int? gutterMarginTwips,
        int columnCount,
        int? columnSpaceTwips,
        bool columnSeparator,
        bool columnsEqualWidth,
        bool differentFirstPage,
        int? pageNumberStart,
        string? pageNumberFormat,
        string? verticalAlignment,
        WordWritingDirection writingDirection,
        bool hasPageBorders,
        IReadOnlyDictionary<WordHeaderFooterKind, string> headerPartPaths,
        IReadOnlyDictionary<WordHeaderFooterKind, string> footerPartPaths,
        WordReadLineNumbering? lineNumbering = null,
        int? paperSourceFirstTray = null,
        int? paperSourceOtherTray = null,
        bool? formProtection = null,
        string? printerSettingsRelId = null,
        string? printerSettingsPartPath = null,
        WordReadNoteProperties? footnoteProperties = null,
        WordReadNoteProperties? endnoteProperties = null)
    {
        SectionIndex = sectionIndex;
        BreakType = breakType;
        WidthTwips = widthTwips;
        HeightTwips = heightTwips;
        Orientation = orientation;
        MarginTopTwips = marginTopTwips;
        MarginRightTwips = marginRightTwips;
        MarginBottomTwips = marginBottomTwips;
        MarginLeftTwips = marginLeftTwips;
        HeaderMarginTwips = headerMarginTwips;
        FooterMarginTwips = footerMarginTwips;
        GutterMarginTwips = gutterMarginTwips;
        ColumnCount = Math.Max(1, columnCount);
        ColumnSpaceTwips = columnSpaceTwips;
        ColumnSeparator = columnSeparator;
        ColumnsEqualWidth = columnsEqualWidth;
        DifferentFirstPage = differentFirstPage;
        PageNumberStart = pageNumberStart;
        PageNumberFormat = pageNumberFormat;
        VerticalAlignment = verticalAlignment;
        WritingDirection = writingDirection;
        HasPageBorders = hasPageBorders;
        HeaderPartPaths = headerPartPaths;
        FooterPartPaths = footerPartPaths;
        LineNumbering = lineNumbering;
        PaperSourceFirstTray = paperSourceFirstTray;
        PaperSourceOtherTray = paperSourceOtherTray;
        FormProtection = formProtection;
        PrinterSettingsRelId = printerSettingsRelId;
        PrinterSettingsPartPath = printerSettingsPartPath;
        FootnoteProperties = footnoteProperties;
        EndnoteProperties = endnoteProperties;
    }

    /// <summary>Gets the 0-based section index in document order.</summary>
    public int SectionIndex { get; }

    /// <summary>Gets the section break type (<c>w:type/@w:val</c>), if present.</summary>
    public string? BreakType { get; }

    /// <summary>Gets the page width in twips (<c>w:pgSz/@w:w</c>), if present.</summary>
    public int? WidthTwips { get; }

    /// <summary>Gets the page height in twips (<c>w:pgSz/@w:h</c>), if present.</summary>
    public int? HeightTwips { get; }

    /// <summary>Gets the page orientation.</summary>
    public PageOrientation Orientation { get; }

    /// <summary>Gets the top page margin in twips (<c>w:pgMar/@w:top</c>).</summary>
    public int? MarginTopTwips { get; }

    /// <summary>Gets the right page margin in twips (<c>w:pgMar/@w:right</c>).</summary>
    public int? MarginRightTwips { get; }

    /// <summary>Gets the bottom page margin in twips (<c>w:pgMar/@w:bottom</c>).</summary>
    public int? MarginBottomTwips { get; }

    /// <summary>Gets the left page margin in twips (<c>w:pgMar/@w:left</c>).</summary>
    public int? MarginLeftTwips { get; }

    /// <summary>Gets the header margin distance in twips (<c>w:pgMar/@w:header</c>).</summary>
    public int? HeaderMarginTwips { get; }

    /// <summary>Gets the footer margin distance in twips (<c>w:pgMar/@w:footer</c>).</summary>
    public int? FooterMarginTwips { get; }

    /// <summary>Gets the gutter margin in twips (<c>w:pgMar/@w:gutter</c>).</summary>
    public int? GutterMarginTwips { get; }

    /// <summary>Gets the number of text columns (<c>w:cols/@w:num</c>, defaults to <c>1</c>).</summary>
    public int ColumnCount { get; }

    /// <summary>Gets the inter-column spacing in twips (<c>w:cols/@w:space</c>), if present.</summary>
    public int? ColumnSpaceTwips { get; }

    /// <summary>Gets whether column separator lines are enabled (<c>w:cols/@w:sep</c>).</summary>
    public bool ColumnSeparator { get; }

    /// <summary>Gets whether all columns are equal width (<c>w:cols/@w:equalWidth</c>).</summary>
    public bool ColumnsEqualWidth { get; }

    /// <summary>Gets whether a different first-page header/footer is active (<c>w:titlePg</c>).</summary>
    public bool DifferentFirstPage { get; }

    /// <summary>Gets the optional starting page number (<c>w:pgNumType/@w:start</c>).</summary>
    public int? PageNumberStart { get; }

    /// <summary>Gets the optional page number format (<c>w:pgNumType/@w:fmt</c>).</summary>
    public string? PageNumberFormat { get; }

    /// <summary>Gets the section vertical alignment (<c>w:vAlign/@w:val</c>), if specified.</summary>
    public string? VerticalAlignment { get; }

    /// <summary>Gets the section writing direction.</summary>
    public WordWritingDirection WritingDirection { get; }

    /// <summary>Gets whether the section specifies page borders (<c>w:pgBorders</c>).</summary>
    public bool HasPageBorders { get; }

    /// <summary>Gets resolved header part paths referenced by this section keyed by variant.</summary>
    public IReadOnlyDictionary<WordHeaderFooterKind, string> HeaderPartPaths { get; }

    /// <summary>Gets resolved footer part paths referenced by this section keyed by variant.</summary>
    public IReadOnlyDictionary<WordHeaderFooterKind, string> FooterPartPaths { get; }

    /// <summary>Gets parsed line numbering settings (<c>w:sectPr/w:lnNumType</c>), if present.</summary>
    public WordReadLineNumbering? LineNumbering { get; }

    /// <summary>Gets the first-page printer tray code (<c>w:sectPr/w:paperSrc/@w:first</c>), if present.</summary>
    public int? PaperSourceFirstTray { get; }

    /// <summary>Gets the subsequent-page printer tray code (<c>w:sectPr/w:paperSrc/@w:other</c>), if present.</summary>
    public int? PaperSourceOtherTray { get; }

    /// <summary>Gets whether section form protection (<c>w:sectPr/w:formProt</c>) is enabled, if specified.</summary>
    public bool? FormProtection { get; }

    /// <summary>Gets the relationship ID of <c>w:sectPr/w:printerSettings</c>, if present.</summary>
    public string? PrinterSettingsRelId { get; }

    /// <summary>Gets the resolved OPC part path of the section's printer settings binary, if present.</summary>
    public string? PrinterSettingsPartPath { get; }

    /// <summary>Gets section-level footnote properties (<c>w:sectPr/w:footnotePr</c>), if present.</summary>
    public WordReadNoteProperties? FootnoteProperties { get; }

    /// <summary>Gets section-level endnote properties (<c>w:sectPr/w:endnotePr</c>), if present.</summary>
    public WordReadNoteProperties? EndnoteProperties { get; }
}
