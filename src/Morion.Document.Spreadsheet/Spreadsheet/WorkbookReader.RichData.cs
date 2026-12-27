using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal sealed class WorkbookMetadataReadLookup
{
    public static WorkbookMetadataReadLookup Empty { get; } = new();

    public HashSet<int> DynamicArrayCellMetadataIndices { get; } = new();
    public Dictionary<int, int> ValueMetadataToRichValueIndex { get; } = new();
}

public static partial class WorkbookReader
{
    internal static WorkbookMetadataReadLookup ParseWorkbookMetadataPart(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        if (!entryMap.TryGetValue(ExcelFormulaXmlCompatibility.MetadataPartPath, out ZipArchiveEntry? entry))
        {
            return WorkbookMetadataReadLookup.Empty;
        }

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return WorkbookMetadataReadLookup.Empty;

        var lookup = new WorkbookMetadataReadLookup();

        // Map 1-based metadataType index -> name ("XLDAPR", "XLRICHVALUE", etc.)
        var typeNamesByIndex = new Dictionary<int, string>();
        XElement? metadataTypesEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "metadataTypes");
        if (metadataTypesEl is not null)
        {
            int idx = 1;
            foreach (XElement mt in metadataTypesEl.Elements().Where(e => e.Name.LocalName == "metadataType"))
            {
                string? name = (string?)mt.Attribute("name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    typeNamesByIndex[idx] = name.Trim();
                }
                idx++;
            }
        }

        // Parse futureMetadata blocks for XLRICHVALUE -> list of xlrd:rvb/@i values
        var richValueBlockIndices = new List<int>();
        foreach (XElement fm in root.Elements().Where(e => e.Name.LocalName == "futureMetadata"))
        {
            string? fmName = (string?)fm.Attribute("name");
            if (string.Equals(fmName, "XLRICHVALUE", StringComparison.OrdinalIgnoreCase))
            {
                foreach (XElement bk in fm.Elements().Where(e => e.Name.LocalName == "bk"))
                {
                    XElement? rvb = bk.Descendants().FirstOrDefault(e => e.Name.LocalName == "rvb");
                    int rvIdx = TryParseInt((string?)rvb?.Attribute("i")) ?? richValueBlockIndices.Count;
                    richValueBlockIndices.Add(rvIdx);
                }
            }
        }

