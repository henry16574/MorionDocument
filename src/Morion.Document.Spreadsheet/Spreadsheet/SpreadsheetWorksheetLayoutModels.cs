using System;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Categorizes a structured SpreadsheetML conditional formatting rule supported for lossless reading and writing
/// via <see cref="WorkbookReader"/> and <see cref="Templates.WorkbookTemplateEditor"/>.
/// </summary>
public enum SpreadsheetConditionalFormatKind
{
    /// <summary>Highlights cells whose value is strictly greater than <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="greaterThan"</c>).</summary>
    CellIsGreaterThan = 0,

    /// <summary>Highlights cells whose value is strictly less than <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="lessThan"</c>).</summary>
    CellIsLessThan = 1,

    /// <summary>Highlights cells whose value equals <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="equal"</c>).</summary>
    CellIsEqual = 2,

    /// <summary>Highlights cells whose value lies between <see cref="SpreadsheetConditionalFormatRule.Formula1"/> and <see cref="SpreadsheetConditionalFormatRule.Formula2"/> (<c>type="cellIs" operator="between"</c>).</summary>
    CellIsBetween = 3,

    /// <summary>Highlights cells containing the text in <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="containsText"</c>).</summary>
    ContainsText = 4,

    /// <summary>Renders an in-cell horizontal data bar filled with <see cref="SpreadsheetConditionalFormatRule.FillColorHex"/> (<c>type="dataBar"</c>).</summary>
    DataBar = 5,

    /// <summary>Renders a 2-color (or 3-color when <see cref="SpreadsheetConditionalFormatRule.Formula1"/> holds a midpoint hex color) gradient scale from <see cref="SpreadsheetConditionalFormatRule.FillColorHex"/> to <see cref="SpreadsheetConditionalFormatRule.FontColorHex"/> (<c>type="colorScale"</c>).</summary>
    ColorScale = 6,

    /// <summary>Highlights cells whose value does not equal <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="notEqual"</c>).</summary>
    CellIsNotEqual = 7,

    /// <summary>Highlights cells whose value is greater than or equal to <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="greaterThanOrEqual"</c>).</summary>
    CellIsGreaterThanOrEqual = 8,

    /// <summary>Highlights cells whose value is less than or equal to <see cref="SpreadsheetConditionalFormatRule.Formula1"/> (<c>type="cellIs" operator="lessThanOrEqual"</c>).</summary>
    CellIsLessThanOrEqual = 9,

    /// <summary>Highlights cells for which the formula expression in <see cref="SpreadsheetConditionalFormatRule.Formula1"/> evaluates to true (<c>type="expression"</c>).</summary>
    Expression = 10
}

/// <summary>
/// Represents a single SpreadsheetML conditional formatting rule read from or written to
/// <c>&lt;conditionalFormatting&gt;</c> and <c>xl/styles.xml</c> <c>&lt;dxfs&gt;</c>.
/// </summary>
/// <param name="Id">Deterministic rule identifier (for example, <c>"cf-1"</c>).</param>
/// <param name="RangeA1">Target A1 range or <c>sqref</c> (for example, <c>"B2:B20"</c>).</param>
/// <param name="Kind">Conditional formatting rule kind.</param>
/// <param name="Formula1">Primary threshold expression, search substring (for <see cref="SpreadsheetConditionalFormatKind.ContainsText"/>), or optional midpoint color hex (for 3-stop <see cref="SpreadsheetConditionalFormatKind.ColorScale"/>).</param>
/// <param name="Formula2">Secondary upper-bound threshold expression for <see cref="SpreadsheetConditionalFormatKind.CellIsBetween"/>.</param>
/// <param name="FillColorHex">Fill color hex (<c>"#RRGGBB"</c>) for DXF highlight fill, DataBar bar color, or ColorScale minimum color.</param>
/// <param name="FontColorHex">Font color hex (<c>"#RRGGBB"</c>) for DXF highlight text or ColorScale maximum color.</param>
public sealed record SpreadsheetConditionalFormatRule(
    string Id,
    string RangeA1,
    SpreadsheetConditionalFormatKind Kind,
    string? Formula1,
    string? Formula2,
    string FillColorHex,
    string FontColorHex);
