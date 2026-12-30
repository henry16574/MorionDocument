using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Morion.Document.Word;

/// <summary>
/// Options for creating a modern threaded Word comment (<c>w:comment</c> + <c>w15:commentEx</c> + <c>w16cid:commentId</c> + <c>w16cex:commentExtensible</c>).
/// </summary>
public sealed class WordThreadedCommentOptions
{
    private readonly List<WordParagraphBuilder> _paragraphs = [];

    /// <summary>Gets or sets the comment author display name.</summary>
    public string Author { get; set; } = "Morion";

    /// <summary>Gets or sets optional author initials.</summary>
    public string? Initials { get; set; }

    /// <summary>Gets or sets optional user identifier stored in <c>word/people.xml</c> (<c>w15:presenceInfo/@w15:userId</c>).</summary>
    public string? UserId { get; set; }

    /// <summary>Gets or sets the presence provider identifier in <c>word/people.xml</c> (defaults to <c>"None"</c>).</summary>
    public string ProviderId { get; set; } = "None";

    /// <summary>Gets or sets the optional UTC timestamp for the comment.</summary>
    public DateTime? DateUtc { get; set; }

    /// <summary>Gets or sets plain-text comment content when <see cref="Paragraphs"/> is empty.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the comment thread is marked resolved (<c>w15:done="1"</c>).</summary>
    public bool IsResolved { get; set; }

    /// <summary>Gets or sets the optional parent comment ID when authoring a reply.</summary>
    public int? ParentCommentId { get; set; }

    /// <summary>Gets the rich multi-paragraph comment content.</summary>
    public IReadOnlyList<WordParagraphBuilder> Paragraphs => _paragraphs;

    /// <summary>Appends a richly formatted paragraph to this comment.</summary>
    public WordThreadedCommentOptions AddParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        _paragraphs.Add(p);
        return this;
    }

    /// <summary>Appends a plain-text paragraph to this comment.</summary>
    public WordThreadedCommentOptions AddParagraph(string text)
    {
        var p = new WordParagraphBuilder();
        p.AddText(text ?? string.Empty);
        _paragraphs.Add(p);
        return this;
    }
}

/// <summary>
/// Represents an author entry written to <c>word/people.xml</c> (<c>w15:person</c>).
/// </summary>
/// <param name="Author">The display name of the author (<c>w15:person/@w15:author</c>).</param>
/// <param name="UserId">The optional user identifier (<c>w15:presenceInfo/@w15:userId</c>).</param>
/// <param name="ProviderId">The presence provider identifier (<c>w15:presenceInfo/@w15:providerId</c>).</param>
public sealed record WordPersonEntry(
    string Author,
    string? UserId = null,
    string ProviderId = "None");

/// <summary>
/// Text wrapping modes for floating Word drawings (<c>wp:anchor</c>).
/// </summary>
public enum WordImageWrapStyle
{
    /// <summary>Inline with text (<c>wp:inline</c>).</summary>
    Inline = 0,

    /// <summary>Square text wrapping (<c>wp:wrapSquare</c>).</summary>
    Square = 1,

    /// <summary>Tight polygon text wrapping (<c>wp:wrapTight</c>).</summary>
    Tight = 2,

    /// <summary>Top and bottom wrapping (<c>wp:wrapTopAndBottom</c>).</summary>
    TopAndBottom = 3,

    /// <summary>Through polygon wrapping (<c>wp:wrapThrough</c>).</summary>
    Through = 4,

    /// <summary>Behind text (<c>wp:wrapNone</c> with <c>behindDoc="1"</c>).</summary>
    BehindText = 5,

    /// <summary>In front of text (<c>wp:wrapNone</c> with <c>behindDoc="0"</c>).</summary>
    InFrontOfText = 6
}

/// <summary>
/// Sides around which text flows for square, tight, and through wrapping (<c>@wrapText</c>).
/// </summary>
public enum WordImageWrapSide
{
    /// <summary>Wrap on both sides (<c>bothSides</c>).</summary>
    BothSides = 0,

    /// <summary>Wrap on left side only (<c>left</c>).</summary>
    Left = 1,

    /// <summary>Wrap on right side only (<c>right</c>).</summary>
    Right = 2,

