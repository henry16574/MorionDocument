using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Morion.Document.Word;

/// <summary>
/// Describes the vertical merge role (<c>w:vMerge</c>) of a Word table cell.
/// </summary>
public enum WordVerticalMergeKind
{
    /// <summary>Cell is not vertically merged.</summary>
    None = 0,

    /// <summary>Cell starts a new vertical merge region (<c>w:vMerge w:val="restart"</c>).</summary>
    Restart = 1,

    /// <summary>Cell continues a vertical merge region from the cell above (<c>w:vMerge</c> / <c>continue</c>).</summary>
    Continue = 2
}

/// <summary>
/// Describes whether a Word tracked change revision represents an insertion or deletion.
/// </summary>
public enum WordTrackedChangeKind
{
    /// <summary>Tracked insertion (<c>w:ins</c>).</summary>
    Insertion = 0,

    /// <summary>Tracked deletion (<c>w:del</c>).</summary>
    Deletion = 1
}

/// <summary>
/// Categorizes a Word section header or footer variant (<c>w:headerReference</c> / <c>w:footerReference</c>).
/// </summary>
public enum WordHeaderFooterKind
{
    /// <summary>Default header or footer.</summary>
    Default = 0,

    /// <summary>First-page header or footer (<c>w:type="first"</c>).</summary>
    First = 1,

    /// <summary>Even-page header or footer (<c>w:type="even"</c>).</summary>
    Even = 2
}

/// <summary>
/// Represents OPC core metadata read from <c>docProps/core.xml</c> of a Word document.
/// </summary>
public sealed class WordReadMetadata
{
    /// <summary>Initializes a new instance of <see cref="WordReadMetadata"/>.</summary>
    public WordReadMetadata(
        string? title = null,
        string? author = null,
        string? subject = null,
        string? keywords = null,
        string? description = null,
        string? category = null,
        DateTime? createdUtc = null,
        DateTime? modifiedUtc = null,
        string? lastModifiedBy = null,
        string? revision = null,
        string? contentStatus = null,
        string? version = null,
        string? language = null,
        string? identifier = null,
        DateTime? lastPrintedUtc = null)
    {
        Title = title;
        Author = author;
        Subject = subject;
        Keywords = keywords;
        Description = description;
        Category = category;
        CreatedUtc = createdUtc;
        ModifiedUtc = modifiedUtc;
        LastModifiedBy = lastModifiedBy;
        Revision = revision;
        ContentStatus = contentStatus;
        Version = version;
        Language = language;
        Identifier = identifier;
        LastPrintedUtc = lastPrintedUtc;
    }

    /// <summary>Gets an empty metadata instance.</summary>
    public static WordReadMetadata Empty { get; } = new();

    /// <summary>Gets the document title.</summary>
    public string? Title { get; }

    /// <summary>Gets the document author/creator.</summary>
    public string? Author { get; }

    /// <summary>Gets the document subject.</summary>
    public string? Subject { get; }

    /// <summary>Gets the document keywords.</summary>
    public string? Keywords { get; }

    /// <summary>Gets the document description.</summary>
    public string? Description { get; }

    /// <summary>Gets the document category.</summary>
    public string? Category { get; }

    /// <summary>Gets the creation timestamp in UTC, if present.</summary>
    public DateTime? CreatedUtc { get; }

    /// <summary>Gets the last modification timestamp in UTC, if present.</summary>
    public DateTime? ModifiedUtc { get; }

    /// <summary>Gets the last modifying user (<c>cp:lastModifiedBy</c>), if present.</summary>
    public string? LastModifiedBy { get; }

    /// <summary>Gets the revision number (<c>cp:revision</c>), if present.</summary>
    public string? Revision { get; }

    /// <summary>Gets the content status (<c>cp:contentStatus</c>), if present.</summary>
    public string? ContentStatus { get; }

    /// <summary>Gets the document version (<c>cp:version</c>), if present.</summary>
    public string? Version { get; }

    /// <summary>Gets the document language (<c>dc:language</c>), if present.</summary>
    public string? Language { get; }

    /// <summary>Gets the document identifier (<c>dc:identifier</c>), if present.</summary>
    public string? Identifier { get; }

    /// <summary>Gets the last printed timestamp in UTC (<c>cp:lastPrinted</c>), if present.</summary>
    public DateTime? LastPrintedUtc { get; }
}

