using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

/// <summary>
/// Non-destructive loader and editor for existing SpreadsheetML (<c>.xlsx</c>) templates.
/// Preserves existing styles, formulas, charts, drawings, pivot tables, and untouched OPC parts.
/// </summary>
public sealed partial class WorkbookTemplateEditor
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string MainPartPath = "xl/workbook.xml";
    private const string SharedStringsPartPath = "xl/sharedStrings.xml";
    private const string RelSharedStrings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings";
    private const string SharedStringsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";

    private static readonly string[] WorkbookChildOrder =
    {
        "fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets",
        "functionGroups", "externalReferences", "definedNames", "calcPr", "oleSize",
        "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing",
        "fileRecoveryPr", "webPublishObjects", "extLst"
    };

    private static readonly string[] WorksheetChildOrder =
    {
        "sheetPr", "dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData", "sheetCalcPr",
        "sheetProtection", "protectedRanges", "scenarios", "autoFilter", "sortState", "dataConsolidate",
        "customSheetViews", "mergeCells", "phoneticPr", "conditionalFormatting", "dataValidations",
        "hyperlinks", "printOptions", "pageMargins", "pageSetup", "headerFooter", "rowBreaks",
        "colBreaks", "customProperties", "cellWatches", "ignoredErrors", "smartTags", "drawing",
        "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls",
        "webPublishItems", "tableParts", "extLst"
    };

    private readonly TemplatePackage _package;

    /// <summary>
    /// Gets or sets whether formulas are automatically evaluated and cached when serializing or saving the workbook.
    /// Defaults to <see langword="true"/>; set to <see langword="false"/> to preserve existing cached values untouched.
    /// </summary>
    public bool RecalculateFormulasOnSave { get; set; } = true;

    internal WorkbookTemplateEditor(TemplatePackage package)
    {
        _package = package;
    }

    /// <summary>Configures whether formulas are automatically evaluated when saving and returns this editor for chaining.</summary>
    public WorkbookTemplateEditor SetRecalculateFormulasOnSave(bool enabled)
    {
        RecalculateFormulasOnSave = enabled;
        return this;
    }

    internal void InvalidateCalcChain() => ExcelFormulaXmlCompatibility.RemoveCalcChain(_package);

    /// <summary>Gets or configures sheet names.</summary>
    public IReadOnlyList<string> SheetNames
    {
        get
        {
            XDocument wb = _package.GetRequiredXml(MainPartPath);
            var names = new List<string>();
            foreach (XElement sheet in wb.Descendants(S + "sheet"))
            {
                string? name = (string?)sheet.Attribute("name");
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }
    }

    /// <summary>Performs the open operation.</summary>
    public static WorkbookTemplateEditor Open(string path) =>
        new(TemplatePackage.Open(path, MainPartPath));

    /// <summary>Performs the open operation.</summary>
    public static WorkbookTemplateEditor Open(byte[] bytes) =>
        new(TemplatePackage.Open(bytes, MainPartPath));

    /// <summary>Performs the open operation.</summary>
    public static WorkbookTemplateEditor Open(Stream stream) =>
        new(TemplatePackage.Open(stream, MainPartPath));

    /// <summary>Performs the replace text operation.</summary>
    public WorkbookTemplateEditor ReplaceText(string placeholder, string replacement)
    {
        ArgumentException.ThrowIfNullOrEmpty(placeholder);

        if (_package.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? sstDoc))
        {
            foreach (XElement si in sstDoc.Descendants(S + "si"))
            {
                TemplateXmlHelpers.ReplaceTextAcrossRuns(si, S + "r", S + "t", placeholder, replacement);
            }
        }

        string safeReplacement = OoxmlXmlSecurity.StripInvalidXmlChars(replacement);
        foreach (XDocument wsDoc in GetWorksheetDocuments())
        {
            foreach (XElement c in wsDoc.Descendants(S + "c"))
            {
                string? cellType = (string?)c.Attribute("t");
                if (string.Equals(cellType, "inlineStr", StringComparison.Ordinal))
                {
                    XElement? isElem = c.Element(S + "is");
                    if (isElem is not null)
                    {
                        TemplateXmlHelpers.ReplaceTextAcrossRuns(isElem, S + "r", S + "t", placeholder, replacement);
                    }
                }
                else if (string.Equals(cellType, "str", StringComparison.Ordinal) &&
                         c.Element(S + "f") is null &&
                         c.Element(S + "v") is { } vElem &&
                         !string.IsNullOrEmpty(vElem.Value))
                {
                    string updated = vElem.Value.Replace(placeholder, safeReplacement, StringComparison.Ordinal);
                    if (!string.Equals(updated, vElem.Value, StringComparison.Ordinal))
                    {
                        vElem.Value = updated;
                    }
                }
            }
        }

        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the replace all operation.</summary>
    public WorkbookTemplateEditor ReplaceAll(IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
        {
            return this;
        }

        if (_package.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? sstDoc))
        {
            foreach (XElement si in sstDoc.Descendants(S + "si"))
            {
                TemplateXmlHelpers.ReplaceAllAcrossRuns(si, S + "r", S + "t", replacements);
            }
        }

        foreach (XDocument wsDoc in GetWorksheetDocuments())
        {
            foreach (XElement c in wsDoc.Descendants(S + "c"))
            {
                string? cellType = (string?)c.Attribute("t");
                if (string.Equals(cellType, "inlineStr", StringComparison.Ordinal))
                {
                    XElement? isElem = c.Element(S + "is");
                    if (isElem is not null)
                    {
                        TemplateXmlHelpers.ReplaceAllAcrossRuns(isElem, S + "r", S + "t", replacements);
                    }
                }
                else if (string.Equals(cellType, "str", StringComparison.Ordinal) &&
                         c.Element(S + "f") is null &&
                         c.Element(S + "v") is { } vElem &&
                         !string.IsNullOrEmpty(vElem.Value))
                {
                    string current = vElem.Value;
                    foreach (KeyValuePair<string, string> kvp in replacements)
                    {
                        if (string.IsNullOrEmpty(kvp.Key)) continue;
                        current = current.Replace(
                            kvp.Key,
                            OoxmlXmlSecurity.StripInvalidXmlChars(kvp.Value ?? string.Empty),
                            StringComparison.Ordinal);
                    }
                    if (!string.Equals(current, vElem.Value, StringComparison.Ordinal))
                    {
                        vElem.Value = current;
                    }
                }
            }
        }

        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the set cell value operation.</summary>
    public WorkbookTemplateEditor SetCellValue(string sheetName, string cellRef, object? value)
    {
        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        (int row1Based, int col1Based) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        XElement cell = GetOrCreateCell(wsDoc, row1Based, col1Based);

        MaterializeSharedFormulaSlavesIfMaster(wsDoc, cell);
        WriteCellValue(cell, value);
        UpdateWorksheetDimension(wsDoc.Root!, row1Based, col1Based);
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the set cell formula operation.</summary>
    public WorkbookTemplateEditor SetCellFormula(string sheetName, string cellRef, string formula)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formula);
        string cleaned = formula.Trim();
        if (cleaned.StartsWith('='))
        {
            cleaned = cleaned[1..].TrimStart();
        }

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException("Formula cannot be empty.", nameof(formula));
        }

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        (int row1Based, int col1Based) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        XElement cell = GetOrCreateCell(wsDoc, row1Based, col1Based);

        MaterializeSharedFormulaSlavesIfMaster(wsDoc, cell);
        ClearCellContent(cell);
        cell.Attribute("t")?.Remove();

        string safeCleaned = OoxmlXmlSecurity.StripInvalidXmlChars(cleaned);
        string xmlFormula = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(safeCleaned);
        cell.Add(new XElement(S + "f", xmlFormula));

        if (ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(safeCleaned))
        {
            int cm = ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(_package);
            cell.SetAttributeValue("cm", cm.ToString(CultureInfo.InvariantCulture));
        }

        UpdateWorksheetDimension(wsDoc.Root!, row1Based, col1Based);
        SetFullCalcOnLoad(true);
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the append rows operation.</summary>
    public WorkbookTemplateEditor AppendRows(string sheetName, IEnumerable<IEnumerable<object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement sheetData = GetOrCreateSheetData(wsRoot);

        int maxRow = 0;
        XElement? lastRow = null;
        foreach (XElement rowElem in sheetData.Elements(S + "row"))
        {
            if (int.TryParse((string?)rowElem.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal) &&
                rVal >= maxRow)
            {
                maxRow = rVal;
                lastRow = rowElem;
            }
        }

        var inheritedStyles = new Dictionary<int, string>();
        if (lastRow is not null)
        {
            foreach (XElement c in lastRow.Elements(S + "c"))
            {
                string? refStr = (string?)c.Attribute("r");
                string? styleAttr = (string?)c.Attribute("s");
                if (!string.IsNullOrEmpty(refStr) && !string.IsNullOrEmpty(styleAttr))
                {
                    (_, int colIdx) = SpreadsheetReferenceHelper.ParseCellRef(refStr);
                    inheritedStyles[colIdx] = styleAttr;
                }
            }
        }

        int currentRow = maxRow;
        int maxColTouched = 1;
        bool addedAny = false;

        foreach (IEnumerable<object?> rowValues in rows)
        {
            currentRow++;
            addedAny = true;
            var rowElem = new XElement(S + "row", new XAttribute("r", currentRow.ToString(CultureInfo.InvariantCulture)));
            sheetData.Add(rowElem);

            int col1Based = 0;
            if (rowValues is not null)
            {
                foreach (object? val in rowValues)
                {
                    col1Based++;
                    if (col1Based > maxColTouched)
                    {
                        maxColTouched = col1Based;
                    }

                    string cellRef = SpreadsheetReferenceHelper.ToCellRef(currentRow, col1Based);
                    var cell = new XElement(S + "c", new XAttribute("r", cellRef));
                    if (inheritedStyles.TryGetValue(col1Based, out string? styleIdx))
                    {
                        cell.Add(new XAttribute("s", styleIdx));
                    }

                    WriteCellValue(cell, val);
                    rowElem.Add(cell);
                }
            }
        }

        if (addedAny)
        {
            UpdateWorksheetDimension(wsRoot, currentRow, maxColTouched);
            InvalidateCalcChain();
        }

        return this;
    }

    /// <summary>Performs the set full calc on load operation.</summary>
    public WorkbookTemplateEditor SetFullCalcOnLoad(bool enabled = true)
    {
        XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root
            ?? throw new InvalidDataException("xl/workbook.xml is missing root element.");

        XElement? calcPr = wbRoot.Element(S + "calcPr");
        string flag = enabled ? "1" : "0";
        if (calcPr is null)
        {
            calcPr = new XElement(S + "calcPr",
                new XAttribute("calcId", "191029"),
                new XAttribute("fullCalcOnLoad", flag));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, calcPr, WorkbookChildOrder);
        }
        else
        {
            calcPr.SetAttributeValue("fullCalcOnLoad", flag);
        }

        return this;
    }

    /// <summary>Performs the to bytes operation.</summary>
    public byte[] ToBytes() => BuildEvaluatedPackageBytes(overrideMainContentType: null);

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string mainContentType = string.Equals(Path.GetExtension(path), ".xltx", StringComparison.OrdinalIgnoreCase)
            ? OoxmlThemeApplierShared.XltxMainContentType
            : OoxmlThemeApplierShared.XlsxMainContentType;
        byte[] bytes = BuildEvaluatedPackageBytes(mainContentType);
        OoxmlThemeApplierShared.WriteBinaryFile(path, bytes);
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    internal byte[] BuildEvaluatedPackageBytes(string? overrideMainContentType)
    {
        bool hasFormulas = HasAnyFormulaInPackage();
        bool shouldRecalculate = hasFormulas && RecalculateFormulasOnSave;
        if (shouldRecalculate)
        {
            SetFullCalcOnLoad(true);
        }

        byte[] rawBytes = overrideMainContentType is null
            ? _package.ToBytes()
            : OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, overrideMainContentType);

        return shouldRecalculate
            ? SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(rawBytes)
            : rawBytes;
    }

    private bool HasAnyFormulaInPackage()
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                kvp.Value.Descendants().Any(e => e.Name.LocalName == "f"))
            {
                return true;
            }
        }

        if (_package.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? wbRels) &&
            wbRels.Root is not null)
        {
            foreach (XElement rel in wbRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(type) &&
                    type.EndsWith("/worksheet", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(target))
                {
                    string partPath = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                    if (_package.XmlParts.TryGetValue(partPath, out XDocument? wsDoc) &&
                        wsDoc.Descendants().Any(e => e.Name.LocalName == "f"))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private IEnumerable<XDocument> GetWorksheetDocuments()
    {
        var yieldedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_package.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? wbRels) &&
            wbRels.Root is not null)
        {
            foreach (XElement rel in wbRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                    continue;
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(type) &&
                    type.EndsWith("/worksheet", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(target))
                {
                    string partPath = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                    if (_package.XmlParts.TryGetValue(partPath, out XDocument? wsDoc) && yieldedPaths.Add(partPath))
                    {
                        yield return wsDoc;
                    }
                }
            }
        }

        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                yieldedPaths.Add(kvp.Key))
            {
                yield return kvp.Value;
            }
        }
    }

    private XDocument ResolveWorksheetDocument(string sheetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sheetName);
        XDocument wb = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wb.Descendants(S + "sheet").ToList();

        XElement? match = sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), sheetName, StringComparison.Ordinal))
            ?? sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), sheetName, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
        }

        string? relId = (string?)match.Attribute(R + "id");
        if (string.IsNullOrEmpty(relId))
        {
            throw new InvalidDataException($"Worksheet '{sheetName}' is missing r:id attribute.");
        }

        XDocument wbRels = _package.GetRequiredXml(TemplatePackage.BuildRelsPath(MainPartPath));
        XElement? rel = wbRels.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal));
        string? target = (string?)rel?.Attribute("Target");
        if (string.IsNullOrEmpty(target))
        {
            throw new InvalidDataException($"Worksheet relationship '{relId}' was not found.");
        }

        string sheetPart = OoxmlPackageValidator.ResolveTargetPath("xl", target);
        return _package.GetRequiredXml(sheetPart);
    }

    private XElement GetOrCreateSheetData(XElement wsRoot)
    {
        XElement? sheetData = wsRoot.Element(S + "sheetData");
        if (sheetData is null)
        {
            sheetData = new XElement(S + "sheetData");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, sheetData, WorksheetChildOrder);
        }

        return sheetData;
    }

    private XElement GetOrCreateCell(XDocument wsDoc, int row1Based, int col1Based)
    {
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement sheetData = GetOrCreateSheetData(wsRoot);

        XElement? targetRow = null;
        XElement? insertRowBefore = null;
        foreach (XElement row in sheetData.Elements(S + "row"))
        {
            if (int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal))
            {
                if (rVal == row1Based)
                {
                    targetRow = row;
                    break;
                }

                if (rVal > row1Based)
                {
                    insertRowBefore = row;
                    break;
                }
            }
        }

        if (targetRow is null)
        {
            targetRow = new XElement(S + "row", new XAttribute("r", row1Based.ToString(CultureInfo.InvariantCulture)));
            if (insertRowBefore is not null)
            {
                insertRowBefore.AddBeforeSelf(targetRow);
            }
            else
            {
                sheetData.Add(targetRow);
            }
        }

        string canonicalRef = SpreadsheetReferenceHelper.ToCellRef(row1Based, col1Based);
        XElement? targetCell = null;
        XElement? insertCellBefore = null;
        foreach (XElement c in targetRow.Elements(S + "c"))
        {
            string? rAttr = (string?)c.Attribute("r");
            if (string.IsNullOrEmpty(rAttr))
            {
                continue;
            }

            (_, int cCol) = SpreadsheetReferenceHelper.ParseCellRef(rAttr);
            if (cCol == col1Based)
            {
                targetCell = c;
                break;
            }

            if (cCol > col1Based)
            {
                insertCellBefore = c;
                break;
            }
        }

        if (targetCell is null)
        {
            targetCell = new XElement(S + "c", new XAttribute("r", canonicalRef));
            if (insertCellBefore is not null)
            {
                insertCellBefore.AddBeforeSelf(targetCell);
            }
            else
            {
                targetRow.Add(targetCell);
            }
        }
        else
        {
            targetCell.SetAttributeValue("r", canonicalRef);
        }

        return targetCell;
    }

    private void WriteCellValue(XElement cell, object? value)
    {
        ClearCellContent(cell);
        cell.Attribute("t")?.Remove();

        switch (value)
        {
            case null:
                return;
            case bool b:
                cell.SetAttributeValue("t", "b");
                cell.Add(new XElement(S + "v", b ? "1" : "0"));
                return;
            case byte or sbyte or short or ushort or int or uint or long or ulong:
                cell.Add(new XElement(S + "v", Convert.ToString(value, CultureInfo.InvariantCulture)));
                return;
            case decimal dec:
                cell.Add(new XElement(S + "v", dec.ToString(CultureInfo.InvariantCulture)));
                return;
            case float f:
                if (float.IsFinite(f))
                {
                    cell.Add(new XElement(S + "v", ((double)f).ToString("G17", CultureInfo.InvariantCulture)));
                    return;
                }
                break;
            case double d:
                if (double.IsFinite(d))
                {
                    cell.Add(new XElement(S + "v", d.ToString("G17", CultureInfo.InvariantCulture)));
                    return;
                }
                break;
            case DateTime dt:
                cell.Add(new XElement(S + "v", ToExcelSerialDate(dt).ToString("G17", CultureInfo.InvariantCulture)));
                EnsureCellHasDateNumberFormat(cell);
                return;
            case DateTimeOffset dto:
                cell.Add(new XElement(S + "v", ToExcelSerialDate(dto.UtcDateTime).ToString("G17", CultureInfo.InvariantCulture)));
                EnsureCellHasDateNumberFormat(cell);
                return;
            case DateOnly dOnly:
                cell.Add(new XElement(S + "v", ToExcelSerialDate(dOnly.ToDateTime(TimeOnly.MinValue)).ToString("G17", CultureInfo.InvariantCulture)));
                EnsureCellHasDateNumberFormat(cell);
                return;
        }

        string str = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        int sstIdx = GetOrAddSharedString(str);
        cell.SetAttributeValue("t", "s");
        cell.Add(new XElement(S + "v", sstIdx.ToString(CultureInfo.InvariantCulture)));
    }

    private bool IsDate1904Workbook()
    {
        string? attr = (string?)_package.GetRequiredXml(MainPartPath).Root?.Element(S + "workbookPr")?.Attribute("date1904");
        return string.Equals(attr, "1", StringComparison.Ordinal) ||
               string.Equals(attr, "true", StringComparison.OrdinalIgnoreCase);
    }

    private double ToExcelSerialDate(DateTime dt) =>
        ExcelDateHelper.ToExcelSerial(dt, IsDate1904Workbook());

    private static void ClearCellContent(XElement cell)
    {
        cell.Element(S + "f")?.Remove();
        cell.Element(S + "v")?.Remove();
        cell.Element(S + "is")?.Remove();
        cell.Attribute("cm")?.Remove();
        cell.Attribute("vm")?.Remove();
    }

    private int GetOrAddSharedString(string text)
    {
        XDocument sstDoc = GetOrCreateSharedStringsDoc();
        XElement sst = sstDoc.Root!;
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);

        List<XElement> items = sst.Elements(S + "si").ToList();
        int existingIdx = -1;
        for (int i = 0; i < items.Count; i++)
        {
            List<XElement> children = items[i].Elements().ToList();
            if (children.Count == 1 && children[0].Name == S + "t" &&
                string.Equals(children[0].Value, clean, StringComparison.Ordinal))
            {
                existingIdx = i;
                break;
            }
        }

        long currentCount = 0;
        if (long.TryParse((string?)sst.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedCount))
        {
            currentCount = parsedCount;
        }

        if (existingIdx >= 0)
        {
            long newCount = Math.Max(currentCount + 1, items.Count);
            sst.SetAttributeValue("count", newCount.ToString(CultureInfo.InvariantCulture));
            sst.SetAttributeValue("uniqueCount", items.Count.ToString(CultureInfo.InvariantCulture));
            return existingIdx;
        }

        var t = new XElement(S + "t");
        TemplateXmlHelpers.SetTextPreservingWhitespace(t, clean);
        sst.Add(new XElement(S + "si", t));

        int newUniqueCount = items.Count + 1;
        long updatedCount = Math.Max(currentCount + 1, newUniqueCount);
        sst.SetAttributeValue("count", updatedCount.ToString(CultureInfo.InvariantCulture));
        sst.SetAttributeValue("uniqueCount", newUniqueCount.ToString(CultureInfo.InvariantCulture));
        return newUniqueCount - 1;
    }

    private XDocument GetOrCreateSharedStringsDoc()
    {
        if (_package.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? existing))
        {
            return existing;
        }

        var sstDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(S + "sst",
                new XAttribute("count", "0"),
                new XAttribute("uniqueCount", "0")));
        _package.XmlParts[SharedStringsPartPath] = sstDoc;
        _package.SetOverrideContentType(SharedStringsPartPath, SharedStringsContentType);

        XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
        bool hasRel = wbRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), RelSharedStrings, StringComparison.Ordinal));
        if (!hasRel)
        {
            _package.AddRelationship(MainPartPath, RelSharedStrings, "sharedStrings.xml");
        }

        return sstDoc;
    }
}
