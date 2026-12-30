using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf.Layout;

internal sealed record PdfTableColumnDefinition(bool IsRelative, double Value);

/// <summary>
/// Column definition builder for <see cref="PdfComposableTableBuilder"/>.
/// </summary>
public sealed class PdfTableColumnsBuilder
{
    internal List<PdfTableColumnDefinition> Columns { get; } = [];

    internal PdfTableColumnsBuilder() { }

    /// <summary>Adds a fixed-width column in PDF points.</summary>
    public PdfTableColumnsBuilder ConstantColumn(double widthPt)
    {
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(widthPt);
        Columns.Add(new PdfTableColumnDefinition(false, widthPt));
        return this;
    }

    /// <summary>Adds a proportional relative-width column.</summary>
    public PdfTableColumnsBuilder RelativeColumn(double weight = 1.0)
    {
        PdfLayoutValidation.ThrowIfNegativeOrZeroOrNonFinite(weight);
        Columns.Add(new PdfTableColumnDefinition(true, weight));
        return this;
    }
}

/// <summary>
/// Cell placement and container fluent builder for <see cref="PdfComposableTableBuilder"/>.
/// </summary>
public sealed class PdfComposableTableCellBuilder
{
    internal const uint MaxTableRowIndex = 100_000;
    internal const uint MaxTableColumnIndex = 4_096;
    internal const uint MaxTableRowSpan = 10_000;

    private PdfLayoutNode? _builtNode;
    internal uint? ExplicitRow { get; private set; }
    internal uint? ExplicitColumn { get; private set; }
    internal uint RowSpanValue { get; private set; } = 1;
    internal uint ColumnSpanValue { get; private set; } = 1;
    internal PdfLayoutContainer Container { get; } = new();

    internal PdfLayoutNode GetOrBuildNode() => _builtNode ??= Container.BuildNode();

    internal PdfComposableTableCellBuilder() { }

    /// <summary>Pins this cell to a specific 1-based row index inside its section.</summary>
    public PdfComposableTableCellBuilder Row(uint row)
    {
        ArgumentOutOfRangeException.ThrowIfZero(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, MaxTableRowIndex);
        ExplicitRow = row;
        return this;
    }

    /// <summary>Pins this cell to a specific 1-based column index.</summary>
    public PdfComposableTableCellBuilder Column(uint column)
    {
        ArgumentOutOfRangeException.ThrowIfZero(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, MaxTableColumnIndex);
        ExplicitColumn = column;
        return this;
    }

    /// <summary>Sets how many vertical rows this cell spans.</summary>
    public PdfComposableTableCellBuilder RowSpan(uint rows)
    {
        ArgumentOutOfRangeException.ThrowIfZero(rows);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, MaxTableRowSpan);
        RowSpanValue = rows;
        return this;
    }

    /// <summary>Sets how many horizontal columns this cell spans.</summary>
    public PdfComposableTableCellBuilder ColumnSpan(uint columns)
    {
        ArgumentOutOfRangeException.ThrowIfZero(columns);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, MaxTableColumnIndex);
        ColumnSpanValue = columns;
        return this;
    }

    /// <summary>Returns the inner <see cref="PdfLayoutContainer"/> for direct composition inside this cell.</summary>
    public PdfLayoutContainer Element() => Container;

    /// <summary>Populates the cell container via callback while keeping chainability on the cell builder.</summary>
    public PdfComposableTableCellBuilder Element(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Container);
        return this;
    }

    /// <summary>Applies uniform padding inside the cell and returns the cell builder.</summary>
    public PdfComposableTableCellBuilder Padding(double pt) { Container.Padding(pt); return this; }

    /// <summary>Applies symmetric padding inside the cell and returns the cell builder.</summary>
    public PdfComposableTableCellBuilder Padding(double verticalPt, double horizontalPt) { Container.Padding(verticalPt, horizontalPt); return this; }

    /// <summary>Applies per-side padding inside the cell and returns the cell builder.</summary>
    public PdfComposableTableCellBuilder Padding(double topPt, double rightPt, double bottomPt, double leftPt) { Container.Padding(topPt, rightPt, bottomPt, leftPt); return this; }

    /// <summary>Applies a solid background fill inside the cell.</summary>
    public PdfComposableTableCellBuilder Background(string hex) { Container.Background(hex); return this; }

    /// <summary>Applies a uniform border around the cell.</summary>
    public PdfComposableTableCellBuilder Border(double thicknessPt, string colorHex = "#CBD5E1") { Container.Border(thicknessPt, colorHex); return this; }

    /// <summary>Applies a bottom border inside the cell.</summary>
    public PdfComposableTableCellBuilder BorderBottom(double thicknessPt, string colorHex = "#CBD5E1") { Container.BorderBottom(thicknessPt, colorHex); return this; }

    /// <summary>Applies a top border inside the cell.</summary>
    public PdfComposableTableCellBuilder BorderTop(double thicknessPt, string colorHex = "#CBD5E1") { Container.BorderTop(thicknessPt, colorHex); return this; }

    /// <summary>Applies left alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignLeft() { Container.AlignLeft(); return this; }

    /// <summary>Applies center alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignCenter() { Container.AlignCenter(); return this; }

    /// <summary>Applies right alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignRight() { Container.AlignRight(); return this; }

    /// <summary>Applies top vertical alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignTop() { Container.AlignTop(); return this; }

    /// <summary>Applies middle vertical alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignMiddle() { Container.AlignMiddle(); return this; }

    /// <summary>Applies bottom vertical alignment inside the cell.</summary>
    public PdfComposableTableCellBuilder AlignBottom() { Container.AlignBottom(); return this; }

    /// <summary>Adds simple text directly to the cell container.</summary>
    public void Text(string text, Action<PdfTextSpanBuilder>? configure = null)
    {
        PdfTextSpanBuilder span = Container.Text(text);
        configure?.Invoke(span);
    }

    /// <summary>Adds a rich-text block directly to the cell container.</summary>
    public void Text(Action<PdfRichTextBuilder> configure) => Container.Text(configure);

    /// <summary>Adds a nested column directly to the cell container.</summary>
    public void Column(Action<PdfColumnBuilder> configure) => Container.Column(configure);

    /// <summary>Adds a nested row directly to the cell container.</summary>
    public void Row(Action<PdfRowBuilder> configure) => Container.Row(configure);

    /// <summary>Adds an image directly to the cell container.</summary>
    public void Image(byte[] imageBytes, double? maxWidthPt = null, double? maxHeightPt = null) => Container.Image(imageBytes, maxWidthPt, maxHeightPt);
}