/// <summary>
/// Represents a single table cell (<c>w:tc</c>) within a Word table row.
/// </summary>
public sealed class WordReadTableCell
{
    /// <summary>Initializes a new instance of <see cref="WordReadTableCell"/>.</summary>
    public WordReadTableCell(
        string text,
        IReadOnlyList<WordReadParagraph> paragraphs,
        int gridSpan = 1,
        WordVerticalMergeKind verticalMerge = WordVerticalMergeKind.None,
        IReadOnlyList<WordReadTable>? nestedTables = null,
        int? widthTwips = null,
        string? shadingFillHex = null,
        VerticalAlignment? verticalAlignment = null,
        WordReadBorders? borders = null,
        bool fitText = false,
        bool noWrap = false,
        string? textDirection = null)
    {
        Text = text;
        Paragraphs = paragraphs;
        GridSpan = Math.Max(1, gridSpan);
        VerticalMerge = verticalMerge;
        NestedTables = nestedTables ?? Array.Empty<WordReadTable>();
        WidthTwips = widthTwips;
        ShadingFillHex = shadingFillHex;
        VerticalAlignment = verticalAlignment;
        Borders = borders;
        FitText = fitText;
        NoWrap = noWrap;
        TextDirection = textDirection;
    }

    /// <summary>Gets the concatenated text of all paragraphs in this cell, separated by newlines.</summary>
    public string Text { get; }

    /// <summary>Gets the paragraphs contained in this cell.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }

    /// <summary>Gets the horizontal column span (<c>w:gridSpan</c>, minimum <c>1</c>).</summary>
    public int GridSpan { get; }

    /// <summary>Gets the vertical merge state (<c>w:vMerge</c>).</summary>
    public WordVerticalMergeKind VerticalMerge { get; }

    /// <summary>Gets any nested tables contained directly inside this cell.</summary>
    public IReadOnlyList<WordReadTable> NestedTables { get; }

    /// <summary>Gets the cell width in twips (<c>w:tcW/@w:w</c>), if specified in <c>dxa</c>.</summary>
    public int? WidthTwips { get; }

    /// <summary>Gets the cell background shading 6-digit RGB hex color (<c>w:shd/@w:fill</c>), if present.</summary>
    public string? ShadingFillHex { get; }

    /// <summary>Gets the cell vertical alignment (<c>w:vAlign</c>), if specified.</summary>
    public VerticalAlignment? VerticalAlignment { get; }

    /// <summary>Gets the parsed cell borders (<c>w:tcBorders</c>), if present.</summary>
    public WordReadBorders? Borders { get; }

    /// <summary>Gets whether <c>w:tcFitText</c> is enabled.</summary>
    public bool FitText { get; }

    /// <summary>Gets whether <c>w:noWrap</c> is enabled.</summary>
    public bool NoWrap { get; }

    /// <summary>Gets the cell text direction (<c>w:tcPr/w:textDirection/@w:val</c>), if specified.</summary>
    public string? TextDirection { get; }
}

/// <summary>
/// Represents a table row (<c>w:tr</c>) within a Word table.
/// </summary>
public sealed class WordReadTableRow
{
    /// <summary>Initializes a new instance of <see cref="WordReadTableRow"/>.</summary>
    public WordReadTableRow(
        IReadOnlyList<WordReadTableCell> cells,
        bool isHeader = false,
        int? heightTwips = null,
        string? heightRule = null)
    {
        Cells = cells;
        IsHeader = isHeader;
        HeightTwips = heightTwips;
        HeightRule = heightRule;
    }

    /// <summary>Gets the cells in this row.</summary>
    public IReadOnlyList<WordReadTableCell> Cells { get; }

    /// <summary>Gets a value indicating whether this row is marked as a repeating table header (<c>w:tblHeader</c>).</summary>
    public bool IsHeader { get; }

    /// <summary>Gets the explicit row height in twips (<c>w:trHeight/@w:val</c>), if specified.</summary>
    public int? HeightTwips { get; }

    /// <summary>Gets the explicit row height sizing rule (<c>w:trHeight/@w:hRule</c>), if specified.</summary>
    public string? HeightRule { get; }
}

