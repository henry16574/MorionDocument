using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Pdf;

internal static partial class OoxmlSpreadsheetPdfHelper
{
    private static void ApplyColorScaleRule(
        XElement rule, List<(int Row, int Col)> targets,
        Dictionary<(int Row, int Col), CellData> cellMap,
        Dictionary<(int Row, int Col), CellStyleOverride> styles)
    {
        XElement? cs = El(rule, "colorScale");
        if (cs is null) return;

        List<string> colors = Els(cs, "color")
            .Select(c => NormalizeRgbAttr((string?)c.Attribute("rgb")))
            .Where(h => h is not null)
            .Cast<string>()
            .ToList();
        if (colors.Count < 2) return;

        var numericCells = CollectNumericValues(targets, cellMap, out double minVal, out double maxVal);
        if (numericCells.Count == 0) return;

        double maxAbs = Math.Max(Math.Abs(minVal), Math.Abs(maxVal));
        double scale = maxAbs > 1e150 ? 1.0 / maxAbs : 1.0;
        double sMin = minVal * scale;
        double sSpan = (maxVal * scale) - sMin;
        foreach ((int r, int c, double v) in numericCells)
        {
            double t = double.IsFinite(sSpan) && sSpan > 1e-12
                ? Math.Clamp(((v * scale) - sMin) / sSpan, 0.0, 1.0)
                : 0.5;
            if (!double.IsFinite(t)) t = 0.5;
            string hex = colors.Count >= 3
                ? (t <= 0.5 ? PdfWriterEngine.InterpolateHex(colors[0], colors[1], t * 2.0) : PdfWriterEngine.InterpolateHex(colors[1], colors[2], (t - 0.5) * 2.0))
                : PdfWriterEngine.InterpolateHex(colors[0], colors[1], t);
            GetOrAddOverride(styles, r, c).FillHex = hex;
        }
    }

    private static void ApplyDataBarRule(
        XElement rule, List<(int Row, int Col)> targets,
        Dictionary<(int Row, int Col), CellData> cellMap,
        Dictionary<(int Row, int Col), CellStyleOverride> styles)
    {
        XElement? db = El(rule, "dataBar");
        if (db is null) return;

        string barHex = NormalizeRgbAttr((string?)El(db, "color")?.Attribute("rgb")) ?? DocumentFluentPalette.BrandPrimary;
        var numericCells = CollectNumericValues(targets, cellMap, out double minVal, out double maxVal);
        if (numericCells.Count == 0) return;

        double baseline = Math.Min(0.0, minVal);
        double maxAbs = Math.Max(Math.Abs(baseline), Math.Abs(maxVal));
        double scale = maxAbs > 1e150 ? 1.0 / maxAbs : 1.0;
        double sBase = baseline * scale;
        double sSpan = Math.Max(1e-12, (maxVal * scale) - sBase);
        foreach ((int r, int c, double v) in numericCells)
        {
            double frac = double.IsFinite(sSpan)
                ? Math.Clamp(((v * scale) - sBase) / sSpan, 0.0, 1.0)
                : 0.0;
            if (double.IsFinite(frac) && frac > 0.0)
                GetOrAddOverride(styles, r, c).Overlay = new PdfTableCellVisualOverlay(frac, barHex);
        }
    }

    private static List<(int Row, int Col, double Value)> CollectNumericValues(
        List<(int Row, int Col)> targets, Dictionary<(int Row, int Col), CellData> cellMap,
        out double minVal, out double maxVal)
    {
        var list = new List<(int, int, double)>();
        minVal = double.MaxValue; maxVal = double.MinValue;
        foreach ((int r, int c) in targets)
        {
            if (cellMap.TryGetValue((r, c), out CellData d))
            {
                double? num = d.NumericValue is { } existingNum && double.IsFinite(existingNum) ? existingNum : null;
                if (!num.HasValue && double.TryParse(d.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed))
                    num = parsed;
                if (num is { } v && double.IsFinite(v))
                {
                    list.Add((r, c, v));
                    if (v < minVal) minVal = v;
                    if (v > maxVal) maxVal = v;
                }
            }
        }
        return list;
    }

    private const int MaxExpandedRangeCells = 250_000;

