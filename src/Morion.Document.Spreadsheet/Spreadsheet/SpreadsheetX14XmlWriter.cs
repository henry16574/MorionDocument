using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Built-in Excel conditional formatting icon sets (<c>iconSet/@iconSet</c>).
/// </summary>
public enum ExcelIconSetType
{
    /// <summary>Three colored arrows (<c>3Arrows</c>).</summary>
    ThreeArrows = 0,
    /// <summary>Three gray arrows (<c>3ArrowsGray</c>).</summary>
    ThreeArrowsGray = 1,
    /// <summary>Three flags (<c>3Flags</c>).</summary>
    ThreeFlags = 2,
    /// <summary>Three unrimmed traffic lights (<c>3TrafficLights1</c>).</summary>
    ThreeTrafficLights1 = 3,
    /// <summary>Three rimmed traffic lights (<c>3TrafficLights2</c>).</summary>
    ThreeTrafficLights2 = 4,
    /// <summary>Three signs (<c>3Signs</c>).</summary>
    ThreeSigns = 5,
    /// <summary>Three circled symbols (<c>3Symbols</c>).</summary>
    ThreeSymbols = 6,
    /// <summary>Three uncircled symbols (<c>3Symbols2</c>).</summary>
    ThreeSymbols2 = 7,
    /// <summary>Four colored arrows (<c>4Arrows</c>).</summary>
    FourArrows = 8,
    /// <summary>Four gray arrows (<c>4ArrowsGray</c>).</summary>
    FourArrowsGray = 9,
    /// <summary>Four red-to-black circles (<c>4RedToBlack</c>).</summary>
    FourRedToBlack = 10,
    /// <summary>Four rating bars (<c>4Rating</c>).</summary>
    FourRating = 11,
    /// <summary>Four traffic lights (<c>4TrafficLights</c>).</summary>
    FourTrafficLights = 12,
    /// <summary>Five colored arrows (<c>5Arrows</c>).</summary>
    FiveArrows = 13,
    /// <summary>Five gray arrows (<c>5ArrowsGray</c>).</summary>
    FiveArrowsGray = 14,
    /// <summary>Five rating bars (<c>5Rating</c>).</summary>
    FiveRating = 15,
    /// <summary>Five quarters (<c>5Quarters</c>).</summary>
    FiveQuarters = 16
}

/// <summary>
/// Time periods supported by Excel <c>type="timePeriod"</c> conditional formatting rules.
/// </summary>
public enum ExcelTimePeriod
{
    /// <summary>Today (<c>today</c>).</summary>
    Today = 0,
    /// <summary>Yesterday (<c>yesterday</c>).</summary>
    Yesterday = 1,
    /// <summary>Tomorrow (<c>tomorrow</c>).</summary>
    Tomorrow = 2,
    /// <summary>In the last 7 days (<c>last7Days</c>).</summary>
    Last7Days = 3,
    /// <summary>This month (<c>thisMonth</c>).</summary>
    ThisMonth = 4,
    /// <summary>Last month (<c>lastMonth</c>).</summary>
    LastMonth = 5,
    /// <summary>Next month (<c>nextMonth</c>).</summary>
    NextMonth = 6,
    /// <summary>This week (<c>thisWeek</c>).</summary>
    ThisWeek = 7,
    /// <summary>Last week (<c>lastWeek</c>).</summary>
    LastWeek = 8,
    /// <summary>Next week (<c>nextWeek</c>).</summary>
    NextWeek = 9
}

/// <summary>
/// Value object threshold types for conditional formatting (<c>&lt;cfvo type="..."/&gt;</c>).
/// </summary>
public enum ExcelCfvoType
{
    /// <summary>Minimum value in range (<c>min</c>).</summary>
    Min = 0,
    /// <summary>Maximum value in range (<c>max</c>).</summary>
    Max = 1,
    /// <summary>Explicit numeric value (<c>num</c>).</summary>
    Num = 2,
    /// <summary>Percentage threshold (<c>percent</c>).</summary>
    Percent = 3,
    /// <summary>Percentile threshold (<c>percentile</c>).</summary>
    Percentile = 4,
    /// <summary>Formula threshold (<c>formula</c>).</summary>
    Formula = 5
}

