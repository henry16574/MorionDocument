using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Core;
using Morion.Document.Diagrams;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetAdvancedPartsXmlWriter
{
    internal static readonly XNamespace Xne = "http://schemas.microsoft.com/office/excel/2006/main";
    internal static readonly XNamespace Xnsv = "http://schemas.microsoft.com/office/spreadsheetml/2019/namedsheetviews";
    internal static readonly XNamespace Dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    internal const string RelXmlMaps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/xmlMaps";
    internal const string RelSingleCellTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tableSingleCells";
    internal const string RelSortMap = "http://schemas.microsoft.com/office/2006/relationships/wsSortMap";
    internal const string RelVolatileDependencies = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/volatileDependencies";
    internal const string RelNamedSheetView = "http://schemas.microsoft.com/office/2019/04/relationships/namedSheetView";
    internal const string RelPrinterSettings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/printerSettings";
    internal const string RelOleObject = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject";
    internal const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";

    internal const string CtXmlMaps = "application/xml";
    internal const string CtSingleCellTable = "application/vnd.openxmlformats-officedocument.spreadsheetml.tableSingleCells+xml";
    internal const string CtSortMap = "application/vnd.ms-excel.wsSortMap+xml";
    internal const string CtVolatileDependencies = "application/vnd.openxmlformats-officedocument.spreadsheetml.volatileDependencies+xml";
    internal const string CtNamedSheetViews = "application/vnd.ms-excel.namedsheetviews+xml";
    internal const string CtPrinterSettings = "application/vnd.openxmlformats-officedocument.spreadsheetml.printerSettings";
    internal const string CtOleObject = "application/vnd.openxmlformats-officedocument.oleObject";
    internal const string CtChart = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    internal const string DiagramUri = "http://schemas.openxmlformats.org/drawingml/2006/diagram";

    #region Thumbnail, XmlMaps, VolatileDependencies

    internal static void EmitThumbnailIfPresent(WorkbookBuilder workbook, OpcPackageWriter pkg)
    {
        if (workbook.ThumbnailBytesConfig is not { Length: > 0 } thumbBytes)
        {
            return;
        }

        string partPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(thumbBytes, out string contentType);
        string ext = Path.GetExtension(partPath).TrimStart('.');
        pkg.AddBinaryPart(partPath, thumbBytes, ext, contentType);
        pkg.AddRelationship(string.Empty, OoxmlThumbnailCodec.ThumbnailRelType, partPath);
    }

    internal static void EmitXmlMappings(ExcelXmlMappingsOptions? mappings, OpcPackageWriter pkg, XNamespace s)
    {
        if (mappings is null || (mappings.Schemas.Count == 0 && mappings.Maps.Count == 0))
        {
            return;
        }

        XDocument doc = BuildXmlMappingsXml(mappings, s);
        pkg.AddXmlPart("xl/xmlMaps.xml", doc, CtXmlMaps);
        pkg.AddRelationship("xl/workbook.xml", RelXmlMaps, "xmlMaps.xml");
    }

    internal static XDocument BuildXmlMappingsXml(ExcelXmlMappingsOptions mappings, XNamespace s)
    {
        var root = new XElement(s + "MapInfo",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute("SelectionNamespaces", OoxmlXmlSecurity.StripInvalidXmlChars(mappings.SelectionNamespaces ?? string.Empty)));

        for (int i = 0; i < mappings.Schemas.Count; i++)
        {
            ExcelXmlSchemaOptions sch = mappings.Schemas[i];
            var schEl = new XElement(s + "Schema",
                new XAttribute("ID", OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(sch.Id) ? $"Schema{i + 1}" : sch.Id.Trim())));
            if (!string.IsNullOrWhiteSpace(sch.SchemaRef))
                schEl.Add(new XAttribute("SchemaRef", OoxmlXmlSecurity.StripInvalidXmlChars(sch.SchemaRef.Trim())));
            if (!string.IsNullOrWhiteSpace(sch.Namespace))
                schEl.Add(new XAttribute("Namespace", OoxmlXmlSecurity.StripInvalidXmlChars(sch.Namespace.Trim())));
            if (!string.IsNullOrWhiteSpace(sch.SchemaXml))
            {
                using var ms = new MemoryStream(Utf8NoBom.GetBytes(sch.SchemaXml), writable: false);
                XDocument parsedXsd = OoxmlXmlSecurity.LoadSecureXDocument(ms);
                if (parsedXsd.Root is not null)
                {
                    schEl.Add(new XElement(parsedXsd.Root));
                }
            }
            root.Add(schEl);
        }

        for (int i = 0; i < mappings.Maps.Count; i++)
        {
            ExcelXmlMapOptions m = mappings.Maps[i];
            int mapId = m.Id > 0 ? m.Id : i + 1;
            root.Add(new XElement(s + "Map",
                new XAttribute("ID", mapId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("Name", OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(m.Name) ? $"Map{mapId}" : m.Name.Trim())),
                new XAttribute("RootElement", OoxmlXmlSecurity.StripInvalidXmlChars(m.RootElement.Trim())),
                new XAttribute("SchemaID", OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(m.SchemaId) ? "Schema1" : m.SchemaId.Trim())),
                new XAttribute("ShowImportExportValidationErrors", m.ShowImportExportValidationErrors ? "1" : "0"),
                new XAttribute("AutoFit", m.AutoFit ? "1" : "0"),
                new XAttribute("Append", m.Append ? "1" : "0"),
                new XAttribute("PreserveSortAFLayout", m.PreserveSortAutoFilterLayout ? "1" : "0"),
                new XAttribute("PreserveFormat", m.PreserveFormat ? "1" : "0")));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static void EmitVolatileDependencies(ExcelVolatileDependenciesOptions? options, OpcPackageWriter pkg, XNamespace s)
    {
        if (options is null || options.Types.Count == 0)
        {
            return;
        }

        XDocument doc = BuildVolatileDependenciesXml(options, s);
        pkg.AddXmlPart("xl/volatileDependencies.xml", doc, CtVolatileDependencies);
        pkg.AddRelationship("xl/workbook.xml", RelVolatileDependencies, "volatileDependencies.xml");
    }

    internal static XDocument BuildVolatileDependenciesXml(ExcelVolatileDependenciesOptions options, XNamespace s)
    {
        var root = new XElement(s + "volTypes",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));

        for (int t = 0; t < options.Types.Count; t++)
        {
            ExcelVolatileTypeOptions vt = options.Types[t];
            var vtEl = new XElement(s + "volType",
                new XAttribute("type", vt.Type == ExcelVolatileDependencyType.OlapFunctions ? "olapFunctions" : "realTimeData"));

            for (int m = 0; m < vt.Mains.Count; m++)
            {
                ExcelVolatileMainOptions main = vt.Mains[m];
                var mainEl = new XElement(s + "main",
                    new XAttribute("first", OoxmlXmlSecurity.StripInvalidXmlChars(main.First)));

                for (int tpIdx = 0; tpIdx < main.Topics.Count; tpIdx++)
                {
                    ExcelVolatileTopicOptions tp = main.Topics[tpIdx];
                    var tpEl = new XElement(s + "tp",
                        new XAttribute("t", MapVolatileValueType(tp.ValueType)),
                        new XElement(s + "v", OoxmlXmlSecurity.StripInvalidXmlChars(tp.Value ?? string.Empty)));

                    // Strict CT_VolTopic sequence: v (1..1), stp (0..*), tr (1..*)
                    for (int stp = 0; stp < tp.Subtopics.Count; stp++)
                    {
                        tpEl.Add(new XElement(s + "stp", OoxmlXmlSecurity.StripInvalidXmlChars(tp.Subtopics[stp] ?? string.Empty)));
                    }

                    if (tp.References.Count == 0)
                    {
                        tpEl.Add(new XElement(s + "tr", new XAttribute("r", "A1"), new XAttribute("s", "1")));
                    }
                    else
                    {
                        for (int rIdx = 0; rIdx < tp.References.Count; rIdx++)
                        {
                            ExcelVolatileTopicRef tr = tp.References[rIdx];
                            tpEl.Add(new XElement(s + "tr",
                                new XAttribute("r", tr.CellRef.Trim().ToUpperInvariant()),
                                new XAttribute("s", Math.Max(1, tr.SheetId).ToString(CultureInfo.InvariantCulture))));
                        }
                    }

                    mainEl.Add(tpEl);
                }

                vtEl.Add(mainEl);
            }

            root.Add(vtEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    #endregion

    #region Worksheet-Linked Parts (SingleCellTable, SortMap, NamedSheetViews, PrinterSettings, OleObjects)

    internal static void EmitWorksheetSingleCellTable(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int singleCellTableCounter,
        XNamespace s)
    {
        if (ws.SingleCellTables.Count == 0) return;

        singleCellTableCounter++;
        string partPath = $"xl/tables/tableSingleCells{singleCellTableCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        var root = new XElement(s + "singleXmlCells",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));

        for (int i = 0; i < ws.SingleCellTables.Count; i++)
        {
            ExcelSingleCellTableEntryOptions entry = ws.SingleCellTables[i];
            int id = entry.Id > 0 ? entry.Id : i + 1;
            (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(entry.CellRef);
            string cellRef = SpreadsheetReferenceHelper.ToCellRef(r1, c1);
            string uniqueName = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(entry.UniqueName) ? $"Field{id}" : entry.UniqueName.Trim());
            string dataType = string.IsNullOrWhiteSpace(entry.XmlDataType) ? "string" : entry.XmlDataType.Trim();

            root.Add(new XElement(s + "singleXmlCell",
                new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("r", cellRef),
                new XAttribute("connectionId", Math.Max(0, entry.ConnectionId).ToString(CultureInfo.InvariantCulture)),
                new XElement(s + "xmlCellPr",
                    new XAttribute("id", "1"),
                    new XAttribute("uniqueName", uniqueName),
                    new XElement(s + "xmlPr",
                        new XAttribute("mapId", Math.Max(1, entry.MapId).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("xpath", OoxmlXmlSecurity.StripInvalidXmlChars(entry.XPath.Trim())),
                        new XAttribute("xmlDataType", dataType)))));
        }

        pkg.AddXmlPart(partPath, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root), CtSingleCellTable);
        pkg.AddRelationship(
            sheetPart,
            RelSingleCellTable,
            $"../tables/tableSingleCells{singleCellTableCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    internal static void EmitWorksheetSortMap(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int sortMapCounter)
    {
        if (ws.SortMapConfig is not { } sm || (sm.RowMappings.Count == 0 && sm.ColumnMappings.Count == 0))
            return;

        sortMapCounter++;
        string partPath = $"xl/sortMap{sortMapCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        var root = new XElement(Xne + "worksheetSortMap",
            new XAttribute(XNamespace.Xmlns + "xne", Xne.NamespaceName));

        if (sm.RowMappings.Count > 0)
        {
            var rsm = new XElement(Xne + "rowSortMap",
                new XAttribute("ref", string.IsNullOrWhiteSpace(sm.RowRef) ? "A1" : SpreadsheetAnalyticsHelper.NormalizeRangeRef(sm.RowRef)),
                new XAttribute("count", sm.RowMappings.Count.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < sm.RowMappings.Count; i++)
            {
                rsm.Add(new XElement(Xne + "row",
                    new XAttribute("newVal", sm.RowMappings[i].NewVal.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("oldVal", sm.RowMappings[i].OldVal.ToString(CultureInfo.InvariantCulture))));
            }
            root.Add(rsm);
        }

        if (sm.ColumnMappings.Count > 0)
        {
            var csm = new XElement(Xne + "colSortMap",
                new XAttribute("ref", string.IsNullOrWhiteSpace(sm.ColumnRef) ? "A1" : SpreadsheetAnalyticsHelper.NormalizeRangeRef(sm.ColumnRef)),
                new XAttribute("count", sm.ColumnMappings.Count.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < sm.ColumnMappings.Count; i++)
            {
                csm.Add(new XElement(Xne + "col",
                    new XAttribute("newVal", sm.ColumnMappings[i].NewVal.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("oldVal", sm.ColumnMappings[i].OldVal.ToString(CultureInfo.InvariantCulture))));
            }
            root.Add(csm);
        }

        pkg.AddXmlPart(partPath, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root), CtSortMap);
        pkg.AddRelationship(
            sheetPart,
            RelSortMap,
            $"../sortMap{sortMapCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    internal static void EmitWorksheetNamedSheetViews(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int namedSheetViewCounter)
    {
        if (ws.NamedSheetViews.Count == 0) return;

        namedSheetViewCounter++;
        string partPath = $"xl/namedSheetViews/namedSheetView{namedSheetViewCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        var root = new XElement(Xnsv + "namedSheetViews",
            new XAttribute(XNamespace.Xmlns + "xnsv", Xnsv.NamespaceName));

        for (int i = 0; i < ws.NamedSheetViews.Count; i++)
        {
            ExcelNamedSheetViewOptions view = ws.NamedSheetViews[i];
            string viewId = NormalizeUppercaseBracedGuid(view.Id, $"nsv:{ws.Name}:{i}:{view.Name}");
            var viewEl = new XElement(Xnsv + "namedSheetView",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(view.Name.Trim())),
                new XAttribute("id", viewId));

            for (int f = 0; f < view.Filters.Count; f++)
            {
                ExcelNamedSheetViewFilterOptions flt = view.Filters[f];
                string filterId = NormalizeUppercaseBracedGuid(flt.FilterId, $"nsvflt:{ws.Name}:{i}:{f}:{flt.Ref}");
                var fltEl = new XElement(Xnsv + "nsvFilter",
                    new XAttribute("filterId", filterId));
                if (!string.IsNullOrWhiteSpace(flt.Ref))
                    fltEl.Add(new XAttribute("ref", SpreadsheetAnalyticsHelper.NormalizeRangeRef(flt.Ref)));
                if (flt.TableId.HasValue && flt.TableId.Value > 0)
                    fltEl.Add(new XAttribute("tableId", flt.TableId.Value.ToString(CultureInfo.InvariantCulture)));

                for (int c = 0; c < flt.ColumnFilters.Count; c++)
                {
                    ExcelNamedSheetViewColumnFilterOptions cf = flt.ColumnFilters[c];
                    string colFilterId = NormalizeUppercaseBracedGuid(cf.Id, $"nsvcol:{ws.Name}:{i}:{f}:{c}:{cf.ColumnId}");
                    string colIdStr = Math.Max(0, cf.ColumnId).ToString(CultureInfo.InvariantCulture);
                    var innerFilter = new XElement(Xnsv + "filter", new XAttribute("colId", colIdStr));
                    if (cf.HiddenButton) innerFilter.Add(new XAttribute("hiddenButton", "1"));
                    if (!cf.ShowButton) innerFilter.Add(new XAttribute("showButton", "0"));

                    fltEl.Add(new XElement(Xnsv + "columnFilter",
                        new XAttribute("colId", colIdStr),
                        new XAttribute("id", colFilterId),
                        innerFilter));
                }

                viewEl.Add(fltEl);
            }

            root.Add(viewEl);
        }

        pkg.AddXmlPart(partPath, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root), CtNamedSheetViews);
        pkg.AddRelationship(
            sheetPart,
            RelNamedSheetView,
            $"../namedSheetViews/namedSheetView{namedSheetViewCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    internal static string? EmitPrinterSettingsIfPresent(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int printerSettingsCounter)
    {
        if (ws.PageSetupConfig.PrinterSettingsBytes is not { Length: > 0 } bytes)
        {
            return null;
        }

        printerSettingsCounter++;
        string partPath = $"xl/printerSettings/printerSettings{printerSettingsCounter.ToString(CultureInfo.InvariantCulture)}.bin";
        pkg.AddBinaryPart(partPath, bytes);
        pkg.AddOverrideContentType("/" + partPath, CtPrinterSettings);
        return pkg.AddRelationship(
            sheetPart,
            RelPrinterSettings,
            $"../printerSettings/printerSettings{printerSettingsCounter.ToString(CultureInfo.InvariantCulture)}.bin");
    }

    internal static XElement? EmitOleObjectsElement(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int oleObjectCounter,
        XNamespace s,
        XNamespace r)
    {
        if (ws.OleObjects.Count == 0) return null;

        var container = new XElement(s + "oleObjects");
        uint nextShapeId = 1025;
        for (int i = 0; i < ws.OleObjects.Count; i++)
        {
            ExcelOleObjectOptions ole = ws.OleObjects[i];
            oleObjectCounter++;
            string partPath = $"xl/embeddings/oleObject{oleObjectCounter.ToString(CultureInfo.InvariantCulture)}.bin";
            string ct = string.IsNullOrWhiteSpace(ole.ContentType) ? CtOleObject : ole.ContentType.Trim();
            pkg.AddBinaryPart(partPath, ole.PayloadBytes);
            pkg.AddOverrideContentType("/" + partPath, ct);
            string rid = pkg.AddRelationship(
                sheetPart,
                RelOleObject,
                $"../embeddings/oleObject{oleObjectCounter.ToString(CultureInfo.InvariantCulture)}.bin");

            uint shapeId = ole.ShapeId > 0 ? ole.ShapeId : nextShapeId++;
            if (shapeId >= nextShapeId) nextShapeId = shapeId + 1;

            var oleEl = new XElement(s + "oleObject",
                new XAttribute("progId", OoxmlXmlSecurity.StripInvalidXmlChars(ole.ProgId.Trim())),
                new XAttribute("dvAspect", ole.Aspect == ExcelOleObjectAspect.Icon ? "DVASPECT_ICON" : "DVASPECT_CONTENT"));

            if (!string.IsNullOrWhiteSpace(ole.Link))
                oleEl.Add(new XAttribute("link", OoxmlXmlSecurity.StripInvalidXmlChars(ole.Link.Trim())));
            oleEl.Add(new XAttribute("oleUpdate", ole.Update == ExcelOleObjectUpdate.Always ? "OLEUPDATE_ALWAYS" : "OLEUPDATE_ONCALL"));
            if (ole.AutoLoad) oleEl.Add(new XAttribute("autoLoad", "1"));
            oleEl.Add(new XAttribute("shapeId", shapeId.ToString(CultureInfo.InvariantCulture)));
            oleEl.Add(new XAttribute(r + "id", rid));

            if (!string.IsNullOrWhiteSpace(ole.AltText))
            {
                XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
                oleEl.Add(new XElement(s + "objectPr",
                    new XAttribute("altText", OoxmlXmlSecurity.StripInvalidXmlChars(ole.AltText.Trim())),
                    new XElement(s + "anchor",
                        new XAttribute(XNamespace.Xmlns + "xdr", xdr.NamespaceName),
                        new XAttribute("moveWithCells", "1"),
                        new XElement(s + "from", new XElement(xdr + "col", "0"), new XElement(xdr + "colOff", "0"), new XElement(xdr + "row", "0"), new XElement(xdr + "rowOff", "0")),
                        new XElement(s + "to", new XElement(xdr + "col", "2"), new XElement(xdr + "colOff", "0"), new XElement(xdr + "row", "2"), new XElement(xdr + "rowOff", "0")))));
            }

            container.Add(oleEl);
        }

        return container;
    }

    #endregion

    #region Charts (Style/ColorStyle/UserShapes) & SmartArt (5x dgm:*)

    internal static string EmitChartPartWithCompanions(
        ChartBuilder chart,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int chartCounter,
        ref int chartStyleCounter,
        ref int chartColorStyleCounter,
        ref int chartDrawingCounter)
    {
        chartCounter++;
        string chartPart = $"xl/charts/chart{chartCounter.ToString(CultureInfo.InvariantCulture)}.xml";

        string? generatedUserShapesRid = null;
        if (chart.UserShapes.Count > 0)
        {
            chartDrawingCounter++;
            string chartDrawingPart = $"xl/drawings/chartDrawing{chartDrawingCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            string userShapesXml = ChartStyleXmlWriter.BuildUserShapesXml(chart.UserShapes);
            pkg.AddUtf8XmlPart(chartDrawingPart, Utf8NoBom.GetBytes(userShapesXml), ChartStyleXmlWriter.DrawingContentType);
            generatedUserShapesRid = pkg.AddRelationship(
                chartPart,
                ChartStyleXmlWriter.DrawingRelType,
                $"../drawings/chartDrawing{chartDrawingCounter.ToString(CultureInfo.InvariantCulture)}.xml");
        }

        string? previousUserShapesRelId = chart.UserShapesRelId;
        XDocument chartDoc;
        try
        {
            if (!string.IsNullOrEmpty(generatedUserShapesRid))
            {
                chart.UserShapesRelId = generatedUserShapesRid;
            }
            chartDoc = ChartXmlWriter.BuildChartSpaceXml(chart);
        }
        finally
        {
            chart.UserShapesRelId = previousUserShapesRelId;
        }

        pkg.AddXmlPart(chartPart, chartDoc, CtChart);

        if (chart.IncludeStyleParts)
        {
            chartStyleCounter++;
            string stylePart = $"xl/charts/style{chartStyleCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            string? accent = chart.PaletteColors.Count > 0 ? chart.PaletteColors[0] : null;
            pkg.AddUtf8XmlPart(stylePart, Utf8NoBom.GetBytes(ChartStyleXmlWriter.BuildDefaultChartStyleXml(accent)), ChartStyleXmlWriter.StyleContentType);
            pkg.AddRelationship(chartPart, ChartStyleXmlWriter.StyleRelType, $"style{chartStyleCounter.ToString(CultureInfo.InvariantCulture)}.xml");

            chartColorStyleCounter++;
            string colorStylePart = $"xl/charts/colors{chartColorStyleCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            pkg.AddUtf8XmlPart(colorStylePart, Utf8NoBom.GetBytes(ChartStyleXmlWriter.BuildDefaultChartColorStyleXml(chart.PaletteColors)), ChartStyleXmlWriter.ColorStyleContentType);
            pkg.AddRelationship(chartPart, ChartStyleXmlWriter.ColorStyleRelType, $"colors{chartColorStyleCounter.ToString(CultureInfo.InvariantCulture)}.xml");
        }

        return pkg.AddRelationship(
            drawingPart,
            RelChart,
            $"../charts/chart{chartCounter.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    internal static XElement EmitSmartArtGraphicFrame(
        WorksheetSmartArtModel model,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int diagramCounter,
        ref uint shapeId,
        XNamespace xdr,
        XNamespace a,
        XNamespace r)
    {
        diagramCounter++;
        string seq = diagramCounter.ToString(CultureInfo.InvariantCulture);
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model.Diagram);

        string dataPart = $"xl/diagrams/data{seq}.xml";
        string layoutPart = $"xl/diagrams/layout{seq}.xml";
        string colorsPart = $"xl/diagrams/colors{seq}.xml";
        string stylePart = $"xl/diagrams/quickStyle{seq}.xml";
        string dgmDrawingPart = $"xl/diagrams/drawing{seq}.xml";

        pkg.AddUtf8XmlPart(dataPart, Utf8NoBom.GetBytes(parts.DataXml), SmartArtXmlCodec.DataContentType);
        pkg.AddUtf8XmlPart(layoutPart, Utf8NoBom.GetBytes(parts.LayoutXml), SmartArtXmlCodec.LayoutContentType);
        pkg.AddUtf8XmlPart(colorsPart, Utf8NoBom.GetBytes(parts.ColorsXml), SmartArtXmlCodec.ColorsContentType);
        pkg.AddUtf8XmlPart(stylePart, Utf8NoBom.GetBytes(parts.QuickStyleXml), SmartArtXmlCodec.QuickStyleContentType);
        pkg.AddUtf8XmlPart(dgmDrawingPart, Utf8NoBom.GetBytes(parts.DrawingXml), SmartArtXmlCodec.DrawingContentType);

        string dmRid = pkg.AddRelationship(drawingPart, SmartArtXmlCodec.DataRelType, $"../diagrams/data{seq}.xml");
        string loRid = pkg.AddRelationship(drawingPart, SmartArtXmlCodec.LayoutRelType, $"../diagrams/layout{seq}.xml");
        string qsRid = pkg.AddRelationship(drawingPart, SmartArtXmlCodec.QuickStyleRelType, $"../diagrams/quickStyle{seq}.xml");
        string csRid = pkg.AddRelationship(drawingPart, SmartArtXmlCodec.ColorsRelType, $"../diagrams/colors{seq}.xml");
        _ = pkg.AddRelationship(drawingPart, SmartArtXmlCodec.DrawingRelType, $"../diagrams/drawing{seq}.xml");

        uint id = shapeId++;
        string displayName = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(model.Name) ? $"Diagram {seq}" : model.Name.Trim());

        return new XElement(xdr + "graphicFrame",
            new XAttribute("macro", string.Empty),
            new XElement(xdr + "nvGraphicFramePr",
                new XElement(xdr + "cNvPr",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", displayName)),
                new XElement(xdr + "cNvGraphicFramePr")),
            new XElement(xdr + "xfrm",
                new XElement(a + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(a + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))),
            new XElement(a + "graphic",
                new XElement(a + "graphicData",
                    new XAttribute("uri", DiagramUri),
                    new XElement(Dgm + "relIds",
                        new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
                        new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
                        new XAttribute(r + "dm", dmRid),
                        new XAttribute(r + "lo", loRid),
                        new XAttribute(r + "qs", qsRid),
                        new XAttribute(r + "cs", csRid)))));
    }

    #endregion

    #region Core x:* Workbook & Worksheet Element Builders

    internal static XElement? BuildWorkbookPrElement(WorkbookBuilder workbook, XNamespace s)
    {
        ExcelWorkbookPropertiesOptions? cfg = workbook.WorkbookPropertiesConfig;
        bool date1904 = workbook.UseDate1904System || (cfg?.Date1904 ?? false);
        bool hasAny = date1904 ||
                      (cfg is not null && (
                          cfg.DefaultThemeVersion.HasValue ||
                          cfg.FilterPrivacy ||
                          cfg.AutoCompressPictures.HasValue ||
                          cfg.BackupFile.HasValue ||
                          cfg.CheckCompatibility.HasValue ||
                          cfg.HidePivotFieldList.HasValue ||
                          cfg.SaveExternalLinkValues.HasValue));
        if (!hasAny) return null;

        var el = new XElement(s + "workbookPr");
        if (date1904) el.Add(new XAttribute("date1904", "1"));
        if (cfg?.FilterPrivacy == true) el.Add(new XAttribute("filterPrivacy", "1"));
        if (cfg?.BackupFile.HasValue == true) el.Add(new XAttribute("backupFile", cfg.BackupFile.Value ? "1" : "0"));
        if (cfg?.SaveExternalLinkValues.HasValue == true) el.Add(new XAttribute("saveExternalLinkValues", cfg.SaveExternalLinkValues.Value ? "1" : "0"));
        if (cfg?.HidePivotFieldList.HasValue == true) el.Add(new XAttribute("hidePivotFieldList", cfg.HidePivotFieldList.Value ? "1" : "0"));
        if (cfg?.CheckCompatibility.HasValue == true) el.Add(new XAttribute("checkCompatibility", cfg.CheckCompatibility.Value ? "1" : "0"));
        if (cfg?.AutoCompressPictures.HasValue == true) el.Add(new XAttribute("autoCompressPictures", cfg.AutoCompressPictures.Value ? "1" : "0"));
        if (cfg?.DefaultThemeVersion.HasValue == true) el.Add(new XAttribute("defaultThemeVersion", cfg.DefaultThemeVersion.Value.ToString(CultureInfo.InvariantCulture)));
        return el;
    }

    internal static XElement BuildBookViewsElement(WorkbookBuilder workbook, XNamespace s)
    {
        ExcelWorkbookViewOptions? v = workbook.WorkbookViewConfig;
        var wv = new XElement(s + "workbookView");
        if (v is null)
        {
            wv.Add(
                new XAttribute("xWindow", "0"),
                new XAttribute("yWindow", "0"),
                new XAttribute("windowWidth", "19200"),
                new XAttribute("windowHeight", "10800"));
        }
        else
        {
            if (v.Minimized) wv.Add(new XAttribute("minimized", "1"));
            if (v.ShowHorizontalScroll.HasValue) wv.Add(new XAttribute("showHorizontalScroll", v.ShowHorizontalScroll.Value ? "1" : "0"));
            if (v.ShowVerticalScroll.HasValue) wv.Add(new XAttribute("showVerticalScroll", v.ShowVerticalScroll.Value ? "1" : "0"));
            if (v.ShowSheetTabs.HasValue) wv.Add(new XAttribute("showSheetTabs", v.ShowSheetTabs.Value ? "1" : "0"));
            wv.Add(new XAttribute("xWindow", v.XWindow.ToString(CultureInfo.InvariantCulture)));
            wv.Add(new XAttribute("yWindow", v.YWindow.ToString(CultureInfo.InvariantCulture)));
            wv.Add(new XAttribute("windowWidth", Math.Max(0, v.WindowWidth).ToString(CultureInfo.InvariantCulture)));
            wv.Add(new XAttribute("windowHeight", Math.Max(0, v.WindowHeight).ToString(CultureInfo.InvariantCulture)));
            if (v.TabRatio.HasValue) wv.Add(new XAttribute("tabRatio", Math.Clamp(v.TabRatio.Value, 0, 1000).ToString(CultureInfo.InvariantCulture)));
            if (v.FirstSheet.HasValue && v.FirstSheet.Value >= 0) wv.Add(new XAttribute("firstSheet", v.FirstSheet.Value.ToString(CultureInfo.InvariantCulture)));
            if (v.ActiveTab.HasValue && v.ActiveTab.Value >= 0) wv.Add(new XAttribute("activeTab", v.ActiveTab.Value.ToString(CultureInfo.InvariantCulture)));
        }

        return new XElement(s + "bookViews", wv);
    }

    internal static XElement BuildCalcPrElement(WorkbookBuilder workbook, XNamespace s)
    {
        ExcelCalcPropertiesOptions? cfg = workbook.CalcPropertiesConfig;
        if (cfg is null)
        {
            return new XElement(s + "calcPr",
                new XAttribute("calcId", "191029"),
                new XAttribute("fullCalcOnLoad", "1"));
        }

        var el = new XElement(s + "calcPr",
            new XAttribute("calcId", Math.Max(0, cfg.CalcId).ToString(CultureInfo.InvariantCulture)));
        if (cfg.CalcMode != ExcelCalculationMode.Auto)
        {
            el.Add(new XAttribute("calcMode", cfg.CalcMode == ExcelCalculationMode.Manual ? "manual" : "autoNoTable"));
        }
        el.Add(new XAttribute("fullCalcOnLoad", cfg.FullCalcOnLoad ? "1" : "0"));
        if (cfg.Iterate) el.Add(new XAttribute("iterate", "1"));
        if (cfg.IterateCount.HasValue && cfg.IterateCount.Value > 0)
            el.Add(new XAttribute("iterateCount", cfg.IterateCount.Value.ToString(CultureInfo.InvariantCulture)));
        if (cfg.IterateDelta.HasValue && double.IsFinite(cfg.IterateDelta.Value) && cfg.IterateDelta.Value > 0.0)
            el.Add(new XAttribute("iterateDelta", cfg.IterateDelta.Value.ToString("G17", CultureInfo.InvariantCulture)));
        if (cfg.FullPrecision.HasValue) el.Add(new XAttribute("fullPrecision", cfg.FullPrecision.Value ? "1" : "0"));
        if (cfg.CalcOnSave.HasValue) el.Add(new XAttribute("calcOnSave", cfg.CalcOnSave.Value ? "1" : "0"));
        if (cfg.ForceFullCalc.HasValue) el.Add(new XAttribute("forceFullCalc", cfg.ForceFullCalc.Value ? "1" : "0"));
        return el;
    }

    internal static void AppendWorkbookSmartTagsIfPresent(XElement wbRoot, WorkbookBuilder workbook, XNamespace s)
    {
        ExcelSmartTagPropertiesOptions? st = workbook.SmartTagPropertiesConfig;
        if (st is null) return;

        if (st.Embed || !string.IsNullOrWhiteSpace(st.Show))
        {
            var pr = new XElement(s + "smartTagPr");
            if (st.Embed) pr.Add(new XAttribute("embed", "1"));
            if (!string.IsNullOrWhiteSpace(st.Show)) pr.Add(new XAttribute("show", OoxmlXmlSecurity.StripInvalidXmlChars(st.Show.Trim())));
            wbRoot.Add(pr);
        }

        if (st.Types.Count > 0)
        {
            var typesEl = new XElement(s + "smartTagTypes");
            for (int i = 0; i < st.Types.Count; i++)
            {
                ExcelSmartTagTypeInfo t = st.Types[i];
                var tEl = new XElement(s + "smartTagType",
                    new XAttribute("namespaceUri", OoxmlXmlSecurity.StripInvalidXmlChars(t.NamespaceUri)),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(t.Name)));
                if (!string.IsNullOrWhiteSpace(t.Url))
                    tEl.Add(new XAttribute("url", OoxmlXmlSecurity.StripInvalidXmlChars(t.Url)));
                typesEl.Add(tEl);
            }
            wbRoot.Add(typesEl);
        }
    }

    internal static XElement BuildSheetFormatPrElement(WorksheetBuilder ws, XNamespace s)
    {
        ExcelSheetFormatPropertiesOptions? cfg = ws.SheetFormatPropertiesConfig;
        double defaultRowHeight = cfg is not null && double.IsFinite(cfg.DefaultRowHeight) && cfg.DefaultRowHeight > 0.0
            ? cfg.DefaultRowHeight
            : 18.0;

        var el = new XElement(s + "sheetFormatPr");
        if (cfg?.BaseColWidth is int baseCol && baseCol > 0)
            el.Add(new XAttribute("baseColWidth", baseCol.ToString(CultureInfo.InvariantCulture)));
        if (cfg?.DefaultColWidth is double defCol && double.IsFinite(defCol) && defCol > 0.0)
            el.Add(new XAttribute("defaultColWidth", defCol.ToString("G", CultureInfo.InvariantCulture)));
        el.Add(new XAttribute("defaultRowHeight", defaultRowHeight.ToString("G", CultureInfo.InvariantCulture)));
        if (cfg?.CustomHeight == true) el.Add(new XAttribute("customHeight", "1"));
        if (cfg?.ZeroHeight == true) el.Add(new XAttribute("zeroHeight", "1"));

        int maxRowLevel = cfg?.OutlineLevelRow ?? 0;
        foreach (int lvl in ws.RowOutlineLevelsMap.Values)
            if (lvl > maxRowLevel) maxRowLevel = lvl;
        if (maxRowLevel > 0)
            el.Add(new XAttribute("outlineLevelRow", Math.Min(7, maxRowLevel).ToString(CultureInfo.InvariantCulture)));

        int maxColLevel = cfg?.OutlineLevelCol ?? 0;
        foreach (int lvl in ws.ColumnOutlineLevelsMap.Values)
            if (lvl > maxColLevel) maxColLevel = lvl;
        if (maxColLevel > 0)
            el.Add(new XAttribute("outlineLevelCol", Math.Min(7, maxColLevel).ToString(CultureInfo.InvariantCulture)));

        return el;
    }

    internal static XElement BuildPageSetupElement(SpreadsheetPageSetup ps, string? printerSettingsRelId, XNamespace s, XNamespace r)
    {
        var pageSetup = new XElement(s + "pageSetup",
            new XAttribute("paperSize", ps.PaperSizeCode.ToString(CultureInfo.InvariantCulture)));
        if (ps.ScalePercent.HasValue)
            pageSetup.Add(new XAttribute("scale", ps.ScalePercent.Value.ToString(CultureInfo.InvariantCulture)));
        if (ps.FirstPageNumberValue.HasValue)
            pageSetup.Add(new XAttribute("firstPageNumber", ps.FirstPageNumberValue.Value.ToString(CultureInfo.InvariantCulture)));
        if (ps.FitToWidthPages.HasValue)
        {
            pageSetup.Add(new XAttribute("fitToWidth", ps.FitToWidthPages.Value.ToString(CultureInfo.InvariantCulture)));
            pageSetup.Add(new XAttribute("fitToHeight", (ps.FitToHeightPages ?? 0).ToString(CultureInfo.InvariantCulture)));
        }
        if (ps.PageOrderValue.HasValue)
            pageSetup.Add(new XAttribute("pageOrder", ps.PageOrderValue.Value == ExcelPageOrder.OverThenDown ? "overThenDown" : "downThenOver"));
        pageSetup.Add(new XAttribute("orientation", ps.Orientation == PageOrientation.Landscape ? "landscape" : "portrait"));
        if (ps.BlackAndWhiteValue) pageSetup.Add(new XAttribute("blackAndWhite", "1"));
        if (ps.DraftValue) pageSetup.Add(new XAttribute("draft", "1"));
        if (ps.CellCommentsValue.HasValue)
        {
            pageSetup.Add(new XAttribute("cellComments", ps.CellCommentsValue.Value switch
            {
                ExcelPrintCellComments.AsDisplayed => "asDisplayed",
                ExcelPrintCellComments.AtEnd => "atEnd",
                _ => "none"
            }));
        }
        if (ps.FirstPageNumberValue.HasValue) pageSetup.Add(new XAttribute("useFirstPageNumber", "1"));
        if (ps.PrintErrorsValue.HasValue)
        {
            pageSetup.Add(new XAttribute("errors", ps.PrintErrorsValue.Value switch
            {
                ExcelPrintErrors.Blank => "blank",
                ExcelPrintErrors.Dash => "dash",
                ExcelPrintErrors.NA => "NA",
                _ => "displayed"
            }));
        }
        if (ps.HorizontalDpiValue.HasValue)
            pageSetup.Add(new XAttribute("horizontalDpi", ps.HorizontalDpiValue.Value.ToString(CultureInfo.InvariantCulture)));
        if (ps.VerticalDpiValue.HasValue)
            pageSetup.Add(new XAttribute("verticalDpi", ps.VerticalDpiValue.Value.ToString(CultureInfo.InvariantCulture)));
        if (ps.CopiesValue.HasValue)
            pageSetup.Add(new XAttribute("copies", ps.CopiesValue.Value.ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrEmpty(printerSettingsRelId))
            pageSetup.Add(new XAttribute(r + "id", printerSettingsRelId));

        return pageSetup;
    }

    internal static XElement? BuildScenariosElement(WorksheetBuilder ws, XNamespace s)
    {
        if (ws.Scenarios.Count == 0) return null;

        var container = new XElement(s + "scenarios");
        if (ws.ScenariosCurrent.HasValue && ws.ScenariosCurrent.Value >= 0)
            container.Add(new XAttribute("current", ws.ScenariosCurrent.Value.ToString(CultureInfo.InvariantCulture)));
        if (ws.ScenariosShow.HasValue && ws.ScenariosShow.Value >= 0)
            container.Add(new XAttribute("show", ws.ScenariosShow.Value.ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(ws.ScenariosSqref))
            container.Add(new XAttribute("sqref", OoxmlXmlSecurity.StripInvalidXmlChars(ws.ScenariosSqref)));

        for (int i = 0; i < ws.Scenarios.Count; i++)
        {
            container.Add(BuildScenarioElement(ws.Scenarios[i], s));
        }
        return container;
    }

    internal static XElement BuildScenarioElement(ExcelScenarioOptions sc, XNamespace s)
    {
        var el = new XElement(s + "scenario",
            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(sc.Name.Trim())),
            new XAttribute("locked", sc.Locked ? "1" : "0"),
            new XAttribute("hidden", sc.Hidden ? "1" : "0"),
            new XAttribute("count", sc.InputCells.Count.ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(sc.User))
            el.Add(new XAttribute("user", OoxmlXmlSecurity.StripInvalidXmlChars(sc.User.Trim())));
        if (!string.IsNullOrWhiteSpace(sc.Comment))
            el.Add(new XAttribute("comment", OoxmlXmlSecurity.StripInvalidXmlChars(sc.Comment)));

        for (int i = 0; i < sc.InputCells.Count; i++)
        {
            ExcelScenarioInputCell ic = sc.InputCells[i];
            var icEl = new XElement(s + "inputCells",
                new XAttribute("r", ic.CellRef.Trim().ToUpperInvariant()));
            if (ic.Deleted) icEl.Add(new XAttribute("deleted", "1"));
            if (ic.Undone) icEl.Add(new XAttribute("undone", "1"));
            icEl.Add(new XAttribute("val", OoxmlXmlSecurity.StripInvalidXmlChars(ic.Value ?? string.Empty)));
            if (ic.NumFmtId.HasValue && ic.NumFmtId.Value >= 0)
                icEl.Add(new XAttribute("numFmtId", ic.NumFmtId.Value.ToString(CultureInfo.InvariantCulture)));
            el.Add(icEl);
        }

        return el;
    }

    internal static XElement? BuildDataConsolidateElement(ExcelDataConsolidateOptions? cfg, XNamespace s)
    {
        if (cfg is null) return null;

        var el = new XElement(s + "dataConsolidate",
            new XAttribute("function", MapConsolidateFunction(cfg.Function)));
        if (cfg.LeftLabels) el.Add(new XAttribute("leftLabels", "1"));
        if (cfg.TopLabels) el.Add(new XAttribute("topLabels", "1"));
        if (cfg.Link) el.Add(new XAttribute("link", "1"));

        if (cfg.References.Count > 0)
        {
            var refsEl = new XElement(s + "dataRefs",
                new XAttribute("count", cfg.References.Count.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < cfg.References.Count; i++)
            {
                ExcelDataConsolidateRef dr = cfg.References[i];
                var drEl = new XElement(s + "dataRef");
                if (!string.IsNullOrWhiteSpace(dr.Ref)) drEl.Add(new XAttribute("ref", dr.Ref.Trim()));
                if (!string.IsNullOrWhiteSpace(dr.Name)) drEl.Add(new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(dr.Name.Trim())));
                if (!string.IsNullOrWhiteSpace(dr.Sheet)) drEl.Add(new XAttribute("sheet", OoxmlXmlSecurity.StripInvalidXmlChars(dr.Sheet.Trim())));
                refsEl.Add(drEl);
            }
            el.Add(refsEl);
        }

        return el;
    }

    internal static XElement? BuildCustomSheetViewsElement(WorksheetBuilder ws, XNamespace s)
    {
        if (ws.CustomSheetViews.Count == 0) return null;

        var container = new XElement(s + "customSheetViews");
        for (int i = 0; i < ws.CustomSheetViews.Count; i++)
        {
            ExcelCustomSheetViewOptions v = ws.CustomSheetViews[i];
            string guid = NormalizeUppercaseBracedGuid(v.Guid, $"csv:{ws.Name}:{i}:{v.TopLeftCell}:{v.Scale}");
            var el = new XElement(s + "customSheetView", new XAttribute("guid", guid));
            if (v.Scale.HasValue) el.Add(new XAttribute("scale", Math.Clamp(v.Scale.Value, 10, 400).ToString(CultureInfo.InvariantCulture)));
            if (v.ShowPageBreaks) el.Add(new XAttribute("showPageBreaks", "1"));
            if (v.ShowFormulas) el.Add(new XAttribute("showFormulas", "1"));
            if (!v.ShowGridLines) el.Add(new XAttribute("showGridLines", "0"));
            if (!v.ShowRowCol) el.Add(new XAttribute("showRowCol", "0"));
            if (!v.OutlineSymbols) el.Add(new XAttribute("outlineSymbols", "0"));
            if (!v.ZeroValues) el.Add(new XAttribute("zeroValues", "0"));
            if (v.FitToPage) el.Add(new XAttribute("fitToPage", "1"));
            if (v.PrintArea) el.Add(new XAttribute("printArea", "1"));
            if (v.Filter) el.Add(new XAttribute("filter", "1"));
            if (v.ShowAutoFilter) el.Add(new XAttribute("showAutoFilter", "1"));
            if (v.HiddenRows) el.Add(new XAttribute("hiddenRows", "1"));
            if (v.HiddenColumns) el.Add(new XAttribute("hiddenColumns", "1"));
            if (v.View is "normal" or "pageBreakPreview" or "pageLayout") el.Add(new XAttribute("view", v.View));
            if (!string.IsNullOrWhiteSpace(v.TopLeftCell))
                el.Add(new XAttribute("topLeftCell", v.TopLeftCell.Trim().ToUpperInvariant()));
            container.Add(el);
        }
        return container;
    }

    internal static XElement? BuildPhoneticPrElement(ExcelPhoneticPropertiesOptions? cfg, XNamespace s)
    {
        if (cfg is null) return null;
        return new XElement(s + "phoneticPr",
            new XAttribute("fontId", Math.Max(0, cfg.FontId).ToString(CultureInfo.InvariantCulture)),
            new XAttribute("type", MapPhoneticType(cfg.Type)),
            new XAttribute("alignment", MapPhoneticAlignment(cfg.Alignment)));
    }

    internal static XElement? BuildCellWatchesElement(IReadOnlyList<string> cellWatches, XNamespace s)
    {
        if (cellWatches.Count == 0) return null;
        var container = new XElement(s + "cellWatches");
        for (int i = 0; i < cellWatches.Count; i++)
        {
            container.Add(new XElement(s + "cellWatch", new XAttribute("r", cellWatches[i])));
        }
        return container;
    }

    internal static XElement? BuildIgnoredErrorsElement(IReadOnlyList<ExcelIgnoredErrorOptions> errors, XNamespace s)
    {
        if (errors.Count == 0) return null;
        var container = new XElement(s + "ignoredErrors");
        for (int i = 0; i < errors.Count; i++)
        {
            container.Add(BuildIgnoredErrorElement(errors[i], s));
        }
        return container;
    }

    internal static XElement BuildIgnoredErrorElement(ExcelIgnoredErrorOptions err, XNamespace s)
    {
        var el = new XElement(s + "ignoredError",
            new XAttribute("sqref", OoxmlXmlSecurity.StripInvalidXmlChars(err.Sqref.Trim())));
        if (err.EvalError) el.Add(new XAttribute("evalError", "1"));
        if (err.TwoDigitTextYear) el.Add(new XAttribute("twoDigitTextYear", "1"));
        if (err.NumberStoredAsText) el.Add(new XAttribute("numberStoredAsText", "1"));
        if (err.Formula) el.Add(new XAttribute("formula", "1"));
        if (err.FormulaRange) el.Add(new XAttribute("formulaRange", "1"));
        if (err.UnlockedFormula) el.Add(new XAttribute("unlockedFormula", "1"));
        if (err.EmptyCellReference) el.Add(new XAttribute("emptyCellReference", "1"));
        if (err.ListDataValidation) el.Add(new XAttribute("listDataValidation", "1"));
        if (err.CalculatedColumn) el.Add(new XAttribute("calculatedColumn", "1"));
        return el;
    }

    #endregion

    #region Mapping & GUID Helpers

    internal static string NormalizeUppercaseBracedGuid(string? raw, string seed)
    {
        if (!string.IsNullOrWhiteSpace(raw) && Guid.TryParse(raw.Trim(), out Guid parsed))
        {
            return parsed.ToString("B").ToUpperInvariant();
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        Span<byte> gBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(gBytes);
        gBytes[7] = (byte)((gBytes[7] & 0x0F) | 0x40);
        gBytes[8] = (byte)((gBytes[8] & 0x3F) | 0x80);
        return new Guid(gBytes).ToString("B").ToUpperInvariant();
    }

    internal static string MapConsolidateFunction(ExcelDataConsolidateFunction fn) => fn switch
    {
        ExcelDataConsolidateFunction.Average => "average",
        ExcelDataConsolidateFunction.Count => "count",
        ExcelDataConsolidateFunction.CountNums => "countNums",
        ExcelDataConsolidateFunction.Max => "max",
        ExcelDataConsolidateFunction.Min => "min",
        ExcelDataConsolidateFunction.Product => "product",
        ExcelDataConsolidateFunction.StdDev => "stdDev",
        ExcelDataConsolidateFunction.StdDevp => "stdDevp",
        ExcelDataConsolidateFunction.Var => "var",
        ExcelDataConsolidateFunction.Varp => "varp",
        _ => "sum"
    };

    internal static ExcelDataConsolidateFunction ParseConsolidateFunction(string? raw) => raw switch
    {
        "average" => ExcelDataConsolidateFunction.Average,
        "count" => ExcelDataConsolidateFunction.Count,
        "countNums" => ExcelDataConsolidateFunction.CountNums,
        "max" => ExcelDataConsolidateFunction.Max,
        "min" => ExcelDataConsolidateFunction.Min,
        "product" => ExcelDataConsolidateFunction.Product,
        "stdDev" => ExcelDataConsolidateFunction.StdDev,
        "stdDevp" => ExcelDataConsolidateFunction.StdDevp,
        "var" => ExcelDataConsolidateFunction.Var,
        "varp" => ExcelDataConsolidateFunction.Varp,
        _ => ExcelDataConsolidateFunction.Sum
    };

    internal static string MapPhoneticType(ExcelPhoneticType t) => t switch
    {
        ExcelPhoneticType.HalfWidthKatakana => "halfwidthKatakana",
        ExcelPhoneticType.Hiragana => "Hiragana",
        ExcelPhoneticType.NoConversion => "noConversion",
        _ => "fullwidthKatakana"
    };

    internal static ExcelPhoneticType ParsePhoneticType(string? raw) => raw switch
    {
        "halfwidthKatakana" => ExcelPhoneticType.HalfWidthKatakana,
        "Hiragana" => ExcelPhoneticType.Hiragana,
        "noConversion" => ExcelPhoneticType.NoConversion,
        _ => ExcelPhoneticType.FullWidthKatakana
    };

    internal static string MapPhoneticAlignment(ExcelPhoneticAlignment a) => a switch
    {
        ExcelPhoneticAlignment.NoControl => "noControl",
        ExcelPhoneticAlignment.Center => "center",
        ExcelPhoneticAlignment.Distributed => "distributed",
        _ => "left"
    };

    internal static ExcelPhoneticAlignment ParsePhoneticAlignment(string? raw) => raw switch
    {
        "noControl" => ExcelPhoneticAlignment.NoControl,
        "center" => ExcelPhoneticAlignment.Center,
        "distributed" => ExcelPhoneticAlignment.Distributed,
        _ => ExcelPhoneticAlignment.Left
    };

    internal static string MapVolatileValueType(ExcelVolatileTopicValueType t) => t switch
    {
        ExcelVolatileTopicValueType.String => "s",
        ExcelVolatileTopicValueType.Boolean => "b",
        ExcelVolatileTopicValueType.Error => "e",
        _ => "n"
    };

    internal static ExcelVolatileTopicValueType ParseVolatileValueType(string? raw) => raw switch
    {
        "s" => ExcelVolatileTopicValueType.String,
        "b" => ExcelVolatileTopicValueType.Boolean,
        "e" => ExcelVolatileTopicValueType.Error,
        _ => ExcelVolatileTopicValueType.Number
    };

    #endregion
}