    private static Dictionary<(int Row, int Col), (int RowSpan, int ColSpan)> ParseMergedCells(
        XDocument wsDoc, List<int> orderedRows, int maxColBound, out HashSet<(int Row, int Col)> covered)
    {
        var origins = new Dictionary<(int Row, int Col), (int RowSpan, int ColSpan)>();
        covered = [];
        XElement? mergeCells = El(wsDoc.Root, "mergeCells");
        if (mergeCells is null || orderedRows.Count == 0 || maxColBound <= 0) return origins;

        int maxRowBound = orderedRows[^1];
        foreach (XElement mc in Els(mergeCells, "mergeCell"))
        {
            string? range = (string?)mc.Attribute("ref");
            if (string.IsNullOrWhiteSpace(range) || !TryParseRange(range, out int r1, out int c1, out int r2, out int c2))
                continue;
            if (r1 > maxRowBound || c1 > maxColBound) continue;
            int clampedR2 = Math.Min(r2, maxRowBound);
            int clampedC2 = Math.Min(c2, maxColBound);
            int cSpan = clampedC2 - c1 + 1;

            int startIdx = orderedRows.BinarySearch(r1);
            if (startIdx < 0) startIdx = ~startIdx;
            if (startIdx >= orderedRows.Count || orderedRows[startIdx] > clampedR2) continue;

            int endIdx = startIdx;
            while (endIdx + 1 < orderedRows.Count && orderedRows[endIdx + 1] <= clampedR2)
            {
                endIdx++;
            }

            int emittedOriginRow = orderedRows[startIdx];
            int emittedRowSpan = endIdx - startIdx + 1;
            if (emittedRowSpan <= 1 && cSpan <= 1) continue;
            if ((long)emittedRowSpan * cSpan > MaxExpandedRangeCells) continue;

            origins[(emittedOriginRow, c1)] = (emittedRowSpan, cSpan);
            for (int ri = startIdx; ri <= endIdx; ri++)
            {
                int er = orderedRows[ri];
                for (int c = c1; c <= clampedC2; c++)
                {
                    if (er != emittedOriginRow || c != c1) covered.Add((er, c));
                }
            }
        }
        return origins;
    }

    private static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? EvaluateWorkbookFormulasForPdf(
        List<(string Name, string PartPath, XDocument WsDoc)> resolvedSheets,
        List<string> sharedStrings,
        bool isDate1904)
    {
        bool hasAnyFormula = false;
        for (int i = 0; i < resolvedSheets.Count; i++)
        {
            if (resolvedSheets[i].WsDoc.Descendants().Any(e => e.Name.LocalName == "f"))
            {
                hasAnyFormula = true;
                break;
            }
        }

        if (!hasAnyFormula)
        {
            return null;
        }

        var inMemorySheets = new List<InMemoryWorksheet>(resolvedSheets.Count);
        for (int i = 0; i < resolvedSheets.Count; i++)
        {
            (string sheetName, _, XDocument wsDoc) = resolvedSheets[i];
            var cells = new List<InMemorySpreadsheetCell>();
            var sharedFormulas = new Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)>();
            int runningRow = 0;

            foreach (XElement row in wsDoc.Descendants().Where(e => e.Name.LocalName == "row"))
            {
                runningRow = int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRow) && parsedRow >= 1
                    ? parsedRow
                    : runningRow + 1;

                int nextCol = 1;
                foreach (XElement c in Els(row, "c"))
                {
                    string? refStr = (string?)c.Attribute("r");
                    int cellRow = runningRow;
                    int cellCol;
                    if (!string.IsNullOrEmpty(refStr) && TryParseCellRef(refStr, out int pr, out int pc))
                    {
                        cellRow = pr;
                        cellCol = pc;
                    }
                    else
                    {
                        cellCol = nextCol;
                    }
                    nextCol = cellCol + 1;

                    string? formulaText = ResolveXmlFormulaElement(El(c, "f"), cellRow, cellCol, sharedFormulas);
                    InMemorySpreadsheetCell cell = BuildInMemoryCellForPdf(c, cellRow, cellCol, sharedStrings, formulaText, isDate1904);
                    cells.Add(cell);
                }
            }

