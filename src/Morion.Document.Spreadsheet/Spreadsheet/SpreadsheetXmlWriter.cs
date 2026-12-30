using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Spreadsheet;

internal static partial class SpreadsheetXmlWriter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly ConditionalWeakTable<OoxmlTheme, byte[]> ThemeXmlBytesCache = new();

    private const string DefaultMainContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private const string RelOfficeDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string RelExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string RelSharedStrings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings";
    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    public static byte[] BuildPackage(WorkbookBuilder workbook) =>
        BuildPackage(workbook, DefaultMainContentType);

    public static byte[] BuildPackage(WorkbookBuilder workbook, string mainContentType)
    {
        if (CanUseDirectFastPackage(workbook))
        {
            return BuildDirectFastPackage(workbook, mainContentType);
        }

        return BuildRichOpcPackage(workbook, mainContentType);
    }

    private static bool CanUseDirectFastPackage(WorkbookBuilder workbook)
    {
        if (workbook.UseDate1904System ||
            workbook.WorkbookProtectionConfig is not null ||
            workbook.HasExtendedOoxmlFeatures ||
            workbook.HasAdvancedPartsFeatures)
        {
            return false;
        }

        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            if (WorksheetRequiresRichPackage(workbook.Sheets[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static byte[] GetOrBuildThemeXmlBytes(OoxmlTheme theme)
    {
        if (ThemeXmlBytesCache.TryGetValue(theme, out byte[]? cached))
        {
            return cached;
        }

        XDocument themeDoc = OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(theme);
        using var ms = new MemoryStream(4096);
        using (var xw = XmlWriter.Create(ms, new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        }))
        {
            themeDoc.Save(xw);
        }

        byte[] built = ms.ToArray();
        ThemeXmlBytesCache.AddOrUpdate(theme, built);
        return built;
    }

    private static byte[] BuildRichOpcPackage(
        WorkbookBuilder workbook,
        string mainContentType,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? preEvaluatedFormulas = null,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? preSpillOrigins = null)
    {
        var pkg = new OpcPackageWriter(workbook.Metadata.ModifiedUtcValue);

        pkg.AddXmlPart("docProps/core.xml", workbook.Metadata.BuildCorePropertiesXml(),
            "application/vnd.openxmlformats-package.core-properties+xml");
        pkg.AddXmlPart("docProps/app.xml", workbook.Metadata.BuildAppPropertiesXml(OoxmlDocumentKind.Spreadsheet),
            "application/vnd.openxmlformats-officedocument.extended-properties+xml");

        pkg.AddRelationship(string.Empty, RelOfficeDoc, "xl/workbook.xml");
        pkg.AddRelationship(string.Empty, RelCoreProps, "docProps/core.xml");
        pkg.AddRelationship(string.Empty, RelExtProps, "docProps/app.xml");
        EmitCustomPropertiesIfPresent(workbook, pkg);
        SpreadsheetAdvancedPartsXmlWriter.EmitThumbnailIfPresent(workbook, pkg);

        var styles = new SpreadsheetStylesRegistry(workbook.DefaultFontName, workbook.DefaultFontSizePt);
        styles.RegisterNamedCellStyles(workbook.NamedCellStyles);
        styles.RegisterCustomTableStyles(workbook.CustomTableStyles);
        var sharedStringsTable = new RichSharedStringsTable();
        var sheetEntries = new List<(string Name, int SheetId, string RelId, WorksheetVisibility Visibility)>(workbook.Sheets.Count + workbook.ChartSheets.Count);

        int drawingCounter = 0;
        int mediaCounter = 0;
        int chartCounter = 0;
        int chartStyleCounter = 0;
        int chartColorStyleCounter = 0;
        int chartDrawingCounter = 0;
        int extendedChartCounter = 0;
        int diagramCounter = 0;
        int tableCounter = 0;
        int singleCellTableCounter = 0;
        int sortMapCounter = 0;
        int namedSheetViewCounter = 0;
        int printerSettingsCounter = 0;
        int oleObjectCounter = 0;
        int pivotCounter = 0;
        int commentCounter = 0;
        int vmlCounter = 0;
        int threadedCommentCounter = 0;
        int slicerPartCounter = 0;
        int slicerCacheCounter = 0;
        int timelinePartCounter = 0;
        int timelineCacheCounter = 0;
        int queryTableCounter = 0;
        bool emittedDynamicArrayMetadata = false;
        var workbookPersons = new Dictionary<string, (string Id, string DisplayName, string UserId)>(StringComparer.OrdinalIgnoreCase);
        var usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pivotCaches = new List<(int CacheId, string CacheRelId)>();
        var workbookSlicerCaches = new List<WorkbookSlicerCacheRef>();
        var workbookTimelineCaches = new List<string>();
        (Dictionary<string, (int CacheId, int TabId)> pivotLookup, Dictionary<string, int> tableIdLookup) = BuildSlicerTargetLookups(workbook);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins;
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas;
        if (preEvaluatedFormulas is not null || preSpillOrigins is not null)
        {
            evaluatedFormulas = preEvaluatedFormulas;
            spillOrigins = preSpillOrigins;
        }
        else
        {
            evaluatedFormulas = EvaluateBuilderFormulas(workbook, out spillOrigins);
        }

        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            int sheetNum = i + 1;
            WorksheetBuilder ws = workbook.Sheets[i];
            string sheetPart = $"xl/worksheets/sheet{sheetNum}.xml";

            string? drawingRid = null;
            if (ws.Images.Count > 0 || ws.Charts.Count > 0 || ws.HasExtendedDrawingObjects || ws.HasSmartArtDiagrams)
            {
                drawingCounter++;
                string drawingPart = $"xl/drawings/drawing{drawingCounter}.xml";
                XDocument drawingDoc = BuildDrawingXml(
                    ws, pkg, drawingPart, ref mediaCounter, ref chartCounter,
                    ref chartStyleCounter, ref chartColorStyleCounter, ref chartDrawingCounter,
                    ref extendedChartCounter, ref diagramCounter);
                pkg.AddXmlPart(drawingPart, drawingDoc, "application/vnd.openxmlformats-officedocument.drawing+xml");
                drawingRid = pkg.AddRelationship(sheetPart, RelDrawing, $"../drawings/drawing{drawingCounter}.xml");
            }

            string? legacyDrawingRid = EmitSheetCommentsAndReturnLegacyDrawingRid(
                ws, pkg, sheetPart, ref commentCounter, ref vmlCounter, ref threadedCommentCounter, workbookPersons);
            string? slicerPartRid = SpreadsheetSparklinesAndSlicersXmlWriter.EmitWorksheetSlicers(
                ws, sheetPart, pkg, pivotLookup, tableIdLookup, ref slicerPartCounter, ref slicerCacheCounter, workbookSlicerCaches, S);
            string? timelinePartRid = SpreadsheetSparklinesAndSlicersXmlWriter.EmitWorksheetTimelines(
                ws, sheetPart, pkg, pivotLookup, ref timelinePartCounter, ref timelineCacheCounter, workbookTimelineCaches);
            SpreadsheetExternalDataXmlWriter.EmitWorksheetQueryTables(ws, sheetPart, pkg, ref queryTableCounter, S);
            SpreadsheetAdvancedPartsXmlWriter.EmitWorksheetSingleCellTable(ws, sheetPart, pkg, ref singleCellTableCounter, S);
            SpreadsheetAdvancedPartsXmlWriter.EmitWorksheetSortMap(ws, sheetPart, pkg, ref sortMapCounter);
            SpreadsheetAdvancedPartsXmlWriter.EmitWorksheetNamedSheetViews(ws, sheetPart, pkg, ref namedSheetViewCounter);
            string? printerSettingsRid = SpreadsheetAdvancedPartsXmlWriter.EmitPrinterSettingsIfPresent(
                ws, sheetPart, pkg, ref printerSettingsCounter);

            XDocument sheetDoc = BuildWorksheetXml(
                ws, i == 0, workbook.UseDate1904System, styles, sharedStringsTable, drawingRid, legacyDrawingRid,
                slicerPartRid, timelinePartRid, printerSettingsRid,
                pkg, sheetPart, ref mediaCounter, ref tableCounter, ref oleObjectCounter, ref emittedDynamicArrayMetadata,
                usedTableNames, evaluatedFormulas, spillOrigins);
            pkg.AddXmlPart(sheetPart, sheetDoc, "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");

            foreach (PivotTableBuilder pivot in ws.PivotTables)
            {
                pivotCounter++;
                pivotCaches.Add(PivotTableXmlWriter.EmitPivotTable(
                    pivot, workbook, sheetPart, pivotCounter, pkg, styles, S, R, evaluatedFormulas));
            }

            string sheetRid = pkg.AddRelationship("xl/workbook.xml", RelWorksheet, $"worksheets/sheet{sheetNum}.xml");
            sheetEntries.Add((ws.Name, sheetNum, sheetRid, ws.SheetVisibility));
        }

        EmitChartSheets(
            workbook, pkg, sheetEntries, ref drawingCounter, ref chartCounter,
            ref chartStyleCounter, ref chartColorStyleCounter, ref chartDrawingCounter, ref extendedChartCounter);
        List<string> externalLinkRelIds = SpreadsheetExternalDataXmlWriter.EmitExternalLinks(workbook.ExternalLinks, pkg, S, R);
        SpreadsheetExternalDataXmlWriter.EmitConnections(workbook.Connections, pkg, S);
        SpreadsheetAdvancedPartsXmlWriter.EmitXmlMappings(workbook.XmlMappingsConfig, pkg, S);
        SpreadsheetAdvancedPartsXmlWriter.EmitVolatileDependencies(workbook.VolatileDependenciesConfig, pkg, S);
        int richValueRecordCount = SpreadsheetRichDataXmlWriter.EmitRichDataParts(workbook.RichDataStoreConfig, pkg, S, R);

        string tableStyle = "TableStyleMedium2";
        string pivotStyle = "PivotStyleLight16";
        if (workbook.Theme is { } theme)
        {
            tableStyle = theme.Styles.ExcelTableStyle;
            pivotStyle = theme.Styles.ExcelPivotStyle;
            pkg.AddBinaryPart("xl/theme/theme1.xml", GetOrBuildThemeXmlBytes(theme));
            pkg.AddOverrideContentType("/xl/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
            pkg.AddRelationship("xl/workbook.xml", RelTheme, "theme/theme1.xml");
        }

        pkg.AddBinaryPart("xl/styles.xml", BuildStylesUtf8Bytes(styles, tableStyle, pivotStyle));
        pkg.AddOverrideContentType("/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        pkg.AddRelationship("xl/workbook.xml", RelStyles, "styles.xml");

        if (sharedStringsTable.HasRichText)
        {
            pkg.AddXmlPart("xl/sharedStrings.xml", sharedStringsTable.BuildXml(S),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml");
        }
        else
        {
            pkg.AddBinaryPart("xl/sharedStrings.xml", BuildSharedStringsUtf8Bytes(sharedStringsTable.ToPlainStringList()));
            pkg.AddOverrideContentType("/xl/sharedStrings.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml");
        }
        pkg.AddRelationship("xl/workbook.xml", RelSharedStrings, "sharedStrings.xml");

        if (emittedDynamicArrayMetadata || richValueRecordCount > 0)
        {
            pkg.AddXmlPart(
                ExcelFormulaXmlCompatibility.MetadataPartPath,
                SpreadsheetRichDataXmlWriter.BuildCombinedMetadataXml(emittedDynamicArrayMetadata, richValueRecordCount, S),
                ExcelFormulaXmlCompatibility.MetadataContentType);
            pkg.AddRelationship("xl/workbook.xml", ExcelFormulaXmlCompatibility.RelSheetMetadata, "metadata.xml");
        }

        if (workbookPersons.Count > 0)
        {
            var orderedPersons = new List<(string Id, string DisplayName, string UserId)>(workbookPersons.Values);
            pkg.AddXmlPart(
                "xl/persons/person.xml",
                SpreadsheetCommentsXmlWriter.BuildPersonsXml(orderedPersons),
                SpreadsheetCommentsXmlWriter.CtPersons);
            pkg.AddRelationship("xl/workbook.xml", SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
        }

        pkg.AddXmlPart("xl/workbook.xml",
            BuildWorkbookXml(workbook, sheetEntries, pivotCaches, externalLinkRelIds, workbookSlicerCaches, workbookTimelineCaches),
            mainContentType);

        return pkg.ToBytes();
    }

    private static XDocument BuildWorkbookXml(
        WorkbookBuilder workbook,
        List<(string Name, int SheetId, string RelId, WorksheetVisibility Visibility)> sheetEntries,
        List<(int CacheId, string CacheRelId)> pivotCaches,
        List<string> externalLinkRelIds,
        List<WorkbookSlicerCacheRef> slicerCaches,
        List<string> timelineCacheRelIds)
    {
        var sheetsElem = new XElement(S + "sheets");
        foreach ((string name, int id, string rid, WorksheetVisibility visibility) in sheetEntries)
        {
            var shEl = new XElement(S + "sheet",
                new XAttribute("name", SanitizeXmlFast(name)),
                new XAttribute("sheetId", id.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(R + "id", rid));
            if (visibility == WorksheetVisibility.Hidden) shEl.Add(new XAttribute("state", "hidden"));
            else if (visibility == WorksheetVisibility.VeryHidden) shEl.Add(new XAttribute("state", "veryHidden"));
            sheetsElem.Add(shEl);
        }

        // Strict ECMA-376 CT_Workbook child order: workbookPr, workbookProtection, bookViews, sheets, externalReferences, definedNames, calcPr, pivotCaches, [smartTagPr, smartTagTypes], extLst.
        var root = new XElement(S + "workbook",
            new XAttribute(XNamespace.Xmlns + "x", S.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));

        if (SpreadsheetAdvancedPartsXmlWriter.BuildWorkbookPrElement(workbook, S) is { } wbPrEl)
        {
            root.Add(wbPrEl);
        }

        if (workbook.WorkbookProtectionConfig is { } wbProt)
        {
            root.Add(ExcelProtectionHelper.BuildWorkbookProtectionElement(wbProt, S));
        }

        root.Add(SpreadsheetAdvancedPartsXmlWriter.BuildBookViewsElement(workbook, S));
        root.Add(sheetsElem);
        AppendWorkbookExternalReferences(root, externalLinkRelIds);

        if (workbook.NamedRanges.Count > 0 || HasAnyPrintDefinedNames(workbook))
        {
            var definedNames = new XElement(S + "definedNames");
            foreach (NamedRangeModel nr in workbook.NamedRanges)
            {
                var dn = new XElement(S + "definedName", new XAttribute("name", nr.Name),
                    ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(nr.Formula));
                if (!string.IsNullOrEmpty(nr.LocalSheetName))
                {
                    int localId = ResolveNamedRangeLocalSheetIndex(workbook, nr);
                    dn.Add(new XAttribute("localSheetId", localId.ToString(CultureInfo.InvariantCulture)));
                }
                definedNames.Add(dn);
            }
            AppendPrintDefinedNames(workbook, definedNames);
            root.Add(definedNames);
        }

        root.Add(SpreadsheetAdvancedPartsXmlWriter.BuildCalcPrElement(workbook, S));

        if (pivotCaches.Count > 0)
        {
            var cachesElem = new XElement(S + "pivotCaches");
            foreach ((int cacheId, string cacheRelId) in pivotCaches)
            {
                cachesElem.Add(new XElement(S + "pivotCache",
                    new XAttribute("cacheId", cacheId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(R + "id", cacheRelId)));
            }
            root.Add(cachesElem);
        }

        SpreadsheetAdvancedPartsXmlWriter.AppendWorkbookSmartTagsIfPresent(root, workbook, S);
        AppendWorkbookExtendedExtLst(root, slicerCaches, timelineCacheRelIds);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static int ResolveNamedRangeLocalSheetIndex(WorkbookBuilder workbook, NamedRangeModel nr)
    {
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            if (string.Equals(workbook.Sheets[i].Name, nr.LocalSheetName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Named range '{nr.Name}' references unknown sheet '{nr.LocalSheetName}'.");
    }

    private static XDocument BuildWorksheetXml(
        WorksheetBuilder ws,
        bool isFirstSheet,
        bool isDate1904,
        SpreadsheetStylesRegistry styles,
        RichSharedStringsTable sharedStringsTable,
        string? drawingRid,
        string? legacyDrawingRid,
        string? slicerPartRid,
        string? timelinePartRid,
        string? printerSettingsRid,
        OpcPackageWriter pkg,
        string sheetPart,
        ref int mediaCounter,
        ref int tableCounter,
        ref int oleObjectCounter,
        ref bool emittedDynamicArrayMetadata,
        HashSet<string> usedTableNames,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        var root = new XElement(S + "worksheet",
            new XAttribute(XNamespace.Xmlns + "x", S.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));

        XElement? sheetPr = SpreadsheetVisualsXmlWriter.BuildSheetPrElement(ws, S);
        if (sheetPr is not null)
        {
            root.Add(sheetPr);
        }

        string dimensionRef = ComputeDimensionRef(ws, evaluatedFormulas);
        root.Add(new XElement(S + "dimension", new XAttribute("ref", dimensionRef)));

        root.Add(BuildRichSheetViews(ws, isFirstSheet));
        root.Add(SpreadsheetAdvancedPartsXmlWriter.BuildSheetFormatPrElement(ws, S));

        XElement? colsElem = BuildRichColsElement(ws);
        if (colsElem is not null)
        {
            root.Add(colsElem);
        }

        root.Add(BuildSheetData(
            ws, isDate1904, styles, sharedStringsTable, ref emittedDynamicArrayMetadata, evaluatedFormulas, spillOrigins));

        if (ws.SheetCalcFullCalcOnLoadValue is bool sheetFullCalc)
        {
            root.Add(new XElement(S + "sheetCalcPr", new XAttribute("fullCalcOnLoad", sheetFullCalc ? "1" : "0")));
        }

        if (ws.ProtectionConfig is { } sheetProt)
        {
            root.Add(ExcelProtectionHelper.BuildSheetProtectionElement(sheetProt, S));
        }

        if (ws.ProtectedRanges.Count > 0)
        {
            var prContainer = new XElement(S + "protectedRanges");
            foreach (ProtectedRangeOptions pr in ws.ProtectedRanges)
            {
                prContainer.Add(ExcelProtectionHelper.BuildProtectedRangeElement(pr, S));
            }
            root.Add(prContainer);
        }

        if (SpreadsheetAdvancedPartsXmlWriter.BuildScenariosElement(ws, S) is { } scenariosEl)
        {
            root.Add(scenariosEl);
        }

        if (!string.IsNullOrWhiteSpace(ws.AutoFilterRange))
        {
            root.Add(ExcelAutoFilterBuilder.BuildAutoFilterElement(ws.AutoFilterRange!, ws.AutoFilterConfig, S));
        }

        if (ws.StandaloneSortState is not null)
        {
            root.Add(ExcelAutoFilterBuilder.BuildSortStateElement(ws.StandaloneSortState, S));
        }

        if (SpreadsheetAdvancedPartsXmlWriter.BuildDataConsolidateElement(ws.DataConsolidateConfig, S) is { } dcEl)
        {
            root.Add(dcEl);
        }

        if (SpreadsheetAdvancedPartsXmlWriter.BuildCustomSheetViewsElement(ws, S) is { } csvEl)
        {
            root.Add(csvEl);
        }

        if (ws.MergedRanges.Count > 0)
        {
            var mergeCells = new XElement(S + "mergeCells",
                new XAttribute("count", ws.MergedRanges.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (string range in ws.MergedRanges)
            {
                mergeCells.Add(new XElement(S + "mergeCell", new XAttribute("ref", range)));
            }
            root.Add(mergeCells);
        }

        if (SpreadsheetAdvancedPartsXmlWriter.BuildPhoneticPrElement(ws.PhoneticPropertiesConfig, S) is { } phoneticPrEl)
        {
            root.Add(phoneticPrEl);
        }

        SpreadsheetAnalyticsXmlWriter.AppendConditionalFormattings(root, ws, styles, S);

        XElement? dvElem = SpreadsheetAnalyticsXmlWriter.BuildDataValidationsElement(ws, S);
        if (dvElem is not null)
        {
            root.Add(dvElem);
        }

        XElement? hlElem = SpreadsheetAnalyticsXmlWriter.BuildHyperlinksElement(ws, pkg, sheetPart, S, R);
        if (hlElem is not null)
        {
            root.Add(hlElem);
        }

        SpreadsheetPageSetup ps = ws.PageSetupConfig;
        XElement? printOptions = BuildPrintOptionsElement(ps);
        if (printOptions is not null)
        {
            root.Add(printOptions);
        }

        root.Add(new XElement(S + "pageMargins",
            new XAttribute("left", ps.MarginLeftInches.ToString("G", CultureInfo.InvariantCulture)),
            new XAttribute("right", ps.MarginRightInches.ToString("G", CultureInfo.InvariantCulture)),
            new XAttribute("top", ps.MarginTopInches.ToString("G", CultureInfo.InvariantCulture)),
            new XAttribute("bottom", ps.MarginBottomInches.ToString("G", CultureInfo.InvariantCulture)),
            new XAttribute("header", ps.MarginHeaderInches.ToString("G", CultureInfo.InvariantCulture)),
            new XAttribute("footer", ps.MarginFooterInches.ToString("G", CultureInfo.InvariantCulture))));

        root.Add(SpreadsheetAdvancedPartsXmlWriter.BuildPageSetupElement(ps, printerSettingsRid, S, R));

        XElement? headerFooter = SpreadsheetVisualsXmlWriter.BuildHeaderFooterElement(ws, S);
        if (headerFooter is not null)
        {
            root.Add(headerFooter);
        }

        XElement? rowBreaks = BuildBreaksElement("rowBreaks", ws.RowBreakIndices, 16383);
        if (rowBreaks is not null) root.Add(rowBreaks);

        XElement? colBreaks = BuildBreaksElement("colBreaks", ws.ColumnBreakIndices, 1048575);
        if (colBreaks is not null) root.Add(colBreaks);

        if (SpreadsheetAdvancedPartsXmlWriter.BuildCellWatchesElement(ws.CellWatches, S) is { } cwEl)
        {
            root.Add(cwEl);
        }

        if (SpreadsheetAdvancedPartsXmlWriter.BuildIgnoredErrorsElement(ws.IgnoredErrors, S) is { } ieEl)
        {
            root.Add(ieEl);
        }

        if (!string.IsNullOrEmpty(drawingRid))
        {
            root.Add(new XElement(S + "drawing", new XAttribute(R + "id", drawingRid)));
        }

        if (!string.IsNullOrEmpty(legacyDrawingRid))
        {
            root.Add(new XElement(S + "legacyDrawing", new XAttribute(R + "id", legacyDrawingRid)));
        }

        XElement? picture = SpreadsheetVisualsXmlWriter.EmitPictureElement(ws, pkg, sheetPart, ref mediaCounter, S, R);
        if (picture is not null)
        {
            root.Add(picture);
        }

        if (SpreadsheetAdvancedPartsXmlWriter.EmitOleObjectsElement(ws, sheetPart, pkg, ref oleObjectCounter, S, R) is { } oleEl)
        {
            root.Add(oleEl);
        }

        XElement? tablePartsElem = SpreadsheetAnalyticsXmlWriter.EmitExcelTablesAndBuildTableParts(
            ws, pkg, sheetPart, ref tableCounter, usedTableNames, S, R);
        if (tablePartsElem is not null)
        {
            root.Add(tablePartsElem);
        }

        XElement? extLst = SpreadsheetX14XmlWriter.BuildWorksheetExtLst(ws, S, R, slicerPartRid, timelinePartRid);
        if (extLst is not null)
        {
            root.Add(extLst);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static string ComputeDimensionRef(
        WorksheetBuilder ws,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas)
    {
        if (!TryComputeDimensionCoords(ws, evaluatedFormulas, out int minR, out int minC, out int maxR, out int maxC))
        {
            return "A1";
        }

        string tl = SpreadsheetReferenceHelper.ToCellRef(minR, minC);
        if (minR == maxR && minC == maxC)
        {
            return tl;
        }

        string br = SpreadsheetReferenceHelper.ToCellRef(maxR, maxC);
        return string.Concat(tl, ":", br);
    }

    private static bool TryComputeDimensionCoords(
        WorksheetBuilder ws,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        out int minR,
        out int minC,
        out int maxR,
        out int maxC)
    {
        minR = int.MaxValue;
        minC = int.MaxValue;
        maxR = 1;
        maxC = 1;
        bool any = false;

        if (ws.CanUseCompactCells)
        {
            if (ws.CompactCellCount > 0)
            {
                (minR, minC, maxR, maxC) = ws.CompactBounds;
                any = true;
            }
        }
        else
        {
            foreach ((int r, int c) in ws.Cells.Keys)
            {
                any = true;
                if (r < minR) minR = r;
                if (c < minC) minC = c;
                if (r > maxR) maxR = r;
                if (c > maxC) maxC = c;
            }
        }

        if (evaluatedFormulas is not null)
        {
            foreach ((string sheetName, int r, int c) in evaluatedFormulas.Keys)
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(sheetName, ws.Name)) continue;
                any = true;
                if (r < minR) minR = r;
                if (c < minC) minC = c;
                if (r > maxR) maxR = r;
                if (c > maxC) maxC = c;
            }
        }

        return any;
    }

    private static XElement BuildSheetData(
        WorksheetBuilder ws,
        bool isDate1904,
        SpreadsheetStylesRegistry styles,
        RichSharedStringsTable sharedStringsTable,
        ref bool emittedDynamicArrayMetadata,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        var sheetData = new XElement(S + "sheetData");
        Dictionary<(int Row, int Col), SpreadsheetCellBuilder> cellsMap = ws.Cells;
        Dictionary<(int Row, int Col), FormulaValue>? spilledMap = null;

        int auxRowCount = ws.RowHeightsMap.Count + ws.HiddenRowsSet.Count + ws.RowOutlineLevelsMap.Count + ws.CollapsedRowsSet.Count;
        int maxEntries = cellsMap.Count + auxRowCount + (evaluatedFormulas?.Count ?? 0);
        if (maxEntries == 0)
        {
            return sheetData;
        }

        SortableCellEntry[] rented = ArrayPool<SortableCellEntry>.Shared.Rent(maxEntries);
        int count = 0;
        try
        {
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellBuilder> kvp in cellsMap)
            {
                rented[count++] = new SortableCellEntry(PackRowCol(kvp.Key.Row, kvp.Key.Col), kvp.Value);
            }

            if (evaluatedFormulas is not null)
            {
                foreach (KeyValuePair<(string SheetName, int Row1Based, int Column1Based), FormulaValue> kvp in evaluatedFormulas)
                {
                    if (!StringComparer.OrdinalIgnoreCase.Equals(kvp.Key.SheetName, ws.Name)) continue;
                    var coord = (kvp.Key.Row1Based, kvp.Key.Column1Based);
                    if (cellsMap.TryGetValue(coord, out SpreadsheetCellBuilder? existingCell) &&
                        existingCell.ValueKind != SpreadsheetCellValueKind.Empty)
                    {
                        continue;
                    }

                    spilledMap ??= new Dictionary<(int Row, int Col), FormulaValue>();
                    spilledMap[coord] = kvp.Value;
                    if (existingCell is null)
                    {
                        rented[count++] = new SortableCellEntry(PackRowCol(coord.Row1Based, coord.Column1Based), null);
                    }
                }
            }

            foreach (int r in ws.RowHeightsMap.Keys) rented[count++] = new SortableCellEntry(PackRowCol(r, 0), null);
            foreach (int r in ws.HiddenRowsSet) rented[count++] = new SortableCellEntry(PackRowCol(r, 0), null);
            foreach (int r in ws.RowOutlineLevelsMap.Keys) rented[count++] = new SortableCellEntry(PackRowCol(r, 0), null);
            foreach (int r in ws.CollapsedRowsSet) rented[count++] = new SortableCellEntry(PackRowCol(r, 0), null);

            if (count == 0)
            {
                return sheetData;
            }

            rented.AsSpan(0, count).Sort(SortableCellEntryComparer.Instance);

            int idx = 0;
            while (idx < count)
            {
                int rowNum = UnpackRow(rented[idx].PackedCoord);
                var rowElem = new XElement(S + "row", new XAttribute("r", rowNum.ToString(CultureInfo.InvariantCulture)));
                if (ws.RowHeightsMap.TryGetValue(rowNum, out double ht))
                {
                    rowElem.Add(new XAttribute("ht", ht.ToString("G", CultureInfo.InvariantCulture)));
                    rowElem.Add(new XAttribute("customHeight", "1"));
                }
                ApplyRichRowAttributes(ws, rowNum, rowElem);

                while (idx < count && UnpackRow(rented[idx].PackedCoord) == rowNum)
                {
                    int colNum = UnpackCol(rented[idx].PackedCoord);
                    SpreadsheetCellBuilder? cell = rented[idx].Cell;
                    idx++;
                    if (colNum == 0)
                    {
                        continue;
                    }

                    var cElem = new XElement(S + "c",
                        new XAttribute("r", SpreadsheetReferenceHelper.ToCellRef(rowNum, colNum)));

                    if (cell is null)
                    {
                        if (spilledMap is not null && spilledMap.TryGetValue((rowNum, colNum), out FormulaValue spilledVal))
                        {
                            SpreadsheetFormulaEvaluator.ApplyScalarValueToSpilledCellElement(cElem, S, spilledVal);
                        }
                        rowElem.Add(cElem);
                        continue;
                    }

                    ws.ColumnFormatsMap.TryGetValue(colNum, out string? colFmt);
                    bool isUnderline = ws.AutoHyperlinkStyledCells.Count > 0 && ws.AutoHyperlinkStyledCells.Contains((rowNum, colNum));
                    int styleIdx = styles.ResolveStyleIndex(cell, colFmt, isUnderline);
                    if (styleIdx > 0)
                    {
                        cElem.Add(new XAttribute("s", styleIdx.ToString(CultureInfo.InvariantCulture)));
                    }
                    if (cell.RichValueMetadataIndex is int vmIdx && vmIdx > 0)
                    {
                        cElem.Add(new XAttribute("vm", vmIdx.ToString(CultureInfo.InvariantCulture)));
                    }

                    switch (cell.ValueKind)
                    {
                        case SpreadsheetCellValueKind.Empty:
                            if (spilledMap is not null && spilledMap.TryGetValue((rowNum, colNum), out FormulaValue emptySpilledVal))
                            {
                                SpreadsheetFormulaEvaluator.ApplyScalarValueToSpilledCellElement(cElem, S, emptySpilledVal);
                            }
                            break;
                        case SpreadsheetCellValueKind.Text:
                            int sstIdx = sharedStringsTable.AddPlain(cell.StringValue);
                            cElem.Add(new XAttribute("t", "s"));
                            cElem.Add(new XElement(S + "v", sstIdx.ToString(CultureInfo.InvariantCulture)));
                            break;
                        case SpreadsheetCellValueKind.RichText:
                            int rtIdx = cell.RichTextRuns is { Count: > 0 } runs
                                ? sharedStringsTable.AddRichText(runs)
                                : sharedStringsTable.AddPlain(cell.StringValue);
                            cElem.Add(new XAttribute("t", "s"));
                            cElem.Add(new XElement(S + "v", rtIdx.ToString(CultureInfo.InvariantCulture)));
                            break;
                        case SpreadsheetCellValueKind.Number:
                            if (cell.HasExactInt64)
                            {
                                cElem.Add(new XElement(S + "v", cell.ExactInt64Value.ToString(CultureInfo.InvariantCulture)));
                            }
                            else if (isDate1904 && cell.RawDateValue.HasValue)
                            {
                                double serial1904 = ExcelDateHelper.ToExcelSerial(cell.RawDateValue.Value, isDate1904: true);
                                cElem.Add(new XElement(S + "v", serial1904.ToString("G17", CultureInfo.InvariantCulture)));
                            }
                            else if (!double.IsFinite(cell.NumericValue))
                            {
                                cElem.Add(new XAttribute("t", "e"));
                                cElem.Add(new XElement(S + "v", FormulaValue.NumError));
                            }
                            else
                            {
                                cElem.Add(new XElement(S + "v", cell.ExactNumericText ?? cell.NumericValue.ToString("G17", CultureInfo.InvariantCulture)));
                            }
                            break;
                        case SpreadsheetCellValueKind.Boolean:
                            cElem.Add(new XAttribute("t", "b"));
                            cElem.Add(new XElement(S + "v", cell.BoolValue ? "1" : "0"));
                            break;
                        case SpreadsheetCellValueKind.Formula:
                            string rawFormula = SanitizeXmlFast(cell.FormulaText ?? "0");
                            string xmlFormula = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rawFormula);
                            var fElem = new XElement(S + "f", xmlFormula);
                            FormulaArea spillArea = default;
                            bool hasSpill = spillOrigins is not null &&
                                            spillOrigins.TryGetValue((ws.Name, rowNum, colNum), out spillArea) &&
                                            (spillArea.RowCount > 1 || spillArea.ColCount > 1);
                            bool isDynamicArray = cell.IsDynamicArrayFormula ||
                                                  hasSpill ||
                                                  ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(rawFormula);
                            if (isDynamicArray)
                            {
                                cElem.SetAttributeValue("cm", "1");
                                emittedDynamicArrayMetadata = true;
                            }
                            if (hasSpill)
                            {
                                string tl = SpreadsheetReferenceHelper.ToCellRef(spillArea.StartRow, spillArea.StartCol);
                                string br = SpreadsheetReferenceHelper.ToCellRef(spillArea.EndRow, spillArea.EndCol);
                                fElem.SetAttributeValue("t", "array");
                                fElem.SetAttributeValue("ref", $"{tl}:{br}");
                            }
                            cElem.Add(fElem);
                            if (evaluatedFormulas is not null &&
                                evaluatedFormulas.TryGetValue((ws.Name, rowNum, colNum), out FormulaValue evaluated))
                            {
                                SpreadsheetFormulaEvaluator.ApplyFormulaValueToCellElement(cElem, S, fElem, evaluated);
                            }
                            break;
                    }

                    rowElem.Add(cElem);
                }

                sheetData.Add(rowElem);
            }
        }
        finally
        {
            ArrayPool<SortableCellEntry>.Shared.Return(rented, clearArray: true);
        }

        return sheetData;
    }

    private static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? EvaluateBuilderFormulas(
        WorkbookBuilder workbook,
        out IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        spillOrigins = null;
        bool hasAnyFormula = false;
        for (int s = 0; s < workbook.Sheets.Count && !hasAnyFormula; s++)
        {
            WorksheetBuilder ws = workbook.Sheets[s];
            if (ws.CanUseCompactCells)
            {
                continue;
            }

            foreach (SpreadsheetCellBuilder cell in ws.Cells.Values)
            {
                if (cell.ValueKind == SpreadsheetCellValueKind.Formula)
                {
                    hasAnyFormula = true;
                    break;
                }
            }
        }

        if (!hasAnyFormula)
        {
            return null;
        }

        var inMemorySheets = new List<InMemoryWorksheet>(workbook.Sheets.Count);
        for (int s = 0; s < workbook.Sheets.Count; s++)
        {
            WorksheetBuilder ws = workbook.Sheets[s];
            var cells = new List<InMemorySpreadsheetCell>(ws.Cells.Count);
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellBuilder> kvp in ws.Cells)
            {
                (int row, int col) = kvp.Key;
                SpreadsheetCellBuilder cell = kvp.Value;
                switch (cell.ValueKind)
                {
                    case SpreadsheetCellValueKind.Text:
                    case SpreadsheetCellValueKind.RichText:
                        cells.Add(new InMemorySpreadsheetCell(row, col, SpreadsheetReadValueType.Text, cell.StringValue ?? string.Empty));
                        break;
                    case SpreadsheetCellValueKind.Number:
                        double evalNum = workbook.UseDate1904System && cell.RawDateValue.HasValue
                            ? ExcelDateHelper.ToExcelSerial(cell.RawDateValue.Value, isDate1904: true)
                            : cell.NumericValue;
                        cells.Add(new InMemorySpreadsheetCell(
                            row, col, SpreadsheetReadValueType.Number,
                            workbook.UseDate1904System && cell.RawDateValue.HasValue ? null : cell.ExactNumericText,
                            NumericValue: evalNum));
                        break;
                    case SpreadsheetCellValueKind.Boolean:
                        cells.Add(new InMemorySpreadsheetCell(
                            row, col, SpreadsheetReadValueType.Boolean,
                            cell.BoolValue ? "TRUE" : "FALSE",
                            BoolValue: cell.BoolValue));
                        break;
                    case SpreadsheetCellValueKind.Formula:
                        cells.Add(new InMemorySpreadsheetCell(
                            row, col, SpreadsheetReadValueType.Empty, null,
                            Formula: cell.FormulaText ?? "0"));
                        break;
                }
            }

            inMemorySheets.Add(new InMemoryWorksheet(ws.Name, cells));
        }

        var definedNames = new List<SpreadsheetDefinedName>(workbook.NamedRanges.Count);
        foreach (NamedRangeModel nr in workbook.NamedRanges)
        {
            int? localSheetId = null;
            if (!string.IsNullOrEmpty(nr.LocalSheetName))
            {
                int idx = workbook.Sheets.FindIndex(s =>
                    string.Equals(s.Name, nr.LocalSheetName, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) localSheetId = idx;
            }
            definedNames.Add(new SpreadsheetDefinedName(nr.Name, nr.Formula, localSheetId));
        }

        var tables = new List<SpreadsheetTableMetadata>();
        foreach (WorksheetBuilder ws in workbook.Sheets)
        {
            foreach (ExcelTableModel tbl in ws.ExcelTables)
            {
                (int r1, int c1, int _, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(tbl.Range);
                var colNames = new List<string>(c2 - c1 + 1);
                for (int c = c1; c <= c2; c++)
                {
                    colNames.Add(SpreadsheetAnalyticsXmlWriter.ExtractCellHeaderText(ws, r1, c, c - c1 + 1));
                }
                tables.Add(new SpreadsheetTableMetadata(tbl.Name, ws.Name, tbl.Range, colNames, HasHeaderRow: tbl.HasHeaderRow, HasTotalsRow: tbl.ShowTotalsRow));
            }
        }

        IReadOnlyList<ExcelExternalLinkReadInfo>? inMemoryExternalLinks = BuildInMemoryExternalLinks(workbook);
        FormulaEvaluationOptions? evalOptions = workbook.UseDate1904System
            ? new FormulaEvaluationOptions(Use1904DateSystem: true)
            : null;
        return SpreadsheetFormulaEvaluator.EvaluateAllFormulas(
            inMemorySheets, definedNames, tables, out spillOrigins, options: evalOptions, externalLinks: inMemoryExternalLinks);
    }
}
