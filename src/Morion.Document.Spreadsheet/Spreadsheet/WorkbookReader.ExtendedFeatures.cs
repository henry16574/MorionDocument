using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

internal sealed class WorkbookReadExtras
{
    public IReadOnlyList<ExcelPivotTableReadInfo>? PivotTables { get; init; }
    public IReadOnlyList<ExcelChartSheetReadInfo>? ChartSheets { get; init; }
    public IReadOnlyList<ExcelExternalLinkReadInfo>? ExternalLinks { get; init; }
    public IReadOnlyList<ExcelConnectionReadInfo>? Connections { get; init; }
    public IReadOnlyList<DocumentCustomProperty>? CustomProperties { get; init; }
    public DocumentExtendedProperties? ExtendedProperties { get; init; }
    public ExcelRichDataReadInfo? RichData { get; init; }
    public ExcelXmlMappingsReadInfo? XmlMaps { get; init; }
    public ExcelVolatileDependenciesReadInfo? VolatileDependencies { get; init; }
    public byte[]? ThumbnailBytes { get; init; }
    public ExcelCalcPropertiesReadInfo? CalcProperties { get; init; }
    public ExcelWorkbookPropertiesReadInfo? WorkbookProperties { get; init; }
    public ExcelWorkbookViewReadInfo? WorkbookView { get; init; }
    public ExcelSmartTagReadInfo? SmartTags { get; init; }
    public IReadOnlyList<ExcelNamedCellStyleReadInfo>? NamedCellStyles { get; init; }
    public IReadOnlyList<ExcelCustomTableStyleReadInfo>? CustomTableStyles { get; init; }
    public string? DefaultTableStyle { get; init; }
    public string? DefaultPivotStyle { get; init; }
}

internal sealed record ParsedSlicerCacheInfo(
    string CacheName,
    string SourceFieldName,
    ExcelSlicerTargetKind TargetKind,
    IReadOnlyList<string> PivotTableNames,
    int? TableId,
    int? TableColumnIndex1Based,
    ExcelSlicerSortOrder SortOrder,
    ExcelSlicerCrossFilter CrossFilter,
    IReadOnlyList<int> SelectedItemIndices);

internal sealed record ParsedTimelineCacheInfo(
    string CacheName,
    string SourceFieldName,
    IReadOnlyList<string> PivotTableNames,
    DateTime? SelectionStartDate,
    DateTime? SelectionEndDate,
    DateTime? BoundsStartDate,
    DateTime? BoundsEndDate);

