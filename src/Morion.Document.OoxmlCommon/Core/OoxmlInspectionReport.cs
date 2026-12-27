using System.Collections.Generic;

namespace Morion.Document;

/// <summary>
/// Summary report produced by <c>MorionDocument.Inspect(string)</c>.
/// </summary>
public sealed class OoxmlInspectionReport
{
    /// <summary>Initializes a new instance of <see cref="OoxmlInspectionReport"/>.</summary>
    public OoxmlInspectionReport(
        OoxmlDocumentKind kind,
        string? title,
        string? author,
        string? subject,
        int partCount,
        IReadOnlyList<string> parts,
        IReadOnlyDictionary<string, string> statistics,
        string extractedTextPreview)
    {
        Kind = kind;
        Title = title;
        Author = author;
        Subject = subject;
        PartCount = partCount;
        Parts = parts;
        Statistics = statistics;
        ExtractedTextPreview = extractedTextPreview;
    }

    /// <summary>Gets or sets the kind.</summary>
    public OoxmlDocumentKind Kind { get; }
    /// <summary>Gets or sets the title.</summary>
    public string? Title { get; }
    /// <summary>Gets or sets the author.</summary>
    public string? Author { get; }
    /// <summary>Gets or sets the subject.</summary>
    public string? Subject { get; }
    /// <summary>Gets or sets the part count.</summary>
    public int PartCount { get; }
    /// <summary>Gets or sets the parts.</summary>
    public IReadOnlyList<string> Parts { get; }
    /// <summary>Gets or sets the statistics.</summary>
    public IReadOnlyDictionary<string, string> Statistics { get; }
    /// <summary>Gets or sets the extracted text preview.</summary>
    public string ExtractedTextPreview { get; }
}