    /// <summary>Wrap on largest available side (<c>largest</c>).</summary>
    Largest = 3
}

/// <summary>
/// Crop rectangle percentages (<c>0..100</c>) serialized to DrawingML <c>a:srcRect</c> (in 1/1000ths of a percent).
/// </summary>
/// <param name="LeftPercent">Percentage cropped from the left edge.</param>
/// <param name="TopPercent">Percentage cropped from the top edge.</param>
/// <param name="RightPercent">Percentage cropped from the right edge.</param>
/// <param name="BottomPercent">Percentage cropped from the bottom edge.</param>
public sealed record WordImageCrop(
    double LeftPercent = 0.0,
    double TopPercent = 0.0,
    double RightPercent = 0.0,
    double BottomPercent = 0.0)
{
    internal bool HasCrop => LeftPercent != 0.0 || TopPercent != 0.0 || RightPercent != 0.0 || BottomPercent != 0.0;
}

/// <summary>
/// Anchor positioning and text-wrapping layout options for floating Word images and DrawingML shapes (<c>wp:anchor</c>).
/// </summary>
public sealed class WordFloatingImageLayout
{
    /// <summary>Gets or sets the wrapping style.</summary>
    public WordImageWrapStyle WrapStyle { get; set; } = WordImageWrapStyle.Square;

    /// <summary>Gets or sets the wrapping side for square, tight, or through layouts.</summary>
    public WordImageWrapSide WrapSide { get; set; } = WordImageWrapSide.BothSides;

    /// <summary>Gets or sets horizontal offset from <see cref="HorizontalRelativeFrom"/> in inches.</summary>
    public double HorizontalOffsetInches
    {
        get;
        set
        {
            if (!double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Horizontal offset must be finite.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets vertical offset from <see cref="VerticalRelativeFrom"/> in inches.</summary>
    public double VerticalOffsetInches
    {
        get;
        set
        {
            if (!double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Vertical offset must be finite.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets the OOXML horizontal positioning reference (<c>column</c>, <c>margin</c>, <c>page</c>, <c>character</c>).</summary>
    public string HorizontalRelativeFrom { get; set; } = "column";

    /// <summary>Gets or sets the OOXML vertical positioning reference (<c>paragraph</c>, <c>margin</c>, <c>page</c>, <c>line</c>).</summary>
    public string VerticalRelativeFrom { get; set; } = "paragraph";

    /// <summary>Gets or sets top distance from surrounding text in inches.</summary>
    public double DistTopInches
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Distance from text must be a non-negative finite number.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets bottom distance from surrounding text in inches.</summary>
    public double DistBottomInches
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Distance from text must be a non-negative finite number.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets left distance from surrounding text in inches.</summary>
    public double DistLeftInches
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Distance from text must be a non-negative finite number.");
            }

            field = value;
        }
    } = 0.125;

    /// <summary>Gets or sets right distance from surrounding text in inches.</summary>
    public double DistRightInches
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Distance from text must be a non-negative finite number.");
            }

            field = value;
        }
    } = 0.125;

    /// <summary>Gets or sets whether overlapping drawings are allowed.</summary>
    public bool AllowOverlap { get; set; } = true;
}

/// <summary>
/// Built-in DrawingML preset geometry kinds for WordprocessingML shapes (<c>wps:wsp</c>).
/// </summary>
public enum WordDrawingShapePreset
{
    /// <summary>Rectangle (<c>rect</c>).</summary>
    Rectangle = 0,

    /// <summary>Rounded rectangle (<c>roundRect</c>).</summary>
    RoundedRectangle = 1,

    /// <summary>Ellipse / oval (<c>ellipse</c>).</summary>
    Ellipse = 2,

    /// <summary>Diamond (<c>diamond</c>).</summary>
    Diamond = 3,

    /// <summary>Isosceles triangle (<c>triangle</c>).</summary>
    Triangle = 4,

    /// <summary>Right-pointing block arrow (<c>rightArrow</c>).</summary>
    RightArrow = 5,

    /// <summary>Left-pointing block arrow (<c>leftArrow</c>).</summary>
    LeftArrow = 6,

    /// <summary>Wedge rectangle callout (<c>wedgeRoundRectCallout</c>).</summary>
    Callout = 7,

