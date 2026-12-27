using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>Target ISO archival or accessibility conformance profile checked by <see cref="PdfConformanceAuditor"/>.</summary>
public enum PdfConformanceProfile
{
    /// <summary>ISO 19005-2 PDF/A-2b (basic visual reproducibility).</summary>
    PdfA2b = 0,
    /// <summary>ISO 19005-2 PDF/A-2u (visual reproducibility plus Unicode text mapping).</summary>
    PdfA2u = 1,
    /// <summary>ISO 19005-2 PDF/A-2a (accessible tagged PDF/A-2).</summary>
    PdfA2a = 2,
    /// <summary>ISO 19005-3 PDF/A-3b (allows arbitrary associated file attachments).</summary>
    PdfA3b = 3,
    /// <summary>ISO 19005-3 PDF/A-3u (allows attachments plus Unicode text mapping).</summary>
    PdfA3u = 4,
    /// <summary>ISO 19005-3 PDF/A-3a (accessible tagged PDF/A-3 with associated files).</summary>
    PdfA3a = 5,
    /// <summary>ISO 14289-1 PDF/UA-1 (Universal Accessibility).</summary>
    PdfUa1 = 6,
    /// <summary>ISO 19005-1 PDF/A-1b (PDF 1.4 visual reproducibility, no transparency).</summary>
    PdfA1b = 7,
    /// <summary>ISO 19005-1 PDF/A-1a (accessible tagged PDF/A-1).</summary>
    PdfA1a = 8,
    /// <summary>ISO 19005-4 PDF/A-4 (PDF 2.0 archival conformance).</summary>
    PdfA4 = 9,
    /// <summary>ISO 19005-4 PDF/A-4f (PDF/A-4 with arbitrary associated file attachments).</summary>
    PdfA4f = 10,
    /// <summary>ISO 19005-4 PDF/A-4e (PDF/A-4 engineering profile).</summary>
    PdfA4e = 11,
    /// <summary>ISO 14289-2 PDF/UA-2 (PDF 2.0 Universal Accessibility with standard structure namespace).</summary>
    PdfUa2 = 12
}

/// <summary>Severity level of a conformance audit finding.</summary>
public enum PdfConformanceSeverity
{
    /// <summary>Informational diagnostic observation.</summary>
    Info = 0,
    /// <summary>Recommended best-practice item that may affect strict validators.</summary>
    Warning = 1,
    /// <summary>Mandatory specification violation causing non-compliance.</summary>
    Error = 2
}

/// <summary>Single diagnostic finding produced while auditing a PDF against an ISO conformance profile.</summary>
/// <param name="RuleId">Deterministic rule identifier (for example <c>PDFA-OI-001</c> or <c>PDFUA-STRUCT-001</c>).</param>
/// <param name="Severity">Severity classification of the finding.</param>
/// <param name="Category">Logical subsystem category (Metadata, Fonts, Structure, Security, Attachments, Color).</param>
/// <param name="Message">Human-readable diagnostic description of the finding.</param>
/// <param name="PageNumber">Optional 1-based page number where the finding occurred.</param>
public sealed record PdfConformanceFinding(
    string RuleId,
    PdfConformanceSeverity Severity,
    string Category,
    string Message,
    int? PageNumber = null);

/// <summary>Represents a Tagged PDF logical structure node parsed from catalog <c>/StructTreeRoot</c>.</summary>
/// <param name="Role">Structure element role name (for example <c>Document</c>, <c>H1</c>, <c>P</c>, <c>Table</c>, or <c>Figure</c>).</param>
/// <param name="AltText">Optional alternate description (<c>/Alt</c>).</param>
/// <param name="ActualText">Optional actual text (<c>/ActualText</c>).</param>
/// <param name="Language">Optional natural language tag (<c>/Lang</c>).</param>
/// <param name="Depth">Zero-based nesting depth beneath <c>/StructTreeRoot</c>.</param>
public sealed record PdfStructureElementInfo(
    string Role,
    string? AltText,
    string? ActualText,
    string? Language,
    int Depth);

/// <summary>Full inspection summary produced by <see cref="PdfConformanceAuditor"/> for a PDF binary.</summary>
/// <param name="Profile">Requested conformance profile.</param>
/// <param name="IsCompliant"><see langword="true"/> when zero <see cref="PdfConformanceSeverity.Error"/> findings occurred.</param>
/// <param name="ErrorCount">Total count of error-level findings.</param>
/// <param name="WarningCount">Total count of warning-level findings.</param>
/// <param name="PageCount">Total page count observed in the PDF.</param>
/// <param name="HasXmpMetadata"><see langword="true"/> when catalog XMP <c>/Metadata</c> stream is present.</param>
/// <param name="HasOutputIntent"><see langword="true"/> when catalog <c>/OutputIntents</c> contains a PDF/A output intent.</param>
/// <param name="HasStructTreeRoot"><see langword="true"/> when catalog <c>/StructTreeRoot</c> is present.</param>
/// <param name="HasMarkInfoMarked"><see langword="true"/> when catalog <c>/MarkInfo &lt;&lt; /Marked true &gt;&gt;</c> is present.</param>
/// <param name="HasLang"><see langword="true"/> when catalog <c>/Lang</c> specifies a non-empty BCP-47 tag.</param>
/// <param name="DisplayDocTitle"><see langword="true"/> when catalog <c>/ViewerPreferences /DisplayDocTitle</c> is <see langword="true"/>.</param>
/// <param name="IsEncrypted"><see langword="true"/> when trailer <c>/Encrypt</c> is present.</param>
/// <param name="HasNonEmbeddedFonts"><see langword="true"/> when any page references an unembedded non-Type3 font.</param>
/// <param name="IsLinearized"><see langword="true"/> when a Fast Web View linearization dictionary is detected.</param>
/// <param name="Findings">Ordered list of diagnostic findings discovered during auditing.</param>
public sealed record PdfConformanceAuditReport(
    PdfConformanceProfile Profile,
    bool IsCompliant,
    int ErrorCount,
    int WarningCount,
    int PageCount,
    bool HasXmpMetadata,
    bool HasOutputIntent,
    bool HasStructTreeRoot,
    bool HasMarkInfoMarked,
    bool HasLang,
    bool DisplayDocTitle,
    bool IsEncrypted,
    bool HasNonEmbeddedFonts,
    bool IsLinearized,
    IReadOnlyList<PdfConformanceFinding> Findings);
