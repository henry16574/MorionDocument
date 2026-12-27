using System;
using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Comparison operators for SpreadsheetML conditional formatting and data validation rules.
/// </summary>
public enum ConditionalOperator
{
    /// <summary>Represents the greater than member.</summary>
    GreaterThan = 0,
    /// <summary>Represents the less than member.</summary>
    LessThan = 1,
    /// <summary>Represents the equal member.</summary>
    Equal = 2,
    /// <summary>Represents the not equal member.</summary>
    NotEqual = 3,
    /// <summary>Represents the between member.</summary>
    Between = 4,
    /// <summary>Represents the greater than or equal member.</summary>
    GreaterThanOrEqual = 5,
    /// <summary>Represents the less than or equal member.</summary>
    LessThanOrEqual = 6,
    /// <summary>Represents the not between member (<c>notBetween</c>).</summary>
    NotBetween = 7
}

/// <summary>
/// Error alert severity styles for SpreadsheetML data validation.
/// </summary>
public enum ValidationErrorStyle
{
    /// <summary>Represents the stop member.</summary>
    Stop = 0,
    /// <summary>Represents the warning member.</summary>
    Warning = 1,
    /// <summary>Represents the information member.</summary>
    Information = 2
}

internal sealed record WorksheetChartModel(
    ChartBuilder Builder,
    int FromCol1Based,
    int FromRow1Based,
    int ToCol1Based,
    int ToRow1Based);

internal sealed record NamedRangeModel(
    string Name,
    string Formula,
    string? LocalSheetName);

internal sealed record WorksheetHyperlinkModel(
    string CellRef,
    string? Url,
    string? TargetLocation,
    string? DisplayText,
    string? Tooltip);

internal sealed record ExcelTableModel(
    string Name,
    string Range,
    string StyleName,
    bool ShowRowStripes,
    bool ShowFirstColumn,
    bool ShowLastColumn,
    bool ShowColumnStripes = false,
    bool HasHeaderRow = true,
    bool ShowTotalsRow = false,
    IReadOnlyDictionary<int, ExcelTableColumnOptions>? ColumnConfigs = null);

internal enum ConditionalRuleKind
{
    CellIs = 0,
    Expression = 1,
    ColorScale2 = 2,
    ColorScale3 = 3,
    DataBar = 4,
    IconSet = 5,
    Top10 = 6,
    AboveAverage = 7,
    DuplicateValues = 8,
    UniqueValues = 9,
    TimePeriod = 10,
    ContainsBlanks = 11,
    NotContainsBlanks = 12,
    BeginsWith = 13,
    EndsWith = 14,
    ContainsText = 15
}

internal sealed record ConditionalRuleModel(
    ConditionalRuleKind Kind,
    ConditionalOperator? Operator,
    string? Formula1,
    string? Formula2,
    string? FillHex,
    string? FontColorHex,
    bool Bold,
    string? MinColorHex,
    string? MidColorHex,
    string? MaxColorHex,
    bool StopIfTrue = false,
    ExcelIconSetType? IconSetType = null,
    bool ShowValue = true,
    bool Reverse = false,
    IReadOnlyList<ExcelCfvo>? CustomCfvos = null,
    int? Rank = null,
    bool Percent = false,
    bool Bottom = false,
    bool AboveAverageFlag = true,
    bool EqualAverage = false,
    int? StdDev = null,
    ExcelTimePeriod? TimePeriod = null,
    string? TextMatch = null);

internal sealed record ConditionalFormattingRuleGroup(
    string Sqref,
    IReadOnlyList<ConditionalRuleModel> Rules);

/// <summary>
/// Fluent builder for conditional formatting rules on a worksheet range.
/// </summary>
public sealed class ConditionalFormattingBuilder
{
    private readonly List<ConditionalRuleModel> _rules = new();

    internal IReadOnlyList<ConditionalRuleModel> Rules => _rules;

