using System;
using System.Collections.Generic;

namespace Morion.Document.Word;

/// <summary>
/// Fluent builder for a Word table cell (<c>w:tc</c>).
/// </summary>
public sealed class WordTableCellBuilder
{
    private List<object>? _orderedBlocks;

    internal List<WordParagraphBuilder> Paragraphs { get; } = new(1);
    internal IReadOnlyList<object>? OrderedBlocks => _orderedBlocks;
    internal bool HasNestedTables => _orderedBlocks is not null;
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
    internal WordBorderEdge? TopBorderEdge { get; private set; }
    internal WordBorderEdge? BottomBorderEdge { get; private set; }
    internal WordBorderEdge? LeftBorderEdge { get; private set; }
    internal WordBorderEdge? RightBorderEdge { get; private set; }
    internal WordBorderEdge? Tl2BrBorderEdge { get; private set; }
    internal WordBorderEdge? Tr2BlBorderEdge { get; private set; }
    internal bool HasPerEdgeBorders =>
        TopBorderEdge is not null || BottomBorderEdge is not null || LeftBorderEdge is not null ||
        RightBorderEdge is not null || Tl2BrBorderEdge is not null || Tr2BlBorderEdge is not null;
    internal double? PadTopPt { get; private set; }
    internal double? PadRightPt { get; private set; }
    internal double? PadBottomPt { get; private set; }
    internal double? PadLeftPt { get; private set; }
    internal bool NoWrapValue { get; private set; }
    internal bool FitTextValue { get; private set; }
    internal WordTableCellTextDirection? TextDirectionValue { get; private set; }

    /// <summary>Performs the text operation.</summary>
    public WordTableCellBuilder Text(string text)
    {
        if (Paragraphs.Count > 0)
        {
            Paragraphs.Clear();
        }

        _orderedBlocks?.Clear();
        var p = new WordParagraphBuilder();
        p.AddText(text);
        Paragraphs.Add(p);
        _orderedBlocks?.Add(p);
        return this;
    }