/// <summary>
/// Represents a parsed Word table (<c>w:tbl</c>).
/// </summary>
public sealed class WordReadTable
{
    /// <summary>Initializes a new instance of <see cref="WordReadTable"/>.</summary>
    public WordReadTable(
        IReadOnlyList<WordReadTableRow> rows,
        string? styleId = null,
        int? widthTwips = null,
        IReadOnlyList<int>? gridColumnWidthsTwips = null,
        string? shadingFillHex = null,
        WordReadBorders? borders = null,
        bool isFloating = false,
        TextAlignment? alignment = null,
        bool isBidiVisual = false,
        int? cellSpacingTwips = null,
        int? indentTwips = null,
        string? caption = null,
        string? description = null,
        string? tableLookHex = null)
    {
        Rows = rows;
        StyleId = styleId;
        WidthTwips = widthTwips;
        GridColumnWidthsTwips = gridColumnWidthsTwips ?? Array.Empty<int>();
        ShadingFillHex = shadingFillHex;
        Borders = borders;
        IsFloating = isFloating;
        Alignment = alignment;
        IsBidiVisual = isBidiVisual;
        CellSpacingTwips = cellSpacingTwips;
        IndentTwips = indentTwips;
        Caption = caption;
        Description = description;
        TableLookHex = tableLookHex;
    }

    /// <summary>Gets all rows in this table.</summary>
    public IReadOnlyList<WordReadTableRow> Rows { get; }

    /// <summary>Gets the referenced table style identifier (<c>w:tblStyle/@w:val</c>), if present.</summary>
    public string? StyleId { get; }

    /// <summary>Gets the explicit table width in twips (<c>w:tblW/@w:w</c>), if specified in <c>dxa</c>.</summary>
    public int? WidthTwips { get; }

    /// <summary>Gets the parsed <c>w:tblGrid/w:gridCol/@w:w</c> widths in twips.</summary>
    public IReadOnlyList<int> GridColumnWidthsTwips { get; }

    /// <summary>Gets the table-level background shading 6-digit RGB hex color (<c>w:tblPr/w:shd/@w:fill</c>), if present.</summary>
    public string? ShadingFillHex { get; }

    /// <summary>Gets the table-level borders (<c>w:tblPr/w:tblBorders</c>), if present.</summary>
    public WordReadBorders? Borders { get; }

    /// <summary>Gets whether the table defines floating positioning (<c>w:tblPr/w:tblpPr</c>).</summary>
    public bool IsFloating { get; }

    /// <summary>Gets the horizontal table alignment (<c>w:tblPr/w:jc</c>), if specified.</summary>
    public TextAlignment? Alignment { get; }

    /// <summary>Gets whether the table uses right-to-left visual column order (<c>w:tblPr/w:bidiVisual</c>).</summary>
    public bool IsBidiVisual { get; }

    /// <summary>Gets the default cell spacing in twips (<c>w:tblPr/w:tblCellSpacing/@w:w</c>), if specified.</summary>
    public int? CellSpacingTwips { get; }

    /// <summary>Gets the table left indentation in twips (<c>w:tblPr/w:tblInd/@w:w</c>), if specified.</summary>
    public int? IndentTwips { get; }

    /// <summary>Gets the accessibility caption (<c>w:tblPr/w:tblCaption/@w:val</c>), if present.</summary>
    public string? Caption { get; }

    /// <summary>Gets the accessibility description (<c>w:tblPr/w:tblDescription/@w:val</c>), if present.</summary>
    public string? Description { get; }

    /// <summary>Gets the hex mask from <c>w:tblPr/w:tblLook/@w:val</c>, if present.</summary>
    public string? TableLookHex { get; }
}

/// <summary>
/// Represents a Word bookmark anchor (<c>w:bookmarkStart</c>).
/// </summary>
public sealed class WordReadBookmark
{
    /// <summary>Initializes a new instance of <see cref="WordReadBookmark"/>.</summary>
    public WordReadBookmark(string id, string name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>Gets the bookmark identifier (<c>w:id</c>).</summary>
    public string Id { get; }

    /// <summary>Gets the bookmark name (<c>w:name</c>).</summary>
    public string Name { get; }
}

/// <summary>
/// Represents a Word comment entry read from <c>word/comments.xml</c>.
/// </summary>
public sealed class WordReadComment
{
    /// <summary>Initializes a new instance of <see cref="WordReadComment"/>.</summary>
    public WordReadComment(string id, string author, DateTime? date, string text, string? initials = null)
    {
        Id = id;
        Author = author;
        Date = date;
        Text = text;
        Initials = initials;
    }

