using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Spreadsheet;

public static partial class WorkbookReader
{
    #region Workbook-Level Core x:* & Remaining Parts

    internal static (
        ExcelCalcPropertiesReadInfo? CalcProperties,
        ExcelWorkbookPropertiesReadInfo? WorkbookProperties,
        ExcelWorkbookViewReadInfo? WorkbookView,
        ExcelSmartTagReadInfo? SmartTags)
        ParseWorkbookCoreMetadataElements(XDocument wbDoc)
    {
        XElement? root = wbDoc.Root;
        if (root is null) return (null, null, null, null);

        ExcelWorkbookPropertiesReadInfo? wbProps = null;
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "workbookPr") is { } prEl)
        {
            wbProps = new ExcelWorkbookPropertiesReadInfo(
                Date1904: IsXmlTrue((string?)prEl.Attribute("date1904")),
                DefaultThemeVersion: TryParseUInt((string?)prEl.Attribute("defaultThemeVersion")),
                FilterPrivacy: IsXmlTrue((string?)prEl.Attribute("filterPrivacy")),
                AutoCompressPictures: TryParseNullableBool((string?)prEl.Attribute("autoCompressPictures")),
                BackupFile: TryParseNullableBool((string?)prEl.Attribute("backupFile")),
                CheckCompatibility: TryParseNullableBool((string?)prEl.Attribute("checkCompatibility")),
                HidePivotFieldList: TryParseNullableBool((string?)prEl.Attribute("hidePivotFieldList")),
                SaveExternalLinkValues: TryParseNullableBool((string?)prEl.Attribute("saveExternalLinkValues")));
        }

        ExcelWorkbookViewReadInfo? wbView = null;
        XElement? viewEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "bookViews")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "workbookView");
        if (viewEl is not null)
        {
            wbView = new ExcelWorkbookViewReadInfo(
                ActiveTab: TryParseInt((string?)viewEl.Attribute("activeTab")) ?? 0,
                FirstSheet: TryParseInt((string?)viewEl.Attribute("firstSheet")) ?? 0,
                WindowWidth: TryParseInt((string?)viewEl.Attribute("windowWidth")),
                WindowHeight: TryParseInt((string?)viewEl.Attribute("windowHeight")),
                XWindow: TryParseInt((string?)viewEl.Attribute("xWindow")),
                YWindow: TryParseInt((string?)viewEl.Attribute("yWindow")),
                TabRatio: TryParseInt((string?)viewEl.Attribute("tabRatio")),
                ShowHorizontalScroll: !IsXmlExplicitFalse((string?)viewEl.Attribute("showHorizontalScroll")),
                ShowVerticalScroll: !IsXmlExplicitFalse((string?)viewEl.Attribute("showVerticalScroll")),
                ShowSheetTabs: !IsXmlExplicitFalse((string?)viewEl.Attribute("showSheetTabs")),
                Minimized: IsXmlTrue((string?)viewEl.Attribute("minimized")));
        }

        ExcelCalcPropertiesReadInfo? calcProps = null;
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "calcPr") is { } cpEl)
        {
            ExcelCalculationMode mode = ((string?)cpEl.Attribute("calcMode")) switch
            {
                "manual" => ExcelCalculationMode.Manual,
                "autoNoTable" => ExcelCalculationMode.AutoNoTable,
                _ => ExcelCalculationMode.Auto
            };
            calcProps = new ExcelCalcPropertiesReadInfo(
                CalcId: TryParseInt((string?)cpEl.Attribute("calcId")),
                CalcMode: mode,
                FullCalcOnLoad: IsXmlTrue((string?)cpEl.Attribute("fullCalcOnLoad")),
                Iterate: IsXmlTrue((string?)cpEl.Attribute("iterate")),
                IterateCount: TryParseInt((string?)cpEl.Attribute("iterateCount")),
                IterateDelta: TryParseDouble((string?)cpEl.Attribute("iterateDelta")),
                FullPrecision: TryParseNullableBool((string?)cpEl.Attribute("fullPrecision")),
                CalcOnSave: TryParseNullableBool((string?)cpEl.Attribute("calcOnSave")),
                ForceFullCalc: TryParseNullableBool((string?)cpEl.Attribute("forceFullCalc")));
        }

        ExcelSmartTagReadInfo? smartTags = null;
        XElement? stPr = root.Elements().FirstOrDefault(e => e.Name.LocalName == "smartTagPr");
        XElement? stTypesEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "smartTagTypes");
        if (stPr is not null || stTypesEl is not null)
        {
            var types = new List<ExcelSmartTagTypeInfo>();
            if (stTypesEl is not null)
            {
                foreach (XElement st in stTypesEl.Elements().Where(e => e.Name.LocalName == "smartTagType"))
                {
                    types.Add(new ExcelSmartTagTypeInfo(
                        ((string?)st.Attribute("namespaceUri") ?? string.Empty).Trim(),
                        ((string?)st.Attribute("name") ?? string.Empty).Trim(),
                        (string?)st.Attribute("url")));
                }
            }

            smartTags = new ExcelSmartTagReadInfo(
                Embed: IsXmlTrue((string?)stPr?.Attribute("embed")),
                Show: (string?)stPr?.Attribute("show"),
                Types: types);
        }

        return (calcProps, wbProps, wbView, smartTags);
    }

    internal static ExcelXmlMappingsReadInfo? ParseWorkbookXmlMaps(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        Dictionary<string, (string Type, string TargetPart)> wbRels = ReadInternalRelsMap("xl/workbook.xml", entryMap, budget);
        string? xmlMapsPart = FindRelTargetBySuffix(wbRels, "/xmlMaps") ?? TryFindEntryPath(entryMap, "xl/xmlMaps.xml");
        if (xmlMapsPart is null || !entryMap.TryGetValue(xmlMapsPart, out ZipArchiveEntry? entry))
            return null;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return null;

        string selNs = (string?)root.Attribute("SelectionNamespaces") ?? string.Empty;
        var schemas = new List<ExcelXmlSchemaOptions>();
        foreach (XElement sch in root.Elements().Where(e => e.Name.LocalName == "Schema"))
        {
            XElement? xsdRoot = sch.Elements().FirstOrDefault();
            schemas.Add(new ExcelXmlSchemaOptions
            {
                Id = ((string?)sch.Attribute("ID") ?? string.Empty).Trim(),
                SchemaRef = (string?)sch.Attribute("SchemaRef"),
                Namespace = (string?)sch.Attribute("Namespace"),
                SchemaXml = xsdRoot is not null ? xsdRoot.ToString(SaveOptions.DisableFormatting) : string.Empty
            });
        }

        var maps = new List<ExcelXmlMapOptions>();
        foreach (XElement m in root.Elements().Where(e => e.Name.LocalName == "Map"))
        {
            maps.Add(new ExcelXmlMapOptions
            {
                Id = TryParseInt((string?)m.Attribute("ID")) ?? 0,
                Name = ((string?)m.Attribute("Name") ?? string.Empty).Trim(),
                RootElement = ((string?)m.Attribute("RootElement") ?? string.Empty).Trim(),
                SchemaId = ((string?)m.Attribute("SchemaID") ?? string.Empty).Trim(),
                ShowImportExportValidationErrors = IsXmlTrue((string?)m.Attribute("ShowImportExportValidationErrors")),
                AutoFit = IsXmlTrue((string?)m.Attribute("AutoFit")),
                Append = IsXmlTrue((string?)m.Attribute("Append")),
                PreserveSortAutoFilterLayout = IsXmlTrue((string?)m.Attribute("PreserveSortAFLayout")),
                PreserveFormat = IsXmlTrue((string?)m.Attribute("PreserveFormat"))
            });
        }

        return new ExcelXmlMappingsReadInfo(selNs, schemas, maps);
    }

    internal static ExcelVolatileDependenciesReadInfo? ParseWorkbookVolatileDependencies(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        Dictionary<string, (string Type, string TargetPart)> wbRels = ReadInternalRelsMap("xl/workbook.xml", entryMap, budget);
        string? volPart = FindRelTargetBySuffix(wbRels, "/volatileDependencies") ?? TryFindEntryPath(entryMap, "xl/volatileDependencies.xml");
        if (volPart is null || !entryMap.TryGetValue(volPart, out ZipArchiveEntry? entry))
            return null;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return null;

        var types = new List<ExcelVolatileTypeOptions>();
        foreach (XElement vtEl in root.Elements().Where(e => e.Name.LocalName == "volType"))
        {
            var vt = new ExcelVolatileTypeOptions
            {
                Type = string.Equals((string?)vtEl.Attribute("type"), "olapFunctions", StringComparison.OrdinalIgnoreCase)
                    ? ExcelVolatileDependencyType.OlapFunctions
                    : ExcelVolatileDependencyType.RealTimeData
            };

            foreach (XElement mainEl in vtEl.Elements().Where(e => e.Name.LocalName == "main"))
            {
                var main = new ExcelVolatileMainOptions
                {
                    First = ((string?)mainEl.Attribute("first") ?? string.Empty).Trim()
                };

                foreach (XElement tpEl in mainEl.Elements().Where(e => e.Name.LocalName == "tp"))
                {
                    var tp = new ExcelVolatileTopicOptions
                    {
                        ValueType = SpreadsheetAdvancedPartsXmlWriter.ParseVolatileValueType((string?)tpEl.Attribute("t")),
                        Value = tpEl.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? string.Empty
                    };
                    foreach (XElement stp in tpEl.Elements().Where(e => e.Name.LocalName == "stp"))
                        tp.Subtopics.Add(stp.Value);
                    foreach (XElement tr in tpEl.Elements().Where(e => e.Name.LocalName == "tr"))
                    {
                        string rAttr = ((string?)tr.Attribute("r") ?? string.Empty).Trim();
                        int sAttr = TryParseInt((string?)tr.Attribute("s")) ?? 1;
                        if (!string.IsNullOrEmpty(rAttr))
                            tp.References.Add(new ExcelVolatileTopicRef(rAttr, sAttr));
                    }
                    main.Topics.Add(tp);
                }

                vt.Mains.Add(main);
            }

            types.Add(vt);
        }

        return new ExcelVolatileDependenciesReadInfo(types);
    }

    #endregion

    #region Worksheet-Level Core x:* Element Parsers

    internal static (string? TabColorHex, bool? OutlineSummaryBelow, bool? OutlineSummaryRight, bool FitToPage)
        ParseSheetPrElement(XElement sheetPrEl)
    {
        string? tabColor = ExcelStyleLookup.NormalizeOptionalRgbHex(
            (string?)sheetPrEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tabColor")?.Attribute("rgb"));

        XElement? outlinePr = sheetPrEl.Elements().FirstOrDefault(e => e.Name.LocalName == "outlinePr");
        bool? summaryBelow = outlinePr is not null ? !IsXmlExplicitFalse((string?)outlinePr.Attribute("summaryBelow")) : null;
        bool? summaryRight = outlinePr is not null ? !IsXmlExplicitFalse((string?)outlinePr.Attribute("summaryRight")) : null;

        XElement? pageSetUpPr = sheetPrEl.Elements().FirstOrDefault(e => e.Name.LocalName == "pageSetUpPr");
        bool fitToPage = IsXmlTrue((string?)pageSetUpPr?.Attribute("fitToPage"));

        return (tabColor, summaryBelow, summaryRight, fitToPage);
    }

    internal static ExcelSheetFormatPropertiesReadInfo ParseSheetFormatPrElement(XElement el) =>
        new(
            DefaultRowHeight: TryParseDouble((string?)el.Attribute("defaultRowHeight")),
            DefaultColWidth: TryParseDouble((string?)el.Attribute("defaultColWidth")),
            BaseColWidth: TryParseInt((string?)el.Attribute("baseColWidth")),
            CustomHeight: IsXmlTrue((string?)el.Attribute("customHeight")),
            ZeroHeight: IsXmlTrue((string?)el.Attribute("zeroHeight")),
            OutlineLevelRow: TryParseInt((string?)el.Attribute("outlineLevelRow")),
            OutlineLevelCol: TryParseInt((string?)el.Attribute("outlineLevelCol")));

    internal static ExcelScenariosReadInfo ParseScenariosElement(XElement el)
    {
        var list = new List<ExcelScenarioReadInfo>();
        foreach (XElement scEl in el.Elements().Where(e => e.Name.LocalName == "scenario"))
        {
            var inputs = new List<ExcelScenarioInputCell>();
            foreach (XElement ic in scEl.Elements().Where(e => e.Name.LocalName == "inputCells"))
            {
                inputs.Add(new ExcelScenarioInputCell(
                    ((string?)ic.Attribute("r") ?? string.Empty).Trim(),
                    (string?)ic.Attribute("val") ?? string.Empty,
                    TryParseInt((string?)ic.Attribute("numFmtId")),
                    IsXmlTrue((string?)ic.Attribute("deleted")),
                    IsXmlTrue((string?)ic.Attribute("undone"))));
            }

            list.Add(new ExcelScenarioReadInfo(
                Name: ((string?)scEl.Attribute("name") ?? string.Empty).Trim(),
                Locked: !IsXmlExplicitFalse((string?)scEl.Attribute("locked")),
                Hidden: IsXmlTrue((string?)scEl.Attribute("hidden")),
                User: (string?)scEl.Attribute("user"),
                Comment: (string?)scEl.Attribute("comment"),
                InputCells: inputs));
        }

        return new ExcelScenariosReadInfo(
            Current: TryParseInt((string?)el.Attribute("current")),
            Show: TryParseInt((string?)el.Attribute("show")),
            Sqref: (string?)el.Attribute("sqref"),
            Scenarios: list);
    }

    internal static ExcelDataConsolidateReadInfo ParseDataConsolidateElement(XElement el)
    {
        var refs = new List<ExcelDataConsolidateRef>();
        if (el.Elements().FirstOrDefault(e => e.Name.LocalName == "dataRefs") is { } refsEl)
        {
            foreach (XElement dr in refsEl.Elements().Where(e => e.Name.LocalName == "dataRef"))
            {
                refs.Add(new ExcelDataConsolidateRef(
                    (string?)dr.Attribute("ref"),
                    (string?)dr.Attribute("sheet"),
                    (string?)dr.Attribute("name")));
            }
        }

        return new ExcelDataConsolidateReadInfo(
            Function: SpreadsheetAdvancedPartsXmlWriter.ParseConsolidateFunction((string?)el.Attribute("function")),
            LeftLabels: IsXmlTrue((string?)el.Attribute("leftLabels")),
            TopLabels: IsXmlTrue((string?)el.Attribute("topLabels")),
            Link: IsXmlTrue((string?)el.Attribute("link")),
            References: refs);
    }

    internal static List<ExcelCustomSheetViewReadInfo> ParseCustomSheetViewsElement(XElement el)
    {
        var list = new List<ExcelCustomSheetViewReadInfo>();
        foreach (XElement v in el.Elements().Where(e => e.Name.LocalName == "customSheetView"))
        {
            list.Add(new ExcelCustomSheetViewReadInfo(
                Guid: ((string?)v.Attribute("guid") ?? string.Empty).Trim(),
                Scale: TryParseInt((string?)v.Attribute("scale")),
                ShowPageBreaks: IsXmlTrue((string?)v.Attribute("showPageBreaks")),
                ShowFormulas: IsXmlTrue((string?)v.Attribute("showFormulas")),
                ShowGridLines: !IsXmlExplicitFalse((string?)v.Attribute("showGridLines")),
                ShowRowCol: !IsXmlExplicitFalse((string?)v.Attribute("showRowCol")),
                OutlineSymbols: !IsXmlExplicitFalse((string?)v.Attribute("outlineSymbols")),
                ZeroValues: !IsXmlExplicitFalse((string?)v.Attribute("zeroValues")),
                FitToPage: IsXmlTrue((string?)v.Attribute("fitToPage")),
                PrintArea: IsXmlTrue((string?)v.Attribute("printArea")),
                Filter: IsXmlTrue((string?)v.Attribute("filter")),
                ShowAutoFilter: IsXmlTrue((string?)v.Attribute("showAutoFilter")),
                HiddenRows: IsXmlTrue((string?)v.Attribute("hiddenRows")),
                HiddenColumns: IsXmlTrue((string?)v.Attribute("hiddenColumns")),
                View: (string?)v.Attribute("view"),
                TopLeftCell: (string?)v.Attribute("topLeftCell")));
        }
        return list;
    }

    internal static ExcelPhoneticPropertiesReadInfo ParsePhoneticPrElement(XElement el) =>
        new(
            FontId: TryParseInt((string?)el.Attribute("fontId")) ?? 0,
            Type: SpreadsheetAdvancedPartsXmlWriter.ParsePhoneticType((string?)el.Attribute("type")),
            Alignment: SpreadsheetAdvancedPartsXmlWriter.ParsePhoneticAlignment((string?)el.Attribute("alignment")));

    internal static ExcelIgnoredErrorReadInfo ParseIgnoredErrorElement(XElement el) =>
        new(
            Sqref: ((string?)el.Attribute("sqref") ?? string.Empty).Trim(),
            EvalError: IsXmlTrue((string?)el.Attribute("evalError")),
            TwoDigitTextYear: IsXmlTrue((string?)el.Attribute("twoDigitTextYear")),
            NumberStoredAsText: IsXmlTrue((string?)el.Attribute("numberStoredAsText")),
            Formula: IsXmlTrue((string?)el.Attribute("formula")),
            FormulaRange: IsXmlTrue((string?)el.Attribute("formulaRange")),
            UnlockedFormula: IsXmlTrue((string?)el.Attribute("unlockedFormula")),
            EmptyCellReference: IsXmlTrue((string?)el.Attribute("emptyCellReference")),
            ListDataValidation: IsXmlTrue((string?)el.Attribute("listDataValidation")),
            CalculatedColumn: IsXmlTrue((string?)el.Attribute("calculatedColumn")));

    #endregion

    #region Worksheet-Linked Companion Parts, OLE, PrinterSettings, SmartArt, Chart UserShapes

    internal sealed class WorksheetAdvancedPartsReadResult
    {
        public IReadOnlyList<ExcelSingleCellTableEntryReadInfo> SingleCellTables { get; init; } = Array.Empty<ExcelSingleCellTableEntryReadInfo>();
        public ExcelWorksheetSortMapReadInfo? SortMap { get; init; }
        public IReadOnlyList<ExcelNamedSheetViewReadInfo> NamedSheetViews { get; init; } = Array.Empty<ExcelNamedSheetViewReadInfo>();
        public byte[]? PrinterSettingsBytes { get; init; }
        public IReadOnlyList<ExcelOleObjectReadInfo> OleObjects { get; init; } = Array.Empty<ExcelOleObjectReadInfo>();
        public byte[]? BackgroundImageBytes { get; init; }
    }

    internal static WorksheetAdvancedPartsReadResult ResolveWorksheetAdvancedParts(
        string sheetPartPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        string? pageSetupRelId,
        string? pictureRelId,
        List<XElement> rawOleObjectElements,
        ZipEntryBudget? budget)
    {
        Dictionary<string, (string Type, string TargetPart)> wsRels = ReadInternalRelsMap(sheetPartPath, entryMap, budget);

        var singleCells = new List<ExcelSingleCellTableEntryReadInfo>();
        ExcelWorksheetSortMapReadInfo? sortMap = null;
        var namedSheetViews = new List<ExcelNamedSheetViewReadInfo>();
        byte[]? printerSettingsBytes = null;

        if (!string.IsNullOrEmpty(pageSetupRelId) &&
            wsRels.TryGetValue(pageSetupRelId, out var psRel) &&
            entryMap.TryGetValue(psRel.TargetPart, out ZipArchiveEntry? psEntryDirect))
        {
            printerSettingsBytes = ReadBoundedEntryAllBytes(psEntryDirect, psRel.TargetPart, budget);
        }

        byte[]? bgImageBytes = null;
        if (!string.IsNullOrEmpty(pictureRelId) &&
            wsRels.TryGetValue(pictureRelId, out var picRel) &&
            entryMap.TryGetValue(picRel.TargetPart, out ZipArchiveEntry? picEntry))
        {
            bgImageBytes = ReadBoundedEntryAllBytes(picEntry, picRel.TargetPart, budget);
        }

        foreach ((string relType, string targetPart) in wsRels.Values)
        {
            if (!entryMap.TryGetValue(targetPart, out ZipArchiveEntry? partEntry)) continue;

            if (relType.EndsWith("/tableSingleCells", StringComparison.OrdinalIgnoreCase))
            {
                ParseSingleCellTablePart(partEntry, singleCells, budget);
            }
            else if (relType.EndsWith("/wsSortMap", StringComparison.OrdinalIgnoreCase))
            {
                sortMap ??= ParseWorksheetSortMapPart(partEntry, budget);
            }
            else if (relType.EndsWith("/namedSheetView", StringComparison.OrdinalIgnoreCase))
            {
                ParseNamedSheetViewsPart(partEntry, namedSheetViews, budget);
            }
            else if (printerSettingsBytes is null && relType.EndsWith("/printerSettings", StringComparison.OrdinalIgnoreCase))
            {
                printerSettingsBytes = ReadBoundedEntryAllBytes(partEntry, targetPart, budget);
            }
        }

        var oleObjects = new List<ExcelOleObjectReadInfo>(rawOleObjectElements.Count);
        for (int i = 0; i < rawOleObjectElements.Count; i++)
        {
            XElement oleEl = rawOleObjectElements[i];
            string? relId = GetRelIdAttr(oleEl);
            string? partPath = null;
            byte[]? payloadBytes = null;
            if (!string.IsNullOrEmpty(relId) &&
                wsRels.TryGetValue(relId, out var oleRel) &&
                entryMap.TryGetValue(oleRel.TargetPart, out ZipArchiveEntry? oleEntry))
            {
                partPath = oleRel.TargetPart;
                payloadBytes = ReadBoundedEntryAllBytes(oleEntry, oleRel.TargetPart, budget);
            }

            string? updateAttr = (string?)oleEl.Attribute("oleUpdate");
            ExcelOleObjectUpdate? update = updateAttr switch
            {
                "OLEUPDATE_ALWAYS" => ExcelOleObjectUpdate.Always,
                "OLEUPDATE_ONCALL" => ExcelOleObjectUpdate.OnCall,
                _ => null
            };
            ExcelOleObjectAspect aspect = string.Equals((string?)oleEl.Attribute("dvAspect"), "DVASPECT_ICON", StringComparison.OrdinalIgnoreCase)
                ? ExcelOleObjectAspect.Icon
                : ExcelOleObjectAspect.Content;

            XElement? objPr = oleEl.Elements().FirstOrDefault(e => e.Name.LocalName == "objectPr");
            oleObjects.Add(new ExcelOleObjectReadInfo
            {
                ProgId = ((string?)oleEl.Attribute("progId") ?? string.Empty).Trim(),
                ShapeId = TryParseUInt((string?)oleEl.Attribute("shapeId")) ?? 0,
                Aspect = aspect,
                Update = update,
                AutoLoad = IsXmlTrue((string?)oleEl.Attribute("autoLoad")),
                Link = (string?)oleEl.Attribute("link"),
                AltText = (string?)objPr?.Attribute("altText"),
                PartPath = partPath,
                PayloadBytes = payloadBytes
            });
        }

        return new WorksheetAdvancedPartsReadResult
        {
            SingleCellTables = singleCells,
            SortMap = sortMap,
            NamedSheetViews = namedSheetViews,
            PrinterSettingsBytes = printerSettingsBytes,
            OleObjects = oleObjects,
            BackgroundImageBytes = bgImageBytes
        };
    }

    private static void ParseSingleCellTablePart(
        ZipArchiveEntry entry,
        List<ExcelSingleCellTableEntryReadInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement cellEl in doc.Descendants().Where(e => e.Name.LocalName == "singleXmlCell"))
        {
            XElement? cellPr = cellEl.Elements().FirstOrDefault(e => e.Name.LocalName == "xmlCellPr");
            XElement? xmlPr = cellPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "xmlPr");
            target.Add(new ExcelSingleCellTableEntryReadInfo(
                Id: TryParseInt((string?)cellEl.Attribute("id")) ?? 0,
                CellRef: ((string?)cellEl.Attribute("r") ?? string.Empty).Trim(),
                ConnectionId: TryParseInt((string?)cellEl.Attribute("connectionId")) ?? 0,
                UniqueName: ((string?)cellPr?.Attribute("uniqueName") ?? string.Empty).Trim(),
                MapId: TryParseInt((string?)xmlPr?.Attribute("mapId")) ?? 0,
                XPath: ((string?)xmlPr?.Attribute("xpath") ?? string.Empty).Trim(),
                XmlDataType: ((string?)xmlPr?.Attribute("xmlDataType") ?? "string").Trim()));
        }
    }

    private static ExcelWorksheetSortMapReadInfo? ParseWorksheetSortMapPart(
        ZipArchiveEntry entry,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return null;

        string? rowRef = null;
        var rowMappings = new List<ExcelSortMapEntry>();
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "rowSortMap") is { } rsm)
        {
            rowRef = (string?)rsm.Attribute("ref");
            foreach (XElement r in rsm.Elements().Where(e => e.Name.LocalName == "row"))
            {
                if (TryParseInt((string?)r.Attribute("newVal")) is int nv &&
                    TryParseInt((string?)r.Attribute("oldVal")) is int ov)
                {
                    rowMappings.Add(new ExcelSortMapEntry(nv, ov));
                }
            }
        }

        string? colRef = null;
        var colMappings = new List<ExcelSortMapEntry>();
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "colSortMap") is { } csm)
        {
            colRef = (string?)csm.Attribute("ref");
            foreach (XElement c in csm.Elements().Where(e => e.Name.LocalName == "col"))
            {
                if (TryParseInt((string?)c.Attribute("newVal")) is int nv &&
                    TryParseInt((string?)c.Attribute("oldVal")) is int ov)
                {
                    colMappings.Add(new ExcelSortMapEntry(nv, ov));
                }
            }
        }

        return new ExcelWorksheetSortMapReadInfo(rowRef, rowMappings, colRef, colMappings);
    }

    private static void ParseNamedSheetViewsPart(
        ZipArchiveEntry entry,
        List<ExcelNamedSheetViewReadInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement nsv in doc.Descendants().Where(e => e.Name.LocalName == "namedSheetView"))
        {
            var filters = new List<ExcelNamedSheetViewFilterOptions>();
            foreach (XElement fltEl in nsv.Elements().Where(e => e.Name.LocalName == "nsvFilter"))
            {
                var flt = new ExcelNamedSheetViewFilterOptions
                {
                    FilterId = (string?)fltEl.Attribute("filterId"),
                    Ref = (string?)fltEl.Attribute("ref"),
                    TableId = TryParseInt((string?)fltEl.Attribute("tableId"))
                };

                foreach (XElement cfEl in fltEl.Elements().Where(e => e.Name.LocalName == "columnFilter"))
                {
                    XElement? inner = cfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "filter");
                    flt.ColumnFilters.Add(new ExcelNamedSheetViewColumnFilterOptions
                    {
                        ColumnId = TryParseInt((string?)cfEl.Attribute("colId")) ?? 0,
                        Id = (string?)cfEl.Attribute("id"),
                        HiddenButton = IsXmlTrue((string?)inner?.Attribute("hiddenButton")),
                        ShowButton = !IsXmlExplicitFalse((string?)inner?.Attribute("showButton"))
                    });
                }

                filters.Add(flt);
            }

            target.Add(new ExcelNamedSheetViewReadInfo(
                Name: ((string?)nsv.Attribute("name") ?? string.Empty).Trim(),
                Id: ((string?)nsv.Attribute("id") ?? string.Empty).Trim(),
                Filters: filters));
        }
    }

    internal static ExcelSmartArtReadInfo? TryParseSmartArtGraphicFrame(
        XElement graphicFrameEl,
        string displayName,
        SpreadsheetDrawingReadItem anchorItem,
        Dictionary<string, (string Type, string TargetPart)> drawingRels,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        XElement? relIdsEl = graphicFrameEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds");
        if (relIdsEl is null) return null;

        string? dmRid = GetNamespacedRelAttr(relIdsEl, "dm");
        string? loRid = GetNamespacedRelAttr(relIdsEl, "lo");
        string? csRid = GetNamespacedRelAttr(relIdsEl, "cs");

        if (string.IsNullOrEmpty(dmRid) ||
            !drawingRels.TryGetValue(dmRid, out var dmTarget) ||
            !entryMap.TryGetValue(dmTarget.TargetPart, out ZipArchiveEntry? dmEntry))
        {
            return null;
        }

        XDocument dataDoc = LoadXmlPartDocument(dmEntry, budget);
        XDocument? layoutDoc = TryLoadRelXmlDocument(loRid, drawingRels, entryMap, budget);
        XDocument? colorsDoc = TryLoadRelXmlDocument(csRid, drawingRels, entryMap, budget);
        XDocument? diagramDrawingDoc = TryFindCompanionDiagramDrawingDocument(dmTarget.TargetPart, drawingRels, entryMap, budget);

        SmartArtReadDiagram parsed = SmartArtXmlCodec.ReadDiagram(dataDoc, layoutDoc, colorsDoc, diagramDrawingDoc);
        return new ExcelSmartArtReadInfo(displayName, parsed, anchorItem);
    }

    internal static IReadOnlyList<ChartUserShapeModel> TryReadChartUserShapes(
        string chartPartPath,
        string? userShapesRelId,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (string.IsNullOrEmpty(userShapesRelId))
        {
            return Array.Empty<ChartUserShapeModel>();
        }

        Dictionary<string, (string Type, string TargetPart)> chartRels = ReadInternalRelsMap(chartPartPath, entryMap, budget);
        if (!chartRels.TryGetValue(userShapesRelId, out var target) ||
            !entryMap.TryGetValue(target.TargetPart, out ZipArchiveEntry? shapesEntry))
        {
            return Array.Empty<ChartUserShapeModel>();
        }

        XDocument shapesDoc = LoadXmlPartDocument(shapesEntry, budget);
        return OoxmlChartReader.ReadUserShapes(shapesDoc);
    }

    private static XDocument? TryFindCompanionDiagramDrawingDocument(
        string dataPartPath,
        Dictionary<string, (string Type, string TargetPart)> drawingRels,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        // Match dataN.xml -> drawingN.xml if present, otherwise first diagramDrawing rel
        string suffix = ExtractTrailingDigits(Path.GetFileNameWithoutExtension(dataPartPath));
        string? fallback = null;
        foreach ((string type, string targetPart) in drawingRels.Values)
        {
            if (!type.EndsWith("/diagramDrawing", StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(suffix) &&
                string.Equals(ExtractTrailingDigits(Path.GetFileNameWithoutExtension(targetPart)), suffix, StringComparison.Ordinal))
            {
                if (entryMap.TryGetValue(targetPart, out ZipArchiveEntry? matched))
                    return LoadXmlPartDocument(matched, budget);
            }
            fallback ??= targetPart;
        }

        return fallback is not null && entryMap.TryGetValue(fallback, out ZipArchiveEntry? fbEntry)
            ? LoadXmlPartDocument(fbEntry, budget)
            : null;
    }

    private static XDocument? TryLoadRelXmlDocument(
        string? relId,
        Dictionary<string, (string Type, string TargetPart)> rels,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (string.IsNullOrEmpty(relId) ||
            !rels.TryGetValue(relId, out var rel) ||
            !entryMap.TryGetValue(rel.TargetPart, out ZipArchiveEntry? entry))
        {
            return null;
        }
        return LoadXmlPartDocument(entry, budget);
    }

    private static XDocument LoadXmlPartDocument(ZipArchiveEntry entry, ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }

    private static byte[] ReadBoundedEntryAllBytes(ZipArchiveEntry entry, string partPath, ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        long total = 0;
        return OoxmlXmlSecurity.ReadBoundedBytes(s, ref total, partPath);
    }

    private static string? GetNamespacedRelAttr(XElement el, string localName)
    {
        foreach (XAttribute attr in el.Attributes())
        {
            if (string.Equals(attr.Name.LocalName, localName, StringComparison.Ordinal) &&
                attr.Name.NamespaceName.Contains("relationships", StringComparison.OrdinalIgnoreCase))
            {
                return attr.Value;
            }
        }
        return null;
    }

    private static string ExtractTrailingDigits(string text)
    {
        int i = text.Length;
        while (i > 0 && char.IsAsciiDigit(text[i - 1])) i--;
        return i < text.Length ? text[i..] : string.Empty;
    }

    private static uint? TryParseUInt(string? raw) =>
        uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : null;

    private static bool? TryParseNullableBool(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (IsXmlTrue(raw)) return true;
        if (IsXmlExplicitFalse(raw)) return false;
        return null;
    }

    #endregion
}