/// <summary>
/// Section cell collection (<c>Header</c>, <c>Footer</c>, or body) for <see cref="PdfComposableTableBuilder"/>.
/// </summary>
public sealed class PdfTableSectionBuilder
{
    internal List<PdfComposableTableCellBuilder> Cells { get; } = [];

    internal PdfTableSectionBuilder() { }

    /// <summary>Creates and registers a new cell inside this table section.</summary>
    public PdfComposableTableCellBuilder Cell()
    {
        var cell = new PdfComposableTableCellBuilder();
        Cells.Add(cell);
        return cell;
    }

    /// <summary>Creates a new cell and populates its inner container directly.</summary>
    public PdfComposableTableCellBuilder Cell(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var cell = Cell();
        configure(cell.Container);
        return cell;
    }
}

/// <summary>
/// QuestPDF-style composable table builder supporting mixed constant/relative columns, repeating
/// <c>Header</c> / <c>Footer</c> bands, explicit cell <c>Row</c>/<c>Column</c> coordinates, <c>RowSpan</c>,
/// <c>ColumnSpan</c>, and arbitrary <see cref="PdfLayoutContainer"/> contents per cell.
/// </summary>
public sealed class PdfComposableTableBuilder
{
    private readonly PdfTableColumnsBuilder _columns = new();
    private PdfTableSectionBuilder? _header;
    private PdfTableSectionBuilder? _footer;
    private readonly List<PdfComposableTableCellBuilder> _bodyCells = [];
    private bool _extendLastCellsToBottom;

    internal PdfComposableTableBuilder() { }

    internal IReadOnlyList<PdfTableColumnDefinition> ColumnDefinitions => _columns.Columns;
    internal PdfTableSectionBuilder? HeaderSection => _header;
    internal PdfTableSectionBuilder? FooterSection => _footer;
    internal IReadOnlyList<PdfComposableTableCellBuilder> BodyCells => _bodyCells;
    internal bool ExtendLastCellsToBottom => _extendLastCellsToBottom;

    /// <summary>Configures constant and relative table columns.</summary>
    public PdfComposableTableBuilder ColumnsDefinition(Action<PdfTableColumnsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_columns);
        return this;
    }

    /// <summary>Configures a repeating header section rendered at the top of each page slice.</summary>
    public PdfComposableTableBuilder Header(Action<PdfTableSectionBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _header ??= new PdfTableSectionBuilder();
        configure(_header);
        return this;
    }

    /// <summary>Configures a repeating footer section rendered at the bottom of each page slice.</summary>
    public PdfComposableTableBuilder Footer(Action<PdfTableSectionBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _footer ??= new PdfTableSectionBuilder();
        configure(_footer);
        return this;
    }

    /// <summary>Extends the last row's cells on each page slice to fill the remaining vertical space down to the table bottom.</summary>
    public PdfComposableTableBuilder ExtendLastCellsToTableBottom()
    {
        _extendLastCellsToBottom = true;
        return this;
    }

    /// <summary>Creates and registers a body cell in auto-flow or explicit grid coordinates.</summary>
    public PdfComposableTableCellBuilder Cell()
    {
        var cell = new PdfComposableTableCellBuilder();
        _bodyCells.Add(cell);
        return cell;
    }

    /// <summary>Creates a body cell and populates its inner container directly.</summary>
    public PdfComposableTableCellBuilder Cell(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var cell = Cell();
        configure(cell.Container);
        return cell;
    }
}