/// <summary>
/// Represents a conditional formatting threshold value object (<c>&lt;cfvo&gt;</c>).
/// </summary>
/// <param name="Type">Threshold kind.</param>
/// <param name="Value">Optional value or formula (required for <see cref="ExcelCfvoType.Num"/>, <see cref="ExcelCfvoType.Percent"/>, <see cref="ExcelCfvoType.Percentile"/>, and <see cref="ExcelCfvoType.Formula"/>).</param>
/// <param name="GreaterThanOrEqual">For icon sets, whether threshold uses <c>&gt;=</c> (default <see langword="true"/>) or <c>&gt;</c>.</param>
public readonly record struct ExcelCfvo(
    ExcelCfvoType Type,
    string? Value = null,
    bool GreaterThanOrEqual = true);

/// <summary>
/// Built-in totals-row aggregation functions for Excel Table (<c>ListObject</c>) columns (<c>tableColumn/@totalsRowFunction</c>).
/// </summary>
public enum ExcelTableTotalsFunction
{
    /// <summary>No totals aggregation (<c>none</c>).</summary>
    None = 0,
    /// <summary>Sum (<c>sum</c>).</summary>
    Sum = 1,
    /// <summary>Minimum (<c>min</c>).</summary>
    Min = 2,
    /// <summary>Maximum (<c>max</c>).</summary>
    Max = 3,
    /// <summary>Average (<c>average</c>).</summary>
    Average = 4,
    /// <summary>Count non-empty (<c>count</c>).</summary>
    Count = 5,
    /// <summary>Count numbers (<c>countNums</c>).</summary>
    CountNums = 6,
    /// <summary>Standard deviation (<c>stdDev</c>).</summary>
    StdDev = 7,
    /// <summary>Variance (<c>var</c>).</summary>
    Var = 8,
    /// <summary>Custom totals formula (<c>custom</c>, paired with <see cref="ExcelTableColumnOptions.TotalsRowFormula"/>).</summary>
    Custom = 9
}

/// <summary>
/// Configures column-level options for an Excel Table (<c>xl/tables/table*.xml</c> <c>&lt;tableColumn&gt;</c>).
/// </summary>
public sealed class ExcelTableColumnOptions
{
    /// <summary>Gets or sets the totals-row label text (<c>totalsRowLabel</c>, typically on the first column).</summary>
    public string? TotalsRowLabel { get; set; }

    /// <summary>Gets or sets the totals-row built-in function (<c>totalsRowFunction</c>).</summary>
    public ExcelTableTotalsFunction TotalsRowFunction { get; set; } = ExcelTableTotalsFunction.None;

    /// <summary>Gets or sets an optional custom totals-row formula (<c>&lt;totalsRowFormula&gt;</c>, sets <c>totalsRowFunction="custom"</c>).</summary>
    public string? TotalsRowFormula { get; set; }

    /// <summary>Gets or sets an optional calculated column formula (<c>&lt;calculatedColumnFormula&gt;</c>).</summary>
    public string? CalculatedColumnFormula { get; set; }
}

/// <summary>
/// Configures full enterprise Excel Table (<c>ListObject</c>) options including totals rows, calculated columns,
/// header visibility, and banding styles.
/// </summary>
public sealed class ExcelTableOptions
{
    /// <summary>Gets or sets the Excel built-in table style name (default: <c>"TableStyleMedium2"</c>).</summary>
    public string? StyleName { get; set; }

    /// <summary>Gets or sets whether a header row is present (<c>headerRowCount</c>, default: <see langword="true"/>).</summary>
    public bool HasHeaderRow { get; set; } = true;

    /// <summary>Gets or sets whether a totals row is present (<c>totalsRowCount="1"</c>, <c>totalsRowShown="1"</c>).</summary>
    public bool ShowTotalsRow { get; set; }

    /// <summary>Gets or sets whether row banding stripes are enabled (default: <see langword="true"/>).</summary>
    public bool ShowRowStripes { get; set; } = true;

    /// <summary>Gets or sets whether column banding stripes are enabled (<c>showColumnStripes="1"</c>).</summary>
    public bool ShowColumnStripes { get; set; }

    /// <summary>Gets or sets whether the first column is highlighted.</summary>
    public bool ShowFirstColumn { get; set; }

    /// <summary>Gets or sets whether the last column is highlighted.</summary>
    public bool ShowLastColumn { get; set; }

