using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

/// <summary>
/// Merges multiple SpreadsheetML (<c>.xlsx</c>) workbooks into a single valid package.
/// </summary>
public static class WorkbookMerger
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string MainPartPath = "xl/workbook.xml";
    private const string SharedStringsPartPath = "xl/sharedStrings.xml";

    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelSharedStrings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings";
    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";
    private const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string RelVmlDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";

    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string SharedStringsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";
    private const string DrawingContentType = "application/vnd.openxmlformats-officedocument.drawing+xml";
    private const string TableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";
    private const string CommentsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml";
    private const string VmlDrawingContentType = "application/vnd.openxmlformats-officedocument.vmlDrawing";

    private static readonly string[] WorkbookChildOrder =
    {
        "fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets",
        "functionGroups", "externalReferences", "definedNames", "calcPr", "oleSize",
        "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing",
        "fileRecoveryPr", "webPublishObjects", "extLst"
    };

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

        int maxSheetPartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/worksheets/sheet", ".xml");
        int maxDrawingPartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/drawings/drawing", ".xml");
        int maxTablePartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/tables/table", ".xml");
        int maxCommentPartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/comments", ".xml");
        int maxVmlPartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/drawings/vmlDrawing", ".vml");
        int maxThreadedCommentPartNum = MergePackageHelpers.FindMaxNumericPartSuffix(basePkg, "xl/threadedComments/threadedComment", ".xml");
        int maxTableId = FindMaxTableIdAndNames(basePkg, out HashSet<string> usedTableNames);
        int sheetCounter = usedNames.Count;
        int mediaCounter = 0, chartCounter = 0, extraCounter = 0;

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

            Dictionary<int, int> sstMap = sstState.MergeFrom(srcPkg);
            (Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap) = stylesState.MergeFrom(srcPkg);

            List<(string SrcName, string SrcSheetPart)> srcSheets = GetOrderedWorksheets(srcPkg);
            var plannedSheets = new List<(string SrcName, string TargetName, string SrcSheetPart)>(srcSheets.Count);
            var sheetRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string srcName, string srcSheetPart) in srcSheets)
            {
                string targetName;
                if (options.DeduplicateSheetNames)
                {
                    targetName = SpreadsheetReferenceHelper.SanitizeSheetName(srcName, usedNames, ++sheetCounter);
                }
                else
                {
                    targetName = srcName;
                    if (!usedNames.Add(targetName))
                        throw new InvalidOperationException($"Duplicate worksheet name '{targetName}' encountered while merging workbooks.");
                }

                plannedSheets.Add((srcName, targetName, srcSheetPart));
                if (!string.Equals(srcName, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    sheetRenameMap[srcName] = targetName;
                }
            }

            string prefix = $"m{wbIdx}";
            var plannedTablesByPart = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            var tableRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((_, _, string srcSheetPart) in plannedSheets)
            {
                PlanWorksheetTableNames(srcPkg, srcSheetPart, ref maxTableId, usedTableNames, plannedTablesByPart, tableRenameMap);
            }

            int firstImportedSheetIdx = destSheetCount;
            foreach ((_, string targetName, string srcSheetPart) in plannedSheets)
            {
                XDocument clonedWs = new XDocument(srcPkg.GetRequiredXml(srcSheetPart));
                RemapWorksheetContent(clonedWs, sstMap, xfMap, dxfMap, dateEpochDelta, srcDateStyleIndices, sheetRenameMap, tableRenameMap);

                string destSheetPart = $"xl/worksheets/sheet{++maxSheetPartNum}.xml";
                CopyWorksheetDependencies(
                    srcPkg, basePkg, srcSheetPart, destSheetPart, clonedWs, prefix, sheetRenameMap, tableRenameMap, plannedTablesByPart,
                    ref maxDrawingPartNum, ref maxTablePartNum, ref maxCommentPartNum, ref maxVmlPartNum, ref maxThreadedCommentPartNum,
                    ref maxTableId, usedTableNames, ref mediaCounter, ref chartCounter, ref extraCounter);

                basePkg.XmlParts[destSheetPart] = clonedWs;
                basePkg.SetOverrideContentType(destSheetPart, WorksheetContentType);

                string sheetRid = basePkg.AddRelationship(MainPartPath, RelWorksheet, $"worksheets/sheet{maxSheetPartNum}.xml");
                baseSheets.Add(new XElement(S + "sheet",
                    new XAttribute("name", targetName),
                    new XAttribute("sheetId", (++maxSheetId).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(R + "id", sheetRid)));
                destSheetCount++;
            }

            MergeWorkbookPersons(srcPkg, basePkg);
            if (srcPkg.XmlParts.ContainsKey(ExcelFormulaXmlCompatibility.MetadataPartPath))
            {
                ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(basePkg);
            }

            MergeDefinedNames(
                baseWbRoot,
                srcWbRoot,
                sheetRenameMap,
                tableRenameMap,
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
        double dateEpochDelta,
        HashSet<int>? srcDateStyleIndices,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap)
    {
        if (wsDoc.Root is null) return;

        foreach (XElement sv in wsDoc.Root.Descendants(S + "sheetView")) sv.Attribute("tabSelected")?.Remove();
        foreach (XElement row in wsDoc.Root.Descendants(S + "row")) MergePackageHelpers.RemapIntAttribute(row, "style", xfMap);
        foreach (XElement col in wsDoc.Root.Descendants(S + "col")) MergePackageHelpers.RemapIntAttribute(col, "style", xfMap);

        foreach (XElement c in wsDoc.Root.Descendants(S + "c"))
        {
            int srcStyleIdx = int.TryParse((string?)c.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedS)
                ? parsedS
                : -1;
            MergePackageHelpers.RemapIntAttribute(c, "s", xfMap);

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

            if ((sheetRenameMap.Count > 0 || tableRenameMap.Count > 0) &&
                c.Element(S + "f") is { } fEl &&
                !string.IsNullOrWhiteSpace(fEl.Value))
            {
                string updated = RewriteMergedFormula(fEl.Value, sheetRenameMap, tableRenameMap);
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

        if (sheetRenameMap.Count > 0 || tableRenameMap.Count > 0)
        {
            foreach (XElement cfFormula in wsDoc.Root.Descendants(S + "cfRule").Elements(S + "formula"))
            {
                if (!string.IsNullOrWhiteSpace(cfFormula.Value))
                    cfFormula.Value = RewriteMergedFormula(cfFormula.Value, sheetRenameMap, tableRenameMap);
            }

            foreach (XElement dv in wsDoc.Root.Descendants(S + "dataValidation"))
            {
                if (dv.Element(S + "formula1") is { } f1 && !string.IsNullOrWhiteSpace(f1.Value))
                    f1.Value = RewriteMergedFormula(f1.Value, sheetRenameMap, tableRenameMap);
                if (dv.Element(S + "formula2") is { } f2 && !string.IsNullOrWhiteSpace(f2.Value))
                    f2.Value = RewriteMergedFormula(f2.Value, sheetRenameMap, tableRenameMap);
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
        Dictionary<string, string> tableRenameMap)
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

        return updated;
    }

    private static void PlanWorksheetTableNames(
        TemplatePackage srcPkg,
        string srcSheetPart,
        ref int maxTableId,
        HashSet<string> usedTableNames,
        Dictionary<string, (int Id, string Name)> plannedTablesByPart,
        Dictionary<string, string> tableRenameMap)
    {
        if (!srcPkg.XmlParts.TryGetValue(srcSheetPart, out XDocument? srcWsDoc) || srcWsDoc.Root is null)
            return;

        string srcRelsPath = TemplatePackage.BuildRelsPath(srcSheetPart);
        if (!srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcSheetRels))
            return;

        var relTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        string srcSheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        foreach (XElement rel in srcSheetRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                relTargets[id] = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, target);
        }

        foreach (XElement tp in srcWsDoc.Descendants(S + "tablePart"))
        {
            string? rid = (string?)tp.Attribute(R + "id");
            if (string.IsNullOrEmpty(rid) || !relTargets.TryGetValue(rid, out string? srcTablePart))
                continue;
            if (plannedTablesByPart.ContainsKey(srcTablePart))
                continue;
            if (!srcPkg.XmlParts.TryGetValue(srcTablePart, out XDocument? srcTableDoc) || srcTableDoc.Root is null)
                continue;

            int newTableId = ++maxTableId;
            string rawName = ((string?)srcTableDoc.Root.Attribute("name") ??
                              (string?)srcTableDoc.Root.Attribute("displayName") ??
                              $"Table{newTableId}").Trim();
            string uniqueName = AllocateUniqueTableName(rawName, usedTableNames);
            plannedTablesByPart[srcTablePart] = (newTableId, uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
            {
                tableRenameMap[rawName] = uniqueName;
            }
        }
    }

    private static void MergeDefinedNames(
        XElement baseWbRoot,
        XElement? srcWbRoot,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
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

        XElement? baseDefinedNames = baseWbRoot.Element(S + "definedNames");
        void EnsureContainer()
        {
            if (baseDefinedNames is null)
            {
                baseDefinedNames = new XElement(S + "definedNames");
                TemplateXmlHelpers.InsertElementInSchemaOrder(baseWbRoot, baseDefinedNames, WorkbookChildOrder);
            }
        }

        // Pass 1: sheet-scoped defined names (remap localSheetId).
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
            if ((sheetRenameMap.Count > 0 || tableRenameMap.Count > 0) && !string.IsNullOrWhiteSpace(cloned.Value))
            {
                cloned.Value = RewriteMergedFormula(cloned.Value, sheetRenameMap, tableRenameMap);
            }

            EnsureContainer();
            baseDefinedNames!.Add(cloned);
        }

        // Pass 2: workbook-global defined names (preserve global if unique; otherwise scope to imported sheets).
        foreach (XElement srcDn in srcItems)
        {
            string? dnName = (string?)srcDn.Attribute("name");
            if (string.IsNullOrWhiteSpace(dnName) || srcDn.Attribute("localSheetId") is not null) continue;

            string formulaVal = (sheetRenameMap.Count > 0 || tableRenameMap.Count > 0) && !string.IsNullOrWhiteSpace(srcDn.Value)
                ? RewriteMergedFormula(srcDn.Value, sheetRenameMap, tableRenameMap)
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
        if ((numFmtId >= 14 && numFmtId <= 22) || (numFmtId >= 45 && numFmtId <= 47)) return true;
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

    private static void CopyWorksheetDependencies(
        TemplatePackage srcPkg, TemplatePackage basePkg, string srcSheetPart, string destSheetPart,
        XDocument clonedWs, string prefix, Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        Dictionary<string, (int Id, string Name)> plannedTablesByPart,
        ref int maxDrawingPartNum, ref int maxTablePartNum,
        ref int maxCommentPartNum, ref int maxVmlPartNum, ref int maxThreadedCommentPartNum,
        ref int maxTableId, HashSet<string> usedTableNames, ref int mediaCounter, ref int chartCounter, ref int extraCounter)
    {
        string srcRelsPath = TemplatePackage.BuildRelsPath(srcSheetPart);
        var relById = new Dictionary<string, (string Type, string Target, bool IsExternal)>(StringComparer.Ordinal);
        if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcSheetRels))
        {
            foreach (XElement rel in srcSheetRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = (string?)rel.Attribute("Id");
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(target))
                    relById[id] = (type, target, string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase));
            }
        }

        foreach (XElement hl in clonedWs.Descendants(S + "hyperlink").ToList())
        {
            XAttribute? ridAttr = hl.Attribute(R + "id");
            if (ridAttr is not null)
            {
                if (relById.TryGetValue(ridAttr.Value, out var info) && info.IsExternal)
                {
                    ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, info.Target, isExternal: true);
                }
                else
                {
                    if (hl.Attribute("location") is null &&
                        relById.TryGetValue(ridAttr.Value, out var internalInfo) &&
                        internalInfo.Target.StartsWith('#'))
                    {
                        string loc = internalInfo.Target[1..];
                        if (sheetRenameMap.Count > 0)
                            loc = A1FormulaReferenceRewriter.RewriteHyperlinkLocation(loc, sheetRenameMap);
                        hl.SetAttributeValue("location", loc);
                    }
                    ridAttr.Remove();
                }
            }

            if (hl.Attribute(R + "id") is null && hl.Attribute("location") is null)
            {
                hl.Remove();
            }
        }

        if (clonedWs.Root?.Element(S + "hyperlinks") is { HasElements: false } emptyHyperlinks)
        {
            emptyHyperlinks.Remove();
        }

        if (relById.Count == 0) return;

        string srcSheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);

        foreach (XElement drawingEl in clonedWs.Descendants(S + "drawing"))
        {
            XAttribute? ridAttr = drawingEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcDrawingPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcDrawingPart, out XDocument? srcDrawingDoc)) continue;

            string destDrawingPart = $"xl/drawings/drawing{++maxDrawingPartNum}.xml";
            var clonedDrawing = new XDocument(srcDrawingDoc);
            Dictionary<string, string> drawingRidMap = CopyDrawingRelationships(
                srcPkg, basePkg, srcDrawingPart, destDrawingPart, prefix, sheetRenameMap, ref mediaCounter, ref chartCounter, ref extraCounter);

            MergePackageHelpers.RemapRelAttributes(clonedDrawing.Root!, drawingRidMap, R);
            basePkg.XmlParts[destDrawingPart] = clonedDrawing;
            basePkg.SetOverrideContentType(destDrawingPart, DrawingContentType);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, RelDrawing, $"../drawings/drawing{maxDrawingPartNum}.xml");
        }

        foreach (XElement picEl in clonedWs.Descendants(S + "picture"))
        {
            XAttribute? ridAttr = picEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcMediaPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcMediaPart)) continue;
            string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, srcMediaPart, "xl/media", prefix, ref mediaCounter);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destMedia));
        }

        foreach (XElement tp in clonedWs.Descendants(S + "tablePart"))
        {
            XAttribute? ridAttr = tp.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcTablePart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcTablePart, out XDocument? srcTableDoc)) continue;

            var clonedTable = new XDocument(srcTableDoc);
            int newTableId;
            string uniqueName;
            if (plannedTablesByPart.TryGetValue(srcTablePart, out (int Id, string Name) plannedTbl))
            {
                newTableId = plannedTbl.Id;
                uniqueName = plannedTbl.Name;
            }
            else
            {
                newTableId = ++maxTableId;
                string rawName = (string?)clonedTable.Root?.Attribute("name") ?? $"Table{newTableId}";
                uniqueName = AllocateUniqueTableName(rawName, usedTableNames);
            }

            int newTableNum = ++maxTablePartNum;
            string destTablePart = $"xl/tables/table{newTableNum}.xml";

            if (clonedTable.Root is not null)
            {
                clonedTable.Root.SetAttributeValue("id", newTableId.ToString(CultureInfo.InvariantCulture));
                clonedTable.Root.SetAttributeValue("name", uniqueName);
                clonedTable.Root.SetAttributeValue("displayName", uniqueName);
                if (sheetRenameMap.Count > 0 || tableRenameMap.Count > 0)
                {
                    foreach (XElement tf in clonedTable.Root.Descendants()
                        .Where(e => e.Name == S + "calculatedColumnFormula" || e.Name == S + "totalsRowFormula"))
                    {
                        if (!string.IsNullOrWhiteSpace(tf.Value))
                            tf.Value = RewriteMergedFormula(tf.Value, sheetRenameMap, tableRenameMap);
                    }
                }
            }

            basePkg.XmlParts[destTablePart] = clonedTable;
            basePkg.SetOverrideContentType(destTablePart, TableContentType);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, RelTable, $"../tables/table{newTableNum}.xml");
        }

        foreach (var info in relById.Values)
        {
            if (info.IsExternal) continue;
            if (string.Equals(info.Type, RelComments, StringComparison.Ordinal))
            {
                string srcCommentsPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                if (!srcPkg.XmlParts.TryGetValue(srcCommentsPart, out XDocument? srcCommentsDoc)) continue;

                int newCommentNum = ++maxCommentPartNum;
                string destCommentsPart = $"xl/comments{newCommentNum}.xml";
                basePkg.XmlParts[destCommentsPart] = new XDocument(srcCommentsDoc);
                basePkg.SetOverrideContentType(destCommentsPart, CommentsContentType);
                basePkg.AddRelationship(destSheetPart, RelComments, $"../comments{newCommentNum}.xml");
            }
            else if (string.Equals(info.Type, SpreadsheetCommentsXmlWriter.RelThreadedComments, StringComparison.OrdinalIgnoreCase))
            {
                string srcTcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                if (!srcPkg.XmlParts.TryGetValue(srcTcPart, out XDocument? srcTcDoc)) continue;

                int newTcNum = ++maxThreadedCommentPartNum;
                string destTcPart = $"xl/threadedComments/threadedComment{newTcNum}.xml";
                basePkg.XmlParts[destTcPart] = new XDocument(srcTcDoc);
                basePkg.SetOverrideContentType(destTcPart, SpreadsheetCommentsXmlWriter.CtThreadedComments);
                basePkg.AddRelationship(destSheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, $"../threadedComments/threadedComment{newTcNum}.xml");
            }
        }

        foreach (XElement legacyEl in clonedWs.Descendants(S + "legacyDrawing"))
        {
            XAttribute? ridAttr = legacyEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcVmlPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            int newVmlNum = ++maxVmlPartNum;
            string destVmlPart = $"xl/drawings/vmlDrawing{newVmlNum}.vml";
            if (srcPkg.XmlParts.TryGetValue(srcVmlPart, out XDocument? srcVmlDoc))
            {
                basePkg.XmlParts[destVmlPart] = new XDocument(srcVmlDoc);
            }
            else if (srcPkg.BinaryParts.TryGetValue(srcVmlPart, out byte[]? srcVmlBytes))
            {
                basePkg.BinaryParts[destVmlPart] = (byte[])srcVmlBytes.Clone();
            }
            else
            {
                continue;
            }

            basePkg.EnsureDefaultContentType("vml", VmlDrawingContentType);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, RelVmlDrawing, $"../drawings/vmlDrawing{newVmlNum}.vml");
        }

        foreach (XElement psEl in clonedWs.Descendants(S + "pageSetup"))
        {
            XAttribute? ridAttr = psEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;
            string srcPsPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcPsPart)) { ridAttr.Remove(); continue; }
            string destPsPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcPsPart, prefix, ref extraCounter);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destPsPart));
        }

        foreach (XElement oleEl in clonedWs.Descendants(S + "oleObject"))
        {
            XAttribute? ridAttr = oleEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;
            string srcOlePart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcOlePart) && !srcPkg.XmlParts.ContainsKey(srcOlePart)) { ridAttr.Remove(); continue; }
            string destOlePart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcOlePart, prefix, ref extraCounter);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destOlePart));
        }

        foreach (var info in relById.Values)
        {
            if (info.IsExternal) continue;
            if (string.Equals(info.Type, SpreadsheetAdvancedPartsXmlWriter.RelSortMap, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(info.Type, SpreadsheetAdvancedPartsXmlWriter.RelNamedSheetView, StringComparison.OrdinalIgnoreCase))
            {
                string srcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                if (!srcPkg.XmlParts.ContainsKey(srcPart)) continue;
                string destPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcPart, prefix, ref extraCounter);
                basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destPart));
            }
        }
    }

    private static Dictionary<string, string> CopyDrawingRelationships(
        TemplatePackage srcPkg, TemplatePackage basePkg, string srcDrawingPart, string destDrawingPart,
        string prefix, Dictionary<string, string> sheetRenameMap, ref int mediaCounter, ref int chartCounter, ref int extraCounter)
    {
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        string srcRelsPath = TemplatePackage.BuildRelsPath(srcDrawingPart);
        if (!srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels)) return ridMap;

        string srcDrawingDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        foreach (XElement rel in srcRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? oldRid = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(oldRid) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, target, isExternal: true);
                continue;
            }

            string resolved = OoxmlPackageValidator.ResolveTargetPath(srcDrawingDir, target);
            if (string.Equals(type, MergePackageHelpers.RelImage, StringComparison.Ordinal))
            {
                string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, resolved, "xl/media", prefix, ref mediaCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, TemplatePackage.BuildRelativeTarget("xl/drawings", destMedia));
            }
            else if (string.Equals(type, MergePackageHelpers.RelChart, StringComparison.Ordinal))
            {
                string destChart = MergePackageHelpers.CopyChartPart(srcPkg, basePkg, resolved, "xl/charts", prefix, ref chartCounter, ref extraCounter);
                if (sheetRenameMap.Count > 0 && basePkg.XmlParts.TryGetValue(destChart, out XDocument? chartDoc))
                {
                    foreach (XElement cf in chartDoc.Descendants(C + "f"))
                    {
                        if (!string.IsNullOrWhiteSpace(cf.Value))
                            cf.Value = A1FormulaReferenceRewriter.RenameSheets(cf.Value, sheetRenameMap);
                    }
                }
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, TemplatePackage.BuildRelativeTarget("xl/drawings", destChart));
            }
            else if (string.Equals(type, ExtendedChartXmlWriter.ChartExRelType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SmartArtXmlCodec.DataRelType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SmartArtXmlCodec.LayoutRelType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SmartArtXmlCodec.ColorsRelType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SmartArtXmlCodec.QuickStyleRelType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SmartArtXmlCodec.DrawingRelType, StringComparison.OrdinalIgnoreCase))
            {
                if (!srcPkg.XmlParts.ContainsKey(resolved) && !srcPkg.BinaryParts.ContainsKey(resolved)) continue;
                string destPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, resolved, prefix, ref extraCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, TemplatePackage.BuildRelativeTarget("xl/drawings", destPart));
            }
        }

        return ridMap;
    }

    private static List<(string Name, string SheetPart)> GetOrderedWorksheets(TemplatePackage pkg)
    {
        XDocument wb = pkg.GetRequiredXml(MainPartPath);
        if (!pkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? wbRels))
            return new List<(string, string)>();

        var relTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement rel in wbRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                relTargets[id] = OoxmlPackageValidator.ResolveTargetPath("xl", target);
        }

        var result = new List<(string, string)>();
        foreach (XElement sheet in wb.Descendants(S + "sheet"))
        {
            string name = (string?)sheet.Attribute("name") ?? "Sheet";
            string? rid = (string?)sheet.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && relTargets.TryGetValue(rid, out string? partPath))
                result.Add((name, partPath));
        }

        return result;
    }

    private static int FindMaxTableIdAndNames(TemplatePackage basePkg, out HashSet<string> usedTableNames)
    {
        usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxId = 0;
        foreach (KeyValuePair<string, XDocument> kvp in basePkg.XmlParts)
        {
            if (!kvp.Key.StartsWith("xl/tables/table", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
                continue;

            if (int.TryParse((string?)kvp.Value.Root.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > maxId)
                maxId = id;
            string? name = (string?)kvp.Value.Root.Attribute("name");
            if (!string.IsNullOrEmpty(name)) usedTableNames.Add(name);
            string? displayName = (string?)kvp.Value.Root.Attribute("displayName");
            if (!string.IsNullOrEmpty(displayName)) usedTableNames.Add(displayName);
        }

        return maxId;
    }

    private static string AllocateUniqueTableName(string baseName, HashSet<string> usedTableNames)
    {
        string candidate = string.IsNullOrWhiteSpace(baseName) ? "Table" : baseName.Trim();
        string unique = candidate;
        int suffix = 2;
        while (!usedTableNames.Add(unique)) unique = $"{candidate}_{suffix++}";
        return unique;
    }

    private static void MergeWorkbookPersons(TemplatePackage srcPkg, TemplatePackage basePkg)
    {
        const string personPart = "xl/persons/person.xml";
        if (!srcPkg.XmlParts.TryGetValue(personPart, out XDocument? srcDoc) || srcDoc.Root is null) return;

        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        if (!basePkg.XmlParts.TryGetValue(personPart, out XDocument? dstDoc) || dstDoc.Root is null)
        {
            dstDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(xltc + "personList", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
            basePkg.XmlParts[personPart] = dstDoc;
            basePkg.SetOverrideContentType(personPart, SpreadsheetCommentsXmlWriter.CtPersons);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
        }

        foreach (XElement p in srcDoc.Root.Elements().Where(e => e.Name.LocalName == "person"))
        {
            string? id = (string?)p.Attribute("id");
            if (string.IsNullOrEmpty(id)) continue;
            if (!dstDoc.Root!.Elements().Any(e => e.Name.LocalName == "person" && string.Equals((string?)e.Attribute("id"), id, StringComparison.OrdinalIgnoreCase)))
            {
                dstDoc.Root.Add(new XElement(p));
            }
        }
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

    private sealed class SharedStringsMergeState
    {
        private readonly XElement _sstRoot;
        private readonly Dictionary<string, int> _keyToIndex = new(StringComparer.Ordinal);
        private int _uniqueCount;

        public SharedStringsMergeState(TemplatePackage basePkg)
        {
            if (!basePkg.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? existing) || existing.Root is null)
            {
                _sstRoot = new XElement(S + "sst", new XAttribute("count", "0"), new XAttribute("uniqueCount", "0"));
                basePkg.XmlParts[SharedStringsPartPath] = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), _sstRoot);
                basePkg.SetOverrideContentType(SharedStringsPartPath, SharedStringsContentType);
                MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelSharedStrings, "sharedStrings.xml");
            }
            else
            {
                _sstRoot = existing.Root;
                foreach (XElement si in _sstRoot.Elements(S + "si"))
                    _keyToIndex.TryAdd(MergePackageHelpers.CanonicalXmlKey(si), _uniqueCount++);
            }
        }

        public Dictionary<int, int> MergeFrom(TemplatePackage srcPkg)
        {
            var map = new Dictionary<int, int>();
            if (!srcPkg.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? srcDoc) || srcDoc.Root is null) return map;

            int srcIdx = 0;
            foreach (XElement si in srcDoc.Root.Elements(S + "si"))
            {
                string key = MergePackageHelpers.CanonicalXmlKey(si);
                if (_keyToIndex.TryGetValue(key, out int existingIdx)) map[srcIdx] = existingIdx;
                else
                {
                    _sstRoot.Add(new XElement(si));
                    _keyToIndex[key] = _uniqueCount;
                    map[srcIdx] = _uniqueCount++;
                }
                srcIdx++;
            }

            long.TryParse((string?)_sstRoot.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long currentCount);
            long.TryParse((string?)srcDoc.Root.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long srcCount);
            _sstRoot.SetAttributeValue("count", Math.Max(currentCount + srcCount, _uniqueCount).ToString(CultureInfo.InvariantCulture));
            _sstRoot.SetAttributeValue("uniqueCount", _uniqueCount.ToString(CultureInfo.InvariantCulture));
            return map;
        }
    }
}