    /// <summary>Five-point star (<c>star5</c>).</summary>
    Star5 = 8,

    /// <summary>Cloud callout shape (<c>cloud</c>).</summary>
    Cloud = 9
}

/// <summary>
/// Definition of a DrawingML WordprocessingML shape or text box (<c>mc:AlternateContent</c> / <c>wps:wsp</c> with VML fallback).
/// </summary>
public sealed class WordDrawingShapeDefinition
{
    private readonly List<WordParagraphBuilder> _paragraphs = [];

    /// <summary>Gets or sets the shape display name (<c>wp:docPr/@name</c>).</summary>
    public string Name { get; set; } = "Shape";

    /// <summary>Gets or sets the preset geometry kind.</summary>
    public WordDrawingShapePreset Preset { get; set; } = WordDrawingShapePreset.Rectangle;

    /// <summary>Gets or sets the shape width in inches.</summary>
    public double WidthInches { get; set; } = 2.0;

    /// <summary>Gets or sets the shape height in inches.</summary>
    public double HeightInches { get; set; } = 1.0;

    /// <summary>Gets or sets the horizontal offset inside a parent shape group in inches.</summary>
    public double GroupOffsetXInches { get; set; }

    /// <summary>Gets or sets the vertical offset inside a parent shape group in inches.</summary>
    public double GroupOffsetYInches { get; set; }

    /// <summary>Gets or sets the optional solid fill 6-digit RGB hex color.</summary>
    public string? FillColorHex { get; set; } = "E8F0FE";

    /// <summary>Gets or sets the optional outline stroke 6-digit RGB hex color.</summary>
    public string? BorderColorHex { get; set; } = "0F6CBD";

    /// <summary>Gets or sets the outline stroke width in points.</summary>
    public double BorderWidthPt { get; set; } = 1.0;

    /// <summary>Gets or sets whether this shape is marked as a text box (<c>wps:cNvSpPr/@txBox="1"</c>).</summary>
    public bool IsTextBox { get; set; } = true;

    /// <summary>Gets or sets plain text shown inside the shape when <see cref="Paragraphs"/> is empty.</summary>
    public string? Text { get; set; }

    /// <summary>Gets or sets optional floating anchor layout; <see langword="null"/> emits an inline drawing.</summary>
    public WordFloatingImageLayout? FloatingLayout { get; set; }

    /// <summary>Gets or sets vertical alignment of text inside the shape body (<c>t</c>, <c>ctr</c>, <c>b</c>).</summary>
    public VerticalAlignment VerticalTextAlignment { get; set; } = VerticalAlignment.Middle;

    /// <summary>Gets rich paragraphs rendered inside <c>wps:txbx/w:txbxContent</c>.</summary>
    public IReadOnlyList<WordParagraphBuilder> Paragraphs => _paragraphs;

    /// <summary>Appends a richly formatted paragraph inside the shape text box.</summary>
    public WordDrawingShapeDefinition AddParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        _paragraphs.Add(p);
        return this;
    }

    /// <summary>Configures floating wrap positioning for this shape.</summary>
    public WordDrawingShapeDefinition Floating(Action<WordFloatingImageLayout> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        FloatingLayout ??= new WordFloatingImageLayout();
        configure(FloatingLayout);
        return this;
    }
}

/// <summary>
/// Definition of a DrawingML WordprocessingML shape group (<c>wpg:wgp</c>) containing child shapes.
/// </summary>
public sealed class WordDrawingShapeGroupDefinition
{
    private readonly List<WordDrawingShapeDefinition> _shapes = [];

    /// <summary>Gets or sets the shape group display name.</summary>
    public string Name { get; set; } = "ShapeGroup";

    /// <summary>Gets or sets the group width in inches.</summary>
    public double WidthInches { get; set; } = 4.0;

    /// <summary>Gets or sets the group height in inches.</summary>
    public double HeightInches { get; set; } = 1.5;

    /// <summary>Gets or sets optional floating layout; <see langword="null"/> emits an inline group.</summary>
    public WordFloatingImageLayout? FloatingLayout { get; set; }

    /// <summary>Gets child shapes contained inside this group.</summary>
    public IReadOnlyList<WordDrawingShapeDefinition> Shapes => _shapes;

