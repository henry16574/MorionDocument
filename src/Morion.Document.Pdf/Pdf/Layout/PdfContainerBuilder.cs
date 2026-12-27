using System;
using System.IO;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Media;

namespace Morion.Document.Pdf.Layout;

/// <summary>
/// QuestPDF-style fluent composable layout container supporting chainable visual wrappers
/// (padding, borders, backgrounds, rounded corners, alignment, size constraints),
/// structural containers (column, row, grid, layers), pagination guards (<see cref="KeepTogether"/>,
/// <see cref="EnsureSpace"/>, <see cref="ShowOnce"/>, <see cref="PageBreak"/>), and rich leaf elements.
/// </summary>
public sealed partial class PdfLayoutContainer
{
    private PdfLayoutNode _node = PdfEmptyNode.Instance;
    private PdfLayoutContainer? _nestedTarget;

    internal PdfLayoutContainer() { }

    internal PdfLayoutNode BuildNode()
    {
        if (_nestedTarget is not null)
        {
            PdfLayoutNode resolved = _nestedTarget.BuildNode();
            switch (_node)
            {
                case PdfDecorationNode dec:
                    dec.Child = resolved;
                    return dec;
                case PdfSkipOnceNode skip:
                    skip.Child = resolved;
                    return skip;
                case PdfStopPagingNode stop:
                    stop.Child = resolved;
                    return stop;
                case PdfSectionNode sec:
                    sec.Child = resolved;
                    return sec;
                case PdfSectionLinkNode link:
                    link.Child = resolved;
                    return link;
                case PdfWrapperLayoutNode wrapper:
                    wrapper.Child = resolved;
                    return wrapper;
            }
        }
        return _node;
    }

    private PdfLayoutContainer WrapChainNode(PdfLayoutNode wrapper)
    {
        var leaf = new PdfLayoutContainer();
        if (_nestedTarget is not null)
        {
            _nestedTarget._node = wrapper;
            _nestedTarget._nestedTarget = leaf;
        }
        else
        {
            _node = wrapper;
            _nestedTarget = leaf;
        }
        return leaf;
    }

    private PdfLayoutContainer WrapDecoration(Action<PdfDecorationNode> mutate)
    {
        if (_node is PdfDecorationNode existing && _nestedTarget is not null)
        {
            mutate(existing);
            return this;
        }

        var dec = new PdfDecorationNode();
        mutate(dec);
        var inner = new PdfLayoutContainer();
        _node = dec;
        _nestedTarget = inner;
        return this;
    }

    private void SetLeafOrContainer(PdfLayoutNode node)
    {
        if (_nestedTarget is not null)
        {
            _nestedTarget._node = node;
            _nestedTarget._nestedTarget = null;
            return;
        }

        _node = node;
    }

    /// <summary>Applies uniform padding (in PDF points) on all four sides.</summary>
    public PdfLayoutContainer Padding(double allPt) => Padding(allPt, allPt, allPt, allPt);

    /// <summary>Applies symmetric vertical and horizontal padding (in PDF points).</summary>
    public PdfLayoutContainer Padding(double verticalPt, double horizontalPt) => Padding(verticalPt, horizontalPt, verticalPt, horizontalPt);

    /// <summary>Applies explicit top, right, bottom, and left padding (in PDF points).</summary>
    public PdfLayoutContainer Padding(double topPt, double rightPt, double bottomPt, double leftPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(topPt);
        ArgumentOutOfRangeException.ThrowIfNegative(rightPt);
        ArgumentOutOfRangeException.ThrowIfNegative(bottomPt);
        ArgumentOutOfRangeException.ThrowIfNegative(leftPt);
        return WrapDecoration(d =>
        {
            d.PadTopPt += topPt;
            d.PadRightPt += rightPt;
            d.PadBottomPt += bottomPt;
            d.PadLeftPt += leftPt;
        });
    }

