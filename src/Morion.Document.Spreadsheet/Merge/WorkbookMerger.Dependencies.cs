using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

public static partial class WorkbookMerger
{
    private static void PlanWorksheetTableNames(
        TemplatePackage srcPkg,
        string srcSheetPart,
        MergeCounters counters,
        HashSet<string> usedTableNames,
        Dictionary<string, (int Id, string Name)> plannedTablesByPart,
        Dictionary<int, int> srcToDestTableId,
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

            int newTableId = ++counters.MaxTableId;
            if (int.TryParse((string?)srcTableDoc.Root.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldTableId))
            {
                srcToDestTableId[oldTableId] = newTableId;
            }

            string rawName = ((string?)srcTableDoc.Root.Attribute("name") ??
                              (string?)srcTableDoc.Root.Attribute("displayName") ??
                              $"Table{newTableId}").Trim();
            string uniqueName = AllocateUniqueName(rawName, usedTableNames, "Table");
            plannedTablesByPart[srcTablePart] = (newTableId, uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
            {
                tableRenameMap[rawName] = uniqueName;
            }
        }
    }

    private static void CopyChartSheetDependencies(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcChartSheetPart,
        string destChartSheetPart,
        XDocument clonedChartSheet,
        string prefix,
        Dictionary<string, string> sheetRenameMap,
        MergeCounters counters)
    {
        Dictionary<string, (string Type, string Target, bool IsExternal)> relById = LoadRelsById(srcPkg, srcChartSheetPart);
        if (relById.Count == 0) return;

        string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(srcChartSheetPart));
        foreach (XElement drawingEl in clonedChartSheet.Descendants(S + "drawing"))
        {
            XAttribute? ridAttr = drawingEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcDrawingPart = OoxmlPackageValidator.ResolveTargetPath(srcDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcDrawingPart, out XDocument? srcDrawingDoc)) continue;

            string destDrawingPart = $"xl/drawings/drawing{++counters.MaxDrawingPartNum}.xml";
            var clonedDrawing = new XDocument(srcDrawingDoc);
            Dictionary<string, string> drawingRidMap = CopyDrawingRelationships(
                srcPkg, basePkg, srcDrawingPart, destDrawingPart, prefix, sheetRenameMap, counters);