    /// <summary>Gets the comment identifier (<c>w:id</c>).</summary>
    public string Id { get; }

    /// <summary>Gets the comment author (<c>w:author</c>).</summary>
    public string Author { get; }

    /// <summary>Gets the author initials (<c>w:initials</c>), if present.</summary>
    public string? Initials { get; }

    /// <summary>Gets the comment timestamp in UTC (<c>w:date</c>), if present.</summary>
    public DateTime? Date { get; }

    /// <summary>Gets the plain text content of the comment.</summary>
    public string Text { get; }
}

/// <summary>
/// Represents a tracked insertion (<c>w:ins</c>) or deletion (<c>w:del</c>) revision in a Word document.
/// </summary>
public sealed class WordReadTrackedChange
{
    /// <summary>Initializes a new instance of <see cref="WordReadTrackedChange"/>.</summary>
    public WordReadTrackedChange(
        WordTrackedChangeKind kind,
        string author,
        DateTime? date,
        string text,
        string? id = null)
    {
        Kind = kind;
        Author = author;
        Date = date;
        Text = text;
        Id = id;
    }

    /// <summary>Gets whether this revision is an insertion or a deletion.</summary>
    public WordTrackedChangeKind Kind { get; }

    /// <summary>Gets the revision identifier (<c>w:id</c>), if present.</summary>
    public string? Id { get; }

    /// <summary>Gets the revision author (<c>w:author</c>).</summary>
    public string Author { get; }

    /// <summary>Gets the revision timestamp in UTC (<c>w:date</c>), if present.</summary>
    public DateTime? Date { get; }

    /// <summary>Gets the inserted or deleted text.</summary>
    public string Text { get; }
}

/// <summary>
/// Represents a resolved Word header (<c>w:hdr</c>) or footer (<c>w:ftr</c>) part.
/// </summary>
public sealed class WordReadHeaderFooter
{
    /// <summary>Initializes a new instance of <see cref="WordReadHeaderFooter"/>.</summary>
    public WordReadHeaderFooter(
        WordHeaderFooterKind kind,
        string partPath,
        string text,
        IReadOnlyList<WordReadParagraph> paragraphs,
        IReadOnlyList<WordReadTable> tables)
    {
        Kind = kind;
        PartPath = partPath;
        Text = text;
        Paragraphs = paragraphs;
        Tables = tables;
    }

    /// <summary>Gets the header/footer variant (<see cref="WordHeaderFooterKind.Default"/>, <see cref="WordHeaderFooterKind.First"/>, or <see cref="WordHeaderFooterKind.Even"/>).</summary>
    public WordHeaderFooterKind Kind { get; }

    /// <summary>Gets the normalized OPC part path (for example, <c>word/header1.xml</c>).</summary>
    public string PartPath { get; }

    /// <summary>Gets the concatenated text of all paragraphs in this header or footer.</summary>
    public string Text { get; }

    /// <summary>Gets the parsed paragraphs contained in this header or footer.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }

    /// <summary>Gets any tables contained in this header or footer.</summary>
    public IReadOnlyList<WordReadTable> Tables { get; }
}

/// <summary>
/// Represents an immutable structured DOM of a WordprocessingML (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) document.
/// </summary>
public sealed partial class WordReadDocument
{
    private readonly WordReadCompanionBundle? _companionParts;