    /// <summary>Draws a border around this container using the specified stroke thickness and hex color.</summary>
    public PdfLayoutContainer Border(double thicknessPt, string colorHex)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string normalized = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d =>
        {
            d.BorderThicknessPt = thicknessPt;
            d.BorderColorHex = normalized;
        });
    }

    /// <summary>Fills this container's bounding box with the specified background hex color.</summary>
    public PdfLayoutContainer Background(string colorHex)
    {
        string normalized = DocumentColor.NormalizeHex(colorHex);
        return WrapDecoration(d => d.BackgroundHex = normalized);
    }

    /// <summary>Applies rounded corners (in PDF points) to this container's background and border.</summary>
    public PdfLayoutContainer CornerRadius(double radiusPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radiusPt);
        return WrapDecoration(d => d.CornerRadiusPt = radiusPt);
    }

    /// <summary>Aligns this container's content to the left of the available horizontal width.</summary>
    public PdfLayoutContainer AlignLeft() => WrapDecoration(d => d.HorizontalAlign = PdfHorizontalAlign.Left);

    /// <summary>Centers this container's content horizontally within the available width.</summary>
    public PdfLayoutContainer AlignCenter() => WrapDecoration(d => d.HorizontalAlign = PdfHorizontalAlign.Center);

    /// <summary>Aligns this container's content to the right of the available horizontal width.</summary>
    public PdfLayoutContainer AlignRight() => WrapDecoration(d => d.HorizontalAlign = PdfHorizontalAlign.Right);

    /// <summary>Enforces a minimum height (in PDF points) on this container.</summary>
    public PdfLayoutContainer MinHeight(double minHeightPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minHeightPt);
        return WrapDecoration(d => d.MinHeightPt = Math.Max(d.MinHeightPt ?? 0.0, minHeightPt));
    }

    /// <summary>Constrains this container's maximum horizontal width (in PDF points).</summary>
    public PdfLayoutContainer MaxWidth(double maxWidthPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidthPt);
        return WrapDecoration(d => d.MaxWidthPt = d.MaxWidthPt.HasValue ? Math.Min(d.MaxWidthPt.Value, maxWidthPt) : maxWidthPt);
    }

    /// <summary>Arranges child items vertically with optional vertical spacing and automatic pagination.</summary>
    public void Column(Action<PdfColumnBuilder> configure, double spacingPt = 0.0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        var builder = new PdfColumnBuilder(spacingPt);
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Arranges child items horizontally using weighted relative items and fixed-width constant items.</summary>
    public void Row(Action<PdfRowBuilder> configure, double spacingPt = 0.0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        var builder = new PdfRowBuilder(spacingPt);
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Arranges child items in a uniform multi-column grid with automatic row wrapping and pagination.</summary>
    public void Grid(int columns, Action<PdfGridBuilder> configure, double spacingPt = 8.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        var builder = new PdfGridBuilder(columns, spacingPt);
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>Stacks background layers, a sizing primary layer, and overlay layers within the same bounding box.</summary>
    public void Layers(Action<PdfLayersBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PdfLayersBuilder();
        configure(builder);
        SetLeafOrContainer(builder.Build());
    }

    /// <summary>
    /// Pagination guard that keeps its entire subtree together on a single page, moving the entire block
    /// to the next page if it cannot fit within the remaining vertical space.
    /// </summary>
    public void KeepTogether(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var child = new PdfLayoutContainer();
        configure(child);
        SetLeafOrContainer(new PdfKeepTogetherNode(child.BuildNode()));
    }

    /// <summary>
    /// Pagination guard that ensures at least <paramref name="minHeightPt"/> points of vertical space remain
    /// on the current page before rendering its child, breaking to a new page otherwise.
    /// </summary>
    public void EnsureSpace(double minHeightPt, Action<PdfLayoutContainer> configure)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minHeightPt);
        ArgumentNullException.ThrowIfNull(configure);
        var child = new PdfLayoutContainer();
        configure(child);
        SetLeafOrContainer(new PdfEnsureSpaceNode(minHeightPt, child.BuildNode()));
    }

    /// <summary>
    /// Pagination guard that renders its child only once (on the first page where it appears in a multi-page flow).
    /// </summary>
    public void ShowOnce(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var child = new PdfLayoutContainer();
        configure(child);
        SetLeafOrContainer(new PdfShowOnceNode(child.BuildNode()));
    }

    /// <summary>Forces an explicit break to a new PDF page.</summary>
    public void PageBreak() => SetLeafOrContainer(PdfPageBreakNode.Instance);

    /// <summary>Adds a single-span text element and returns the span builder for optional fluent styling.</summary>
    public PdfTextSpanBuilder Text(string text)
    {
        var rich = new PdfRichTextBuilder();
        PdfTextSpanBuilder span = rich.Span(text ?? string.Empty);
        SetLeafOrContainer(new PdfRichTextNode(rich));
        return span;
    }

    /// <summary>Adds a multi-span rich text paragraph configured via <see cref="PdfRichTextBuilder"/>.</summary>
    public void Text(Action<PdfRichTextBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var rich = new PdfRichTextBuilder();
        configure(rich);
        SetLeafOrContainer(new PdfRichTextNode(rich));
    }

    /// <summary>Embeds a PNG, JPEG, or BMP raster image scaled proportionally within optional bounds.</summary>
    public void Image(byte[] imageBytes, double? maxWidthPt = null, double? maxHeightPt = null) =>
        Image(imageBytes, maxWidthPt, maxHeightPt, effects: null);

    /// <summary>Embeds a raster or SVG image with optional blending and visual effects scaled proportionally within optional bounds.</summary>
    public void Image(byte[] imageBytes, double? maxWidthPt, double? maxHeightPt, DocumentImageEffectOptions? effects)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        (byte[] finalBytes, OoxmlImageInfo info, double opacity) = PdfPageBuilder.PreparePdfImagePayload(imageBytes, effects);
        SetLeafOrContainer(new PdfImageNode(finalBytes, info, maxWidthPt, maxHeightPt, opacity));
    }

    /// <summary>Embeds an image loaded from disk scaled proportionally within optional bounds.</summary>
    public void Image(string imagePath, double? maxWidthPt = null, double? maxHeightPt = null) =>
        Image(imagePath, maxWidthPt, maxHeightPt, effects: null);

    /// <summary>Embeds an image loaded from disk with optional blending and visual effects scaled proportionally within optional bounds.</summary>
    public void Image(string imagePath, double? maxWidthPt, double? maxHeightPt, DocumentImageEffectOptions? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        Image(File.ReadAllBytes(imagePath), maxWidthPt, maxHeightPt, effects);
    }

    /// <summary>
    /// Renders pure-managed vector SVG graphics (<c>&lt;rect&gt;</c>, <c>&lt;circle&gt;</c>, <c>&lt;ellipse&gt;</c>,
    /// <c>&lt;line&gt;</c>, <c>&lt;polyline&gt;</c>, <c>&lt;polygon&gt;</c>, <c>&lt;path&gt;</c>) directly
    /// into the PDF vector content stream.
    /// </summary>
    public void Svg(string svgXml, double widthPt, double heightPt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgXml);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPt);
        SetLeafOrContainer(new PdfSvgNode(svgXml, widthPt, heightPt));
    }

    /// <summary>Renders a pre-configured <see cref="PdfTableBuilder"/> table with automatic multi-page pagination and repeating headers.</summary>
    public void FlowTable(PdfTableBuilder table)
    {
        ArgumentNullException.ThrowIfNull(table);
        SetLeafOrContainer(new PdfTableNode(table));
    }

    /// <summary>Configures and renders a pure-PDF table with automatic multi-page pagination and repeating headers.</summary>
    public void FlowTable(Action<PdfTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var table = new PdfTableBuilder();
        configure(table);
        SetLeafOrContainer(new PdfTableNode(table));
    }

    /// <summary>Renders a native vector chart directly into the PDF content stream.</summary>
    public void Chart(ChartBuilder chart, double widthPt = 420.0, double heightPt = 200.0)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPt);
        SetLeafOrContainer(new PdfChartNode(chart, widthPt, heightPt));
    }

    /// <summary>Configures and renders a native vector chart directly into the PDF content stream.</summary>
    public void Chart(Action<ChartBuilder> configure, double widthPt = 420.0, double heightPt = 200.0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var chart = new ChartBuilder();
        configure(chart);
        Chart(chart, widthPt, heightPt);
    }

    /// <summary>Renders a native 2D mathematical equation parsed from LaTeX.</summary>
    public void Equation(string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var builder = new MathEquationOptionsBuilder();
        configure?.Invoke(builder);
        SetLeafOrContainer(new PdfEquationNode(latex.Trim(), builder.Build()));
    }

    /// <summary>Draws a horizontal rule spanning the container's available width.</summary>
    public void LineHorizontal(double thicknessPt = 0.75, string? colorHex = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thicknessPt);
        string resolved = string.IsNullOrWhiteSpace(colorHex)
            ? DocumentFluentPalette.StrokeSubtle
            : DocumentColor.NormalizeHex(colorHex);
        SetLeafOrContainer(new PdfHorizontalLineNode(thicknessPt, resolved));
    }

    /// <summary>Adds empty vertical space of the specified height in PDF points.</summary>
    public void Spacer(double heightPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(heightPt);
        SetLeafOrContainer(new PdfSpacerNode(heightPt));
    }
}