    /// <summary>Performs the add paragraph operation.</summary>
    public WordTableCellBuilder AddParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        Paragraphs.Add(p);
        _orderedBlocks?.Add(p);
        return this;
    }

    /// <summary>Adds a nested Word table (<c>w:tbl</c>) inside this table cell.</summary>
    public WordTableCellBuilder AddTable(Action<WordTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (_orderedBlocks is null)
        {
            _orderedBlocks = new List<object>(Paragraphs.Count + 1);
            for (int i = 0; i < Paragraphs.Count; i++)
            {
                _orderedBlocks.Add(Paragraphs[i]);
            }
        }

        var nested = new WordTableBuilder();
        configure(nested);
        _orderedBlocks.Add(nested);
        return this;
    }

    /// <summary>Performs the col span operation.</summary>
    public WordTableCellBuilder ColSpan(int span)
    {
        if (span < 1) throw new ArgumentOutOfRangeException(nameof(span), "ColSpan must be >= 1.");
        ColSpanValue = span;
        return this;
    }

    /// <summary>Performs the row span operation.</summary>
    public WordTableCellBuilder RowSpan(int span)
    {
        if (span < 1) throw new ArgumentOutOfRangeException(nameof(span), "RowSpan must be >= 1.");
        RowSpanValue = span;
        return this;
    }

    /// <summary>Performs the shading operation.</summary>
    public WordTableCellBuilder Shading(string fillHex) { ShadingHex = DocumentColor.NormalizeHex(fillHex); return this; }
    /// <summary>Performs the align operation.</summary>
    public WordTableCellBuilder Align(TextAlignment alignment) { Alignment = alignment; return this; }
    /// <summary>Performs the vertical align operation.</summary>
    public WordTableCellBuilder VerticalAlign(VerticalAlignment alignment) { VAlignment = alignment; return this; }
    /// <summary>Performs the bold operation.</summary>
    public WordTableCellBuilder Bold(bool bold = true) { IsBold = bold; return this; }
    /// <summary>Performs the color operation.</summary>
    public WordTableCellBuilder Color(string hex) { TextColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the font size operation.</summary>
    public WordTableCellBuilder FontSize(double pt)
    {
        if (!double.IsFinite(pt) || !(pt > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Font size must be a positive finite number.");
        }

        FontSizePtValue = pt;
        return this;
    }

    /// <summary>Performs the borders operation.</summary>
    public WordTableCellBuilder Borders(string colorHex, double widthPt = 0.5)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        BorderColorHex = DocumentColor.NormalizeHex(colorHex);
        BorderWidthPtValue = widthPt;
        return this;
    }

    /// <summary>Sets the top cell border (<c>w:tcBorders/w:top</c>).</summary>
    public WordTableCellBuilder TopBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        TopBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Sets the bottom cell border (<c>w:tcBorders/w:bottom</c>).</summary>
    public WordTableCellBuilder BottomBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        BottomBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Sets the left cell border (<c>w:tcBorders/w:left</c>).</summary>
    public WordTableCellBuilder LeftBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        LeftBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Sets the right cell border (<c>w:tcBorders/w:right</c>).</summary>
    public WordTableCellBuilder RightBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        RightBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Sets the top-left to bottom-right diagonal cell border (<c>w:tcBorders/w:tl2br</c>).</summary>
    public WordTableCellBuilder TopLeftToBottomRightBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        Tl2BrBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Sets the top-right to bottom-left diagonal cell border (<c>w:tcBorders/w:tr2bl</c>).</summary>
    public WordTableCellBuilder TopRightToBottomLeftBorder(string colorHex, double widthPt = 0.5, WordBorderStyle style = WordBorderStyle.Single)
    {
        ValidateNonNegativeFinite(widthPt, nameof(widthPt));
        Tr2BlBorderEdge = new WordBorderEdge(style, DocumentColor.NormalizeHex(colorHex), widthPt);
        return this;
    }

    /// <summary>Performs the padding pt operation.</summary>
    public WordTableCellBuilder PaddingPt(double top, double right, double bottom, double left)
    {
        ValidateNonNegativeFinite(top, nameof(top));
        ValidateNonNegativeFinite(right, nameof(right));
        ValidateNonNegativeFinite(bottom, nameof(bottom));
        ValidateNonNegativeFinite(left, nameof(left));
        PadTopPt = top;
        PadRightPt = right;
        PadBottomPt = bottom;
        PadLeftPt = left;
        return this;
    }

    private static void ValidateNonNegativeFinite(double value, string paramName)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a non-negative finite number.");
        }
    }

    /// <summary>Disables text wrapping inside this cell (<c>w:tcPr/w:noWrap</c>).</summary>
    public WordTableCellBuilder NoWrap(bool noWrap = true) { NoWrapValue = noWrap; return this; }

    /// <summary>Fits text horizontally to the width of this cell (<c>w:tcPr/w:tcFitText</c>).</summary>
    public WordTableCellBuilder FitText(bool fitText = true) { FitTextValue = fitText; return this; }

    /// <summary>Sets the text flow direction inside this table cell (<c>w:tcPr/w:textDirection</c>).</summary>
    public WordTableCellBuilder TextDirection(WordTableCellTextDirection direction)
    {
        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unsupported cell text direction.");
        }

        TextDirectionValue = direction;
        return this;
    }
}

/// <summary>
/// Fluent builder for a Word table row (<c>w:tr</c>).
/// </summary>
public sealed class WordTableRowBuilder
{
    private List<WordTableCellBuilder>? _cells;
    private List<string>? _plainPool;
    private int _plainOffset;
    private int _plainCount;

    internal bool HasPlainCellsOnly => _cells is null && _plainPool is not null;
    internal int PlainCellCount => _plainCount;
    internal List<WordTableCellBuilder> Cells => _cells ??= MaterializeCells();
    internal bool IsHeader { get; private set; }
    internal string? RowShadingHex { get; private set; }
    internal double? HeightPtValue { get; private set; }
    internal WordTableRowHeightRule HeightRuleValue { get; private set; } = WordTableRowHeightRule.AtLeast;

    /// <summary>Initializes a new instance of <see cref="WordTableRowBuilder"/>.</summary>
    public WordTableRowBuilder()
    {
    }