    /// <summary>Initializes a new instance of <see cref="WordReadDocument"/>.</summary>
    internal WordReadDocument(
        WordReadMetadata metadata,
        IReadOnlyList<WordReadParagraph> paragraphs,
        IReadOnlyList<WordReadTable> tables,
        IReadOnlyList<WordReadBookmark> bookmarks,
        IReadOnlyList<WordReadComment> comments,
        IReadOnlyList<WordReadTrackedChange> trackedChanges,
        IReadOnlyList<WordReadHeaderFooter> headers,
        IReadOnlyList<WordReadHeaderFooter> footers,
        string fullText,
        WordWritingDirection writingDirection = WordWritingDirection.HorizontalLeftToRight,
        IReadOnlyList<WordReadFootnote>? footnotes = null,
        IReadOnlyList<WordReadEndnote>? endnotes = null,
        IReadOnlyList<WordReadContentControl>? contentControls = null,
        IReadOnlyList<WordReadCustomXmlPart>? customXmlParts = null,
        IReadOnlyList<WordReadImage>? images = null,
        IReadOnlyList<WordReadTextBox>? textBoxes = null,
        IReadOnlyList<WordReadField>? fields = null,
        IReadOnlyList<WordReadSection>? sections = null,
        IReadOnlyList<WordReadFormattingRevision>? formattingRevisions = null,
        string? allText = null,
        IReadOnlyList<DocumentCustomProperty>? customProperties = null,
        DocumentExtendedProperties? extendedProperties = null,
        IReadOnlyList<WordReadThreadedCommentInfo>? threadedComments = null,
        IReadOnlyList<WordReadPerson>? people = null,
        IReadOnlyList<WordReadDrawingShape>? shapes = null,
        IReadOnlyList<WordReadLegacyFormField>? legacyFormFields = null,
        IReadOnlyList<WordReadBibliographySource>? bibliographySources = null,
        WordReadMailMergeSettings? mailMerge = null,
        IReadOnlyList<WordReadFontInfo>? fontTable = null,
        IReadOnlyList<WordReadAltChunk>? altChunks = null,
        WordReadNoteProperties? footnoteProperties = null,
        WordReadNoteProperties? endnoteProperties = null,
        WordReadCompanionBundle? companionParts = null)
    {
        _companionParts = companionParts;
        Metadata = metadata;
        Paragraphs = paragraphs;
        Tables = tables;
        Bookmarks = bookmarks;
        Comments = comments;
        TrackedChanges = trackedChanges;
        Headers = headers;
        Footers = footers;
        FullText = fullText;
        WritingDirection = writingDirection;
        Footnotes = footnotes ?? Array.Empty<WordReadFootnote>();
        Endnotes = endnotes ?? Array.Empty<WordReadEndnote>();
        ContentControls = contentControls ?? Array.Empty<WordReadContentControl>();
        CustomXmlParts = customXmlParts ?? Array.Empty<WordReadCustomXmlPart>();
        Images = images ?? Array.Empty<WordReadImage>();
        TextBoxes = textBoxes ?? Array.Empty<WordReadTextBox>();
        Fields = fields ?? Array.Empty<WordReadField>();
        Sections = sections ?? Array.Empty<WordReadSection>();
        FormattingRevisions = formattingRevisions ?? Array.Empty<WordReadFormattingRevision>();
        AllText = allText ?? fullText;
        CustomProperties = customProperties ?? Array.Empty<DocumentCustomProperty>();
        ExtendedProperties = extendedProperties;
        ThreadedComments = threadedComments ?? Array.Empty<WordReadThreadedCommentInfo>();
        People = people ?? Array.Empty<WordReadPerson>();
        Shapes = shapes ?? Array.Empty<WordReadDrawingShape>();
        LegacyFormFields = legacyFormFields ?? Array.Empty<WordReadLegacyFormField>();
        BibliographySources = bibliographySources ?? Array.Empty<WordReadBibliographySource>();
        MailMerge = mailMerge;
        FontTable = fontTable ?? Array.Empty<WordReadFontInfo>();
        AltChunks = altChunks ?? Array.Empty<WordReadAltChunk>();
        FootnoteProperties = footnoteProperties;
        EndnoteProperties = endnoteProperties;
    }

    /// <summary>Gets the document core metadata.</summary>
    public WordReadMetadata Metadata { get; }

    /// <summary>Gets top-level body paragraphs in document order.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }

    /// <summary>Gets top-level body tables in document order.</summary>
    public IReadOnlyList<WordReadTable> Tables { get; }

    /// <summary>Gets all bookmarks declared in the document body.</summary>
    public IReadOnlyList<WordReadBookmark> Bookmarks { get; }

    /// <summary>Gets all comments parsed from <c>word/comments.xml</c>.</summary>
    public IReadOnlyList<WordReadComment> Comments { get; }

    /// <summary>Gets all tracked insertions (<c>w:ins</c>) and deletions (<c>w:del</c>) in document order.</summary>
    public IReadOnlyList<WordReadTrackedChange> TrackedChanges { get; }

    /// <summary>Gets resolved header parts referenced via <c>word/_rels/document.xml.rels</c>.</summary>
    public IReadOnlyList<WordReadHeaderFooter> Headers { get; }