/// <summary>Fluent builder for vertically stacked items in a composable PDF <c>Column</c>.</summary>
public sealed class PdfColumnBuilder
{
    private readonly System.Collections.Generic.List<PdfLayoutContainer> _items = [];
    private double _spacingPt;

    internal PdfColumnBuilder(double spacingPt) => _spacingPt = spacingPt;

    /// <summary>Sets vertical spacing between consecutive column items in PDF points.</summary>
    public PdfColumnBuilder Spacing(double spacingPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        _spacingPt = spacingPt;
        return this;
    }

    /// <summary>Creates and returns a new child container appended to the column.</summary>
    public PdfLayoutContainer Item()
    {
        var c = new PdfLayoutContainer();
        _items.Add(c);
        return c;
    }

    /// <summary>Appends a child container configured by <paramref name="configure"/> and returns this builder.</summary>
    public PdfColumnBuilder Item(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Item());
        return this;
    }

    internal PdfColumnNode Build()
    {
        var node = new PdfColumnNode { SpacingPt = _spacingPt };
        foreach (PdfLayoutContainer item in _items) node.Items.Add(item.BuildNode());
        return node;
    }
}

/// <summary>Fluent builder for horizontally arranged items in a composable PDF <c>Row</c>.</summary>
public sealed partial class PdfRowBuilder
{
    private readonly System.Collections.Generic.List<(bool IsRelative, double Value, PdfLayoutContainer Container, bool IsAuto)> _items = [];
    private double _spacingPt;

