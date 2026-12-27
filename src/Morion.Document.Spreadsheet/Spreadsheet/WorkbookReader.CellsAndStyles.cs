using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

public static partial class WorkbookReader
{
    internal static SpreadsheetCellData ReadCellElement(
        XmlReader reader,
        int rowNumber,
        ref int runningCol,
        string[] sharedStrings,
        ExcelStyleLookup styles,
        bool isDate1904,
        StringBuilder inlineBuilder,
        Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)>? sharedFormulas = null,
        string?[]? sharedPhonetics = null,
        IReadOnlyList<ExcelRichTextRun>?[]? sharedRichTexts = null,
        WorkbookMetadataReadLookup? metadataLookup = null)
    {
        string? cellRef = null;
        string? cellType = null;
        int? styleIndex = null;
        int? cellMetaIndex = null;
        int? valueMetaIndex = null;

        if (reader.MoveToFirstAttribute())
        {
            do
            {
                switch (reader.LocalName)
                {
                    case "r":
                        cellRef = reader.Value;
                        break;
                    case "t":
                        cellType = reader.Value;
                        break;
                    case "s":
                        if (int.TryParse(reader.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sVal))
                            styleIndex = sVal;
                        break;
                    case "cm":
                        if (int.TryParse(reader.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cmVal))
                            cellMetaIndex = cmVal;
                        break;
                    case "vm":
                        if (int.TryParse(reader.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int vmVal))
                            valueMetaIndex = vmVal;
                        break;
                }
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        int cellRow = rowNumber;
        int cellCol;
        if (!string.IsNullOrEmpty(cellRef) && TryParseCellAddress(cellRef.AsSpan(), out int parsedRow, out int parsedCol))
        {
            cellRow = parsedRow;
            cellCol = parsedCol;
            runningCol = parsedCol;
        }
        else
        {
            cellCol = ++runningCol;
        }

        string? rawValue = null, formulaText = null, inlineText = null, inlinePhonetic = null, arrayFormulaRef = null;
        List<ExcelRichTextRun>? inlineRichRuns = null;
        if (!reader.IsEmptyElement)
        {
            int cellDepth = reader.Depth;
            bool moved = reader.Read();
            while (moved)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == cellDepth && reader.LocalName == "c")
                {
                    break;
                }

                if (reader.NodeType == XmlNodeType.Element)
                {
                    switch (reader.LocalName)
                    {
                        case "v":
                            rawValue = reader.ReadElementContentAsString();
                            moved = !reader.EOF;
                            continue;

                        case "f":
                            string? fTypeAttr = reader.GetAttribute("t");
                            string? fRefAttr = reader.GetAttribute("ref");
                            if (string.Equals(fTypeAttr, "array", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrWhiteSpace(fRefAttr))
                            {
                                arrayFormulaRef = fRefAttr.Trim();
                            }
                            formulaText = ReadFormulaElement(reader, cellRow, cellCol, sharedFormulas);
                            moved = !reader.EOF;
                            continue;

                        case "is":
                            StringBuilder? phSb = null;
                            inlineText = ReadRichTextContainerWithRuns(reader, "is", inlineBuilder, ref phSb, out inlineRichRuns);
                            if (phSb is { Length: > 0 }) inlinePhonetic = phSb.ToString();
                            break;
                    }
                }

                moved = reader.Read();
            }
        }

        bool isDynamicArray = cellMetaIndex.HasValue &&
                              metadataLookup is not null &&
                              metadataLookup.DynamicArrayCellMetadataIndices.Contains(cellMetaIndex.Value);
        int? richValueIndex = valueMetaIndex.HasValue &&
                              metadataLookup is not null &&
                              metadataLookup.ValueMetadataToRichValueIndex.TryGetValue(valueMetaIndex.Value, out int rvIdx)
            ? rvIdx
            : null;

        return BuildCellData(
            cellRow, cellCol, cellType, styleIndex, rawValue, inlineText, formulaText, sharedStrings, styles, isDate1904,
            sharedPhonetics, inlinePhonetic, arrayFormulaRef, sharedRichTexts, inlineRichRuns,
            cellMetaIndex, valueMetaIndex, isDynamicArray, richValueIndex);
    }

    private static WorksheetReadData ParseWorksheet(
        string name,
        int sheetIndex,
        string partPath,
        ZipArchiveEntry sheetEntry,
        string[] sharedStrings,
        ExcelStyleLookup styles,
        bool isDate1904,
        List<string>? tableRelIds = null,
        string?[]? sharedPhonetics = null,
        ZipEntryBudget? budget = null,
        IReadOnlyList<ExcelRichTextRun>?[]? sharedRichTexts = null,
        WorksheetVisibility visibility = WorksheetVisibility.Visible,
        Dictionary<string, ZipArchiveEntry>? entryMap = null,
        Dictionary<string, string>? personDisplayNames = null,
        WorkbookExtendedLookupContext? cacheContext = null,
        WorkbookMetadataReadLookup? metadataLookup = null)
    {
        var rows = new List<SpreadsheetRowData>();
        var mergedRanges = new List<string>();
        var columnWidths = new Dictionary<int, double>();
        var rowHeights = new Dictionary<int, double>();
        var hiddenRows = new HashSet<int>();
        var hiddenColumns = new HashSet<int>();
        var columnOutlineLevels = new Dictionary<int, int>();
        var rowOutlineLevels = new Dictionary<int, int>();
        var conditionalFormats = new List<SpreadsheetConditionalFormatRule>();
        var dataValidations = new List<ExcelDataValidationReadInfo>();
        var sparklineGroups = new List<ExcelSparklineGroupReadInfo>();
        var rawHyperlinks = new List<(string CellRef, string? RelId, string? Location, string? Tooltip, string? Display)>();
        var protectedRanges = new List<ExcelProtectedRangeReadInfo>();
        var rowBreaks = new List<int>();
        var colBreaks = new List<int>();
        var ignoredErrors = new List<ExcelIgnoredErrorReadInfo>();
        var customSheetViews = new List<ExcelCustomSheetViewReadInfo>();
        var cellWatches = new List<string>();
        var rawOleObjects = new List<XElement>();
        var dynamicArrayCells = new List<string>();
        var richValueCells = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        ExcelAutoFilterReadInfo? autoFilter = null;
        ExcelSortStateReadInfo? sortState = null;
        ExcelSheetViewReadInfo? sheetView = null;
        ExcelSheetProtectionReadInfo? protection = null;
        string? tabColorHex = null;
        bool? outlineSummaryBelow = null, outlineSummaryRight = null;
        bool fitToPage = false;
        ExcelSheetFormatPropertiesReadInfo? sheetFormatPr = null;
        ExcelSheetCalcPropertiesReadInfo? sheetCalcPr = null;
        ExcelScenariosReadInfo? scenarios = null;
        ExcelDataConsolidateReadInfo? dataConsolidate = null;
        ExcelPhoneticPropertiesReadInfo? phoneticPr = null;
        string? pageSetupRelId = null, pictureRelId = null;

        bool hasPageSetupData = false;
        string? psOrient = null, psPageOrder = null, psCellComments = null, psErrors = null;
        int? psPaper = null, psScale = null, psFitW = null, psFitH = null, psCopies = null, psFirstPageNumber = null;
        bool psBlackAndWhite = false, psDraft = false;
        double? mLeft = null, mRight = null, mTop = null, mBottom = null, mHeader = null, mFooter = null;
        bool printGridLines = false, printHeadings = false, hCenter = false, vCenter = false;
        string? oddH = null, oddF = null, evenH = null, evenF = null, firstH = null, firstF = null;
        bool diffOddEven = false, diffFirst = false;

        var coordLookup = new Dictionary<(int Row, int Col), SpreadsheetCellData>();
        var sharedFormulas = new Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)>();

        using Stream stream = OpenBoundedEntryStream(sheetEntry, budget);
        using var reader = XmlReader.Create(stream, CreateStreamingXmlReaderSettings());

        int currentRowNum = 0;
        var rowCells = new List<SpreadsheetCellData>(16);
        var inlineBuilder = new StringBuilder(64);

        bool moved = reader.Read();
        while (moved)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                moved = reader.Read();
                continue;
            }

            switch (reader.LocalName)
            {
                case "sheetPr" when reader.Depth == 1:
                    if (XNode.ReadFrom(reader) is XElement sheetPrEl)
                        (tabColorHex, outlineSummaryBelow, outlineSummaryRight, fitToPage) = ParseSheetPrElement(sheetPrEl);
                    moved = !reader.EOF;
                    continue;

                case "sheetView" when sheetView is null:
                    if (XNode.ReadFrom(reader) is XElement svEl)
                        sheetView = ParseSheetViewElement(svEl);
                    moved = !reader.EOF;
                    continue;

                case "sheetFormatPr" when reader.Depth == 1:
                    if (XNode.ReadFrom(reader) is XElement sfpEl)
                        sheetFormatPr = ParseSheetFormatPrElement(sfpEl);
                    moved = !reader.EOF;
                    continue;

                case "col":
                    ParseColMetadata(reader, columnWidths, hiddenColumns, columnOutlineLevels);
                    break;

                case "row":
                {
                    currentRowNum = int.TryParse(reader.GetAttribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRow)
                        ? parsedRow
                        : currentRowNum + 1;

                    if (double.TryParse(reader.GetAttribute("ht"), NumberStyles.Float, CultureInfo.InvariantCulture, out double htVal) &&
                        double.IsFinite(htVal) && htVal > 0.0)
                    {
                        rowHeights[currentRowNum] = htVal;
                    }

                    string? hiddenAttr = reader.GetAttribute("hidden");
                    if (string.Equals(hiddenAttr, "1", StringComparison.Ordinal) ||
                        string.Equals(hiddenAttr, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        hiddenRows.Add(currentRowNum);
                    }

                    if (int.TryParse(reader.GetAttribute("outlineLevel"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rowLvl) && rowLvl > 0)
                    {
                        rowOutlineLevels[currentRowNum] = rowLvl;
                    }

                    if (!reader.IsEmptyElement)
                    {
                        rowCells.Clear();
                        int rowDepth = reader.Depth;
                        int runningCol = 0;

                        while (reader.Read())
                        {
                            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rowDepth && reader.LocalName == "row") break;
                            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "c") continue;

                            SpreadsheetCellData cell = ReadCellElement(
                                reader, currentRowNum, ref runningCol, sharedStrings, styles, isDate1904,
                                inlineBuilder, sharedFormulas, sharedPhonetics, sharedRichTexts, metadataLookup);

                            rowCells.Add(cell);
                            coordLookup[(cell.Row1Based, cell.Column1Based)] = cell;
                            if (cell.IsDynamicArray) dynamicArrayCells.Add(cell.Address);
                            if (cell.RichValueIndex.HasValue) richValueCells[cell.Address] = cell.RichValueIndex.Value;
                        }

                        if (rowCells.Count > 0) rows.Add(BuildRowData(currentRowNum, rowCells));
                    }
                    break;
                }

                case "sheetCalcPr":
                    sheetCalcPr = new ExcelSheetCalcPropertiesReadInfo(IsXmlTrue(reader.GetAttribute("fullCalcOnLoad")));
                    break;

                case "sheetProtection":
                    if (XNode.ReadFrom(reader) is XElement spEl)
                        protection = ParseSheetProtectionElement(spEl);
                    moved = !reader.EOF;
                    continue;

                case "protectedRange":
                    if (XNode.ReadFrom(reader) is XElement prEl)
                        protectedRanges.Add(ParseProtectedRangeElement(prEl));
                    moved = !reader.EOF;
                    continue;

                case "scenarios":
                    if (XNode.ReadFrom(reader) is XElement scEl)
                        scenarios = ParseScenariosElement(scEl);
                    moved = !reader.EOF;
                    continue;

                case "autoFilter":
                    if (XNode.ReadFrom(reader) is XElement afEl)
                        autoFilter = ParseAutoFilterElement(afEl);
                    moved = !reader.EOF;
                    continue;

                case "sortState":
                    if (XNode.ReadFrom(reader) is XElement ssEl)
                        sortState = ParseSortStateElement(ssEl);
                    moved = !reader.EOF;
                    continue;

                case "dataConsolidate":
                    if (XNode.ReadFrom(reader) is XElement dcEl)
                        dataConsolidate = ParseDataConsolidateElement(dcEl);
                    moved = !reader.EOF;
                    continue;

                case "customSheetViews":
                    if (XNode.ReadFrom(reader) is XElement csvEl)
                        customSheetViews.AddRange(ParseCustomSheetViewsElement(csvEl));
                    moved = !reader.EOF;
                    continue;

                case "mergeCell":
                {
                    string? mergeRef = reader.GetAttribute("ref");
                    if (!string.IsNullOrWhiteSpace(mergeRef)) mergedRanges.Add(mergeRef.Trim());
                    break;
                }

                case "phoneticPr":
                    if (XNode.ReadFrom(reader) is XElement ppEl)
                        phoneticPr = ParsePhoneticPrElement(ppEl);
                    moved = !reader.EOF;
                    continue;

                case "conditionalFormatting":
                    ParseConditionalFormattingBlock(reader, styles, conditionalFormats);
                    break;

                case "dataValidation":
                    if (XNode.ReadFrom(reader) is XElement dvEl)
                        dataValidations.Add(ParseDataValidationElement(dvEl, isX14: false));
                    moved = !reader.EOF;
                    continue;

                case "hyperlink":
                {
                    string? href = reader.GetAttribute("ref");
                    if (!string.IsNullOrWhiteSpace(href))
                    {
                        string? relId = reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                        ?? reader.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships")
                                        ?? reader.GetAttribute("r:id");
                        rawHyperlinks.Add((
                            href.Trim(),
                            relId,
                            reader.GetAttribute("location"),
                            reader.GetAttribute("tooltip"),
                            reader.GetAttribute("display")));
                    }
                    break;
                }

                case "printOptions":
                    hasPageSetupData = true;
                    printGridLines = IsXmlTrue(reader.GetAttribute("gridLines"));
                    printHeadings = IsXmlTrue(reader.GetAttribute("headings"));
                    hCenter = IsXmlTrue(reader.GetAttribute("horizontalCentered"));
                    vCenter = IsXmlTrue(reader.GetAttribute("verticalCentered"));
                    break;

                case "pageMargins":
                    hasPageSetupData = true;
                    mLeft = TryParseDouble(reader.GetAttribute("left"));
                    mRight = TryParseDouble(reader.GetAttribute("right"));
                    mTop = TryParseDouble(reader.GetAttribute("top"));
                    mBottom = TryParseDouble(reader.GetAttribute("bottom"));
                    mHeader = TryParseDouble(reader.GetAttribute("header"));
                    mFooter = TryParseDouble(reader.GetAttribute("footer"));
                    break;

                case "pageSetup":
                    hasPageSetupData = true;
                    psOrient = reader.GetAttribute("orientation");
                    psPaper = TryParseInt(reader.GetAttribute("paperSize"));
                    psScale = TryParseInt(reader.GetAttribute("scale"));
                    psFitW = TryParseInt(reader.GetAttribute("fitToWidth"));
                    psFitH = TryParseInt(reader.GetAttribute("fitToHeight"));
                    psPageOrder = reader.GetAttribute("pageOrder");
                    psBlackAndWhite = IsXmlTrue(reader.GetAttribute("blackAndWhite"));
                    psDraft = IsXmlTrue(reader.GetAttribute("draft"));
                    psCellComments = reader.GetAttribute("cellComments");
                    psErrors = reader.GetAttribute("errors");
                    psCopies = TryParseInt(reader.GetAttribute("copies"));
                    psFirstPageNumber = TryParseInt(reader.GetAttribute("firstPageNumber"));
                    pageSetupRelId = reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                     ?? reader.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships")
                                     ?? reader.GetAttribute("r:id");
                    break;

                case "headerFooter":
                    if (XNode.ReadFrom(reader) is XElement hfEl)
                    {
                        hasPageSetupData = true;
                        diffOddEven = IsXmlTrue((string?)hfEl.Attribute("differentOddEven"));
                        diffFirst = IsXmlTrue((string?)hfEl.Attribute("differentFirst"));
                        oddH = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "oddHeader")?.Value;
                        oddF = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "oddFooter")?.Value;
                        evenH = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "evenHeader")?.Value;
                        evenF = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "evenFooter")?.Value;
                        firstH = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "firstHeader")?.Value;
                        firstF = hfEl.Elements().FirstOrDefault(e => e.Name.LocalName == "firstFooter")?.Value;
                    }
                    moved = !reader.EOF;
                    continue;

                case "rowBreaks":
                    if (XNode.ReadFrom(reader) is XElement rbEl)
                    {
                        hasPageSetupData = true;
                        foreach (XElement brk in rbEl.Elements().Where(e => e.Name.LocalName == "brk"))
                        {
                            if (TryParseInt((string?)brk.Attribute("id")) is int brkId && brkId > 0)
                                rowBreaks.Add(brkId);
                        }
                    }
                    moved = !reader.EOF;
                    continue;

                case "colBreaks":
                    if (XNode.ReadFrom(reader) is XElement cbEl)
                    {
                        hasPageSetupData = true;
                        foreach (XElement brk in cbEl.Elements().Where(e => e.Name.LocalName == "brk"))
                        {
                            if (TryParseInt((string?)brk.Attribute("id")) is int brkId && brkId > 0)
                                colBreaks.Add(brkId);
                        }
                    }
                    moved = !reader.EOF;
                    continue;

                case "cellWatch":
                {
                    string? watchRef = reader.GetAttribute("r");
                    if (!string.IsNullOrWhiteSpace(watchRef)) cellWatches.Add(watchRef.Trim());
                    break;
                }

                case "ignoredError":
                    if (XNode.ReadFrom(reader) is XElement ieEl)
                        ignoredErrors.Add(ParseIgnoredErrorElement(ieEl));
                    moved = !reader.EOF;
                    continue;

                case "picture":
                    pictureRelId = reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                   ?? reader.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships")
                                   ?? reader.GetAttribute("r:id");
                    break;

                case "oleObjects":
                    if (XNode.ReadFrom(reader) is XElement olesEl)
                    {
                        foreach (XElement child in olesEl.Elements())
                        {
                            if (child.Name.LocalName == "oleObject")
                            {
                                rawOleObjects.Add(child);
                            }
                            else if (child.Name.LocalName == "AlternateContent")
                            {
                                XElement? chosen = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Choice")
                                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "oleObject")
                                    ?? child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback")
                                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "oleObject");
                                if (chosen is not null) rawOleObjects.Add(chosen);
                            }
                        }
                    }
                    moved = !reader.EOF;
                    continue;

                case "tablePart" when tableRelIds is not null:
                {
                    string? relId = reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                    ?? reader.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships")
                                    ?? reader.GetAttribute("r:id");
                    if (!string.IsNullOrWhiteSpace(relId)) tableRelIds.Add(relId.Trim());
                    break;
                }

                case "extLst" when reader.Depth == 1:
                    if (XNode.ReadFrom(reader) is XElement extLstEl)
                    {
                        foreach (XElement x14Dv in extLstEl.Descendants().Where(e => e.Name.LocalName == "dataValidation"))
                        {
                            dataValidations.Add(ParseDataValidationElement(x14Dv, isX14: true));
                        }
                        ParseSparklineGroupsFromExtLst(extLstEl, sparklineGroups);
                    }
                    moved = !reader.EOF;
                    continue;
            }

            moved = reader.Read();
        }

        IReadOnlyList<ExcelHyperlinkReadInfo> hyperlinks = Array.Empty<ExcelHyperlinkReadInfo>();
        IReadOnlyList<ExcelLegacyCommentInfo> legacyComments = Array.Empty<ExcelLegacyCommentInfo>();
        IReadOnlyList<ExcelThreadedCommentInfo> threadedComments = Array.Empty<ExcelThreadedCommentInfo>();
        IReadOnlyList<ExcelSlicerReadInfo> slicers = Array.Empty<ExcelSlicerReadInfo>();
        IReadOnlyList<ExcelTimelineReadInfo> timelines = Array.Empty<ExcelTimelineReadInfo>();
        IReadOnlyList<SpreadsheetDrawingReadItem> drawings = Array.Empty<SpreadsheetDrawingReadItem>();
        IReadOnlyList<Charts.OoxmlChartReadData> charts = Array.Empty<Charts.OoxmlChartReadData>();
        IReadOnlyList<Charts.ExtendedChartReadData> extendedCharts = Array.Empty<Charts.ExtendedChartReadData>();
        IReadOnlyList<ExcelQueryTableReadInfo> queryTables = Array.Empty<ExcelQueryTableReadInfo>();
        IReadOnlyList<ExcelSmartArtReadInfo> smartArtDiagrams = Array.Empty<ExcelSmartArtReadInfo>();
        IReadOnlyList<Charts.ChartUserShapeModel> chartUserShapes = Array.Empty<Charts.ChartUserShapeModel>();
        WorksheetAdvancedPartsReadResult advParts = new();
        if (entryMap is not null)
        {
            (hyperlinks, legacyComments, threadedComments) = ResolveWorksheetRelationshipExtras(
                partPath, entryMap, rawHyperlinks, personDisplayNames ?? new Dictionary<string, string>(), budget);
            (slicers, timelines, drawings, charts, extendedCharts, queryTables, smartArtDiagrams, chartUserShapes) =
                ResolveWorksheetExtendedParts(partPath, entryMap, cacheContext, budget);
            advParts = ResolveWorksheetAdvancedParts(
                partPath, entryMap, pageSetupRelId, pictureRelId, rawOleObjects, budget);
        }

        ExcelPageSetupReadInfo? pageSetup = hasPageSetupData || advParts.PrinterSettingsBytes is not null
            ? new ExcelPageSetupReadInfo(
                psOrient, psPaper, psScale, psFitW, psFitH,
                mLeft, mRight, mTop, mBottom, mHeader, mFooter,
                printGridLines, printHeadings, hCenter, vCenter,
                oddH, oddF, evenH, evenF, firstH, firstF,
                diffOddEven, diffFirst, rowBreaks, colBreaks,
                psPageOrder, psBlackAndWhite, psDraft, psCellComments, psErrors,
                psCopies, psFirstPageNumber, advParts.PrinterSettingsBytes)
            : null;

        var extras = new WorksheetReadExtras
        {
            Visibility = visibility,
            HiddenColumns = hiddenColumns,
            ColumnOutlineLevels = columnOutlineLevels,
            RowOutlineLevels = rowOutlineLevels,
            Hyperlinks = hyperlinks,
            DataValidations = dataValidations,
            AutoFilter = autoFilter,
            SortState = sortState,
            SheetView = sheetView,
            PageSetup = pageSetup,
            Protection = protection,
            ProtectedRanges = protectedRanges,
            Comments = legacyComments,
            ThreadedComments = threadedComments,
            SparklineGroups = sparklineGroups,
            Slicers = slicers,
            Timelines = timelines,
            Drawings = drawings,
            Charts = charts,
            ExtendedCharts = extendedCharts,
            QueryTables = queryTables,
            TabColorHex = tabColorHex,
            OutlineSummaryBelow = outlineSummaryBelow,
            OutlineSummaryRight = outlineSummaryRight,
            FitToPage = fitToPage,
            SheetFormatProperties = sheetFormatPr,
            SheetCalcProperties = sheetCalcPr,
            IgnoredErrors = ignoredErrors,
            Scenarios = scenarios,
            CustomSheetViews = customSheetViews,
            DataConsolidate = dataConsolidate,
            PhoneticProperties = phoneticPr,
            CellWatches = cellWatches,
            OleObjects = advParts.OleObjects,
            SingleCellTables = advParts.SingleCellTables,
            SortMap = advParts.SortMap,
            NamedSheetViews = advParts.NamedSheetViews,
            PrinterSettingsBytes = advParts.PrinterSettingsBytes,
            SmartArtDiagrams = smartArtDiagrams,
            ChartUserShapes = chartUserShapes,
            BackgroundImageBytes = advParts.BackgroundImageBytes,
            DynamicArrayCells = dynamicArrayCells,
            RichValueCells = richValueCells.Count > 0
                ? richValueCells.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase)
                : FrozenDictionary<string, int>.Empty
        };

        return new WorksheetReadData(
            name, sheetIndex, partPath, rows, mergedRanges, coordLookup,
            cellLookup: null,
            columnWidths,
            rowHeights,
            conditionalFormats,
            hiddenRows,
            extras);
    }

    private static void ParseColMetadata(
        XmlReader reader,
        Dictionary<int, double> columnWidths,
        HashSet<int> hiddenColumns,
        Dictionary<int, int> columnOutlineLevels)
    {
        if (!int.TryParse(reader.GetAttribute("min"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minCol) ||
            !int.TryParse(reader.GetAttribute("max"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxCol) ||
            minCol < 1 || maxCol < minCol)
        {
            return;
        }

        int cappedMax = Math.Min(maxCol, Math.Min(A1CellAddress.MaxColumn, minCol + 1023));
        bool isHidden = IsXmlTrue(reader.GetAttribute("hidden"));
        int outlineLevel = TryParseInt(reader.GetAttribute("outlineLevel")) ?? 0;
        if (isHidden || outlineLevel > 0)
        {
            for (int c = minCol; c <= cappedMax; c++)
            {
                if (isHidden) hiddenColumns.Add(c);
                if (outlineLevel > 0) columnOutlineLevels[c] = outlineLevel;
            }
        }

        if (!double.TryParse(reader.GetAttribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double width) ||
            !double.IsFinite(width) || width <= 0.0)
        {
            return;
        }

        bool isCustom = string.Equals(reader.GetAttribute("customWidth"), "1", StringComparison.Ordinal) ||
                        string.Equals(reader.GetAttribute("customWidth"), "true", StringComparison.OrdinalIgnoreCase);
        int span = maxCol - minCol + 1;
        if (!isCustom && span > 256)
        {
            return;
        }

        for (int c = minCol; c <= cappedMax; c++)
        {
            columnWidths[c] = width;
        }
    }

    private static void ParseConditionalFormattingBlock(
        XmlReader reader,
        ExcelStyleLookup styles,
        List<SpreadsheetConditionalFormatRule> rules)
    {
        string sqref = (reader.GetAttribute("sqref") ?? string.Empty).Trim();
        if (reader.IsEmptyElement || string.IsNullOrEmpty(sqref)) return;

        int blockDepth = reader.Depth;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == blockDepth && reader.LocalName == "conditionalFormatting")
                break;

            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "cfRule")
                continue;

            SpreadsheetConditionalFormatRule? parsed = ParseCfRuleElement(reader, sqref, styles, rules.Count + 1);
            if (parsed is not null)
                rules.Add(parsed);
        }
    }

    private static SpreadsheetConditionalFormatRule? ParseCfRuleElement(
        XmlReader reader,
        string sqref,
        ExcelStyleLookup styles,
        int fallbackSeq)
    {
        string type = reader.GetAttribute("type") ?? string.Empty;
        string? op = reader.GetAttribute("operator");
        string? textAttr = reader.GetAttribute("text");
        string? priorityAttr = reader.GetAttribute("priority");
        int? dxfId = int.TryParse(reader.GetAttribute("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dVal)
            ? dVal
            : null;

        var formulas = new List<string>(2);
        var scaleOrBarColors = new List<string>(3);

        if (!reader.IsEmptyElement)
        {
            int ruleDepth = reader.Depth;
            bool moved = reader.Read();
            while (moved)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == ruleDepth && reader.LocalName == "cfRule")
                    break;

                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (reader.LocalName == "formula")
                    {
                        formulas.Add(reader.ReadElementContentAsString().Trim());
                        moved = !reader.EOF;
                        continue;
                    }
                    if (reader.LocalName == "color")
                    {
                        string? hex = ExcelStyleLookup.NormalizeOptionalRgbHex(reader.GetAttribute("rgb"));
                        if (!string.IsNullOrEmpty(hex)) scaleOrBarColors.Add(hex);
                    }
                }

                moved = reader.Read();
            }
        }

        string id = !string.IsNullOrWhiteSpace(priorityAttr)
            ? "cf-" + priorityAttr.Trim()
            : string.Create(CultureInfo.InvariantCulture, $"cf-{fallbackSeq}");

        ExcelDxfStyleInfo dxf = dxfId.HasValue ? styles.GetDxf(dxfId.Value) : default;
        string dxfFill = dxf.FillColorHex ?? string.Empty;
        string dxfFont = dxf.FontColorHex ?? string.Empty;

        if (string.Equals(type, "cellIs", StringComparison.OrdinalIgnoreCase))
        {
            SpreadsheetConditionalFormatKind? kind = op switch
            {
                "greaterThan" => SpreadsheetConditionalFormatKind.CellIsGreaterThan,
                "lessThan" => SpreadsheetConditionalFormatKind.CellIsLessThan,
                "equal" => SpreadsheetConditionalFormatKind.CellIsEqual,
                "notEqual" => SpreadsheetConditionalFormatKind.CellIsNotEqual,
                "greaterThanOrEqual" => SpreadsheetConditionalFormatKind.CellIsGreaterThanOrEqual,
                "lessThanOrEqual" => SpreadsheetConditionalFormatKind.CellIsLessThanOrEqual,
                "between" => SpreadsheetConditionalFormatKind.CellIsBetween,
                _ => null
            };
            if (!kind.HasValue) return null;

            return new SpreadsheetConditionalFormatRule(
                id,
                sqref,
                kind.Value,
                formulas.Count > 0 ? formulas[0] : null,
                formulas.Count > 1 ? formulas[1] : null,
                dxfFill,
                dxfFont);
        }

        if (string.Equals(type, "expression", StringComparison.OrdinalIgnoreCase))
        {
            return new SpreadsheetConditionalFormatRule(
                id,
                sqref,
                SpreadsheetConditionalFormatKind.Expression,
                formulas.Count > 0 ? formulas[0] : null,
                null,
                dxfFill,
                dxfFont);
        }

        if (string.Equals(type, "containsText", StringComparison.OrdinalIgnoreCase))
        {
            string? searchText = !string.IsNullOrEmpty(textAttr)
                ? textAttr
                : (formulas.Count > 0 ? formulas[0] : null);
            return new SpreadsheetConditionalFormatRule(
                id,
                sqref,
                SpreadsheetConditionalFormatKind.ContainsText,
                searchText,
                null,
                dxfFill,
                dxfFont);
        }

        if (string.Equals(type, "dataBar", StringComparison.OrdinalIgnoreCase))
        {
            string barHex = scaleOrBarColors.Count > 0 ? scaleOrBarColors[0] : dxfFill;
            return new SpreadsheetConditionalFormatRule(
                id,
                sqref,
                SpreadsheetConditionalFormatKind.DataBar,
                null,
                null,
                barHex,
                string.Empty);
        }

        if (string.Equals(type, "colorScale", StringComparison.OrdinalIgnoreCase))
        {
            string minHex = scaleOrBarColors.Count > 0 ? scaleOrBarColors[0] : string.Empty;
            string maxHex = scaleOrBarColors.Count >= 2 ? scaleOrBarColors[^1] : string.Empty;
            string? midHex = scaleOrBarColors.Count >= 3 ? scaleOrBarColors[1] : null;
            return new SpreadsheetConditionalFormatRule(
                id,
                sqref,
                SpreadsheetConditionalFormatKind.ColorScale,
                midHex,
                null,
                minHex,
                maxHex);
        }

        return null;
    }

    private static string ReadRichTextContainer(XmlReader reader, string containerName, StringBuilder sb, StringBuilder? phoneticSb = null)
    {
        if (reader.IsEmptyElement) return string.Empty;

        sb.Clear();
        int depth = reader.Depth;
        bool moved = reader.Read();
        while (moved)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == containerName)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.LocalName == "rPh")
                {
                    if (phoneticSb is null)
                    {
                        reader.Skip();
                        moved = !reader.EOF;
                        continue;
                    }

                    if (!reader.IsEmptyElement)
                    {
                        int rphDepth = reader.Depth;
                        bool phMoved = reader.Read();
                        while (phMoved)
                        {
                            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rphDepth && reader.LocalName == "rPh")
                            {
                                break;
                            }
                            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
                            {
                                phoneticSb.Append(reader.ReadElementContentAsString());
                                phMoved = !reader.EOF;
                                continue;
                            }
                            phMoved = reader.Read();
                        }
                    }
                    moved = reader.Read();
                    continue;
                }

                if (reader.LocalName == "t")
                {
                    sb.Append(reader.ReadElementContentAsString());
                    moved = !reader.EOF;
                    continue;
                }
            }

            moved = reader.Read();
        }

        return sb.ToString();
    }

    private static string? ReadFormulaElement(
        XmlReader reader,
        int cellRow,
        int cellCol,
        Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)>? sharedFormulas)
    {
        string? fType = reader.GetAttribute("t");
        string? siAttr = reader.GetAttribute("si");
        string fVal = reader.ReadElementContentAsString();

        if (sharedFormulas is not null &&
            string.Equals(fType, "shared", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(siAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si))
        {
            if (!string.IsNullOrWhiteSpace(fVal))
            {
                sharedFormulas[si] = (cellRow, cellCol, fVal);
                return fVal;
            }

            if (sharedFormulas.TryGetValue(si, out (int AnchorRow, int AnchorCol, string Formula) anchor))
            {
                return ShiftFormulaRelativeReferences(anchor.Formula, cellRow - anchor.AnchorRow, cellCol - anchor.AnchorCol);
            }
        }

        return fVal;
    }

    private static string? NormalizeFormula(string? formulaText)
    {
        if (string.IsNullOrWhiteSpace(formulaText)) return null;
        string trimmed = formulaText.Trim();
        return trimmed.StartsWith('=') ? trimmed[1..].TrimStart() : trimmed;
    }

    internal static string ShiftFormulaRelativeReferences(string formula, int deltaRow, int deltaCol)
    {
        if (string.IsNullOrEmpty(formula) || (deltaRow == 0 && deltaCol == 0))
        {
            return formula;
        }

        return A1FormulaReferenceRewriter.TranslateFormula(formula, deltaRow, deltaCol);
    }

    private static bool TryParseIsoUtc(string? text, out DateTime utc)
    {
        if (!string.IsNullOrWhiteSpace(text) &&
            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed))
        {
            utc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            return true;
        }

        utc = default;
        return false;
    }
}
