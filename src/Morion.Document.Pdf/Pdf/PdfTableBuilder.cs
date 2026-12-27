using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>
/// Fluent builder for a PDF table cell.
/// </summary>
public sealed class PdfTableCellBuilder
{
    private readonly List<string> _paragraphs = new(1);

    internal IReadOnlyList<string> ParagraphTexts => _paragraphs;
    internal int ColSpanValue { get; private set; } = 1;
    internal int RowSpanValue { get; private set; } = 1;
    internal string? ShadingHex { get; private set; }
    internal TextAlignment? Alignment { get; private set; }
    internal VerticalAlignment? VAlignment { get; private set; }
    internal bool? IsBold { get; private set; }
    internal string? TextColorHex { get; private set; }
    internal double? FontSizePtValue { get; private set; }
    internal string? BorderColorHex { get; private set; }
    internal double BorderWidthPtValue { get; private set; } = 0.5;
    internal double? PadTopPt { get; private set; }
    internal double? PadRightPt { get; private set; }
    internal double? PadBottomPt { get; private set; }
    internal double? PadLeftPt { get; private set; }

    /// <summary>Replaces the cell contents with a single text paragraph.</summary>
    public PdfTableCellBuilder Text(string text)
    {
        _paragraphs.Clear();
        _paragraphs.Add(text ?? string.Empty);
        return this;
    }

    /// <summary>Appends an additional text paragraph inside this cell.</summary>
    public PdfTableCellBuilder AddParagraph(string text)
    {
        _paragraphs.Add(text ?? string.Empty);
        return this;
    }

    /// <summary>Sets the horizontal column span of this cell.</summary>
    public PdfTableCellBuilder ColSpan(int span)
    {
        if (span < 1) throw new ArgumentOutOfRangeException(nameof(span), "ColSpan must be >= 1.");
        ColSpanValue = span;
        return this;
    }

    /// <summary>Sets the vertical row span of this cell.</summary>
    public PdfTableCellBuilder RowSpan(int span)
    {
        if (span < 1) throw new ArgumentOutOfRangeException(nameof(span), "RowSpan must be >= 1.");
        RowSpanValue = span;
        return this;
    }

    /// <summary>Sets the cell background fill color as a hex string.</summary>
    public PdfTableCellBuilder Shading(string fillHex) { ShadingHex = DocumentColor.NormalizeHex(fillHex); return this; }

    /// <summary>Sets the horizontal text alignment inside this cell.</summary>
    public PdfTableCellBuilder Align(TextAlignment alignment) { Alignment = alignment; return this; }

    /// <summary>Sets the vertical text alignment inside this cell.</summary>
    public PdfTableCellBuilder VerticalAlign(VerticalAlignment alignment) { VAlignment = alignment; return this; }

    /// <summary>Marks the cell text as bold or regular.</summary>
    public PdfTableCellBuilder Bold(bool bold = true) { IsBold = bold; return this; }

    /// <summary>Sets the cell foreground text color as a hex string.</summary>
    public PdfTableCellBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }

    /// <summary>Sets the cell text font size in PDF points.</summary>
    public PdfTableCellBuilder FontSize(double pt) { FontSizePtValue = pt; return this; }

    /// <summary>Sets the cell border color and stroke width in PDF points.</summary>
    public PdfTableCellBuilder Borders(string colorHex, double widthPt = 0.5)
    {
        BorderColorHex = DocumentColor.NormalizeHex(colorHex);
        BorderWidthPtValue = widthPt;
        return this;
    }

    /// <summary>Sets top, right, bottom, and left padding inside this cell in PDF points.</summary>
    public PdfTableCellBuilder PaddingPt(double top, double right, double bottom, double left)
    {
        PadTopPt = top;
        PadRightPt = right;
        PadBottomPt = bottom;
        PadLeftPt = left;
        return this;
    }
}

/// <summary>
/// Fluent builder for a PDF table row.
/// </summary>
public sealed class PdfTableRowBuilder
{
    private List<PdfTableCellBuilder>? _cells;
    private List<string>? _plainPool;
    private int _plainOffset;
    private int _plainCount;

    internal List<PdfTableCellBuilder> Cells => _cells ??= MaterializeCells();
    internal bool IsHeader { get; private set; }
    internal string? RowShadingHex { get; private set; }

    /// <summary>Initializes a new instance of <see cref="PdfTableRowBuilder"/>.</summary>
    public PdfTableRowBuilder()
    {
    }