    internal Dictionary<int, ExcelTableColumnOptions> ColumnConfigs { get; } = new();

    /// <summary>Configures options for a 1-based table column index.</summary>
    public ExcelTableOptions ConfigureColumn(int tableColumn1Based, Action<ExcelTableColumnOptions> configure)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tableColumn1Based, 1);
        ArgumentNullException.ThrowIfNull(configure);
        if (!ColumnConfigs.TryGetValue(tableColumn1Based, out ExcelTableColumnOptions? col))
        {
            col = new ExcelTableColumnOptions();
            ColumnConfigs[tableColumn1Based] = col;
        }

        configure(col);
        return this;
    }
}

internal enum X14CfRuleKind
{
    DataBar = 0,
    Expression = 1,
    IconSet = 2
}

internal sealed record X14CfRuleModel(
    X14CfRuleKind Kind,
    string Sqref,
    string? Formula,
    string? FillColorHex,
    string? BorderColorHex,
    string? NegativeFillColorHex,
    string? NegativeBorderColorHex,
    string? AxisColorHex,
    bool Gradient,
    string? AxisPosition,
    string? FontColorHex,
    bool Bold,
    bool Italic,
    string? IconSetName,
    bool ShowValue,
    bool Reverse,
    IReadOnlyList<ExcelCfvo>? Thresholds);

/// <summary>
/// Fluent builder for Office 2010+ <c>x14:conditionalFormatting</c> extension rules stored in worksheet <c>&lt;extLst&gt;</c>
/// (gradient/negative data bars, Office 2010+ icon sets, and cross-sheet formula conditional formatting).
/// </summary>
public sealed class ExcelX14ConditionalFormattingBuilder
{
    private readonly string _sqref;
    internal List<X14CfRuleModel> Rules { get; } = new();

    internal ExcelX14ConditionalFormattingBuilder(string sqref)
    {
        _sqref = sqref;
    }

    /// <summary>
    /// Adds an <c>x14:dataBar</c> supporting gradient fills, explicit borders, negative bar coloring, and midpoint axis styling.
    /// </summary>
    public ExcelX14ConditionalFormattingBuilder DataBar(
        string fillColorHex,
        string? borderColorHex = null,
        string? negativeFillColorHex = "FF0000",
        string? negativeBorderColorHex = null,
        string? axisColorHex = "000000",
        bool gradient = true,
        string axisPosition = "automatic",
        bool showValue = true)
    {
        Rules.Add(new X14CfRuleModel(
            X14CfRuleKind.DataBar,
            _sqref,
            Formula: null,
            FillColorHex: DocumentColor.NormalizeArgbHex(fillColorHex),
            BorderColorHex: string.IsNullOrWhiteSpace(borderColorHex) ? null : DocumentColor.NormalizeArgbHex(borderColorHex),
            NegativeFillColorHex: string.IsNullOrWhiteSpace(negativeFillColorHex) ? null : DocumentColor.NormalizeArgbHex(negativeFillColorHex),
            NegativeBorderColorHex: string.IsNullOrWhiteSpace(negativeBorderColorHex) ? null : DocumentColor.NormalizeArgbHex(negativeBorderColorHex),
            AxisColorHex: string.IsNullOrWhiteSpace(axisColorHex) ? null : DocumentColor.NormalizeArgbHex(axisColorHex),
            Gradient: gradient,
            AxisPosition: axisPosition,
            FontColorHex: null,
            Bold: false,
            Italic: false,
            IconSetName: null,
            ShowValue: showValue,
            Reverse: false,
            Thresholds: null));
        return this;
    }

