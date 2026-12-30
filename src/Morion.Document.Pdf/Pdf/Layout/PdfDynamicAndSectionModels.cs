using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// Reusable composable layout component contract for PDF containers (QuestPDF <c>IComponent</c> equivalent).
/// </summary>
public interface IPdfLayoutComponent
{
    /// <summary>Populates the supplied layout container with this component's visual subtree.</summary>
    void Compose(PdfLayoutContainer container);
}

/// <summary>1-based start and end page numbers recorded for a named PDF section.</summary>
public readonly record struct PdfSectionPageRange(string SectionName, int StartPageNumber, int EndPageNumber);

/// <summary>
/// Context passed to an <see cref="IPdfDynamicComponent"/> during composable pagination so each page
/// or invocation can inspect page metrics and emit state-aware layout subtrees.
/// </summary>
public sealed class PdfDynamicContext
{
    private readonly IReadOnlyDictionary<string, PdfSectionPageRange> _sectionPages;

    internal PdfDynamicContext(
        int pageNumber,
        int totalPagesHint,
        double availableWidthPt,
        double availableHeightPt,
        IReadOnlyDictionary<string, PdfSectionPageRange> sectionPages)
    {
        PageNumber = pageNumber;
        TotalPagesHint = totalPagesHint;
        AvailableWidthPt = availableWidthPt;
        AvailableHeightPt = availableHeightPt;
        _sectionPages = sectionPages;
    }

    /// <summary>Current 1-based page number.</summary>
    public int PageNumber { get; }

    /// <summary>Estimated or resolved total page count (1 on first pass if two-pass is needed).</summary>
    public int TotalPagesHint { get; }

    /// <summary>Available width inside the dynamic host container in points.</summary>
    public double AvailableWidthPt { get; }

    /// <summary>Remaining height on the current page in points.</summary>
    public double AvailableHeightPt { get; }

    /// <summary>Attempts to retrieve the recorded page range for a named <c>Section</c>.</summary>
    public bool TryGetSectionPages(string sectionName, out PdfSectionPageRange range)
    {
        if (string.IsNullOrWhiteSpace(sectionName))
        {
            range = default;
            return false;
        }
        return _sectionPages.TryGetValue(sectionName.Trim(), out range);
    }

    /// <summary>Creates a fresh standalone container whose built subtree can be returned in <see cref="PdfDynamicComposeResult"/>.</summary>
    public PdfLayoutContainer CreateContainer() => new();
}

/// <summary>Result produced by <see cref="IPdfDynamicComponent.Compose"/>.</summary>
public sealed class PdfDynamicComposeResult
{
    /// <summary>Root container rendered at the dynamic component's position.</summary>
    public required PdfLayoutContainer Content { get; init; }

    /// <summary>Optional flag indicating whether more items remain to paginate onto subsequent pages.</summary>
    public bool HasMoreContent { get; init; }
}

/// <summary>
/// Dynamic stateful component contract evaluated during layout/pagination (QuestPDF <c>IDynamicComponent</c> equivalent).
/// </summary>
public interface IPdfDynamicComponent
{
    /// <summary>Generates container content for the current pagination step.</summary>
    PdfDynamicComposeResult Compose(PdfDynamicContext context);
}

/// <summary>
/// Builder for a repeating <c>Decoration</c> wrapper (<c>Before</c> header, paginated <c>Content</c>, and <c>After</c> footer).
/// </summary>
public sealed class PdfBlockDecorationBuilder
{
    private readonly PdfLayoutContainer _before = new();
    private readonly PdfLayoutContainer _content = new();
    private readonly PdfLayoutContainer _after = new();
    private bool _hasBefore;
    private bool _hasAfter;

    internal PdfBlockDecorationBuilder() { }

    /// <summary>Defines the repeating header slot rendered above each page slice of <see cref="Content"/>.</summary>
    public PdfLayoutContainer Before()
    {
        _hasBefore = true;
        return _before;
    }

    /// <summary>Defines the primary multi-page flow content wrapped by this decoration.</summary>
    public PdfLayoutContainer Content() => _content;

    /// <summary>Defines the repeating footer slot rendered below each page slice of <see cref="Content"/>.</summary>
    public PdfLayoutContainer After()
    {
        _hasAfter = true;
        return _after;
    }

    internal PdfBlockDecorationNode Build() =>
        new(
            _hasBefore ? _before.BuildNode() : null,
            _content.BuildNode(),
            _hasAfter ? _after.BuildNode() : null);
}

/// <summary>
/// Builder for flowing newspaper-style multi-column layouts with optional vertical column spacers.
/// </summary>
public sealed class PdfMultiColumnBuilder
{
    private int _columns = 2;
    private double _spacingPt = 14.0;
    private PdfLayoutContainer? _spacer;
    private readonly PdfLayoutContainer _content = new();

