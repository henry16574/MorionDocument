using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Media;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private (Dictionary<int, int> XfMap, Dictionary<int, int> DxfMap) MergeStylesFrom(TemplatePackage tempPkg)
    {
        var xfMap = new Dictionary<int, int>();
        var dxfMap = new Dictionary<int, int>();
        if (!tempPkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? srcStyles) || srcStyles.Root is null) return (xfMap, dxfMap);

        if (!_package.XmlParts.TryGetValue("xl/styles.xml", out XDocument? dstStyles) || dstStyles.Root is null)
        {
            _package.XmlParts["xl/styles.xml"] = new XDocument(srcStyles);
            _package.SetOverrideContentType("xl/styles.xml", StylesContentType);
            if (!_package.GetOrCreateRels(MainPartPath).Descendants().Any(e => e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Type"), RelStyles, StringComparison.Ordinal)))
                _package.AddRelationship(MainPartPath, RelStyles, "styles.xml");

            for (int i = 0; i < (srcStyles.Root.Element(S + "cellXfs")?.Elements(S + "xf").Count() ?? 0); i++) xfMap[i] = i;
            for (int i = 0; i < (srcStyles.Root.Element(S + "dxfs")?.Elements(S + "dxf").Count() ?? 0); i++) dxfMap[i] = i;
            return (xfMap, dxfMap);
        }

        XElement dstRoot = dstStyles.Root, srcRoot = srcStyles.Root;
        var numFmtMap = new Dictionary<int, int>();
        if (srcRoot.Element(S + "numFmts") is { HasElements: true } srcNumFmts)
        {
            XElement dstNumFmts = EnsureStylesContainer(dstRoot, "numFmts");
            int nextNfId = dstNumFmts.Elements(S + "numFmt").Select(e => ParseIntAttr(e, "numFmtId", 163)).DefaultIfEmpty(163).Max() + 1;
            nextNfId = Math.Max(164, nextNfId);
            foreach (XElement nf in srcNumFmts.Elements(S + "numFmt"))
            {
                int oldId = ParseIntAttr(nf, "numFmtId", 164);
                int newId = nextNfId++;
                numFmtMap[oldId] = newId;
                var clone = new XElement(nf);
                clone.SetAttributeValue("numFmtId", newId.ToString(CultureInfo.InvariantCulture));
                dstNumFmts.Add(clone);
            }
            dstNumFmts.SetAttributeValue("count", dstNumFmts.Elements(S + "numFmt").Count().ToString(CultureInfo.InvariantCulture));
        }

        int fontOffset = AppendStyleItems(dstRoot, srcRoot, "fonts", "font");
        int fillOffset = AppendStyleItems(dstRoot, srcRoot, "fills", "fill");
        int borderOffset = AppendStyleItems(dstRoot, srcRoot, "borders", "border");

        XElement dstXfs = EnsureStylesContainer(dstRoot, "cellXfs");
        int xfOffset = dstXfs.Elements(S + "xf").Count(), srcXfIdx = 0;
        foreach (XElement xf in srcRoot.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            var clone = new XElement(xf);
            int nfId = ParseIntAttr(clone, "numFmtId", 0);
            if (numFmtMap.TryGetValue(nfId, out int mappedNf)) clone.SetAttributeValue("numFmtId", mappedNf.ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("fontId", (ParseIntAttr(clone, "fontId", 0) + fontOffset).ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("fillId", (ParseIntAttr(clone, "fillId", 0) + fillOffset).ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("borderId", (ParseIntAttr(clone, "borderId", 0) + borderOffset).ToString(CultureInfo.InvariantCulture));
            dstXfs.Add(clone);
            xfMap[srcXfIdx++] = xfOffset++;
        }
        dstXfs.SetAttributeValue("count", dstXfs.Elements(S + "xf").Count().ToString(CultureInfo.InvariantCulture));

        if (srcRoot.Element(S + "dxfs") is { HasElements: true } srcDxfs)
        {
            XElement dstDxfs = EnsureStylesContainer(dstRoot, "dxfs");
            int dxfOffset = dstDxfs.Elements(S + "dxf").Count(), srcDxfIdx = 0;
            foreach (XElement dxf in srcDxfs.Elements(S + "dxf")) { dstDxfs.Add(new XElement(dxf)); dxfMap[srcDxfIdx++] = dxfOffset++; }
            dstDxfs.SetAttributeValue("count", dstDxfs.Elements(S + "dxf").Count().ToString(CultureInfo.InvariantCulture));
        }
        return (xfMap, dxfMap);
    }

    private static int AppendStyleItems(XElement dstRoot, XElement srcRoot, string containerName, string itemName)
    {
        XElement dstContainer = EnsureStylesContainer(dstRoot, containerName);
        int offset = dstContainer.Elements(S + itemName).Count();
        foreach (XElement item in srcRoot.Element(S + containerName)?.Elements(S + itemName) ?? Enumerable.Empty<XElement>()) dstContainer.Add(new XElement(item));
        dstContainer.SetAttributeValue("count", dstContainer.Elements(S + itemName).Count().ToString(CultureInfo.InvariantCulture));
        return offset;
    }

    private static XElement EnsureStylesContainer(XElement dstRoot, string localName)
    {
        if (dstRoot.Element(S + localName) is { } el) return el;
        el = new XElement(S + localName, new XAttribute("count", "0"));
        TemplateXmlHelpers.InsertElementInSchemaOrder(dstRoot, el, StylesChildOrder);
        return el;
    }

    private static int ParseIntAttr(XElement el, string attrName, int fallback) =>
        int.TryParse((string?)el.Attribute(attrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private void RemapSharedStringsAndStyles(XDocument newSheetDoc, TemplatePackage tempPkg, Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap)
    {
        var tempItems = new List<XElement>();
        if (tempPkg.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? tempSst) && tempSst.Root is not null)
            tempItems.AddRange(tempSst.Root.Elements(S + "si"));

        foreach (XElement c in newSheetDoc.Descendants(S + "c"))
        {
            if (int.TryParse((string?)c.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldS) && xfMap.TryGetValue(oldS, out int newS))
                c.SetAttributeValue("s", newS.ToString(CultureInfo.InvariantCulture));

            if (string.Equals((string?)c.Attribute("t"), "s", StringComparison.Ordinal) &&
                int.TryParse(c.Element(S + "v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sstIdx) &&
                sstIdx >= 0 && sstIdx < tempItems.Count)
            {
                c.Element(S + "v")!.Value = AddSharedStringElement(tempItems[sstIdx]).ToString(CultureInfo.InvariantCulture);
            }
        }

        foreach (XElement rule in newSheetDoc.Descendants(S + "cfRule"))
        {
            if (int.TryParse((string?)rule.Attribute("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldDxf) &&
                dxfMap.TryGetValue(oldDxf, out int newDxf))
                rule.SetAttributeValue("dxfId", newDxf.ToString(CultureInfo.InvariantCulture));
        }
    }

    private Dictionary<string, string> CopySheetDependencies(TemplatePackage tempPkg, XDocument newSheetDoc, string newSheetPart, int newSheetId)
    {
        var tableRenameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!tempPkg.XmlParts.TryGetValue("xl/worksheets/_rels/sheet1.xml.rels", out XDocument? tempRels) || tempRels.Root is null)
            return tableRenameMap;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        int maxTableId = FindMaxExistingTableIdAndNames(out HashSet<string> usedTableNames);
        HashSet<string> usedPivotNames = CollectRootNames("xl/pivotTables/pivotTable", ".xml");
        var pivotNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var srcToDestTableId = new Dictionary<int, int>();
        var srcToDestPivotCacheId = new Dictionary<int, int>();
        var copiedTables = new List<XDocument>();
        var copiedSlicers = new List<XDocument>();
        var copiedTimelines = new List<XDocument>();

        foreach (XElement rel in tempRels.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship")
            .OrderByDescending(e => string.Equals((string?)e.Attribute("Type"), RelTable, StringComparison.Ordinal)))
        {
            string type = (string?)rel.Attribute("Type") ?? string.Empty;
            string target = (string?)rel.Attribute("Target") ?? string.Empty;
            string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
            bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

            string newRid;
            if (isExternal)
                newRid = _package.AddRelationship(newSheetPart, type, target, isExternal: true);
            else if (string.Equals(type, RelImage, StringComparison.Ordinal))
                newRid = _package.AddRelationship(newSheetPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/worksheets", CopyMediaPart(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target))));
            else if (string.Equals(type, RelDrawing, StringComparison.Ordinal))
            {
                string srcDrawing = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int drwNum = FindNextUnusedPartNumber("xl/drawings/drawing", ".xml");
                string drwStr = drwNum.ToString(CultureInfo.InvariantCulture);
                string dstDrawing = $"xl/drawings/drawing{drwStr}.xml";
                XDocument drwDoc = new(tempPkg.GetRequiredXml(srcDrawing));
                CopyDrawingDependencies(tempPkg, srcDrawing, drwDoc, dstDrawing);
                _package.XmlParts[dstDrawing] = drwDoc;
                _package.SetOverrideContentType(dstDrawing, DrawingContentType);
                newRid = _package.AddRelationship(newSheetPart, RelDrawing, $"../drawings/drawing{drwStr}.xml");
            }
            else if (string.Equals(type, RelTable, StringComparison.Ordinal))
            {
                string srcTbl = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int tblNum = FindNextUnusedPartNumber("xl/tables/table", ".xml");
                string tblStr = tblNum.ToString(CultureInfo.InvariantCulture);
                string dstTbl = $"xl/tables/table{tblStr}.xml";
                XDocument tblDoc = new(tempPkg.GetRequiredXml(srcTbl));
                int newTableId = ++maxTableId;
                if (tblDoc.Root is not null)
                {
                    int oldTableId = ParseIntAttr(tblDoc.Root, "id", 0);
                    if (oldTableId > 0) srcToDestTableId[oldTableId] = newTableId;
                    string rawName = ((string?)tblDoc.Root.Attribute("name") ?? $"Table{newTableId}").Trim();
                    string uniqueName = AllocateUniqueTableName(rawName, usedTableNames);
                    if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
                    {
                        tableRenameMap[rawName] = uniqueName;
                    }
                    tblDoc.Root.SetAttributeValue("id", newTableId.ToString(CultureInfo.InvariantCulture));
                    tblDoc.Root.SetAttributeValue("name", uniqueName);
                    tblDoc.Root.SetAttributeValue("displayName", uniqueName);
                }

                copiedTables.Add(tblDoc);
                _package.XmlParts[dstTbl] = tblDoc;
                _package.SetOverrideContentType(dstTbl, TableContentType);
                newRid = _package.AddRelationship(newSheetPart, RelTable, $"../tables/table{tblStr}.xml");
            }
            else if (string.Equals(type, RelPivotTable, StringComparison.OrdinalIgnoreCase))
                newRid = CopyPivotTableDependency(
                    tempPkg,
                    OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target),
                    newSheetPart,
                    srcToDestPivotCacheId,
                    usedPivotNames,
                    pivotNameMap,
                    tableRenameMap);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelComments, StringComparison.OrdinalIgnoreCase))
                newRid = CopyCommentsDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelVmlDrawing, StringComparison.OrdinalIgnoreCase))
                newRid = CopyVmlDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelThreadedComments, StringComparison.OrdinalIgnoreCase))
                newRid = CopyThreadedCommentsDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetSparklinesAndSlicersXmlWriter.RelSlicer, StringComparison.OrdinalIgnoreCase))
            {
                string srcSlicer = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int num = FindNextUnusedPartNumber("xl/slicers/slicer", ".xml");
                string dstSlicer = $"xl/slicers/slicer{num.ToString(CultureInfo.InvariantCulture)}.xml";
                var sDoc = new XDocument(tempPkg.GetRequiredXml(srcSlicer));
                copiedSlicers.Add(sDoc);
                _package.XmlParts[dstSlicer] = sDoc;
                _package.SetOverrideContentType(dstSlicer, SpreadsheetSparklinesAndSlicersXmlWriter.CtSlicer);
                newRid = _package.AddRelationship(newSheetPart, SpreadsheetSparklinesAndSlicersXmlWriter.RelSlicer, $"../slicers/slicer{num.ToString(CultureInfo.InvariantCulture)}.xml");
            }
            else if (string.Equals(type, SpreadsheetSparklinesAndSlicersXmlWriter.RelTimeline, StringComparison.OrdinalIgnoreCase))
            {
                string srcTl = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int num = FindNextUnusedPartNumber("xl/timelines/timeline", ".xml");
                string dstTl = $"xl/timelines/timeline{num.ToString(CultureInfo.InvariantCulture)}.xml";
                var tDoc = new XDocument(tempPkg.GetRequiredXml(srcTl));
                copiedTimelines.Add(tDoc);
                _package.XmlParts[dstTl] = tDoc;
                _package.SetOverrideContentType(dstTl, SpreadsheetSparklinesAndSlicersXmlWriter.CtTimeline);
                newRid = _package.AddRelationship(newSheetPart, SpreadsheetSparklinesAndSlicersXmlWriter.RelTimeline, $"../timelines/timeline{num.ToString(CultureInfo.InvariantCulture)}.xml");
            }
            else if (string.Equals(type, SpreadsheetExternalDataXmlWriter.RelQueryTable, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SpreadsheetAdvancedPartsXmlWriter.RelSingleCellTable, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SpreadsheetAdvancedPartsXmlWriter.RelSortMap, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SpreadsheetAdvancedPartsXmlWriter.RelNamedSheetView, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SpreadsheetAdvancedPartsXmlWriter.RelPrinterSettings, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(type, SpreadsheetAdvancedPartsXmlWriter.RelOleObject, StringComparison.OrdinalIgnoreCase))
            {
                string srcPart = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                string? dstPart = CopyAuxiliaryPartWithRels(tempPkg, srcPart);
                if (dstPart is null) continue;
                newRid = _package.AddRelationship(newSheetPart, type, TemplatePackage.BuildRelativeTarget("xl/worksheets", dstPart));
            }
            else continue;

            if (!string.IsNullOrEmpty(oldRid)) ridMap[oldRid] = newRid;
        }

        if (ridMap.Count > 0 && newSheetDoc.Root is not null)
        {
            RemapRidAttrsSinglePass(newSheetDoc.Root, ridMap);
        }

        if (copiedSlicers.Count > 0 || copiedTimelines.Count > 0)
        {
            CopyTempSlicerAndTimelineCaches(tempPkg, newSheetId, srcToDestTableId, srcToDestPivotCacheId, pivotNameMap, copiedSlicers, copiedTimelines);
        }

        if (tableRenameMap.Count > 0)
        {
            RewriteStructuredTableNamesInSheet(newSheetDoc, copiedTables, tableRenameMap);
        }

        return tableRenameMap;
    }

    private static void RewriteStructuredTableNamesInSheet(
        XDocument sheetDoc,
        List<XDocument> copiedTables,
        Dictionary<string, string> tableRenameMap)
    {
        if (sheetDoc.Root is not null)
        {
            foreach (XElement fEl in sheetDoc.Root.Descendants(S + "f"))
            {
                if (string.IsNullOrWhiteSpace(fEl.Value)) continue;
                string updated = A1FormulaReferenceRewriter.RenameTables(fEl.Value, tableRenameMap);
                if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
                {
                    fEl.Value = updated;
                    fEl.Parent?.Element(S + "v")?.Remove();
                }
            }

            foreach (XElement cfFormula in sheetDoc.Root.Descendants(S + "cfRule").Elements(S + "formula"))
            {
                if (!string.IsNullOrWhiteSpace(cfFormula.Value))
                    cfFormula.Value = A1FormulaReferenceRewriter.RenameTables(cfFormula.Value, tableRenameMap);
            }

            foreach (XElement dv in sheetDoc.Root.Descendants(S + "dataValidation"))
            {
                if (dv.Element(S + "formula1") is { } f1 && !string.IsNullOrWhiteSpace(f1.Value))
                    f1.Value = A1FormulaReferenceRewriter.RenameTables(f1.Value, tableRenameMap);
                if (dv.Element(S + "formula2") is { } f2 && !string.IsNullOrWhiteSpace(f2.Value))
                    f2.Value = A1FormulaReferenceRewriter.RenameTables(f2.Value, tableRenameMap);
            }

            foreach (XElement xmFormula in sheetDoc.Root.Descendants(SpreadsheetX14XmlWriter.Xm + "f"))
            {
                if (!string.IsNullOrWhiteSpace(xmFormula.Value))
                    xmFormula.Value = A1FormulaReferenceRewriter.RenameTables(xmFormula.Value, tableRenameMap);
            }
        }

        foreach (XDocument tblDoc in copiedTables)
        {
            if (tblDoc.Root is null) continue;
            foreach (XElement tf in tblDoc.Root.Descendants()
                .Where(e => e.Name == S + "calculatedColumnFormula" || e.Name == S + "totalsRowFormula"))
            {
                if (!string.IsNullOrWhiteSpace(tf.Value))
                    tf.Value = A1FormulaReferenceRewriter.RenameTables(tf.Value, tableRenameMap);
            }
        }
    }

    private void CopyDrawingDependencies(TemplatePackage tempPkg, string srcDrawing, XDocument drwDoc, string dstDrawing)
    {
        if (!tempPkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(srcDrawing), out XDocument? srcRels) || srcRels.Root is null) return;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement rel in srcRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string type = (string?)rel.Attribute("Type") ?? string.Empty;
            string target = (string?)rel.Attribute("Target") ?? string.Empty;
            string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
            bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

            string newRid;
            if (isExternal)
            {
                newRid = _package.AddRelationship(dstDrawing, type, target, isExternal: true);
            }
            else
            {
                string resolved = OoxmlPackageValidator.ResolveTargetPath("xl/drawings", target);
                if (string.Equals(type, RelImage, StringComparison.Ordinal))
                {
                    newRid = _package.AddRelationship(dstDrawing, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", CopyMediaPart(tempPkg, resolved)));
                }
                else if (string.Equals(type, RelChart, StringComparison.Ordinal))
                {
                    string dstChart = CopyPartGraphIntoFolder(tempPkg, resolved, "xl/charts", "chart", ".xml", ChartContentType);
                    newRid = _package.AddRelationship(dstDrawing, RelChart, TemplatePackage.BuildRelativeTarget("xl/drawings", dstChart));
                }
                else if (string.Equals(type, ExtendedChartXmlWriter.ChartExRelType, StringComparison.OrdinalIgnoreCase))
                {
                    string dstChartEx = CopyPartGraphIntoFolder(tempPkg, resolved, "xl/charts", "chartEx", ".xml", ExtendedChartXmlWriter.ChartExContentType);
                    newRid = _package.AddRelationship(dstDrawing, type, TemplatePackage.BuildRelativeTarget("xl/drawings", dstChartEx));
                }
                else if (string.Equals(type, SmartArtXmlCodec.DataRelType, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(type, SmartArtXmlCodec.LayoutRelType, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(type, SmartArtXmlCodec.ColorsRelType, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(type, SmartArtXmlCodec.QuickStyleRelType, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(type, SmartArtXmlCodec.DrawingRelType, StringComparison.OrdinalIgnoreCase))
                {
                    string? dstPart = CopyAuxiliaryPartWithRels(tempPkg, resolved);
                    if (dstPart is null) continue;
                    newRid = _package.AddRelationship(dstDrawing, type, TemplatePackage.BuildRelativeTarget("xl/drawings", dstPart));
                }
                else
                {
                    continue;
                }
            }

            if (!string.IsNullOrEmpty(oldRid)) ridMap[oldRid] = newRid;
        }

        if (ridMap.Count > 0 && drwDoc.Root is not null)
        {
            RemapRidAttrsSinglePass(drwDoc.Root, ridMap);
        }
    }

    private string CopyPartGraphIntoFolder(
        TemplatePackage tempPkg,
        string srcPart,
        string destFolder,
        string fileStem,
        string extension,
        string fallbackContentType)
    {
        int num = FindNextUnusedPartNumber($"{destFolder}/{fileStem}", extension);
        string dstPart = $"{destFolder}/{fileStem}{num.ToString(CultureInfo.InvariantCulture)}{extension}";
        XDocument doc = new(tempPkg.GetRequiredXml(srcPart));
        CopyNestedPartRels(tempPkg, srcPart, dstPart, doc);
        _package.XmlParts[dstPart] = doc;
        string ct = TryGetContentTypeOverride(tempPkg, srcPart) ?? fallbackContentType;
        _package.SetOverrideContentType(dstPart, ct);
        return dstPart;
    }

    private string? CopyAuxiliaryPartWithRels(TemplatePackage tempPkg, string srcPart)
    {
        string normSrc = TemplatePackage.NormalizePartPath(srcPart);
        string folder = Path.GetDirectoryName(normSrc)?.Replace('\\', '/') ?? "xl";
        string ext = Path.GetExtension(normSrc);
        string stem = StripTrailingDigits(Path.GetFileNameWithoutExtension(normSrc));
        if (string.IsNullOrEmpty(stem)) stem = "part";
        string prefix = string.IsNullOrEmpty(folder) ? stem : $"{folder}/{stem}";

        if (tempPkg.XmlParts.TryGetValue(normSrc, out XDocument? srcDoc))
        {
            int num = FindNextUnusedPartNumber(prefix, ext);
            string dstPart = $"{prefix}{num.ToString(CultureInfo.InvariantCulture)}{ext}";
            XDocument cloned = new(srcDoc);
            CopyNestedPartRels(tempPkg, normSrc, dstPart, cloned);
            _package.XmlParts[dstPart] = cloned;
            if (TryGetContentTypeOverride(tempPkg, normSrc) is { Length: > 0 } ct)
                _package.SetOverrideContentType(dstPart, ct);
            return dstPart;
        }

        if (tempPkg.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            int num = FindNextUnusedPartNumber(prefix, ext);
            string dstPart = $"{prefix}{num.ToString(CultureInfo.InvariantCulture)}{ext}";
            _package.BinaryParts[dstPart] = (byte[])binBytes.Clone();
            if (TryGetContentTypeOverride(tempPkg, normSrc) is { Length: > 0 } ct)
                _package.SetOverrideContentType(dstPart, ct);
            else if (!string.IsNullOrEmpty(ext))
                _package.EnsureDefaultContentType(ext.TrimStart('.'), "application/octet-stream");
            return dstPart;
        }

        return null;
    }

    private void CopyNestedPartRels(TemplatePackage tempPkg, string srcPart, string dstPart, XDocument dstDoc)
    {
        string srcRelsPath = TemplatePackage.BuildRelsPath(srcPart);
        if (!tempPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? srcRels) || srcRels.Root is null) return;

        string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
        string dstDir = Path.GetDirectoryName(dstPart)?.Replace('\\', '/') ?? "xl";
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (XElement rel in srcRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
            string type = (string?)rel.Attribute("Type") ?? string.Empty;
            string target = (string?)rel.Attribute("Target") ?? string.Empty;
            if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            string newRid;
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            {
                newRid = _package.AddRelationship(dstPart, type, target, isExternal: true);
            }
            else
            {
                string resolved = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                string? copiedTarget = string.Equals(type, RelImage, StringComparison.Ordinal) && tempPkg.BinaryParts.ContainsKey(resolved)
                    ? CopyMediaPart(tempPkg, resolved)
                    : CopyAuxiliaryPartWithRels(tempPkg, resolved);
                if (copiedTarget is null) continue;
                newRid = _package.AddRelationship(dstPart, type, TemplatePackage.BuildRelativeTarget(dstDir, copiedTarget));
            }

            if (!string.IsNullOrEmpty(oldRid)) ridMap[oldRid] = newRid;
        }

        if (ridMap.Count > 0 && dstDoc.Root is not null)
        {
            RemapRidAttrsSinglePass(dstDoc.Root, ridMap);
        }
    }

    private void CopyTempSlicerAndTimelineCaches(
        TemplatePackage tempPkg,
        int newSheetId,
        Dictionary<int, int> srcToDestTableId,
        Dictionary<int, int> srcToDestPivotCacheId,
        Dictionary<string, string> pivotNameMap,
        List<XDocument> copiedSlicers,
        List<XDocument> copiedTimelines)
    {
        XElement? tempWbRoot = tempPkg.GetRequiredXml(MainPartPath).Root;
        XElement? destWbRoot = _package.GetRequiredXml(MainPartPath).Root;
        if (tempWbRoot is null || destWbRoot is null) return;

        string tempWbRelsPath = TemplatePackage.BuildRelsPath(MainPartPath);
        if (!tempPkg.XmlParts.TryGetValue(tempWbRelsPath, out XDocument? tempWbRels) || tempWbRels.Root is null) return;

        var tempRelById = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement rel in tempWbRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                tempRelById[id] = OoxmlPackageValidator.ResolveTargetPath("xl", target);
        }

        var usedSlicerCaches = CollectRootNames("xl/slicerCaches/slicerCache", ".xml");
        var usedTimelineCaches = CollectRootNames("xl/timelineCaches/timelineCache", ".xml");
        var slicerCacheRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var timelineCacheRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement scRef in tempWbRoot.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X14 + "slicerCache"))
        {
            string? oldRid = (string?)scRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(oldRid) || !tempRelById.TryGetValue(oldRid, out string? srcPart)) continue;
            if (!tempPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc) || srcDoc.Root is null) continue;

            var cloned = new XDocument(srcDoc);
            XElement root = cloned.Root!;
            string rawName = ((string?)root.Attribute("name") ?? "SlicerCache").Trim();
            string uniqueName = AllocateUniqueTableName(rawName, usedSlicerCaches);
            root.SetAttributeValue("name", uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
                slicerCacheRenames[rawName] = uniqueName;

            bool isTableSlicer = root.Descendants().Any(e => e.Name.LocalName == "tableSlicerCache");
            foreach (XElement tsc in root.Descendants().Where(e => e.Name.LocalName == "tableSlicerCache"))
            {
                int oldTid = ParseIntAttr(tsc, "tableId", 0);
                if (srcToDestTableId.TryGetValue(oldTid, out int newTid))
                    tsc.SetAttributeValue("tableId", newTid.ToString(CultureInfo.InvariantCulture));
            }
            foreach (XElement tab in root.Descendants().Where(e => e.Name.LocalName == "tabular"))
            {
                int oldCid = ParseIntAttr(tab, "pivotCacheId", 0);
                if (srcToDestPivotCacheId.TryGetValue(oldCid, out int newCid))
                    tab.SetAttributeValue("pivotCacheId", newCid.ToString(CultureInfo.InvariantCulture));
            }
            foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
            {
                pt.SetAttributeValue("tabId", newSheetId.ToString(CultureInfo.InvariantCulture));
                if (pivotNameMap.Count > 0 &&
                    (string?)pt.Attribute("name") is { Length: > 0 } pName &&
                    pivotNameMap.TryGetValue(pName, out string? mappedPName))
                {
                    pt.SetAttributeValue("name", mappedPName);
                }
            }

            int num = FindNextUnusedPartNumber("xl/slicerCaches/slicerCache", ".xml");
            string dstPart = $"xl/slicerCaches/slicerCache{num.ToString(CultureInfo.InvariantCulture)}.xml";
            _package.XmlParts[dstPart] = cloned;
            _package.SetOverrideContentType(dstPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtSlicerCache);
            string wbRid = _package.AddRelationship(MainPartPath, SpreadsheetSparklinesAndSlicersXmlWriter.RelSlicerCache, $"slicerCaches/slicerCache{num.ToString(CultureInfo.InvariantCulture)}.xml");
            AppendWorkbookCacheExtension(destWbRoot, wbRid, isTimeline: false, isTableSlicer);
        }

        foreach (XElement tcRef in tempWbRoot.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X15 + "timelineCacheRef"))
        {
            string? oldRid = (string?)tcRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(oldRid) || !tempRelById.TryGetValue(oldRid, out string? srcPart)) continue;
            if (!tempPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc) || srcDoc.Root is null) continue;

            var cloned = new XDocument(srcDoc);
            XElement root = cloned.Root!;
            string rawName = ((string?)root.Attribute("name") ?? "NativeTimeline").Trim();
            string uniqueName = AllocateUniqueTableName(rawName, usedTimelineCaches);
            root.SetAttributeValue("name", uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
                timelineCacheRenames[rawName] = uniqueName;

            foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
            {
                pt.SetAttributeValue("tabId", newSheetId.ToString(CultureInfo.InvariantCulture));
                if (pivotNameMap.Count > 0 &&
                    (string?)pt.Attribute("name") is { Length: > 0 } pName &&
                    pivotNameMap.TryGetValue(pName, out string? mappedPName))
                {
                    pt.SetAttributeValue("name", mappedPName);
                }
            }
            foreach (XElement st in root.Descendants().Where(e => e.Name.LocalName == "state"))
            {
                int oldCid = ParseIntAttr(st, "pivotCacheId", 0);
                if (srcToDestPivotCacheId.TryGetValue(oldCid, out int newCid))
                    st.SetAttributeValue("pivotCacheId", newCid.ToString(CultureInfo.InvariantCulture));
                st.SetAttributeValue("filterTabId", newSheetId.ToString(CultureInfo.InvariantCulture));
                if (pivotNameMap.Count > 0 &&
                    (string?)st.Attribute("filterPivotName") is { Length: > 0 } fpName &&
                    pivotNameMap.TryGetValue(fpName, out string? mappedFp))
                {
                    st.SetAttributeValue("filterPivotName", mappedFp);
                }
            }

            int num = FindNextUnusedPartNumber("xl/timelineCaches/timelineCache", ".xml");
            string dstPart = $"xl/timelineCaches/timelineCache{num.ToString(CultureInfo.InvariantCulture)}.xml";
            _package.XmlParts[dstPart] = cloned;
            _package.SetOverrideContentType(dstPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtTimelineCache);
            string wbRid = _package.AddRelationship(MainPartPath, SpreadsheetSparklinesAndSlicersXmlWriter.RelTimelineCache, $"timelineCaches/timelineCache{num.ToString(CultureInfo.InvariantCulture)}.xml");
            AppendWorkbookCacheExtension(destWbRoot, wbRid, isTimeline: true, isTableSlicer: false);
        }

        if (slicerCacheRenames.Count > 0)
        {
            foreach (XDocument doc in copiedSlicers)
                foreach (XElement el in doc.Descendants().Where(e => e.Name.LocalName == "slicer"))
                    if ((string?)el.Attribute("cache") is { Length: > 0 } c && slicerCacheRenames.TryGetValue(c, out string? m))
                        el.SetAttributeValue("cache", m);
        }

        if (timelineCacheRenames.Count > 0)
        {
            foreach (XDocument doc in copiedTimelines)
                foreach (XElement el in doc.Descendants().Where(e => e.Name.LocalName == "timeline"))
                    if ((string?)el.Attribute("cache") is { Length: > 0 } c && timelineCacheRenames.TryGetValue(c, out string? m))
                        el.SetAttributeValue("cache", m);
        }
    }

    private static void AppendWorkbookCacheExtension(XElement wbRoot, string relId, bool isTimeline, bool isTableSlicer)
    {
        XNamespace x14 = SpreadsheetSparklinesAndSlicersXmlWriter.X14;
        XNamespace x15 = SpreadsheetSparklinesAndSlicersXmlWriter.X15;
        XElement? extLst = wbRoot.Element(S + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(S + "extLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, extLst, WorkbookChildOrder);
        }

        string uri = isTimeline
            ? SpreadsheetSparklinesAndSlicersXmlWriter.WorkbookTimelineCacheRefsExtUri
            : (isTableSlicer
                ? SpreadsheetSparklinesAndSlicersXmlWriter.WorkbookSlicerCachesX15ExtUri
                : SpreadsheetSparklinesAndSlicersXmlWriter.WorkbookSlicerCachesX14ExtUri);

        XElement? ext = extLst.Elements(S + "ext")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), uri, StringComparison.OrdinalIgnoreCase));

        if (isTimeline)
        {
            ext ??= CreateAndAdd(extLst, new XElement(S + "ext", new XAttribute("uri", uri), new XAttribute(XNamespace.Xmlns + "x15", x15.NamespaceName), new XElement(x15 + "timelineCacheRefs")));
            XElement container = ext.Element(x15 + "timelineCacheRefs") ?? CreateAndAdd(ext, new XElement(x15 + "timelineCacheRefs"));
            container.Add(new XElement(x15 + "timelineCacheRef", new XAttribute(R + "id", relId)));
        }
        else if (isTableSlicer)
        {
            ext ??= CreateAndAdd(extLst, new XElement(S + "ext", new XAttribute("uri", uri), new XAttribute(XNamespace.Xmlns + "x15", x15.NamespaceName), new XAttribute(XNamespace.Xmlns + "x14", x14.NamespaceName), new XElement(x15 + "slicerCaches")));
            XElement container = ext.Element(x15 + "slicerCaches") ?? CreateAndAdd(ext, new XElement(x15 + "slicerCaches"));
            container.Add(new XElement(x14 + "slicerCache", new XAttribute(R + "id", relId)));
        }
        else
        {
            ext ??= CreateAndAdd(extLst, new XElement(S + "ext", new XAttribute("uri", uri), new XAttribute(XNamespace.Xmlns + "x14", x14.NamespaceName), new XElement(x14 + "slicerCaches")));
            XElement container = ext.Element(x14 + "slicerCaches") ?? CreateAndAdd(ext, new XElement(x14 + "slicerCaches"));
            container.Add(new XElement(x14 + "slicerCache", new XAttribute(R + "id", relId)));
        }
    }

    private HashSet<string> CollectRootNames(string prefix, string suffix)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                (string?)kvp.Value.Root?.Attribute("name") is { Length: > 0 } n)
            {
                names.Add(n);
            }
        }
        return names;
    }

    private static string? TryGetContentTypeOverride(TemplatePackage pkg, string partPath)
    {
        if (!pkg.XmlParts.TryGetValue("[Content_Types].xml", out XDocument? ctDoc) || ctDoc.Root is null) return null;
        string target = "/" + TemplatePackage.NormalizePartPath(partPath);
        return (string?)ctDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Override" &&
                                 string.Equals((string?)e.Attribute("PartName"), target, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType");
    }

    private static string StripTrailingDigits(string text)
    {
        int end = text.Length;
        while (end > 0 && char.IsAsciiDigit(text[end - 1])) end--;
        return text[..end];
    }

    private int FindMaxExistingTableIdAndNames(out HashSet<string> usedTableNames)
    {
        usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxId = 0;
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.StartsWith("xl/tables/table", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            if (int.TryParse((string?)kvp.Value.Root.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > maxId)
                maxId = id;
            if ((string?)kvp.Value.Root.Attribute("name") is { Length: > 0 } name) usedTableNames.Add(name);
            if ((string?)kvp.Value.Root.Attribute("displayName") is { Length: > 0 } disp) usedTableNames.Add(disp);
        }

        return maxId;
    }

    private static string AllocateUniqueTableName(string baseName, HashSet<string> usedTableNames) =>
        AllocateUniqueNamedItem(baseName, usedTableNames, "Table");

    private static string AllocateUniqueNamedItem(string baseName, HashSet<string> usedNames, string fallback)
    {
        string candidate = string.IsNullOrWhiteSpace(baseName) ? fallback : baseName.Trim();
        string unique = candidate;
        int suffix = 2;
        while (!usedNames.Add(unique)) unique = $"{candidate}_{suffix++}";
        return unique;
    }

    private string CopyMediaPart(TemplatePackage tempPkg, string srcMedia)
    {
        byte[] bytes = tempPkg.BinaryParts[srcMedia];
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
        string dstMedia = $"xl/media/image{mediaNum.ToString(CultureInfo.InvariantCulture)}.{info.Extension}";
        _package.BinaryParts[dstMedia] = bytes;
        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        return dstMedia;
    }

    private static void RemapRidAttrsSinglePass(XElement root, Dictionary<string, string> ridMap)
    {
        foreach (XElement el in root.DescendantsAndSelf())
        {
            foreach (XAttribute attr in el.Attributes())
            {
                if (attr.Name.Namespace == R && ridMap.TryGetValue(attr.Value, out string? mapped))
                {
                    attr.Value = mapped;
                }
            }
        }
    }

    private static void ShiftMergeCellsOnRowDelete(XElement wsRoot, int deletedRow)
    {
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return;
        foreach (XElement mc in mergeCells.Elements(S + "mergeCell").ToList())
        {
            if ((string?)mc.Attribute("ref") is not { Length: > 0 } mRef) continue;
            (int r1, int c1, int r2, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(mRef);
            if (r2 < deletedRow) continue;
            if (r1 == deletedRow && r2 == deletedRow) { mc.Remove(); continue; }
            if (r1 > deletedRow) r1--;
            if (r2 >= deletedRow) r2--;
            if (r1 == r2 && c1 == c2) { mc.Remove(); continue; }
            mc.SetAttributeValue("ref", $"{SpreadsheetReferenceHelper.ToCellRef(r1, c1)}:{SpreadsheetReferenceHelper.ToCellRef(r2, c2)}");
        }
        int count = mergeCells.Elements(S + "mergeCell").Count();
        if (count == 0) mergeCells.Remove();
        else mergeCells.SetAttributeValue("count", count.ToString(CultureInfo.InvariantCulture));
    }

    private static void RecomputeWorksheetDimension(XElement wsRoot)
    {
        int minR = int.MaxValue, minC = int.MaxValue, maxR = 0, maxC = 0;
        foreach (XElement c in wsRoot.Element(S + "sheetData")?.Descendants(S + "c") ?? Enumerable.Empty<XElement>())
        {
            if ((string?)c.Attribute("r") is not { Length: > 0 } rRef) continue;
            (int r, int col) = SpreadsheetReferenceHelper.ParseCellRef(rRef);
            if (r < minR) minR = r; if (col < minC) minC = col;
            if (r > maxR) maxR = r; if (col > maxC) maxC = col;
        }
        string newRef = maxR == 0 ? "A1" : (minR == maxR && minC == maxC
            ? SpreadsheetReferenceHelper.ToCellRef(minR, minC)
            : $"{SpreadsheetReferenceHelper.ToCellRef(minR, minC)}:{SpreadsheetReferenceHelper.ToCellRef(maxR, maxC)}");
        wsRoot.Element(S + "dimension")?.SetAttributeValue("ref", newRef);
    }

    private static void UpdateWorksheetDimension(XElement wsRoot, int touchedRow, int touchedCol)
    {
        int minR = touchedRow, minC = touchedCol, maxR = touchedRow, maxC = touchedCol;
        XElement? dim = wsRoot.Element(S + "dimension");
        string? existingRef = (string?)dim?.Attribute("ref");
        if (!string.IsNullOrWhiteSpace(existingRef))
        {
            string[] parts = existingRef.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1)
            {
                (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(parts[0]);
                minR = Math.Min(minR, r1); minC = Math.Min(minC, c1);
                maxR = Math.Max(maxR, r1); maxC = Math.Max(maxC, c1);
                if (parts.Length == 2)
                {
                    (int r2, int c2) = SpreadsheetReferenceHelper.ParseCellRef(parts[1]);
                    minR = Math.Min(minR, r2); minC = Math.Min(minC, c2);
                    maxR = Math.Max(maxR, r2); maxC = Math.Max(maxC, c2);
                }
            }
        }

        string tl = SpreadsheetReferenceHelper.ToCellRef(minR, minC);
        string br = SpreadsheetReferenceHelper.ToCellRef(maxR, maxC);
        string newRef = string.Equals(tl, br, StringComparison.Ordinal) ? tl : $"{tl}:{br}";

        if (dim is null)
        {
            dim = new XElement(S + "dimension", new XAttribute("ref", newRef));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, dim, WorksheetChildOrder);
        }
        else
        {
            dim.SetAttributeValue("ref", newRef);
        }
    }
}