    /// <summary>
    /// Adds an <c>x14:cfRule type="expression"</c> supporting cross-sheet formula references (for example, <c>"=Sheet2!$A$1&gt;0"</c>).
    /// </summary>
    public ExcelX14ConditionalFormattingBuilder WhenCrossSheetFormula(
        string formula,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false,
        bool italic = false)
    {
        string clean = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula);
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Formula cannot be empty.", nameof(formula));
        }

        Rules.Add(new X14CfRuleModel(
            X14CfRuleKind.Expression,
            _sqref,
            Formula: clean,
            FillColorHex: string.IsNullOrWhiteSpace(fillHex) ? null : DocumentColor.NormalizeArgbHex(fillHex),
            BorderColorHex: null,
            NegativeFillColorHex: null,
            NegativeBorderColorHex: null,
            AxisColorHex: null,
            Gradient: false,
            AxisPosition: null,
            FontColorHex: string.IsNullOrWhiteSpace(fontColorHex) ? null : DocumentColor.NormalizeArgbHex(fontColorHex),
            Bold: bold,
            Italic: italic,
            IconSetName: null,
            ShowValue: true,
            Reverse: false,
            Thresholds: null));
        return this;
    }

    /// <summary>
    /// Adds an Office 2010+ <c>x14:iconSet</c> rule (for example, <c>"3Triangles"</c>, <c>"3Stars"</c>, or <c>"5Boxes"</c>).
    /// </summary>
    public ExcelX14ConditionalFormattingBuilder IconSet(
        string x14IconSetName,
        bool showValue = true,
        bool reverse = false,
        IReadOnlyList<ExcelCfvo>? thresholds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(x14IconSetName);
        Rules.Add(new X14CfRuleModel(
            X14CfRuleKind.IconSet,
            _sqref,
            Formula: null,
            FillColorHex: null,
            BorderColorHex: null,
            NegativeFillColorHex: null,
            NegativeBorderColorHex: null,
            AxisColorHex: null,
            Gradient: false,
            AxisPosition: null,
            FontColorHex: null,
            Bold: false,
            Italic: false,
            IconSetName: OoxmlXmlSecurity.StripInvalidXmlChars(x14IconSetName.Trim()),
            ShowValue: showValue,
            Reverse: reverse,
            Thresholds: thresholds));
        return this;
    }
}

internal static class SpreadsheetX14XmlWriter
{
    internal static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    internal static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";
    internal const string X14CfExtUri = "{78C0D931-6437-407d-A8EE-F0AAD7539E65}";
    internal const string X14DvExtUri = "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}";

