using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

public static partial class WorkbookMerger
{
    private static (Dictionary<int, int> CmMap, Dictionary<int, int> VmMap) MergeRichDataAndMetadata(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string prefix,
        MergeCounters counters)
    {
        var cmMap = new Dictionary<int, int>();
        var vmMap = new Dictionary<int, int>();

        Dictionary<int, int> rvMap = MergeRichDataParts(srcPkg, basePkg, prefix, counters);

        if (!srcPkg.XmlParts.TryGetValue(ExcelFormulaXmlCompatibility.MetadataPartPath, out XDocument? srcMetaDoc) ||
            srcMetaDoc.Root is null)
        {
            return (cmMap, vmMap);
        }

        XElement srcRoot = srcMetaDoc.Root;
        int srcXldaprTypeIdx = FindMetadataTypeIndex1Based(srcRoot, "XLDAPR");
        int srcRichValTypeIdx = FindMetadataTypeIndex1Based(srcRoot, "XLRICHVALUE");

        if (srcXldaprTypeIdx > 0 &&
            srcRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "cellMetadata") is { } srcCellMeta)
        {
            int cmIdx = 0;
            int? baseDynamicCm = null;
            foreach (XElement bk in srcCellMeta.Elements().Where(e => e.Name.LocalName == "bk"))
            {
                cmIdx++;
                bool referencesXldapr = bk.Elements().Any(rc =>
                    rc.Name.LocalName == "rc" &&
                    int.TryParse((string?)rc.Attribute("t"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) &&
                    t == srcXldaprTypeIdx);
                if (referencesXldapr)
                {
                    baseDynamicCm ??= ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(basePkg);
                    cmMap[cmIdx] = baseDynamicCm.Value;
                }
            }
        }

        if (srcRichValTypeIdx > 0 &&
            srcRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "valueMetadata") is { } srcValMeta)
        {
            var srcFutureToRvIdx = new List<int>();
            XElement? srcRvFuture = srcRoot.Elements().FirstOrDefault(e =>
                e.Name.LocalName == "futureMetadata" &&
                string.Equals((string?)e.Attribute("name"), "XLRICHVALUE", StringComparison.OrdinalIgnoreCase));
            if (srcRvFuture is not null)
            {
                foreach (XElement bk in srcRvFuture.Elements().Where(e => e.Name.LocalName == "bk"))
                {
                    XElement? rvb = bk.Descendants().FirstOrDefault(e => e.Name.LocalName == "rvb");
                    int rvIdx = rvb is not null &&
                                int.TryParse((string?)rvb.Attribute("i"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                        ? parsed
                        : -1;
                    srcFutureToRvIdx.Add(rvIdx);
                }
            }

            int vmIdx = 0;
            foreach (XElement bk in srcValMeta.Elements().Where(e => e.Name.LocalName == "bk"))
            {
                vmIdx++;
                XElement? rc = bk.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "rc" &&
                    int.TryParse((string?)e.Attribute("t"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) &&
                    t == srcRichValTypeIdx);
                if (rc is null) continue;

                if (int.TryParse((string?)rc.Attribute("v"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int futureIdx) &&
                    futureIdx >= 0 && futureIdx < srcFutureToRvIdx.Count)
                {
                    int srcRvIdx = srcFutureToRvIdx[futureIdx];
                    if (srcRvIdx >= 0 && rvMap.TryGetValue(srcRvIdx, out int newRvIdx))
                    {
                        int newVm = ExcelFormulaXmlCompatibility.AppendRichValueMetadataEntry(basePkg, newRvIdx);
                        vmMap[vmIdx] = newVm;
                    }
                }
            }
        }

        return (cmMap, vmMap);
    }

    private static Dictionary<int, int> MergeRichDataParts(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string prefix,
        MergeCounters counters)
    {
        var rvMap = new Dictionary<int, int>();

        int baseRvCount = 0;
        if (basePkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichValue, out XDocument? existingBaseRv) &&
            existingBaseRv.Root is not null)
        {
            baseRvCount = existingBaseRv.Root.Elements().Count(e => e.Name.LocalName == "rv");
        }

        // 1. Structures (rdrichvaluestructure.xml) -> structIndexMap + per-structure key types
        var structMap = new Dictionary<int, int>();
        var srcStructKeyTypes = new List<List<string>>();
        if (srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichValueStructure, out XDocument? srcStructDoc) &&
            srcStructDoc.Root is not null)
        {
            XDocument baseStructDoc = GetOrCreateRichDataXmlPart(
                basePkg,
                SpreadsheetRichDataXmlWriter.PartRichValueStructure,
                SpreadsheetRichDataXmlWriter.CtRichValueStructure,
                SpreadsheetRichDataXmlWriter.RelRichValueStructure,
                "richData/rdrichvaluestructure.xml",
                SpreadsheetRichDataXmlWriter.Xlrd,
                "xlrd",
                "rvStructures");

            var existingKeys = new Dictionary<string, int>(StringComparer.Ordinal);
            int baseCount = 0;
            foreach (XElement existing in baseStructDoc.Root!.Elements().Where(e => e.Name.LocalName == "s"))
                existingKeys.TryAdd(MergePackageHelpers.CanonicalXmlKey(existing), baseCount++);

            int srcIdx = 0;
            foreach (XElement sEl in srcStructDoc.Root.Elements().Where(e => e.Name.LocalName == "s"))
            {
                var keyTypes = sEl.Elements().Where(e => e.Name.LocalName == "k")
                    .Select(k => ((string?)k.Attribute("t") ?? "s").Trim())
                    .ToList();
                srcStructKeyTypes.Add(keyTypes);

                string key = MergePackageHelpers.CanonicalXmlKey(sEl);
                if (existingKeys.TryGetValue(key, out int foundIdx))
                {
                    structMap[srcIdx] = foundIdx;
                }
                else
                {
                    baseStructDoc.Root.Add(new XElement(sEl));
                    existingKeys[key] = baseCount;
                    structMap[srcIdx] = baseCount++;
                }
                srcIdx++;
            }
            baseStructDoc.Root.SetAttributeValue("count", baseCount.ToString(CultureInfo.InvariantCulture));
            basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichValueStructure);
        }