            inMemorySheets.Add(new InMemoryWorksheet(sheetName, cells));
        }

        FormulaEvaluationOptions? evalOptions = isDate1904
            ? new FormulaEvaluationOptions(Use1904DateSystem: true)
            : null;
        return SpreadsheetFormulaEvaluator.EvaluateAllFormulas(inMemorySheets, evalOptions);
    }

    private static string? ResolveXmlFormulaElement(
        XElement? fEl,
        int cellRow,
        int cellCol,
        Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)> sharedFormulas)
    {
        if (fEl is null)
        {
            return null;
        }

        string? fType = (string?)fEl.Attribute("t");
        string? siAttr = (string?)fEl.Attribute("si");
        string? rawFormula = SpreadsheetFormulaEvaluator.NormalizeFormulaExpression(fEl.Value);

        if (string.Equals(fType, "shared", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(siAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si))
        {
            if (!string.IsNullOrEmpty(rawFormula))
            {
                sharedFormulas[si] = (cellRow, cellCol, rawFormula);
                return rawFormula;
            }

            if (sharedFormulas.TryGetValue(si, out var anchor))
            {
                int rowDelta = cellRow - anchor.AnchorRow;
                int colDelta = cellCol - anchor.AnchorCol;
                return A1FormulaReferenceRewriter.TranslateFormula(anchor.Formula, rowDelta, colDelta);
            }
        }

        return rawFormula;
    }

    private static InMemorySpreadsheetCell BuildInMemoryCellForPdf(
        XElement c,
        int cellRow,
        int cellCol,
        List<string> sharedStrings,
        string? formulaText,
        bool isDate1904)
    {
        string? t = (string?)c.Attribute("t");
        string? v = El(c, "v")?.Value;

        switch (t)
        {
            case "s":
                string sstText = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                                 idx >= 0 && idx < sharedStrings.Count
                    ? sharedStrings[idx]
                    : (v ?? string.Empty);
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Text, sstText, formulaText);

            case "inlineStr":
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Text, ExtractSpreadsheetStringText(El(c, "is") ?? c), formulaText);

            case "str":
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Text, v ?? string.Empty, formulaText);

            case "b":
                bool bVal = string.Equals(v, "1", StringComparison.Ordinal) ||
                            string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Boolean, bVal ? "TRUE" : "FALSE", formulaText, BoolValue: bVal);

            case "e":
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Error, v ?? FormulaValue.ValueError, formulaText);

            case "d":
                if (!string.IsNullOrWhiteSpace(v) &&
                    DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime isoDate))
                {
                    return new InMemorySpreadsheetCell(
                        cellRow, cellCol, SpreadsheetReadValueType.Date, v, formulaText,
                        NumericValue: ExcelDateHelper.ToExcelSerial(isoDate, isDate1904));
                }
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Text, v ?? string.Empty, formulaText);

            default:
                if (string.IsNullOrWhiteSpace(v))
                {
                    return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Empty, null, formulaText);
                }
                if (double.TryParse(v.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double num) && double.IsFinite(num))
                {
                    return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Number, v, formulaText, NumericValue: num);
                }
                return new InMemorySpreadsheetCell(cellRow, cellCol, SpreadsheetReadValueType.Text, v, formulaText);
        }
    }

    private static Dictionary<(int Row, int Col), CellData> ExtractSpreadsheetCells(
        XDocument wsDoc,
        string sheetName,
        List<string> sharedStrings,
        List<CellXfStyle> cellXfs,
        Dictionary<int, string> customNumFmts,
        bool isDate1904,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        int? maxRows,
        out List<int> orderedRows,
        out int maxCols)
    {
        var map = new Dictionary<(int Row, int Col), CellData>();
        var rowSet = new SortedSet<int>();
        maxCols = 1;
        int runningRow = 0;

        foreach (XElement row in wsDoc.Descendants().Where(e => e.Name.LocalName == "row"))
        {
            runningRow = int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rIdx) && rIdx >= 1
                ? rIdx
                : runningRow + 1;
            if (maxRows.HasValue && rowSet.Count >= maxRows.Value && !rowSet.Contains(runningRow))
                break;

            int nextCol = 1;
            bool anyCell = false;
            foreach (XElement c in Els(row, "c"))
            {
                string? refStr = (string?)c.Attribute("r");
                int cellRow = runningRow;
                int cIdx;
                if (!string.IsNullOrEmpty(refStr) && TryParseCellRef(refStr, out int pr, out int pc))
                {
                    cellRow = pr;
                    cIdx = pc;
                }
                else
                {
                    cIdx = !string.IsNullOrEmpty(refStr) ? ParseColumnIndex(refStr) : nextCol;
                }
                nextCol = cIdx + 1;
                if (cIdx > maxCols) maxCols = cIdx;

                int styleIdx = int.TryParse((string?)c.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? s : -1;
                int numFmtId = styleIdx >= 0 && styleIdx < cellXfs.Count ? cellXfs[styleIdx].NumFmtId : 0;
                string? t = (string?)c.Attribute("t");

                string text;
                double? numericVal;
                bool isNumeric;
                bool isBoolean;
                if (evaluatedFormulas is not null && evaluatedFormulas.TryGetValue((sheetName, cellRow, cIdx), out FormulaValue evaluated))
                {
                    text = FormatEvaluatedFormulaCell(
                        c, evaluated, sharedStrings, t, numFmtId, customNumFmts, isDate1904,
                        out numericVal, out isNumeric, out isBoolean);
                }
                else
                {
                    text = ReadCellValue(c, sharedStrings, t, numFmtId, customNumFmts, isDate1904, out numericVal, out isNumeric, out isBoolean);
                }

                map[(cellRow, cIdx)] = new CellData(text, numericVal, isNumeric, isBoolean, styleIdx);
                anyCell = true;
            }

            if (anyCell) rowSet.Add(runningRow);
        }

        orderedRows = [.. rowSet];
        return map;
    }

    private static string FormatEvaluatedFormulaCell(
        XElement c,
        FormulaValue evaluated,
        List<string> sharedStrings,
        string? t,
        int numFmtId,
        Dictionary<int, string> customNumFmts,
        bool isDate1904,
        out double? numericValue,
        out bool isNumeric,
        out bool isBoolean)
    {
        numericValue = null;
        isNumeric = false;
        isBoolean = false;

        switch (evaluated.Kind)
        {
            case FormulaValueKind.Number:
                numericValue = evaluated.NumberValue;
                isNumeric = true;
                return OoxmlSpreadsheetNumberFormatter.FormatNumeric(evaluated.NumberValue, numFmtId, customNumFmts, isDate1904);

            case FormulaValueKind.Boolean:
                isBoolean = true;
                return evaluated.BooleanValue ? "TRUE" : "FALSE";

            case FormulaValueKind.Text:
                return evaluated.TextValue;

            case FormulaValueKind.Error:
                if (string.Equals(evaluated.ErrorCode, FormulaValue.NameError, StringComparison.Ordinal) &&
                    !string.Equals(t, "e", StringComparison.Ordinal) &&
                    !string.IsNullOrEmpty(El(c, "v")?.Value))
                {
                    return ReadCellValue(c, sharedStrings, t, numFmtId, customNumFmts, isDate1904, out numericValue, out isNumeric, out isBoolean);
                }
                return evaluated.ErrorCode;

            default:
                numericValue = 0.0;
                isNumeric = true;
                return OoxmlSpreadsheetNumberFormatter.FormatNumeric(0.0, numFmtId, customNumFmts, isDate1904);
        }
    }

    private static string ReadCellValue(
        XElement c, List<string> sharedStrings, string? t,
        int numFmtId, Dictionary<int, string> customNumFmts, bool isDate1904,
        out double? numericValue, out bool isNumeric, out bool isBoolean)
    {
        numericValue = null;
        isNumeric = false;
        isBoolean = false;
        string? v = El(c, "v")?.Value;
        if (t == "s" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx < sharedStrings.Count)
            return sharedStrings[idx];
        if (t == "inlineStr") return ExtractSpreadsheetStringText(El(c, "is") ?? c);
        if (t == "b") { isBoolean = true; return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ? "TRUE" : "FALSE"; }
        if (t is null or "n")
        {
            if (!string.IsNullOrEmpty(v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
            {
                numericValue = d;
                isNumeric = true;
                return OoxmlSpreadsheetNumberFormatter.FormatNumeric(d, numFmtId, customNumFmts, isDate1904);
            }
            return v ?? string.Empty;
        }
        return v ?? string.Empty;
    }

    private static List<(int Row, int Col)> ExpandSqref(string sqref, int maxRowBound, int maxColBound)
    {
        var cells = new List<(int, int)>();
        if (maxRowBound <= 0 || maxColBound <= 0) return cells;

        foreach (string token in sqref.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParseRange(token, out int r1, out int c1, out int r2, out int c2))
                continue;
            if (r1 > maxRowBound || c1 > maxColBound) continue;
            int cr1 = Math.Max(1, r1);
            int cc1 = Math.Max(1, c1);
            int cr2 = Math.Min(r2, maxRowBound);
            int cc2 = Math.Min(c2, maxColBound);
            for (int r = cr1; r <= cr2; r++)
            {
                for (int c = cc1; c <= cc2; c++)
                {
                    if (cells.Count >= MaxExpandedRangeCells) return cells;
                    cells.Add((r, c));
                }
            }
        }
        return cells;
    }

    private static bool TryParseRange(string range, out int r1, out int c1, out int r2, out int c2)
    {
        r1 = c1 = r2 = c2 = 0;
        int colon = range.IndexOf(':');
        if (colon < 0)
        {
            if (!TryParseCellRef(range, out r1, out c1)) return false;
            r2 = r1; c2 = c1; return true;
        }
        if (!TryParseCellRef(range[..colon], out r1, out c1) || !TryParseCellRef(range[(colon + 1)..], out r2, out c2))
            return false;
        if (r1 > r2) (r1, r2) = (r2, r1);
        if (c1 > c2) (c1, c2) = (c2, c1);
        return true;
    }

    private static bool TryParseCellRef(string cellRef, out int row, out int col)
    {
        row = 0; col = 0;
        int i = 0;
        while (i < cellRef.Length && cellRef[i] == '$') i++;
        int colStart = i;
        while (i < cellRef.Length && char.IsLetter(cellRef[i])) { col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1); i++; }
        if (i == colStart) return false;
        while (i < cellRef.Length && cellRef[i] == '$') i++;
        return int.TryParse(cellRef.AsSpan(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out row) && row > 0;
    }

    private static int ParseColumnIndex(string cellRef)
    {
        int col = 0;
        foreach (char ch in cellRef) { if (char.IsLetter(ch)) col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); else if (ch != '$') break; }
        return Math.Max(1, col);
    }

    private static string? NormalizeRgbAttr(string? rgb) =>
        !string.IsNullOrWhiteSpace(rgb) && DocumentColor.TryNormalizeHex(rgb, out string norm) ? norm : null;

    private static CellStyleOverride GetOrAddOverride(Dictionary<(int Row, int Col), CellStyleOverride> map, int r, int c)
    {
        if (!map.TryGetValue((r, c), out CellStyleOverride? ov)) { ov = new CellStyleOverride(); map[(r, c)] = ov; }
        return ov;
    }

    private static string ExtractSpreadsheetStringText(XElement container)
    {
        XElement? directT = El(container, "t");
        if (directT is not null)
        {
            return directT.Value;
        }

        var sb = new System.Text.StringBuilder();
        foreach (XElement r in Els(container, "r"))
        {
            foreach (XElement t in Els(r, "t"))
            {
                sb.Append(t.Value);
            }
        }

        return sb.ToString();
    }

    private static string? ParseHeaderWatermarkText(string? oddHeader)
    {
        if (string.IsNullOrWhiteSpace(oddHeader) || !oddHeader.StartsWith("&C&\"", StringComparison.Ordinal))
        {
            return null;
        }

        int closeQuote = oddHeader.IndexOf('"', 4);
        if (closeQuote < 0 || closeQuote + 2 >= oddHeader.Length || oddHeader[closeQuote + 1] != '&')
        {
            return null;
        }

        int pos = closeQuote + 2;
        int sizeStart = pos;
        while (pos < oddHeader.Length && char.IsAsciiDigit(oddHeader[pos])) pos++;
        if (pos == sizeStart || pos + 8 > oddHeader.Length || oddHeader[pos] != '&' || oddHeader[pos + 1] != 'K')
        {
            return null;
        }

        for (int k = 0; k < 6; k++)
        {
            if (!Uri.IsHexDigit(oddHeader[pos + 2 + k])) return null;
        }

        string text = oddHeader[(pos + 8)..].Replace("&&", "&", StringComparison.Ordinal).Trim();
        return text.Length > 0 ? text : null;
    }

    private static bool ParseXsdBoolDefaultFalse(string? raw) =>
        string.Equals(raw, "1", StringComparison.Ordinal) ||
        string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);

    private static bool ParseXsdBoolDefaultTrue(string? raw) =>
        !string.Equals(raw, "0", StringComparison.Ordinal) &&
        !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);

    private static bool IsSpreadsheetToggleEnabled(XElement? el) =>
        el is not null && ParseXsdBoolDefaultTrue((string?)el.Attribute("val"));

    private static XElement? El(XElement? parent, string localName) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
    private static IEnumerable<XElement> Els(XElement? parent, string localName) => parent?.Elements().Where(e => e.Name.LocalName == localName) ?? [];
    private static XElement? Desc(XElement? parent, string localName) => parent?.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
    private static string? Attr(XElement? el, string localName) => (string?)el?.Attributes().FirstOrDefault(a => a.Name.LocalName == localName);
}