    internal PdfRowBuilder(double spacingPt) => _spacingPt = spacingPt;

    /// <summary>Sets horizontal spacing between adjacent row items in PDF points.</summary>
    public PdfRowBuilder Spacing(double spacingPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        _spacingPt = spacingPt;
        return this;
    }

    /// <summary>Adds a proportionally weighted item sharing remaining row width after constant items are allocated.</summary>
    public PdfLayoutContainer RelativeItem(double weight = 1.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(weight);
        var c = new PdfLayoutContainer();
        _items.Add((true, weight, c, false));
        return c;
    }

    /// <summary>Adds a proportionally weighted item configured by <paramref name="configure"/>.</summary>
    public PdfRowBuilder RelativeItem(double weight, Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(RelativeItem(weight));
        return this;
    }

    /// <summary>Adds a fixed-width item occupying exactly <paramref name="widthPt"/> points horizontally.</summary>
    public PdfLayoutContainer ConstantItem(double widthPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        var c = new PdfLayoutContainer();
        _items.Add((false, widthPt, c, false));
        return c;
    }

    /// <summary>Adds a fixed-width item configured by <paramref name="configure"/>.</summary>
    public PdfRowBuilder ConstantItem(double widthPt, Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(ConstantItem(widthPt));
        return this;
    }

    internal PdfRowNode Build()
    {
        var node = new PdfRowNode { SpacingPt = _spacingPt };
        foreach (var (isRel, val, container, isAuto) in _items)
            node.Items.Add(new PdfRowItemNode(isRel, val, container.BuildNode(), isAuto));
        return node;
    }
}

