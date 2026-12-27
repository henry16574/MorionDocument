using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Comparison operators for Excel AutoFilter <c>&lt;customFilter&gt;</c> criteria.
/// </summary>
public enum ExcelCustomFilterOperator
{
    /// <summary>Equal to (<c>equal</c>).</summary>
    Equal = 0,

    /// <summary>Not equal to (<c>notEqual</c>).</summary>
    NotEqual = 1,

    /// <summary>Greater than (<c>greaterThan</c>).</summary>
    GreaterThan = 2,

    /// <summary>Greater than or equal to (<c>greaterThanOrEqual</c>).</summary>
    GreaterThanOrEqual = 3,

    /// <summary>Less than (<c>lessThan</c>).</summary>
    LessThan = 4,

    /// <summary>Less than or equal to (<c>lessThanOrEqual</c>).</summary>
    LessThanOrEqual = 5
}

/// <summary>
/// Dynamic filter types supported by ECMA-376 <c>&lt;dynamicFilter type="..."/&gt;</c>.
/// </summary>
public enum ExcelDynamicFilterType
{
    /// <summary>Above average (<c>aboveAverage</c>).</summary>
    AboveAverage = 0,
    /// <summary>Below average (<c>belowAverage</c>).</summary>
    BelowAverage = 1,
    /// <summary>Tomorrow (<c>tomorrow</c>).</summary>
    Tomorrow = 2,
    /// <summary>Today (<c>today</c>).</summary>
    Today = 3,
    /// <summary>Yesterday (<c>yesterday</c>).</summary>
    Yesterday = 4,
    /// <summary>Next week (<c>nextWeek</c>).</summary>
    NextWeek = 5,
    /// <summary>This week (<c>thisWeek</c>).</summary>
    ThisWeek = 6,
    /// <summary>Last week (<c>lastWeek</c>).</summary>
    LastWeek = 7,
    /// <summary>Next month (<c>nextMonth</c>).</summary>
    NextMonth = 8,
    /// <summary>This month (<c>thisMonth</c>).</summary>
    ThisMonth = 9,
    /// <summary>Last month (<c>lastMonth</c>).</summary>
    LastMonth = 10,
    /// <summary>Next quarter (<c>nextQuarter</c>).</summary>
    NextQuarter = 11,
    /// <summary>This quarter (<c>thisQuarter</c>).</summary>
    ThisQuarter = 12,
    /// <summary>Last quarter (<c>lastQuarter</c>).</summary>
    LastQuarter = 13,
    /// <summary>Next year (<c>nextYear</c>).</summary>
    NextYear = 14,
    /// <summary>This year (<c>thisYear</c>).</summary>
    ThisYear = 15,
    /// <summary>Last year (<c>lastYear</c>).</summary>
    LastYear = 16,
    /// <summary>Year to date (<c>yearToDate</c>).</summary>
    YearToDate = 17
}

internal enum ExcelFilterColumnKind
{
    Values = 0,
    Custom = 1,
    Dynamic = 2,
    Top10 = 3
}

internal sealed record ExcelFilterColumnModel(
    int ColumnId,
    ExcelFilterColumnKind Kind,
    IReadOnlyList<string>? Values = null,
    bool IncludeBlanks = false,
    bool CustomAndOperator = false,
    ExcelCustomFilterOperator CustomOp1 = ExcelCustomFilterOperator.Equal,
    string? CustomVal1 = null,
    ExcelCustomFilterOperator? CustomOp2 = null,
    string? CustomVal2 = null,
    ExcelDynamicFilterType DynamicType = ExcelDynamicFilterType.AboveAverage,
    double? DynamicVal = null,
    double? DynamicMaxVal = null,
    bool Top10Top = true,
    bool Top10Percent = false,
    double Top10Val = 10.0,
    double? Top10FilterVal = null);

internal sealed record ExcelSortConditionModel(
    string Ref,
    bool Descending,
    string? CustomList = null);

internal sealed class ExcelSortStateModel
{
    public string Ref { get; set; } = string.Empty;
    public bool CaseSensitive { get; set; }
    public bool ColumnSort { get; set; }
    public List<ExcelSortConditionModel> Conditions { get; } = new();
}

