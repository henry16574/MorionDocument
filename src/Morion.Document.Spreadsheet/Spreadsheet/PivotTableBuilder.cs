using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Aggregation functions supported by PivotTable value fields.
/// </summary>
public enum PivotAggregation
{
    /// <summary>Sum of values (<c>sum</c>).</summary>
    Sum = 0,

    /// <summary>Count of all non-empty items (<c>count</c>).</summary>
    Count = 1,

    /// <summary>Arithmetic mean (<c>average</c>).</summary>
    Average = 2,

    /// <summary>Minimum value (<c>min</c>).</summary>
    Min = 3,

    /// <summary>Maximum value (<c>max</c>).</summary>
    Max = 4,

    /// <summary>Count of numeric values (<c>countNums</c>).</summary>
    CountNums = 5,

    /// <summary>Product of values (<c>product</c>).</summary>
    Product = 6,

    /// <summary>Sample standard deviation (<c>stdDev</c>).</summary>
    StdDev = 7,

    /// <summary>Population standard deviation (<c>stdDevp</c>).</summary>
    StdDevP = 8,

    /// <summary>Sample variance (<c>var</c>).</summary>
    Var = 9,

    /// <summary>Population variance (<c>varp</c>).</summary>
    VarP = 10
}

internal sealed record PivotValueFieldModel(
    string ColumnHeader,
    PivotAggregation Aggregation,
    string? CustomName,
    string? NumberFormat,
    PivotShowDataAs ShowDataAs = PivotShowDataAs.Normal,
    string? BaseField = null,
    int BaseItem = 0);

/// <summary>
/// Fluent builder for a native Excel PivotTable and its backing PivotCache.
/// </summary>
public sealed class PivotTableBuilder
{
    private readonly List<string> _rowFields = new();
    private readonly List<string> _colFields = new();
    private readonly List<string> _filterFields = new();
    private readonly List<PivotValueFieldModel> _valueFields = new();
    private readonly List<PivotCalculatedFieldModel> _calculatedFields = new();
    private readonly Dictionary<string, PivotFieldOptions> _fieldOptions = new(StringComparer.OrdinalIgnoreCase);

    internal string PivotName { get; private set; } = "PivotTable1";
    internal string? SourceSheetName { get; private set; }
    internal string? SourceRangeRef { get; private set; }
    internal string TargetCellRef { get; private set; } = "A3";
    internal string StyleName { get; private set; } = "PivotStyleMedium9";
    internal bool RowGrandTotalsVisible { get; private set; } = true;
    internal bool ColumnGrandTotalsVisible { get; private set; } = true;
    internal PivotTableLayout ReportLayout { get; private set; } = PivotTableLayout.Tabular;

    internal IReadOnlyList<string> RowFields => _rowFields;
    internal IReadOnlyList<string> ColumnFields => _colFields;
    internal IReadOnlyList<string> FilterFields => _filterFields;
    internal IReadOnlyList<PivotValueFieldModel> ValueFields => _valueFields;
    internal IReadOnlyList<PivotCalculatedFieldModel> CalculatedFields => _calculatedFields;
    internal IReadOnlyDictionary<string, PivotFieldOptions> FieldOptions => _fieldOptions;