    /// <summary>Gets resolved footer parts referenced via <c>word/_rels/document.xml.rels</c>.</summary>
    public IReadOnlyList<WordReadHeaderFooter> Footers { get; }

    /// <summary>Gets the concatenated plain text of all body paragraphs.</summary>
    public string FullText { get; }

    /// <summary>Gets the primary section writing direction read from <c>w:sectPr</c>.</summary>
    public WordWritingDirection WritingDirection { get; }

    /// <summary>Gets all footnotes parsed from <c>word/footnotes.xml</c>.</summary>
    public IReadOnlyList<WordReadFootnote> Footnotes { get; }

    /// <summary>Gets all endnotes parsed from <c>word/endnotes.xml</c>.</summary>
    public IReadOnlyList<WordReadEndnote> Endnotes { get; }

    /// <summary>Gets all Structured Document Tag content controls (<c>w:sdt</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadContentControl> ContentControls { get; }

    /// <summary>Gets all Custom XML data parts read from <c>customXml/item*.xml</c>.</summary>
    public IReadOnlyList<WordReadCustomXmlPart> CustomXmlParts { get; }

    /// <summary>Gets all image drawings (<c>w:drawing</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadImage> Images { get; }

    /// <summary>Gets all text box contents (<c>w:txbxContent</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadTextBox> TextBoxes { get; }

    /// <summary>Gets all complex and simple Word fields found across document body paragraphs.</summary>
    public IReadOnlyList<WordReadField> Fields { get; }

    /// <summary>Gets all parsed document sections (<c>w:sectPr</c>) in document order.</summary>
    public IReadOnlyList<WordReadSection> Sections { get; }

    /// <summary>Gets all formatting/property revisions (<c>*PrChange</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadFormattingRevision> FormattingRevisions { get; }

    /// <summary>Gets comprehensive plain text combining body paragraphs, tables, headers, footers, footnotes, endnotes, comments, and text boxes.</summary>
    public string AllText { get; }

    /// <summary>Gets typed custom file properties parsed from <c>docProps/custom.xml</c>.</summary>
    public IReadOnlyList<DocumentCustomProperty> CustomProperties { get; }

    /// <summary>Gets extended application properties parsed from <c>docProps/app.xml</c>, if present.</summary>
    public DocumentExtendedProperties? ExtendedProperties { get; }

    /// <summary>Gets modern threaded comment metadata merged from <c>comments.xml</c>, <c>commentsExtended.xml</c>, <c>commentsIds.xml</c>, and <c>commentsExtensible.xml</c>.</summary>
    public IReadOnlyList<WordReadThreadedCommentInfo> ThreadedComments { get; }

    /// <summary>Gets author presence records parsed from <c>word/people.xml</c>.</summary>
    public IReadOnlyList<WordReadPerson> People { get; }

    /// <summary>Gets DrawingML shapes, text boxes, and shape groups (<c>wps:wsp</c>/<c>wpg:wgp</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadDrawingShape> Shapes { get; }

    /// <summary>Gets legacy Word form fields (<c>w:ffData</c>) found across document body paragraphs.</summary>
    public IReadOnlyList<WordReadLegacyFormField> LegacyFormFields { get; }

    /// <summary>Gets ECMA-376 bibliography sources (<c>b:Sources/b:Source</c>) found in Custom XML parts.</summary>
    public IReadOnlyList<WordReadBibliographySource> BibliographySources { get; }

    /// <summary>Gets native Mail Merge settings parsed from <c>word/settings.xml</c>, if present.</summary>
    public WordReadMailMergeSettings? MailMerge { get; }

    /// <summary>Gets font definitions parsed from <c>word/fontTable.xml</c>.</summary>
    public IReadOnlyList<WordReadFontInfo> FontTable { get; }

    /// <summary>Gets embedded <c>w:altChunk</c> references found in the document body.</summary>
    public IReadOnlyList<WordReadAltChunk> AltChunks { get; }

    /// <summary>Gets document-wide footnote properties parsed from <c>word/settings.xml</c> (<c>w:footnotePr</c>), if present.</summary>
    public WordReadNoteProperties? FootnoteProperties { get; }

    /// <summary>Gets document-wide endnote properties parsed from <c>word/settings.xml</c> (<c>w:endnotePr</c>), if present.</summary>
    public WordReadNoteProperties? EndnoteProperties { get; }
}
