using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static class PivotTableXmlWriter
{
    private const string RelPivotTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotTable";
    private const string RelPivotCacheDef = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition";
    private const string RelPivotCacheRecords = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords";

    private const string CtPivotTable = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml";
    private const string CtPivotCacheDef = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml";
    private const string CtPivotCacheRecords = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml";

    public static (int CacheId, string CacheRelId) EmitPivotTable(
        PivotTableBuilder pivot,
        WorkbookBuilder workbook,
        string targetSheetPart,
        int pivotNumber,
        OpcPackageWriter pkg,
        SpreadsheetStylesRegistry styles,
        XNamespace s,
        XNamespace r,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas = null)
    {
        if (string.IsNullOrWhiteSpace(pivot.SourceSheetName) || string.IsNullOrWhiteSpace(pivot.SourceRangeRef))
        {
            throw new InvalidOperationException($"PivotTable '{pivot.PivotName}' must specify SourceSheet(sheetName, range).");
        }

        WorksheetBuilder? sourceSheet = FindSheet(workbook, pivot.SourceSheetName!);
        if (sourceSheet is null)
        {
            throw new InvalidOperationException($"PivotTable '{pivot.PivotName}' references missing source sheet '{pivot.SourceSheetName}'.");
        }

        (int r1, int c1, int r2, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(pivot.SourceRangeRef!);
        int dbFieldCount = c2 - c1 + 1;
        int recordCount = Math.Max(0, r2 - r1);

        var headers = new List<string>(dbFieldCount + pivot.CalculatedFields.Count);
        var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int c = c1; c <= c2; c++)
        {
            int idx = c - c1;
            string header = SpreadsheetAnalyticsXmlWriter.ExtractCellHeaderText(sourceSheet, r1, c, idx + 1);
            headers.Add(header);
            headerIndex.TryAdd(header, idx);
        }

        var calcFieldIndices = new List<(int FieldIdx, PivotCalculatedFieldModel Model)>(pivot.CalculatedFields.Count);
        foreach (PivotCalculatedFieldModel cf in pivot.CalculatedFields)
        {
            int idx = headers.Count;
            headers.Add(cf.Name);
            headerIndex[cf.Name] = idx;
            calcFieldIndices.Add((idx, cf));
        }

        List<int> rowIndices = ResolveFieldIndices(pivot.RowFields, headerIndex, pivot.PivotName);
        List<int> colIndices = ResolveFieldIndices(pivot.ColumnFields, headerIndex, pivot.PivotName);
        List<int> filterIndices = ResolveFieldIndices(pivot.FilterFields, headerIndex, pivot.PivotName);
        var valueFields = new List<(int FieldIdx, PivotValueFieldModel Model)>(pivot.ValueFields.Count + calcFieldIndices.Count);
        foreach (PivotValueFieldModel vf in pivot.ValueFields)
        {
            if (!headerIndex.TryGetValue(vf.ColumnHeader, out int fIdx))
            {
                throw new InvalidOperationException($"PivotTable '{pivot.PivotName}' references unknown value field '{vf.ColumnHeader}'.");
            }
            valueFields.Add((fIdx, vf));
        }

        foreach ((int cfIdx, PivotCalculatedFieldModel cf) in calcFieldIndices)
        {
            if (!cf.AddToValues) continue;
            bool alreadyAdded = false;
            for (int v = 0; v < valueFields.Count; v++)
            {
                if (valueFields[v].FieldIdx == cfIdx) { alreadyAdded = true; break; }
            }
            if (!alreadyAdded)
            {
                valueFields.Add((cfIdx, new PivotValueFieldModel(
                    cf.Name,
                    PivotAggregation.Sum,
                    cf.CustomValueName ?? $"Sum of {cf.Name}",
                    cf.NumberFormat)));
            }
        }

        var axisFieldSet = new HashSet<int>(rowIndices);
        axisFieldSet.UnionWith(colIndices);
        axisFieldSet.UnionWith(filterIndices);

        bool isDate1904 = workbook.UseDate1904System;
        var fieldColumns = new List<CacheFieldData>(dbFieldCount);
        for (int f = 0; f < dbFieldCount; f++)
        {
            fieldColumns.Add(AnalyzeColumn(sourceSheet, r1 + 1, r2, c1 + f, headers[f], axisFieldSet.Contains(f), isDate1904, evaluatedFormulas));
        }

        int cacheId = pivotNumber;
        string cacheDefPart = $"xl/pivotCache/pivotCacheDefinition{pivotNumber}.xml";
        string cacheRecPart = $"xl/pivotCache/pivotCacheRecords{pivotNumber}.xml";
        string pivotPart = $"xl/pivotTables/pivotTable{pivotNumber}.xml";

        string recordsRid = pkg.AddRelationship(cacheDefPart, RelPivotCacheRecords, $"pivotCacheRecords{pivotNumber}.xml");
        XDocument cacheDefDoc = BuildCacheDefinitionXml(
            pivot, sourceSheet.Name, fieldColumns, calcFieldIndices, recordCount, recordsRid, styles, s, r);
        pkg.AddXmlPart(cacheDefPart, cacheDefDoc, CtPivotCacheDef);

        XDocument cacheRecDoc = BuildCacheRecordsXml(sourceSheet, r1 + 1, r2, c1, fieldColumns, recordCount, s, r, isDate1904, evaluatedFormulas);
        pkg.AddXmlPart(cacheRecPart, cacheRecDoc, CtPivotCacheRecords);

        XDocument pivotDoc = BuildPivotTableXml(
            pivot, cacheId, headers, headerIndex, fieldColumns, calcFieldIndices,
            rowIndices, colIndices, filterIndices, valueFields, styles, s, r);
        pkg.AddXmlPart(pivotPart, pivotDoc, CtPivotTable);

        pkg.AddRelationship(pivotPart, RelPivotCacheDef, $"../pivotCache/pivotCacheDefinition{pivotNumber}.xml");
        pkg.AddRelationship(targetSheetPart, RelPivotTable, $"../pivotTables/pivotTable{pivotNumber}.xml");
        string cacheRelId = pkg.AddRelationship("xl/workbook.xml", RelPivotCacheDef, $"pivotCache/pivotCacheDefinition{pivotNumber}.xml");

        return (cacheId, cacheRelId);
    }

    private static WorksheetBuilder? FindSheet(WorkbookBuilder workbook, string name)
    {
        foreach (WorksheetBuilder ws in workbook.Sheets)
        {
            if (string.Equals(ws.Name, name, StringComparison.OrdinalIgnoreCase)) return ws;
        }
        return null;
    }

    private static List<int> ResolveFieldIndices(
        IReadOnlyList<string> fieldNames, Dictionary<string, int> headerIndex, string pivotName)
    {
        var result = new List<int>(fieldNames.Count);
        foreach (string name in fieldNames)
        {
            if (!headerIndex.TryGetValue(name, out int idx))
                throw new InvalidOperationException($"PivotTable '{pivotName}' references unknown field '{name}'.");
            result.Add(idx);
        }
        return result;
    }

    private static CacheFieldData AnalyzeColumn(
        WorksheetBuilder sourceSheet,
        int firstDataRow,
        int lastDataRow,
        int col,
        string header,
        bool isAxisField,
        bool isDate1904,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas)
    {
        bool hasString = false;
        bool hasNumber = false;
        bool hasBool = false;
        bool hasBlank = false;
        double minVal = double.PositiveInfinity;
        double maxVal = double.NegativeInfinity;

        var rawItems = new List<(CellKind Kind, string Str, double Num, bool Bool)>();
        var distinctKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        var sharedItems = new List<SharedItemValue>();

        for (int r = firstDataRow; r <= lastDataRow; r++)
        {
            if (!sourceSheet.Cells.TryGetValue((r, col), out SpreadsheetCellBuilder? cell) ||
                cell.ValueKind == SpreadsheetCellValueKind.Empty)
            {
                hasBlank = true;
                rawItems.Add((CellKind.Blank, string.Empty, 0, false));
                continue;
            }

            (CellKind kind, string str, double num, bool b) = ResolveCacheCellValue(sourceSheet.Name, r, col, cell, isDate1904, evaluatedFormulas);
            switch (kind)
            {
                case CellKind.Number:
                    hasNumber = true;
                    if (num < minVal) minVal = num;
                    if (num > maxVal) maxVal = num;
                    rawItems.Add((CellKind.Number, string.Empty, num, false));
                    break;
                case CellKind.Bool:
                    hasBool = true;
                    rawItems.Add((CellKind.Bool, string.Empty, 0, b));
                    break;
                case CellKind.String:
                    hasString = true;
                    rawItems.Add((CellKind.String, str, 0, false));
                    break;
                default:
                    hasBlank = true;
                    rawItems.Add((CellKind.Blank, string.Empty, 0, false));
                    break;
            }
        }

        bool pureNumeric = hasNumber && !hasString && !hasBool;
        bool pureBool = hasBool && !hasString && !hasNumber;
        bool useSharedItems = hasString || isAxisField;

        if (useSharedItems)
        {
            foreach (var item in rawItems)
            {
                if (item.Kind == CellKind.Blank) continue;

                if (pureNumeric && item.Kind == CellKind.Number)
                {
                    string numKey = "n:" + item.Num.ToString("G17", CultureInfo.InvariantCulture);
                    if (!distinctKeys.ContainsKey(numKey))
                    {
                        distinctKeys[numKey] = sharedItems.Count;
                        sharedItems.Add(new SharedItemValue(CellKind.Number, string.Empty, item.Num, false));
                    }
                }
                else if (pureBool && item.Kind == CellKind.Bool)
                {
                    string bKey = item.Bool ? "b:1" : "b:0";
                    if (!distinctKeys.ContainsKey(bKey))
                    {
                        distinctKeys[bKey] = sharedItems.Count;
                        sharedItems.Add(new SharedItemValue(CellKind.Bool, string.Empty, 0, item.Bool));
                    }
                }
                else
                {
                    string sVal = item.Kind switch
                    {
                        CellKind.String => item.Str,
                        CellKind.Number => item.Num.ToString("G17", CultureInfo.InvariantCulture),
                        CellKind.Bool => item.Bool ? "TRUE" : "FALSE",
                        _ => string.Empty
                    };
                    string sKey = "s:" + sVal;
                    if (!distinctKeys.ContainsKey(sKey))
                    {
                        distinctKeys[sKey] = sharedItems.Count;
                        sharedItems.Add(new SharedItemValue(CellKind.String, sVal, 0, false));
                    }
                }
            }
        }

        return new CacheFieldData(
            header,
            pureNumeric,
            pureBool,
            hasString,
            hasNumber,
            hasBlank,
            useSharedItems,
            hasNumber ? minVal : 0,
            hasNumber ? maxVal : 0,
            sharedItems,
            distinctKeys);
    }

    private static XDocument BuildCacheDefinitionXml(
        PivotTableBuilder pivot,
        string resolvedSourceSheetName,
        List<CacheFieldData> fields,
        List<(int FieldIdx, PivotCalculatedFieldModel Model)> calculatedFields,
        int recordCount,
        string recordsRid,
        SpreadsheetStylesRegistry styles,
        XNamespace s,
        XNamespace r)
    {
        int totalFieldCount = fields.Count + calculatedFields.Count;
        var cacheFields = new XElement(s + "cacheFields",
            new XAttribute("count", totalFieldCount.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < fields.Count; i++)
        {
            CacheFieldData f = fields[i];
            var shared = new XElement(s + "sharedItems");
            if (f.HasBlank) shared.Add(new XAttribute("containsBlank", "1"));

            if (f.PureNumeric)
            {
                shared.Add(new XAttribute("containsSemiMixedTypes", "0"));
                shared.Add(new XAttribute("containsString", "0"));
                shared.Add(new XAttribute("containsNumber", "1"));
                shared.Add(new XAttribute("minValue", f.MinValue.ToString("G17", CultureInfo.InvariantCulture)));
                shared.Add(new XAttribute("maxValue", f.MaxValue.ToString("G17", CultureInfo.InvariantCulture)));
            }
            else if (f.PureBool || (!f.HasString && f.HasBlank))
            {
                shared.Add(new XAttribute("containsSemiMixedTypes", "0"));
                shared.Add(new XAttribute("containsString", "0"));
            }

            if (f.UseSharedItems && f.SharedItems.Count > 0)
            {
                shared.Add(new XAttribute("count", f.SharedItems.Count.ToString(CultureInfo.InvariantCulture)));
                foreach (SharedItemValue si in f.SharedItems)
                {
                    shared.Add(si.Kind switch
                    {
                        CellKind.Number => new XElement(s + "n", new XAttribute("v", si.Num.ToString("G17", CultureInfo.InvariantCulture))),
                        CellKind.Bool => new XElement(s + "b", new XAttribute("v", si.Bool ? "1" : "0")),
                        _ => new XElement(s + "s", new XAttribute("v", si.Str))
                    });
                }
            }

            var cfEl = new XElement(s + "cacheField",
                new XAttribute("name", f.Name),
                new XAttribute("numFmtId", "0"),
                shared);

            if (pivot.FieldOptions.TryGetValue(f.Name, out PivotFieldOptions? fOpt) && fOpt.GroupBy.HasValue)
            {
                cfEl.Add(BuildFieldGroupElement(i, fOpt, s));
            }

            cacheFields.Add(cfEl);
        }

        foreach ((int _, PivotCalculatedFieldModel cf) in calculatedFields)
        {
            int numFmtId = string.IsNullOrWhiteSpace(cf.NumberFormat)
                ? 0
                : styles.ResolveNumFmtId(cf.NumberFormat);
            cacheFields.Add(new XElement(s + "cacheField",
                new XAttribute("name", cf.Name),
                new XAttribute("numFmtId", numFmtId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("formula", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(cf.Formula)),
                new XAttribute("databaseField", "0")));
        }

        var root = new XElement(s + "pivotCacheDefinition",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            new XAttribute(r + "id", recordsRid),
            new XAttribute("refreshOnLoad", "1"),
            new XAttribute("refreshedVersion", "6"),
            new XAttribute("minRefreshableVersion", "3"),
            new XAttribute("createdVersion", "6"),
            new XAttribute("recordCount", recordCount.ToString(CultureInfo.InvariantCulture)),
            new XElement(s + "cacheSource",
                new XAttribute("type", "worksheet"),
                new XElement(s + "worksheetSource",
                    new XAttribute("ref", pivot.SourceRangeRef!),
                    new XAttribute("sheet", resolvedSourceSheetName))),
            cacheFields);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement BuildFieldGroupElement(int baseFieldIndex, PivotFieldOptions opts, XNamespace s)
    {
        PivotFieldGroupBy groupBy = opts.GroupBy!.Value;
        var rangePr = new XElement(s + "rangePr",
            new XAttribute("groupBy", MapGroupBy(groupBy)));

        if (groupBy == PivotFieldGroupBy.Range)
        {
            if (opts.GroupStartNum.HasValue && double.IsFinite(opts.GroupStartNum.Value))
            {
                rangePr.Add(new XAttribute("autoStart", "0"));
                rangePr.Add(new XAttribute("startNum", opts.GroupStartNum.Value.ToString("G17", CultureInfo.InvariantCulture)));
            }
            if (opts.GroupEndNum.HasValue && double.IsFinite(opts.GroupEndNum.Value))
            {
                rangePr.Add(new XAttribute("autoEnd", "0"));
                rangePr.Add(new XAttribute("endNum", opts.GroupEndNum.Value.ToString("G17", CultureInfo.InvariantCulture)));
            }
        }
        else
        {
            if (opts.GroupStartDate.HasValue)
            {
                rangePr.Add(new XAttribute("autoStart", "0"));
                rangePr.Add(new XAttribute("startDate", opts.GroupStartDate.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
            }
            if (opts.GroupEndDate.HasValue)
            {
                rangePr.Add(new XAttribute("autoEnd", "0"));
                rangePr.Add(new XAttribute("endDate", opts.GroupEndDate.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
            }
        }

        if (opts.GroupInterval.HasValue && double.IsFinite(opts.GroupInterval.Value) && opts.GroupInterval.Value > 0.0)
        {
            rangePr.Add(new XAttribute("groupInterval", opts.GroupInterval.Value.ToString("G17", CultureInfo.InvariantCulture)));
        }

        return new XElement(s + "fieldGroup",
            new XAttribute("base", baseFieldIndex.ToString(CultureInfo.InvariantCulture)),
            rangePr);
    }

    private static XDocument BuildCacheRecordsXml(
        WorksheetBuilder sourceSheet,
        int firstDataRow,
        int lastDataRow,
        int firstCol,
        List<CacheFieldData> fields,
        int recordCount,
        XNamespace s,
        XNamespace r,
        bool isDate1904,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas)
    {
        var root = new XElement(s + "pivotCacheRecords",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            new XAttribute("count", recordCount.ToString(CultureInfo.InvariantCulture)));

        for (int row = firstDataRow; row <= lastDataRow; row++)
        {
            var rEl = new XElement(s + "r");
            for (int f = 0; f < fields.Count; f++)
            {
                CacheFieldData field = fields[f];
                int col = firstCol + f;
                if (!sourceSheet.Cells.TryGetValue((row, col), out SpreadsheetCellBuilder? cell) ||
                    cell.ValueKind == SpreadsheetCellValueKind.Empty)
                {
                    rEl.Add(new XElement(s + "m"));
                    continue;
                }

                (CellKind kind, string str, double num, bool b) = ResolveCacheCellValue(sourceSheet.Name, row, col, cell, isDate1904, evaluatedFormulas);
                if (kind == CellKind.Blank)
                {
                    rEl.Add(new XElement(s + "m"));
                    continue;
                }

                if (field.UseSharedItems && field.SharedItems.Count > 0)
                {
                    string key = BuildItemKey(kind, str, num, b, field);
                    if (field.DistinctKeys.TryGetValue(key, out int idx))
                    {
                        rEl.Add(new XElement(s + "x", new XAttribute("v", idx.ToString(CultureInfo.InvariantCulture))));
                    }
                    else
                    {
                        rEl.Add(new XElement(s + "m"));
                    }
                }
                else
                {
                    rEl.Add(kind switch
                    {
                        CellKind.Number => new XElement(s + "n", new XAttribute("v", num.ToString("G17", CultureInfo.InvariantCulture))),
                        CellKind.Bool => new XElement(s + "b", new XAttribute("v", b ? "1" : "0")),
                        CellKind.String => new XElement(s + "s", new XAttribute("v", str)),
                        _ => new XElement(s + "m")
                    });
                }
            }

            root.Add(rEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static (CellKind Kind, string Str, double Num, bool Bool) ResolveCacheCellValue(
        string sheetName,
        int row,
        int col,
        SpreadsheetCellBuilder cell,
        bool isDate1904,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas)
    {
        switch (cell.ValueKind)
        {
            case SpreadsheetCellValueKind.Number:
                double numValue = isDate1904 && cell.RawDateValue.HasValue
                    ? ExcelDateHelper.ToExcelSerial(cell.RawDateValue.Value, isDate1904: true)
                    : cell.NumericValue;
                return double.IsFinite(numValue)
                    ? (CellKind.Number, string.Empty, numValue, false)
                    : (CellKind.Blank, string.Empty, 0, false);
            case SpreadsheetCellValueKind.Boolean:
                return (CellKind.Bool, string.Empty, 0, cell.BoolValue);
            case SpreadsheetCellValueKind.Text:
            case SpreadsheetCellValueKind.RichText:
                string text = OoxmlXmlSecurity.StripInvalidXmlChars(cell.StringValue ?? string.Empty);
                return text.Length == 0
                    ? (CellKind.Blank, string.Empty, 0, false)
                    : (CellKind.String, text, 0, false);
            case SpreadsheetCellValueKind.Formula:
                if (evaluatedFormulas is not null &&
                    evaluatedFormulas.TryGetValue((sheetName, row, col), out FormulaValue fv))
                {
                    FormulaValue scalar = fv.Kind == FormulaValueKind.Array ? fv.AsScalar() : fv;
                    return scalar.Kind switch
                    {
                        FormulaValueKind.Number => double.IsFinite(scalar.NumberValue)
                            ? (CellKind.Number, string.Empty, scalar.NumberValue, false)
                            : (CellKind.Blank, string.Empty, 0, false),
                        FormulaValueKind.Boolean => (CellKind.Bool, string.Empty, 0, scalar.BooleanValue),
                        FormulaValueKind.Text => string.IsNullOrEmpty(scalar.TextValue)
                            ? (CellKind.Blank, string.Empty, 0, false)
                            : (CellKind.String, OoxmlXmlSecurity.StripInvalidXmlChars(scalar.TextValue), 0, false),
                        _ => (CellKind.Blank, string.Empty, 0, false)
                    };
                }
                return (CellKind.Blank, string.Empty, 0, false);
            default:
                return (CellKind.Blank, string.Empty, 0, false);
        }
    }

    private static string BuildItemKey(CellKind kind, string str, double num, bool b, CacheFieldData field)
    {
        if (field.PureNumeric && kind == CellKind.Number)
        {
            return "n:" + num.ToString("G17", CultureInfo.InvariantCulture);
        }

        if (field.PureBool && kind == CellKind.Bool)
        {
            return b ? "b:1" : "b:0";
        }

        string sVal = kind switch
        {
            CellKind.String => str,
            CellKind.Number => num.ToString("G17", CultureInfo.InvariantCulture),
            CellKind.Bool => b ? "TRUE" : "FALSE",
            _ => string.Empty
        };
        return "s:" + sVal;
    }

    private static XDocument BuildPivotTableXml(
        PivotTableBuilder pivot,
        int cacheId,
        List<string> headers,
        Dictionary<string, int> headerIndex,
        List<CacheFieldData> dbFields,
        List<(int FieldIdx, PivotCalculatedFieldModel Model)> calculatedFields,
        List<int> rowIndices,
        List<int> colIndices,
        List<int> filterIndices,
        List<(int FieldIdx, PivotValueFieldModel Model)> valueFields,
        SpreadsheetStylesRegistry styles,
        XNamespace s,
        XNamespace r)
    {
        var rowSet = new HashSet<int>(rowIndices);
        var colSet = new HashSet<int>(colIndices);
        var filterSet = new HashSet<int>(filterIndices);
        var dataSet = new HashSet<int>();
        foreach (var vf in valueFields) dataSet.Add(vf.FieldIdx);

        (int startRow, int startCol) = SpreadsheetReferenceHelper.ParseCellRef(pivot.TargetCellRef);
        int colSpan = Math.Max(2, (rowIndices.Count > 0 ? 1 : 0) + Math.Max(1, valueFields.Count) + (colIndices.Count > 0 ? 2 : 0));
        int rowSpan = Math.Max(4, rowIndices.Count > 0 ? 6 : 4);
        string locRef = $"{SpreadsheetReferenceHelper.ToCellRef(startRow, startCol)}:{SpreadsheetReferenceHelper.ToCellRef(startRow + rowSpan, startCol + colSpan - 1)}";

        bool layoutCompact = pivot.ReportLayout == PivotTableLayout.Compact;
        bool layoutOutline = pivot.ReportLayout != PivotTableLayout.Tabular;

        var root = new XElement(s + "pivotTableDefinition",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            new XAttribute("name", pivot.PivotName),
            new XAttribute("cacheId", cacheId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("applyNumberFormats", "0"),
            new XAttribute("applyBorderFormats", "0"),
            new XAttribute("applyFontFormats", "0"),
            new XAttribute("applyPatternFormats", "0"),
            new XAttribute("applyAlignmentFormats", "0"),
            new XAttribute("applyWidthHeightFormats", "1"),
            new XAttribute("dataCaption", "Values"),
            new XAttribute("updatedVersion", "6"),
            new XAttribute("minRefreshableVersion", "3"),
            new XAttribute("createdVersion", "6"),
            new XAttribute("rowGrandTotals", pivot.RowGrandTotalsVisible ? "1" : "0"),
            new XAttribute("colGrandTotals", pivot.ColumnGrandTotalsVisible ? "1" : "0"),
            new XAttribute("compact", layoutCompact ? "1" : "0"),
            new XAttribute("outline", layoutOutline ? "1" : "0"),
            new XAttribute("compactData", layoutCompact ? "1" : "0"),
            new XAttribute("outlineData", layoutOutline ? "1" : "0"),
            new XElement(s + "location",
                new XAttribute("ref", locRef),
                new XAttribute("firstHeaderRow", "1"),
                new XAttribute("firstDataRow", "2"),
                new XAttribute("firstDataCol", "1")));

        int totalFieldCount = dbFields.Count + calculatedFields.Count;
        var pivotFields = new XElement(s + "pivotFields",
            new XAttribute("count", totalFieldCount.ToString(CultureInfo.InvariantCulture)));
        for (int f = 0; f < totalFieldCount; f++)
        {
            string? axis = rowSet.Contains(f) ? "axisRow" :
                colSet.Contains(f) ? "axisCol" :
                filterSet.Contains(f) ? "axisPage" : null;

            pivot.FieldOptions.TryGetValue(headers[f], out PivotFieldOptions? fieldOpt);

            var pf = new XElement(s + "pivotField");
            if (axis is not null) pf.Add(new XAttribute("axis", axis));
            if (dataSet.Contains(f)) pf.Add(new XAttribute("dataField", "1"));
            if (fieldOpt is not null && fieldOpt.SortOrder != PivotFieldSortOrder.Manual)
            {
                pf.Add(new XAttribute("sortType", fieldOpt.SortOrder == PivotFieldSortOrder.Descending ? "descending" : "ascending"));
            }
            if (axis is not null)
            {
                bool fCompact = fieldOpt?.Compact ?? layoutCompact;
                bool fOutline = fieldOpt?.Outline ?? layoutOutline;
                pf.Add(new XAttribute("compact", fCompact ? "1" : "0"));
                pf.Add(new XAttribute("outline", fOutline ? "1" : "0"));
                if (fieldOpt?.SubtotalTop is bool st)
                {
                    pf.Add(new XAttribute("subtotalTop", st ? "1" : "0"));
                }
            }
            pf.Add(new XAttribute("showAll", "0"));

            if (axis is not null && f < dbFields.Count)
            {
                int itemCount = dbFields[f].SharedItems.Count;
                var itemsEl = new XElement(s + "items",
                    new XAttribute("count", (itemCount + 1).ToString(CultureInfo.InvariantCulture)));
                for (int k = 0; k < itemCount; k++)
                    itemsEl.Add(new XElement(s + "item", new XAttribute("x", k.ToString(CultureInfo.InvariantCulture))));
                itemsEl.Add(new XElement(s + "item", new XAttribute("t", "default")));
                pf.Add(itemsEl);
            }

            pivotFields.Add(pf);
        }
        root.Add(pivotFields);

        if (rowIndices.Count > 0)
        {
            var rfEl = new XElement(s + "rowFields", new XAttribute("count", rowIndices.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (int idx in rowIndices) rfEl.Add(new XElement(s + "field", new XAttribute("x", idx.ToString(CultureInfo.InvariantCulture))));
            root.Add(rfEl);
        }

        if (colIndices.Count > 0 || valueFields.Count > 1)
        {
            int count = colIndices.Count + (valueFields.Count > 1 ? 1 : 0);
            var cfEl = new XElement(s + "colFields", new XAttribute("count", count.ToString(CultureInfo.InvariantCulture)));
            foreach (int idx in colIndices) cfEl.Add(new XElement(s + "field", new XAttribute("x", idx.ToString(CultureInfo.InvariantCulture))));
            if (valueFields.Count > 1) cfEl.Add(new XElement(s + "field", new XAttribute("x", "-2")));
            root.Add(cfEl);
        }

        if (filterIndices.Count > 0)
        {
            var pfEl = new XElement(s + "pageFields", new XAttribute("count", filterIndices.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (int idx in filterIndices)
                pfEl.Add(new XElement(s + "pageField", new XAttribute("fld", idx.ToString(CultureInfo.InvariantCulture)), new XAttribute("hier", "-1")));
            root.Add(pfEl);
        }

        if (valueFields.Count > 0)
        {
            var dfEl = new XElement(s + "dataFields",
                new XAttribute("count", valueFields.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (var (fieldIdx, vf) in valueFields)
            {
                (string subtotal, string prefix) = MapAggregation(vf.Aggregation);
                string caption = vf.CustomName ?? $"{prefix} of {headers[fieldIdx]}";
                int numFmtId = string.IsNullOrWhiteSpace(vf.NumberFormat)
                    ? 0
                    : styles.ResolveNumFmtId(vf.NumberFormat);

                int resolvedBaseField = 0;
                if (!string.IsNullOrWhiteSpace(vf.BaseField) && headerIndex.TryGetValue(vf.BaseField, out int bfIdx))
                {
                    resolvedBaseField = bfIdx;
                }

                var dataFieldEl = new XElement(s + "dataField",
                    new XAttribute("name", caption),
                    new XAttribute("fld", fieldIdx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("subtotal", subtotal));
                if (vf.ShowDataAs != PivotShowDataAs.Normal)
                {
                    dataFieldEl.Add(new XAttribute("showDataAs", MapShowDataAs(vf.ShowDataAs)));
                }
                dataFieldEl.Add(
                    new XAttribute("baseField", resolvedBaseField.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("baseItem", vf.BaseItem.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("numFmtId", numFmtId.ToString(CultureInfo.InvariantCulture)));
                dfEl.Add(dataFieldEl);
            }
            root.Add(dfEl);
        }

        root.Add(new XElement(s + "pivotTableStyleInfo",
            new XAttribute("name", pivot.StyleName),
            new XAttribute("showRowHeaders", "1"),
            new XAttribute("showColHeaders", "1"),
            new XAttribute("showRowStripes", "0"),
            new XAttribute("showColStripes", "0"),
            new XAttribute("showLastColumn", "1")));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static (string XmlToken, string DisplayPrefix) MapAggregation(PivotAggregation aggregation) => aggregation switch
    {
        PivotAggregation.Count => ("count", "Count"),
        PivotAggregation.Average => ("average", "Average"),
        PivotAggregation.Min => ("min", "Min"),
        PivotAggregation.Max => ("max", "Max"),
        PivotAggregation.CountNums => ("countNums", "Count Numbers"),
        PivotAggregation.Product => ("product", "Product"),
        PivotAggregation.StdDev => ("stdDev", "StdDev"),
        PivotAggregation.StdDevP => ("stdDevp", "StdDevp"),
        PivotAggregation.Var => ("var", "Var"),
        PivotAggregation.VarP => ("varp", "Varp"),
        _ => ("sum", "Sum")
    };

    internal static PivotAggregation ParseAggregation(string? xmlToken) => xmlToken switch
    {
        "count" => PivotAggregation.Count,
        "average" => PivotAggregation.Average,
        "min" => PivotAggregation.Min,
        "max" => PivotAggregation.Max,
        "countNums" => PivotAggregation.CountNums,
        "product" => PivotAggregation.Product,
        "stdDev" => PivotAggregation.StdDev,
        "stdDevp" => PivotAggregation.StdDevP,
        "var" => PivotAggregation.Var,
        "varp" => PivotAggregation.VarP,
        _ => PivotAggregation.Sum
    };

    internal static string MapShowDataAs(PivotShowDataAs mode) => mode switch
    {
        PivotShowDataAs.Difference => "difference",
        PivotShowDataAs.Percent => "percent",
        PivotShowDataAs.PercentDiff => "percentDiff",
        PivotShowDataAs.RunningTotal => "runTotal",
        PivotShowDataAs.PercentOfRow => "percentOfRow",
        PivotShowDataAs.PercentOfCol => "percentOfCol",
        PivotShowDataAs.PercentOfTotal => "percentOfTotal",
        PivotShowDataAs.Index => "index",
        _ => "normal"
    };

    internal static PivotShowDataAs ParseShowDataAs(string? xmlToken) => xmlToken switch
    {
        "difference" => PivotShowDataAs.Difference,
        "percent" => PivotShowDataAs.Percent,
        "percentDiff" => PivotShowDataAs.PercentDiff,
        "runTotal" => PivotShowDataAs.RunningTotal,
        "percentOfRow" => PivotShowDataAs.PercentOfRow,
        "percentOfCol" => PivotShowDataAs.PercentOfCol,
        "percentOfTotal" => PivotShowDataAs.PercentOfTotal,
        "index" => PivotShowDataAs.Index,
        _ => PivotShowDataAs.Normal
    };

    internal static string MapGroupBy(PivotFieldGroupBy groupBy) => groupBy switch
    {
        PivotFieldGroupBy.Seconds => "seconds",
        PivotFieldGroupBy.Minutes => "minutes",
        PivotFieldGroupBy.Hours => "hours",
        PivotFieldGroupBy.Days => "days",
        PivotFieldGroupBy.Months => "months",
        PivotFieldGroupBy.Quarters => "quarters",
        PivotFieldGroupBy.Years => "years",
        _ => "range"
    };

    internal static PivotFieldGroupBy? ParseGroupBy(string? xmlToken) => xmlToken switch
    {
        "range" => PivotFieldGroupBy.Range,
        "seconds" => PivotFieldGroupBy.Seconds,
        "minutes" => PivotFieldGroupBy.Minutes,
        "hours" => PivotFieldGroupBy.Hours,
        "days" => PivotFieldGroupBy.Days,
        "months" => PivotFieldGroupBy.Months,
        "quarters" => PivotFieldGroupBy.Quarters,
        "years" => PivotFieldGroupBy.Years,
        _ => null
    };

    private enum CellKind { Blank, Number, Bool, String }

    private sealed record SharedItemValue(CellKind Kind, string Str, double Num, bool Bool);

    private sealed record CacheFieldData(
        string Name,
        bool PureNumeric,
        bool PureBool,
        bool HasString,
        bool HasNumber,
        bool HasBlank,
        bool UseSharedItems,
        double MinValue,
        double MaxValue,
        List<SharedItemValue> SharedItems,
        Dictionary<string, int> DistinctKeys);
}