/// <summary>Fluent builder for items arranged in a multi-column <c>Grid</c>.</summary>
public sealed partial class PdfGridBuilder
{
    private readonly System.Collections.Generic.List<(int ColumnSpan, PdfLayoutContainer Container)> _items = [];
    private int _columns;
    private double _spacingPt;
    private double? _horizontalSpacingPt;
    private double? _verticalSpacingPt;

    internal PdfGridBuilder(int columns, double spacingPt)
    {
        _columns = columns;
        _spacingPt = spacingPt;
    }

    /// <summary>Overrides the number of grid columns.</summary>
    public PdfGridBuilder Columns(int columns)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        _columns = columns;
        return this;
    }

    /// <summary>Sets both horizontal and vertical gutter spacing between grid cells in PDF points.</summary>
    public PdfGridBuilder Spacing(double spacingPt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spacingPt);
        _spacingPt = spacingPt;
        return this;
    }

    /// <summary>Appends a new grid cell container and returns it for fluent configuration.</summary>
    public PdfLayoutContainer Item()
    {
        var c = new PdfLayoutContainer();
        _items.Add((1, c));
        return c;
    }

    /// <summary>Appends a grid cell container configured by <paramref name="configure"/>.</summary>
    public PdfGridBuilder Item(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Item());
        return this;
    }

    internal PdfGridNode Build()
    {
        var node = new PdfGridNode
        {
            Columns = _columns,
            SpacingPt = _spacingPt,
            HorizontalSpacingPt = _horizontalSpacingPt,
            VerticalSpacingPt = _verticalSpacingPt
        };
        foreach (var (span, item) in _items)
        {
            PdfLayoutNode childNode = item.BuildNode();
            node.Items.Add(childNode);
            node.SpanItems.Add(new PdfGridItemNode(span, childNode));
        }
        return node;
    }
}

/// <summary>
/// Fluent builder for stacked Z-order layers (<c>Layer</c> background/overlay + <c>PrimaryLayer</c> sizing plane).
/// Layers declared before <see cref="PrimaryLayer()"/> draw behind it; layers declared after draw on top.
/// </summary>
public sealed class PdfLayersBuilder
{
    private PdfLayoutContainer? _primary;
    private readonly System.Collections.Generic.List<PdfLayoutContainer> _underlays = [];
    private readonly System.Collections.Generic.List<PdfLayoutContainer> _overlays = [];

    internal PdfLayersBuilder() { }

    /// <summary>Declares the primary layer that determines the composite bounding box dimensions.</summary>
    public PdfLayoutContainer PrimaryLayer()
    {
        _primary = new PdfLayoutContainer();
        return _primary;
    }

    /// <summary>Declares and configures the primary sizing layer.</summary>
    public PdfLayersBuilder PrimaryLayer(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(PrimaryLayer());
        return this;
    }

    /// <summary>
    /// Adds a secondary layer rendered behind <see cref="PrimaryLayer()"/> if called before it,
    /// or over <see cref="PrimaryLayer()"/> if called after it.
    /// </summary>
    public PdfLayoutContainer Layer()
    {
        var c = new PdfLayoutContainer();
        if (_primary is null) _underlays.Add(c);
        else _overlays.Add(c);
        return c;
    }

    /// <summary>Adds and configures a background or overlay layer depending on declaration order relative to <see cref="PrimaryLayer()"/>.</summary>
    public PdfLayersBuilder Layer(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Layer());
        return this;
    }

    internal PdfLayersNode Build()
    {
        var node = new PdfLayersNode
        {
            Primary = _primary?.BuildNode()
        };
        foreach (PdfLayoutContainer u in _underlays) node.Underlays.Add(u.BuildNode());
        foreach (PdfLayoutContainer o in _overlays) node.Overlays.Add(o.BuildNode());
        return node;
    }
}