    /// <summary>Performs the color scale2 operation.</summary>
    public ConditionalFormattingBuilder ColorScale2(string minHex, string maxHex)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ColorScale2,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(minHex),
            null,
            DocumentColor.NormalizeArgbHex(maxHex)));
        return this;
    }

    /// <summary>Performs the color scale3 operation.</summary>
    public ConditionalFormattingBuilder ColorScale3(string minHex, string midHex, string maxHex)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ColorScale3,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(minHex),
            DocumentColor.NormalizeArgbHex(midHex),
            DocumentColor.NormalizeArgbHex(maxHex)));
        return this;
    }

    /// <summary>Performs the data bar operation.</summary>
    public ConditionalFormattingBuilder DataBar(string colorHex)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.DataBar,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(colorHex),
            null, null));
        return this;
    }

    /// <summary>Performs the when cell value operation.</summary>
    public ConditionalFormattingBuilder WhenCellValue(
        ConditionalOperator op,
        string formula1,
        string? formula2 = null,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false)
    {
        if (!Enum.IsDefined(op))
        {
            throw new ArgumentOutOfRangeException(nameof(op));
        }

        string clean1 = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula1);
        if (string.IsNullOrEmpty(clean1))
        {
            throw new ArgumentException("Formula1 cannot be empty.", nameof(formula1));
        }

        string? clean2 = formula2 is null ? null : SpreadsheetAnalyticsHelper.StripLeadingEquals(formula2);
        if (op is ConditionalOperator.Between or ConditionalOperator.NotBetween && string.IsNullOrEmpty(clean2))
        {
            throw new ArgumentException("Formula2 is required for Between/NotBetween operator.", nameof(formula2));
        }

        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.CellIs,
            op,
            clean1,
            clean2,
            string.IsNullOrWhiteSpace(fillHex) ? null : DocumentColor.NormalizeArgbHex(fillHex),
            string.IsNullOrWhiteSpace(fontColorHex) ? null : DocumentColor.NormalizeArgbHex(fontColorHex),
            bold,
            null, null, null));
        return this;
    }

    /// <summary>Performs the when formula operation.</summary>
    public ConditionalFormattingBuilder WhenFormula(
        string formula,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false)
    {
        string clean = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula);
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Formula cannot be empty.", nameof(formula));
        }

        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.Expression,
            null,
            clean,
            null,
            string.IsNullOrWhiteSpace(fillHex) ? null : DocumentColor.NormalizeArgbHex(fillHex),
            string.IsNullOrWhiteSpace(fontColorHex) ? null : DocumentColor.NormalizeArgbHex(fontColorHex),
            bold,
            null, null, null));
        return this;
    }

    /// <summary>Marks the most recently added conditional formatting rule with <c>stopIfTrue="1"</c>.</summary>
    public ConditionalFormattingBuilder StopIfTrue(bool stop = true)
    {
        if (_rules.Count > 0)
        {
            _rules[^1] = _rules[^1] with { StopIfTrue = stop };
        }
        return this;
    }

    /// <summary>Adds a two-color scale rule with custom <see cref="ExcelCfvo"/> thresholds.</summary>
    public ConditionalFormattingBuilder ColorScale2(string minHex, string maxHex, ExcelCfvo minThreshold, ExcelCfvo maxThreshold)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ColorScale2,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(minHex),
            null,
            DocumentColor.NormalizeArgbHex(maxHex),
            CustomCfvos: [minThreshold, maxThreshold]));
        return this;
    }

    /// <summary>Adds a three-color scale rule with custom <see cref="ExcelCfvo"/> thresholds.</summary>
    public ConditionalFormattingBuilder ColorScale3(
        string minHex, string midHex, string maxHex,
        ExcelCfvo minThreshold, ExcelCfvo midThreshold, ExcelCfvo maxThreshold)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ColorScale3,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(minHex),
            DocumentColor.NormalizeArgbHex(midHex),
            DocumentColor.NormalizeArgbHex(maxHex),
            CustomCfvos: [minThreshold, midThreshold, maxThreshold]));
        return this;
    }

    /// <summary>Adds a data bar rule with custom <see cref="ExcelCfvo"/> min/max thresholds.</summary>
    public ConditionalFormattingBuilder DataBar(string colorHex, ExcelCfvo minThreshold, ExcelCfvo maxThreshold, bool showValue = true)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.DataBar,
            null, null, null, null, null, false,
            DocumentColor.NormalizeArgbHex(colorHex),
            null, null,
            ShowValue: showValue,
            CustomCfvos: [minThreshold, maxThreshold]));
        return this;
    }

    /// <summary>Adds an icon set conditional formatting rule (<c>type="iconSet"</c>).</summary>
    public ConditionalFormattingBuilder IconSet(
        ExcelIconSetType iconSet,
        bool showValue = true,
        bool reverse = false,
        IReadOnlyList<ExcelCfvo>? thresholds = null)
    {
        if (!Enum.IsDefined(iconSet)) throw new ArgumentOutOfRangeException(nameof(iconSet));
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.IconSet,
            null, null, null, null, null, false, null, null, null,
            IconSetType: iconSet,
            ShowValue: showValue,
            Reverse: reverse,
            CustomCfvos: thresholds));
        return this;
    }

    /// <summary>Adds a Top/Bottom N or percentage rule (<c>type="top10"</c>).</summary>
    public ConditionalFormattingBuilder Top10(
        int rank = 10,
        bool percent = false,
        bool bottom = false,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false,
        bool stopIfTrue = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rank, 1);
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.Top10,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            Rank: rank,
            Percent: percent,
            Bottom: bottom));
        return this;
    }

    /// <summary>Adds an Above/Below Average rule (<c>type="aboveAverage"</c>).</summary>
    public ConditionalFormattingBuilder AboveAverage(
        bool above = true,
        bool equalAverage = false,
        int? stdDev = null,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false,
        bool stopIfTrue = false)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.AboveAverage,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            AboveAverageFlag: above,
            EqualAverage: equalAverage,
            StdDev: stdDev));
        return this;
    }

    /// <summary>Highlights duplicate cell values (<c>type="duplicateValues"</c>).</summary>
    public ConditionalFormattingBuilder DuplicateValues(
        string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.DuplicateValues,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue));
        return this;
    }

    /// <summary>Highlights unique cell values (<c>type="uniqueValues"</c>).</summary>
    public ConditionalFormattingBuilder UniqueValues(
        string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.UniqueValues,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue));
        return this;
    }

    /// <summary>Highlights dates falling in a relative time period (<c>type="timePeriod"</c>).</summary>
    public ConditionalFormattingBuilder TimePeriod(
        ExcelTimePeriod period,
        string? fillHex = null,
        string? fontColorHex = null,
        bool bold = false,
        bool stopIfTrue = false)
    {
        if (!Enum.IsDefined(period)) throw new ArgumentOutOfRangeException(nameof(period));
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.TimePeriod,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            TimePeriod: period));
        return this;
    }

    /// <summary>Highlights blank cells (<c>type="containsBlanks"</c>).</summary>
    public ConditionalFormattingBuilder ContainsBlanks(
        string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ContainsBlanks,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue));
        return this;
    }

    /// <summary>Highlights non-blank cells (<c>type="notContainsBlanks"</c>).</summary>
    public ConditionalFormattingBuilder NotContainsBlanks(
        string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.NotContainsBlanks,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue));
        return this;
    }

    /// <summary>Highlights cells whose text begins with <paramref name="prefix"/> (<c>type="beginsWith"</c>).</summary>
    public ConditionalFormattingBuilder BeginsWith(
        string prefix, string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.BeginsWith,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            TextMatch: OoxmlXmlSecurity.StripInvalidXmlChars(prefix)));
        return this;
    }

    /// <summary>Highlights cells whose text ends with <paramref name="suffix"/> (<c>type="endsWith"</c>).</summary>
    public ConditionalFormattingBuilder EndsWith(
        string suffix, string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(suffix);
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.EndsWith,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            TextMatch: OoxmlXmlSecurity.StripInvalidXmlChars(suffix)));
        return this;
    }

    /// <summary>Highlights cells containing <paramref name="text"/> (<c>type="containsText"</c>).</summary>
    public ConditionalFormattingBuilder ContainsText(
        string text, string? fillHex = null, string? fontColorHex = null, bool bold = false, bool stopIfTrue = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        _rules.Add(new ConditionalRuleModel(
            ConditionalRuleKind.ContainsText,
            null, null, null,
            NormalizeOptArgb(fillHex), NormalizeOptArgb(fontColorHex), bold,
            null, null, null,
            StopIfTrue: stopIfTrue,
            TextMatch: OoxmlXmlSecurity.StripInvalidXmlChars(text)));
        return this;
    }

    private static string? NormalizeOptArgb(string? hex) =>
        string.IsNullOrWhiteSpace(hex) ? null : DocumentColor.NormalizeArgbHex(hex);
}