    internal PdfMultiColumnBuilder() { }

    /// <summary>Sets the number of newspaper columns per page (minimum 1).</summary>
    public PdfMultiColumnBuilder Columns(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        _columns = count;
        return this;
    }

    /// <summary>Sets horizontal spacing between adjacent columns in points.</summary>
    public PdfMultiColumnBuilder Spacing(double pt)
    {
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(pt);
        _spacingPt = pt;
        return this;
    }

    /// <summary>Defines a visual separator (e.g., vertical line) drawn inside the gutter between columns.</summary>
    public PdfLayoutContainer Spacer()
    {
        _spacer ??= new PdfLayoutContainer();
        return _spacer;
    }

    /// <summary>Defines the primary flowing content partitioned across columns and pages.</summary>
    public PdfLayoutContainer Content() => _content;

    internal PdfMultiColumnNode Build() =>
        new(_columns, _spacingPt, _spacer?.BuildNode(), _content.BuildNode());
}

/// <summary>
/// Builder for horizontal wrapping item flows (<c>Inlined</c>), supporting flex-like justification and row baselines.
/// </summary>
public sealed class PdfInlinedBuilder
{
    private double _horizontalSpacingPt = 6.0;
    private double _verticalSpacingPt = 6.0;
    private PdfInlinedAlignment _alignment = PdfInlinedAlignment.Left;
    private PdfInlinedBaseline _baseline = PdfInlinedBaseline.Top;
    private readonly List<PdfLayoutContainer> _items = [];

    internal PdfInlinedBuilder() { }

    /// <summary>Sets horizontal and vertical spacing between wrapped items.</summary>
    public PdfInlinedBuilder Spacing(double pt)
    {
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(pt);
        _horizontalSpacingPt = pt;
        _verticalSpacingPt = pt;
        return this;
    }

    /// <summary>Sets horizontal spacing between items on the same row.</summary>
    public PdfInlinedBuilder HorizontalSpacing(double pt)
    {
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(pt);
        _horizontalSpacingPt = pt;
        return this;
    }

    /// <summary>Sets vertical spacing between wrapped rows.</summary>
    public PdfInlinedBuilder VerticalSpacing(double pt)
    {
        PdfLayoutValidation.ThrowIfNegativeOrNonFinite(pt);
        _verticalSpacingPt = pt;
        return this;
    }

    /// <summary>Sets horizontal distribution mode within each wrapped line.</summary>
    public PdfInlinedBuilder Alignment(PdfInlinedAlignment alignment)
    {
        _alignment = alignment;
        return this;
    }

    /// <summary>Aligns wrapped lines to the left edge.</summary>
    public PdfInlinedBuilder AlignLeft() => Alignment(PdfInlinedAlignment.Left);

    /// <summary>Centers items horizontally within each wrapped line.</summary>
    public PdfInlinedBuilder AlignCenter() => Alignment(PdfInlinedAlignment.Center);

    /// <summary>Aligns wrapped lines to the right edge.</summary>
    public PdfInlinedBuilder AlignRight() => Alignment(PdfInlinedAlignment.Right);

    /// <summary>Distributes remaining line width evenly with outer margin half-gaps.</summary>
    public PdfInlinedBuilder AlignSpaceAround() => Alignment(PdfInlinedAlignment.SpaceAround);

    /// <summary>Distributes remaining line width evenly between first and last items.</summary>
    public PdfInlinedBuilder AlignSpaceBetween() => Alignment(PdfInlinedAlignment.SpaceBetween);

    /// <summary>Sets vertical baseline alignment across items of differing heights on the same line.</summary>
    public PdfInlinedBuilder Baseline(PdfInlinedBaseline baseline)
    {
        _baseline = baseline;
        return this;
    }

    /// <summary>Top-aligns items within each wrapped line.</summary>
    public PdfInlinedBuilder BaselineTop() => Baseline(PdfInlinedBaseline.Top);

    /// <summary>Vertically centers items within each wrapped line.</summary>
    public PdfInlinedBuilder BaselineMiddle() => Baseline(PdfInlinedBaseline.Middle);

    /// <summary>Bottom-aligns items within each wrapped line.</summary>
    public PdfInlinedBuilder BaselineBottom() => Baseline(PdfInlinedBaseline.Bottom);

    /// <summary>Appends a new inline item container and returns it for configuration.</summary>
    public PdfLayoutContainer Item()
    {
        var c = new PdfLayoutContainer();
        _items.Add(c);
        return c;
    }

    internal PdfInlinedNode Build()
    {
        var nodes = new List<PdfLayoutNode>(_items.Count);
        foreach (PdfLayoutContainer item in _items)
            nodes.Add(item.BuildNode());
        return new PdfInlinedNode(_horizontalSpacingPt, _verticalSpacingPt, _alignment, _baseline, nodes);
    }
}
