using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Morion.Document.Word;

/// <summary>
/// Represents modern Word threaded comment metadata merged from <c>word/comments.xml</c>,
/// <c>word/commentsExtended.xml</c> (<c>w15</c>), <c>word/commentsIds.xml</c> (<c>w16cid</c>),
/// and <c>word/commentsExtensible.xml</c> (<c>w16cex</c>).
/// </summary>
/// <param name="CommentId">The comment identifier (<c>w:comment/@w:id</c>).</param>
/// <param name="Author">The comment author name.</param>
/// <param name="Text">The concatenated text of the comment.</param>
/// <param name="ParaId">The Word 2010+ paragraph identifier (<c>w14:paraId</c>), if present.</param>
/// <param name="ParentParaId">The parent thread paragraph identifier (<c>w15:paraIdParent</c>), or <see langword="null"/> for root comments.</param>
/// <param name="ParentCommentId">The resolved parent comment identifier, if <paramref name="ParentParaId"/> matched another comment.</param>
/// <param name="IsResolved">Whether the comment thread is marked resolved (<c>w15:done="1"</c>).</param>
/// <param name="DurableId">The durable comment identifier (<c>w16cid:durableId</c>), if present.</param>
/// <param name="DateUtc">The UTC timestamp from <c>w16cex:dateUtc</c> or <c>w:comment/@w:date</c>, if present.</param>
/// <param name="Paragraphs">The structured paragraphs within this comment.</param>
public sealed record WordReadThreadedCommentInfo(
    string CommentId,
    string Author,
    string Text,
    string? ParaId,
    string? ParentParaId,
    string? ParentCommentId,
    bool IsResolved,
    string? DurableId,
    DateTime? DateUtc,
    IReadOnlyList<WordReadParagraph> Paragraphs);

/// <summary>
/// Represents an author entry parsed from <c>word/people.xml</c> (<c>w15:person</c>).
/// </summary>
/// <param name="Author">The author display name (<c>w15:person/@w15:author</c>).</param>
/// <param name="ProviderId">The presence provider identifier (<c>w15:presenceInfo/@w15:providerId</c>).</param>
/// <param name="UserId">The user identifier (<c>w15:presenceInfo/@w15:userId</c>).</param>
public sealed record WordReadPerson(
    string Author,
    string? ProviderId,
    string? UserId);

/// <summary>
/// Represents a parsed DrawingML shape, text box, or shape group (<c>wps:wsp</c> / <c>wpg:wgp</c>).
/// </summary>
/// <param name="Name">The shape or group display name (<c>wp:docPr/@name</c> or <c>wps:cNvPr/@name</c>).</param>
/// <param name="Preset">The DrawingML preset geometry name (<c>a:prstGeom/@prst</c>), or <c>"group"</c> for shape groups.</param>
/// <param name="IsTextBox">Whether the shape is flagged as a text box (<c>txBox="1"</c>) or contains <c>wps:txbx</c>.</param>
/// <param name="IsGroup">Whether this node represents a shape group (<c>wpg:wgp</c>).</param>
/// <param name="WidthInches">The width in inches, if available.</param>
/// <param name="HeightInches">The height in inches, if available.</param>
/// <param name="Text">The concatenated text inside the shape's text box, if any.</param>
/// <param name="FillColorHex">The 6-digit RGB solid fill hex color, if present.</param>
/// <param name="Children">Child shapes when <paramref name="IsGroup"/> is <see langword="true"/>.</param>
public sealed record WordReadDrawingShape(
    string Name,
    string? Preset,
    bool IsTextBox,
    bool IsGroup,
    double? WidthInches,
    double? HeightInches,
    string Text,
    string? FillColorHex,
    IReadOnlyList<WordReadDrawingShape> Children);

/// <summary>
/// Represents a parsed legacy Word form field (<c>w:fldChar/w:ffData</c>).
/// </summary>
/// <param name="Kind">The legacy form field kind (<c>TextInput</c>, <c>CheckBox</c>, or <c>DropDownList</c>).</param>
/// <param name="Name">The field name (<c>w:ffData/w:name/@w:val</c>).</param>
/// <param name="Enabled">Whether the field is enabled.</param>
/// <param name="DefaultText">The default text for text input fields, if present.</param>
/// <param name="TextValue">The visible cached field value, if present.</param>
/// <param name="MaxLength">The maximum character length for text inputs, if present.</param>
/// <param name="Checked">The checked state for checkbox fields, or <see langword="null"/> for other kinds.</param>
/// <param name="ListEntries">The available list items for drop-down fields.</param>
/// <param name="SelectedIndex">The zero-based selected index for drop-down fields, if present.</param>
public sealed record WordReadLegacyFormField(
    WordLegacyFormFieldKind Kind,
    string Name,
    bool Enabled,
    string? DefaultText,
    string? TextValue,
    int? MaxLength,
    bool? Checked,
    IReadOnlyList<string> ListEntries,
    int? SelectedIndex);