internal sealed class DataValidationModel
{
    public string Sqref { get; init; } = string.Empty;
    public string ValidationType { get; set; } = "list";
    public ConditionalOperator? Operator { get; set; }
    public string? Formula1 { get; set; }
    public string? Formula2 { get; set; }
    public bool AllowBlank { get; set; } = true;
    public bool HideDropDown { get; set; }
    public string? PromptTitle { get; set; }
    public string? PromptMessage { get; set; }
    public string? ErrorTitle { get; set; }
    public string? ErrorMessage { get; set; }
    public ValidationErrorStyle ErrorStyle { get; set; } = ValidationErrorStyle.Stop;
}

/// <summary>
/// Fluent builder for worksheet cell data validation rules.
/// </summary>
public sealed class DataValidationBuilder
{
    internal DataValidationModel Model { get; }

    internal DataValidationBuilder(string sqref)
    {
        Model = new DataValidationModel { Sqref = sqref };
    }

    /// <summary>Performs the list operation.</summary>
    public DataValidationBuilder List(params string[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Length == 0)
        {
            throw new ArgumentException("Validation list must contain at least one item.", nameof(items));
        }

        var escaped = new string[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(items[i] ?? string.Empty);
            escaped[i] = clean.Replace("\"", "\"\"", StringComparison.Ordinal);
        }

        Model.ValidationType = "list";
        Model.Operator = null;
        Model.Formula1 = $"\"{string.Join(",", escaped)}\"";
        Model.Formula2 = null;
        return this;
    }