internal sealed class WorkbookExtendedLookupContext
{
    public Dictionary<string, ParsedSlicerCacheInfo> SlicerCaches { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ParsedTimelineCacheInfo> TimelineCaches { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public static partial class WorkbookReader
{
    internal static IReadOnlyList<DocumentCustomProperty> ParseCustomProperties(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (!entryMap.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out ZipArchiveEntry? entry))
        {
            return Array.Empty<DocumentCustomProperty>();
        }

        using Stream s = OpenBoundedEntryStream(entry, budget);
        return OoxmlCustomPropertiesCodec.ReadCustomProperties(OoxmlXmlSecurity.LoadSecureXDocument(s));
    }

    internal static DocumentExtendedProperties? ParseExtendedProperties(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (!entryMap.TryGetValue(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath, out ZipArchiveEntry? entry))
        {
            return null;
        }

        using Stream s = OpenBoundedEntryStream(entry, budget);
        return OoxmlCustomPropertiesCodec.ReadExtendedProperties(OoxmlXmlSecurity.LoadSecureXDocument(s));
    }

    internal static WorkbookExtendedLookupContext ParseWorkbookSlicerAndTimelineCaches(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var ctx = new WorkbookExtendedLookupContext();

        foreach (KeyValuePair<string, ZipArchiveEntry> kvp in entryMap)
        {
            if (kvp.Key.StartsWith("xl/slicerCaches/", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = OpenBoundedEntryStream(kvp.Value, budget);
                XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                ParsedSlicerCacheInfo? info = ParseSlicerCacheDocument(doc);
                if (info is not null)
                {
                    ctx.SlicerCaches[info.CacheName] = info;
                }
            }
            else if (kvp.Key.StartsWith("xl/timelineCaches/", StringComparison.OrdinalIgnoreCase) &&
                     kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = OpenBoundedEntryStream(kvp.Value, budget);
                XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                ParsedTimelineCacheInfo? info = ParseTimelineCacheDocument(doc);
                if (info is not null)
                {
                    ctx.TimelineCaches[info.CacheName] = info;
                }
            }
        }

        return ctx;
    }

    private static ParsedSlicerCacheInfo? ParseSlicerCacheDocument(XDocument doc)
    {
        XElement? root = doc.Root;
        if (root is null) return null;

        string name = ((string?)root.Attribute("name") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name)) return null;
        string sourceName = ((string?)root.Attribute("sourceName") ?? string.Empty).Trim();

        XElement? tableSlicer = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "tableSlicerCache");
        if (tableSlicer is not null)
        {
            return new ParsedSlicerCacheInfo(
                CacheName: name,
                SourceFieldName: sourceName,
                TargetKind: ExcelSlicerTargetKind.Table,
                PivotTableNames: Array.Empty<string>(),
                TableId: TryParseInt((string?)tableSlicer.Attribute("tableId")),
                TableColumnIndex1Based: TryParseInt((string?)tableSlicer.Attribute("column")),
                SortOrder: ParseSlicerSortOrder((string?)tableSlicer.Attribute("sortOrder")),
                CrossFilter: ParseSlicerCrossFilter((string?)tableSlicer.Attribute("crossFilter")),
                SelectedItemIndices: Array.Empty<int>());
        }

        var pivotNames = new List<string>();
        foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
        {
            string? ptName = (string?)pt.Attribute("name");
            if (!string.IsNullOrWhiteSpace(ptName)) pivotNames.Add(ptName.Trim());
        }

        XElement? tabular = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "tabular");
        ExcelSlicerSortOrder sortOrder = ParseSlicerSortOrder((string?)tabular?.Attribute("sortOrder"));
        ExcelSlicerCrossFilter crossFilter = ParseSlicerCrossFilter((string?)tabular?.Attribute("crossFilter"));
        var selected = new List<int>();
        if (tabular is not null)
        {
            foreach (XElement item in tabular.Descendants().Where(e => e.Name.LocalName == "i"))
            {
                if (IsXmlTrue((string?)item.Attribute("s")) &&
                    TryParseInt((string?)item.Attribute("x")) is int idx)
                {
                    selected.Add(idx);
                }
            }
        }

        return new ParsedSlicerCacheInfo(
            CacheName: name,
            SourceFieldName: sourceName,
            TargetKind: ExcelSlicerTargetKind.PivotTable,
            PivotTableNames: pivotNames,
            TableId: null,
            TableColumnIndex1Based: null,
            SortOrder: sortOrder,
            CrossFilter: crossFilter,
            SelectedItemIndices: selected);
    }

    private static ParsedTimelineCacheInfo? ParseTimelineCacheDocument(XDocument doc)
    {
        XElement? root = doc.Root;
        if (root is null) return null;

        string name = ((string?)root.Attribute("name") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name)) return null;
        string sourceName = ((string?)root.Attribute("sourceName") ?? string.Empty).Trim();

        var pivotNames = new List<string>();
        foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
        {
            string? ptName = (string?)pt.Attribute("name");
            if (!string.IsNullOrWhiteSpace(ptName)) pivotNames.Add(ptName.Trim());
        }

        XElement? state = root.Elements().FirstOrDefault(e => e.Name.LocalName == "state");
        XElement? sel = state?.Elements().FirstOrDefault(e => e.Name.LocalName == "selection");
        XElement? bounds = state?.Elements().FirstOrDefault(e => e.Name.LocalName == "bounds");

