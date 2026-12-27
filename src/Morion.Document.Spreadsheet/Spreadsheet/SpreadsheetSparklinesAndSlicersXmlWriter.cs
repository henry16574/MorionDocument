using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal sealed record WorkbookSlicerCacheRef(string RelId, bool IsTableSlicer);

internal static class SpreadsheetSparklinesAndSlicersXmlWriter
{
    internal static readonly XNamespace X14 = SpreadsheetX14XmlWriter.X14;
    internal static readonly XNamespace X15 = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/main";
    internal static readonly XNamespace Xm = SpreadsheetX14XmlWriter.Xm;

    internal const string SparklineGroupsExtUri = "{05C60535-1F16-4fd2-B633-F4F36F0B64E0}";
    internal const string WorksheetSlicerListExtUri = "{A8765BA9-456A-4dab-B4F3-ACF838C121DE}";
    internal const string WorkbookSlicerCachesX14ExtUri = "{B58B0392-4F1F-4190-BB64-5DF3571DCE5F}";
    internal const string WorkbookSlicerCachesX15ExtUri = "{177E0692-B777-409C-8B43-28E0922C94E7}";
    internal const string TableSlicerCacheExtUri = "{2F2917AC-EB37-4324-AD4E-5DD8C200BD13}";
    internal const string WorksheetTimelineRefsExtUri = "{7E03D99C-DC04-49d9-9315-930204A7B6E9}";
    internal const string WorkbookTimelineCacheRefsExtUri = "{962EF5D1-5CA2-4c93-8EF4-DBF5C05439D2}";

    internal const string RelSlicer = "http://schemas.microsoft.com/office/2007/relationships/slicer";
    internal const string RelSlicerCache = "http://schemas.microsoft.com/office/2007/relationships/slicerCache";
    internal const string RelTimeline = "http://schemas.microsoft.com/office/2011/relationships/timeline";
    internal const string RelTimelineCache = "http://schemas.microsoft.com/office/2011/relationships/timelineCache";

    internal const string CtSlicer = "application/vnd.ms-excel.slicer+xml";
    internal const string CtSlicerCache = "application/vnd.ms-excel.slicerCache+xml";
    internal const string CtTimeline = "application/vnd.ms-excel.timeline+xml";
    internal const string CtTimelineCache = "application/vnd.ms-excel.timelineCache+xml";

