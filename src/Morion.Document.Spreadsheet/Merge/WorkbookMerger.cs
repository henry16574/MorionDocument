using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

/// <summary>
/// Merges multiple SpreadsheetML (<c>.xlsx</c>) workbooks into a single valid package.
/// </summary>
public static partial class WorkbookMerger
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;
    private static readonly XNamespace Xm = SpreadsheetX14XmlWriter.Xm;

    private const string MainPartPath = "xl/workbook.xml";
    private const string SharedStringsPartPath = "xl/sharedStrings.xml";

    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelSharedStrings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings";
    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";
    private const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string RelVmlDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";
    private const string RelPivotTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotTable";
    private const string RelPivotCacheDef = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition";
    private const string RelPivotCacheRecords = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords";

    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string SharedStringsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";
    private const string DrawingContentType = "application/vnd.openxmlformats-officedocument.drawing+xml";
    private const string TableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";
    private const string CommentsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml";
    private const string VmlDrawingContentType = "application/vnd.openxmlformats-officedocument.vmlDrawing";
    private const string PivotTableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml";
    private const string PivotCacheDefContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml";
    private const string PivotCacheRecordsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml";

    private static readonly string[] WorkbookChildOrder =
    {
        "fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets",
        "functionGroups", "externalReferences", "definedNames", "calcPr", "oleSize",
        "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing",
        "fileRecoveryPr", "webPublishObjects", "extLst"
    };

    private sealed class MergeCounters
    {
        public int MaxSheetPartNum;
        public int MaxChartSheetPartNum;
        public int MaxDrawingPartNum;
        public int MaxTablePartNum;
        public int MaxCommentPartNum;
        public int MaxVmlPartNum;
        public int MaxThreadedCommentPartNum;
        public int MaxPivotTablePartNum;
        public int MaxPivotCachePartNum;
        public int MaxPivotCacheId;
        public int MaxSlicerPartNum;
        public int MaxSlicerCachePartNum;
        public int MaxTimelinePartNum;
        public int MaxTimelineCachePartNum;
        public int MaxExternalLinkPartNum;
        public int MaxTableId;
        public int MediaCounter;
        public int ChartCounter;
        public int ExtraCounter;
    }

    private sealed record OrderedSheetInfo(
        string Name,
        string PartPath,
        bool IsChartSheet,
        string? State,
        int SrcSheetId);

    /// <summary>Performs the merge operation.</summary>
    public static byte[] Merge(IEnumerable<string> paths, WorkbookMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(paths, MainPartPath, nameof(paths)), options ?? new WorkbookMergeOptions()).ToBytes();

    /// <summary>Performs the merge operation.</summary>
    public static byte[] Merge(IEnumerable<byte[]> workbooks, WorkbookMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(workbooks, MainPartPath, nameof(workbooks)), options ?? new WorkbookMergeOptions()).ToBytes();

    /// <summary>Performs the merge operation.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, WorkbookMergeOptions? options = null) =>
        MergePackages(MergePackageHelpers.OpenPackages(streams, MainPartPath, nameof(streams)), options ?? new WorkbookMergeOptions()).ToBytes();

    /// <summary>Performs the merge to file operation.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, WorkbookMergeOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        MergePackages(MergePackageHelpers.OpenPackages(inputPaths, MainPartPath, nameof(inputPaths)), options ?? new WorkbookMergeOptions()).Save(outputPath);
    }

    private static TemplatePackage MergePackages(List<TemplatePackage> packages, WorkbookMergeOptions options)
    {
        TemplatePackage basePkg = packages[0];
        if (packages.Count == 1) return basePkg;

        XDocument baseWb = basePkg.GetRequiredXml(MainPartPath);
        XElement baseWbRoot = baseWb.Root ?? throw new InvalidDataException("Base xl/workbook.xml is missing root element.");
        XElement baseSheets = baseWbRoot.Element(S + "sheets")
            ?? throw new InvalidDataException("Base xl/workbook.xml is missing <sheets>.");

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxSheetId = 0;
        int destSheetCount = 0;
        foreach (XElement sh in baseSheets.Elements(S + "sheet"))
        {
            destSheetCount++;
            string? name = (string?)sh.Attribute("name");
            if (!string.IsNullOrEmpty(name)) usedNames.Add(name);
            if (int.TryParse((string?)sh.Attribute("sheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sid) && sid > maxSheetId)
                maxSheetId = sid;
        }

        var globalDefinedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var localDefinedNames = new HashSet<(int LocalSheetId, string Name)>();
        if (baseWbRoot.Element(S + "definedNames") is { } existingDefinedNames)
        {
            foreach (XElement dn in existingDefinedNames.Elements(S + "definedName"))
            {
                string? dnName = (string?)dn.Attribute("name");
                if (string.IsNullOrEmpty(dnName)) continue;
                if (int.TryParse((string?)dn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lid))
                    localDefinedNames.Add((lid, dnName.ToUpperInvariant()));
                else
                    globalDefinedNames.Add(dnName);
            }
        }

        var counters = new MergeCounters
        {
            MaxSheetPartNum = FindMaxNumericPartSuffix(basePkg, "xl/worksheets/sheet", ".xml"),
            MaxChartSheetPartNum = FindMaxNumericPartSuffix(basePkg, "xl/chartsheets/sheet", ".xml"),
            MaxDrawingPartNum = FindMaxNumericPartSuffix(basePkg, "xl/drawings/drawing", ".xml"),
            MaxTablePartNum = FindMaxNumericPartSuffix(basePkg, "xl/tables/table", ".xml"),
            MaxCommentPartNum = FindMaxNumericPartSuffix(basePkg, "xl/comments", ".xml"),
            MaxVmlPartNum = FindMaxNumericPartSuffix(basePkg, "xl/drawings/vmlDrawing", ".vml"),
            MaxThreadedCommentPartNum = FindMaxNumericPartSuffix(basePkg, "xl/threadedComments/threadedComment", ".xml"),
            MaxPivotTablePartNum = FindMaxNumericPartSuffix(basePkg, "xl/pivotTables/pivotTable", ".xml"),
            MaxPivotCachePartNum = FindMaxNumericPartSuffix(basePkg, "xl/pivotCache/pivotCacheDefinition", ".xml"),
            MaxPivotCacheId = FindMaxPivotCacheId(baseWbRoot),
            MaxSlicerPartNum = FindMaxNumericPartSuffix(basePkg, "xl/slicers/slicer", ".xml"),
            MaxSlicerCachePartNum = FindMaxNumericPartSuffix(basePkg, "xl/slicerCaches/slicerCache", ".xml"),
            MaxTimelinePartNum = FindMaxNumericPartSuffix(basePkg, "xl/timelines/timeline", ".xml"),
            MaxTimelineCachePartNum = FindMaxNumericPartSuffix(basePkg, "xl/timelineCaches/timelineCache", ".xml"),
            MaxExternalLinkPartNum = FindMaxNumericPartSuffix(basePkg, "xl/externalLinks/externalLink", ".xml"),
            MaxTableId = FindMaxTableIdAndNames(basePkg, out HashSet<string> usedTableNames)
        };

        HashSet<string> usedPivotNames = CollectExistingPartRootNames(basePkg, "xl/pivotTables/pivotTable", ".xml");
        HashSet<string> usedSlicerCacheNames = CollectExistingPartRootNames(basePkg, "xl/slicerCaches/slicerCache", ".xml");
        HashSet<string> usedTimelineCacheNames = CollectExistingPartRootNames(basePkg, "xl/timelineCaches/timelineCache", ".xml");
        int sheetCounter = usedNames.Count;

        bool baseIs1904 = IsDate1904Workbook(baseWbRoot);
        var sstState = new SharedStringsMergeState(basePkg);
        var stylesState = new WorkbookStylesMergeState(basePkg);

        for (int wbIdx = 1; wbIdx < packages.Count; wbIdx++)
        {
            TemplatePackage srcPkg = packages[wbIdx];
            XElement? srcWbRoot = srcPkg.GetRequiredXml(MainPartPath).Root;
            bool srcIs1904 = IsDate1904Workbook(srcWbRoot);
            double dateEpochDelta = srcIs1904 == baseIs1904 ? 0.0 : (srcIs1904 ? 1462.0 : -1462.0);
            HashSet<int>? srcDateStyleIndices = dateEpochDelta != 0.0 ? FindDateStyleIndices(srcPkg) : null;

            string prefix = $"m{wbIdx}";
            Dictionary<int, int> sstMap = sstState.MergeFrom(srcPkg);
            (Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap) = stylesState.MergeFrom(srcPkg);
            (Dictionary<int, int> cmMap, Dictionary<int, int> vmMap) = MergeRichDataAndMetadata(srcPkg, basePkg, prefix, counters);
            Dictionary<int, int> extLinkIndexMap = MergeExternalLinks(srcPkg, basePkg, baseWbRoot, srcWbRoot, counters);

            List<OrderedSheetInfo> srcSheets = GetOrderedSheets(srcPkg);
            var plannedSheets = new List<(OrderedSheetInfo Src, string TargetName, int DestSheetId)>(srcSheets.Count);
            var sheetRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var srcToDestSheetId = new Dictionary<int, int>();

            foreach (OrderedSheetInfo srcInfo in srcSheets)
            {
                string targetName;
                if (options.DeduplicateSheetNames)
                {
                    targetName = SpreadsheetReferenceHelper.SanitizeSheetName(srcInfo.Name, usedNames, ++sheetCounter);
                }
                else
                {
                    targetName = srcInfo.Name;
                    if (!usedNames.Add(targetName))
                        throw new InvalidOperationException($"Duplicate worksheet name '{targetName}' encountered while merging workbooks.");
                }

                int destSheetId = ++maxSheetId;
                plannedSheets.Add((srcInfo, targetName, destSheetId));
                if (srcInfo.SrcSheetId > 0) srcToDestSheetId[srcInfo.SrcSheetId] = destSheetId;
                if (!string.Equals(srcInfo.Name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    sheetRenameMap[srcInfo.Name] = targetName;
                }
            }

            var plannedTablesByPart = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            var srcToDestTableId = new Dictionary<int, int>();
            var tableRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((OrderedSheetInfo srcInfo, _, _) in plannedSheets)
            {
                if (!srcInfo.IsChartSheet)
                {
                    PlanWorksheetTableNames(srcPkg, srcInfo.PartPath, counters, usedTableNames, plannedTablesByPart, srcToDestTableId, tableRenameMap);
                }
            }

            var copiedPivotCaches = new Dictionary<string, (int NewCacheId, string DestCacheDefPart)>(StringComparer.OrdinalIgnoreCase);
            var srcToDestPivotCacheId = new Dictionary<int, int>();
            var pivotNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var copiedSlicerDocs = new List<XDocument>();
            var copiedTimelineDocs = new List<XDocument>();

            int firstImportedSheetIdx = destSheetCount;
            foreach ((OrderedSheetInfo srcInfo, string targetName, int destSheetId) in plannedSheets)
            {
                XDocument clonedDoc = new XDocument(srcPkg.GetRequiredXml(srcInfo.PartPath));
                string sheetRid;
                if (srcInfo.IsChartSheet)
                {
                    if (clonedDoc.Root is not null)
                    {
                        foreach (XElement sv in clonedDoc.Root.Descendants(S + "sheetView"))
                            sv.Attribute("tabSelected")?.Remove();
                    }

                    int csNum = ++counters.MaxChartSheetPartNum;
                    string destChartSheetPart = $"xl/chartsheets/sheet{csNum}.xml";
                    CopyChartSheetDependencies(
                        srcPkg, basePkg, srcInfo.PartPath, destChartSheetPart, clonedDoc, prefix, sheetRenameMap, counters);

                    basePkg.XmlParts[destChartSheetPart] = clonedDoc;
                    basePkg.SetOverrideContentType(destChartSheetPart, SpreadsheetDrawingsXmlWriter.CtChartsheet);
                    sheetRid = basePkg.AddRelationship(
                        MainPartPath,
                        SpreadsheetDrawingsXmlWriter.RelChartsheet,
                        $"chartsheets/sheet{csNum}.xml");
                }
                else
                {
                    RemapWorksheetContent(
                        clonedDoc, sstMap, xfMap, dxfMap, cmMap, vmMap, dateEpochDelta, srcDateStyleIndices,
                        sheetRenameMap, tableRenameMap, extLinkIndexMap);

                    int wsNum = ++counters.MaxSheetPartNum;
                    string destSheetPart = $"xl/worksheets/sheet{wsNum}.xml";
                    CopyWorksheetDependencies(
                        srcPkg, basePkg, baseWbRoot, srcInfo.PartPath, destSheetPart, clonedDoc, prefix,
                        sheetRenameMap, tableRenameMap, extLinkIndexMap, plannedTablesByPart,
                        counters, usedTableNames, usedPivotNames, copiedPivotCaches, srcToDestPivotCacheId,
                        pivotNameMap, copiedSlicerDocs, copiedTimelineDocs);

                    basePkg.XmlParts[destSheetPart] = clonedDoc;
                    basePkg.SetOverrideContentType(destSheetPart, WorksheetContentType);
                    sheetRid = basePkg.AddRelationship(MainPartPath, RelWorksheet, $"worksheets/sheet{wsNum}.xml");
                }

                var sheetEl = new XElement(S + "sheet",
                    new XAttribute("name", targetName),
                    new XAttribute("sheetId", destSheetId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(R + "id", sheetRid));
                if (!string.IsNullOrEmpty(srcInfo.State))
                {
                    sheetEl.SetAttributeValue("state", srcInfo.State);
                }

                baseSheets.Add(sheetEl);
                destSheetCount++;
            }

            MergeWorkbookSlicerAndTimelineCaches(
                srcPkg, basePkg, baseWbRoot, srcWbRoot, counters,
                usedSlicerCacheNames, usedTimelineCacheNames,
                srcToDestPivotCacheId, srcToDestSheetId, srcToDestTableId, pivotNameMap,
                copiedSlicerDocs, copiedTimelineDocs);

            MergeWorkbookPersons(srcPkg, basePkg);

            MergeDefinedNames(
                baseWbRoot,
                srcWbRoot,
                sheetRenameMap,
                tableRenameMap,
                extLinkIndexMap,
                firstImportedSheetIdx,
                plannedSheets.Count,
                globalDefinedNames,
                localDefinedNames);
        }

        ExcelFormulaXmlCompatibility.RemoveCalcChain(basePkg);
        if (options.EnableFullCalcOnLoad) SetFullCalcOnLoad(baseWbRoot);
        return basePkg;
    }

    private static void RemapWorksheetContent(
        XDocument wsDoc,
        Dictionary<int, int> sstMap,
        Dictionary<int, int> xfMap,
        Dictionary<int, int> dxfMap,
        Dictionary<int, int> cmMap,
        Dictionary<int, int> vmMap,
        double dateEpochDelta,
        HashSet<int>? srcDateStyleIndices,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        Dictionary<int, int> extLinkIndexMap)
    {
        if (wsDoc.Root is null) return;

        foreach (XElement sv in wsDoc.Root.Descendants(S + "sheetView")) sv.Attribute("tabSelected")?.Remove();
        foreach (XElement row in wsDoc.Root.Descendants(S + "row")) MergePackageHelpers.RemapIntAttribute(row, "s", xfMap);
        foreach (XElement col in wsDoc.Root.Descendants(S + "col")) MergePackageHelpers.RemapIntAttribute(col, "style", xfMap);

        bool rewriteFormulas = sheetRenameMap.Count > 0 || tableRenameMap.Count > 0 || extLinkIndexMap.Count > 0;

        foreach (XElement c in wsDoc.Root.Descendants(S + "c"))
        {
            int srcStyleIdx = int.TryParse((string?)c.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedS)
                ? parsedS
                : -1;
            MergePackageHelpers.RemapIntAttribute(c, "s", xfMap);

            if (c.Attribute("cm") is { } cmAttr &&
                int.TryParse(cmAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldCm))
            {
                if (cmMap.TryGetValue(oldCm, out int newCm))
                    cmAttr.Value = newCm.ToString(CultureInfo.InvariantCulture);
                else
                    cmAttr.Remove();
            }

            if (c.Attribute("vm") is { } vmAttr &&
                int.TryParse(vmAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldVm))
            {
                if (vmMap.TryGetValue(oldVm, out int newVm))
                    vmAttr.Value = newVm.ToString(CultureInfo.InvariantCulture);
                else
                    vmAttr.Remove();
            }

            string? cellType = (string?)c.Attribute("t");
            if (string.Equals(cellType, "s", StringComparison.Ordinal))
            {
                XElement? v = c.Element(S + "v");
                if (v is not null &&
                    int.TryParse(v.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldSstIdx) &&
                    sstMap.TryGetValue(oldSstIdx, out int newSstIdx))
                {
                    v.Value = newSstIdx.ToString(CultureInfo.InvariantCulture);
                }
            }
            else if (dateEpochDelta != 0.0 &&
                     srcDateStyleIndices is not null &&
                     srcStyleIdx >= 0 &&
                     srcDateStyleIndices.Contains(srcStyleIdx) &&
                     (string.IsNullOrEmpty(cellType) || string.Equals(cellType, "n", StringComparison.Ordinal)) &&
                     c.Element(S + "f") is null)
            {
                XElement? v = c.Element(S + "v");
                if (v is not null &&
                    double.TryParse(v.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double serial) &&
                    double.IsFinite(serial))
                {
                    v.Value = (serial + dateEpochDelta).ToString("G17", CultureInfo.InvariantCulture);
                }
            }

            if (rewriteFormulas &&
                c.Element(S + "f") is { } fEl &&
                !string.IsNullOrWhiteSpace(fEl.Value))
            {
                string updated = RewriteMergedFormula(fEl.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
                if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
                {
                    fEl.Value = updated;
                    c.Element(S + "v")?.Remove();
                }
            }
        }

        if (dxfMap.Count > 0)
        {
            foreach (XElement cfRule in wsDoc.Root.Descendants(S + "cfRule"))
                MergePackageHelpers.RemapIntAttribute(cfRule, "dxfId", dxfMap);
        }

        if (rewriteFormulas)
        {
            foreach (XElement cfFormula in wsDoc.Root.Descendants(S + "cfRule").Elements(S + "formula"))
            {
                if (!string.IsNullOrWhiteSpace(cfFormula.Value))
                    cfFormula.Value = RewriteMergedFormula(cfFormula.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
            }

            foreach (XElement dv in wsDoc.Root.Descendants(S + "dataValidation"))
            {
                if (dv.Element(S + "formula1") is { } f1 && !string.IsNullOrWhiteSpace(f1.Value))
                    f1.Value = RewriteMergedFormula(f1.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
                if (dv.Element(S + "formula2") is { } f2 && !string.IsNullOrWhiteSpace(f2.Value))
                    f2.Value = RewriteMergedFormula(f2.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
            }

            // Rewrite x14:dataValidation, x14:sparklineGroups, and x14:conditionalFormatting formulas (<xm:f>).
            foreach (XElement xmFormula in wsDoc.Root.Descendants(Xm + "f"))
            {
                if (!string.IsNullOrWhiteSpace(xmFormula.Value))
                    xmFormula.Value = RewriteMergedFormula(xmFormula.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
            }
        }

        if (sheetRenameMap.Count > 0)
        {
            foreach (XElement hl in wsDoc.Root.Descendants(S + "hyperlink"))
            {
                if ((string?)hl.Attribute("location") is { Length: > 0 } loc)
                {
                    string updatedLoc = A1FormulaReferenceRewriter.RewriteHyperlinkLocation(loc, sheetRenameMap);
                    if (!string.Equals(updatedLoc, loc, StringComparison.Ordinal))
                        hl.SetAttributeValue("location", updatedLoc);
                }
            }
        }
    }

    private static string RewriteMergedFormula(
        string formula,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        Dictionary<int, int> extLinkIndexMap)
    {
        string updated = formula;
        if (sheetRenameMap.Count > 0)
        {
            updated = A1FormulaReferenceRewriter.RenameSheets(updated, sheetRenameMap);
        }

        if (tableRenameMap.Count > 0)
        {
            updated = A1FormulaReferenceRewriter.RenameTables(updated, tableRenameMap);
        }

        if (extLinkIndexMap.Count > 0)
        {
            updated = RemapExternalLinkIndices(updated, extLinkIndexMap);
        }

        return updated;
    }

    private static string RemapExternalLinkIndices(string formula, Dictionary<int, int> extLinkIndexMap)
    {
        if (string.IsNullOrEmpty(formula) || formula.IndexOf('[') < 0) return formula;

        var sb = new StringBuilder(formula.Length);
        int i = 0;
        int len = formula.Length;
        int tableBracketDepth = 0;
        bool changed = false;

        while (i < len)
        {
            char ch = formula[i];
            if (tableBracketDepth > 0)
            {
                if (ch == '\'' && i + 1 < len)
                {
                    sb.Append(formula, i, 2);
                    i += 2;
                    continue;
                }

                if (ch == '[') tableBracketDepth++;
                else if (ch == ']') tableBracketDepth--;
                sb.Append(ch);
                i++;
                continue;
            }

            if (ch == '"')
            {
                int start = i++;
                while (i < len)
                {
                    if (formula[i] == '"')
                    {
                        if (i + 1 < len && formula[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                sb.Append(formula, start, i - start);
                continue;
            }

            if (ch == '\'')
            {
                int qStart = i++;
                int closeAfterQuote = i;
                while (closeAfterQuote < len)
                {
                    if (formula[closeAfterQuote] == '\'')
                    {
                        if (closeAfterQuote + 1 < len && formula[closeAfterQuote + 1] == '\'')
                        {
                            closeAfterQuote += 2;
                            continue;
                        }
                        closeAfterQuote++;
                        break;
                    }
                    closeAfterQuote++;
                }

                bool followedByBang = closeAfterQuote < len && formula[closeAfterQuote] == '!';
                if (followedByBang && i < closeAfterQuote && formula[i] == '[')
                {
                    int numStart = i + 1;
                    int scan = numStart;
                    while (scan < closeAfterQuote && char.IsAsciiDigit(formula[scan])) scan++;
                    if (scan > numStart && scan < closeAfterQuote && formula[scan] == ']' &&
                        int.TryParse(formula.AsSpan(numStart, scan - numStart), NumberStyles.None, CultureInfo.InvariantCulture, out int oldIdx) &&
                        extLinkIndexMap.TryGetValue(oldIdx, out int newIdx) && newIdx != oldIdx)
                    {
                        sb.Append("'[").Append(newIdx.ToString(CultureInfo.InvariantCulture)).Append(']');
                        sb.Append(formula, scan + 1, closeAfterQuote - (scan + 1));
                        i = closeAfterQuote;
                        changed = true;
                        continue;
                    }
                }

                sb.Append(formula, qStart, closeAfterQuote - qStart);
                i = closeAfterQuote;
                continue;
            }

            if (ch == '[')
            {
                bool canStartExternalLink = i == 0 || (!char.IsLetterOrDigit(formula[i - 1]) && formula[i - 1] is not ('_' or '.' or ']'));
                if (canStartExternalLink)
                {
                    int numStart = i + 1;
                    int scan = numStart;
                    while (scan < len && char.IsAsciiDigit(formula[scan])) scan++;
                    if (scan > numStart && scan < len && formula[scan] == ']' &&
                        IsFollowedByExternalSheetBang(formula, scan + 1))
                    {
                        if (int.TryParse(formula.AsSpan(numStart, scan - numStart), NumberStyles.None, CultureInfo.InvariantCulture, out int oldIdx) &&
                            extLinkIndexMap.TryGetValue(oldIdx, out int newIdx) && newIdx != oldIdx)
                        {
                            sb.Append('[').Append(newIdx.ToString(CultureInfo.InvariantCulture)).Append(']');
                            changed = true;
                        }
                        else
                        {
                            sb.Append(formula, i, scan - i + 1);
                        }

                        i = scan + 1;
                        continue;
                    }
                }

                tableBracketDepth = 1;
                sb.Append('[');
                i++;
                continue;
            }

            sb.Append(ch);
            i++;
        }

        return changed ? sb.ToString() : formula;
    }

    private static bool IsFollowedByExternalSheetBang(string formula, int startIndex)
    {
        int k = startIndex;
        while (k < formula.Length)
        {
            char c = formula[k];
            if (c == '!') return true;
            if (!char.IsLetterOrDigit(c) && c is not ('_' or '.' or ':')) return false;
            k++;
        }

        return false;
    }

    private static void MergeDefinedNames(
        XElement baseWbRoot,
        XElement? srcWbRoot,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        Dictionary<int, int> extLinkIndexMap,
        int firstImportedSheetIdx,
        int importedSheetCount,
        HashSet<string> globalDefinedNames,
        HashSet<(int LocalSheetId, string Name)> localDefinedNames)
    {
        if (importedSheetCount <= 0 || srcWbRoot?.Element(S + "definedNames") is not { } srcDefinedNames)
        {
            return;
        }

        List<XElement> srcItems = srcDefinedNames.Elements(S + "definedName").ToList();
        if (srcItems.Count == 0)
        {
            return;
        }

        bool rewriteFormulas = sheetRenameMap.Count > 0 || tableRenameMap.Count > 0 || extLinkIndexMap.Count > 0;
        XElement? baseDefinedNames = baseWbRoot.Element(S + "definedNames");
        void EnsureContainer()
        {
            if (baseDefinedNames is null)
            {
                baseDefinedNames = new XElement(S + "definedNames");
                TemplateXmlHelpers.InsertElementInSchemaOrder(baseWbRoot, baseDefinedNames, WorkbookChildOrder);
            }
        }

        foreach (XElement srcDn in srcItems)
        {
            string? dnName = (string?)srcDn.Attribute("name");
            if (string.IsNullOrWhiteSpace(dnName)) continue;
            if (!int.TryParse((string?)srcDn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldLocalId))
                continue;
            if ((uint)oldLocalId >= (uint)importedSheetCount) continue;

            int newLocalId = firstImportedSheetIdx + oldLocalId;
            if (!localDefinedNames.Add((newLocalId, dnName.ToUpperInvariant()))) continue;

            var cloned = new XElement(srcDn);
            cloned.SetAttributeValue("localSheetId", newLocalId.ToString(CultureInfo.InvariantCulture));
            if (rewriteFormulas && !string.IsNullOrWhiteSpace(cloned.Value))
            {
                cloned.Value = RewriteMergedFormula(cloned.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
            }

            EnsureContainer();
            baseDefinedNames!.Add(cloned);
        }

        foreach (XElement srcDn in srcItems)
        {
            string? dnName = (string?)srcDn.Attribute("name");
            if (string.IsNullOrWhiteSpace(dnName) || srcDn.Attribute("localSheetId") is not null) continue;

            string formulaVal = rewriteFormulas && !string.IsNullOrWhiteSpace(srcDn.Value)
                ? RewriteMergedFormula(srcDn.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap)
                : srcDn.Value;

            if (globalDefinedNames.Add(dnName))
            {
                var cloned = new XElement(srcDn) { Value = formulaVal };
                EnsureContainer();
                baseDefinedNames!.Add(cloned);
            }
            else
            {
                string upper = dnName.ToUpperInvariant();
                for (int s = 0; s < importedSheetCount; s++)
                {
                    int targetLocalId = firstImportedSheetIdx + s;
                    if (!localDefinedNames.Add((targetLocalId, upper))) continue;
                    var scoped = new XElement(srcDn) { Value = formulaVal };
                    scoped.SetAttributeValue("localSheetId", targetLocalId.ToString(CultureInfo.InvariantCulture));
                    EnsureContainer();
                    baseDefinedNames!.Add(scoped);
                }
            }
        }
    }

    private static bool IsDate1904Workbook(XElement? wbRoot)
    {
        string? attr = (string?)wbRoot?.Element(S + "workbookPr")?.Attribute("date1904");
        return string.Equals(attr, "1", StringComparison.Ordinal) ||
               string.Equals(attr, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<int> FindDateStyleIndices(TemplatePackage srcPkg)
    {
        var result = new HashSet<int>();
        if (!srcPkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
            return result;

        var customFormats = new Dictionary<int, string>();
        XElement? numFmts = stylesDoc.Root.Element(S + "numFmts");
        if (numFmts is not null)
        {
            foreach (XElement nf in numFmts.Elements(S + "numFmt"))
            {
                string? code = (string?)nf.Attribute("formatCode");
                if (!string.IsNullOrEmpty(code) &&
                    int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                {
                    customFormats[id] = code;
                }
            }
        }

        XElement? cellXfs = stylesDoc.Root.Element(S + "cellXfs");
        if (cellXfs is null) return result;

        int idx = 0;
        foreach (XElement xf in cellXfs.Elements(S + "xf"))
        {
            if (int.TryParse((string?)xf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int numFmtId) &&
                IsDateNumFmt(numFmtId, customFormats))
            {
                result.Add(idx);
            }
            idx++;
        }

        return result;
    }

    private static bool IsDateNumFmt(int numFmtId, Dictionary<int, string> customFormats)
    {
        // ECMA-376 §18.8.30 built-in date-bearing formats (including CJK 27..36, 50..58);
        // explicitly exclude pure time/duration formats (18..21, 45..47) which must NOT shift by ±1462 days.
        if ((numFmtId >= 14 && numFmtId <= 17) ||
            numFmtId == 22 ||
            (numFmtId >= 27 && numFmtId <= 36) ||
            (numFmtId >= 50 && numFmtId <= 58))
        {
            return true;
        }

        if (!customFormats.TryGetValue(numFmtId, out string? code)) return false;

        bool inQuote = false;
        bool inBracket = false;
        for (int i = 0; i < code.Length; i++)
        {
            char ch = code[i];
            if (ch == '\\') { i++; continue; }
            if (ch == '"') { inQuote = !inQuote; continue; }
            if (inQuote) continue;
            if (ch == '[') { inBracket = true; continue; }
            if (ch == ']') { inBracket = false; continue; }
            if (inBracket) continue;

            if (ch is 'y' or 'Y' or 'd' or 'D') return true;
        }

        return false;
    }

    private static int FindMaxNumericPartSuffix(TemplatePackage pkg, string prefix, string suffix)
    {
        int max = 0;
        ScanKeys(pkg.XmlParts.Keys, prefix, suffix, ref max);
        ScanKeys(pkg.BinaryParts.Keys, prefix, suffix, ref max);
        return max;

        static void ScanKeys(IEnumerable<string> keys, string pfx, string sfx, ref int maxVal)
        {
            foreach (string key in keys)
            {
                if (key.StartsWith(pfx, StringComparison.OrdinalIgnoreCase) &&
                    key.EndsWith(sfx, StringComparison.OrdinalIgnoreCase) &&
                    key.Length > pfx.Length + sfx.Length)
                {
                    ReadOnlySpan<char> mid = key.AsSpan(pfx.Length, key.Length - pfx.Length - sfx.Length);
                    if (int.TryParse(mid, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) && val > maxVal)
                    {
                        maxVal = val;
                    }
                }
            }
        }
    }

    private static List<OrderedSheetInfo> GetOrderedSheets(TemplatePackage pkg)
    {
        XDocument wb = pkg.GetRequiredXml(MainPartPath);
        if (!pkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? wbRels))
            return new List<OrderedSheetInfo>();

        var relInfo = new Dictionary<string, (string Type, string TargetPart)>(StringComparer.Ordinal);
        foreach (XElement rel in wbRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(target))
                relInfo[id] = (type, OoxmlPackageValidator.ResolveTargetPath("xl", target));
        }

        var result = new List<OrderedSheetInfo>();
        foreach (XElement sheet in wb.Descendants(S + "sheet"))
        {
            string name = (string?)sheet.Attribute("name") ?? "Sheet";
            string? rid = (string?)sheet.Attribute(R + "id");
            string? state = (string?)sheet.Attribute("state");
            int sheetId = int.TryParse((string?)sheet.Attribute("sheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId)
                ? parsedId
                : 0;
            if (!string.IsNullOrEmpty(rid) && relInfo.TryGetValue(rid, out (string Type, string TargetPart) info))
            {
                bool isChartSheet =
                    string.Equals(info.Type, SpreadsheetDrawingsXmlWriter.RelChartsheet, StringComparison.OrdinalIgnoreCase) ||
                    info.Type.EndsWith("/chartsheet", StringComparison.OrdinalIgnoreCase);
                result.Add(new OrderedSheetInfo(name, info.TargetPart, isChartSheet, state, sheetId));
            }
        }

        return result;
    }

    private static void SetFullCalcOnLoad(XElement wbRoot)
    {
        XElement? calcPr = wbRoot.Element(S + "calcPr");
        if (calcPr is null)
        {
            calcPr = new XElement(S + "calcPr", new XAttribute("calcId", "191029"), new XAttribute("fullCalcOnLoad", "1"));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, calcPr, WorkbookChildOrder);
        }
        else calcPr.SetAttributeValue("fullCalcOnLoad", "1");
    }
}