    internal static XElement? BuildWorksheetExtLst(
        WorksheetBuilder ws,
        XNamespace s,
        XNamespace? r = null,
        string? slicerPartRelId = null,
        string? timelinePartRelId = null)
    {
        bool hasX14Cf = ws.X14ConditionalFormattings.Count > 0;
        bool hasX14Dv = ws.X14DataValidations.Count > 0;
        bool hasSparklines = ws.SparklineGroups.Count > 0;
        bool hasSlicers = !string.IsNullOrEmpty(slicerPartRelId);
        bool hasTimelines = !string.IsNullOrEmpty(timelinePartRelId);
        if (!hasX14Cf && !hasX14Dv && !hasSparklines && !hasSlicers && !hasTimelines)
        {
            return null;
        }

        var extLst = new XElement(s + "extLst");

        if (hasX14Cf)
        {
            var cfs = new XElement(X14 + "conditionalFormattings");
            int seq = 1;
            foreach (X14CfRuleModel rule in ws.X14ConditionalFormattings)
            {
                string ruleGuid = SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid(
                    $"x14cf:{ws.Name}:{rule.Sqref}:{seq}");
                var cfEl = new XElement(X14 + "conditionalFormatting",
                    new XAttribute(XNamespace.Xmlns + "xm", Xm.NamespaceName));
                var cfRule = new XElement(X14 + "cfRule",
                    new XAttribute("type", rule.Kind switch
                    {
                        X14CfRuleKind.DataBar => "dataBar",
                        X14CfRuleKind.IconSet => "iconSet",
                        _ => "expression"
                    }),
                    new XAttribute("id", ruleGuid));

                if (rule.Kind == X14CfRuleKind.Expression)
                {
                    cfRule.Add(new XAttribute("priority", seq.ToString(CultureInfo.InvariantCulture)));
                    string compatFormula = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rule.Formula!);
                    cfRule.Add(new XElement(Xm + "f", compatFormula));
                    XElement? dxf = BuildX14DxfElement(rule, s);
                    if (dxf is not null) cfRule.Add(dxf);
                }
                else if (rule.Kind == X14CfRuleKind.DataBar)
                {
                    var db = new XElement(X14 + "dataBar",
                        new XAttribute("minLength", "0"),
                        new XAttribute("maxLength", "100"),
                        new XAttribute("gradient", rule.Gradient ? "1" : "0"));
                    if (!rule.ShowValue) db.Add(new XAttribute("showValue", "0"));
                    if (!string.IsNullOrEmpty(rule.BorderColorHex)) db.Add(new XAttribute("border", "1"));
                    if (!string.IsNullOrEmpty(rule.NegativeFillColorHex)) db.Add(new XAttribute("negativeBarColorSameAsPositive", "0"));
                    if (!string.IsNullOrEmpty(rule.NegativeBorderColorHex)) db.Add(new XAttribute("negativeBarBorderColorSameAsPositive", "0"));
                    if (!string.IsNullOrEmpty(rule.AxisPosition) && !string.Equals(rule.AxisPosition, "automatic", StringComparison.OrdinalIgnoreCase))
                    {
                        db.Add(new XAttribute("axisPosition", rule.AxisPosition));
                    }

                    // Strict x14:dataBar sequence: cfvo (2), fillColor, borderColor, negativeFillColor, negativeBorderColor, axisColor
                    db.Add(new XElement(X14 + "cfvo", new XAttribute("type", "autoMin")));
                    db.Add(new XElement(X14 + "cfvo", new XAttribute("type", "autoMax")));
                    if (!string.IsNullOrEmpty(rule.FillColorHex))
                        db.Add(new XElement(X14 + "fillColor", new XAttribute("rgb", rule.FillColorHex)));
                    if (!string.IsNullOrEmpty(rule.BorderColorHex))
                        db.Add(new XElement(X14 + "borderColor", new XAttribute("rgb", rule.BorderColorHex)));
                    if (!string.IsNullOrEmpty(rule.NegativeFillColorHex))
                        db.Add(new XElement(X14 + "negativeFillColor", new XAttribute("rgb", rule.NegativeFillColorHex)));
                    if (!string.IsNullOrEmpty(rule.NegativeBorderColorHex))
                        db.Add(new XElement(X14 + "negativeBorderColor", new XAttribute("rgb", rule.NegativeBorderColorHex)));
                    if (!string.IsNullOrEmpty(rule.AxisColorHex))
                        db.Add(new XElement(X14 + "axisColor", new XAttribute("rgb", rule.AxisColorHex)));
                    cfRule.Add(db);
                }
                else if (rule.Kind == X14CfRuleKind.IconSet)
                {
                    var iconSet = new XElement(X14 + "iconSet",
                        new XAttribute("iconSet", rule.IconSetName ?? "3Triangles"));
                    if (!rule.ShowValue) iconSet.Add(new XAttribute("showValue", "0"));
                    if (rule.Reverse) iconSet.Add(new XAttribute("reverse", "1"));

                    IReadOnlyList<ExcelCfvo> thresholds = rule.Thresholds is { Count: >= 3 }
                        ? rule.Thresholds
                        : GetDefaultIconSetThresholds(rule.IconSetName ?? "3Triangles");
                    for (int t = 0; t < thresholds.Count; t++)
                    {
                        ExcelCfvo cfvo = thresholds[t];
                        var cfvoEl = new XElement(X14 + "cfvo", new XAttribute("type", MapCfvoType(cfvo.Type)));
                        if (!cfvo.GreaterThanOrEqual) cfvoEl.Add(new XAttribute("gte", "0"));
                        if (!string.IsNullOrEmpty(cfvo.Value))
                        {
                            cfvoEl.Add(new XElement(Xm + "f", cfvo.Value));
                        }
                        iconSet.Add(cfvoEl);
                    }
                    cfRule.Add(iconSet);
                }

                cfEl.Add(cfRule);
                cfEl.Add(new XElement(Xm + "sqref", rule.Sqref));
                cfs.Add(cfEl);
                seq++;
            }

            extLst.Add(new XElement(s + "ext",
                new XAttribute("uri", X14CfExtUri),
                new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                cfs));
        }