    internal static XElement? BuildSparklineGroupsExt(IReadOnlyList<ExcelSparklineGroupOptions> groups, XNamespace s)
    {
        if (groups.Count == 0) return null;

        var container = new XElement(X14 + "sparklineGroups",
            new XAttribute(XNamespace.Xmlns + "xm", Xm.NamespaceName));
        int validGroupCount = 0;

        for (int g = 0; g < groups.Count; g++)
        {
            ExcelSparklineGroupOptions opts = groups[g];
            if (opts.Items.Count == 0) continue;

            var grpEl = new XElement(X14 + "sparklineGroup");

            ExcelSparklineAxisScale minScale = opts.ManualMin.HasValue ? ExcelSparklineAxisScale.Custom : opts.MinAxisType;
            ExcelSparklineAxisScale maxScale = opts.ManualMax.HasValue ? ExcelSparklineAxisScale.Custom : opts.MaxAxisType;

            if (opts.ManualMax.HasValue && double.IsFinite(opts.ManualMax.Value))
                grpEl.Add(new XAttribute("manualMax", opts.ManualMax.Value.ToString("G17", CultureInfo.InvariantCulture)));
            if (opts.ManualMin.HasValue && double.IsFinite(opts.ManualMin.Value))
                grpEl.Add(new XAttribute("manualMin", opts.ManualMin.Value.ToString("G17", CultureInfo.InvariantCulture)));
            if (double.IsFinite(opts.LineWeightPt) && opts.LineWeightPt > 0.0 && Math.Abs(opts.LineWeightPt - 0.75) > 0.0001)
                grpEl.Add(new XAttribute("lineWeight", opts.LineWeightPt.ToString("G", CultureInfo.InvariantCulture)));
            if (opts.Type != ExcelSparklineType.Line)
                grpEl.Add(new XAttribute("type", opts.Type == ExcelSparklineType.Column ? "column" : "stacked"));
            if (!string.IsNullOrWhiteSpace(opts.DateAxisRange))
                grpEl.Add(new XAttribute("dateAxis", "1"));
            if (opts.DisplayEmptyCellsAs != ExcelSparklineEmptyCells.Gap)
                grpEl.Add(new XAttribute("displayEmptyCellsAs", opts.DisplayEmptyCellsAs == ExcelSparklineEmptyCells.Zero ? "zero" : "span"));
            if (opts.ShowMarkers) grpEl.Add(new XAttribute("markers", "1"));
            if (opts.ShowHigh) grpEl.Add(new XAttribute("high", "1"));
            if (opts.ShowLow) grpEl.Add(new XAttribute("low", "1"));
            if (opts.ShowFirst) grpEl.Add(new XAttribute("first", "1"));
            if (opts.ShowLast) grpEl.Add(new XAttribute("last", "1"));
            if (opts.ShowNegative) grpEl.Add(new XAttribute("negative", "1"));
            if (opts.DisplayXAxis) grpEl.Add(new XAttribute("displayXAxis", "1"));
            if (opts.DisplayHidden) grpEl.Add(new XAttribute("displayHidden", "1"));
            if (minScale != ExcelSparklineAxisScale.Individual)
                grpEl.Add(new XAttribute("minAxisType", MapAxisScale(minScale)));
            if (maxScale != ExcelSparklineAxisScale.Individual)
                grpEl.Add(new XAttribute("maxAxisType", MapAxisScale(maxScale)));
            if (opts.RightToLeft) grpEl.Add(new XAttribute("rightToLeft", "1"));

            // Strict x14:sparklineGroup child order:
            // colorSeries, colorNegative, colorAxis, colorMarkers, colorFirst, colorLast, colorHigh, colorLow, xm:f, x14:sparklines
            AddOptionalColor(grpEl, "colorSeries", opts.SeriesColorHex);
            AddOptionalColor(grpEl, "colorNegative", opts.NegativeColorHex);
            AddOptionalColor(grpEl, "colorAxis", opts.AxisColorHex);
            AddOptionalColor(grpEl, "colorMarkers", opts.MarkersColorHex);
            AddOptionalColor(grpEl, "colorFirst", opts.FirstColorHex);
            AddOptionalColor(grpEl, "colorLast", opts.LastColorHex);
            AddOptionalColor(grpEl, "colorHigh", opts.HighColorHex);
            AddOptionalColor(grpEl, "colorLow", opts.LowColorHex);

            if (!string.IsNullOrWhiteSpace(opts.DateAxisRange))
            {
                grpEl.Add(new XElement(Xm + "f",
                    ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                        SpreadsheetAnalyticsHelper.StripLeadingEquals(opts.DateAxisRange))));
            }

            var sparklinesEl = new XElement(X14 + "sparklines");
            for (int i = 0; i < opts.Items.Count; i++)
            {
                ExcelSparklineItem item = opts.Items[i];
                sparklinesEl.Add(new XElement(X14 + "sparkline",
                    new XElement(Xm + "f", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(item.Formula)),
                    new XElement(Xm + "sqref", item.LocationRef)));
            }
            grpEl.Add(sparklinesEl);
            container.Add(grpEl);
            validGroupCount++;
        }

        if (validGroupCount == 0) return null;

