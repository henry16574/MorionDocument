namespace Morion.Document.Merge;

/// <summary>
/// Options controlling PresentationML (<c>.pptx</c>) presentation merging.
/// </summary>
public sealed class PresentationMergeOptions
{
    /// <summary>Gets or sets the keep slide transitions.</summary>
    public bool KeepSlideTransitions { get; set; } = true;
    /// <summary>Gets or sets the include speaker notes.</summary>
    public bool IncludeSpeakerNotes { get; set; } = true;
}