/// <summary>
/// Fluent builder for worksheet or AutoFilter <c>&lt;sortState&gt;</c> conditions.
/// </summary>
public sealed class ExcelSortStateBuilder
{
    internal ExcelSortStateModel Model { get; }

    internal ExcelSortStateBuilder(string refRange)
    {
        Model = new ExcelSortStateModel { Ref = refRange };
    }

    /// <summary>Enables or disables case-sensitive sorting (<c>caseSensitive="1"</c>).</summary>
    public ExcelSortStateBuilder CaseSensitive(bool caseSensitive = true)
    {
        Model.CaseSensitive = caseSensitive;
        return this;
    }

    /// <summary>Switches sorting orientation from row sorting to left-to-right column sorting (<c>columnSort="1"</c>).</summary>
    public ExcelSortStateBuilder SortColumns(bool columnSort = true)
    {
        Model.ColumnSort = columnSort;
        return this;
    }

    /// <summary>Adds a <c>&lt;sortCondition&gt;</c> over <paramref name="columnOrRowRef"/> (for example, <c>"B2:B100"</c>).</summary>
    public ExcelSortStateBuilder By(string columnOrRowRef, bool descending = false, string? customList = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnOrRowRef);
        string normalized = SpreadsheetAnalyticsHelper.NormalizeRangeRef(columnOrRowRef);
        Model.Conditions.Add(new ExcelSortConditionModel(
            normalized,
            descending,
            string.IsNullOrWhiteSpace(customList) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(customList.Trim())));
        return this;
    }
}

/// <summary>
/// Fluent builder for worksheet AutoFilter criteria (<c>&lt;filterColumn&gt;</c>) and sort state (<c>&lt;sortState&gt;</c>).
/// </summary>
public sealed class ExcelAutoFilterBuilder
{
    internal string Range { get; }
    internal List<ExcelFilterColumnModel> FilterColumns { get; } = new();
    internal ExcelSortStateModel? SortState { get; private set; }

    internal ExcelAutoFilterBuilder(string range)
    {
        Range = range;
    }

    /// <summary>Adds an explicit discrete value filter (<c>&lt;filters&gt;&lt;filter val="..."/&gt;&lt;/filters&gt;</c>) on zero-based column offset <paramref name="colId0Based"/>.</summary>
    public ExcelAutoFilterBuilder FilterValues(int colId0Based, IReadOnlyList<string> values, bool includeBlanks = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(colId0Based);
        ArgumentNullException.ThrowIfNull(values);
        var cleanValues = new string[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            cleanValues[i] = OoxmlXmlSecurity.StripInvalidXmlChars(values[i] ?? string.Empty);
        }

        FilterColumns.Add(new ExcelFilterColumnModel(colId0Based, ExcelFilterColumnKind.Values, Values: cleanValues, IncludeBlanks: includeBlanks));
        return this;
    }

    /// <summary>Adds an explicit discrete value filter on zero-based column offset <paramref name="colId0Based"/>.</summary>
    public ExcelAutoFilterBuilder FilterValues(int colId0Based, params string[] values) =>
        FilterValues(colId0Based, (IReadOnlyList<string>)values, includeBlanks: false);

    /// <summary>Adds a custom filter (<c>&lt;customFilters&gt;</c>) with one or two comparison predicates on zero-based column offset <paramref name="colId0Based"/>.</summary>
    public ExcelAutoFilterBuilder CustomFilter(
        int colId0Based,
        ExcelCustomFilterOperator op1,
        string val1,
        bool andOperator = false,
        ExcelCustomFilterOperator? op2 = null,
        string? val2 = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(colId0Based);
        if (!Enum.IsDefined(op1)) throw new ArgumentOutOfRangeException(nameof(op1));
        if (op2.HasValue && !Enum.IsDefined(op2.Value)) throw new ArgumentOutOfRangeException(nameof(op2));

        FilterColumns.Add(new ExcelFilterColumnModel(
            colId0Based,
            ExcelFilterColumnKind.Custom,
            CustomAndOperator: andOperator,
            CustomOp1: op1,
            CustomVal1: OoxmlXmlSecurity.StripInvalidXmlChars(val1 ?? string.Empty),
            CustomOp2: op2,
            CustomVal2: val2 is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(val2)));
        return this;
    }