    /// <summary>Adds a child shape to the group.</summary>
    public WordDrawingShapeGroupDefinition AddShape(Action<WordDrawingShapeDefinition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var shape = new WordDrawingShapeDefinition();
        configure(shape);
        _shapes.Add(shape);
        return this;
    }

    /// <summary>Adds an existing child shape definition to the group.</summary>
    public WordDrawingShapeGroupDefinition AddShape(WordDrawingShapeDefinition shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        _shapes.Add(shape);
        return this;
    }
}

/// <summary>
/// Numbering restart policy for footnotes and endnotes (<c>w:numRestart</c>).
/// </summary>
public enum WordNoteNumberRestart
{
    /// <summary>Continuous numbering across the document (<c>continuous</c>).</summary>
    Continuous = 0,

    /// <summary>Restart numbering at each section (<c>eachSect</c>).</summary>
    EachSection = 1,

    /// <summary>Restart numbering at each page (<c>eachPage</c>, footnotes only).</summary>
    EachPage = 2
}

/// <summary>
/// Footnote placement location (<c>w:footnotePr/w:pos</c>).
/// </summary>
public enum WordFootnotePosition
{
    /// <summary>Bottom of each page (<c>pageBottom</c>).</summary>
    PageBottom = 0,

    /// <summary>Immediately beneath text (<c>beneathText</c>).</summary>
    BeneathText = 1,

    /// <summary>End of section (<c>sectEnd</c>).</summary>
    SectionEnd = 2,

    /// <summary>End of document (<c>docEnd</c>).</summary>
    DocumentEnd = 3
}

/// <summary>
/// Endnote placement location (<c>w:endnotePr/w:pos</c>).
/// </summary>
public enum WordEndnotePosition
{
    /// <summary>End of document (<c>docEnd</c>).</summary>
    DocumentEnd = 0,

    /// <summary>End of section (<c>sectEnd</c>).</summary>
    SectionEnd = 1
}

/// <summary>
/// Configuration for <c>w:footnotePr</c> or <c>w:endnotePr</c> (document-wide in <c>word/settings.xml</c> or per-section in <c>w:sectPr</c>).
/// </summary>
public sealed class WordNotePropertiesOptions
{
    /// <summary>Gets or sets the footnote placement position (ignored for endnotes).</summary>
    public WordFootnotePosition? FootnotePosition { get; set; }

    /// <summary>Gets or sets the endnote placement position (ignored for footnotes).</summary>
    public WordEndnotePosition? EndnotePosition { get; set; }

    /// <summary>Gets or sets the numbering format (<c>w:numFmt</c>).</summary>
    public WordPageNumberingFormat NumberFormat { get; set; } = WordPageNumberingFormat.Decimal;

    /// <summary>Gets or sets the starting note number (<c>w:numStart</c>).</summary>
    public int StartNumber { get; set; } = 1;

    /// <summary>Gets or sets the numbering restart rule (<c>w:numRestart</c>).</summary>
    public WordNoteNumberRestart RestartRule { get; set; } = WordNoteNumberRestart.Continuous;

    internal WordNotePropertiesOptions Clone() => new()
    {
        FootnotePosition = FootnotePosition,
        EndnotePosition = EndnotePosition,
        NumberFormat = NumberFormat,
        StartNumber = StartNumber,
        RestartRule = RestartRule
    };
}

/// <summary>
/// Custom list numbering definition supporting custom <c>w:numFmt</c> patterns and picture bullets (<c>w:numPicBullet</c>).
/// </summary>
public sealed class WordCustomNumberingDefinition
{
    /// <summary>Gets or sets the OOXML <c>w:numFmt/@w:val</c> value (for example <c>decimal</c>, <c>upperRoman</c>, <c>decimalZero</c>, <c>cardinalText</c>, <c>bullet</c>, or <c>custom</c>).</summary>
    public string NumberFormat { get; set; } = "decimal";

    /// <summary>Gets or sets the optional <c>w:numFmt/@w:format</c> custom pattern when <see cref="NumberFormat"/> is <c>"custom"</c> (for example <c>"0001"</c>).</summary>
    public string? CustomFormatPattern { get; set; }