            MergePackageHelpers.RemapRelAttributes(clonedDrawing.Root!, drawingRidMap, R);
            basePkg.XmlParts[destDrawingPart] = clonedDrawing;
            basePkg.SetOverrideContentType(destDrawingPart, DrawingContentType);
            ridAttr.Value = basePkg.AddRelationship(
                destChartSheetPart,
                RelDrawing,
                TemplatePackage.BuildRelativeTarget("xl/chartsheets", destDrawingPart));
        }

        foreach (XElement picEl in clonedChartSheet.Descendants(S + "picture"))
        {
            XAttribute? ridAttr = picEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcMediaPart = OoxmlPackageValidator.ResolveTargetPath(srcDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcMediaPart)) continue;
            string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, srcMediaPart, "xl/media", prefix, ref counters.MediaCounter);
            ridAttr.Value = basePkg.AddRelationship(destChartSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/chartsheets", destMedia));
        }
    }

    private static void CopyWorksheetDependencies(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        XElement baseWbRoot,
        string srcSheetPart,
        string destSheetPart,
        XDocument clonedWs,
        string prefix,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        Dictionary<int, int> extLinkIndexMap,
        Dictionary<string, (int Id, string Name)> plannedTablesByPart,
        MergeCounters counters,
        HashSet<string> usedTableNames,
        HashSet<string> usedPivotNames,
        Dictionary<string, (int NewCacheId, string DestCacheDefPart)> copiedPivotCaches,
        Dictionary<int, int> srcToDestPivotCacheId,
        Dictionary<string, string> pivotNameMap,
        List<XDocument> copiedSlicerDocs,
        List<XDocument> copiedTimelineDocs)
    {
        Dictionary<string, (string Type, string Target, bool IsExternal)> relById = LoadRelsById(srcPkg, srcSheetPart);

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

        string srcSheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(srcSheetPart));

        foreach (XElement drawingEl in clonedWs.Descendants(S + "drawing"))
        {
            XAttribute? ridAttr = drawingEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcDrawingPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcDrawingPart, out XDocument? srcDrawingDoc)) continue;

            string destDrawingPart = $"xl/drawings/drawing{++counters.MaxDrawingPartNum}.xml";
            var clonedDrawing = new XDocument(srcDrawingDoc);
            Dictionary<string, string> drawingRidMap = CopyDrawingRelationships(
                srcPkg, basePkg, srcDrawingPart, destDrawingPart, prefix, sheetRenameMap, counters);

            MergePackageHelpers.RemapRelAttributes(clonedDrawing.Root!, drawingRidMap, R);
            basePkg.XmlParts[destDrawingPart] = clonedDrawing;
            basePkg.SetOverrideContentType(destDrawingPart, DrawingContentType);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, RelDrawing, $"../drawings/drawing{counters.MaxDrawingPartNum}.xml");
        }

        foreach (XElement picEl in clonedWs.Descendants(S + "picture"))
        {
            XAttribute? ridAttr = picEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcMediaPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcMediaPart)) continue;
            string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, srcMediaPart, "xl/media", prefix, ref counters.MediaCounter);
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
                newTableId = ++counters.MaxTableId;
                string rawName = (string?)clonedTable.Root?.Attribute("name") ?? $"Table{newTableId}";
                uniqueName = AllocateUniqueName(rawName, usedTableNames, "Table");
            }

            int newTableNum = ++counters.MaxTablePartNum;
            string destTablePart = $"xl/tables/table{newTableNum}.xml";

            if (clonedTable.Root is not null)
            {
                clonedTable.Root.SetAttributeValue("id", newTableId.ToString(CultureInfo.InvariantCulture));
                clonedTable.Root.SetAttributeValue("name", uniqueName);
                clonedTable.Root.SetAttributeValue("displayName", uniqueName);
                if (sheetRenameMap.Count > 0 || tableRenameMap.Count > 0 || extLinkIndexMap.Count > 0)
                {
                    foreach (XElement tf in clonedTable.Root.Descendants()
                        .Where(e => e.Name == S + "calculatedColumnFormula" || e.Name == S + "totalsRowFormula"))
                    {
                        if (!string.IsNullOrWhiteSpace(tf.Value))
                            tf.Value = RewriteMergedFormula(tf.Value, sheetRenameMap, tableRenameMap, extLinkIndexMap);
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

                int newCommentNum = ++counters.MaxCommentPartNum;
                string destCommentsPart = $"xl/comments{newCommentNum}.xml";
                basePkg.XmlParts[destCommentsPart] = new XDocument(srcCommentsDoc);
                basePkg.SetOverrideContentType(destCommentsPart, CommentsContentType);
                basePkg.AddRelationship(destSheetPart, RelComments, $"../comments{newCommentNum}.xml");
            }
            else if (string.Equals(info.Type, SpreadsheetCommentsXmlWriter.RelThreadedComments, StringComparison.OrdinalIgnoreCase))
            {
                string srcTcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                if (!srcPkg.XmlParts.TryGetValue(srcTcPart, out XDocument? srcTcDoc)) continue;

                int newTcNum = ++counters.MaxThreadedCommentPartNum;
                string destTcPart = $"xl/threadedComments/threadedComment{newTcNum}.xml";
                basePkg.XmlParts[destTcPart] = new XDocument(srcTcDoc);
                basePkg.SetOverrideContentType(destTcPart, SpreadsheetCommentsXmlWriter.CtThreadedComments);
                basePkg.AddRelationship(destSheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, $"../threadedComments/threadedComment{newTcNum}.xml");
            }
            else if (string.Equals(info.Type, RelPivotTable, StringComparison.OrdinalIgnoreCase) ||
                     info.Type.EndsWith("/pivotTable", StringComparison.OrdinalIgnoreCase))
            {
                string srcPivotPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                CopyPivotTableAndCache(
                    srcPkg, basePkg, baseWbRoot, srcPivotPart, destSheetPart, sheetRenameMap, tableRenameMap,
                    counters, usedPivotNames, copiedPivotCaches, srcToDestPivotCacheId, pivotNameMap);
            }
            else if (string.Equals(info.Type, SpreadsheetAdvancedPartsXmlWriter.RelSingleCellTable, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(info.Type, SpreadsheetAdvancedPartsXmlWriter.RelSortMap, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(info.Type, SpreadsheetAdvancedPartsXmlWriter.RelNamedSheetView, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(info.Type, SpreadsheetExternalDataXmlWriter.RelQueryTable, StringComparison.OrdinalIgnoreCase))
            {
                string srcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
                if (!srcPkg.XmlParts.ContainsKey(srcPart)) continue;
                string destPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcPart, prefix, ref counters.ExtraCounter);
                basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destPart));
            }
        }

        CopyWorksheetSlicersAndTimelines(
            srcPkg, basePkg, srcSheetDir, destSheetPart, clonedWs, relById, counters, copiedSlicerDocs, copiedTimelineDocs);

        foreach (XElement legacyEl in clonedWs.Descendants(S + "legacyDrawing"))
        {
            XAttribute? ridAttr = legacyEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;

            string srcVmlPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            int newVmlNum = ++counters.MaxVmlPartNum;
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
            string destPsPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcPsPart, prefix, ref counters.ExtraCounter);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destPsPart));
        }

        foreach (XElement oleEl in clonedWs.Descendants(S + "oleObject"))
        {
            XAttribute? ridAttr = oleEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;
            string srcOlePart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.BinaryParts.ContainsKey(srcOlePart) && !srcPkg.XmlParts.ContainsKey(srcOlePart)) { ridAttr.Remove(); continue; }
            string destOlePart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, srcOlePart, prefix, ref counters.ExtraCounter);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, info.Type, TemplatePackage.BuildRelativeTarget("xl/worksheets", destOlePart));
        }
    }

    private static void CopyPivotTableAndCache(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        XElement baseWbRoot,
        string srcPivotPart,
        string destSheetPart,
        Dictionary<string, string> sheetRenameMap,
        Dictionary<string, string> tableRenameMap,
        MergeCounters counters,
        HashSet<string> usedPivotNames,
        Dictionary<string, (int NewCacheId, string DestCacheDefPart)> copiedPivotCaches,
        Dictionary<int, int> srcToDestPivotCacheId,
        Dictionary<string, string> pivotNameMap)
    {
        if (!srcPkg.XmlParts.TryGetValue(srcPivotPart, out XDocument? srcPivotDoc) || srcPivotDoc.Root is null)
            return;

        Dictionary<string, (string Type, string Target, bool IsExternal)> pivotRels = LoadRelsById(srcPkg, srcPivotPart);
        string srcPivotDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(srcPivotPart));
        string? srcCacheDefPart = null;
        foreach (var rel in pivotRels.Values)
        {
            if (!rel.IsExternal &&
                (string.Equals(rel.Type, RelPivotCacheDef, StringComparison.OrdinalIgnoreCase) ||
                 rel.Type.EndsWith("/pivotCacheDefinition", StringComparison.OrdinalIgnoreCase)))
            {
                srcCacheDefPart = OoxmlPackageValidator.ResolveTargetPath(srcPivotDir, rel.Target);
                break;
            }
        }

        if (string.IsNullOrEmpty(srcCacheDefPart) || !srcPkg.XmlParts.TryGetValue(srcCacheDefPart, out XDocument? srcCacheDoc) || srcCacheDoc.Root is null)
            return;

        int oldCacheId = int.TryParse((string?)srcPivotDoc.Root.Attribute("cacheId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCid)
            ? parsedCid
            : 0;

        if (!copiedPivotCaches.TryGetValue(srcCacheDefPart, out (int NewCacheId, string DestCacheDefPart) cacheInfo))
        {
            int newCacheNum = ++counters.MaxPivotCachePartNum;
            int newCacheId = ++counters.MaxPivotCacheId;
            string destCacheDefPart = $"xl/pivotCache/pivotCacheDefinition{newCacheNum}.xml";
            var clonedCacheDef = new XDocument(srcCacheDoc);

            if ((sheetRenameMap.Count > 0 || tableRenameMap.Count > 0) && clonedCacheDef.Root is not null)
            {
                foreach (XElement wsSrc in clonedCacheDef.Root.Descendants().Where(e => e.Name.LocalName == "worksheetSource"))
                {
                    if (sheetRenameMap.Count > 0 &&
                        (string?)wsSrc.Attribute("sheet") is { Length: > 0 } oldSheet &&
                        sheetRenameMap.TryGetValue(oldSheet, out string? renamedSheet))
                    {
                        wsSrc.SetAttributeValue("sheet", renamedSheet);
                    }

                    if (tableRenameMap.Count > 0 &&
                        (string?)wsSrc.Attribute("name") is { Length: > 0 } oldTableName &&
                        tableRenameMap.TryGetValue(oldTableName, out string? renamedTable))
                    {
                        wsSrc.SetAttributeValue("name", renamedTable);
                    }
                }
            }

            Dictionary<string, (string Type, string Target, bool IsExternal)> cacheRels = LoadRelsById(srcPkg, srcCacheDefPart);
            string srcCacheDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(TemplatePackage.BuildRelsPath(srcCacheDefPart));
            XAttribute? recRidAttr = clonedCacheDef.Root?.Attribute(R + "id");
            if (recRidAttr is not null && cacheRels.TryGetValue(recRidAttr.Value, out var recRel) && !recRel.IsExternal)
            {
                string srcRecPart = OoxmlPackageValidator.ResolveTargetPath(srcCacheDir, recRel.Target);
                if (srcPkg.XmlParts.TryGetValue(srcRecPart, out XDocument? srcRecDoc))
                {
                    string destRecPart = $"xl/pivotCache/pivotCacheRecords{newCacheNum}.xml";
                    basePkg.XmlParts[destRecPart] = new XDocument(srcRecDoc);
                    basePkg.SetOverrideContentType(destRecPart, PivotCacheRecordsContentType);
                    recRidAttr.Value = basePkg.AddRelationship(
                        destCacheDefPart, RelPivotCacheRecords, $"pivotCacheRecords{newCacheNum}.xml");
                }
                else
                {
                    recRidAttr.Remove();
                }
            }

            basePkg.XmlParts[destCacheDefPart] = clonedCacheDef;
            basePkg.SetOverrideContentType(destCacheDefPart, PivotCacheDefContentType);
            string wbCacheRid = basePkg.AddRelationship(
                MainPartPath, RelPivotCacheDef, $"pivotCache/pivotCacheDefinition{newCacheNum}.xml");

            XElement? pivotCachesEl = baseWbRoot.Element(S + "pivotCaches");
            if (pivotCachesEl is null)
            {
                pivotCachesEl = new XElement(S + "pivotCaches");
                TemplateXmlHelpers.InsertElementInSchemaOrder(baseWbRoot, pivotCachesEl, WorkbookChildOrder);
            }
            pivotCachesEl.Add(new XElement(S + "pivotCache",
                new XAttribute("cacheId", newCacheId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(R + "id", wbCacheRid)));

            cacheInfo = (newCacheId, destCacheDefPart);
            copiedPivotCaches[srcCacheDefPart] = cacheInfo;
            if (oldCacheId > 0) srcToDestPivotCacheId[oldCacheId] = newCacheId;
        }
        else if (oldCacheId > 0)
        {
            srcToDestPivotCacheId[oldCacheId] = cacheInfo.NewCacheId;
        }

        int newPivotNum = ++counters.MaxPivotTablePartNum;
        string destPivotPart = $"xl/pivotTables/pivotTable{newPivotNum}.xml";
        var clonedPivot = new XDocument(srcPivotDoc);
        if (clonedPivot.Root is not null)
        {
            clonedPivot.Root.SetAttributeValue("cacheId", cacheInfo.NewCacheId.ToString(CultureInfo.InvariantCulture));
            string rawPivotName = ((string?)clonedPivot.Root.Attribute("name") ?? $"PivotTable{newPivotNum}").Trim();
            string uniquePivotName = AllocateUniqueName(rawPivotName, usedPivotNames, "PivotTable");
            clonedPivot.Root.SetAttributeValue("name", uniquePivotName);
            if (!string.Equals(rawPivotName, uniquePivotName, StringComparison.OrdinalIgnoreCase))
            {
                pivotNameMap[rawPivotName] = uniquePivotName;
            }
        }

        basePkg.XmlParts[destPivotPart] = clonedPivot;
        basePkg.SetOverrideContentType(destPivotPart, PivotTableContentType);
        basePkg.AddRelationship(
            destPivotPart, RelPivotCacheDef, TemplatePackage.BuildRelativeTarget("xl/pivotTables", cacheInfo.DestCacheDefPart));
        basePkg.AddRelationship(
            destSheetPart, RelPivotTable, $"../pivotTables/pivotTable{newPivotNum}.xml");
    }

    private static void CopyWorksheetSlicersAndTimelines(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcSheetDir,
        string destSheetPart,
        XDocument clonedWs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> relById,
        MergeCounters counters,
        List<XDocument> copiedSlicerDocs,
        List<XDocument> copiedTimelineDocs)
    {
        if (clonedWs.Root is null) return;

        foreach (XElement slicerEl in clonedWs.Root.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X14 + "slicer"))
        {
            XAttribute? ridAttr = slicerEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;
            string srcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc)) continue;

            int num = ++counters.MaxSlicerPartNum;
            string destPart = $"xl/slicers/slicer{num}.xml";
            var cloned = new XDocument(srcDoc);
            basePkg.XmlParts[destPart] = cloned;
            basePkg.SetOverrideContentType(destPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtSlicer);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, SpreadsheetSparklinesAndSlicersXmlWriter.RelSlicer, $"../slicers/slicer{num}.xml");
            copiedSlicerDocs.Add(cloned);
        }

        foreach (XElement tlRefEl in clonedWs.Root.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X15 + "timelineRef"))
        {
            XAttribute? ridAttr = tlRefEl.Attribute(R + "id");
            if (ridAttr is null || !relById.TryGetValue(ridAttr.Value, out var info) || info.IsExternal) continue;
            string srcPart = OoxmlPackageValidator.ResolveTargetPath(srcSheetDir, info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc)) continue;

            int num = ++counters.MaxTimelinePartNum;
            string destPart = $"xl/timelines/timeline{num}.xml";
            var cloned = new XDocument(srcDoc);
            basePkg.XmlParts[destPart] = cloned;
            basePkg.SetOverrideContentType(destPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtTimeline);
            ridAttr.Value = basePkg.AddRelationship(destSheetPart, SpreadsheetSparklinesAndSlicersXmlWriter.RelTimeline, $"../timelines/timeline{num}.xml");
            copiedTimelineDocs.Add(cloned);
        }
    }

    private static void MergeWorkbookSlicerAndTimelineCaches(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        XElement baseWbRoot,
        XElement? srcWbRoot,
        MergeCounters counters,
        HashSet<string> usedSlicerCacheNames,
        HashSet<string> usedTimelineCacheNames,
        Dictionary<int, int> srcToDestPivotCacheId,
        Dictionary<int, int> srcToDestSheetId,
        Dictionary<int, int> srcToDestTableId,
        Dictionary<string, string> pivotNameMap,
        List<XDocument> copiedSlicerDocs,
        List<XDocument> copiedTimelineDocs)
    {
        if (srcWbRoot is null) return;
        Dictionary<string, (string Type, string Target, bool IsExternal)> srcWbRels = LoadRelsById(srcPkg, MainPartPath);
        if (srcWbRels.Count == 0) return;

        var slicerCacheRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var timelineCacheRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement scRef in srcWbRoot.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X14 + "slicerCache"))
        {
            string? oldRid = (string?)scRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(oldRid) || !srcWbRels.TryGetValue(oldRid, out var info) || info.IsExternal) continue;
            string srcPart = OoxmlPackageValidator.ResolveTargetPath("xl", info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc) || srcDoc.Root is null) continue;

            var cloned = new XDocument(srcDoc);
            XElement root = cloned.Root!;
            string rawName = ((string?)root.Attribute("name") ?? $"SlicerCache{counters.MaxSlicerCachePartNum + 1}").Trim();
            string uniqueName = AllocateUniqueName(rawName, usedSlicerCacheNames, "SlicerCache");
            root.SetAttributeValue("name", uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
                slicerCacheRenames[rawName] = uniqueName;

            bool isTableSlicer = root.Descendants().Any(e => e.Name.LocalName == "tableSlicerCache");
            foreach (XElement tsc in root.Descendants().Where(e => e.Name.LocalName == "tableSlicerCache"))
                MergePackageHelpers.RemapIntAttribute(tsc, "tableId", srcToDestTableId);
            foreach (XElement tab in root.Descendants().Where(e => e.Name.LocalName == "tabular"))
                MergePackageHelpers.RemapIntAttribute(tab, "pivotCacheId", srcToDestPivotCacheId);
            foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
            {
                MergePackageHelpers.RemapIntAttribute(pt, "tabId", srcToDestSheetId);
                if ((string?)pt.Attribute("name") is { Length: > 0 } pName && pivotNameMap.TryGetValue(pName, out string? newPName))
                    pt.SetAttributeValue("name", newPName);
            }

            int num = ++counters.MaxSlicerCachePartNum;
            string destPart = $"xl/slicerCaches/slicerCache{num}.xml";
            basePkg.XmlParts[destPart] = cloned;
            basePkg.SetOverrideContentType(destPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtSlicerCache);
            string newWbRid = basePkg.AddRelationship(MainPartPath, SpreadsheetSparklinesAndSlicersXmlWriter.RelSlicerCache, $"slicerCaches/slicerCache{num}.xml");
            AppendWorkbookCacheExtRef(baseWbRoot, newWbRid, isTimeline: false, isTableSlicer);
        }

        foreach (XElement tcRef in srcWbRoot.Descendants(SpreadsheetSparklinesAndSlicersXmlWriter.X15 + "timelineCacheRef"))
        {
            string? oldRid = (string?)tcRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(oldRid) || !srcWbRels.TryGetValue(oldRid, out var info) || info.IsExternal) continue;
            string srcPart = OoxmlPackageValidator.ResolveTargetPath("xl", info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc) || srcDoc.Root is null) continue;

            var cloned = new XDocument(srcDoc);
            XElement root = cloned.Root!;
            string rawName = ((string?)root.Attribute("name") ?? $"NativeTimeline_{counters.MaxTimelineCachePartNum + 1}").Trim();
            string uniqueName = AllocateUniqueName(rawName, usedTimelineCacheNames, "NativeTimeline");
            root.SetAttributeValue("name", uniqueName);
            if (!string.Equals(rawName, uniqueName, StringComparison.OrdinalIgnoreCase))
                timelineCacheRenames[rawName] = uniqueName;

            foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName == "pivotTable"))
            {
                MergePackageHelpers.RemapIntAttribute(pt, "tabId", srcToDestSheetId);
                if ((string?)pt.Attribute("name") is { Length: > 0 } pName && pivotNameMap.TryGetValue(pName, out string? newPName))
                    pt.SetAttributeValue("name", newPName);
            }
            foreach (XElement st in root.Descendants().Where(e => e.Name.LocalName == "state"))
            {
                MergePackageHelpers.RemapIntAttribute(st, "pivotCacheId", srcToDestPivotCacheId);
                MergePackageHelpers.RemapIntAttribute(st, "filterTabId", srcToDestSheetId);
                if ((string?)st.Attribute("filterPivotName") is { Length: > 0 } fp && pivotNameMap.TryGetValue(fp, out string? newFp))
                    st.SetAttributeValue("filterPivotName", newFp);
            }

            int num = ++counters.MaxTimelineCachePartNum;
            string destPart = $"xl/timelineCaches/timelineCache{num}.xml";
            basePkg.XmlParts[destPart] = cloned;
            basePkg.SetOverrideContentType(destPart, SpreadsheetSparklinesAndSlicersXmlWriter.CtTimelineCache);
            string newWbRid = basePkg.AddRelationship(MainPartPath, SpreadsheetSparklinesAndSlicersXmlWriter.RelTimelineCache, $"timelineCaches/timelineCache{num}.xml");
            AppendWorkbookCacheExtRef(baseWbRoot, newWbRid, isTimeline: true, isTableSlicer: false);
        }

        if (slicerCacheRenames.Count > 0)
        {
            foreach (XDocument sDoc in copiedSlicerDocs)
            {
                foreach (XElement sEl in sDoc.Descendants().Where(e => e.Name.LocalName == "slicer"))
                {
                    if ((string?)sEl.Attribute("cache") is { Length: > 0 } cName &&
                        slicerCacheRenames.TryGetValue(cName, out string? mapped))
                        sEl.SetAttributeValue("cache", mapped);
                }
            }
        }

        if (timelineCacheRenames.Count > 0)
        {
            foreach (XDocument tDoc in copiedTimelineDocs)
            {
                foreach (XElement tEl in tDoc.Descendants().Where(e => e.Name.LocalName == "timeline"))
                {
                    if ((string?)tEl.Attribute("cache") is { Length: > 0 } cName &&
                        timelineCacheRenames.TryGetValue(cName, out string? mapped))
                        tEl.SetAttributeValue("cache", mapped);
                }
            }
        }
    }

    private static void AppendWorkbookCacheExtRef(XElement baseWbRoot, string relId, bool isTimeline, bool isTableSlicer)
    {
        XNamespace x14 = SpreadsheetSparklinesAndSlicersXmlWriter.X14;
        XNamespace x15 = SpreadsheetSparklinesAndSlicersXmlWriter.X15;

        XElement? extLst = baseWbRoot.Element(S + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(S + "extLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(baseWbRoot, extLst, WorkbookChildOrder);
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
            if (ext is null)
            {
                ext = new XElement(S + "ext",
                    new XAttribute("uri", uri),
                    new XAttribute(XNamespace.Xmlns + "x15", x15.NamespaceName),
                    new XElement(x15 + "timelineCacheRefs"));
                extLst.Add(ext);
            }
            XElement container = ext.Element(x15 + "timelineCacheRefs") ?? new XElement(x15 + "timelineCacheRefs");
            if (container.Parent is null) ext.Add(container);
            container.Add(new XElement(x15 + "timelineCacheRef", new XAttribute(R + "id", relId)));
        }
        else if (isTableSlicer)
        {
            if (ext is null)
            {
                ext = new XElement(S + "ext",
                    new XAttribute("uri", uri),
                    new XAttribute(XNamespace.Xmlns + "x15", x15.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "x14", x14.NamespaceName),
                    new XElement(x15 + "slicerCaches"));
                extLst.Add(ext);
            }
            XElement container = ext.Element(x15 + "slicerCaches") ?? new XElement(x15 + "slicerCaches");
            if (container.Parent is null) ext.Add(container);
            container.Add(new XElement(x14 + "slicerCache", new XAttribute(R + "id", relId)));
        }
        else
        {
            if (ext is null)
            {
                ext = new XElement(S + "ext",
                    new XAttribute("uri", uri),
                    new XAttribute(XNamespace.Xmlns + "x14", x14.NamespaceName),
                    new XElement(x14 + "slicerCaches"));
                extLst.Add(ext);
            }
            XElement container = ext.Element(x14 + "slicerCaches") ?? new XElement(x14 + "slicerCaches");
            if (container.Parent is null) ext.Add(container);
            container.Add(new XElement(x14 + "slicerCache", new XAttribute(R + "id", relId)));
        }
    }

    private static Dictionary<int, int> MergeExternalLinks(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        XElement baseWbRoot,
        XElement? srcWbRoot,
        MergeCounters counters)
    {
        var indexMap = new Dictionary<int, int>();
        XElement? srcExtRefs = srcWbRoot?.Element(S + "externalReferences");
        if (srcExtRefs is null) return indexMap;

        Dictionary<string, (string Type, string Target, bool IsExternal)> srcWbRels = LoadRelsById(srcPkg, MainPartPath);
        int oldIdx = 0;
        foreach (XElement extRef in srcExtRefs.Elements(S + "externalReference"))
        {
            oldIdx++;
            string? oldRid = (string?)extRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(oldRid) || !srcWbRels.TryGetValue(oldRid, out var info) || info.IsExternal) continue;
            string srcPart = OoxmlPackageValidator.ResolveTargetPath("xl", info.Target);
            if (!srcPkg.XmlParts.TryGetValue(srcPart, out XDocument? srcDoc)) continue;

            int num = ++counters.MaxExternalLinkPartNum;
            string destPart = $"xl/externalLinks/externalLink{num}.xml";
            var cloned = new XDocument(srcDoc);

            Dictionary<string, (string Type, string Target, bool IsExternal)> linkRels = LoadRelsById(srcPkg, srcPart);
            var linkRidMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, (string Type, string Target, bool IsExternal)> kvp in linkRels)
            {
                string newLinkRid = basePkg.AddRelationship(destPart, kvp.Value.Type, kvp.Value.Target, kvp.Value.IsExternal);
                linkRidMap[kvp.Key] = newLinkRid;
            }
            if (cloned.Root is not null && linkRidMap.Count > 0)
            {
                MergePackageHelpers.RemapRelAttributes(cloned.Root, linkRidMap, R);
            }

            basePkg.XmlParts[destPart] = cloned;
            basePkg.SetOverrideContentType(destPart, SpreadsheetExternalDataXmlWriter.CtExternalLink);
            string newWbRid = basePkg.AddRelationship(
                MainPartPath, SpreadsheetExternalDataXmlWriter.RelExternalLink, $"externalLinks/externalLink{num}.xml");

            XElement? baseExtRefs = baseWbRoot.Element(S + "externalReferences");
            if (baseExtRefs is null)
            {
                baseExtRefs = new XElement(S + "externalReferences");
                TemplateXmlHelpers.InsertElementInSchemaOrder(baseWbRoot, baseExtRefs, WorkbookChildOrder);
            }
            baseExtRefs.Add(new XElement(S + "externalReference", new XAttribute(R + "id", newWbRid)));
            int newIdx = baseExtRefs.Elements(S + "externalReference").Count();
            indexMap[oldIdx] = newIdx;
        }

        return indexMap;
    }

    private static Dictionary<string, string> CopyDrawingRelationships(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string srcDrawingPart,
        string destDrawingPart,
        string prefix,
        Dictionary<string, string> sheetRenameMap,
        MergeCounters counters)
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
                string destMedia = MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, resolved, "xl/media", prefix, ref counters.MediaCounter);
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, TemplatePackage.BuildRelativeTarget("xl/drawings", destMedia));
            }
            else if (string.Equals(type, MergePackageHelpers.RelChart, StringComparison.Ordinal))
            {
                string destChart = MergePackageHelpers.CopyChartPart(
                    srcPkg, basePkg, resolved, "xl/charts", prefix, ref counters.ChartCounter, ref counters.ExtraCounter);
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
                string destPart = MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, resolved, prefix, ref counters.ExtraCounter);
                if (sheetRenameMap.Count > 0 &&
                    string.Equals(type, ExtendedChartXmlWriter.ChartExRelType, StringComparison.OrdinalIgnoreCase) &&
                    basePkg.XmlParts.TryGetValue(destPart, out XDocument? cxDoc))
                {
                    foreach (XElement cxf in cxDoc.Descendants(Cx + "f"))
                    {
                        if (!string.IsNullOrWhiteSpace(cxf.Value))
                            cxf.Value = A1FormulaReferenceRewriter.RenameSheets(cxf.Value, sheetRenameMap);
                    }
                }
                ridMap[oldRid] = basePkg.AddRelationship(destDrawingPart, type, TemplatePackage.BuildRelativeTarget("xl/drawings", destPart));
            }
        }

        return ridMap;
    }

    private static Dictionary<string, (string Type, string Target, bool IsExternal)> LoadRelsById(TemplatePackage pkg, string partPath)
    {
        var map = new Dictionary<string, (string Type, string Target, bool IsExternal)>(StringComparer.Ordinal);
        string relsPath = TemplatePackage.BuildRelsPath(partPath);
        if (!pkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc)) return map;

        foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(target))
            {
                map[id] = (type, target, string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase));
            }
        }

        return map;
    }

    private static int FindMaxPivotCacheId(XElement baseWbRoot)
    {
        int max = 0;
        if (baseWbRoot.Element(S + "pivotCaches") is { } pcs)
        {
            foreach (XElement pc in pcs.Elements(S + "pivotCache"))
            {
                if (int.TryParse((string?)pc.Attribute("cacheId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cid) && cid > max)
                    max = cid;
            }
        }
        return max;
    }

    private static HashSet<string> CollectExistingPartRootNames(TemplatePackage basePkg, string prefix, string suffix)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, XDocument> kvp in basePkg.XmlParts)
        {
            if (!kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
                continue;
            string? name = (string?)kvp.Value.Root.Attribute("name");
            if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
        return names;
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

    private static string AllocateUniqueName(string baseName, HashSet<string> usedNames, string fallback)
    {
        string candidate = string.IsNullOrWhiteSpace(baseName) ? fallback : baseName.Trim();
        string unique = candidate;
        int suffix = 2;
        while (!usedNames.Add(unique)) unique = $"{candidate}_{suffix++}";
        return unique;
    }
}