    internal WordTableRowBuilder(List<string> plainPool, int offset, int count, bool isHeader)
    {
        _plainPool = plainPool;
        _plainOffset = offset;
        _plainCount = count;
        IsHeader = isHeader;
    }

    internal string GetPlainCell(int index) => _plainPool![_plainOffset + index];

    private List<WordTableCellBuilder> MaterializeCells()
    {
        if (_plainPool is not null)
        {
            var list = new List<WordTableCellBuilder>(Math.Max(1, _plainCount));
            for (int i = 0; i < _plainCount; i++)
            {
                var cell = new WordTableCellBuilder();
                var p = new WordParagraphBuilder();
                p.AddText(_plainPool[_plainOffset + i]);
                cell.Paragraphs.Add(p);
                list.Add(cell);
            }

            _plainPool = null;
            _plainOffset = 0;
            _plainCount = 0;
            return list;
        }

        return new List<WordTableCellBuilder>(4);
    }

    /// <summary>Performs the header operation.</summary>
    public WordTableRowBuilder Header(bool isHeader = true) { IsHeader = isHeader; return this; }
    /// <summary>Performs the shading operation.</summary>
    public WordTableRowBuilder Shading(string fillHex) { RowShadingHex = DocumentColor.NormalizeHex(fillHex); return this; }

    /// <summary>Sets the table row height in points (<c>w:trPr/w:trHeight</c>).</summary>
    public WordTableRowBuilder HeightPt(double heightPt, WordTableRowHeightRule rule = WordTableRowHeightRule.AtLeast)
    {
        if (!double.IsFinite(heightPt) || heightPt <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(heightPt), heightPt, "Row height must be positive.");
        }

        if (!Enum.IsDefined(rule))
        {
            throw new ArgumentOutOfRangeException(nameof(rule), rule, "Unsupported row height rule.");
        }

        HeightPtValue = heightPt;
        HeightRuleValue = rule;
        return this;
    }

    /// <summary>Performs the add cell operation.</summary>
    public WordTableRowBuilder AddCell(string text, Action<WordTableCellBuilder>? configure = null)
    {
        var cell = new WordTableCellBuilder();
        cell.Text(text);
        configure?.Invoke(cell);
        Cells.Add(cell);
        return this;
    }

    /// <summary>Performs the add cell operation.</summary>
    public WordTableRowBuilder AddCell(Action<WordTableCellBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var cell = new WordTableCellBuilder();
        configure(cell);
        Cells.Add(cell);
        return this;
    }
}

/// <summary>
/// Fluent builder for a Word table (<c>w:tbl</c>).
/// </summary>
public sealed class WordTableBuilder
{
    private List<string>? _plainCellPool;

    internal List<WordTableRowBuilder> Rows { get; } = new();
    internal double WidthPercentValue { get; private set; } = 100.0;
    internal WordTablePreset Preset { get; private set; } = WordTablePreset.FluentCard;
    internal double[]? ColumnPercents { get; private set; }
    internal string? StyleIdValue { get; private set; }
    internal WordTableLookOptions? LookOptions { get; private set; }
    internal WordTableFloatingPosition? FloatingPositionOptions { get; private set; }
    internal TextAlignment? AlignmentValue { get; private set; }
    internal bool IsBidiVisualValue { get; private set; }
    internal double? CellSpacingPtValue { get; private set; }
    internal double? IndentPtValue { get; private set; }
    internal string? CaptionTextValue { get; private set; }
    internal string? DescriptionTextValue { get; private set; }

    /// <summary>Performs the width percent operation.</summary>
    public WordTableBuilder WidthPercent(double percent)
    {
        if (!double.IsFinite(percent))
        {
            throw new ArgumentOutOfRangeException(nameof(percent), percent, "Table width percent must be finite.");
        }

        WidthPercentValue = Math.Clamp(percent, 5.0, 100.0);
        return this;
    }

    /// <summary>Performs the style operation.</summary>
    public WordTableBuilder Style(WordTablePreset preset)
    {
        Preset = preset;
        return this;
    }

    /// <summary>Sets a custom table style identifier (<c>w:tblStyle/@w:val</c>).</summary>
    public WordTableBuilder StyleId(string styleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        StyleIdValue = styleId.Trim();
        return this;
    }