    /// <summary>Gets or sets the level display text (<c>w:lvlText/@w:val</c>, for example <c>"ITEM-%1."</c>).</summary>
    public string LevelText { get; set; } = "%1.";

    /// <summary>Gets or sets the starting value (<c>w:start/@w:val</c>).</summary>
    public int StartAt { get; set; } = 1;

    /// <summary>Gets or sets optional picture bullet image bytes (PNG/JPEG/GIF) serialized to <c>w:numPicBullet</c>.</summary>
    public byte[]? PictureBulletBytes { get; set; }

    /// <summary>Gets or sets the square size of the picture bullet in points (defaults to <c>10</c>).</summary>
    public double PictureBulletSizePt
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Picture bullet size must be a positive finite number.");
            }

            field = value;
        }
    } = 10.0;

    /// <summary>Gets or sets the left indent in points (defaults to <c>36</c>).</summary>
    public double IndentLeftPt
    {
        get;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Left indent must be a non-negative finite number.");
            }

            field = value;
        }
    } = 36.0;
}

/// <summary>
/// Font table entry serialized into <c>word/fontTable.xml</c> (<c>w:font</c>).
/// </summary>
/// <param name="Name">Font family name (<c>w:font/@w:name</c>).</param>
/// <param name="CharsetHex">Two-character hex charset code (<c>w:charset/@w:val</c>, e.g. <c>"00"</c>).</param>
/// <param name="Family">Font family classification (<c>swiss</c>, <c>roman</c>, <c>modern</c>, <c>decorative</c>, <c>script</c>, <c>auto</c>).</param>
/// <param name="Pitch">Font pitch (<c>variable</c>, <c>fixed</c>, <c>default</c>).</param>
/// <param name="Panose1Hex">Optional 20-hex-character PANOSE-1 value (<c>w:panose1/@w:val</c>).</param>
public sealed record WordFontTableEntry(
    string Name,
    string CharsetHex = "00",
    string Family = "swiss",
    string Pitch = "variable",
    string? Panose1Hex = null);

/// <summary>
/// Embedded content format supported by <c>w:altChunk</c> (<c>AlternativeFormatImportPart</c>).
/// </summary>
public enum WordAltChunkFormat
{
    /// <summary>HTML fragment/document (<c>text/html</c>).</summary>
    Html = 0,

    /// <summary>Rich Text Format (<c>application/rtf</c>).</summary>
    Rtf = 1,

    /// <summary>Embedded WordprocessingML package (<c>application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml</c>).</summary>
    Docx = 2,

    /// <summary>Plain UTF-8 text (<c>text/plain</c>).</summary>
    PlainText = 3
}

/// <summary>
/// Native Word Mail Merge main document type (<c>w:mailMerge/w:mainDocumentType</c>).
/// </summary>
public enum WordMailMergeMainDocumentType
{
    /// <summary>Form letters (<c>formLetters</c>).</summary>
    FormLetters = 0,

    /// <summary>Mailing labels (<c>mailingLabels</c>).</summary>
    MailingLabels = 1,

    /// <summary>Envelopes (<c>envelopes</c>).</summary>
    Envelopes = 2,

    /// <summary>Catalog / directory (<c>catalog</c>).</summary>
    Catalog = 3,

    /// <summary>Email merge (<c>email</c>).</summary>
    Email = 4,

    /// <summary>Fax merge (<c>fax</c>).</summary>
    Fax = 5
}

/// <summary>
/// Native Word Mail Merge data source type (<c>w:mailMerge/w:dataType</c>).
/// </summary>
public enum WordMailMergeDataType
{
    /// <summary>Native Word/Office source (<c>native</c>).</summary>
    Native = 0,

    /// <summary>ODBC data source (<c>odbc</c>).</summary>
    Odbc = 1,

    /// <summary>Spreadsheet data source (<c>spreadsheet</c>).</summary>
    Spreadsheet = 2,

    /// <summary>Delimited text file (<c>textFile</c>).</summary>
    TextFile = 3,

    /// <summary>Query source (<c>query</c>).</summary>
    Query = 4,

    /// <summary>Database source (<c>database</c>).</summary>
    Database = 5
}