        if (hasX14Dv)
        {
            var dvs = new XElement(X14 + "dataValidations",
                new XAttribute("count", ws.X14DataValidations.Count.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(XNamespace.Xmlns + "xm", Xm.NamespaceName));

            foreach (DataValidationModel dv in ws.X14DataValidations)
            {
                var el = new XElement(X14 + "dataValidation",
                    new XAttribute("type", dv.ValidationType));
                if (dv.Operator.HasValue)
                {
                    el.Add(new XAttribute("operator", SpreadsheetAnalyticsHelper.MapOperator(dv.Operator.Value)));
                }
                el.Add(new XAttribute("allowBlank", dv.AllowBlank ? "1" : "0"));
                if (dv.HideDropDown) el.Add(new XAttribute("showDropDown", "1"));
                if (dv.PromptTitle is not null || dv.PromptMessage is not null)
                {
                    el.Add(new XAttribute("showInputMessage", "1"));
                    if (!string.IsNullOrEmpty(dv.PromptTitle)) el.Add(new XAttribute("promptTitle", dv.PromptTitle));
                    if (!string.IsNullOrEmpty(dv.PromptMessage)) el.Add(new XAttribute("prompt", dv.PromptMessage));
                }
                if (dv.ErrorTitle is not null || dv.ErrorMessage is not null)
                {
                    el.Add(new XAttribute("showErrorMessage", "1"));
                    el.Add(new XAttribute("errorStyle", dv.ErrorStyle switch
                    {
                        ValidationErrorStyle.Warning => "warning",
                        ValidationErrorStyle.Information => "information",
                        _ => "stop"
                    }));
                    if (!string.IsNullOrEmpty(dv.ErrorTitle)) el.Add(new XAttribute("errorTitle", dv.ErrorTitle));
                    if (!string.IsNullOrEmpty(dv.ErrorMessage)) el.Add(new XAttribute("error", dv.ErrorMessage));
                }

                // Strict x14:dataValidation child sequence: x14:formula1, x14:formula2, xm:sqref
                if (!string.IsNullOrEmpty(dv.Formula1))
                {
                    el.Add(new XElement(X14 + "formula1",
                        new XElement(Xm + "f", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(dv.Formula1))));
                }
                if (!string.IsNullOrEmpty(dv.Formula2))
                {
                    el.Add(new XElement(X14 + "formula2",
                        new XElement(Xm + "f", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(dv.Formula2))));
                }
                el.Add(new XElement(Xm + "sqref", dv.Sqref));
                dvs.Add(el);
            }

            extLst.Add(new XElement(s + "ext",
                new XAttribute("uri", X14DvExtUri),
                new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                dvs));
        }

        if (hasSparklines)
        {
            XElement? sparkExt = SpreadsheetSparklinesAndSlicersXmlWriter.BuildSparklineGroupsExt(ws.SparklineGroups, s);
            if (sparkExt is not null)
            {
                extLst.Add(sparkExt);
            }
        }

        if (hasSlicers && r is not null)
        {
            extLst.Add(SpreadsheetSparklinesAndSlicersXmlWriter.BuildWorksheetSlicerListExt(slicerPartRelId!, s, r));
        }

        if (hasTimelines && r is not null)
        {
            extLst.Add(SpreadsheetSparklinesAndSlicersXmlWriter.BuildWorksheetTimelineRefsExt(timelinePartRelId!, s, r));
        }

        return extLst.HasElements ? extLst : null;
    }

    private static XElement? BuildX14DxfElement(X14CfRuleModel rule, XNamespace s)
    {
        bool hasFont = rule.Bold || rule.Italic || !string.IsNullOrEmpty(rule.FontColorHex);
        bool hasFill = !string.IsNullOrEmpty(rule.FillColorHex);
        if (!hasFont && !hasFill) return null;

        var dxf = new XElement(X14 + "dxf");
        if (hasFont)
        {
            var f = new XElement(s + "font");
            if (rule.Bold) f.Add(new XElement(s + "b"));
            if (rule.Italic) f.Add(new XElement(s + "i"));
            if (!string.IsNullOrEmpty(rule.FontColorHex))
                f.Add(new XElement(s + "color", new XAttribute("rgb", rule.FontColorHex)));
            dxf.Add(f);
        }

        if (hasFill)
        {
            dxf.Add(new XElement(s + "fill",
                new XElement(s + "patternFill",
                    new XAttribute("patternType", "solid"),
                    new XElement(s + "fgColor", new XAttribute("rgb", rule.FillColorHex!)),
                    new XElement(s + "bgColor", new XAttribute("rgb", rule.FillColorHex!)))));
        }

        return dxf;
    }

