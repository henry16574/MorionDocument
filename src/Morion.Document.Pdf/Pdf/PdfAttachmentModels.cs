using System;

namespace Morion.Document.Pdf;

/// <summary>Target ISO PDF/A archival conformance profile.</summary>
public enum PdfAConformanceLevel
{
    /// <summary>Standard PDF 1.7 / 2.0 output without PDF/A archival constraints.</summary>
    None = 0,

    /// <summary>ISO 19005-1 PDF/A-1b archival compliance (PDF 1.4, classic xref, zero transparency, embedded fonts, sRGB OutputIntent, no attachments).</summary>
    PdfA1b = 1,

    /// <summary>ISO 19005-2 PDF/A-2b archival compliance (embedded fonts, sRGB OutputIntent, no encryption, PDF-only attachments if any).</summary>
    PdfA2b = 2,

    /// <summary>ISO 19005-3 PDF/A-3b archival compliance (adds <c>/AFRelationship</c> associated arbitrary file attachments).</summary>
    PdfA3b = 3,

    /// <summary>ISO 19005-2 PDF/A-2u archival compliance (Level B + mandatory Unicode CMap mapping for all glyphs).</summary>
    PdfA2u = 4,

    /// <summary>ISO 19005-2 PDF/A-2a archival compliance (Level U + full Tagged PDF <c>/StructTreeRoot</c> &amp; semantic reading order).</summary>
    PdfA2a = 5,

    /// <summary>ISO 19005-3 PDF/A-3u archival compliance (Level B + Unicode mapping + arbitrary associated files).</summary>
    PdfA3u = 6,

    /// <summary>ISO 19005-3 PDF/A-3a archival compliance (Level U + arbitrary associated files + full Tagged PDF <c>/StructTreeRoot</c>).</summary>
    PdfA3a = 7,

    /// <summary>ISO 19005-1 PDF/A-1a archival compliance (PDF/A-1b + full Tagged PDF <c>/StructTreeRoot</c> &amp; Unicode mapping).</summary>
    PdfA1a = 8,

    /// <summary>ISO 19005-4 PDF/A-4 archival compliance (PDF 2.0, embedded fonts, Unicode CMaps, sRGB OutputIntent).</summary>
    PdfA4 = 9,

    /// <summary>ISO 19005-4 PDF/A-4f archival compliance (PDF/A-4 allowing arbitrary associated <c>/AF</c> file attachments).</summary>
    PdfA4f = 10,

    /// <summary>ISO 19005-4 PDF/A-4e archival compliance (PDF/A-4 engineering profile supporting rich media / associated files).</summary>
    PdfA4e = 11
}

/// <summary>PDF/A-3 associated file relationship (<c>/AFRelationship</c>) values per ISO 19005-3.</summary>
public enum PdfAttachmentRelationship
{
    /// <summary>Represents the unspecified member.</summary>
    Unspecified = 0,
    /// <summary>Represents the source member.</summary>
    Source = 1,
    /// <summary>Represents the data member.</summary>
    Data = 2,
    /// <summary>Represents the alternative member.</summary>
    Alternative = 3,
    /// <summary>Represents the supplement member.</summary>
    Supplement = 4
}

/// <summary>Embedded file attachment payload stored inside PDF <c>/Names /EmbeddedFiles</c> and optional PDF/A-3 <c>/AF</c>.</summary>
public sealed record PdfFileAttachment(
    string FileName,
    byte[] Data,
    string MimeType = "application/octet-stream",
    string? Description = null,
    PdfAttachmentRelationship Relationship = PdfAttachmentRelationship.Data,
    DateTimeOffset? CreationDate = null);

/// <summary>Repetition policy when stamping overlay or underlay PDF pages onto a target document.</summary>
public enum PdfLayerRepeatMode
{
    /// <summary>Cycle through the overlay/underlay pages modulo source page count.</summary>
    RepeatCycle = 0,

    /// <summary>Match page N of overlay/underlay to page N of target, omitting pages beyond overlay count.</summary>
    ExactPagesOnly = 1,

    /// <summary>Use overlay page 0 on page 0 and clamp subsequent pages to the final overlay page.</summary>
    RepeatLast = 2
}

/// <summary>Options controlling <c>MorionDocument</c> PDF overlay/underlay composition.</summary>
public sealed class PdfPageLayerOptions
{
    /// <summary>Controls how overlay/underlay pages map across differing target page counts.</summary>
    public PdfLayerRepeatMode RepeatMode { get; init; } = PdfLayerRepeatMode.RepeatCycle;

    /// <summary>Uniform opacity applied to stamped layer (<c>0.01..1.0</c>, default <c>1.0</c>).</summary>
    public double Opacity { get; init; } = 1.0;

    /// <summary>Optional explicit 0-based target page indices; <see langword="null"/> applies to all target pages.</summary>
    public int[]? TargetPageIndices { get; init; }
}