        return new XElement(s + "ext",
            new XAttribute("uri", SparklineGroupsExtUri),
            new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
            container);
    }

    internal static string? EmitWorksheetSlicers(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        IReadOnlyDictionary<string, (int CacheId, int TabId)> pivotLookup,
        IReadOnlyDictionary<string, int> tableIdLookup,
        ref int slicerPartCounter,
        ref int slicerCacheCounter,
        List<WorkbookSlicerCacheRef> workbookSlicerCaches,
        XNamespace s)
    {
        if (ws.Slicers.Count == 0) return null;

        slicerPartCounter++;
        string slicerPart = $"xl/slicers/slicer{slicerPartCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        var slicersRoot = new XElement(X14 + "slicers",
            new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName));

        for (int i = 0; i < ws.Slicers.Count; i++)
        {
            ExcelSlicerOptions opt = ws.Slicers[i];
            string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.Name) ? $"Slicer{slicerCacheCounter + 1}" : opt.Name.Trim());
            string cacheName = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.CacheName) ? $"Slicer_{cleanName}" : opt.CacheName.Trim());
            string sourceField = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.SourceFieldName) ? cleanName : opt.SourceFieldName.Trim());
            string caption = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.Caption) ? sourceField : opt.Caption.Trim());

            slicerCacheCounter++;
            string cachePart = $"xl/slicerCaches/slicerCache{slicerCacheCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            XDocument cacheDoc = BuildSlicerCacheXml(opt, cacheName, sourceField, pivotLookup, tableIdLookup, s);
            pkg.AddXmlPart(cachePart, cacheDoc, CtSlicerCache);

            string wbCacheRid = pkg.AddRelationship(
                "xl/workbook.xml",
                RelSlicerCache,
                $"slicerCaches/slicerCache{slicerCacheCounter.ToString(CultureInfo.InvariantCulture)}.xml");
            workbookSlicerCaches.Add(new WorkbookSlicerCacheRef(wbCacheRid, opt.TargetKind == ExcelSlicerTargetKind.Table));

            var slicerEl = new XElement(X14 + "slicer",
                new XAttribute("name", cleanName),
                new XAttribute("cache", cacheName),
                new XAttribute("caption", caption),
                new XAttribute("startItem", "0"),
                new XAttribute("columnCount", Math.Max(1, opt.ColumnCount).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("showCaption", opt.ShowCaption ? "1" : "0"),
                new XAttribute("style", string.IsNullOrWhiteSpace(opt.StyleName) ? "SlicerStyleLight1" : opt.StyleName.Trim()),
                new XAttribute("rowHeight", Math.Max(127000L, opt.RowHeightEmu).ToString(CultureInfo.InvariantCulture)));
            slicersRoot.Add(slicerEl);
        }

        pkg.AddXmlPart(slicerPart, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), slicersRoot), CtSlicer);
        return pkg.AddRelationship(
            sheetPart,
            RelSlicer,
            $"../slicers/slicer{slicerPartCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private static XDocument BuildSlicerCacheXml(
        ExcelSlicerOptions opt,
        string cacheName,
        string sourceField,
        IReadOnlyDictionary<string, (int CacheId, int TabId)> pivotLookup,
        IReadOnlyDictionary<string, int> tableIdLookup,
        XNamespace s)
    {
        var root = new XElement(X14 + "slicerCacheDefinition",
            new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
            new XAttribute("name", cacheName),
            new XAttribute("sourceName", sourceField));

        string sortOrder = opt.SortOrder == ExcelSlicerSortOrder.Descending ? "descending" : "ascending";
        string crossFilter = MapCrossFilter(opt.CrossFilter);

        if (opt.TargetKind == ExcelSlicerTargetKind.Table)
        {
            int tableId = 1;
            if (!string.IsNullOrWhiteSpace(opt.TargetName) && tableIdLookup.TryGetValue(opt.TargetName.Trim(), out int resolvedTableId))
            {
                tableId = resolvedTableId;
            }

            // Strict schema: x14:extLst contains x:ext (2006 main ns) wrapping x15:tableSlicerCache.
            root.Add(new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));
            root.Add(new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName));
            root.Add(new XElement(X14 + "extLst",
                new XElement(s + "ext",
                    new XAttribute("uri", TableSlicerCacheExtUri),
                    new XElement(X15 + "tableSlicerCache",
                        new XAttribute("tableId", tableId.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("column", Math.Max(1, opt.TableColumnIndex1Based).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("sortOrder", sortOrder),
                        new XAttribute("crossFilter", crossFilter)))));
        }
        else
        {
            int pivotCacheId = 1;
            int tabId = 1;
            string pivotName = string.IsNullOrWhiteSpace(opt.TargetName) ? "PivotTable1" : opt.TargetName.Trim();
            if (pivotLookup.TryGetValue(pivotName, out (int CacheId, int TabId) ptInfo))
            {
                pivotCacheId = ptInfo.CacheId;
                tabId = ptInfo.TabId;
            }

            root.Add(new XElement(X14 + "pivotTables",
                new XElement(X14 + "pivotTable",
                    new XAttribute("tabId", tabId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(pivotName)))));

            var selectedSet = new HashSet<int>(opt.SelectedItemIndices);
            int maxSel = -1;
            foreach (int idx in opt.SelectedItemIndices)
                if (idx > maxSel) maxSel = idx;
            int itemCount = Math.Max(opt.TotalItemCount, maxSel + 1);
            if (itemCount <= 0) itemCount = 1;

            var itemsEl = new XElement(X14 + "items",
                new XAttribute("count", itemCount.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < itemCount; i++)
            {
                bool selected = selectedSet.Count == 0 || selectedSet.Contains(i);
                var itemEl = new XElement(X14 + "i", new XAttribute("x", i.ToString(CultureInfo.InvariantCulture)));
                if (selected) itemEl.Add(new XAttribute("s", "1"));
                itemsEl.Add(itemEl);
            }

            root.Add(new XElement(X14 + "data",
                new XElement(X14 + "tabular",
                    new XAttribute("pivotCacheId", pivotCacheId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("sortOrder", sortOrder),
                    new XAttribute("crossFilter", crossFilter),
                    itemsEl)));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static string? EmitWorksheetTimelines(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        IReadOnlyDictionary<string, (int CacheId, int TabId)> pivotLookup,
        ref int timelinePartCounter,
        ref int timelineCacheCounter,
        List<string> workbookTimelineCacheRelIds)
    {
        if (ws.Timelines.Count == 0) return null;

        timelinePartCounter++;
        string timelinePart = $"xl/timelines/timeline{timelinePartCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        var timelinesRoot = new XElement(X15 + "timelines",
            new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName));

        for (int i = 0; i < ws.Timelines.Count; i++)
        {
            ExcelTimelineOptions opt = ws.Timelines[i];
            string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.Name) ? $"Timeline{timelineCacheCounter + 1}" : opt.Name.Trim());
            string cacheName = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.CacheName) ? $"NativeTimeline_{cleanName}" : opt.CacheName.Trim());
            string sourceField = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.SourceFieldName) ? "Date" : opt.SourceFieldName.Trim());
            string caption = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(opt.Caption) ? sourceField : opt.Caption.Trim());

            timelineCacheCounter++;
            string cachePart = $"xl/timelineCaches/timelineCache{timelineCacheCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            XDocument cacheDoc = BuildTimelineCacheXml(opt, cacheName, sourceField, pivotLookup);
            pkg.AddXmlPart(cachePart, cacheDoc, CtTimelineCache);

            string wbCacheRid = pkg.AddRelationship(
                "xl/workbook.xml",
                RelTimelineCache,
                $"timelineCaches/timelineCache{timelineCacheCounter.ToString(CultureInfo.InvariantCulture)}.xml");
            workbookTimelineCacheRelIds.Add(wbCacheRid);

            var tlEl = new XElement(X15 + "timeline",
                new XAttribute("name", cleanName),
                new XAttribute("cache", cacheName),
                new XAttribute("caption", caption),
                new XAttribute("showHeader", opt.ShowHeader ? "1" : "0"),
                new XAttribute("showSelectionLabel", opt.ShowSelectionLabel ? "1" : "0"),
                new XAttribute("showTimeLevel", opt.ShowTimeLevel ? "1" : "0"),
                new XAttribute("showHorizontalScrollbar", opt.ShowHorizontalScrollbar ? "1" : "0"),
                new XAttribute("level", ((int)opt.Level).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("selectionLevel", ((int)opt.SelectionLevel).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("style", string.IsNullOrWhiteSpace(opt.StyleName) ? "TimeSlicerStyleLight1" : opt.StyleName.Trim()));
            timelinesRoot.Add(tlEl);
        }

        pkg.AddXmlPart(timelinePart, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), timelinesRoot), CtTimeline);
        return pkg.AddRelationship(
            sheetPart,
            RelTimeline,
            $"../timelines/timeline{timelinePartCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private static XDocument BuildTimelineCacheXml(
        ExcelTimelineOptions opt,
        string cacheName,
        string sourceField,
        IReadOnlyDictionary<string, (int CacheId, int TabId)> pivotLookup)
    {
        int pivotCacheId = 1;
        int tabId = 1;
        string pivotName = string.IsNullOrWhiteSpace(opt.TargetPivotTableName) ? "PivotTable1" : opt.TargetPivotTableName.Trim();
        if (pivotLookup.TryGetValue(pivotName, out (int CacheId, int TabId) ptInfo))
        {
            pivotCacheId = ptInfo.CacheId;
            tabId = ptInfo.TabId;
        }

        DateTime boundsStart = opt.BoundsStartDate ?? opt.SelectionStartDate ?? new DateTime(2026, 1, 1);
        DateTime boundsEnd = opt.BoundsEndDate ?? opt.SelectionEndDate ?? new DateTime(2026, 12, 31);
        if (boundsEnd < boundsStart) boundsEnd = boundsStart;

        var stateEl = new XElement(X15 + "state",
            new XAttribute("singleRangeFilterState", "1"),
            new XAttribute("minimalRefreshVersion", "5"),
            new XAttribute("lastRefreshVersion", "5"),
            new XAttribute("pivotCacheId", pivotCacheId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("filterType", "dateBetween"),
            new XAttribute("filterId", "0"),
            new XAttribute("filterTabId", tabId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("filterPivotName", OoxmlXmlSecurity.StripInvalidXmlChars(pivotName)));

        // Strict x15:state child order: selection (0..1), bounds (1..1)
        if (opt.SelectionStartDate.HasValue && opt.SelectionEndDate.HasValue)
        {
            DateTime selStart = opt.SelectionStartDate.Value;
            DateTime selEnd = opt.SelectionEndDate.Value < selStart ? selStart : opt.SelectionEndDate.Value;
            stateEl.Add(new XElement(X15 + "selection",
                new XAttribute("startDate", selStart.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
                new XAttribute("endDate", selEnd.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))));
        }

        stateEl.Add(new XElement(X15 + "bounds",
            new XAttribute("startDate", boundsStart.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
            new XAttribute("endDate", boundsEnd.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))));

        var root = new XElement(X15 + "timelineCacheDefinition",
            new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName),
            new XAttribute("name", cacheName),
            new XAttribute("sourceName", sourceField),
            new XElement(X15 + "pivotTables",
                new XElement(X15 + "pivotTable",
                    new XAttribute("tabId", tabId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(pivotName)))),
            stateEl);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XElement BuildWorksheetSlicerListExt(string slicerPartRelId, XNamespace s, XNamespace r) =>
        new(s + "ext",
            new XAttribute("uri", WorksheetSlicerListExtUri),
            new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
            new XElement(X14 + "slicerList",
                new XElement(X14 + "slicer", new XAttribute(r + "id", slicerPartRelId))));

    internal static XElement BuildWorksheetTimelineRefsExt(string timelinePartRelId, XNamespace s, XNamespace r) =>
        new(s + "ext",
            new XAttribute("uri", WorksheetTimelineRefsExtUri),
            new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName),
            new XElement(X15 + "timelineRefs",
                new XElement(X15 + "timelineRef", new XAttribute(r + "id", timelinePartRelId))));

    internal static XElement? BuildWorkbookExtLst(
        List<WorkbookSlicerCacheRef> slicerCaches,
        List<string> timelineCacheRelIds,
        XNamespace s,
        XNamespace r)
    {
        if (slicerCaches.Count == 0 && timelineCacheRelIds.Count == 0)
        {
            return null;
        }

        var extLst = new XElement(s + "extLst");

        var pivotSlicerCaches = new List<string>();
        var tableSlicerCaches = new List<string>();
        for (int i = 0; i < slicerCaches.Count; i++)
        {
            if (slicerCaches[i].IsTableSlicer) tableSlicerCaches.Add(slicerCaches[i].RelId);
            else pivotSlicerCaches.Add(slicerCaches[i].RelId);
        }

        if (pivotSlicerCaches.Count > 0)
        {
            var sc = new XElement(X14 + "slicerCaches");
            for (int i = 0; i < pivotSlicerCaches.Count; i++)
                sc.Add(new XElement(X14 + "slicerCache", new XAttribute(r + "id", pivotSlicerCaches[i])));
            extLst.Add(new XElement(s + "ext",
                new XAttribute("uri", WorkbookSlicerCachesX14ExtUri),
                new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                sc));
        }

        if (tableSlicerCaches.Count > 0)
        {
            var sc15 = new XElement(X15 + "slicerCaches");
            for (int i = 0; i < tableSlicerCaches.Count; i++)
                sc15.Add(new XElement(X14 + "slicerCache", new XAttribute(r + "id", tableSlicerCaches[i])));
            extLst.Add(new XElement(s + "ext",
                new XAttribute("uri", WorkbookSlicerCachesX15ExtUri),
                new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "x14", X14.NamespaceName),
                sc15));
        }

        if (timelineCacheRelIds.Count > 0)
        {
            var tc = new XElement(X15 + "timelineCacheRefs");
            for (int i = 0; i < timelineCacheRelIds.Count; i++)
                tc.Add(new XElement(X15 + "timelineCacheRef", new XAttribute(r + "id", timelineCacheRelIds[i])));
            extLst.Add(new XElement(s + "ext",
                new XAttribute("uri", WorkbookTimelineCacheRefsExtUri),
                new XAttribute(XNamespace.Xmlns + "x15", X15.NamespaceName),
                tc));
        }

        return extLst;
    }

    private static void AddOptionalColor(XElement parent, string localName, string? colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex)) return;
        parent.Add(new XElement(X14 + localName, new XAttribute("rgb", DocumentColor.NormalizeArgbHex(colorHex))));
    }

    private static string MapAxisScale(ExcelSparklineAxisScale scale) => scale switch
    {
        ExcelSparklineAxisScale.Group => "group",
        ExcelSparklineAxisScale.Custom => "custom",
        _ => "individual"
    };

    private static string MapCrossFilter(ExcelSlicerCrossFilter crossFilter) => crossFilter switch
    {
        ExcelSlicerCrossFilter.None => "none",
        ExcelSlicerCrossFilter.ShowItemsWithNoData => "showItemsWithNoData",
        _ => "showItemsWithDataAtTop"
    };
}