/// <summary>
/// Native Word Mail Merge settings written to <c>word/settings.xml</c> (<c>w:mailMerge</c>).
/// </summary>
public sealed class WordMailMergeOptions
{
    /// <summary>Gets or sets the main document type.</summary>
    public WordMailMergeMainDocumentType MainDocumentType { get; set; } = WordMailMergeMainDocumentType.FormLetters;

    /// <summary>Gets or sets the mail merge data source type.</summary>
    public WordMailMergeDataType DataType { get; set; } = WordMailMergeDataType.Native;

    /// <summary>Gets or sets the external data source path or URI referenced via <c>w:dataSource/@r:id</c>.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mail merge data sources may be relative paths, UNC paths, or external URIs.")]
    public string? DataSourceUri { get; set; }

    /// <summary>Gets or sets the SQL or sheet selection query (<c>w:query/@w:val</c>).</summary>
    public string? Query { get; set; }

    /// <summary>Gets or sets the optional data source connection string (<c>w:connectString/@w:val</c>).</summary>
    public string? ConnectString { get; set; }

    /// <summary>Gets or sets whether the document links to an external query (<c>w:linkToQuery</c>).</summary>
    public bool LinkToQuery { get; set; }

    /// <summary>Gets or sets whether blank lines from empty merge fields are preserved (<c>w:doNotSuppressBlankLines</c>).</summary>
    public bool DoNotSuppressBlankLines { get; set; }

    /// <summary>Gets or sets whether merged preview data should be displayed (<c>w:viewMergedData</c>).</summary>
    public bool ViewMergedData { get; set; }
}

/// <summary>
/// Legacy Word form field kinds (<c>w:ffData</c>).
/// </summary>
public enum WordLegacyFormFieldKind
{
    /// <summary>Text input field (<c>w:textInput</c> / <c>FORMTEXT</c>).</summary>
    TextInput = 0,

    /// <summary>Check box field (<c>w:checkBox</c> / <c>FORMCHECKBOX</c>).</summary>
    CheckBox = 1,

    /// <summary>Drop-down list field (<c>w:ddList</c> / <c>FORMDROPDOWN</c>).</summary>
    DropDownList = 2
}

/// <summary>
/// Definition of a legacy Word form field (<c>w:fldChar/w:ffData</c>).
/// </summary>
public sealed class WordLegacyFormFieldDefinition
{
    private readonly List<string> _listEntries = [];

    /// <summary>Gets or sets the legacy form field kind.</summary>
    public WordLegacyFormFieldKind Kind { get; set; } = WordLegacyFormFieldKind.TextInput;

    /// <summary>Gets or sets the bookmark/field name (<c>w:ffData/w:name</c>).</summary>
    public string Name { get; set; } = "Field1";

    /// <summary>Gets or sets whether the field is enabled for user entry (<c>w:enabled</c>).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets whether dependent fields recalculate on exit (<c>w:calcOnExit</c>).</summary>
    public bool CalculateOnExit { get; set; }

    /// <summary>Gets or sets optional F1 help text (<c>w:helpText</c>).</summary>
    public string? HelpText { get; set; }

    /// <summary>Gets or sets optional status bar prompt text (<c>w:statusText</c>).</summary>
    public string? StatusText { get; set; }

    /// <summary>Gets or sets the default text for text inputs (<c>w:textInput/w:default</c>).</summary>
    public string? DefaultText { get; set; }

    /// <summary>Gets or sets the visible/current cached value for text inputs.</summary>
    public string? TextValue { get; set; }

    /// <summary>Gets or sets the optional maximum character length for text inputs (<c>w:textInput/w:maxLength</c>).</summary>
    public int? MaxLength { get; set; }

    /// <summary>Gets or sets the optional text format picture (<c>w:textInput/w:format</c>).</summary>
    public string? TextFormat { get; set; }

    /// <summary>Gets or sets whether a checkbox form field is checked (<c>w:checkBox/w:checked</c>).</summary>
    public bool Checked { get; set; }