        // 2. Supporting property bag structures & records (merged before rdarray so spbOffset is available)
        var spbStructMap = new Dictionary<int, int>();
        var srcSpbStructKeyTypes = new List<List<string>>();
        if (srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartSupportingPropertyBagStructure, out XDocument? srcSpbStruct) &&
            srcSpbStruct.Root is not null)
        {
            XDocument baseSpbStruct = GetOrCreateRichDataXmlPart(
                basePkg,
                SpreadsheetRichDataXmlWriter.PartSupportingPropertyBagStructure,
                SpreadsheetRichDataXmlWriter.CtSupportingPropertyBagStructure,
                SpreadsheetRichDataXmlWriter.RelSupportingPropertyBagStructure,
                "richData/rdsupportingpropertybagstructure.xml",
                SpreadsheetRichDataXmlWriter.Xlrd2,
                "xlrd2",
                "spbStructures");

            int baseCount = baseSpbStruct.Root!.Elements().Count(e => e.Name.LocalName == "s");
            int srcIdx = 0;
            foreach (XElement sEl in srcSpbStruct.Root.Elements().Where(e => e.Name.LocalName == "s"))
            {
                var keyTypes = sEl.Elements().Where(e => e.Name.LocalName == "k")
                    .Select(k => ((string?)k.Attribute("t") ?? "s").Trim())
                    .ToList();
                srcSpbStructKeyTypes.Add(keyTypes);

                baseSpbStruct.Root.Add(new XElement(sEl));
                spbStructMap[srcIdx++] = baseCount++;
            }
            baseSpbStruct.Root.SetAttributeValue("count", baseCount.ToString(CultureInfo.InvariantCulture));
            basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartSupportingPropertyBagStructure);
        }

        int spbOffset = MergeSupportingPropertyBagsPart(srcPkg, basePkg, spbStructMap, srcSpbStructKeyTypes);

        // 3. Supporting arrays (rdarray.xml) — remap embedded r / a / spb index references
        int arrayOffset = MergeArraysPart(srcPkg, basePkg, baseRvCount, spbOffset);

        // 4. Optional types, web images, and rich styles
        MergeRichValueTypesPart(srcPkg, basePkg);
        MergeWebImagesPart(srcPkg, basePkg, prefix, counters);
        MergeRichStylesPart(srcPkg, basePkg);

        // 5. RichValue records (rdrichvalue.xml)
        if (srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichValue, out XDocument? srcRvDoc) &&
            srcRvDoc.Root is not null)
        {
            XDocument baseRvDoc = GetOrCreateRichDataXmlPart(
                basePkg,
                SpreadsheetRichDataXmlWriter.PartRichValue,
                SpreadsheetRichDataXmlWriter.CtRichValue,
                SpreadsheetRichDataXmlWriter.RelRichValue,
                "richData/rdrichvalue.xml",
                SpreadsheetRichDataXmlWriter.Xlrd,
                "xlrd",
                "rvData");

            baseRvCount = baseRvDoc.Root!.Elements().Count(e => e.Name.LocalName == "rv");
            int srcRvIdx = 0;
            foreach (XElement rvEl in srcRvDoc.Root.Elements().Where(e => e.Name.LocalName == "rv"))
            {
                var cloned = new XElement(rvEl);
                int srcStructIdx = int.TryParse((string?)cloned.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ps) ? ps : -1;
                MergePackageHelpers.RemapIntAttribute(cloned, "s", structMap);

                if (srcStructIdx >= 0 && srcStructIdx < srcStructKeyTypes.Count)
                {
                    List<string> keyTypes = srcStructKeyTypes[srcStructIdx];
                    List<XElement> valEls = cloned.Elements().Where(e => e.Name.LocalName == "v").ToList();
                    int n = Math.Min(keyTypes.Count, valEls.Count);
                    for (int k = 0; k < n; k++)
                    {
                        string kt = keyTypes[k];
                        if (!int.TryParse(valEls[k].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idxVal))
                            continue;
                        if (kt == "a" && arrayOffset > 0)
                            valEls[k].Value = (idxVal + arrayOffset).ToString(CultureInfo.InvariantCulture);
                        else if (kt == "spb" && spbOffset > 0)
                            valEls[k].Value = (idxVal + spbOffset).ToString(CultureInfo.InvariantCulture);
                        else if (kt == "r" && baseRvCount > 0)
                            valEls[k].Value = (idxVal + baseRvCount).ToString(CultureInfo.InvariantCulture);
                    }
                }

                int newRvIdx = baseRvCount + srcRvIdx;
                baseRvDoc.Root.Add(cloned);
                rvMap[srcRvIdx] = newRvIdx;
                srcRvIdx++;
            }

            baseRvDoc.Root.SetAttributeValue("count", (baseRvCount + srcRvIdx).ToString(CultureInfo.InvariantCulture));
            basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichValue);
        }

        return rvMap;
    }

    private static int MergeSupportingPropertyBagsPart(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        Dictionary<int, int> spbStructMap,
        List<List<string>> srcSpbStructKeyTypes)
    {
        if (!srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag, out XDocument? srcSpbDoc) ||
            srcSpbDoc.Root is null)
        {
            return 0;
        }

        XElement? srcSpbDataEl = srcSpbDoc.Root.Name.LocalName == "spbData"
            ? srcSpbDoc.Root
            : srcSpbDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "spbData");
        if (srcSpbDataEl is null)
        {
            return 0;
        }

        XNamespace xlrd2 = SpreadsheetRichDataXmlWriter.Xlrd2;
        XElement baseSpbDataEl;
        if (basePkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag, out XDocument? baseSpbDoc) &&
            baseSpbDoc.Root is not null)
        {
            if (baseSpbDoc.Root.Name.LocalName == "spbData")
            {
                baseSpbDataEl = baseSpbDoc.Root;
            }
            else
            {
                baseSpbDataEl = baseSpbDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "spbData")
                    ?? new XElement(xlrd2 + "spbData", new XAttribute("count", "0"));
                if (baseSpbDataEl.Parent is null)
                {
                    baseSpbDoc.Root.Add(baseSpbDataEl);
                }
            }
        }
        else
        {
            baseSpbDataEl = new XElement(xlrd2 + "spbData", new XAttribute("count", "0"));
            var root = new XElement(xlrd2 + "supportingPropertyBags",
                new XAttribute(XNamespace.Xmlns + "xlrd2", xlrd2.NamespaceName),
                baseSpbDataEl);
            basePkg.XmlParts[SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag] =
                new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
            basePkg.SetOverrideContentType(
                SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag,
                SpreadsheetRichDataXmlWriter.CtSupportingPropertyBag);
            MergePackageHelpers.EnsureRelationship(
                basePkg,
                MainPartPath,
                SpreadsheetRichDataXmlWriter.RelSupportingPropertyBag,
                "richData/rdsupportingpropertybag.xml");
        }

        int spbOffset = baseSpbDataEl.Elements().Count(e => e.Name.LocalName == "spb");
        int total = spbOffset;
        foreach (XElement spbEl in srcSpbDataEl.Elements().Where(e => e.Name.LocalName == "spb"))
        {
            var cloned = new XElement(spbEl);
            int srcStructIdx = int.TryParse((string?)cloned.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ps) ? ps : -1;
            MergePackageHelpers.RemapIntAttribute(cloned, "s", spbStructMap);

            if (spbOffset > 0 && srcStructIdx >= 0 && srcStructIdx < srcSpbStructKeyTypes.Count)
            {
                List<string> keyTypes = srcSpbStructKeyTypes[srcStructIdx];
                List<XElement> valEls = cloned.Elements().Where(e => e.Name.LocalName == "v").ToList();
                int n = Math.Min(keyTypes.Count, valEls.Count);
                for (int k = 0; k < n; k++)
                {
                    if (keyTypes[k] == "spb" &&
                        int.TryParse(valEls[k].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idxVal))
                    {
                        valEls[k].Value = (idxVal + spbOffset).ToString(CultureInfo.InvariantCulture);
                    }
                }
            }

            baseSpbDataEl.Add(cloned);
            total++;
        }

        baseSpbDataEl.SetAttributeValue("count", total.ToString(CultureInfo.InvariantCulture));
        basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag);
        return spbOffset;
    }

    private static int MergeArraysPart(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        int baseRvCount,
        int spbOffset)
    {
        if (!srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartArray, out XDocument? srcDoc) ||
            srcDoc.Root is null)
        {
            return 0;
        }

        XDocument baseDoc = GetOrCreateRichDataXmlPart(
            basePkg,
            SpreadsheetRichDataXmlWriter.PartArray,
            SpreadsheetRichDataXmlWriter.CtArray,
            SpreadsheetRichDataXmlWriter.RelArray,
            "richData/rdarray.xml",
            SpreadsheetRichDataXmlWriter.Xlrd2,
            "xlrd2",
            "arrayData");

        int arrayOffset = baseDoc.Root!.Elements().Count(e => e.Name.LocalName == "a");
        int total = arrayOffset;
        foreach (XElement item in srcDoc.Root.Elements().Where(e => e.Name.LocalName == "a"))
        {
            var cloned = new XElement(item);
            if (baseRvCount > 0 || arrayOffset > 0 || spbOffset > 0)
            {
                foreach (XElement vEl in cloned.Elements().Where(e => e.Name.LocalName == "v"))
                {
                    string t = ((string?)vEl.Attribute("t") ?? string.Empty).Trim();
                    if (!int.TryParse(vEl.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idxVal))
                        continue;

                    if (t == "r" && baseRvCount > 0)
                        vEl.Value = (idxVal + baseRvCount).ToString(CultureInfo.InvariantCulture);
                    else if (t == "a" && arrayOffset > 0)
                        vEl.Value = (idxVal + arrayOffset).ToString(CultureInfo.InvariantCulture);
                    else if (t == "spb" && spbOffset > 0)
                        vEl.Value = (idxVal + spbOffset).ToString(CultureInfo.InvariantCulture);
                }
            }

            baseDoc.Root.Add(cloned);
            total++;
        }

        baseDoc.Root.SetAttributeValue("count", total.ToString(CultureInfo.InvariantCulture));
        basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartArray);
        return arrayOffset;
    }

    private static void MergeRichStylesPart(TemplatePackage srcPkg, TemplatePackage basePkg)
    {
        if (!srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichStyles, out XDocument? srcDoc) ||
            srcDoc.Root is null)
        {
            return;
        }

        if (!basePkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichStyles, out XDocument? baseDoc) ||
            baseDoc.Root is null)
        {
            basePkg.XmlParts[SpreadsheetRichDataXmlWriter.PartRichStyles] = new XDocument(srcDoc);
            basePkg.SetOverrideContentType(SpreadsheetRichDataXmlWriter.PartRichStyles, SpreadsheetRichDataXmlWriter.CtRichStyles);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, SpreadsheetRichDataXmlWriter.RelRichStyles, "richData/richStyles.xml");
            return;
        }

        XNamespace xlrd2 = SpreadsheetRichDataXmlWriter.Xlrd2;
        XElement baseRoot = baseDoc.Root;
        XElement srcRoot = srcDoc.Root;

        // 1. Merge <xlrd2:dxfs>
        int dxfOffset = 0;
        XElement? baseDxfs = baseRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs");
        if (srcRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs") is { } srcDxfs)
        {
            List<XElement> srcDxfItems = srcDxfs.Elements().Where(e => e.Name.LocalName == "dxf").ToList();
            if (srcDxfItems.Count > 0)
            {
                if (baseDxfs is null)
                {
                    baseDxfs = new XElement(xlrd2 + "dxfs", new XAttribute("count", "0"));
                    baseRoot.AddFirst(baseDxfs);
                }

                dxfOffset = baseDxfs.Elements().Count(e => e.Name.LocalName == "dxf");
                int nextNumFmtId = 164;
                foreach (XElement nf in baseDxfs.Descendants().Where(e => e.Name.LocalName == "numFmt"))
                {
                    if (int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int existingNfId) &&
                        existingNfId >= nextNumFmtId)
                    {
                        nextNumFmtId = existingNfId + 1;
                    }
                }

                int totalDxfs = dxfOffset;
                foreach (XElement dxf in srcDxfItems)
                {
                    var clonedDxf = new XElement(dxf);
                    foreach (XElement nf in clonedDxf.Elements().Where(e => e.Name.LocalName == "numFmt"))
                    {
                        if (int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfId) &&
                            nfId >= 164)
                        {
                            nf.SetAttributeValue("numFmtId", (nextNumFmtId++).ToString(CultureInfo.InvariantCulture));
                        }
                    }

                    baseDxfs.Add(clonedDxf);
                    totalDxfs++;
                }

                baseDxfs.SetAttributeValue("count", totalDxfs.ToString(CultureInfo.InvariantCulture));
            }
        }

        // 2. Merge <xlrd2:richProperties>
        var propMap = new Dictionary<int, int>();
        XElement? baseProps = baseRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "richProperties");
        if (srcRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "richProperties") is { } srcProps)
        {
            List<XElement> srcPropItems = srcProps.Elements().Where(e => e.Name.LocalName == "rPr").ToList();
            if (srcPropItems.Count > 0)
            {
                if (baseProps is null)
                {
                    baseProps = new XElement(xlrd2 + "richProperties");
                    if (baseDxfs is not null)
                    {
                        baseDxfs.AddAfterSelf(baseProps);
                    }
                    else if (baseRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "richStyles") is { } existingStyles)
                    {
                        existingStyles.AddBeforeSelf(baseProps);
                    }
                    else
                    {
                        baseRoot.Add(baseProps);
                    }
                }

                var existingPropKeys = new Dictionary<(string Name, string Type), int>();
                int basePropCount = 0;
                foreach (XElement existingPr in baseProps.Elements().Where(e => e.Name.LocalName == "rPr"))
                {
                    var key = (((string?)existingPr.Attribute("n") ?? string.Empty).Trim(), ((string?)existingPr.Attribute("t") ?? string.Empty).Trim());
                    existingPropKeys.TryAdd(key, basePropCount++);
                }

                int srcPropIdx = 0;
                foreach (XElement rPr in srcPropItems)
                {
                    var key = (((string?)rPr.Attribute("n") ?? string.Empty).Trim(), ((string?)rPr.Attribute("t") ?? string.Empty).Trim());
                    if (existingPropKeys.TryGetValue(key, out int foundIdx))
                    {
                        propMap[srcPropIdx] = foundIdx;
                    }
                    else
                    {
                        baseProps.Add(new XElement(rPr));
                        existingPropKeys[key] = basePropCount;
                        propMap[srcPropIdx] = basePropCount++;
                    }
                    srcPropIdx++;
                }

                if (baseProps.Attribute("count") is not null)
                {
                    baseProps.SetAttributeValue("count", basePropCount.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        // 3. Merge <xlrd2:richStyles>
        if (srcRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "richStyles") is { } srcStylesEl)
        {
            List<XElement> srcStyleItems = srcStylesEl.Elements().Where(e => e.Name.LocalName == "rSty").ToList();
            if (srcStyleItems.Count > 0)
            {
                XElement? baseStylesEl = baseRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "richStyles");
                if (baseStylesEl is null)
                {
                    baseStylesEl = new XElement(xlrd2 + "richStyles");
                    baseRoot.Add(baseStylesEl);
                }

                foreach (XElement rSty in srcStyleItems)
                {
                    var clonedStyle = new XElement(rSty);
                    if (dxfOffset > 0 &&
                        clonedStyle.Attribute("dxfid") is { } dxfAttr &&
                        int.TryParse(dxfAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldDxfId))
                    {
                        dxfAttr.Value = (oldDxfId + dxfOffset).ToString(CultureInfo.InvariantCulture);
                    }

                    if (propMap.Count > 0)
                    {
                        foreach (XElement rpv in clonedStyle.Elements().Where(e => e.Name.LocalName == "rpv"))
                        {
                            MergePackageHelpers.RemapIntAttribute(rpv, "i", propMap);
                        }
                    }

                    baseStylesEl.Add(clonedStyle);
                }

                if (baseStylesEl.Attribute("count") is not null)
                {
                    int totalStyles = baseStylesEl.Elements().Count(e => e.Name.LocalName == "rSty");
                    baseStylesEl.SetAttributeValue("count", totalStyles.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichStyles);
    }

    private static void MergeRichValueTypesPart(TemplatePackage srcPkg, TemplatePackage basePkg)
    {
        if (!srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichValueTypes, out XDocument? srcDoc) ||
            srcDoc.Root is null) return;

        if (!basePkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartRichValueTypes, out XDocument? baseDoc) ||
            baseDoc.Root is null)
        {
            basePkg.XmlParts[SpreadsheetRichDataXmlWriter.PartRichValueTypes] = new XDocument(srcDoc);
            basePkg.SetOverrideContentType(SpreadsheetRichDataXmlWriter.PartRichValueTypes, SpreadsheetRichDataXmlWriter.CtRichValueTypes);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, SpreadsheetRichDataXmlWriter.RelRichValueTypes, "richData/rdRichValueTypes.xml");
            return;
        }

        XElement? baseTypes = baseDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "types");
        XElement? srcTypes = srcDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "types");
        if (baseTypes is null || srcTypes is null) return;

        var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement t in baseTypes.Elements().Where(e => e.Name.LocalName == "type"))
        {
            if ((string?)t.Attribute("name") is { Length: > 0 } n) existingNames.Add(n);
        }

        foreach (XElement t in srcTypes.Elements().Where(e => e.Name.LocalName == "type"))
        {
            string? n = (string?)t.Attribute("name");
            if (!string.IsNullOrEmpty(n) && existingNames.Add(n))
                baseTypes.Add(new XElement(t));
        }
        basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichValueTypes);
    }

    private static void MergeWebImagesPart(
        TemplatePackage srcPkg,
        TemplatePackage basePkg,
        string prefix,
        MergeCounters counters)
    {
        if (!srcPkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartWebImage, out XDocument? srcDoc) ||
            srcDoc.Root is null) return;

        if (!basePkg.XmlParts.TryGetValue(SpreadsheetRichDataXmlWriter.PartWebImage, out XDocument? baseDoc) ||
            baseDoc.Root is null)
        {
            var root = new XElement(SpreadsheetRichDataXmlWriter.Xlrdwi + "webImagesSrd",
                new XAttribute(XNamespace.Xmlns + "xlrdwi", SpreadsheetRichDataXmlWriter.Xlrdwi.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
            baseDoc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
            basePkg.XmlParts[SpreadsheetRichDataXmlWriter.PartWebImage] = baseDoc;
            basePkg.SetOverrideContentType(SpreadsheetRichDataXmlWriter.PartWebImage, SpreadsheetRichDataXmlWriter.CtWebImage);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, SpreadsheetRichDataXmlWriter.RelWebImage, "richData/rdRichValueWebImage.xml");
        }

        Dictionary<string, (string Type, string Target, bool IsExternal)> srcRels = LoadRelsById(srcPkg, SpreadsheetRichDataXmlWriter.PartWebImage);
        string srcPartDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(
            TemplatePackage.BuildRelsPath(SpreadsheetRichDataXmlWriter.PartWebImage));
        var copiedInternalTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, (string Type, string Target, bool IsExternal)> kvp in srcRels)
        {
            if (kvp.Value.IsExternal)
            {
                ridMap[kvp.Key] = basePkg.AddRelationship(
                    SpreadsheetRichDataXmlWriter.PartWebImage, kvp.Value.Type, kvp.Value.Target, isExternal: true);
                continue;
            }

            string resolved = OoxmlPackageValidator.ResolveTargetPath(srcPartDir, kvp.Value.Target);
            if (!copiedInternalTargets.TryGetValue(resolved, out string? destPart))
            {
                if (!srcPkg.BinaryParts.ContainsKey(resolved) && !srcPkg.XmlParts.ContainsKey(resolved))
                {
                    continue;
                }

                destPart = resolved.StartsWith("xl/media/", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(kvp.Value.Type, MergePackageHelpers.RelImage, StringComparison.OrdinalIgnoreCase)
                    ? MergePackageHelpers.CopyMediaPart(srcPkg, basePkg, resolved, "xl/media", prefix, ref counters.MediaCounter)
                    : MergePackageHelpers.CopyGenericPart(srcPkg, basePkg, resolved, prefix, ref counters.ExtraCounter);
                copiedInternalTargets[resolved] = destPart;
            }

            string relTarget = TemplatePackage.BuildRelativeTarget("xl/richData", destPart);
            ridMap[kvp.Key] = basePkg.AddRelationship(
                SpreadsheetRichDataXmlWriter.PartWebImage, kvp.Value.Type, relTarget, isExternal: false);
        }

        foreach (XElement img in srcDoc.Root.Elements())
        {
            var cloned = new XElement(img);
            if (ridMap.Count > 0) MergePackageHelpers.RemapRelAttributes(cloned, ridMap, R);
            baseDoc.Root!.Add(cloned);
        }
        basePkg.MarkDirty(SpreadsheetRichDataXmlWriter.PartWebImage);
    }

    private static XDocument GetOrCreateRichDataXmlPart(
        TemplatePackage pkg,
        string partPath,
        string contentType,
        string relType,
        string relTarget,
        XNamespace ns,
        string nsPrefix,
        string rootLocalName)
    {
        if (pkg.XmlParts.TryGetValue(partPath, out XDocument? existing) && existing.Root is not null)
        {
            return existing;
        }

        var root = new XElement(ns + rootLocalName,
            new XAttribute(XNamespace.Xmlns + nsPrefix, ns.NamespaceName),
            new XAttribute("count", "0"));
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        pkg.XmlParts[partPath] = doc;
        pkg.SetOverrideContentType(partPath, contentType);
        MergePackageHelpers.EnsureRelationship(pkg, MainPartPath, relType, relTarget);
        return doc;
    }

    private static int FindMetadataTypeIndex1Based(XElement metaRoot, string typeName)
    {
        XElement? typesEl = metaRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "metadataTypes");
        if (typesEl is null) return 0;

        int idx = 0;
        foreach (XElement mt in typesEl.Elements().Where(e => e.Name.LocalName == "metadataType"))
        {
            idx++;
            if (string.Equals((string?)mt.Attribute("name"), typeName, StringComparison.OrdinalIgnoreCase))
                return idx;
        }
        return 0;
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