    /// <summary>Configures conditional formatting look flags (<c>w:tblLook</c>).</summary>
    public WordTableBuilder Look(WordTableLookOptions look)
    {
        ArgumentNullException.ThrowIfNull(look);
        LookOptions = look;
        return this;
    }

    /// <summary>Configures conditional formatting look flags (<c>w:tblLook</c>) via callback.</summary>
    public WordTableBuilder Look(Action<WordTableLookOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        LookOptions ??= new WordTableLookOptions();
        configure(LookOptions);
        return this;
    }

    /// <summary>Configures floating table positioning (<c>w:tblpPr</c>).</summary>
    public WordTableBuilder FloatingPosition(WordTableFloatingPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        FloatingPositionOptions = position;
        return this;
    }

    /// <summary>Configures floating table positioning (<c>w:tblpPr</c>) via callback.</summary>
    public WordTableBuilder FloatingPosition(Action<WordTableFloatingPosition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        FloatingPositionOptions ??= new WordTableFloatingPosition();
        configure(FloatingPositionOptions);
        return this;
    }

    /// <summary>Sets horizontal alignment of the table (<c>w:tblPr/w:jc</c>).</summary>
    public WordTableBuilder Align(TextAlignment alignment)
    {
        AlignmentValue = alignment;
        return this;
    }

    /// <summary>Sets right-to-left visual column ordering on the table (<c>w:tblPr/w:bidiVisual</c>).</summary>
    public WordTableBuilder RightToLeftVisual(bool bidiVisual = true)
    {
        IsBidiVisualValue = bidiVisual;
        return this;
    }

    /// <summary>Sets default cell spacing in points (<c>w:tblPr/w:tblCellSpacing</c>).</summary>
    public WordTableBuilder CellSpacingPt(double pt)
    {
        if (!double.IsFinite(pt) || pt < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Cell spacing must be non-negative.");
        }

        CellSpacingPtValue = pt;
        return this;
    }

    /// <summary>Sets table left indentation in points (<c>w:tblPr/w:tblInd</c>).</summary>
    public WordTableBuilder IndentPt(double pt)
    {
        if (!double.IsFinite(pt))
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Table indentation must be finite.");
        }

        IndentPtValue = pt;
        return this;
    }

    /// <summary>Sets the accessibility table caption (<c>w:tblPr/w:tblCaption</c>).</summary>
    public WordTableBuilder Caption(string caption)
    {
        ArgumentNullException.ThrowIfNull(caption);
        CaptionTextValue = caption;
        return this;
    }

    /// <summary>Sets the accessibility table description (<c>w:tblPr/w:tblDescription</c>).</summary>
    public WordTableBuilder Description(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        DescriptionTextValue = description;
        return this;
    }

    /// <summary>Performs the column widths percent operation.</summary>
    public WordTableBuilder ColumnWidthsPercent(params double[] percents)
    {
        ColumnPercents = percents;
        return this;
    }

    /// <summary>Performs the add header row operation.</summary>
    public WordTableBuilder AddHeaderRow(params string[] cells)
    {
        AddPlainRowCore(cells, isHeader: true);
        return this;
    }

    /// <summary>Performs the add header row operation.</summary>
    public WordTableBuilder AddHeaderRow(Action<WordTableRowBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var row = new WordTableRowBuilder().Header(true);
        configure(row);
        Rows.Add(row);
        return this;
    }

    /// <summary>Performs the add row operation.</summary>
    public WordTableBuilder AddRow(params string[] cells)
    {
        AddPlainRowCore(cells, isHeader: false);
        return this;
    }

    private void AddPlainRowCore(string[] cells, bool isHeader)
    {
        List<string> pool = _plainCellPool ??= new List<string>(Math.Max(16, cells.Length * 8));
        int offset = pool.Count;
        for (int i = 0; i < cells.Length; i++)
        {
            pool.Add(cells[i]);
        }

        Rows.Add(new WordTableRowBuilder(pool, offset, cells.Length, isHeader));
    }

    /// <summary>Performs the add row operation.</summary>
    public WordTableBuilder AddRow(Action<WordTableRowBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var row = new WordTableRowBuilder();
        configure(row);
        Rows.Add(row);
        return this;
    }
}