    internal static string MapIconSetType(ExcelIconSetType iconSet) => iconSet switch
    {
        ExcelIconSetType.ThreeArrows => "3Arrows",
        ExcelIconSetType.ThreeArrowsGray => "3ArrowsGray",
        ExcelIconSetType.ThreeFlags => "3Flags",
        ExcelIconSetType.ThreeTrafficLights1 => "3TrafficLights1",
        ExcelIconSetType.ThreeTrafficLights2 => "3TrafficLights2",
        ExcelIconSetType.ThreeSigns => "3Signs",
        ExcelIconSetType.ThreeSymbols => "3Symbols",
        ExcelIconSetType.ThreeSymbols2 => "3Symbols2",
        ExcelIconSetType.FourArrows => "4Arrows",
        ExcelIconSetType.FourArrowsGray => "4ArrowsGray",
        ExcelIconSetType.FourRedToBlack => "4RedToBlack",
        ExcelIconSetType.FourRating => "4Rating",
        ExcelIconSetType.FourTrafficLights => "4TrafficLights",
        ExcelIconSetType.FiveArrows => "5Arrows",
        ExcelIconSetType.FiveArrowsGray => "5ArrowsGray",
        ExcelIconSetType.FiveRating => "5Rating",
        ExcelIconSetType.FiveQuarters => "5Quarters",
        _ => throw new ArgumentOutOfRangeException(nameof(iconSet))
    };

    internal static string MapTimePeriod(ExcelTimePeriod period) => period switch
    {
        ExcelTimePeriod.Today => "today",
        ExcelTimePeriod.Yesterday => "yesterday",
        ExcelTimePeriod.Tomorrow => "tomorrow",
        ExcelTimePeriod.Last7Days => "last7Days",
        ExcelTimePeriod.ThisMonth => "thisMonth",
        ExcelTimePeriod.LastMonth => "lastMonth",
        ExcelTimePeriod.NextMonth => "nextMonth",
        ExcelTimePeriod.ThisWeek => "thisWeek",
        ExcelTimePeriod.LastWeek => "lastWeek",
        ExcelTimePeriod.NextWeek => "nextWeek",
        _ => throw new ArgumentOutOfRangeException(nameof(period))
    };

    internal static string MapCfvoType(ExcelCfvoType type) => type switch
    {
        ExcelCfvoType.Min => "min",
        ExcelCfvoType.Max => "max",
        ExcelCfvoType.Num => "num",
        ExcelCfvoType.Percent => "percent",
        ExcelCfvoType.Percentile => "percentile",
        ExcelCfvoType.Formula => "formula",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    internal static string MapTotalsFunction(ExcelTableTotalsFunction fn) => fn switch
    {
        ExcelTableTotalsFunction.None => "none",
        ExcelTableTotalsFunction.Sum => "sum",
        ExcelTableTotalsFunction.Min => "min",
        ExcelTableTotalsFunction.Max => "max",
        ExcelTableTotalsFunction.Average => "average",
        ExcelTableTotalsFunction.Count => "count",
        ExcelTableTotalsFunction.CountNums => "countNums",
        ExcelTableTotalsFunction.StdDev => "stdDev",
        ExcelTableTotalsFunction.Var => "var",
        ExcelTableTotalsFunction.Custom => "custom",
        _ => throw new ArgumentOutOfRangeException(nameof(fn))
    };

    private static readonly ExcelCfvo[] DefaultIconSet3Thresholds =
    [
        new(ExcelCfvoType.Percent, "0"),
        new(ExcelCfvoType.Percent, "33"),
        new(ExcelCfvoType.Percent, "67")
    ];

    private static readonly ExcelCfvo[] DefaultIconSet4Thresholds =
    [
        new(ExcelCfvoType.Percent, "0"),
        new(ExcelCfvoType.Percent, "25"),
        new(ExcelCfvoType.Percent, "50"),
        new(ExcelCfvoType.Percent, "75")
    ];

    private static readonly ExcelCfvo[] DefaultIconSet5Thresholds =
    [
        new(ExcelCfvoType.Percent, "0"),
        new(ExcelCfvoType.Percent, "20"),
        new(ExcelCfvoType.Percent, "40"),
        new(ExcelCfvoType.Percent, "60"),
        new(ExcelCfvoType.Percent, "80")
    ];

    internal static IReadOnlyList<ExcelCfvo> GetDefaultIconSetThresholds(string iconSetName)
    {
        if (iconSetName.StartsWith('5')) return DefaultIconSet5Thresholds;
        if (iconSetName.StartsWith('4')) return DefaultIconSet4Thresholds;
        return DefaultIconSet3Thresholds;
    }
}
