using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private enum AutofillCellKind
    {
        Empty = 0,
        Number = 1,
        Text = 2,
        Boolean = 3,
        Formula = 4
    }

    private readonly record struct AutofillSourceCell(
        AutofillCellKind Kind,
        double NumericValue,
        string? TextValue,
        bool BoolValue,
        string? FormulaText,
        string? StyleIndexAttr);

    /// <summary>Sets column width (in Excel character width units) for a 1-based column index.</summary>
    public WorkbookTemplateEditor SetColumnWidth(string sheetName, int col1Based, double width)
    {
        if (col1Based < 1 || col1Based > A1CellAddress.MaxColumn)
            throw new ArgumentOutOfRangeException(nameof(col1Based), col1Based, "Column index must be between 1 and 16384.");
        if (!double.IsFinite(width) || width <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "Column width must be finite and positive.");

        return SetColumnWidth(sheetName, A1Notation.ColumnIndexToName(col1Based), width);
    }

    /// <summary>Sets an explicit row height in points (<c>&lt;row r="..." ht="..." customHeight="1"/&gt;</c>) for 1-based <paramref name="row1Based"/>.</summary>
    public WorkbookTemplateEditor SetRowHeight(string sheetName, int row1Based, double heightPt)
    {
        if (row1Based < 1 || row1Based > A1CellAddress.MaxRow)
            throw new ArgumentOutOfRangeException(nameof(row1Based), row1Based, "Row number must be between 1 and 1048576.");
        if (!double.IsFinite(heightPt) || heightPt <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(heightPt), heightPt, "Row height must be finite and positive.");

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement rowEl = GetOrCreateRowElement(wsRoot, row1Based);
        rowEl.SetAttributeValue("ht", heightPt.ToString("G6", CultureInfo.InvariantCulture));
        rowEl.SetAttributeValue("customHeight", "1");
        return this;
    }

    /// <summary>Sets an explicit row height in points across an inclusive 1-based row range.</summary>
    public WorkbookTemplateEditor SetRowHeight(string sheetName, int startRow1Based, int endRow1Based, double heightPt)
    {
        if (startRow1Based < 1 || startRow1Based > A1CellAddress.MaxRow)
            throw new ArgumentOutOfRangeException(nameof(startRow1Based));
        if (endRow1Based < 1 || endRow1Based > A1CellAddress.MaxRow)
            throw new ArgumentOutOfRangeException(nameof(endRow1Based));
        if (!double.IsFinite(heightPt) || heightPt <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(heightPt), heightPt, "Row height must be finite and positive.");

        int lo = Math.Min(startRow1Based, endRow1Based);
        int hi = Math.Max(startRow1Based, endRow1Based);
        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        string htStr = heightPt.ToString("G6", CultureInfo.InvariantCulture);

        for (int r = lo; r <= hi; r++)
        {
            XElement rowEl = GetOrCreateRowElement(wsRoot, r);
            rowEl.SetAttributeValue("ht", htStr);
            rowEl.SetAttributeValue("customHeight", "1");
        }

        return this;
    }

    /// <summary>
    /// Appends a single <see cref="SpreadsheetConditionalFormatRule"/> to <paramref name="sheetName"/>,
    /// writing valid ECMA-376 <c>&lt;conditionalFormatting&gt;</c> and (when applicable) <c>xl/styles.xml</c> <c>&lt;dxfs&gt;</c> entries.
    /// </summary>
    public WorkbookTemplateEditor AddConditionalFormatRule(string sheetName, SpreadsheetConditionalFormatRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ValidateConditionalFormatRule(rule);

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        int nextPriority = ComputeMaxConditionalPriority(wsRoot) + 1;
        AppendConditionalFormatElement(wsRoot, rule, nextPriority);
        return this;
    }

    /// <summary>
    /// Replaces all <c>&lt;conditionalFormatting&gt;</c> rules on <paramref name="sheetName"/> with <paramref name="rules"/>,
    /// registering corresponding <c>&lt;dxf&gt;</c> styles in <c>xl/styles.xml</c>.
    /// </summary>
    public WorkbookTemplateEditor SetConditionalFormatRules(
        string sheetName,
        IReadOnlyList<SpreadsheetConditionalFormatRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        for (int i = 0; i < rules.Count; i++)
        {
            if (rules[i] is null)
                throw new ArgumentException($"Conditional format rule at index {i} cannot be null.", nameof(rules));
            ValidateConditionalFormatRule(rules[i]);
        }

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        wsRoot.Elements(S + "conditionalFormatting").Remove();

        int priority = 1;
        for (int i = 0; i < rules.Count; i++)
        {
            AppendConditionalFormatElement(wsRoot, rules[i], priority++);
        }

        return this;
    }

    /// <summary>Removes a conditional formatting rule matching <paramref name="ruleId"/> (e.g. <c>"cf-1"</c>) from <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor RemoveConditionalFormatRule(string sheetName, string ruleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        string trimmed = ruleId.Trim();
        string? priorityTarget = trimmed.StartsWith("cf-", StringComparison.OrdinalIgnoreCase)
            ? trimmed[3..]
            : trimmed;

        foreach (XElement cf in wsRoot.Elements(S + "conditionalFormatting").ToList())
        {
            foreach (XElement cfRule in cf.Elements(S + "cfRule").ToList())
            {
                string? pr = (string?)cfRule.Attribute("priority");
                if (string.Equals(pr, priorityTarget, StringComparison.OrdinalIgnoreCase))
                {
                    cfRule.Remove();
                }
            }

            if (!cf.HasElements)
            {
                cf.Remove();
            }
        }

        return this;
    }

    /// <summary>Removes all <c>&lt;conditionalFormatting&gt;</c> blocks from <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor ClearConditionalFormatRules(string sheetName)
    {
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        wsRoot.Elements(S + "conditionalFormatting").Remove();
        return this;
    }

    /// <summary>
    /// Fills <paramref name="targetRangeA1"/> from <paramref name="sourceRangeA1"/> on <paramref name="sheetName"/>,
    /// supporting numeric arithmetic series, repeating text/boolean patterns, cell style propagation, and
    /// relative/absolute Excel formula reference shifting via <see cref="A1FormulaReferenceRewriter"/>.
    /// </summary>
    public WorkbookTemplateEditor AutofillRange(string sheetName, string sourceRangeA1, string targetRangeA1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRangeA1);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRangeA1);

        A1Range source = A1Range.Parse(sourceRangeA1);
        A1Range target = A1Range.Parse(targetRangeA1);
        if (source.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
            throw new ArgumentException("AutofillRange requires a bounded source cell or rectangular range.", nameof(sourceRangeA1));
        if (target.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
            throw new ArgumentException("AutofillRange requires a bounded target cell or rectangular range.", nameof(targetRangeA1));

        bool sameColumns = source.Start.Column == target.Start.Column && source.End.Column == target.End.Column;
        bool sameRows = source.Start.Row == target.Start.Row && source.End.Row == target.End.Row;
        bool targetEnclosesSource = target.Start.Row <= source.Start.Row && target.End.Row >= source.End.Row &&
                                    target.Start.Column <= source.Start.Column && target.End.Column >= source.End.Column;

        if (!sameColumns && !sameRows && !targetEnclosesSource)
        {
            throw new ArgumentException(
                $"Target range '{targetRangeA1}' must share columns with, share rows with, or enclose source range '{sourceRangeA1}'.",
                nameof(targetRangeA1));
        }

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        List<string> sharedStrings = ReadSharedStringsSnapshot();
        bool wroteFormula = false;

        if (sameColumns)
        {
            FillVertically(wsDoc, source, target.Start.Row, target.End.Row, sharedStrings, ref wroteFormula);
        }
        else if (sameRows)
        {
            FillHorizontally(wsDoc, source, target.Start.Column, target.End.Column, sharedStrings, ref wroteFormula);
        }
        else
        {
            // 2D expansion: fill vertically along source columns first, then horizontally across remaining columns.
            FillVertically(wsDoc, source, target.Start.Row, target.End.Row, sharedStrings, ref wroteFormula);
            sharedStrings = ReadSharedStringsSnapshot();
            var expandedVertical = new A1Range(
                new A1CellAddress(target.Start.Row, source.Start.Column),
                new A1CellAddress(target.End.Row, source.End.Column));
            FillHorizontally(wsDoc, expandedVertical, target.Start.Column, target.End.Column, sharedStrings, ref wroteFormula);
        }

        UpdateWorksheetDimension(wsRoot, target.End.Row, target.End.Column);
        if (wroteFormula)
        {
            SetFullCalcOnLoad(true);
        }

        InvalidateCalcChain();
        return this;
    }

    private void FillVertically(
        XDocument wsDoc,
        A1Range source,
        int targetStartRow,
        int targetEndRow,
        List<string> sharedStrings,
        ref bool wroteFormula)
    {
        int n = source.RowCount;
        var series = new AutofillSourceCell[n];

        for (int col = source.Start.Column; col <= source.End.Column; col++)
        {
            for (int i = 0; i < n; i++)
            {
                series[i] = ReadAutofillCell(wsDoc, source.Start.Row + i, col, sharedStrings);
            }

            bool isNumericSeries = TryAnalyzeNumericSeries(series, out double baseVal, out double stepVal, out bool useDecimal, out decimal decBase, out decimal decStep);

            for (int row = targetStartRow; row <= targetEndRow; row++)
            {
                if (row >= source.Start.Row && row <= source.End.Row) continue;

                int k = row - source.Start.Row;
                int srcIdx = ((k % n) + n) % n;
                AutofillSourceCell template = series[srcIdx];
                XElement targetCell = GetOrCreateCell(wsDoc, row, col);
                MaterializeSharedFormulaSlavesIfMaster(wsDoc, targetCell);

                if (!string.IsNullOrEmpty(template.StyleIndexAttr))
                    targetCell.SetAttributeValue("s", template.StyleIndexAttr);

                if (template.Kind == AutofillCellKind.Formula && !string.IsNullOrEmpty(template.FormulaText))
                {
                    int rowDelta = row - (source.Start.Row + srcIdx);
                    string shifted = A1FormulaReferenceRewriter.TranslateFormula(template.FormulaText, rowDelta, 0);
                    WriteShiftedFormula(targetCell, shifted);
                    wroteFormula = true;
                }
                else if (isNumericSeries)
                {
                    if (useDecimal)
                        WriteCellValue(targetCell, decBase + k * decStep);
                    else
                        WriteCellValue(targetCell, baseVal + k * stepVal);
                }
                else
                {
                    WriteCopiedSourceCell(targetCell, template);
                }
            }
        }
    }

    private void FillHorizontally(
        XDocument wsDoc,
        A1Range source,
        int targetStartCol,
        int targetEndCol,
        List<string> sharedStrings,
        ref bool wroteFormula)
    {
        int n = source.ColumnCount;
        var series = new AutofillSourceCell[n];

        for (int row = source.Start.Row; row <= source.End.Row; row++)
        {
            for (int i = 0; i < n; i++)
            {
                series[i] = ReadAutofillCell(wsDoc, row, source.Start.Column + i, sharedStrings);
            }

            bool isNumericSeries = TryAnalyzeNumericSeries(series, out double baseVal, out double stepVal, out bool useDecimal, out decimal decBase, out decimal decStep);

            for (int col = targetStartCol; col <= targetEndCol; col++)
            {
                if (col >= source.Start.Column && col <= source.End.Column) continue;

                int k = col - source.Start.Column;
                int srcIdx = ((k % n) + n) % n;
                AutofillSourceCell template = series[srcIdx];
                XElement targetCell = GetOrCreateCell(wsDoc, row, col);
                MaterializeSharedFormulaSlavesIfMaster(wsDoc, targetCell);

                if (!string.IsNullOrEmpty(template.StyleIndexAttr))
                    targetCell.SetAttributeValue("s", template.StyleIndexAttr);

                if (template.Kind == AutofillCellKind.Formula && !string.IsNullOrEmpty(template.FormulaText))
                {
                    int colDelta = col - (source.Start.Column + srcIdx);
                    string shifted = A1FormulaReferenceRewriter.TranslateFormula(template.FormulaText, 0, colDelta);
                    WriteShiftedFormula(targetCell, shifted);
                    wroteFormula = true;
                }
                else if (isNumericSeries)
                {
                    if (useDecimal)
                        WriteCellValue(targetCell, decBase + k * decStep);
                    else
                        WriteCellValue(targetCell, baseVal + k * stepVal);
                }
                else
                {
                    WriteCopiedSourceCell(targetCell, template);
                }
            }
        }
    }

    private static bool TryAnalyzeNumericSeries(
        AutofillSourceCell[] series,
        out double baseVal,
        out double stepVal,
        out bool useDecimal,
        out decimal decBase,
        out decimal decStep)
    {
        baseVal = 0.0;
        stepVal = 0.0;
        useDecimal = false;
        decBase = 0m;
        decStep = 0m;

        if (series.Length == 0) return false;
        for (int i = 0; i < series.Length; i++)
        {
            if (series[i].Kind != AutofillCellKind.Number) return false;
        }

        if (series.Length == 1)
        {
            baseVal = series[0].NumericValue;
            stepVal = 0.0;
            if (TryAsDecimal(series[0].NumericValue, out decBase))
            {
                decStep = 0m;
                useDecimal = true;
            }
            return true;
        }

        // Exact constant-step arithmetic check (using decimal when representable to avoid binary float drift).
        bool allDecimal = true;
        var decVals = new decimal[series.Length];
        for (int i = 0; i < series.Length; i++)
        {
            if (!TryAsDecimal(series[i].NumericValue, out decVals[i]))
            {
                allDecimal = false;
                break;
            }
        }

        if (allDecimal)
        {
            decimal firstDiff = decVals[1] - decVals[0];
            bool exactArith = true;
            for (int i = 2; i < decVals.Length; i++)
            {
                if (Math.Abs((decVals[i] - decVals[i - 1]) - firstDiff) > 1e-12m)
                {
                    exactArith = false;
                    break;
                }
            }

            if (exactArith)
            {
                useDecimal = true;
                decBase = decVals[0];
                decStep = firstDiff;
                baseVal = (double)decBase;
                stepVal = (double)decStep;
                return true;
            }
        }

        // General Excel linear least-squares trend line: y(k) = intercept + k * slope.
        int n = series.Length;
        double sumX = 0.0, sumY = 0.0, sumXX = 0.0, sumXY = 0.0;
        for (int i = 0; i < n; i++)
        {
            double y = series[i].NumericValue;
            sumX += i;
            sumY += y;
            sumXX += (double)i * i;
            sumXY += i * y;
        }

        double denom = n * sumXX - sumX * sumX;
        stepVal = Math.Abs(denom) > 1e-12 ? (n * sumXY - sumX * sumY) / denom : 0.0;
        baseVal = (sumY - stepVal * sumX) / n;
        return true;
    }

    private static bool TryAsDecimal(double value, out decimal result)
    {
        if (double.IsFinite(value) &&
            decimal.TryParse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            return true;
        }
        result = 0m;
        return false;
    }

    private void WriteShiftedFormula(XElement cell, string shiftedFormula)
    {
        ClearCellContent(cell);
        cell.Attribute("t")?.Remove();
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(shiftedFormula);
        cell.Add(new XElement(S + "f", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(clean)));
        if (ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(clean))
        {
            int cm = ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(_package);
            cell.SetAttributeValue("cm", cm.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void WriteCopiedSourceCell(XElement targetCell, AutofillSourceCell template)
    {
        switch (template.Kind)
        {
            case AutofillCellKind.Empty:
                WriteCellValue(targetCell, null);
                break;
            case AutofillCellKind.Boolean:
                WriteCellValue(targetCell, template.BoolValue);
                break;
            case AutofillCellKind.Number:
                WriteCellValue(targetCell, template.NumericValue);
                break;
            default:
                WriteCellValue(targetCell, template.TextValue ?? string.Empty);
                break;
        }
    }

    private AutofillSourceCell ReadAutofillCell(XDocument wsDoc, int row1Based, int col1Based, List<string> sharedStrings)
    {
        XElement? sheetData = wsDoc.Root?.Element(S + "sheetData");
        if (sheetData is null) return default;

        XElement? rowEl = sheetData.Elements(S + "row")
            .FirstOrDefault(r => int.TryParse((string?)r.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rv) && rv == row1Based);
        if (rowEl is null) return default;

        string targetRef = A1Notation.ToCellAddress(row1Based, col1Based);
        XElement? cEl = rowEl.Elements(S + "c")
            .FirstOrDefault(c => string.Equals((string?)c.Attribute("r"), targetRef, StringComparison.OrdinalIgnoreCase));
        if (cEl is null) return default;

        string? styleAttr = (string?)cEl.Attribute("s");
        XElement? fEl = cEl.Element(S + "f");
        string? fText = fEl?.Value;
        if (string.IsNullOrWhiteSpace(fText) &&
            fEl is not null &&
            string.Equals((string?)fEl.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) &&
            (string?)fEl.Attribute("si") is { Length: > 0 } siAttr)
        {
            fText = ResolveSharedFormulaText(wsDoc, siAttr, row1Based, col1Based);
        }

        if (!string.IsNullOrWhiteSpace(fText))
        {
            return new AutofillSourceCell(AutofillCellKind.Formula, 0.0, null, false, fText.Trim(), styleAttr);
        }

        string? tAttr = (string?)cEl.Attribute("t");
        string? vText = cEl.Element(S + "v")?.Value;

        if (string.Equals(tAttr, "s", StringComparison.Ordinal))
        {
            string resolved = int.TryParse(vText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sstIdx) &&
                              (uint)sstIdx < (uint)sharedStrings.Count
                ? sharedStrings[sstIdx]
                : (vText ?? string.Empty);
            return new AutofillSourceCell(AutofillCellKind.Text, 0.0, resolved, false, null, styleAttr);
        }

        if (string.Equals(tAttr, "inlineStr", StringComparison.Ordinal))
        {
            XElement? isEl = cEl.Element(S + "is");
            string inlineText = isEl is not null ? ExtractPlainTextSkippingPhonetic(isEl) : string.Empty;
            return new AutofillSourceCell(AutofillCellKind.Text, 0.0, inlineText, false, null, styleAttr);
        }

        if (string.Equals(tAttr, "str", StringComparison.Ordinal))
        {
            return new AutofillSourceCell(AutofillCellKind.Text, 0.0, vText ?? string.Empty, false, null, styleAttr);
        }

        if (string.Equals(tAttr, "b", StringComparison.Ordinal))
        {
            bool bVal = string.Equals(vText, "1", StringComparison.Ordinal) ||
                        string.Equals(vText, "true", StringComparison.OrdinalIgnoreCase);
            return new AutofillSourceCell(AutofillCellKind.Boolean, 0.0, null, bVal, null, styleAttr);
        }

        if (!string.IsNullOrWhiteSpace(vText) &&
            double.TryParse(vText.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double num))
        {
            return new AutofillSourceCell(AutofillCellKind.Number, num, vText, false, null, styleAttr);
        }

        if (!string.IsNullOrEmpty(vText))
        {
            return new AutofillSourceCell(AutofillCellKind.Text, 0.0, vText, false, null, styleAttr);
        }

        return new AutofillSourceCell(AutofillCellKind.Empty, 0.0, null, false, null, styleAttr);
    }

    private static string? ResolveSharedFormulaText(XDocument wsDoc, string siAttr, int targetRow, int targetCol)
    {
        XElement? sheetData = wsDoc.Root?.Element(S + "sheetData");
        if (sheetData is null) return null;

        foreach (XElement otherCell in sheetData.Descendants(S + "c"))
        {
            XElement? otherF = otherCell.Element(S + "f");
            if (otherF is null ||
                !string.Equals((string?)otherF.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((string?)otherF.Attribute("si"), siAttr, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(otherF.Value))
            {
                continue;
            }

            string? masterRef = (string?)otherCell.Attribute("r");
            if (string.IsNullOrWhiteSpace(masterRef) || !A1CellAddress.TryParse(masterRef, out A1CellAddress masterAddr))
            {
                continue;
            }

            return A1FormulaReferenceRewriter.TranslateFormula(
                otherF.Value.Trim(),
                targetRow - masterAddr.Row,
                targetCol - masterAddr.Column);
        }

        return null;
    }

    private static string ExtractPlainTextSkippingPhonetic(XElement container)
    {
        var sb = new System.Text.StringBuilder();
        foreach (XElement tEl in container.Descendants(S + "t"))
        {
            if (tEl.Ancestors(S + "rPh").Any()) continue;
            sb.Append(tEl.Value);
        }
        return sb.ToString();
    }

    private List<string> ReadSharedStringsSnapshot()
    {
        var list = new List<string>();
        if (_package.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? sstDoc) && sstDoc.Root is not null)
        {
            foreach (XElement si in sstDoc.Root.Elements(S + "si"))
            {
                list.Add(ExtractPlainTextSkippingPhonetic(si));
            }
        }
        return list;
    }

    private XElement GetOrCreateRowElement(XElement wsRoot, int row1Based)
    {
        XElement sheetData = GetOrCreateSheetData(wsRoot);
        XElement? insertBefore = null;
        foreach (XElement row in sheetData.Elements(S + "row"))
        {
            if (int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal))
            {
                if (rVal == row1Based) return row;
                if (rVal > row1Based)
                {
                    insertBefore = row;
                    break;
                }
            }
        }

        var created = new XElement(S + "row", new XAttribute("r", row1Based.ToString(CultureInfo.InvariantCulture)));
        if (insertBefore is not null) insertBefore.AddBeforeSelf(created);
        else sheetData.Add(created);
        return created;
    }

    private static void ValidateConditionalFormatRule(SpreadsheetConditionalFormatRule rule)
    {
        if (!Enum.IsDefined(rule.Kind))
            throw new ArgumentOutOfRangeException(nameof(rule), rule.Kind, "Unsupported conditional format kind.");

        ArgumentException.ThrowIfNullOrWhiteSpace(rule.RangeA1);
        _ = A1MultiRange.Parse(rule.RangeA1);

        switch (rule.Kind)
        {
            case SpreadsheetConditionalFormatKind.CellIsGreaterThan:
            case SpreadsheetConditionalFormatKind.CellIsLessThan:
            case SpreadsheetConditionalFormatKind.CellIsEqual:
            case SpreadsheetConditionalFormatKind.CellIsNotEqual:
            case SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual:
            case SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual:
            case SpreadsheetConditionalFormatKind.ContainsText:
            case SpreadsheetConditionalFormatKind.Expression:
                if (string.IsNullOrWhiteSpace(rule.Formula1))
                    throw new ArgumentException($"Conditional format rule '{rule.Kind}' requires a non-empty Formula1.", nameof(rule));
                break;

            case SpreadsheetConditionalFormatKind.CellIsBetween:
                if (string.IsNullOrWhiteSpace(rule.Formula1) || string.IsNullOrWhiteSpace(rule.Formula2))
                    throw new ArgumentException("CellIsBetween conditional format rule requires both Formula1 and Formula2.", nameof(rule));
                break;

            case SpreadsheetConditionalFormatKind.DataBar:
                _ = DocumentColor.NormalizeHex(rule.FillColorHex, "0F6CBD");
                break;

            case SpreadsheetConditionalFormatKind.ColorScale:
                _ = DocumentColor.NormalizeHex(rule.FillColorHex, "F8696B");
                _ = DocumentColor.NormalizeHex(rule.FontColorHex, "63BE7B");
                break;
        }
    }

    private static int ComputeMaxConditionalPriority(XElement wsRoot)
    {
        int max = 0;
        foreach (XElement cfRule in wsRoot.Elements(S + "conditionalFormatting").Elements(S + "cfRule"))
        {
            int p = ParseIntAttr(cfRule, "priority", 0);
            if (p > max) max = p;
        }
        return max;
    }

    private void AppendConditionalFormatElement(XElement wsRoot, SpreadsheetConditionalFormatRule rule, int priority)
    {
        A1MultiRange multi = A1MultiRange.Parse(rule.RangeA1);
        string sqref = multi.ToSqrefString(includeAbsoluteMarkers: false);
        string topLeftCell = multi.Ranges[0].Start.ToA1String(includeAbsoluteMarkers: false);

        XElement cfRule;
        switch (rule.Kind)
        {
            case SpreadsheetConditionalFormatKind.CellIsGreaterThan:
            case SpreadsheetConditionalFormatKind.CellIsLessThan:
            case SpreadsheetConditionalFormatKind.CellIsEqual:
            case SpreadsheetConditionalFormatKind.CellIsNotEqual:
            case SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual:
            case SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual:
            case SpreadsheetConditionalFormatKind.CellIsBetween:
            {
                string opName = rule.Kind switch
                {
                    SpreadsheetConditionalFormatKind.CellIsGreaterThan => "greaterThan",
                    SpreadsheetConditionalFormatKind.CellIsLessThan => "lessThan",
                    SpreadsheetConditionalFormatKind.CellIsEqual => "equal",
                    SpreadsheetConditionalFormatKind.CellIsNotEqual => "notEqual",
                    SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual => "greaterThanOrEqual",
                    SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual => "lessThanOrEqual",
                    _ => "between"
                };

                int? dxfId = AppendDxfIfStyled(rule.FillColorHex, rule.FontColorHex);
                cfRule = new XElement(S + "cfRule", new XAttribute("type", "cellIs"));
                if (dxfId.HasValue) cfRule.Add(new XAttribute("dxfId", dxfId.Value.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XAttribute("operator", opName));
                cfRule.Add(new XElement(S + "formula", SpreadsheetAnalyticsHelper.StripLeadingEquals(rule.Formula1)));
                if (rule.Kind == SpreadsheetConditionalFormatKind.CellIsBetween)
                {
                    cfRule.Add(new XElement(S + "formula", SpreadsheetAnalyticsHelper.StripLeadingEquals(rule.Formula2)));
                }
                break;
            }

            case SpreadsheetConditionalFormatKind.Expression:
            {
                int? dxfId = AppendDxfIfStyled(rule.FillColorHex, rule.FontColorHex);
                cfRule = new XElement(S + "cfRule", new XAttribute("type", "expression"));
                if (dxfId.HasValue) cfRule.Add(new XAttribute("dxfId", dxfId.Value.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XElement(S + "formula", SpreadsheetAnalyticsHelper.StripLeadingEquals(rule.Formula1)));
                break;
            }

            case SpreadsheetConditionalFormatKind.ContainsText:
            {
                string rawSearch = OoxmlXmlSecurity.StripInvalidXmlChars(rule.Formula1!);
                string escaped = rawSearch.Replace("\"", "\"\"", StringComparison.Ordinal);
                int? dxfId = AppendDxfIfStyled(rule.FillColorHex, rule.FontColorHex);
                cfRule = new XElement(S + "cfRule", new XAttribute("type", "containsText"));
                if (dxfId.HasValue) cfRule.Add(new XAttribute("dxfId", dxfId.Value.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)));
                cfRule.Add(new XAttribute("operator", "containsText"));
                cfRule.Add(new XAttribute("text", rawSearch));
                cfRule.Add(new XElement(S + "formula", $"NOT(ISERROR(SEARCH(\"{escaped}\",{topLeftCell})))"));
                break;
            }

            case SpreadsheetConditionalFormatKind.DataBar:
            {
                string barArgb = DocumentColor.NormalizeArgbHex(
                    string.IsNullOrWhiteSpace(rule.FillColorHex) ? "0F6CBD" : rule.FillColorHex);
                cfRule = new XElement(S + "cfRule",
                    new XAttribute("type", "dataBar"),
                    new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)),
                    new XElement(S + "dataBar",
                        new XElement(S + "cfvo", new XAttribute("type", "min")),
                        new XElement(S + "cfvo", new XAttribute("type", "max")),
                        new XElement(S + "color", new XAttribute("rgb", barArgb))));
                break;
            }

            case SpreadsheetConditionalFormatKind.ColorScale:
            {
                string minArgb = DocumentColor.NormalizeArgbHex(
                    string.IsNullOrWhiteSpace(rule.FillColorHex) ? "F8696B" : rule.FillColorHex);
                string maxArgb = DocumentColor.NormalizeArgbHex(
                    string.IsNullOrWhiteSpace(rule.FontColorHex) ? "63BE7B" : rule.FontColorHex);

                string midHex = string.Empty;
                bool hasMid = !string.IsNullOrWhiteSpace(rule.Formula1) &&
                              DocumentColor.TryNormalizeHex(rule.Formula1, out midHex);
                XElement colorScaleEl = hasMid
                    ? new XElement(S + "colorScale",
                        new XElement(S + "cfvo", new XAttribute("type", "min")),
                        new XElement(S + "cfvo", new XAttribute("type", "percentile"), new XAttribute("val", "50")),
                        new XElement(S + "cfvo", new XAttribute("type", "max")),
                        new XElement(S + "color", new XAttribute("rgb", minArgb)),
                        new XElement(S + "color", new XAttribute("rgb", "FF" + midHex)),
                        new XElement(S + "color", new XAttribute("rgb", maxArgb)))
                    : new XElement(S + "colorScale",
                        new XElement(S + "cfvo", new XAttribute("type", "min")),
                        new XElement(S + "cfvo", new XAttribute("type", "max")),
                        new XElement(S + "color", new XAttribute("rgb", minArgb)),
                        new XElement(S + "color", new XAttribute("rgb", maxArgb)));

                cfRule = new XElement(S + "cfRule",
                    new XAttribute("type", "colorScale"),
                    new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)),
                    colorScaleEl);
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(rule), rule.Kind, "Unsupported conditional format kind.");
        }

        var cfBlock = new XElement(S + "conditionalFormatting", new XAttribute("sqref", sqref), cfRule);
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, cfBlock, WorksheetChildOrder);
    }

    private int? AppendDxfIfStyled(string? fillColorHex, string? fontColorHex)
    {
        bool hasFill = !string.IsNullOrWhiteSpace(fillColorHex);
        bool hasFont = !string.IsNullOrWhiteSpace(fontColorHex);
        if (!hasFill && !hasFont) return null;

        XDocument stylesDoc = EnsureStylesDocument();
        XElement dxfs = EnsureStylesContainer(stylesDoc.Root!, "dxfs");
        var dxfEl = new XElement(S + "dxf");

        // ECMA-376 CT_Dxf child order: font before fill.
        if (hasFont)
        {
            string fontArgb = DocumentColor.NormalizeArgbHex(fontColorHex!);
            dxfEl.Add(new XElement(S + "font",
                new XElement(S + "color", new XAttribute("rgb", fontArgb))));
        }

        if (hasFill)
        {
            string fillArgb = DocumentColor.NormalizeArgbHex(fillColorHex!);
            dxfEl.Add(new XElement(S + "fill",
                new XElement(S + "patternFill",
                    new XAttribute("patternType", "solid"),
                    new XElement(S + "fgColor", new XAttribute("rgb", fillArgb)),
                    new XElement(S + "bgColor", new XAttribute("rgb", fillArgb)))));
        }

        int dxfIdx = dxfs.Elements(S + "dxf").Count();
        dxfs.Add(dxfEl);
        dxfs.SetAttributeValue("count", (dxfIdx + 1).ToString(CultureInfo.InvariantCulture));
        return dxfIdx;
    }
}