    /// <summary>Adds a dynamic filter (<c>&lt;dynamicFilter&gt;</c>) such as <c>aboveAverage</c> or <c>thisMonth</c>.</summary>
    public ExcelAutoFilterBuilder DynamicFilter(
        int colId0Based,
        ExcelDynamicFilterType type,
        double? val = null,
        double? maxVal = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(colId0Based);
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));

        FilterColumns.Add(new ExcelFilterColumnModel(
            colId0Based,
            ExcelFilterColumnKind.Dynamic,
            DynamicType: type,
            DynamicVal: val,
            DynamicMaxVal: maxVal));
        return this;
    }

    /// <summary>Adds a Top/Bottom N or percentage filter (<c>&lt;top10&gt;</c>) on zero-based column offset <paramref name="colId0Based"/>.</summary>
    public ExcelAutoFilterBuilder Top10(
        int colId0Based,
        double count = 10.0,
        bool top = true,
        bool percent = false,
        double? filterVal = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(colId0Based);
        if (!double.IsFinite(count) || count <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Top10 count must be positive.");
        }

        FilterColumns.Add(new ExcelFilterColumnModel(
            colId0Based,
            ExcelFilterColumnKind.Top10,
            Top10Top: top,
            Top10Percent: percent,
            Top10Val: count,
            Top10FilterVal: filterVal));
        return this;
    }

    /// <summary>Configures nested <c>&lt;sortState&gt;</c> inside this AutoFilter.</summary>
    public ExcelAutoFilterBuilder Sort(Action<ExcelSortStateBuilder> configure, string? sortRef = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        string targetRef = string.IsNullOrWhiteSpace(sortRef) ? Range : SpreadsheetAnalyticsHelper.NormalizeRangeRef(sortRef);
        var builder = new ExcelSortStateBuilder(targetRef);
        configure(builder);
        SortState = builder.Model;
        return this;
    }

    internal static XElement BuildAutoFilterElement(string refRange, ExcelAutoFilterBuilder? config, XNamespace s)
    {
        var af = new XElement(s + "autoFilter", new XAttribute("ref", refRange));
        if (config is null)
        {
            return af;
        }

        foreach (ExcelFilterColumnModel col in config.FilterColumns)
        {
            var fc = new XElement(s + "filterColumn", new XAttribute("colId", col.ColumnId.ToString(CultureInfo.InvariantCulture)));
            switch (col.Kind)
            {
                case ExcelFilterColumnKind.Values:
                {
                    var filters = new XElement(s + "filters");
                    if (col.IncludeBlanks) filters.Add(new XAttribute("blank", "1"));
                    if (col.Values is not null)
                    {
                        foreach (string v in col.Values)
                        {
                            filters.Add(new XElement(s + "filter", new XAttribute("val", v)));
                        }
                    }
                    fc.Add(filters);
                    break;
                }

                case ExcelFilterColumnKind.Custom:
                {
                    var custom = new XElement(s + "customFilters");
                    if (col.CustomAndOperator && col.CustomOp2.HasValue)
                    {
                        custom.Add(new XAttribute("and", "1"));
                    }
                    custom.Add(new XElement(s + "customFilter",
                        new XAttribute("operator", MapCustomOperator(col.CustomOp1)),
                        new XAttribute("val", col.CustomVal1 ?? string.Empty)));
                    if (col.CustomOp2.HasValue)
                    {
                        custom.Add(new XElement(s + "customFilter",
                            new XAttribute("operator", MapCustomOperator(col.CustomOp2.Value)),
                            new XAttribute("val", col.CustomVal2 ?? string.Empty)));
                    }
                    fc.Add(custom);
                    break;
                }

                case ExcelFilterColumnKind.Dynamic:
                {
                    var dyn = new XElement(s + "dynamicFilter", new XAttribute("type", MapDynamicType(col.DynamicType)));
                    if (col.DynamicVal.HasValue) dyn.Add(new XAttribute("val", col.DynamicVal.Value.ToString("G17", CultureInfo.InvariantCulture)));
                    if (col.DynamicMaxVal.HasValue) dyn.Add(new XAttribute("maxVal", col.DynamicMaxVal.Value.ToString("G17", CultureInfo.InvariantCulture)));
                    fc.Add(dyn);
                    break;
                }

                case ExcelFilterColumnKind.Top10:
                {
                    var top10 = new XElement(s + "top10",
                        new XAttribute("top", col.Top10Top ? "1" : "0"),
                        new XAttribute("percent", col.Top10Percent ? "1" : "0"),
                        new XAttribute("val", col.Top10Val.ToString("G17", CultureInfo.InvariantCulture)));
                    if (col.Top10FilterVal.HasValue)
                    {
                        top10.Add(new XAttribute("filterVal", col.Top10FilterVal.Value.ToString("G17", CultureInfo.InvariantCulture)));
                    }
                    fc.Add(top10);
                    break;
                }
            }

            af.Add(fc);
        }

        if (config.SortState is not null)
        {
            af.Add(BuildSortStateElement(config.SortState, s));
        }

        return af;
    }

    internal static XElement BuildSortStateElement(ExcelSortStateModel sort, XNamespace s)
    {
        var el = new XElement(s + "sortState", new XAttribute("ref", sort.Ref));
        if (sort.ColumnSort) el.Add(new XAttribute("columnSort", "1"));
        if (sort.CaseSensitive) el.Add(new XAttribute("caseSensitive", "1"));
        foreach (ExcelSortConditionModel cond in sort.Conditions)
        {
            var sc = new XElement(s + "sortCondition", new XAttribute("ref", cond.Ref));
            if (cond.Descending) sc.Add(new XAttribute("descending", "1"));
            if (!string.IsNullOrEmpty(cond.CustomList)) sc.Add(new XAttribute("customList", cond.CustomList));
            el.Add(sc);
        }
        return el;
    }

    private static string MapCustomOperator(ExcelCustomFilterOperator op) => op switch
    {
        ExcelCustomFilterOperator.Equal => "equal",
        ExcelCustomFilterOperator.NotEqual => "notEqual",
        ExcelCustomFilterOperator.GreaterThan => "greaterThan",
        ExcelCustomFilterOperator.GreaterThanOrEqual => "greaterThanOrEqual",
        ExcelCustomFilterOperator.LessThan => "lessThan",
        ExcelCustomFilterOperator.LessThanOrEqual => "lessThanOrEqual",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    private static string MapDynamicType(ExcelDynamicFilterType type) => type switch
    {
        ExcelDynamicFilterType.AboveAverage => "aboveAverage",
        ExcelDynamicFilterType.BelowAverage => "belowAverage",
        ExcelDynamicFilterType.Tomorrow => "tomorrow",
        ExcelDynamicFilterType.Today => "today",
        ExcelDynamicFilterType.Yesterday => "yesterday",
        ExcelDynamicFilterType.NextWeek => "nextWeek",
        ExcelDynamicFilterType.ThisWeek => "thisWeek",
        ExcelDynamicFilterType.LastWeek => "lastWeek",
        ExcelDynamicFilterType.NextMonth => "nextMonth",
        ExcelDynamicFilterType.ThisMonth => "thisMonth",
        ExcelDynamicFilterType.LastMonth => "lastMonth",
        ExcelDynamicFilterType.NextQuarter => "nextQuarter",
        ExcelDynamicFilterType.ThisQuarter => "thisQuarter",
        ExcelDynamicFilterType.LastQuarter => "lastQuarter",
        ExcelDynamicFilterType.NextYear => "nextYear",
        ExcelDynamicFilterType.ThisYear => "thisYear",
        ExcelDynamicFilterType.LastYear => "lastYear",
        ExcelDynamicFilterType.YearToDate => "yearToDate",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}