    /// <summary>Gets or sets an optional explicit checkbox size in points; <see langword="null"/> emits <c>w:sizeAuto</c>.</summary>
    public double? CheckBoxSizePt
    {
        get;
        set
        {
            if (value.HasValue && (!double.IsFinite(value.Value) || value.Value < 0.0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Check box size must be a non-negative finite number.");
            }

            field = value;
        }
    }

    /// <summary>Gets or sets the zero-based selected index for drop-down form fields (<c>w:ddList/w:result</c>).</summary>
    public int SelectedIndex { get; set; }

    /// <summary>Gets the drop-down list entries (<c>w:ddList/w:listEntry</c>).</summary>
    public IReadOnlyList<string> ListEntries => _listEntries;

    /// <summary>Adds one or more entries to a drop-down form field.</summary>
    public WordLegacyFormFieldDefinition AddListEntries(params string[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        for (int i = 0; i < entries.Length; i++)
        {
            _listEntries.Add(entries[i] ?? string.Empty);
        }

        return this;
    }
}

/// <summary>
/// Bibliography source categories recognized by ECMA-376 (<c>b:SourceType</c>).
/// </summary>
public enum WordBibliographySourceType
{
    /// <summary>Book (<c>Book</c>).</summary>
    Book = 0,

    /// <summary>Journal article (<c>JournalArticle</c>).</summary>
    JournalArticle = 1,

    /// <summary>Article in a periodical (<c>ArticleInAPeriodical</c>).</summary>
    ArticleInAPeriodical = 2,

    /// <summary>Conference proceedings (<c>ConferenceProceedings</c>).</summary>
    ConferenceProceedings = 3,

    /// <summary>Technical report (<c>Report</c>).</summary>
    Report = 4,

    /// <summary>Website (<c>InternetSite</c>).</summary>
    InternetSite = 5,

    /// <summary>Document from website (<c>DocumentFromInternetSite</c>).</summary>
    DocumentFromInternetSite = 6,

    /// <summary>Miscellaneous source (<c>Misc</c>).</summary>
    Misc = 7
}

/// <summary>
/// Author person entry inside an ECMA-376 bibliography source (<c>b:Person</c>).
/// </summary>
/// <param name="First">Given/first name (<c>b:First</c>).</param>
/// <param name="Last">Family/last name (<c>b:Last</c>).</param>
/// <param name="Middle">Optional middle name (<c>b:Middle</c>).</param>
public sealed record WordBibliographyAuthor(string First, string Last, string? Middle = null);

/// <summary>
/// Bibliography source record serialized to <c>customXml/itemN.xml</c> (<c>b:Sources/b:Source</c>).
/// </summary>
public sealed class WordBibliographySource
{
    private readonly List<WordBibliographyAuthor> _authors = [];

    /// <summary>Initializes a new <see cref="WordBibliographySource"/>.</summary>
    public WordBibliographySource(string tag, string title, WordBibliographySourceType sourceType = WordBibliographySourceType.Book)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Tag = tag;
        Title = title;
        SourceType = sourceType;
    }

    /// <summary>Gets or sets the unique citation tag referenced by <c>CITATION &lt;Tag&gt;</c> fields (<c>b:Tag</c>).</summary>
    public string Tag { get; set; }

    /// <summary>Gets or sets the bibliography source type (<c>b:SourceType</c>).</summary>
    public WordBibliographySourceType SourceType { get; set; }

    /// <summary>Gets or sets the work title (<c>b:Title</c>).</summary>
    public string Title { get; set; }

    /// <summary>Gets or sets the publication year (<c>b:Year</c>).</summary>
    public string? Year { get; set; }

    /// <summary>Gets or sets the publication city (<c>b:City</c>).</summary>
    public string? City { get; set; }

    /// <summary>Gets or sets the publisher name (<c>b:Publisher</c>).</summary>
    public string? Publisher { get; set; }

    /// <summary>Gets or sets the journal name (<c>b:JournalName</c>).</summary>
    public string? JournalName { get; set; }

    /// <summary>Gets or sets the optional volume (<c>b:Volume</c>).</summary>
    public string? Volume { get; set; }

    /// <summary>Gets or sets the optional issue (<c>b:Issue</c>).</summary>
    public string? Issue { get; set; }

    /// <summary>Gets or sets the optional page range (<c>b:Pages</c>).</summary>
    public string? Pages { get; set; }

    /// <summary>Gets or sets the optional URL (<c>b:URL</c>).</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Bibliography URLs may be arbitrary strings.")]
    public string? Url { get; set; }

    /// <summary>Gets the ordered author list.</summary>
    public IReadOnlyList<WordBibliographyAuthor> Authors => _authors;

    /// <summary>Adds an author to this bibliography source.</summary>
    public WordBibliographySource AddAuthor(string first, string last, string? middle = null)
    {
        _authors.Add(new WordBibliographyAuthor(first ?? string.Empty, last ?? string.Empty, middle));
        return this;
    }
}

/// <summary>
/// Word 2010+ run text glow effect (<c>w14:glow</c>).
/// </summary>
/// <param name="RadiusPt">Glow radius in points (<c>w14:rad</c> in EMUs).</param>
/// <param name="ColorHex">Glow RGB hex color (<c>w14:srgbClr/@w14:val</c>).</param>
/// <param name="AlphaPercent">Opacity percentage (<c>0..100</c>).</param>
public sealed record WordTextGlowEffect(double RadiusPt, string ColorHex, double AlphaPercent = 40.0);

/// <summary>
/// Word 2010+ run text drop-shadow effect (<c>w14:shadow</c>).
/// </summary>
/// <param name="BlurRadiusPt">Shadow blur radius in points.</param>
/// <param name="DistancePt">Shadow offset distance in points.</param>
/// <param name="DirectionDegrees">Shadow direction angle in degrees (<c>0..360</c>).</param>
/// <param name="ColorHex">Shadow RGB hex color.</param>
/// <param name="AlphaPercent">Shadow opacity percentage (<c>0..100</c>).</param>
public sealed record WordTextShadowEffect(
    double BlurRadiusPt = 4.0,
    double DistancePt = 3.0,
    double DirectionDegrees = 45.0,
    string ColorHex = "000000",
    double AlphaPercent = 43.0);

/// <summary>
/// Word 2010+ run text reflection effect (<c>w14:reflection</c>).
/// </summary>
/// <param name="BlurRadiusPt">Reflection blur radius in points.</param>
/// <param name="StartAlphaPercent">Starting opacity percentage (<c>0..100</c>).</param>
/// <param name="EndAlphaPercent">Ending opacity percentage (<c>0..100</c>).</param>
/// <param name="EndPositionPercent">Ending gradient stop percentage (<c>0..100</c>).</param>
/// <param name="DistancePt">Reflection offset distance in points.</param>
public sealed record WordTextReflectionEffect(
    double BlurRadiusPt = 0.5,
    double StartAlphaPercent = 50.0,
    double EndAlphaPercent = 0.3,
    double EndPositionPercent = 55.0,
    double DistancePt = 0.0);

/// <summary>
/// Container of Word 2010+ (<c>w14</c>) typography effects attached to a <see cref="WordRunBuilder"/>.
/// </summary>
public sealed class WordRunTextEffects
{
    /// <summary>Gets or sets the optional glow effect (<c>w14:glow</c>).</summary>
    public WordTextGlowEffect? Glow { get; set; }

