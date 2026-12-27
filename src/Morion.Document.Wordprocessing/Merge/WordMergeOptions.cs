namespace Morion.Document.Merge;

/// <summary>
/// Options controlling WordprocessingML (<c>.docx</c>) document merging.
/// </summary>
public sealed class WordMergeOptions
{
    /// <summary>Gets or sets the insert page break between documents.</summary>
    public bool InsertPageBreakBetweenDocuments { get; set; } = true;
}