/// <summary>
/// Represents a parsed ECMA-376 bibliography source from <c>customXml/item*.xml</c> (<c>b:Sources/b:Source</c>).
/// </summary>
/// <param name="Tag">The unique citation tag (<c>b:Tag</c>).</param>
/// <param name="SourceType">The source type string (<c>b:SourceType</c>).</param>
/// <param name="Title">The source title (<c>b:Title</c>).</param>
/// <param name="Year">The publication year (<c>b:Year</c>), if present.</param>
/// <param name="City">The publication city (<c>b:City</c>), if present.</param>
/// <param name="Publisher">The publisher (<c>b:Publisher</c>), if present.</param>
/// <param name="Authors">The parsed author entries.</param>
public sealed record WordReadBibliographySource(
    string Tag,
    string? SourceType,
    string? Title,
    string? Year,
    string? City,
    string? Publisher,
    IReadOnlyList<WordBibliographyAuthor> Authors);

/// <summary>
/// Represents native Mail Merge settings parsed from <c>word/settings.xml</c> (<c>w:mailMerge</c>).
/// </summary>
/// <param name="MainDocumentType">The main document type (<c>w:mainDocumentType/@w:val</c>).</param>
/// <param name="DataType">The data source type (<c>w:dataType/@w:val</c>).</param>
/// <param name="DataSourceUri">The resolved external target of <c>w:dataSource/@r:id</c>, if present.</param>
/// <param name="Query">The query string (<c>w:query/@w:val</c>), if present.</param>
/// <param name="ConnectString">The connection string (<c>w:connectString/@w:val</c>), if present.</param>
/// <param name="LinkToQuery">Whether <c>w:linkToQuery</c> is enabled.</param>
public sealed record WordReadMailMergeSettings(
    string? MainDocumentType,
    string? DataType,
    [property: SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Mail merge data sources may be arbitrary paths or URIs.")]
    string? DataSourceUri,
    string? Query,
    string? ConnectString,
    bool LinkToQuery);

/// <summary>
/// Represents a font definition parsed from <c>word/fontTable.xml</c> (<c>w:font</c>).
/// </summary>
/// <param name="Name">The font family name (<c>w:font/@w:name</c>).</param>
/// <param name="Charset">The charset hex value (<c>w:charset/@w:val</c>), if present.</param>
/// <param name="Family">The font family classification (<c>w:family/@w:val</c>), if present.</param>
/// <param name="Pitch">The font pitch (<c>w:pitch/@w:val</c>), if present.</param>
public sealed record WordReadFontInfo(
    string Name,
    string? Charset,
    string? Family,
    string? Pitch);

/// <summary>
/// Represents an embedded <c>w:altChunk</c> (<c>AlternativeFormatImportPart</c>) reference found in <c>word/document.xml</c>.
/// </summary>
/// <param name="RelationshipId">The relationship ID (<c>w:altChunk/@r:id</c>).</param>
/// <param name="PartPath">The resolved OPC package path of the imported part, if resolvable.</param>
/// <param name="ContentType">The OPC content type of the imported part, if resolvable.</param>
public sealed record WordReadAltChunk(
    string RelationshipId,
    string? PartPath,
    string? ContentType);

/// <summary>
/// Represents footnote or endnote numbering/placement settings parsed from <c>w:footnotePr</c> or <c>w:endnotePr</c>.
/// </summary>
/// <param name="Position">The placement position (<c>w:pos/@w:val</c>), if specified.</param>
/// <param name="NumberFormat">The numbering format (<c>w:numFmt/@w:val</c>), if specified.</param>
/// <param name="StartNumber">The starting note number (<c>w:numStart/@w:val</c>), if specified.</param>
/// <param name="RestartRule">The numbering restart policy (<c>w:numRestart/@w:val</c>), if specified.</param>
public sealed record WordReadNoteProperties(
    string? Position,
    string? NumberFormat,
    int? StartNumber,
    string? RestartRule);
