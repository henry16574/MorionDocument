using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

public static partial class WorkbookReader
{
    internal static List<ExcelPivotTableReadInfo> ParseWorkbookPivotTables(
        Dictionary<string, ZipArchiveEntry> entryMap,
        IReadOnlyList<WorksheetReadData> sheets,
        ZipEntryBudget? budget)
    {
        var result = new List<ExcelPivotTableReadInfo>();

        for (int sIdx = 0; sIdx < sheets.Count; sIdx++)
        {
            WorksheetReadData ws = sheets[sIdx];
            Dictionary<string, (string Type, string TargetPart)> wsRels = ReadInternalRelsMap(ws.PartPath, entryMap, budget);
            foreach ((string relType, string pivotPartPath) in wsRels.Values)
            {
                if (!relType.EndsWith("/pivotTable", StringComparison.OrdinalIgnoreCase)) continue;
                if (!entryMap.TryGetValue(pivotPartPath, out ZipArchiveEntry? ptEntry)) continue;

                ExcelPivotTableReadInfo? parsed = ParseSinglePivotTable(ws.Name, pivotPartPath, ptEntry, entryMap, budget);
                if (parsed is not null) result.Add(parsed);
            }
        }

        return result;
    }

    private static ExcelPivotTableReadInfo? ParseSinglePivotTable(
        string sheetName,
        string pivotPartPath,
        ZipArchiveEntry ptEntry,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(ptEntry, budget);
        XDocument ptDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = ptDoc.Root;
        if (root is null) return null;

        string name = ((string?)root.Attribute("name") ?? string.Empty).Trim();
        int cacheId = TryParseInt((string?)root.Attribute("cacheId")) ?? 0;
        string locRef = ((string?)root.Elements().FirstOrDefault(e => e.Name.LocalName == "location")?.Attribute("ref") ?? string.Empty).Trim();
        string? styleName = (string?)root.Elements().FirstOrDefault(e => e.Name.LocalName == "pivotTableStyleInfo")?.Attribute("name");
        bool rowGrand = !IsXmlExplicitFalse((string?)root.Attribute("rowGrandTotals"));
        bool colGrand = !IsXmlExplicitFalse((string?)root.Attribute("colGrandTotals"));

        bool isCompact = !IsXmlExplicitFalse((string?)root.Attribute("compact"));
        bool isOutline = !IsXmlExplicitFalse((string?)root.Attribute("outline"));
        PivotTableLayout layout = isCompact ? PivotTableLayout.Compact
            : (isOutline ? PivotTableLayout.Outline : PivotTableLayout.Tabular);

        XDocument? cacheDoc = null;
        Dictionary<string, (string Type, string TargetPart)> ptRels = ReadInternalRelsMap(pivotPartPath, entryMap, budget);
        foreach ((string type, string targetPart) in ptRels.Values)
        {
            if (type.EndsWith("/pivotCacheDefinition", StringComparison.OrdinalIgnoreCase) &&
                entryMap.TryGetValue(targetPart, out ZipArchiveEntry? cacheEntry))
            {
                using Stream cs = OpenBoundedEntryStream(cacheEntry, budget);
                cacheDoc = OoxmlXmlSecurity.LoadSecureXDocument(cs);
                break;
            }
        }

        string? sourceSheet = null;
        string? sourceRange = null;
        int recordCount = 0;
        var cacheFieldMeta = new List<(string Name, string? Formula, PivotFieldGroupBy? GroupBy, double? Interval, double? StartNum, double? EndNum, DateTime? StartDate, DateTime? EndDate)>();

        if (cacheDoc?.Root is { } cacheRoot)
        {
            recordCount = TryParseInt((string?)cacheRoot.Attribute("recordCount")) ?? 0;
            XElement? wsSource = cacheRoot.Descendants().FirstOrDefault(e => e.Name.LocalName == "worksheetSource");
            sourceSheet = (string?)wsSource?.Attribute("sheet");
            sourceRange = (string?)wsSource?.Attribute("ref");

            XElement? cacheFieldsEl = cacheRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "cacheFields");
            if (cacheFieldsEl is not null)
            {
                foreach (XElement cf in cacheFieldsEl.Elements().Where(e => e.Name.LocalName == "cacheField"))
                {
                    string fName = ((string?)cf.Attribute("name") ?? string.Empty).Trim();
                    string? formula = (string?)cf.Attribute("formula");
                    XElement? rangePr = cf.Elements().FirstOrDefault(e => e.Name.LocalName == "fieldGroup")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "rangePr");

                    cacheFieldMeta.Add((
                        fName,
                        formula,
                        PivotTableXmlWriter.ParseGroupBy((string?)rangePr?.Attribute("groupBy")),
                        TryParseDouble((string?)rangePr?.Attribute("groupInterval")),
                        TryParseDouble((string?)rangePr?.Attribute("startNum")),
                        TryParseDouble((string?)rangePr?.Attribute("endNum")),
                        TryParseXmlDate((string?)rangePr?.Attribute("startDate")),
                        TryParseXmlDate((string?)rangePr?.Attribute("endDate"))));
                }
            }
        }

        var calculatedFields = new List<ExcelPivotCalculatedFieldReadInfo>();
        for (int i = 0; i < cacheFieldMeta.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(cacheFieldMeta[i].Formula))
            {
                calculatedFields.Add(new ExcelPivotCalculatedFieldReadInfo(
                    cacheFieldMeta[i].Name, cacheFieldMeta[i].Formula!, i));
            }
        }

        var fields = new List<ExcelPivotFieldReadInfo>();
        XElement? pivotFieldsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "pivotFields");
        if (pivotFieldsEl is not null)
        {
            int idx = 0;
            foreach (XElement pf in pivotFieldsEl.Elements().Where(e => e.Name.LocalName == "pivotField"))
            {
                bool hasMeta = idx < cacheFieldMeta.Count;
                string fName = hasMeta ? cacheFieldMeta[idx].Name : $"Field{idx + 1}";
                PivotFieldSortOrder sortOrder = ((string?)pf.Attribute("sortType")) switch
                {
                    "ascending" => PivotFieldSortOrder.Ascending,
                    "descending" => PivotFieldSortOrder.Descending,
                    _ => PivotFieldSortOrder.Manual
                };

                fields.Add(new ExcelPivotFieldReadInfo
                {
                    FieldIndex = idx,
                    Name = fName,
                    Axis = (string?)pf.Attribute("axis"),
                    IsDataField = IsXmlTrue((string?)pf.Attribute("dataField")),
                    SortOrder = sortOrder,
                    GroupBy = hasMeta ? cacheFieldMeta[idx].GroupBy : null,
                    GroupInterval = hasMeta ? cacheFieldMeta[idx].Interval : null,
                    GroupStartNum = hasMeta ? cacheFieldMeta[idx].StartNum : null,
                    GroupEndNum = hasMeta ? cacheFieldMeta[idx].EndNum : null,
                    GroupStartDate = hasMeta ? cacheFieldMeta[idx].StartDate : null,
                    GroupEndDate = hasMeta ? cacheFieldMeta[idx].EndDate : null
                });
                idx++;
            }
        }

        List<string> rowFields = ExtractAxisFieldNames(root, "rowFields", "field", "x", fields);
        List<string> colFields = ExtractAxisFieldNames(root, "colFields", "field", "x", fields);
        List<string> filterFields = ExtractAxisFieldNames(root, "pageFields", "pageField", "fld", fields);

        var dataFields = new List<ExcelPivotDataFieldReadInfo>();
        XElement? dataFieldsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "dataFields");
        if (dataFieldsEl is not null)
        {
            foreach (XElement df in dataFieldsEl.Elements().Where(e => e.Name.LocalName == "dataField"))
            {
                int fldIdx = TryParseInt((string?)df.Attribute("fld")) ?? 0;
                string srcName = (uint)fldIdx < (uint)fields.Count ? fields[fldIdx].Name : $"Field{fldIdx + 1}";
                dataFields.Add(new ExcelPivotDataFieldReadInfo
                {
                    Name = ((string?)df.Attribute("name") ?? srcName).Trim(),
                    FieldIndex = fldIdx,
                    SourceFieldName = srcName,
                    Aggregation = PivotTableXmlWriter.ParseAggregation((string?)df.Attribute("subtotal")),
                    ShowDataAs = PivotTableXmlWriter.ParseShowDataAs((string?)df.Attribute("showDataAs")),
                    BaseFieldIndex = TryParseInt((string?)df.Attribute("baseField")),
                    BaseItemIndex = TryParseInt((string?)df.Attribute("baseItem")),
                    NumberFormatId = TryParseInt((string?)df.Attribute("numFmtId"))
                });
            }
        }

        return new ExcelPivotTableReadInfo
        {
            Name = name,
            SheetName = sheetName,
            PartPath = pivotPartPath,
            CacheId = cacheId,
            LocationRef = locRef,
            SourceSheetName = sourceSheet,
            SourceRangeRef = sourceRange,
            StyleName = styleName,
            Layout = layout,
            ShowRowGrandTotals = rowGrand,
            ShowColumnGrandTotals = colGrand,
            RecordCount = recordCount,
            RowFields = rowFields,
            ColumnFields = colFields,
            FilterFields = filterFields,
            DataFields = dataFields,
            Fields = fields,
            CalculatedFields = calculatedFields
        };
    }

    private static List<string> ExtractAxisFieldNames(
        XElement root,
        string containerName,
        string childName,
        string indexAttr,
        List<ExcelPivotFieldReadInfo> fields)
    {
        var names = new List<string>();
        XElement? container = root.Elements().FirstOrDefault(e => e.Name.LocalName == containerName);
        if (container is null) return names;

        foreach (XElement item in container.Elements().Where(e => e.Name.LocalName == childName))
        {
            if (TryParseInt((string?)item.Attribute(indexAttr)) is int idx && (uint)idx < (uint)fields.Count)
            {
                names.Add(fields[idx].Name);
            }
        }
        return names;
    }

    internal static IReadOnlyList<ExcelExternalLinkReadInfo> ParseWorkbookExternalLinks(
        List<string> orderedExternalLinkParts,
        Dictionary<string, ZipArchiveEntry> entryMap,
        bool isDate1904,
        ZipEntryBudget? budget)
    {
        if (orderedExternalLinkParts.Count == 0) return Array.Empty<ExcelExternalLinkReadInfo>();

        var result = new List<ExcelExternalLinkReadInfo>(orderedExternalLinkParts.Count);
        for (int i = 0; i < orderedExternalLinkParts.Count; i++)
        {
            string partPath = orderedExternalLinkParts[i];
            if (!entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) continue;

            string targetPath = string.Empty;
            string relsPath = BuildPartRelsPath(partPath);
            if (entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry))
            {
                using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
                XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
                XElement? linkRel = relsDoc.Descendants().FirstOrDefault(e =>
                    e.Name.LocalName == "Relationship" &&
                    ((string?)e.Attribute("Type"))?.EndsWith("/externalLinkPath", StringComparison.OrdinalIgnoreCase) == true);
                targetPath = ((string?)linkRel?.Attribute("Target") ?? string.Empty).Trim();
            }

            using Stream s = OpenBoundedEntryStream(entry, budget);
            XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
            XElement? extBook = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "externalBook");

            var sheetNames = new List<string>();
            if (extBook?.Elements().FirstOrDefault(e => e.Name.LocalName == "sheetNames") is { } snEl)
            {
                foreach (XElement sn in snEl.Elements().Where(e => e.Name.LocalName == "sheetName"))
                {
                    string? val = (string?)sn.Attribute("val");
                    if (!string.IsNullOrEmpty(val)) sheetNames.Add(val);
                }
            }

            var definedNames = new List<SpreadsheetDefinedName>();
            if (extBook?.Elements().FirstOrDefault(e => e.Name.LocalName == "definedNames") is { } dnEl)
            {
                foreach (XElement dn in dnEl.Elements().Where(e => e.Name.LocalName == "definedName"))
                {
                    string? dnName = (string?)dn.Attribute("name");
                    string refersTo = ((string?)dn.Attribute("refersTo") ?? string.Empty).Trim();
                    int? sheetId = TryParseInt((string?)dn.Attribute("sheetId"));
                    if (!string.IsNullOrWhiteSpace(dnName))
                    {
                        definedNames.Add(new SpreadsheetDefinedName(dnName.Trim(), refersTo, sheetId));
                    }
                }
            }

            var cachedBySheet = new Dictionary<string, IReadOnlyDictionary<string, SpreadsheetCellData>>(StringComparer.OrdinalIgnoreCase);
            if (extBook?.Elements().FirstOrDefault(e => e.Name.LocalName == "sheetDataSet") is { } sds)
            {
                foreach (XElement sd in sds.Elements().Where(e => e.Name.LocalName == "sheetData"))
                {
                    int sheetId = TryParseInt((string?)sd.Attribute("sheetId")) ?? -1;
                    if ((uint)sheetId >= (uint)sheetNames.Count) continue;
                    string sName = sheetNames[sheetId];
                    var cellMap = new Dictionary<string, SpreadsheetCellData>(StringComparer.OrdinalIgnoreCase);

                    foreach (XElement rowEl in sd.Elements().Where(e => e.Name.LocalName == "row"))
                    {
                        foreach (XElement cellEl in rowEl.Elements().Where(e => e.Name.LocalName == "cell"))
                        {
                            string? a1 = (string?)cellEl.Attribute("r");
                            if (string.IsNullOrWhiteSpace(a1) || !TryParseCellAddress(a1.AsSpan().Trim(), out int r1, out int c1))
                                continue;
                            string? cellType = (string?)cellEl.Attribute("t");
                            string? rawVal = cellEl.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
                            SpreadsheetCellData cell = BuildCellData(
                                r1, c1, cellType, null, rawVal, null, null,
                                Array.Empty<string>(), ExcelStyleLookup.Empty, isDate1904);
                            cellMap[cell.Address] = cell;
                        }
                    }

                    cachedBySheet[sName] = cellMap;
                }
            }

            result.Add(new ExcelExternalLinkReadInfo
            {
                Index1Based = i + 1,
                TargetPath = targetPath,
                PartPath = partPath,
                SheetNames = sheetNames,
                CachedSheetCells = cachedBySheet,
                DefinedNames = definedNames
            });
        }

        return result;
    }

    internal static IReadOnlyList<ExcelConnectionReadInfo> ParseWorkbookConnections(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (!entryMap.TryGetValue("xl/connections.xml", out ZipArchiveEntry? entry))
        {
            return Array.Empty<ExcelConnectionReadInfo>();
        }

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        if (doc.Root is null) return Array.Empty<ExcelConnectionReadInfo>();

        var list = new List<ExcelConnectionReadInfo>();
        foreach (XElement c in doc.Root.Elements().Where(e => e.Name.LocalName == "connection"))
        {
            int id = TryParseInt((string?)c.Attribute("id")) ?? 0;
            int rawType = TryParseInt((string?)c.Attribute("type")) ?? 1;
            ExcelConnectionType connType = Enum.IsDefined((ExcelConnectionType)rawType)
                ? (ExcelConnectionType)rawType
                : ExcelConnectionType.Odbc;

            XElement? dbPr = c.Elements().FirstOrDefault(e => e.Name.LocalName == "dbPr");
            XElement? webPr = c.Elements().FirstOrDefault(e => e.Name.LocalName == "webPr");
            XElement? textPr = c.Elements().FirstOrDefault(e => e.Name.LocalName == "textPr");

            list.Add(new ExcelConnectionReadInfo
            {
                Id = id,
                Name = ((string?)c.Attribute("name") ?? string.Empty).Trim(),
                Description = (string?)c.Attribute("description"),
                Type = connType,
                ConnectionString = (string?)dbPr?.Attribute("connection"),
                Command = (string?)dbPr?.Attribute("command"),
                Url = (string?)webPr?.Attribute("url"),
                SourceFile = (string?)textPr?.Attribute("sourceFile"),
                Background = IsXmlTrue((string?)c.Attribute("background")),
                RefreshOnLoad = IsXmlTrue((string?)c.Attribute("refreshOnLoad")),
                SaveData = IsXmlTrue((string?)c.Attribute("saveData"))
            });
        }

        return list;
    }

    private static ExcelQueryTableReadInfo? ParseQueryTablePart(
        string partPath,
        ZipArchiveEntry entry,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return null;

        var fields = new List<string>();
        foreach (XElement f in root.Descendants().Where(e => e.Name.LocalName == "queryTableField"))
        {
            string? fn = (string?)f.Attribute("name");
            if (!string.IsNullOrWhiteSpace(fn)) fields.Add(fn.Trim());
        }

        return new ExcelQueryTableReadInfo
        {
            Name = ((string?)root.Attribute("name") ?? string.Empty).Trim(),
            ConnectionId = TryParseInt((string?)root.Attribute("connectionId")) ?? 0,
            PartPath = partPath,
            Headers = !IsXmlExplicitFalse((string?)root.Attribute("headers")),
            BackgroundRefresh = IsXmlTrue((string?)root.Attribute("backgroundRefresh")),
            RefreshOnLoad = IsXmlTrue((string?)root.Attribute("refreshOnLoad")),
            GrowShrinkType = (string?)root.Attribute("growShrinkType"),
            FieldNames = fields
        };
    }

    private static Dictionary<string, (string Type, string TargetPart)> ReadInternalRelsMap(
        string sourcePartPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var map = new Dictionary<string, (string Type, string TargetPart)>(StringComparer.Ordinal);
        string relsPath = BuildPartRelsPath(sourcePartPath);
        if (!entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry)) return map;

        string dir = GetPartDirectory(sourcePartPath);
        using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
        XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
        foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
            {
                map[id] = (type ?? string.Empty, OoxmlPackageValidator.ResolveTargetPath(dir, target));
            }
        }

        return map;
    }

    private static string? GetRelIdAttr(XElement? el)
    {
        if (el is null) return null;
        foreach (XAttribute attr in el.Attributes())
        {
            if (attr.Name.LocalName == "id" && attr.Name.NamespaceName.Contains("relationships", StringComparison.OrdinalIgnoreCase))
                return attr.Value;
        }
        return null;
    }

    private static string? ReadChildRgbHex(XElement parent, string childLocalName) =>
        ExcelStyleLookup.NormalizeOptionalRgbHex(
            (string?)parent.Elements().FirstOrDefault(e => e.Name.LocalName == childLocalName)?.Attribute("rgb"));

    private static string? ExtractSolidFillHex(XElement? container) =>
        container?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "srgbClr")
            ?.Attribute("val")?.Value;

    private static bool HasArrowEnd(XElement? endEl)
    {
        string? type = (string?)endEl?.Attribute("type");
        return !string.IsNullOrEmpty(type) && !string.Equals(type, "none", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractDrawingText(XElement? txBody)
    {
        if (txBody is null) return null;
        var sb = new StringBuilder();
        bool firstPara = true;
        foreach (XElement p in txBody.Elements().Where(e => e.Name.LocalName == "p"))
        {
            if (!firstPara) sb.Append('\n');
            firstPara = false;
            foreach (XElement t in p.Descendants().Where(e => e.Name.LocalName == "t"))
                sb.Append(t.Value);
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static int? ParseAnchorCoord1Based(XElement? marker, string localName)
    {
        if (marker is null) return null;
        int? zeroBased = TryParseInt(marker.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value);
        return zeroBased.HasValue ? zeroBased.Value + 1 : null;
    }

    private static long? ParseAnchorLongChild(XElement? marker, string localName) =>
        marker is null ? null : TryParseLong(marker.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value);

    private static long? TryParseLong(string? raw) =>
        long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : null;

    private static DateTime? TryParseXmlDate(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) &&
        DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt)
            ? dt
            : null;

    private static ExcelSparklineAxisScale ParseSparklineAxisScale(string? raw) => raw switch
    {
        "group" => ExcelSparklineAxisScale.Group,
        "custom" => ExcelSparklineAxisScale.Custom,
        _ => ExcelSparklineAxisScale.Individual
    };

    private static ExcelSlicerSortOrder ParseSlicerSortOrder(string? raw) =>
        string.Equals(raw, "descending", StringComparison.OrdinalIgnoreCase)
            ? ExcelSlicerSortOrder.Descending
            : ExcelSlicerSortOrder.Ascending;

    private static ExcelSlicerCrossFilter ParseSlicerCrossFilter(string? raw) => raw switch
    {
        "none" => ExcelSlicerCrossFilter.None,
        "showItemsWithNoData" => ExcelSlicerCrossFilter.ShowItemsWithNoData,
        _ => ExcelSlicerCrossFilter.ShowItemsWithDataAtTop
    };

    private static ExcelTimelineLevel ParseTimelineLevel(int? raw) => raw switch
    {
        0 => ExcelTimelineLevel.Years,
        1 => ExcelTimelineLevel.Quarters,
        3 => ExcelTimelineLevel.Days,
        _ => ExcelTimelineLevel.Months
    };
}