        // Parse cellMetadata (1-based cm index)
        XElement? cellMetaEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "cellMetadata");
        if (cellMetaEl is not null)
        {
            int cmIndex = 1;
            foreach (XElement bk in cellMetaEl.Elements().Where(e => e.Name.LocalName == "bk"))
            {
                foreach (XElement rc in bk.Elements().Where(e => e.Name.LocalName == "rc"))
                {
                    int t = TryParseInt((string?)rc.Attribute("t")) ?? 0;
                    if (typeNamesByIndex.TryGetValue(t, out string? tName) &&
                        string.Equals(tName, "XLDAPR", StringComparison.OrdinalIgnoreCase))
                    {
                        lookup.DynamicArrayCellMetadataIndices.Add(cmIndex);
                    }
                }
                cmIndex++;
            }
        }

        // Parse valueMetadata (1-based vm index -> 0-based rich value record index)
        XElement? valMetaEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "valueMetadata");
        if (valMetaEl is not null)
        {
            int vmIndex = 1;
            foreach (XElement bk in valMetaEl.Elements().Where(e => e.Name.LocalName == "bk"))
            {
                foreach (XElement rc in bk.Elements().Where(e => e.Name.LocalName == "rc"))
                {
                    int t = TryParseInt((string?)rc.Attribute("t")) ?? 0;
                    int v = TryParseInt((string?)rc.Attribute("v")) ?? -1;
                    if (typeNamesByIndex.TryGetValue(t, out string? tName) &&
                        string.Equals(tName, "XLRICHVALUE", StringComparison.OrdinalIgnoreCase))
                    {
                        int rvIdx = (uint)v < (uint)richValueBlockIndices.Count
                            ? richValueBlockIndices[v]
                            : Math.Max(0, v);
                        lookup.ValueMetadataToRichValueIndex[vmIndex] = rvIdx;
                    }
                }
                vmIndex++;
            }
        }

        return lookup;
    }

    internal static ExcelRichDataReadInfo? ParseWorkbookRichData(
        Dictionary<string, ZipArchiveEntry> entryMap,
        WorkbookMetadataReadLookup metadataLookup,
        ZipEntryBudget? budget)
    {
        Dictionary<string, (string Type, string TargetPart)> wbRels = ReadInternalRelsMap("xl/workbook.xml", entryMap, budget);

        string? rvPart = FindRelTargetBySuffix(wbRels, "/rdRichValue") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartRichValue);
        string? rvStructPart = FindRelTargetBySuffix(wbRels, "/rdRichValueStructure") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartRichValueStructure);
        string? rvTypesPart = FindRelTargetBySuffix(wbRels, "/rdRichValueTypes") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartRichValueTypes);
        string? rdArrayPart = FindRelTargetBySuffix(wbRels, "/rdArray") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartArray);
        string? spbPart = FindRelTargetBySuffix(wbRels, "/rdSupportingPropertyBag") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartSupportingPropertyBag);
        string? spbStructPart = FindRelTargetBySuffix(wbRels, "/rdSupportingPropertyBagStructure") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartSupportingPropertyBagStructure);
        string? richStylesPart = FindRelTargetBySuffix(wbRels, "/richStyles") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartRichStyles);
        string? webImgPart = FindRelTargetBySuffix(wbRels, "/rdRichValueWebImage") ?? TryFindEntryPath(entryMap, SpreadsheetRichDataXmlWriter.PartWebImage);

        if (rvPart is null && rvStructPart is null && rvTypesPart is null && rdArrayPart is null &&
            spbPart is null && spbStructPart is null && richStylesPart is null && webImgPart is null)
        {
            return null;
        }

        List<ExcelRichValueStructureDefinition> structures = ParseRichValueStructures(rvStructPart, entryMap, budget);
        List<ExcelRichValueRecordReadInfo> records = ParseRichValueRecords(rvPart, structures, entryMap, budget);
        List<ExcelRichValueTypeDefinition> types = ParseRichValueTypes(rvTypesPart, entryMap, budget);
        List<ExcelRichArrayDefinition> arrays = ParseRichArrays(rdArrayPart, entryMap, budget);
        List<ExcelSupportingPropertyBagStructureDefinition> spbStructures = ParseSpbStructures(spbStructPart, entryMap, budget);
        List<ExcelSupportingPropertyBagRecord> spbRecords = ParseSpbRecords(spbPart, entryMap, budget);
        (List<ExcelRichStylePropertyDefinition> styleProps, List<ExcelRichStyleReadInfo> richStyles) =
            ParseRichStyles(richStylesPart, entryMap, budget);
        List<ExcelRichImageReadInfo> webImages = ParseRichWebImages(webImgPart, entryMap, budget);

        return new ExcelRichDataReadInfo
        {
            Structures = structures,
            Records = records,
            Types = types,
            Arrays = arrays,
            SupportingPropertyBagStructures = spbStructures,
            SupportingPropertyBags = spbRecords,
            RichStyleProperties = styleProps,
            RichStyles = richStyles,
            WebImages = webImages,
            ValueMetadataToRichValueIndex = metadataLookup.ValueMetadataToRichValueIndex
        };
    }

    private static List<ExcelRichValueStructureDefinition> ParseRichValueStructures(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelRichValueStructureDefinition>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        if (doc.Root is null) return list;

        foreach (XElement sEl in doc.Root.Elements().Where(e => e.Name.LocalName == "s"))
        {
            var def = new ExcelRichValueStructureDefinition
            {
                TypeName = ((string?)sEl.Attribute("t") ?? string.Empty).Trim()
            };
            foreach (XElement kEl in sEl.Elements().Where(e => e.Name.LocalName == "k"))
            {
                string keyName = ((string?)kEl.Attribute("n") ?? string.Empty).Trim();
                ExcelRichValueKeyType keyType = SpreadsheetRichDataXmlWriter.ParseKeyType((string?)kEl.Attribute("t"));
                def.Keys.Add(new ExcelRichValueKeyDefinition(keyName, keyType));
            }
            list.Add(def);
        }

        return list;
    }

    private static List<ExcelRichValueRecordReadInfo> ParseRichValueRecords(
        string? partPath,
        List<ExcelRichValueStructureDefinition> structures,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelRichValueRecordReadInfo>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        if (doc.Root is null) return list;

        int idx = 0;
        foreach (XElement rvEl in doc.Root.Elements().Where(e => e.Name.LocalName == "rv"))
        {
            int structIdx = TryParseInt((string?)rvEl.Attribute("s")) ?? 0;
            ExcelRichValueStructureDefinition? schema = (uint)structIdx < (uint)structures.Count ? structures[structIdx] : null;
            XElement? fbEl = rvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "fb");

            var values = new List<string>();
            var fieldsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int valPos = 0;
            foreach (XElement vEl in rvEl.Elements().Where(e => e.Name.LocalName == "v"))
            {
                string val = vEl.Value;
                values.Add(val);
                if (schema is not null && valPos < schema.Keys.Count)
                {
                    fieldsByName[schema.Keys[valPos].Name] = val;
                }
                valPos++;
            }

            list.Add(new ExcelRichValueRecordReadInfo
            {
                Index = idx++,
                StructureIndex = structIdx,
                TypeName = schema?.TypeName ?? string.Empty,
                FallbackValue = fbEl?.Value,
                FallbackType = (string?)fbEl?.Attribute("t"),
                Values = values,
                FieldsByName = fieldsByName
            });
        }

        return list;
    }

    private static List<ExcelRichValueTypeDefinition> ParseRichValueTypes(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelRichValueTypeDefinition>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement typeEl in doc.Descendants().Where(e => e.Name.LocalName == "type"))
        {
            var def = new ExcelRichValueTypeDefinition
            {
                Name = ((string?)typeEl.Attribute("name") ?? string.Empty).Trim()
            };
            XElement? kfEl = typeEl.Elements().FirstOrDefault(e => e.Name.LocalName == "keyFlags");
            if (kfEl is not null)
            {
                foreach (XElement keyEl in kfEl.Elements().Where(e => e.Name.LocalName == "key"))
                {
                    string keyName = ((string?)keyEl.Attribute("name") ?? string.Empty).Trim();
                    var flags = new List<ExcelRichValueTypeFlag>();
                    foreach (XElement fEl in keyEl.Elements().Where(e => e.Name.LocalName == "flag"))
                    {
                        flags.Add(new ExcelRichValueTypeFlag(
                            ((string?)fEl.Attribute("name") ?? string.Empty).Trim(),
                            IsXmlTrue((string?)fEl.Attribute("value"))));
                    }
                    def.KeyFlags.Add(new ExcelRichValueTypeKeyFlags(keyName, flags));
                }
            }
            list.Add(def);
        }

        return list;
    }

    private static List<ExcelRichArrayDefinition> ParseRichArrays(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelRichArrayDefinition>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        if (doc.Root is null) return list;

        foreach (XElement aEl in doc.Root.Elements().Where(e => e.Name.LocalName == "a"))
        {
            var arr = new ExcelRichArrayDefinition
            {
                Rows = TryParseInt((string?)aEl.Attribute("r")) ?? 1,
                Columns = TryParseInt((string?)aEl.Attribute("c")) ?? 1
            };
            foreach (XElement vEl in aEl.Elements().Where(e => e.Name.LocalName == "v"))
            {
                arr.Items.Add(new ExcelRichArrayItem(
                    vEl.Value,
                    SpreadsheetRichDataXmlWriter.ParseArrayValueType((string?)vEl.Attribute("t"))));
            }
            list.Add(arr);
        }

        return list;
    }

    private static List<ExcelSupportingPropertyBagStructureDefinition> ParseSpbStructures(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelSupportingPropertyBagStructureDefinition>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        if (doc.Root is null) return list;

        foreach (XElement sEl in doc.Root.Elements().Where(e => e.Name.LocalName == "s"))
        {
            var def = new ExcelSupportingPropertyBagStructureDefinition();
            foreach (XElement kEl in sEl.Elements().Where(e => e.Name.LocalName == "k"))
            {
                def.Keys.Add(new ExcelSupportingPropertyBagKeyDefinition(
                    ((string?)kEl.Attribute("n") ?? string.Empty).Trim(),
                    SpreadsheetRichDataXmlWriter.ParseSpbValueType((string?)kEl.Attribute("t"))));
            }
            list.Add(def);
        }

        return list;
    }

    private static List<ExcelSupportingPropertyBagRecord> ParseSpbRecords(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelSupportingPropertyBagRecord>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement spbEl in doc.Descendants().Where(e => e.Name.LocalName == "spb"))
        {
            var rec = new ExcelSupportingPropertyBagRecord
            {
                StructureIndex = TryParseInt((string?)spbEl.Attribute("s")) ?? 0
            };
            foreach (XElement vEl in spbEl.Elements().Where(e => e.Name.LocalName == "v"))
            {
                rec.Values.Add(vEl.Value);
            }
            list.Add(rec);
        }

        return list;
    }

    private static (List<ExcelRichStylePropertyDefinition> Props, List<ExcelRichStyleReadInfo> Styles) ParseRichStyles(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var props = new List<ExcelRichStylePropertyDefinition>();
        var styles = new List<ExcelRichStyleReadInfo>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return (props, styles);

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return (props, styles);

        var dxfs = new List<(string? NumFmt, string? FillHex, string? FontHex, bool Bold)>();
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs") is { } dxfsEl)
        {
            foreach (XElement dxf in dxfsEl.Elements().Where(e => e.Name.LocalName == "dxf"))
            {
                XElement? fontEl = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "font");
                bool bold = fontEl?.Elements().Any(e => e.Name.LocalName == "b") == true;
                string? fontHex = ExcelStyleLookup.NormalizeOptionalRgbHex(
                    (string?)fontEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "color")?.Attribute("rgb"));
                string? numFmt = (string?)dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "numFmt")?.Attribute("formatCode");
                XElement? pf = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "fill")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "patternFill");
                string? fillHex = ExcelStyleLookup.NormalizeOptionalRgbHex(
                    (string?)pf?.Elements().FirstOrDefault(e => e.Name.LocalName == "fgColor")?.Attribute("rgb"));
                dxfs.Add((numFmt, fillHex, fontHex, bold));
            }
        }

        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "richProperties") is { } propsEl)
        {
            foreach (XElement rPr in propsEl.Elements().Where(e => e.Name.LocalName == "rPr"))
            {
                props.Add(new ExcelRichStylePropertyDefinition(
                    ((string?)rPr.Attribute("n") ?? string.Empty).Trim(),
                    SpreadsheetRichDataXmlWriter.ParseRichFormatPropertyType((string?)rPr.Attribute("t"))));
            }
        }

        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "richStyles") is { } stylesEl)
        {
            foreach (XElement rSty in stylesEl.Elements().Where(e => e.Name.LocalName == "rSty"))
            {
                int? dxfId = TryParseInt((string?)rSty.Attribute("dxfid"));
                (string? numFmt, string? fillHex, string? fontHex, bool bold) =
                    dxfId.HasValue && (uint)dxfId.Value < (uint)dxfs.Count ? dxfs[dxfId.Value] : default;

                var propVals = new List<(int, string)>();
                foreach (XElement rpv in rSty.Elements().Where(e => e.Name.LocalName == "rpv"))
                {
                    int propIdx = TryParseInt((string?)rpv.Attribute("i")) ?? 0;
                    propVals.Add((propIdx, rpv.Value));
                }

                styles.Add(new ExcelRichStyleReadInfo(dxfId, numFmt, fillHex, fontHex, bold, propVals));
            }
        }

        return (props, styles);
    }

    private static List<ExcelRichImageReadInfo> ParseRichWebImages(
        string? partPath,
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var list = new List<ExcelRichImageReadInfo>();
        if (partPath is null || !entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry)) return list;

        var relTargets = new Dictionary<string, (string Target, bool IsExternal)>(StringComparer.Ordinal);
        string relsPath = BuildPartRelsPath(partPath);
        string partDir = GetPartDirectory(partPath);
        if (entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry))
        {
            using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
            XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
            foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = (string?)rel.Attribute("Id");
                string? target = (string?)rel.Attribute("Target");
                bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    relTargets[id] = (isExt ? target : OoxmlPackageValidator.ResolveTargetPath(partDir, target), isExt);
                }
            }
        }

        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement wi in doc.Descendants().Where(e => e.Name.LocalName == "webImageSrd"))
        {
            string? addrRid = GetRelIdAttr(wi.Elements().FirstOrDefault(e => e.Name.LocalName == "address"));
            string? moreRid = GetRelIdAttr(wi.Elements().FirstOrDefault(e => e.Name.LocalName == "moreImagesAddress"));
            string? blipRid = GetRelIdAttr(wi.Elements().FirstOrDefault(e => e.Name.LocalName == "blip"));

            string? addrTarget = addrRid is not null && relTargets.TryGetValue(addrRid, out var aRel) ? aRel.Target : null;
            string? moreTarget = moreRid is not null && relTargets.TryGetValue(moreRid, out var mRel) ? mRel.Target : null;
            string? blipTarget = null;
            byte[]? imgBytes = null;

            if (blipRid is not null && relTargets.TryGetValue(blipRid, out var bRel))
            {
                blipTarget = bRel.Target;
                if (bRel.IsExternal && TryDecodeBase64DataUri(bRel.Target, out byte[]? decoded))
                {
                    imgBytes = decoded;
                }
                else if (!bRel.IsExternal && entryMap.TryGetValue(bRel.Target, out ZipArchiveEntry? imgEntry))
                {
                    using Stream imgStream = OpenBoundedEntryStream(imgEntry, budget);
                    long total = 0;
                    imgBytes = OoxmlXmlSecurity.ReadBoundedBytes(imgStream, ref total, bRel.Target);
                }
            }

            list.Add(new ExcelRichImageReadInfo(addrTarget, moreTarget, blipTarget, imgBytes));
        }

        return list;
    }

    private static bool TryDecodeBase64DataUri(string uri, out byte[]? bytes)
    {
        bytes = null;
        if (!uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        int marker = uri.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return false;
        string b64 = uri[(marker + 8)..];
        try
        {
            bytes = Convert.FromBase64String(b64);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string? FindRelTargetBySuffix(
        Dictionary<string, (string Type, string TargetPart)> rels,
        string suffix)
    {
        foreach ((string type, string targetPart) in rels.Values)
        {
            if (type.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return targetPart;
        }
        return null;
    }

    private static string? TryFindEntryPath(Dictionary<string, ZipArchiveEntry> entryMap, string candidate) =>
        entryMap.ContainsKey(candidate) ? candidate : null;
}