    internal PdfTableRowBuilder(List<string> plainPool, int offset, int count, bool isHeader)
    {
        _plainPool = plainPool;
        _plainOffset = offset;
        _plainCount = count;
        IsHeader = isHeader;
    }

    private List<PdfTableCellBuilder> MaterializeCells()
    {
        if (_plainPool is not null)
        {
            var list = new List<PdfTableCellBuilder>(Math.Max(1, _plainCount));
            for (int i = 0; i < _plainCount; i++)
            {
                var cell = new PdfTableCellBuilder();
                cell.Text(_plainPool[_plainOffset + i]);
                list.Add(cell);
            }

            _plainPool = null;
            _plainOffset = 0;
            _plainCount = 0;
            return list;
        }

        return new List<PdfTableCellBuilder>(4);
    }

    /// <summary>Marks this row as a repeating header row.</summary>
    public PdfTableRowBuilder Header(bool isHeader = true) { IsHeader = isHeader; return this; }

    /// <summary>Sets the default background fill color for cells in this row.</summary>
    public PdfTableRowBuilder Shading(string fillHex) { RowShadingHex = DocumentColor.NormalizeHex(fillHex); return this; }

    /// <summary>Appends a text cell with optional fluent configuration.</summary>
    public PdfTableRowBuilder AddCell(string text, Action<PdfTableCellBuilder>? configure = null)
    {
        var cell = new PdfTableCellBuilder();
        cell.Text(text);
        configure?.Invoke(cell);
        Cells.Add(cell);
        return this;
    }

    /// <summary>Appends a cell configured via callback.</summary>
    public PdfTableRowBuilder AddCell(Action<PdfTableCellBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var cell = new PdfTableCellBuilder();
        configure(cell);
        Cells.Add(cell);
        return this;
    }
}

/// <summary>
/// Fluent pure-PDF table builder with no dependency on Wordprocessing types.
/// </summary>
public sealed class PdfTableBuilder
{
    private List<string>? _plainCellPool;

    internal List<PdfTableRowBuilder> Rows { get; } = [];
    internal double WidthPercentValue { get; private set; } = 100.0;
    internal WordTablePreset Preset { get; private set; } = WordTablePreset.FluentCard;
    internal double[]? ColumnPercents { get; private set; }

    /// <summary>Sets the table width as a percentage of available content width.</summary>
    public PdfTableBuilder WidthPercent(double percent)
    {
        WidthPercentValue = Math.Clamp(percent, 5.0, 100.0);
        return this;
    }

    /// <summary>Selects the visual styling preset for this table.</summary>
    public PdfTableBuilder Style(WordTablePreset preset)
    {
        Preset = preset;
        return this;
    }

    /// <summary>Sets relative column width percentages.</summary>
    public PdfTableBuilder ColumnWidthsPercent(params double[] percents)
    {
        ColumnPercents = percents;
        return this;
    }

    /// <summary>Appends a header row populated with plain cell text values.</summary>
    public PdfTableBuilder AddHeaderRow(params string[] cells)
    {
        AddPlainRowCore(cells, isHeader: true);
        return this;
    }

    /// <summary>Appends a header row configured via callback.</summary>
    public PdfTableBuilder AddHeaderRow(Action<PdfTableRowBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var row = new PdfTableRowBuilder().Header(true);
        configure(row);
        Rows.Add(row);
        return this;
    }

    /// <summary>Appends a body row populated with plain cell text values.</summary>
    public PdfTableBuilder AddRow(params string[] cells)
    {
        AddPlainRowCore(cells, isHeader: false);
        return this;
    }

    /// <summary>Appends a body row configured via callback.</summary>
    public PdfTableBuilder AddRow(Action<PdfTableRowBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var row = new PdfTableRowBuilder();
        configure(row);
        Rows.Add(row);
        return this;
    }

    private void AddPlainRowCore(string[]? cells, bool isHeader)
    {
        if (cells is null || cells.Length == 0)
        {
            Rows.Add(new PdfTableRowBuilder().Header(isHeader));
            return;
        }

        _plainCellPool ??= new List<string>(cells.Length * 4);
        int offset = _plainCellPool.Count;
        for (int i = 0; i < cells.Length; i++)
        {
            _plainCellPool.Add(cells[i] ?? string.Empty);
        }

        Rows.Add(new PdfTableRowBuilder(_plainCellPool, offset, cells.Length, isHeader));
    }
}