    /// <summary>Performs the list from range operation.</summary>
    public DataValidationBuilder ListFromRange(string rangeFormula)
    {
        string clean = SpreadsheetAnalyticsHelper.StripLeadingEquals(rangeFormula);
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Range formula cannot be empty.", nameof(rangeFormula));
        }

        Model.ValidationType = "list";
        Model.Operator = null;
        Model.Formula1 = clean;
        Model.Formula2 = null;
        return this;
    }

    /// <summary>Performs the whole number operation.</summary>
    public DataValidationBuilder WholeNumber(ConditionalOperator op, string f1, string? f2 = null) =>
        SetNumericOrDateRule("whole", op, f1, f2);

    /// <summary>Performs the decimal operation.</summary>
    public DataValidationBuilder Decimal(ConditionalOperator op, string f1, string? f2 = null) =>
        SetNumericOrDateRule("decimal", op, f1, f2);

    /// <summary>Performs the date operation.</summary>
    public DataValidationBuilder Date(ConditionalOperator op, string f1, string? f2 = null) =>
        SetNumericOrDateRule("date", op, f1, f2);

    /// <summary>Configures a time-of-day data validation rule (<c>type="time"</c>).</summary>
    public DataValidationBuilder Time(ConditionalOperator op, string f1, string? f2 = null) =>
        SetNumericOrDateRule("time", op, f1, f2);

    /// <summary>Performs the text length operation.</summary>
    public DataValidationBuilder TextLength(ConditionalOperator op, string f1, string? f2 = null) =>
        SetNumericOrDateRule("textLength", op, f1, f2);

    /// <summary>Performs the custom formula operation.</summary>
    public DataValidationBuilder CustomFormula(string formula)
    {
        string clean = SpreadsheetAnalyticsHelper.StripLeadingEquals(formula);
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Custom formula cannot be empty.", nameof(formula));
        }

        Model.ValidationType = "custom";
        Model.Operator = null;
        Model.Formula1 = clean;
        Model.Formula2 = null;
        return this;
    }

    /// <summary>Performs the allow blank operation.</summary>
    public DataValidationBuilder AllowBlank(bool allow = true)
    {
        Model.AllowBlank = allow;
        return this;
    }

    /// <summary>Performs the hide drop down operation.</summary>
    public DataValidationBuilder HideDropDown(bool hide = true)
    {
        Model.HideDropDown = hide;
        return this;
    }

    /// <summary>Performs the input prompt operation.</summary>
    public DataValidationBuilder InputPrompt(string title, string message)
    {
        Model.PromptTitle = OoxmlXmlSecurity.StripInvalidXmlChars(title ?? string.Empty);
        Model.PromptMessage = OoxmlXmlSecurity.StripInvalidXmlChars(message ?? string.Empty);
        return this;
    }

    /// <summary>Performs the error alert operation.</summary>
    public DataValidationBuilder ErrorAlert(string title, string message, ValidationErrorStyle style = ValidationErrorStyle.Stop)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style));
        }

        Model.ErrorTitle = OoxmlXmlSecurity.StripInvalidXmlChars(title ?? string.Empty);
        Model.ErrorMessage = OoxmlXmlSecurity.StripInvalidXmlChars(message ?? string.Empty);
        Model.ErrorStyle = style;
        return this;
    }

    private DataValidationBuilder SetNumericOrDateRule(string type, ConditionalOperator op, string f1, string? f2)
    {
        if (!Enum.IsDefined(op))
        {
            throw new ArgumentOutOfRangeException(nameof(op));
        }

        string clean1 = SpreadsheetAnalyticsHelper.StripLeadingEquals(f1);
        if (string.IsNullOrEmpty(clean1))
        {
            throw new ArgumentException("Formula1 cannot be empty.", nameof(f1));
        }

        string? clean2 = f2 is null ? null : SpreadsheetAnalyticsHelper.StripLeadingEquals(f2);
        if (op is ConditionalOperator.Between or ConditionalOperator.NotBetween && string.IsNullOrEmpty(clean2))
        {
            throw new ArgumentException("Formula2 is required for Between/NotBetween operator.", nameof(f2));
        }

        Model.ValidationType = type;
        Model.Operator = op;
        Model.Formula1 = clean1;
        Model.Formula2 = clean2;
        return this;
    }
}