    /// <summary>Gets or sets the optional shadow effect (<c>w14:shadow</c>).</summary>
    public WordTextShadowEffect? Shadow { get; set; }

    /// <summary>Gets or sets the optional reflection effect (<c>w14:reflection</c>).</summary>
    public WordTextReflectionEffect? Reflection { get; set; }

    internal bool HasAny => Glow is not null || Shadow is not null || Reflection is not null;
}

internal sealed record WordDrawingShapeBlock(WordDrawingShapeDefinition Shape) : WordBlock;
internal sealed record WordDrawingShapeGroupBlock(WordDrawingShapeGroupDefinition Group) : WordBlock;
internal sealed record WordAltChunkBlock(WordAltChunkFormat Format, byte[] ContentBytes) : WordBlock;

internal sealed record WordRichNoteEntry(int Id, IReadOnlyList<WordParagraphBuilder> Paragraphs);

internal sealed record WordRichCommentEntry(
    int Id,
    string Author,
    string Initials,
    DateTime DateUtc,
    IReadOnlyList<WordParagraphBuilder> Paragraphs,
    string ParaId,
    string DurableId,
    string? ParentParaId,
    bool IsResolved,
    string? UserId,
    string ProviderId);

internal sealed record WordResolvedCustomNumbering(
    int AbstractNumId,
    int NumId,
    WordCustomNumberingDefinition Definition);
