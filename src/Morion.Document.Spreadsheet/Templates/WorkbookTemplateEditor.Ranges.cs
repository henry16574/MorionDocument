using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    /// <summary>Sets a cell value using a sheet-qualified A1 reference (for example, <c>"Sales!B2"</c> or <c>"'Q1 Sales'!$C$4"</c>).</summary>
    public WorkbookTemplateEditor SetCellValue(string sheetQualifiedA1Ref, object? value)
    {
        A1Range parsed = A1Range.Parse(sheetQualifiedA1Ref);
        if (string.IsNullOrWhiteSpace(parsed.SheetName))
        {
            throw new ArgumentException($"Sheet-qualified A1 reference required (for example, 'Sheet1!B2'), got '{sheetQualifiedA1Ref}'.", nameof(sheetQualifiedA1Ref));
        }

        return SetCellValue(parsed.SheetName!, parsed.Start.ToA1String(includeAbsoluteMarkers: false), value);
    }

    /// <summary>Sets a cell formula using a sheet-qualified A1 reference (for example, <c>"Sales!B4"</c>).</summary>
    public WorkbookTemplateEditor SetCellFormula(string sheetQualifiedA1Ref, string formula)
    {
        A1Range parsed = A1Range.Parse(sheetQualifiedA1Ref);
        if (string.IsNullOrWhiteSpace(parsed.SheetName))
        {
            throw new ArgumentException($"Sheet-qualified A1 reference required (for example, 'Sheet1!B4'), got '{sheetQualifiedA1Ref}'.", nameof(sheetQualifiedA1Ref));
        }

        return SetCellFormula(parsed.SheetName!, parsed.Start.ToA1String(includeAbsoluteMarkers: false), formula);
    }

    /// <summary>Writes a 2D sequence of values/formulas into a sheet using a sheet-qualified A1 range (such as <c>"'Q1 Sales'!A2:C4"</c>).</summary>
    public WorkbookTemplateEditor SetRangeValues(string sheetQualifiedA1Range, IEnumerable<IEnumerable<object?>> rows)
    {
        A1Range parsed = A1Range.Parse(sheetQualifiedA1Range);
        string sheetName = !string.IsNullOrWhiteSpace(parsed.SheetName)
            ? parsed.SheetName!
            : SheetNames.Count > 0
                ? SheetNames[0]
                : throw new InvalidOperationException("Workbook contains no worksheets.");
        return SetRangeValues(sheetName, parsed, rows);
    }

    /// <summary>Writes a 2D sequence of values/formulas (inputs starting with <c>'='</c> become formulas) into <paramref name="a1Range"/> on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor SetRangeValues(string sheetName, string a1Range, IEnumerable<IEnumerable<object?>> rows) =>
        SetRangeValues(sheetName, A1Range.Parse(a1Range), rows);

    /// <summary>Writes a 2D sequence of values/formulas into <paramref name="range"/> on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor SetRangeValues(string sheetName, A1Range range, IEnumerable<IEnumerable<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (range.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
        {
            throw new ArgumentException("SetRangeValues requires a bounded cell or rectangular A1 range.", nameof(range));
        }

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        bool bounded = !range.IsSingleCell;
        int maxR = range.Start.Row;
        int maxC = range.Start.Column;
        bool wroteFormula = false;

        int rowOffset = 0;
        foreach (IEnumerable<object?> rowValues in rows)
        {
            int targetRow = range.Start.Row + rowOffset;
            if (bounded && targetRow > range.End.Row) break;
            if (targetRow > A1CellAddress.MaxRow) throw new ArgumentOutOfRangeException(nameof(rows));

            if (rowValues is not null)
            {
                int colOffset = 0;
                foreach (object? val in rowValues)
                {
                    int targetCol = range.Start.Column + colOffset;
                    if (bounded && targetCol > range.End.Column) break;
                    if (targetCol > A1CellAddress.MaxColumn) throw new ArgumentOutOfRangeException(nameof(rows));

                    XElement cell = GetOrCreateCell(wsDoc, targetRow, targetCol);
                    MaterializeSharedFormulaSlavesIfMaster(wsDoc, cell);
                    if (val is string str && str.TrimStart().StartsWith('='))
                    {
                        string cleaned = OoxmlXmlSecurity.StripInvalidXmlChars(str.Trim()[1..].TrimStart());
                        ClearCellContent(cell);
                        cell.Attribute("t")?.Remove();
                        cell.Add(new XElement(S + "f", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(cleaned)));
                        if (ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(cleaned))
                        {
                            int cm = ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(_package);
                            cell.SetAttributeValue("cm", cm.ToString(CultureInfo.InvariantCulture));
                        }
                        wroteFormula = true;
                    }
                    else
                    {
                        WriteCellValue(cell, val);
                    }

                    if (targetRow > maxR) maxR = targetRow;
                    if (targetCol > maxC) maxC = targetCol;
                    colOffset++;
                }
            }

            rowOffset++;
        }

        UpdateWorksheetDimension(wsRoot, maxR, maxC);
        if (wroteFormula) SetFullCalcOnLoad(true);
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Clears values, formulas, and types inside <paramref name="a1Range"/> while preserving cell styles unless stripped.</summary>
    public WorkbookTemplateEditor ClearRange(string sheetName, string a1Range)
    {
        A1Range range = A1Range.Parse(a1Range);
        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? sheetData = wsRoot.Element(S + "sheetData");
        if (sheetData is null) return this;

        foreach (XElement row in sheetData.Elements(S + "row"))
        {
            if (!int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal)) continue;
            if (rVal < range.Start.Row || rVal > range.End.Row) continue;

            foreach (XElement c in row.Elements(S + "c"))
            {
                if ((string?)c.Attribute("r") is not { Length: > 0 } cRef || !A1CellAddress.TryParse(cRef, out A1CellAddress addr)) continue;
                if (addr.Column < range.Start.Column || addr.Column > range.End.Column) continue;

                MaterializeSharedFormulaSlavesIfMaster(wsDoc, c);
                ClearCellContent(c);
                c.Attribute("t")?.Remove();
            }
        }

        InvalidateCalcChain();
        return this;
    }

    /// <summary>Adds a merged cell region specified in A1 notation (for example, <c>"A1:D1"</c>).</summary>
    public WorkbookTemplateEditor MergeCells(string sheetName, string a1Range)
    {
        A1Range range = A1Range.Parse(a1Range);
        if (range.IsSingleCell || range.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
        {
            throw new ArgumentException($"MergeCells requires a bounded multi-cell range, got '{a1Range}'.", nameof(a1Range));
        }

        string canonical = range.ToA1String(includeAbsoluteMarkers: false, includeSheet: false);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null)
        {
            mergeCells = new XElement(S + "mergeCells", new XAttribute("count", "0"));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, mergeCells, WorksheetChildOrder);
        }

        bool exists = mergeCells.Elements(S + "mergeCell")
            .Any(mc => string.Equals((string?)mc.Attribute("ref"), canonical, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            mergeCells.Add(new XElement(S + "mergeCell", new XAttribute("ref", canonical)));
            mergeCells.SetAttributeValue("count", mergeCells.Elements(S + "mergeCell").Count().ToString(CultureInfo.InvariantCulture));
        }

        return this;
    }

    /// <summary>Removes merged cell regions matching or overlapping <paramref name="a1Range"/>.</summary>
    public WorkbookTemplateEditor UnmergeCells(string sheetName, string a1Range)
    {
        A1Range target = A1Range.Parse(a1Range);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return this;

        foreach (XElement mc in mergeCells.Elements(S + "mergeCell").ToList())
        {
            if ((string?)mc.Attribute("ref") is { Length: > 0 } existing &&
                A1Range.TryParse(existing, out A1Range parsed) &&
                parsed.Intersects(target))
            {
                mc.Remove();
            }
        }

        int count = mergeCells.Elements(S + "mergeCell").Count();
        if (count == 0) mergeCells.Remove();
        else mergeCells.SetAttributeValue("count", count.ToString(CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary>Sets or updates the worksheet AutoFilter (<c>&lt;autoFilter ref="..."/&gt;</c>) using an A1 range.</summary>
    public WorkbookTemplateEditor SetAutoFilter(string sheetName, string a1Range)
    {
        A1Range range = A1Range.Parse(a1Range);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        string canonical = range.ToA1String(includeAbsoluteMarkers: false, includeSheet: false);

        wsRoot.Element(S + "autoFilter")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "autoFilter", new XAttribute("ref", canonical)), WorksheetChildOrder);
        return this;
    }

    /// <summary>Adds an image from raw bytes anchored at an A1 cell address (such as <c>"E2"</c>) on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        byte[] imageBytes,
        string anchorCellA1,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        A1CellAddress anchor = A1CellAddress.Parse(anchorCellA1);
        return AddImageToSheet(sheetName, imageBytes, anchor.Column, anchor.Row, widthPx, heightPx, effects);
    }

    /// <summary>Adds an image from disk anchored at an A1 cell address (such as <c>"E2"</c>) on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        string imagePath,
        string anchorCellA1,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        A1CellAddress anchor = A1CellAddress.Parse(anchorCellA1);
        return AddImageToSheet(sheetName, File.ReadAllBytes(imagePath), anchor.Column, anchor.Row, widthPx, heightPx, effects);
    }

    /// <summary>Inserts <paramref name="count"/> blank rows at 1-based <paramref name="row1Based"/> and shifts downstream coordinates and formulas.</summary>
    public WorkbookTemplateEditor InsertRow(string sheetName, int row1Based, int count = 1, bool shiftFormulas = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        if (count == 0) return this;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XDocument wsDoc = _package.GetRequiredXml(sheetPart);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MaterializeSharedFormulasAffectedByAxisEdit(wsDoc, isRow: true, row1Based);
        if (wsRoot.Element(S + "sheetData") is { } sheetData)
        {
            foreach (XElement row in sheetData.Elements(S + "row"))
            {
                if (!int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal) || rVal < row1Based)
                    continue;

                long newRowLong = (long)rVal + count;
                if (newRowLong > A1CellAddress.MaxRow) throw new ArgumentOutOfRangeException(nameof(count), "Inserted row exceeds 1,048,576.");
                int newRow = (int)newRowLong;
                row.SetAttributeValue("r", newRow.ToString(CultureInfo.InvariantCulture));
                foreach (XElement c in row.Elements(S + "c"))
                {
                    if ((string?)c.Attribute("r") is { Length: > 0 } cRef && A1CellAddress.TryParse(cRef, out A1CellAddress addr))
                        c.SetAttributeValue("r", A1Notation.ToCellAddress(newRow, addr.Column));
                }
            }
        }

        ShiftArrayFormulaRefs(wsRoot, isRow: true, isDelete: false, startIndex: row1Based, count: count);
        ShiftMergeCellsOnRowInsert(wsRoot, row1Based, count);
        ShiftHyperlinks(wsRoot, isRow: true, isDelete: false, startIndex: row1Based, count: count);
        ShiftWorksheetAuxRanges(wsRoot, sheetPart, isRow: true, isDelete: false, startIndex: row1Based, count: count);
        RecomputeWorksheetDimension(wsRoot);
        if (shiftFormulas) ShiftFormulasAcrossWorkbook(sheetName, fSheet => f => A1FormulaReferenceRewriter.ShiftOnRowInsert(f, row1Based, count, sheetName, fSheet));
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Deletes <paramref name="count"/> rows starting at <paramref name="row1Based"/> and shifts downstream coordinates and formulas upward.</summary>
    public WorkbookTemplateEditor DeleteRow(string sheetName, int row1Based, int count, bool shiftFormulas = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        if (count == 0) return this;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        long delEnd = (long)row1Based + count - 1;
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XDocument wsDoc = _package.GetRequiredXml(sheetPart);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MaterializeSharedFormulasAffectedByAxisEdit(wsDoc, isRow: true, row1Based);
        if (wsRoot.Element(S + "sheetData") is { } sheetData)
        {
            foreach (XElement row in sheetData.Elements(S + "row").ToList())
            {
                if (!int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal)) continue;
                if (rVal >= row1Based && rVal <= delEnd) { row.Remove(); continue; }
                if (rVal > delEnd)
                {
                    int newRow = rVal - count;
                    row.SetAttributeValue("r", newRow.ToString(CultureInfo.InvariantCulture));
                    foreach (XElement c in row.Elements(S + "c"))
                    {
                        if ((string?)c.Attribute("r") is { Length: > 0 } cRef && A1CellAddress.TryParse(cRef, out A1CellAddress addr))
                            c.SetAttributeValue("r", A1Notation.ToCellAddress(newRow, addr.Column));
                    }
                }
            }
        }

        ShiftArrayFormulaRefs(wsRoot, isRow: true, isDelete: true, startIndex: row1Based, count: count);
        for (int i = 0; i < count; i++)
        {
            ShiftMergeCellsOnRowDelete(wsRoot, row1Based);
        }
        ShiftHyperlinks(wsRoot, isRow: true, isDelete: true, startIndex: row1Based, count: count);

        ShiftWorksheetAuxRanges(wsRoot, sheetPart, isRow: true, isDelete: true, startIndex: row1Based, count: count);
        RecomputeWorksheetDimension(wsRoot);
        if (shiftFormulas) ShiftFormulasAcrossWorkbook(sheetName, fSheet => f => A1FormulaReferenceRewriter.ShiftOnRowDelete(f, row1Based, count, sheetName, fSheet));
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Inserts <paramref name="count"/> blank columns at column <paramref name="columnLetter"/> and shifts cell refs and formulas.</summary>
    public WorkbookTemplateEditor InsertColumn(string sheetName, string columnLetter, int count = 1, bool shiftFormulas = true) =>
        InsertColumn(sheetName, A1Notation.ColumnNameToIndex(columnLetter), count, shiftFormulas);

    /// <summary>Inserts <paramref name="count"/> blank columns at 1-based <paramref name="col1Based"/> and shifts cell refs and formulas.</summary>
    public WorkbookTemplateEditor InsertColumn(string sheetName, int col1Based, int count = 1, bool shiftFormulas = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        if (count == 0) return this;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XDocument wsDoc = _package.GetRequiredXml(sheetPart);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MaterializeSharedFormulasAffectedByAxisEdit(wsDoc, isRow: false, col1Based);
        if (wsRoot.Element(S + "sheetData") is { } sheetData)
        {
            foreach (XElement row in sheetData.Elements(S + "row"))
            {
                foreach (XElement c in row.Elements(S + "c"))
                {
                    if ((string?)c.Attribute("r") is not { Length: > 0 } cRef || !A1CellAddress.TryParse(cRef, out A1CellAddress addr)) continue;
                    if (addr.Column < col1Based) continue;
                    long newColLong = (long)addr.Column + count;
                    if (newColLong > A1CellAddress.MaxColumn) throw new ArgumentOutOfRangeException(nameof(count), "Inserted column exceeds XFD (16384).");
                    c.SetAttributeValue("r", A1Notation.ToCellAddress(addr.Row, (int)newColLong));
                }
            }
        }

        ShiftArrayFormulaRefs(wsRoot, isRow: false, isDelete: false, startIndex: col1Based, count: count);
        ShiftColumnsMetadata(wsRoot, col1Based, count);
        ShiftMergeCellsOnColInsert(wsRoot, col1Based, count);
        ShiftHyperlinks(wsRoot, isRow: false, isDelete: false, startIndex: col1Based, count: count);
        ShiftWorksheetAuxRanges(wsRoot, sheetPart, isRow: false, isDelete: false, startIndex: col1Based, count: count);
        RecomputeWorksheetDimension(wsRoot);
        if (shiftFormulas) ShiftFormulasAcrossWorkbook(sheetName, fSheet => f => A1FormulaReferenceRewriter.ShiftOnColumnInsert(f, col1Based, count, sheetName, fSheet));
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Deletes <paramref name="count"/> columns starting at <paramref name="columnLetter"/> and shifts cell refs and formulas.</summary>
    public WorkbookTemplateEditor DeleteColumn(string sheetName, string columnLetter, int count = 1, bool shiftFormulas = true) =>
        DeleteColumn(sheetName, A1Notation.ColumnNameToIndex(columnLetter), count, shiftFormulas);

    /// <summary>Deletes <paramref name="count"/> columns starting at 1-based <paramref name="col1Based"/> and shifts cell refs and formulas.</summary>
    public WorkbookTemplateEditor DeleteColumn(string sheetName, int col1Based, int count = 1, bool shiftFormulas = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        if (count == 0) return this;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        long delEnd = (long)col1Based + count - 1;
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XDocument wsDoc = _package.GetRequiredXml(sheetPart);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MaterializeSharedFormulasAffectedByAxisEdit(wsDoc, isRow: false, col1Based);
        if (wsRoot.Element(S + "sheetData") is { } sheetData)
        {
            foreach (XElement row in sheetData.Elements(S + "row"))
            {
                foreach (XElement c in row.Elements(S + "c").ToList())
                {
                    if ((string?)c.Attribute("r") is not { Length: > 0 } cRef || !A1CellAddress.TryParse(cRef, out A1CellAddress addr)) continue;
                    if (addr.Column >= col1Based && addr.Column <= delEnd) { c.Remove(); continue; }
                    if (addr.Column > delEnd)
                        c.SetAttributeValue("r", A1Notation.ToCellAddress(addr.Row, addr.Column - count));
                }
            }
        }

        ShiftArrayFormulaRefs(wsRoot, isRow: false, isDelete: true, startIndex: col1Based, count: count);
        ShiftColumnsMetadataOnDelete(wsRoot, col1Based, delEnd, count);
        ShiftMergeCellsOnColDelete(wsRoot, col1Based, delEnd, count);
        ShiftHyperlinks(wsRoot, isRow: false, isDelete: true, startIndex: col1Based, count: count);
        ShiftWorksheetAuxRanges(wsRoot, sheetPart, isRow: false, isDelete: true, startIndex: col1Based, count: count);
        RecomputeWorksheetDimension(wsRoot);
        if (shiftFormulas) ShiftFormulasAcrossWorkbook(sheetName, fSheet => f => A1FormulaReferenceRewriter.ShiftOnColumnDelete(f, col1Based, count, sheetName, fSheet));
        InvalidateCalcChain();
        return this;
    }

    private void ShiftFormulasAcrossWorkbook(string editedSheetName, Func<string, Func<string, string>> rewriterFactory)
    {
        bool anyShifted = false;
        IReadOnlyList<string> sheetNames = SheetNames;
        foreach (string sName in sheetNames)
        {
            XDocument doc = ResolveWorksheetDocument(sName);
            Func<string, string> rewriter = rewriterFactory(sName);
            foreach (XElement fEl in doc.Descendants(S + "f"))
            {
                string original = fEl.Value;
                if (string.IsNullOrWhiteSpace(original)) continue;
                string updated = rewriter(original);
                if (!string.Equals(original, updated, StringComparison.Ordinal))
                {
                    fEl.Value = updated;
                    fEl.Parent?.Element(S + "v")?.Remove();
                    anyShifted = true;
                }
            }

            foreach (XElement cfFormula in doc.Descendants(S + "cfRule").Elements(S + "formula"))
            {
                string original = cfFormula.Value;
                if (string.IsNullOrWhiteSpace(original)) continue;
                string updated = rewriter(original);
                if (!string.Equals(original, updated, StringComparison.Ordinal))
                {
                    cfFormula.Value = updated;
                    anyShifted = true;
                }
            }

            foreach (XElement dv in doc.Descendants(S + "dataValidation"))
            {
                bool isList = string.Equals((string?)dv.Attribute("type"), "list", StringComparison.OrdinalIgnoreCase);
                foreach (string fTag in new[] { "formula1", "formula2" })
                {
                    if (dv.Element(S + fTag) is not { } dvFormula) continue;
                    string original = dvFormula.Value;
                    if (string.IsNullOrWhiteSpace(original)) continue;
                    string trimmed = original.Trim();
                    if (isList && !trimmed.StartsWith('=') && !A1Range.TryParse(trimmed, out _)) continue;
                    string updated = rewriter(original);
                    if (!string.Equals(original, updated, StringComparison.Ordinal))
                    {
                        dvFormula.Value = updated;
                        anyShifted = true;
                    }
                }
            }
            foreach (XElement xmFormula in doc.Descendants(SpreadsheetX14XmlWriter.Xm + "f"))
            {
                string original = xmFormula.Value;
                if (string.IsNullOrWhiteSpace(original)) continue;
                string updated = rewriter(original);
                if (!string.Equals(original, updated, StringComparison.Ordinal))
                {
                    xmFormula.Value = updated;
                    anyShifted = true;
                }
            }
        }

        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        if (wbDoc.Root?.Element(S + "definedNames") is { } definedNames)
        {
            foreach (XElement dn in definedNames.Elements(S + "definedName"))
            {
                string original = dn.Value;
                if (string.IsNullOrWhiteSpace(original)) continue;
                string fSheet = string.Empty;
                if (int.TryParse((string?)dn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int localIdx) &&
                    (uint)localIdx < (uint)sheetNames.Count)
                {
                    fSheet = sheetNames[localIdx];
                }

                Func<string, string> rewriter = rewriterFactory(fSheet);
                string updated = rewriter(original);
                if (!string.Equals(original, updated, StringComparison.Ordinal))
                {
                    dn.Value = updated;
                    anyShifted = true;
                }
            }
        }

        Func<string, string> qualifiedOnlyRewriter = rewriterFactory(string.Empty);
        Func<string, string>? editedSheetRewriter = !string.IsNullOrEmpty(editedSheetName)
            ? rewriterFactory(editedSheetName)
            : null;
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith("xl/charts/", StringComparison.OrdinalIgnoreCase))
            {
                XNamespace cxNs = Charts.ExtendedChartXmlWriter.ChartExNamespace;
                foreach (XElement cf in kvp.Value.Descendants().Where(e => e.Name == C + "f" || e.Name == cxNs + "f"))
                {
                    string original = cf.Value;
                    if (string.IsNullOrWhiteSpace(original)) continue;
                    string updated = qualifiedOnlyRewriter(original);
                    if (!string.Equals(original, updated, StringComparison.Ordinal))
                    {
                        cf.Value = updated;
                        anyShifted = true;
                    }
                }
            }
            else if (editedSheetRewriter is not null &&
                     kvp.Key.StartsWith("xl/pivotCache/", StringComparison.OrdinalIgnoreCase))
            {
                foreach (XElement wsSrc in kvp.Value.Descendants(S + "worksheetSource"))
                {
                    if (!string.Equals((string?)wsSrc.Attribute("sheet"), editedSheetName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if ((string?)wsSrc.Attribute("ref") is not { Length: > 0 } srcRef) continue;
                    string updated = editedSheetRewriter(srcRef);
                    if (!string.Equals(srcRef, updated, StringComparison.Ordinal) && !updated.Contains("#REF!", StringComparison.Ordinal))
                    {
                        wsSrc.SetAttributeValue("ref", updated);
                        anyShifted = true;
                    }
                }
            }
        }

        if (anyShifted || !string.IsNullOrEmpty(editedSheetName))
        {
            SetFullCalcOnLoad(true);
        }
    }

    private void ShiftWorksheetAuxRanges(XElement wsRoot, string sheetPart, bool isRow, bool isDelete, int startIndex, int count)
    {
        foreach (XElement cf in wsRoot.Elements(S + "conditionalFormatting").ToList())
        {
            if ((string?)cf.Attribute("sqref") is not { Length: > 0 } sqref) continue;
            string? shifted = ShiftSqrefString(sqref, isRow, isDelete, startIndex, count);
            if (shifted is null) cf.Remove();
            else cf.SetAttributeValue("sqref", shifted);
        }

        if (wsRoot.Element(S + "dataValidations") is { } dvs)
        {
            foreach (XElement dv in dvs.Elements(S + "dataValidation").ToList())
            {
                if ((string?)dv.Attribute("sqref") is not { Length: > 0 } sqref) continue;
                string? shifted = ShiftSqrefString(sqref, isRow, isDelete, startIndex, count);
                if (shifted is null) dv.Remove();
                else dv.SetAttributeValue("sqref", shifted);
            }

            int dvCount = dvs.Elements(S + "dataValidation").Count();
            if (dvCount == 0) dvs.Remove();
            else dvs.SetAttributeValue("count", dvCount.ToString(CultureInfo.InvariantCulture));
        }

        if (wsRoot.Element(S + "autoFilter") is { } af && (string?)af.Attribute("ref") is { Length: > 0 } afRef)
        {
            if (TryShiftSingleRange(afRef, isRow, isDelete, startIndex, count, out string shiftedAf))
                af.SetAttributeValue("ref", shiftedAf);
            else
                af.Remove();
        }

        ShiftLinkedTables(wsRoot, sheetPart, isRow, isDelete, startIndex, count);
        ShiftX14SqrefElements(wsRoot, isRow, isDelete, startIndex, count);
        ShiftAuxiliaryParityElements(wsRoot, sheetPart, isRow, isDelete, startIndex, count);
    }

    private void ShiftLinkedTables(XElement wsRoot, string sheetPart, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? tableParts = wsRoot.Element(S + "tableParts");
        if (tableParts is null) return;

        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return;
        string sheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);

        foreach (XElement tp in tableParts.Elements(S + "tablePart").ToList())
        {
            string? rid = (string?)tp.Attribute(R + "id");
            if (string.IsNullOrEmpty(rid)) continue;
            XElement? rel = relsDoc.Root.Elements().FirstOrDefault(e =>
                e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal));
            string? target = (string?)rel?.Attribute("Target");
            if (string.IsNullOrEmpty(target)) continue;

            string tablePart = OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);
            if (!_package.XmlParts.TryGetValue(tablePart, out XDocument? tblDoc) || tblDoc.Root is null) continue;
            string? oldRef = (string?)tblDoc.Root.Attribute("ref");
            if (string.IsNullOrEmpty(oldRef) || !A1Range.TryParse(oldRef, out A1Range origRange)) continue;

            if (!TryShiftSingleRange(oldRef, isRow, isDelete, startIndex, count, out string newRef))
            {
                tp.Remove();
                rel?.Remove();
                _package.XmlParts.Remove(tablePart);
                _package.RemoveOverrideContentType(tablePart);
                continue;
            }

            tblDoc.Root.SetAttributeValue("ref", newRef);
            if (tblDoc.Root.Element(S + "autoFilter") is { } tblAf &&
                (string?)tblAf.Attribute("ref") is { Length: > 0 } tblAfRef)
            {
                if (TryShiftSingleRange(tblAfRef, isRow, isDelete, startIndex, count, out string shiftedTblAf))
                    tblAf.SetAttributeValue("ref", shiftedTblAf);
                else
                    tblAf.Remove();
            }

            if (!isRow && tblDoc.Root.Element(S + "tableColumns") is { } tblCols)
            {
                AdjustTableColumnsOnColumnEdit(tblCols, origRange.Start.Column, origRange.End.Column, isDelete, startIndex, count);
            }
        }

        int remaining = tableParts.Elements(S + "tablePart").Count();
        if (remaining == 0) tableParts.Remove();
        else tableParts.SetAttributeValue("count", remaining.ToString(CultureInfo.InvariantCulture));
    }

    private static void AdjustTableColumnsOnColumnEdit(
        XElement tblCols, int tableStartCol, int tableEndCol, bool isDelete, int editStart, int count)
    {
        List<XElement> cols = tblCols.Elements(S + "tableColumn").ToList();
        if (cols.Count != (tableEndCol - tableStartCol + 1)) return;

        if (isDelete)
        {
            int delEnd = editStart + count - 1;
            int overlapStart = Math.Max(tableStartCol, editStart);
            int overlapEnd = Math.Min(tableEndCol, delEnd);
            if (overlapStart > overlapEnd) return;

            for (int col = overlapEnd; col >= overlapStart; col--)
            {
                cols[col - tableStartCol].Remove();
            }
        }
        else if (editStart > tableStartCol && editStart <= tableEndCol)
        {
            int insertIdx = editStart - tableStartCol;
            int maxId = cols
                .Select(c => int.TryParse((string?)c.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : 0)
                .DefaultIfEmpty(0).Max();
            var usedNames = new HashSet<string>(cols.Select(c => (string?)c.Attribute("name") ?? string.Empty), StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                int id = ++maxId;
                string colName = $"Column{id}";
                while (!usedNames.Add(colName)) colName = $"Column{++maxId}";
                cols[insertIdx].AddBeforeSelf(new XElement(S + "tableColumn",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", colName)));
            }
        }
        else
        {
            return;
        }

        tblCols.SetAttributeValue("count", tblCols.Elements(S + "tableColumn").Count().ToString(CultureInfo.InvariantCulture));
    }

    private static string? ShiftSqrefString(string sqref, bool isRow, bool isDelete, int startIndex, int count)
    {
        string[] tokens = sqref.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var updated = new List<string>(tokens.Length);
        foreach (string token in tokens)
        {
            if (TryShiftSingleRange(token, isRow, isDelete, startIndex, count, out string shifted))
            {
                updated.Add(shifted);
            }
        }

        return updated.Count == 0 ? null : string.Join(' ', updated);
    }

    private static bool TryShiftSingleRange(
        string rangeText, bool isRow, bool isDelete, int startIndex, int count, out string shifted)
    {
        shifted = rangeText;
        if (!A1Range.TryParse(rangeText, out A1Range rng)) return true;

        int r1 = rng.Start.Row, r2 = rng.End.Row;
        int c1 = rng.Start.Column, c2 = rng.End.Column;

        if (isRow)
        {
            if (rng.Kind == A1RangeKind.FullColumn) return true;
            if (!TryShiftAxisInterval(r1, r2, isDelete, startIndex, count, A1CellAddress.MaxRow, out r1, out r2))
                return false;
        }
        else
        {
            if (rng.Kind == A1RangeKind.FullRow) return true;
            if (!TryShiftAxisInterval(c1, c2, isDelete, startIndex, count, A1CellAddress.MaxColumn, out c1, out c2))
                return false;
        }

        var updated = new A1Range(
            rng.Kind,
            new A1CellAddress(r1, c1, rng.Start.IsAbsoluteRow, rng.Start.IsAbsoluteColumn),
            new A1CellAddress(r2, c2, rng.End.IsAbsoluteRow, rng.End.IsAbsoluteColumn),
            rng.SheetName,
            rng.EndSheetName);
        shifted = updated.ToA1String(includeAbsoluteMarkers: false, includeSheet: false);
        return true;
    }

    private static bool TryShiftAxisInterval(
        int start, int end, bool isDelete, int editStart, int count, int maxLimit, out int newStart, out int newEnd)
    {
        if (!isDelete)
        {
            if (end < editStart)
            {
                newStart = start;
                newEnd = end;
                return true;
            }

            long ns = start >= editStart ? (long)start + count : start;
            long ne = end >= editStart ? (long)end + count : end;
            if (ns > maxLimit || ne > maxLimit)
            {
                newStart = 0;
                newEnd = 0;
                return false;
            }

            newStart = (int)ns;
            newEnd = (int)ne;
            return true;
        }

        long delEnd = (long)editStart + count - 1;
        if (end < editStart)
        {
            newStart = start;
            newEnd = end;
            return true;
        }

        if (start > delEnd)
        {
            newStart = start - count;
            newEnd = end - count;
            return true;
        }

        if (start >= editStart && end <= delEnd)
        {
            newStart = 0;
            newEnd = 0;
            return false;
        }

        newStart = start < editStart ? start : editStart;
        newEnd = end <= delEnd ? editStart - 1 : end - count;
        return newStart >= 1 && newEnd >= newStart;
    }

    private static void ShiftMergeCellsOnRowInsert(XElement wsRoot, int insertAtRow, int count)
    {
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return;
        foreach (XElement mc in mergeCells.Elements(S + "mergeCell"))
        {
            if ((string?)mc.Attribute("ref") is { Length: > 0 } mRef && A1Range.TryParse(mRef, out A1Range rng))
            {
                int r1 = rng.Start.Row >= insertAtRow ? rng.Start.Row + count : rng.Start.Row;
                int r2 = rng.End.Row >= insertAtRow ? rng.End.Row + count : rng.End.Row;
                mc.SetAttributeValue("ref", $"{A1Notation.ToCellAddress(r1, rng.Start.Column)}:{A1Notation.ToCellAddress(r2, rng.End.Column)}");
            }
        }
    }

    private static void ShiftHyperlinks(XElement wsRoot, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? hyperlinks = wsRoot.Element(S + "hyperlinks");
        if (hyperlinks is null) return;
        foreach (XElement hl in hyperlinks.Elements(S + "hyperlink").ToList())
        {
            if ((string?)hl.Attribute("ref") is not { Length: > 0 } cRef) continue;
            if (TryShiftSingleRange(cRef, isRow, isDelete, startIndex, count, out string shifted))
            {
                if (!string.Equals(shifted, cRef, StringComparison.Ordinal))
                {
                    hl.SetAttributeValue("ref", shifted);
                }
            }
            else
            {
                hl.Remove();
            }
        }

        if (!hyperlinks.HasElements) hyperlinks.Remove();
    }

    private static void ShiftMergeCellsOnColInsert(XElement wsRoot, int insertAtCol, int count)
    {
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return;
        foreach (XElement mc in mergeCells.Elements(S + "mergeCell"))
        {
            if ((string?)mc.Attribute("ref") is { Length: > 0 } mRef && A1Range.TryParse(mRef, out A1Range rng))
            {
                int c1 = rng.Start.Column >= insertAtCol ? rng.Start.Column + count : rng.Start.Column;
                int c2 = rng.End.Column >= insertAtCol ? rng.End.Column + count : rng.End.Column;
                mc.SetAttributeValue("ref", $"{A1Notation.ToCellAddress(rng.Start.Row, c1)}:{A1Notation.ToCellAddress(rng.End.Row, c2)}");
            }
        }
    }

    private static void ShiftMergeCellsOnColDelete(XElement wsRoot, int delStart, long delEnd, int count)
    {
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return;
        foreach (XElement mc in mergeCells.Elements(S + "mergeCell").ToList())
        {
            if ((string?)mc.Attribute("ref") is not { Length: > 0 } mRef || !A1Range.TryParse(mRef, out A1Range rng)) continue;
            int c1 = rng.Start.Column, c2 = rng.End.Column;
            if (c2 < delStart) continue;
            if (c1 >= delStart && c2 <= delEnd) { mc.Remove(); continue; }
            int newC1 = c1 < delStart ? c1 : (c1 <= delEnd ? delStart : c1 - count);
            int newC2 = c2 <= delEnd ? delStart - 1 : c2 - count;
            if (newC1 == newC2 && rng.Start.Row == rng.End.Row) { mc.Remove(); continue; }
            mc.SetAttributeValue("ref", $"{A1Notation.ToCellAddress(rng.Start.Row, newC1)}:{A1Notation.ToCellAddress(rng.End.Row, newC2)}");
        }

        int cnt = mergeCells.Elements(S + "mergeCell").Count();
        if (cnt == 0) mergeCells.Remove();
        else mergeCells.SetAttributeValue("count", cnt.ToString(CultureInfo.InvariantCulture));
    }

    private static void ShiftColumnsMetadata(XElement wsRoot, int insertAtCol, int count)
    {
        XElement? cols = wsRoot.Element(S + "cols");
        if (cols is null) return;
        foreach (XElement col in cols.Elements(S + "col").ToList())
        {
            int min = ParseIntAttr(col, "min", 0);
            int max = ParseIntAttr(col, "max", 0);
            if (max < insertAtCol || min < 1) continue;
            long newMin = min >= insertAtCol ? (long)min + count : min;
            if (newMin > A1CellAddress.MaxColumn)
            {
                col.Remove();
                continue;
            }

            long newMax = Math.Min(A1CellAddress.MaxColumn, (long)max + count);
            col.SetAttributeValue("min", newMin.ToString(CultureInfo.InvariantCulture));
            col.SetAttributeValue("max", newMax.ToString(CultureInfo.InvariantCulture));
        }

        if (!cols.HasElements) cols.Remove();
    }

    private static void ShiftColumnsMetadataOnDelete(XElement wsRoot, int delStart, long delEnd, int count)
    {
        XElement? cols = wsRoot.Element(S + "cols");
        if (cols is null) return;
        foreach (XElement col in cols.Elements(S + "col").ToList())
        {
            int min = ParseIntAttr(col, "min", 0);
            int max = ParseIntAttr(col, "max", 0);
            if (max < delStart || min < 1) continue;
            if (min >= delStart && max <= delEnd) { col.Remove(); continue; }
            int newMin = min < delStart ? min : (min <= delEnd ? delStart : min - count);
            int newMax = max <= delEnd ? delStart - 1 : max - count;
            if (newMax < newMin) { col.Remove(); continue; }
            col.SetAttributeValue("min", newMin.ToString(CultureInfo.InvariantCulture));
            col.SetAttributeValue("max", newMax.ToString(CultureInfo.InvariantCulture));
        }

        if (!cols.HasElements) cols.Remove();
    }
}