    /// <summary>Sets the PivotTable name.</summary>
    public PivotTableBuilder Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        PivotName = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        return this;
    }

    /// <summary>Sets the source worksheet name and A1 data range for the backing PivotCache.</summary>
    public PivotTableBuilder SourceSheet(string sheetName, string range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        SourceSheetName = sheetName.Trim();
        SourceRangeRef = SpreadsheetAnalyticsHelper.NormalizeRangeRef(range);
        return this;
    }

    /// <summary>Sets the top-left target cell address where the PivotTable is anchored.</summary>
    public PivotTableBuilder TargetCell(string a1Ref)
    {
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(a1Ref);
        TargetCellRef = SpreadsheetReferenceHelper.ToCellRef(r, c);
        return this;
    }

    /// <summary>Adds a column header to the row axis.</summary>
    public PivotTableBuilder AddRowField(string columnHeader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnHeader);
        _rowFields.Add(columnHeader.Trim());
        return this;
    }

    /// <summary>Adds a column header to the column axis.</summary>
    public PivotTableBuilder AddColumnField(string columnHeader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnHeader);
        _colFields.Add(columnHeader.Trim());
        return this;
    }

    /// <summary>Adds a column header to the page/report filter axis.</summary>
    public PivotTableBuilder AddFilterField(string columnHeader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnHeader);
        _filterFields.Add(columnHeader.Trim());
        return this;
    }

    /// <summary>Adds a value aggregation field to the PivotTable.</summary>
    public PivotTableBuilder AddValueField(
        string columnHeader,
        PivotAggregation aggregation = PivotAggregation.Sum,
        string? customName = null,
        string? numberFormat = null) =>
        AddValueField(columnHeader, aggregation, customName, numberFormat, PivotShowDataAs.Normal, baseField: null, baseItem: 0);

    /// <summary>Adds a value aggregation field with display calculation options (<c>showDataAs</c>, <c>baseField</c>, <c>baseItem</c>).</summary>
    public PivotTableBuilder AddValueField(
        string columnHeader,
        PivotAggregation aggregation,
        string? customName,
        string? numberFormat,
        PivotShowDataAs showDataAs,
        string? baseField = null,
        int baseItem = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnHeader);
        if (!Enum.IsDefined(aggregation))
        {
            throw new ArgumentOutOfRangeException(nameof(aggregation));
        }

        if (!Enum.IsDefined(showDataAs))
        {
            throw new ArgumentOutOfRangeException(nameof(showDataAs));
        }

        _valueFields.Add(new PivotValueFieldModel(
            columnHeader.Trim(),
            aggregation,
            string.IsNullOrWhiteSpace(customName) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(customName.Trim()),
            string.IsNullOrWhiteSpace(numberFormat) ? null : numberFormat.Trim(),
            showDataAs,
            string.IsNullOrWhiteSpace(baseField) ? null : baseField.Trim(),
            baseItem));
        return this;
    }

    /// <summary>
    /// Adds a calculated field (<c>&lt;cacheField formula="..." databaseField="0"/&gt;</c>) to the backing PivotCache
    /// and optionally registers it in <c>&lt;dataFields&gt;</c>.
    /// </summary>
    public PivotTableBuilder AddCalculatedField(
        string name,
        string formula,
        string? numberFormat = null,
        bool addToValues = true,
        string? customValueName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(formula);
        string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim());
        string cleanFormula = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula);
        if (string.IsNullOrEmpty(cleanFormula))
        {
            throw new ArgumentException("Calculated field formula cannot be empty.", nameof(formula));
        }

        _calculatedFields.Add(new PivotCalculatedFieldModel(
            cleanName,
            cleanFormula,
            string.IsNullOrWhiteSpace(numberFormat) ? null : numberFormat.Trim(),
            addToValues,
            string.IsNullOrWhiteSpace(customValueName) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(customValueName.Trim())));
        return this;
    }

    /// <summary>Configures sort order, layout overrides, and numeric/date grouping options for a specific field.</summary>
    public PivotTableBuilder ConfigureField(string columnHeader, Action<PivotFieldOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnHeader);
        ArgumentNullException.ThrowIfNull(configure);
        string key = columnHeader.Trim();
        if (!_fieldOptions.TryGetValue(key, out PivotFieldOptions? opts))
        {
            opts = new PivotFieldOptions();
            _fieldOptions[key] = opts;
        }

        configure(opts);
        return this;
    }

    /// <summary>Sets the PivotTable report layout form (<see cref="PivotTableLayout.Compact"/>, <see cref="PivotTableLayout.Outline"/>, or <see cref="PivotTableLayout.Tabular"/>).</summary>
    public PivotTableBuilder Layout(PivotTableLayout layout)
    {
        if (!Enum.IsDefined(layout))
        {
            throw new ArgumentOutOfRangeException(nameof(layout));
        }

        ReportLayout = layout;
        return this;
    }

    /// <summary>Sets the built-in Excel PivotTable style name.</summary>
    public PivotTableBuilder Style(string styleName = "PivotStyleMedium9")
    {
        if (!string.IsNullOrWhiteSpace(styleName))
        {
            StyleName = OoxmlXmlSecurity.StripInvalidXmlChars(styleName.Trim());
        }
        return this;
    }

    /// <summary>Shows or hides row grand totals.</summary>
    public PivotTableBuilder ShowRowGrandTotals(bool show = true)
    {
        RowGrandTotalsVisible = show;
        return this;
    }

    /// <summary>Shows or hides column grand totals.</summary>
    public PivotTableBuilder ShowColumnGrandTotals(bool show = true)
    {
        ColumnGrandTotalsVisible = show;
        return this;
    }
}