        return new ParsedTimelineCacheInfo(
            CacheName: name,
            SourceFieldName: sourceName,
            PivotTableNames: pivotNames,
            SelectionStartDate: TryParseXmlDate((string?)sel?.Attribute("startDate")),
            SelectionEndDate: TryParseXmlDate((string?)sel?.Attribute("endDate")),
            BoundsStartDate: TryParseXmlDate((string?)bounds?.Attribute("startDate")),
            BoundsEndDate: TryParseXmlDate((string?)bounds?.Attribute("endDate")));
    }

    internal static void ParseSparklineGroupsFromExtLst(
        XElement extLstEl,
        List<ExcelSparklineGroupReadInfo> target)
    {
        foreach (XElement grp in extLstEl.Descendants().Where(e => e.Name.LocalName == "sparklineGroup"))
        {
            ExcelSparklineType type = ((string?)grp.Attribute("type")) switch
            {
                "column" => ExcelSparklineType.Column,
                "stacked" => ExcelSparklineType.WinLoss,
                _ => ExcelSparklineType.Line
            };

            ExcelSparklineEmptyCells emptyCells = ((string?)grp.Attribute("displayEmptyCellsAs")) switch
            {
                "zero" => ExcelSparklineEmptyCells.Zero,
                "span" => ExcelSparklineEmptyCells.Span,
                _ => ExcelSparklineEmptyCells.Gap
            };

            ExcelSparklineAxisScale minScale = ParseSparklineAxisScale((string?)grp.Attribute("minAxisType"));
            ExcelSparklineAxisScale maxScale = ParseSparklineAxisScale((string?)grp.Attribute("maxAxisType"));

            var items = new List<ExcelSparklineItem>();
            XElement? sparklinesEl = grp.Elements().FirstOrDefault(e => e.Name.LocalName == "sparklines");
            if (sparklinesEl is not null)
            {
                foreach (XElement sp in sparklinesEl.Elements().Where(e => e.Name.LocalName == "sparkline"))
                {
                    string formula = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "f")?.Value.Trim() ?? string.Empty;
                    string sqref = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref")?.Value.Trim() ?? string.Empty;
                    if (!string.IsNullOrEmpty(sqref))
                    {
                        items.Add(new ExcelSparklineItem(formula, sqref));
                    }
                }
            }

            string? dateAxisFormula = grp.Elements().FirstOrDefault(e => e.Name.LocalName == "f")?.Value.Trim();

            target.Add(new ExcelSparklineGroupReadInfo
            {
                Type = type,
                DisplayEmptyCellsAs = emptyCells,
                LineWeightPt = TryParseDouble((string?)grp.Attribute("lineWeight")),
                DateAxisRange = string.IsNullOrEmpty(dateAxisFormula) ? null : dateAxisFormula,
                IsDateAxis = IsXmlTrue((string?)grp.Attribute("dateAxis")),
                RightToLeft = IsXmlTrue((string?)grp.Attribute("rightToLeft")),
                DisplayXAxis = IsXmlTrue((string?)grp.Attribute("displayXAxis")),
                DisplayHidden = IsXmlTrue((string?)grp.Attribute("displayHidden")),
                ShowMarkers = IsXmlTrue((string?)grp.Attribute("markers")),
                ShowHigh = IsXmlTrue((string?)grp.Attribute("high")),
                ShowLow = IsXmlTrue((string?)grp.Attribute("low")),
                ShowFirst = IsXmlTrue((string?)grp.Attribute("first")),
                ShowLast = IsXmlTrue((string?)grp.Attribute("last")),
                ShowNegative = IsXmlTrue((string?)grp.Attribute("negative")),
                MinAxisType = minScale,
                MaxAxisType = maxScale,
                ManualMin = TryParseDouble((string?)grp.Attribute("manualMin")),
                ManualMax = TryParseDouble((string?)grp.Attribute("manualMax")),
                SeriesColorHex = ReadChildRgbHex(grp, "colorSeries"),
                NegativeColorHex = ReadChildRgbHex(grp, "colorNegative"),
                AxisColorHex = ReadChildRgbHex(grp, "colorAxis"),
                MarkersColorHex = ReadChildRgbHex(grp, "colorMarkers"),
                FirstColorHex = ReadChildRgbHex(grp, "colorFirst"),
                LastColorHex = ReadChildRgbHex(grp, "colorLast"),
                HighColorHex = ReadChildRgbHex(grp, "colorHigh"),
                LowColorHex = ReadChildRgbHex(grp, "colorLow"),
                Items = items
            });
        }
    }

    internal static (
        IReadOnlyList<ExcelSlicerReadInfo> Slicers,
        IReadOnlyList<ExcelTimelineReadInfo> Timelines,
        IReadOnlyList<SpreadsheetDrawingReadItem> Drawings,
        IReadOnlyList<OoxmlChartReadData> Charts,
        IReadOnlyList<ExtendedChartReadData> ExtendedCharts,
        IReadOnlyList<ExcelQueryTableReadInfo> QueryTables,
        IReadOnlyList<ExcelSmartArtReadInfo> SmartArtDiagrams,
        IReadOnlyList<ChartUserShapeModel> ChartUserShapes)
        ResolveWorksheetExtendedParts(
            string sheetPartPath,
            Dictionary<string, ZipArchiveEntry> entryMap,
            WorkbookExtendedLookupContext? cacheContext,
            ZipEntryBudget? budget)
    {
        string relsPath = BuildPartRelsPath(sheetPartPath);
        if (!entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry))
        {
            return (
                Array.Empty<ExcelSlicerReadInfo>(),
                Array.Empty<ExcelTimelineReadInfo>(),
                Array.Empty<SpreadsheetDrawingReadItem>(),
                Array.Empty<OoxmlChartReadData>(),
                Array.Empty<ExtendedChartReadData>(),
                Array.Empty<ExcelQueryTableReadInfo>(),
                Array.Empty<ExcelSmartArtReadInfo>(),
                Array.Empty<ChartUserShapeModel>());
        }

        string sheetDir = GetPartDirectory(sheetPartPath);
        List<ExcelSlicerReadInfo>? slicers = null;
        List<ExcelTimelineReadInfo>? timelines = null;
        List<SpreadsheetDrawingReadItem>? drawings = null;
        List<OoxmlChartReadData>? charts = null;
        List<ExtendedChartReadData>? extendedCharts = null;
        List<ExcelQueryTableReadInfo>? queryTables = null;
        List<ExcelSmartArtReadInfo>? smartArtDiagrams = null;
        List<ChartUserShapeModel>? chartUserShapes = null;

        using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
        XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
        foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            string resolvedPart = OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);
            if (!entryMap.TryGetValue(resolvedPart, out ZipArchiveEntry? partEntry)) continue;

            if (type.EndsWith("/slicer", StringComparison.OrdinalIgnoreCase))
            {
                slicers ??= new List<ExcelSlicerReadInfo>();
                ParseSlicersPart(partEntry, cacheContext, slicers, budget);
            }
            else if (type.EndsWith("/timeline", StringComparison.OrdinalIgnoreCase))
            {
                timelines ??= new List<ExcelTimelineReadInfo>();
                ParseTimelinesPart(partEntry, cacheContext, timelines, budget);
            }
            else if (type.EndsWith("/drawing", StringComparison.OrdinalIgnoreCase))
            {
                drawings ??= new List<SpreadsheetDrawingReadItem>();
                charts ??= new List<OoxmlChartReadData>();
                extendedCharts ??= new List<ExtendedChartReadData>();
                smartArtDiagrams ??= new List<ExcelSmartArtReadInfo>();
                chartUserShapes ??= new List<ChartUserShapeModel>();
                ParseDrawingPart(
                    resolvedPart, partEntry, entryMap, drawings, charts, extendedCharts,
                    smartArtDiagrams, chartUserShapes, budget);
            }
            else if (type.EndsWith("/queryTable", StringComparison.OrdinalIgnoreCase))
            {
                queryTables ??= new List<ExcelQueryTableReadInfo>();
                ExcelQueryTableReadInfo? qt = ParseQueryTablePart(resolvedPart, partEntry, budget);
                if (qt is not null) queryTables.Add(qt);
            }
        }

        return (
            slicers is not null ? slicers : Array.Empty<ExcelSlicerReadInfo>(),
            timelines is not null ? timelines : Array.Empty<ExcelTimelineReadInfo>(),
            drawings is not null ? drawings : Array.Empty<SpreadsheetDrawingReadItem>(),
            charts is not null ? charts : Array.Empty<OoxmlChartReadData>(),
            extendedCharts is not null ? extendedCharts : Array.Empty<ExtendedChartReadData>(),
            queryTables is not null ? queryTables : Array.Empty<ExcelQueryTableReadInfo>(),
            smartArtDiagrams is not null ? smartArtDiagrams : Array.Empty<ExcelSmartArtReadInfo>(),
            chartUserShapes is not null ? chartUserShapes : Array.Empty<ChartUserShapeModel>());
    }

    private static void ParseSlicersPart(
        ZipArchiveEntry entry,
        WorkbookExtendedLookupContext? cacheContext,
        List<ExcelSlicerReadInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement sl in doc.Descendants().Where(e => e.Name.LocalName == "slicer"))
        {
            string name = ((string?)sl.Attribute("name") ?? string.Empty).Trim();
            string cacheName = ((string?)sl.Attribute("cache") ?? string.Empty).Trim();
            ParsedSlicerCacheInfo? cache = null;
            if (cacheContext is not null && !string.IsNullOrEmpty(cacheName))
            {
                cacheContext.SlicerCaches.TryGetValue(cacheName, out cache);
            }

            target.Add(new ExcelSlicerReadInfo
            {
                Name = name,
                CacheName = cacheName,
                Caption = (string?)sl.Attribute("caption"),
                SourceFieldName = cache?.SourceFieldName,
                TargetKind = cache?.TargetKind ?? ExcelSlicerTargetKind.PivotTable,
                PivotTableNames = cache?.PivotTableNames ?? Array.Empty<string>(),
                TableId = cache?.TableId,
                TableColumnIndex1Based = cache?.TableColumnIndex1Based,
                ColumnCount = TryParseInt((string?)sl.Attribute("columnCount")) ?? 1,
                ShowCaption = !IsXmlExplicitFalse((string?)sl.Attribute("showCaption")),
                RowHeightEmu = TryParseLong((string?)sl.Attribute("rowHeight")),
                StyleName = (string?)sl.Attribute("style"),
                SortOrder = cache?.SortOrder ?? ExcelSlicerSortOrder.Ascending,
                CrossFilter = cache?.CrossFilter ?? ExcelSlicerCrossFilter.ShowItemsWithDataAtTop,
                SelectedItemIndices = cache?.SelectedItemIndices ?? Array.Empty<int>()
            });
        }
    }

    private static void ParseTimelinesPart(
        ZipArchiveEntry entry,
        WorkbookExtendedLookupContext? cacheContext,
        List<ExcelTimelineReadInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement tl in doc.Descendants().Where(e => e.Name.LocalName == "timeline"))
        {
            string name = ((string?)tl.Attribute("name") ?? string.Empty).Trim();
            string cacheName = ((string?)tl.Attribute("cache") ?? string.Empty).Trim();
            ParsedTimelineCacheInfo? cache = null;
            if (cacheContext is not null && !string.IsNullOrEmpty(cacheName))
            {
                cacheContext.TimelineCaches.TryGetValue(cacheName, out cache);
            }

            target.Add(new ExcelTimelineReadInfo
            {
                Name = name,
                CacheName = cacheName,
                Caption = (string?)tl.Attribute("caption"),
                SourceFieldName = cache?.SourceFieldName,
                PivotTableNames = cache?.PivotTableNames ?? Array.Empty<string>(),
                Level = ParseTimelineLevel(TryParseInt((string?)tl.Attribute("level"))),
                SelectionLevel = ParseTimelineLevel(TryParseInt((string?)tl.Attribute("selectionLevel"))),
                ShowHeader = !IsXmlExplicitFalse((string?)tl.Attribute("showHeader")),
                ShowSelectionLabel = !IsXmlExplicitFalse((string?)tl.Attribute("showSelectionLabel")),
                ShowTimeLevel = !IsXmlExplicitFalse((string?)tl.Attribute("showTimeLevel")),
                ShowHorizontalScrollbar = !IsXmlExplicitFalse((string?)tl.Attribute("showHorizontalScrollbar")),
                StyleName = (string?)tl.Attribute("style"),
                SelectionStartDate = cache?.SelectionStartDate,
                SelectionEndDate = cache?.SelectionEndDate,
                BoundsStartDate = cache?.BoundsStartDate,
                BoundsEndDate = cache?.BoundsEndDate
            });
        }
    }

    private static void ParseDrawingPart(
        string drawingPartPath,
        ZipArchiveEntry drawingEntry,
        Dictionary<string, ZipArchiveEntry> entryMap,
        List<SpreadsheetDrawingReadItem> drawings,
        List<OoxmlChartReadData> charts,
        List<ExtendedChartReadData> extendedCharts,
        List<ExcelSmartArtReadInfo>? smartArts,
        List<ChartUserShapeModel>? chartUserShapes,
        ZipEntryBudget? budget)
    {
        Dictionary<string, (string Type, string TargetPart)> drawingRels = ReadInternalRelsMap(drawingPartPath, entryMap, budget);
        using Stream s = OpenBoundedEntryStream(drawingEntry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return;

        foreach (XElement anchor in root.Elements())
        {
            SpreadsheetAnchorKind anchorKind;
            switch (anchor.Name.LocalName)
            {
                case "twoCellAnchor": anchorKind = SpreadsheetAnchorKind.TwoCell; break;
                case "oneCellAnchor": anchorKind = SpreadsheetAnchorKind.OneCell; break;
                case "absoluteAnchor": anchorKind = SpreadsheetAnchorKind.Absolute; break;
                default: continue;
            }

            SpreadsheetTwoCellEditAs? editAs = anchorKind == SpreadsheetAnchorKind.TwoCell
                ? SpreadsheetDrawingsXmlWriter.ParseEditAs((string?)anchor.Attribute("editAs"))
                : null;

            XElement? fromEl = anchor.Elements().FirstOrDefault(e => e.Name.LocalName == "from");
            XElement? toEl = anchor.Elements().FirstOrDefault(e => e.Name.LocalName == "to");
            XElement? posEl = anchor.Elements().FirstOrDefault(e => e.Name.LocalName == "pos");
            XElement? extEl = anchor.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");

            int? fromCol = ParseAnchorCoord1Based(fromEl, "col");
            int? fromRow = ParseAnchorCoord1Based(fromEl, "row");
            long? fromColOff = ParseAnchorLongChild(fromEl, "colOff");
            long? fromRowOff = ParseAnchorLongChild(fromEl, "rowOff");
            int? toCol = ParseAnchorCoord1Based(toEl, "col");
            int? toRow = ParseAnchorCoord1Based(toEl, "row");
            long? toColOff = ParseAnchorLongChild(toEl, "colOff");
            long? toRowOff = ParseAnchorLongChild(toEl, "rowOff");
            long? posX = TryParseLong((string?)posEl?.Attribute("x"));
            long? posY = TryParseLong((string?)posEl?.Attribute("y"));
            long? widthEmu = TryParseLong((string?)extEl?.Attribute("cx"));
            long? heightEmu = TryParseLong((string?)extEl?.Attribute("cy"));

            XElement? obj = anchor.Elements().FirstOrDefault(e =>
                e.Name.LocalName is "sp" or "cxnSp" or "grpSp" or "pic" or "graphicFrame");
            if (obj is null) continue;

            SpreadsheetDrawingReadItem? parsed = ParseDrawingObject(
                obj, anchorKind, editAs, fromCol, fromRow, fromColOff, fromRowOff,
                toCol, toRow, toColOff, toRowOff, posX, posY, widthEmu, heightEmu,
                drawingRels, entryMap, charts, extendedCharts, smartArts, chartUserShapes, budget);
            if (parsed is not null)
            {
                drawings.Add(parsed);
            }
        }
    }

    private static SpreadsheetDrawingReadItem? ParseDrawingObject(
        XElement obj,
        SpreadsheetAnchorKind anchorKind,
        SpreadsheetTwoCellEditAs? editAs,
        int? fromCol,
        int? fromRow,
        long? fromColOff,
        long? fromRowOff,
        int? toCol,
        int? toRow,
        long? toColOff,
        long? toRowOff,
        long? posX,
        long? posY,
        long? widthEmu,
        long? heightEmu,
        Dictionary<string, (string Type, string TargetPart)> drawingRels,
        Dictionary<string, ZipArchiveEntry> entryMap,
        List<OoxmlChartReadData> charts,
        List<ExtendedChartReadData> extendedCharts,
        List<ExcelSmartArtReadInfo>? smartArts,
        List<ChartUserShapeModel>? chartUserShapes,
        ZipEntryBudget? budget)
    {
        string objName = obj.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name")?.Value ?? string.Empty;

        switch (obj.Name.LocalName)
        {
            case "sp":
            {
                XElement? spPr = obj.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
                string? prst = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom")?.Attribute("prst")?.Value;
                string? fillHex = ExtractSolidFillHex(spPr);
                XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
                string? lineHex = ExtractSolidFillHex(ln);
                string? text = ExtractDrawingText(obj.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"));
                return new SpreadsheetDrawingReadItem
                {
                    Kind = SpreadsheetDrawingItemKind.Shape,
                    Name = objName,
                    AnchorKind = anchorKind,
                    EditAs = editAs,
                    FromCol1Based = fromCol,
                    FromRow1Based = fromRow,
                    FromColOffEmu = fromColOff,
                    FromRowOffEmu = fromRowOff,
                    ToCol1Based = toCol,
                    ToRow1Based = toRow,
                    ToColOffEmu = toColOff,
                    ToRowOffEmu = toRowOff,
                    PosXEmu = posX,
                    PosYEmu = posY,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu,
                    PresetGeometry = prst,
                    Text = text,
                    FillColorHex = fillHex,
                    LineColorHex = lineHex
                };
            }

            case "cxnSp":
            {
                XElement? spPr = obj.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
                string? prst = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom")?.Attribute("prst")?.Value;
                XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
                string? lineHex = ExtractSolidFillHex(ln);
                bool headArrow = HasArrowEnd(ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "headEnd"));
                bool tailArrow = HasArrowEnd(ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "tailEnd"));
                return new SpreadsheetDrawingReadItem
                {
                    Kind = SpreadsheetDrawingItemKind.Connector,
                    Name = objName,
                    AnchorKind = anchorKind,
                    EditAs = editAs,
                    FromCol1Based = fromCol,
                    FromRow1Based = fromRow,
                    FromColOffEmu = fromColOff,
                    FromRowOffEmu = fromRowOff,
                    ToCol1Based = toCol,
                    ToRow1Based = toRow,
                    ToColOffEmu = toColOff,
                    ToRowOffEmu = toRowOff,
                    PosXEmu = posX,
                    PosYEmu = posY,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu,
                    PresetGeometry = prst,
                    LineColorHex = lineHex,
                    HasHeadArrow = headArrow,
                    HasTailArrow = tailArrow
                };
            }

            case "grpSp":
            {
                var children = new List<SpreadsheetDrawingReadItem>();
                foreach (XElement child in obj.Elements())
                {
                    if (child.Name.LocalName is not ("sp" or "cxnSp" or "grpSp" or "pic" or "graphicFrame"))
                        continue;
                    SpreadsheetDrawingReadItem? childItem = ParseDrawingObject(
                        child, anchorKind, editAs: null, null, null, null, null, null, null, null, null,
                        null, null, null, null, drawingRels, entryMap, charts, extendedCharts, smartArts, chartUserShapes, budget);
                    if (childItem is not null) children.Add(childItem);
                }

                return new SpreadsheetDrawingReadItem
                {
                    Kind = SpreadsheetDrawingItemKind.Group,
                    Name = objName,
                    AnchorKind = anchorKind,
                    EditAs = editAs,
                    FromCol1Based = fromCol,
                    FromRow1Based = fromRow,
                    FromColOffEmu = fromColOff,
                    FromRowOffEmu = fromRowOff,
                    ToCol1Based = toCol,
                    ToRow1Based = toRow,
                    ToColOffEmu = toColOff,
                    ToRowOffEmu = toRowOff,
                    PosXEmu = posX,
                    PosYEmu = posY,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu,
                    Children = children
                };
            }

            case "pic":
                return new SpreadsheetDrawingReadItem
                {
                    Kind = SpreadsheetDrawingItemKind.Image,
                    Name = objName,
                    AnchorKind = anchorKind,
                    EditAs = editAs,
                    FromCol1Based = fromCol,
                    FromRow1Based = fromRow,
                    FromColOffEmu = fromColOff,
                    FromRowOffEmu = fromRowOff,
                    ToCol1Based = toCol,
                    ToRow1Based = toRow,
                    ToColOffEmu = toColOff,
                    ToRowOffEmu = toRowOff,
                    PosXEmu = posX,
                    PosYEmu = posY,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu
                };

            case "graphicFrame":
            {
                if (obj.Descendants().Any(e => e.Name.LocalName == "relIds"))
                {
                    var smartArtItem = new SpreadsheetDrawingReadItem
                    {
                        Kind = SpreadsheetDrawingItemKind.SmartArt,
                        Name = objName,
                        AnchorKind = anchorKind,
                        EditAs = editAs,
                        FromCol1Based = fromCol,
                        FromRow1Based = fromRow,
                        FromColOffEmu = fromColOff,
                        FromRowOffEmu = fromRowOff,
                        ToCol1Based = toCol,
                        ToRow1Based = toRow,
                        ToColOffEmu = toColOff,
                        ToRowOffEmu = toRowOff,
                        PosXEmu = posX,
                        PosYEmu = posY,
                        WidthEmu = widthEmu,
                        HeightEmu = heightEmu
                    };
                    ExcelSmartArtReadInfo? smartArt = TryParseSmartArtGraphicFrame(
                        obj, objName, smartArtItem, drawingRels, entryMap, budget);
                    if (smartArt is not null)
                    {
                        smartArts?.Add(smartArt);
                    }
                    return smartArtItem;
                }

                XElement? chartRef = obj.Descendants().FirstOrDefault(e => e.Name.LocalName == "chart");
                bool isExtended = chartRef is not null &&
                    string.Equals(chartRef.Name.NamespaceName, ExtendedChartXmlWriter.ChartExNamespace, StringComparison.OrdinalIgnoreCase);
                string? relId = GetRelIdAttr(chartRef);
                if (!string.IsNullOrEmpty(relId) &&
                    drawingRels.TryGetValue(relId, out (string Type, string TargetPart) relTarget) &&
                    entryMap.TryGetValue(relTarget.TargetPart, out ZipArchiveEntry? chartEntry))
                {
                    using Stream cs = OpenBoundedEntryStream(chartEntry, budget);
                    XDocument chartDoc = OoxmlXmlSecurity.LoadSecureXDocument(cs);
                    if (isExtended || relTarget.Type.EndsWith("/chartEx", StringComparison.OrdinalIgnoreCase))
                    {
                        isExtended = true;
                        extendedCharts.Add(ExtendedChartXmlReader.Read(chartDoc));
                    }
                    else
                    {
                        OoxmlChartReadData parsedChart = OoxmlChartReader.Read(chartDoc);
                        charts.Add(parsedChart);
                        if (chartUserShapes is not null && !string.IsNullOrEmpty(parsedChart.UserShapesRelId))
                        {
                            IReadOnlyList<ChartUserShapeModel> shapes = TryReadChartUserShapes(
                                relTarget.TargetPart, parsedChart.UserShapesRelId, entryMap, budget);
                            if (shapes.Count > 0)
                            {
                                chartUserShapes.AddRange(shapes);
                            }
                        }
                    }
                }

                return new SpreadsheetDrawingReadItem
                {
                    Kind = isExtended ? SpreadsheetDrawingItemKind.ExtendedChart : SpreadsheetDrawingItemKind.Chart,
                    Name = objName,
                    AnchorKind = anchorKind,
                    EditAs = editAs,
                    FromCol1Based = fromCol,
                    FromRow1Based = fromRow,
                    FromColOffEmu = fromColOff,
                    FromRowOffEmu = fromRowOff,
                    ToCol1Based = toCol,
                    ToRow1Based = toRow,
                    ToColOffEmu = toColOff,
                    ToRowOffEmu = toRowOff,
                    PosXEmu = posX,
                    PosYEmu = posY,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu
                };
            }

            default:
                return null;
        }
    }

    internal static IReadOnlyList<ExcelChartSheetReadInfo> ParseChartSheets(
        List<(string Name, int SheetIndex, string PartPath, WorksheetVisibility Visibility)> chartSheetDefs,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (chartSheetDefs.Count == 0) return Array.Empty<ExcelChartSheetReadInfo>();

        var result = new List<ExcelChartSheetReadInfo>(chartSheetDefs.Count);
        for (int i = 0; i < chartSheetDefs.Count; i++)
        {
            (string name, int sheetIdx, string partPath, WorksheetVisibility visibility) = chartSheetDefs[i];
            string? tabColor = null;
            OoxmlChartReadData? chartData = null;
            ExtendedChartReadData? extChartData = null;

            if (entryMap.TryGetValue(partPath, out ZipArchiveEntry? csEntry))
            {
                using Stream s = OpenBoundedEntryStream(csEntry, budget);
                XDocument csDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                tabColor = ExcelStyleLookup.NormalizeOptionalRgbHex(
                    (string?)csDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "sheetPr")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "tabColor")?.Attribute("rgb"));

                Dictionary<string, (string Type, string TargetPart)> csRels = ReadInternalRelsMap(partPath, entryMap, budget);
                XElement? drawingEl = csDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "drawing");
                string? drawingRid = GetRelIdAttr(drawingEl);
                if (!string.IsNullOrEmpty(drawingRid) &&
                    csRels.TryGetValue(drawingRid, out var drawTarget) &&
                    entryMap.TryGetValue(drawTarget.TargetPart, out ZipArchiveEntry? drawEntry))
                {
                    var dummyDrawings = new List<SpreadsheetDrawingReadItem>();
                    var charts = new List<OoxmlChartReadData>();
                    var extCharts = new List<ExtendedChartReadData>();
                    ParseDrawingPart(
                        drawTarget.TargetPart, drawEntry, entryMap, dummyDrawings, charts, extCharts,
                        smartArts: null, chartUserShapes: null, budget);
                    if (charts.Count > 0) chartData = charts[0];
                    if (extCharts.Count > 0) extChartData = extCharts[0];
                }
            }

            result.Add(new ExcelChartSheetReadInfo
            {
                Name = name,
                SheetIndex = sheetIdx,
                PartPath = partPath,
                Visibility = visibility,
                TabColorHex = tabColor,
                Chart = chartData,
                ExtendedChart = extChartData
            });
        }

        return result;
    }
}