internal static class SpreadsheetAnalyticsHelper
{
    public static string StripLeadingEquals(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return string.Empty;
        }

        string cleaned = OoxmlXmlSecurity.StripInvalidXmlChars(formula).Trim();
        if (cleaned.StartsWith('='))
        {
            cleaned = cleaned.TrimStart('=').TrimStart();
        }

        return cleaned;
    }

    public static (int StartRow, int StartCol, int EndRow, int EndCol) ParseRangeRef(string range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        string[] parts = range.Trim().Split(':');
        if (parts.Length == 1)
        {
            (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(parts[0]);
            return (r, c, r, c);
        }

        if (parts.Length != 2)
        {
            throw new ArgumentException($"Invalid Excel range reference '{range}'.", nameof(range));
        }

        (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(parts[0]);
        (int r2, int c2) = SpreadsheetReferenceHelper.ParseCellRef(parts[1]);
        return (Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2));
    }

    public static string NormalizeRangeRef(string range)
    {
        (int r1, int c1, int r2, int c2) = ParseRangeRef(range);
        string tl = SpreadsheetReferenceHelper.ToCellRef(r1, c1);
        string br = SpreadsheetReferenceHelper.ToCellRef(r2, c2);
        return tl == br ? tl : $"{tl}:{br}";
    }

    public static string MapOperator(ConditionalOperator op) => op switch
    {
        ConditionalOperator.GreaterThan => "greaterThan",
        ConditionalOperator.LessThan => "lessThan",
        ConditionalOperator.Equal => "equal",
        ConditionalOperator.NotEqual => "notEqual",
        ConditionalOperator.Between => "between",
        ConditionalOperator.GreaterThanOrEqual => "greaterThanOrEqual",
        ConditionalOperator.LessThanOrEqual => "lessThanOrEqual",
        ConditionalOperator.NotBetween => "notBetween",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };
}
