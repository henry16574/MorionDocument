using System;

namespace Morion.Document.Word;

/// <summary>
/// Categorizes a native OOXML WordprocessingML tracked change revision element
/// (<c>w:ins</c>, <c>w:del</c>, <c>w:moveFrom</c>, <c>w:moveTo</c>, paragraph mark revisions, or <c>*PrChange</c>).
/// </summary>
public enum WordRevisionKind
{
    /// <summary>Tracked insertion (<c>&lt;w:ins&gt;</c>).</summary>
    Insertion = 0,

    /// <summary>Tracked deletion (<c>&lt;w:del&gt;</c>).</summary>
    Deletion = 1,

    /// <summary>Tracked move source (<c>&lt;w:moveFrom&gt;</c>).</summary>
    MoveFrom = 2,

    /// <summary>Tracked move destination (<c>&lt;w:moveTo&gt;</c>).</summary>
    MoveTo = 3,

    /// <summary>Tracked formatting/property revision (<c>rPrChange</c>, <c>pPrChange</c>, <c>tblPrChange</c>, <c>trPrChange</c>, <c>tcPrChange</c>, <c>sectPrChange</c>, or <c>tblGridChange</c>).</summary>
    FormatChange = 4,

    /// <summary>Tracked paragraph mark insertion (<c>&lt;w:pPr&gt;&lt;w:rPr&gt;&lt;w:ins/&gt;</c>).</summary>
    ParagraphMarkInsertion = 5,

    /// <summary>Tracked paragraph mark deletion (<c>&lt;w:pPr&gt;&lt;w:rPr&gt;&lt;w:del/&gt;</c>).</summary>
    ParagraphMarkDeletion = 6
}

/// <summary>
/// Represents a single native OOXML WordprocessingML tracked revision read from a Word document
/// (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML).
/// </summary>
/// <param name="Id">Unique revision identifier (<c>w:id</c>).</param>
/// <param name="Kind">Classification of this revision.</param>
/// <param name="ParagraphIndex">Zero-based body paragraph index (<c>-1</c> if located outside top-level body paragraphs).</param>
/// <param name="Text">Inserted, deleted, moved, or affected plain text payload.</param>
/// <param name="Author">Revision author (<c>w:author</c>).</param>
/// <param name="DateUtc">Revision UTC timestamp (<c>w:date</c>).</param>
/// <param name="PropertyChangeElement">Optional OOXML local element name for <see cref="WordRevisionKind.FormatChange"/> or paragraph-mark revisions (for example, <c>"rPrChange"</c> or <c>"sectPrChange"</c>).</param>
public sealed record WordTrackedRevision(
    string Id,
    WordRevisionKind Kind,
    int ParagraphIndex,
    string Text,
    string Author,
    DateTimeOffset DateUtc,
    string? PropertyChangeElement = null);

/// <summary>
/// Specifies an accept or reject decision targeting a specific tracked revision by its <c>w:id</c>.
/// </summary>
/// <param name="RevisionId">The <see cref="WordTrackedRevision.Id"/> (<c>w:id</c>) to resolve.</param>
/// <param name="Accept">When <see langword="true"/>, accepts the revision; when <see langword="false"/>, rejects it.</param>
public sealed record WordRevisionDecision(
    string RevisionId,
    bool Accept);
