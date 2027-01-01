using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetRichDataXmlWriter
{
    internal static readonly XNamespace Xlrd = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
    internal static readonly XNamespace Xlrd2 = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata2";
    internal static readonly XNamespace Xlrdwi = "http://schemas.microsoft.com/office/spreadsheetml/2020/richdatawebimage";
    internal static readonly XNamespace Xda = ExcelFormulaXmlCompatibility.DynamicArrayNamespace;

    internal const string RichValueExtUri = "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}";

    internal const string PartRichValue = "xl/richData/rdrichvalue.xml";
    internal const string PartRichValueStructure = "xl/richData/rdrichvaluestructure.xml";
    internal const string PartRichValueTypes = "xl/richData/rdRichValueTypes.xml";
    internal const string PartArray = "xl/richData/rdarray.xml";
    internal const string PartSupportingPropertyBag = "xl/richData/rdsupportingpropertybag.xml";
    internal const string PartSupportingPropertyBagStructure = "xl/richData/rdsupportingpropertybagstructure.xml";
    internal const string PartRichStyles = "xl/richData/richStyles.xml";
    internal const string PartWebImage = "xl/richData/rdRichValueWebImage.xml";

    internal const string CtRichValue = "application/vnd.ms-excel.rdrichvalue+xml";
    internal const string CtRichValueStructure = "application/vnd.ms-excel.rdrichvaluestructure+xml";
    internal const string CtRichValueTypes = "application/vnd.ms-excel.rdrichvaluetypes+xml";
    internal const string CtArray = "application/vnd.ms-excel.rdarray+xml";
    internal const string CtSupportingPropertyBag = "application/vnd.ms-excel.rdsupportingpropertybag+xml";
    internal const string CtSupportingPropertyBagStructure = "application/vnd.ms-excel.rdsupportingpropertybagstructure+xml";
    internal const string CtRichStyles = "application/vnd.ms-excel.richstyles+xml";
    internal const string CtWebImage = "application/vnd.ms-excel.rdrichvaluewebimage+xml";

    internal const string RelRichValue = "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue";
    internal const string RelRichValueStructure = "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure";
    internal const string RelRichValueTypes = "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueTypes";
    internal const string RelArray = "http://schemas.microsoft.com/office/2017/06/relationships/rdArray";
    internal const string RelSupportingPropertyBag = "http://schemas.microsoft.com/office/2017/06/relationships/rdSupportingPropertyBag";
    internal const string RelSupportingPropertyBagStructure = "http://schemas.microsoft.com/office/2017/06/relationships/rdSupportingPropertyBagStructure";
    internal const string RelRichStyles = "http://schemas.microsoft.com/office/2017/06/relationships/richStyles";
    internal const string RelWebImage = "http://schemas.microsoft.com/office/2020/07/relationships/rdRichValueWebImage";
    internal const string RelHyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";

    internal static int EmitRichDataParts(
        ExcelRichDataStoreOptions? store,
        OpcPackageWriter pkg,
        XNamespace s,
        XNamespace r)
    {
        if (store is null || !store.HasAnyData)
        {
            return 0;
        }

        if (store.WebImages.Count > 0 && store.Records.Count > 0 && store.Structures.Count > 0)
        {
            SyncWebImageAltTextToRecords(store);
        }

        if (store.Structures.Count > 0)
        {
            pkg.AddXmlPart(PartRichValueStructure, BuildStructuresXml(store.Structures), CtRichValueStructure);
            pkg.AddRelationship("xl/workbook.xml", RelRichValueStructure, "richData/rdrichvaluestructure.xml");
        }

        if (store.Records.Count > 0)
        {
            pkg.AddXmlPart(PartRichValue, BuildRichValuesXml(store.Records), CtRichValue);
            pkg.AddRelationship("xl/workbook.xml", RelRichValue, "richData/rdrichvalue.xml");
        }

        if (store.Types.Count > 0)
        {
            pkg.AddXmlPart(PartRichValueTypes, BuildRichValueTypesXml(store.Types), CtRichValueTypes);
            pkg.AddRelationship("xl/workbook.xml", RelRichValueTypes, "richData/rdRichValueTypes.xml");
        }

        if (store.Arrays.Count > 0)
        {
            pkg.AddXmlPart(PartArray, BuildArraysXml(store.Arrays), CtArray);
            pkg.AddRelationship("xl/workbook.xml", RelArray, "richData/rdarray.xml");
        }

        if (store.SupportingPropertyBagStructures.Count > 0)
        {
            pkg.AddXmlPart(PartSupportingPropertyBagStructure, BuildSpbStructuresXml(store.SupportingPropertyBagStructures), CtSupportingPropertyBagStructure);
            pkg.AddRelationship("xl/workbook.xml", RelSupportingPropertyBagStructure, "richData/rdsupportingpropertybagstructure.xml");
        }

        if (store.SupportingPropertyBags.Count > 0)
        {
            pkg.AddXmlPart(PartSupportingPropertyBag, BuildSpbDataXml(store.SupportingPropertyBags), CtSupportingPropertyBag);
            pkg.AddRelationship("xl/workbook.xml", RelSupportingPropertyBag, "richData/rdsupportingpropertybag.xml");
        }

        if (store.RichStyleProperties.Count > 0 || store.RichStyles.Count > 0)
        {
            pkg.AddXmlPart(PartRichStyles, BuildRichStylesXml(store.RichStyleProperties, store.RichStyles, s), CtRichStyles);
            pkg.AddRelationship("xl/workbook.xml", RelRichStyles, "richData/richStyles.xml");
        }

        if (store.WebImages.Count > 0)
        {
            XDocument webImgDoc = BuildWebImagesXml(store.WebImages, pkg, r);
            pkg.AddXmlPart(PartWebImage, webImgDoc, CtWebImage);
            pkg.AddRelationship("xl/workbook.xml", RelWebImage, "richData/rdRichValueWebImage.xml");
        }

        return store.Records.Count;
    }

    internal static XDocument BuildStructuresXml(IReadOnlyList<ExcelRichValueStructureDefinition> structures)
    {
        var root = new XElement(Xlrd + "rvStructures",
            new XAttribute(XNamespace.Xmlns + "xlrd", Xlrd.NamespaceName),
            new XAttribute("count", structures.Count.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < structures.Count; i++)
        {
            ExcelRichValueStructureDefinition def = structures[i];
            var sEl = new XElement(Xlrd + "s",
                new XAttribute("t", OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(def.TypeName) ? "_local" : def.TypeName.Trim())));
            for (int k = 0; k < def.Keys.Count; k++)
            {
                ExcelRichValueKeyDefinition key = def.Keys[k];
                sEl.Add(new XElement(Xlrd + "k",
                    new XAttribute("n", OoxmlXmlSecurity.StripInvalidXmlChars(key.Name)),
                    new XAttribute("t", MapKeyType(key.Type))));
            }
            root.Add(sEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildRichValuesXml(IReadOnlyList<ExcelRichValueRecord> records)
    {
        var root = new XElement(Xlrd + "rvData",
            new XAttribute(XNamespace.Xmlns + "xlrd", Xlrd.NamespaceName),
            new XAttribute("count", records.Count.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < records.Count; i++)
        {
            ExcelRichValueRecord rec = records[i];
            var rvEl = new XElement(Xlrd + "rv",
                new XAttribute("s", Math.Max(0, rec.StructureIndex).ToString(CultureInfo.InvariantCulture)));

            // Strict xlrd:rv sequence: optional xlrd:fb before xlrd:v*
            if (rec.FallbackValue is not null)
            {
                rvEl.Add(new XElement(Xlrd + "fb",
                    new XAttribute("t", MapFallbackType(rec.FallbackType)),
                    OoxmlXmlSecurity.StripInvalidXmlChars(rec.FallbackValue)));
            }

            for (int v = 0; v < rec.Values.Count; v++)
            {
                rvEl.Add(new XElement(Xlrd + "v", OoxmlXmlSecurity.StripInvalidXmlChars(rec.Values[v] ?? string.Empty)));
            }

            root.Add(rvEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildRichValueTypesXml(IReadOnlyList<ExcelRichValueTypeDefinition> types)
    {
        var typesEl = new XElement(Xlrd2 + "types");
        for (int i = 0; i < types.Count; i++)
        {
            ExcelRichValueTypeDefinition def = types[i];
            var typeEl = new XElement(Xlrd2 + "type",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(def.Name)));

            if (def.KeyFlags.Count > 0)
            {
                var kfEl = new XElement(Xlrd2 + "keyFlags");
                for (int k = 0; k < def.KeyFlags.Count; k++)
                {
                    ExcelRichValueTypeKeyFlags kf = def.KeyFlags[k];
                    var keyEl = new XElement(Xlrd2 + "key",
                        new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(kf.KeyName)));
                    for (int f = 0; f < kf.Flags.Count; f++)
                    {
                        ExcelRichValueTypeFlag flag = kf.Flags[f];
                        keyEl.Add(new XElement(Xlrd2 + "flag",
                            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(flag.Name)),
                            new XAttribute("value", flag.Value ? "1" : "0")));
                    }
                    kfEl.Add(keyEl);
                }
                typeEl.Add(kfEl);
            }

            typesEl.Add(typeEl);
        }

        var root = new XElement(Xlrd2 + "rvTypesInfo",
            new XAttribute(XNamespace.Xmlns + "xlrd2", Xlrd2.NamespaceName),
            typesEl);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildArraysXml(IReadOnlyList<ExcelRichArrayDefinition> arrays)
    {
        var root = new XElement(Xlrd2 + "arrayData",
            new XAttribute(XNamespace.Xmlns + "xlrd2", Xlrd2.NamespaceName),
            new XAttribute("count", arrays.Count.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < arrays.Count; i++)
        {
            ExcelRichArrayDefinition arr = arrays[i];
            var aEl = new XElement(Xlrd2 + "a",
                new XAttribute("r", Math.Max(1, arr.Rows).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("c", Math.Max(1, arr.Columns).ToString(CultureInfo.InvariantCulture)));
            for (int k = 0; k < arr.Items.Count; k++)
            {
                ExcelRichArrayItem item = arr.Items[k];
                aEl.Add(new XElement(Xlrd2 + "v",
                    new XAttribute("t", MapArrayValueType(item.Type)),
                    OoxmlXmlSecurity.StripInvalidXmlChars(item.Value ?? string.Empty)));
            }
            root.Add(aEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildSpbStructuresXml(IReadOnlyList<ExcelSupportingPropertyBagStructureDefinition> structures)
    {
        var root = new XElement(Xlrd2 + "spbStructures",
            new XAttribute(XNamespace.Xmlns + "xlrd2", Xlrd2.NamespaceName),
            new XAttribute("count", structures.Count.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < structures.Count; i++)
        {
            ExcelSupportingPropertyBagStructureDefinition def = structures[i];
            var sEl = new XElement(Xlrd2 + "s");
            for (int k = 0; k < def.Keys.Count; k++)
            {
                ExcelSupportingPropertyBagKeyDefinition key = def.Keys[k];
                sEl.Add(new XElement(Xlrd2 + "k",
                    new XAttribute("n", OoxmlXmlSecurity.StripInvalidXmlChars(key.Name)),
                    new XAttribute("t", MapSpbValueType(key.Type))));
            }
            root.Add(sEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildSpbDataXml(IReadOnlyList<ExcelSupportingPropertyBagRecord> records)
    {
        var spbData = new XElement(Xlrd2 + "spbData",
            new XAttribute("count", records.Count.ToString(CultureInfo.InvariantCulture)));

        for (int i = 0; i < records.Count; i++)
        {
            ExcelSupportingPropertyBagRecord rec = records[i];
            var spbEl = new XElement(Xlrd2 + "spb",
                new XAttribute("s", Math.Max(0, rec.StructureIndex).ToString(CultureInfo.InvariantCulture)));
            for (int v = 0; v < rec.Values.Count; v++)
            {
                spbEl.Add(new XElement(Xlrd2 + "v", OoxmlXmlSecurity.StripInvalidXmlChars(rec.Values[v] ?? string.Empty)));
            }
            spbData.Add(spbEl);
        }

        var root = new XElement(Xlrd2 + "supportingPropertyBags",
            new XAttribute(XNamespace.Xmlns + "xlrd2", Xlrd2.NamespaceName),
            spbData);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildRichStylesXml(
        IReadOnlyList<ExcelRichStylePropertyDefinition> properties,
        IReadOnlyList<ExcelRichStyleDefinition> styles,
        XNamespace s)
    {
        var root = new XElement(Xlrd2 + "richStyleSheet",
            new XAttribute(XNamespace.Xmlns + "xlrd2", Xlrd2.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));

        var dxfsEl = new XElement(Xlrd2 + "dxfs");
        var styleDxfIds = new int?[styles.Count];
        int dxfCount = 0;
        int nextNumFmtId = 164;

        for (int i = 0; i < styles.Count; i++)
        {
            ExcelRichStyleDefinition st = styles[i];
            bool hasDxf = !string.IsNullOrWhiteSpace(st.NumberFormatCode) ||
                          !string.IsNullOrWhiteSpace(st.FillColorHex) ||
                          !string.IsNullOrWhiteSpace(st.FontColorHex) ||
                          st.Bold;
            if (!hasDxf) continue;

            var dxfEl = new XElement(s + "dxf");
            // Strict CT_Dxf order: font, numFmt, fill
            if (st.Bold || !string.IsNullOrWhiteSpace(st.FontColorHex))
            {
                var fontEl = new XElement(s + "font");
                if (st.Bold) fontEl.Add(new XElement(s + "b"));
                if (!string.IsNullOrWhiteSpace(st.FontColorHex))
                {
                    fontEl.Add(new XElement(s + "color",
                        new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(st.FontColorHex))));
                }
                dxfEl.Add(fontEl);
            }

            if (!string.IsNullOrWhiteSpace(st.NumberFormatCode))
            {
                dxfEl.Add(new XElement(s + "numFmt",
                    new XAttribute("numFmtId", (nextNumFmtId++).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("formatCode", OoxmlXmlSecurity.StripInvalidXmlChars(st.NumberFormatCode))));
            }

            if (!string.IsNullOrWhiteSpace(st.FillColorHex))
            {
                string argb = SpreadsheetCellBuilder.NormalizeArgbHexFast(st.FillColorHex);
                dxfEl.Add(new XElement(s + "fill",
                    new XElement(s + "patternFill",
                        new XAttribute("patternType", "solid"),
                        new XElement(s + "fgColor", new XAttribute("rgb", argb)),
                        new XElement(s + "bgColor", new XAttribute("rgb", argb)))));
            }

            dxfsEl.Add(dxfEl);
            styleDxfIds[i] = dxfCount++;
        }

        if (dxfCount > 0)
        {
            dxfsEl.Add(new XAttribute("count", dxfCount.ToString(CultureInfo.InvariantCulture)));
            root.Add(dxfsEl);
        }

        if (properties.Count > 0)
        {
            var propsEl = new XElement(Xlrd2 + "richProperties");
            for (int i = 0; i < properties.Count; i++)
            {
                propsEl.Add(new XElement(Xlrd2 + "rPr",
                    new XAttribute("n", OoxmlXmlSecurity.StripInvalidXmlChars(properties[i].Name)),
                    new XAttribute("t", MapRichFormatPropertyType(properties[i].Type))));
            }
            root.Add(propsEl);
        }

        if (styles.Count > 0)
        {
            var stylesEl = new XElement(Xlrd2 + "richStyles");
            for (int i = 0; i < styles.Count; i++)
            {
                var rSty = new XElement(Xlrd2 + "rSty");
                if (styleDxfIds[i].HasValue)
                {
                    rSty.Add(new XAttribute("dxfid", styleDxfIds[i]!.Value.ToString(CultureInfo.InvariantCulture)));
                }
                for (int p = 0; p < styles[i].PropertyValues.Count; p++)
                {
                    (int propIdx, string val) = styles[i].PropertyValues[p];
                    rSty.Add(new XElement(Xlrd2 + "rpv",
                        new XAttribute("i", Math.Max(0, propIdx).ToString(CultureInfo.InvariantCulture)),
                        OoxmlXmlSecurity.StripInvalidXmlChars(val ?? string.Empty)));
                }
                stylesEl.Add(rSty);
            }
            root.Add(stylesEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XDocument BuildWebImagesXml(
        List<ExcelRichImageDefinition> webImages,
        OpcPackageWriter pkg,
        XNamespace r)
    {
        var root = new XElement(Xlrdwi + "webImagesSrd",
            new XAttribute(XNamespace.Xmlns + "xlrdwi", Xlrdwi.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName));

        for (int i = 0; i < webImages.Count; i++)
        {
            ExcelRichImageDefinition img = webImages[i];
            string addressUri = NormalizeExternalUri(img.Address, i + 1);
            string addrRid = pkg.AddRelationship(PartWebImage, RelHyperlink, addressUri, isExternal: true);

            var entryEl = new XElement(Xlrdwi + "webImageSrd",
                new XElement(Xlrdwi + "address", new XAttribute(r + "id", addrRid)));

            if (!string.IsNullOrWhiteSpace(img.MoreImagesAddress))
            {
                string moreRid = pkg.AddRelationship(PartWebImage, RelHyperlink, NormalizeExternalUri(img.MoreImagesAddress, i + 1), isExternal: true);
                entryEl.Add(new XElement(Xlrdwi + "moreImagesAddress", new XAttribute(r + "id", moreRid)));
            }

            if (img.ImageBytes is { Length: > 0 } rawImg)
            {
                OoxmlImageInfo imgInfo = OoxmlImageHelper.Inspect(rawImg);
                string dataUri = $"data:{imgInfo.ContentType};base64,{Convert.ToBase64String(rawImg)}";
                string blipRid = pkg.AddRelationship(PartWebImage, RelHyperlink, dataUri, isExternal: true);
                entryEl.Add(new XElement(Xlrdwi + "blip", new XAttribute(r + "id", blipRid)));
            }

            root.Add(entryEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static void SyncWebImageAltTextToRecords(ExcelRichDataStoreOptions store)
    {
        int structCount = store.Structures.Count;
        Span<int> idKeyIndices = structCount <= 32 ? stackalloc int[structCount] : new int[structCount];
        Span<int> textKeyIndices = structCount <= 32 ? stackalloc int[structCount] : new int[structCount];
        bool hasAnyLocalImageStruct = false;

        for (int s = 0; s < structCount; s++)
        {
            idKeyIndices[s] = -1;
            textKeyIndices[s] = -1;
            ExcelRichValueStructureDefinition structDef = store.Structures[s];
            if (!string.Equals(structDef.TypeName, "_localImage", StringComparison.Ordinal))
            {
                continue;
            }

            int idIdx = -1;
            int txtIdx = -1;
            for (int k = 0; k < structDef.Keys.Count; k++)
            {
                string keyName = structDef.Keys[k].Name;
                if (string.Equals(keyName, "_rvRel:LocalImageIdentifier", StringComparison.Ordinal)) idIdx = k;
                else if (string.Equals(keyName, "Text", StringComparison.Ordinal)) txtIdx = k;
            }

            if (idIdx >= 0)
            {
                idKeyIndices[s] = idIdx;
                textKeyIndices[s] = txtIdx;
                hasAnyLocalImageStruct = true;
            }
        }

        if (!hasAnyLocalImageStruct)
        {
            return;
        }

        int webImageCount = store.WebImages.Count;
        for (int recIdx = 0; recIdx < store.Records.Count; recIdx++)
        {
            ExcelRichValueRecord rec = store.Records[recIdx];
            int sIdx = rec.StructureIndex;
            if ((uint)sIdx >= (uint)structCount) continue;

            int idKeyIdx = idKeyIndices[sIdx];
            if (idKeyIdx < 0 || idKeyIdx >= rec.Values.Count) continue;
            if (!int.TryParse(rec.Values[idKeyIdx], NumberStyles.Integer, CultureInfo.InvariantCulture, out int imgIdx)) continue;
            if ((uint)imgIdx >= (uint)webImageCount) continue;

            string? alt = store.WebImages[imgIdx].AltText;
            if (!string.IsNullOrWhiteSpace(alt))
            {
                int textKeyIdx = textKeyIndices[sIdx];
                if (textKeyIdx >= 0 && textKeyIdx < rec.Values.Count)
                {
                    rec.Values[textKeyIdx] = alt;
                }
                rec.FallbackValue = alt;
            }
        }
    }

    /// <summary>
    /// Builds a schema-valid <c>xl/metadata.xml</c> combining Excel 365 dynamic arrays (<c>XLDAPR</c> / <c>cm="1"</c>)
    /// and/or Rich Data value metadata (<c>XLRICHVALUE</c> / <c>xlrd:rvb</c> / <c>vm="1..N"</c>).
    /// </summary>
    internal static XDocument BuildCombinedMetadataXml(bool hasDynamicArray, int richValueRecordCount, XNamespace s)
    {
        if (hasDynamicArray && richValueRecordCount <= 0)
        {
            return ExcelFormulaXmlCompatibility.BuildDynamicArrayMetadataXml();
        }

        var root = new XElement(s + "metadata",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));
        if (hasDynamicArray) root.Add(new XAttribute(XNamespace.Xmlns + "xda", Xda.NamespaceName));
        if (richValueRecordCount > 0) root.Add(new XAttribute(XNamespace.Xmlns + "xlrd", Xlrd.NamespaceName));

        int typeCount = (hasDynamicArray ? 1 : 0) + (richValueRecordCount > 0 ? 1 : 0);
        var metadataTypes = new XElement(s + "metadataTypes",
            new XAttribute("count", typeCount.ToString(CultureInfo.InvariantCulture)));

        if (hasDynamicArray)
        {
            metadataTypes.Add(new XElement(s + "metadataType",
                new XAttribute("name", "XLDAPR"),
                new XAttribute("minSupportedVersion", "120000"),
                new XAttribute("copy", "1"),
                new XAttribute("pasteAll", "1"),
                new XAttribute("pasteValues", "1"),
                new XAttribute("merge", "1"),
                new XAttribute("splitFirst", "1"),
                new XAttribute("rowColShift", "1"),
                new XAttribute("clearFormats", "1"),
                new XAttribute("clearComments", "1"),
                new XAttribute("assign", "1"),
                new XAttribute("coerce", "1"),
                new XAttribute("cellMeta", "1")));
        }

        int richValueTypeIndex1Based = hasDynamicArray ? 2 : 1;
        if (richValueRecordCount > 0)
        {
            metadataTypes.Add(new XElement(s + "metadataType",
                new XAttribute("name", "XLRICHVALUE"),
                new XAttribute("minSupportedVersion", "120000"),
                new XAttribute("copy", "1"),
                new XAttribute("pasteAll", "1"),
                new XAttribute("pasteValues", "1"),
                new XAttribute("merge", "1"),
                new XAttribute("splitFirst", "1"),
                new XAttribute("rowColShift", "1"),
                new XAttribute("clearFormats", "1"),
                new XAttribute("clearComments", "1"),
                new XAttribute("assign", "1"),
                new XAttribute("coerce", "1")));
        }

        root.Add(metadataTypes);

        if (hasDynamicArray)
        {
            root.Add(new XElement(s + "futureMetadata",
                new XAttribute("name", "XLDAPR"),
                new XAttribute("count", "1"),
                new XElement(s + "bk",
                    new XElement(s + "extLst",
                        new XElement(s + "ext",
                            new XAttribute("uri", ExcelFormulaXmlCompatibility.DynamicArrayExtUri),
                            new XElement(Xda + "dynamicArrayProperties",
                                new XAttribute("fDynamic", "1"),
                                new XAttribute("fCollapsed", "0")))))));
        }

        if (richValueRecordCount > 0)
        {
            var rvFuture = new XElement(s + "futureMetadata",
                new XAttribute("name", "XLRICHVALUE"),
                new XAttribute("count", richValueRecordCount.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < richValueRecordCount; i++)
            {
                rvFuture.Add(new XElement(s + "bk",
                    new XElement(s + "extLst",
                        new XElement(s + "ext",
                            new XAttribute("uri", RichValueExtUri),
                            new XElement(Xlrd + "rvb", new XAttribute("i", i.ToString(CultureInfo.InvariantCulture)))))));
            }
            root.Add(rvFuture);
        }

        if (hasDynamicArray)
        {
            root.Add(new XElement(s + "cellMetadata",
                new XAttribute("count", "1"),
                new XElement(s + "bk",
                    new XElement(s + "rc",
                        new XAttribute("t", "1"),
                        new XAttribute("v", "0")))));
        }

        if (richValueRecordCount > 0)
        {
            var valueMetadata = new XElement(s + "valueMetadata",
                new XAttribute("count", richValueRecordCount.ToString(CultureInfo.InvariantCulture)));
            string typeIdxStr = richValueTypeIndex1Based.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < richValueRecordCount; i++)
            {
                valueMetadata.Add(new XElement(s + "bk",
                    new XElement(s + "rc",
                        new XAttribute("t", typeIdxStr),
                        new XAttribute("v", i.ToString(CultureInfo.InvariantCulture)))));
            }
            root.Add(valueMetadata);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static string NormalizeExternalUri(string? raw, int fallbackIndex)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return $"urn:morion:richdata:image:{fallbackIndex.ToString(CultureInfo.InvariantCulture)}";
        }

        string trimmed = OoxmlXmlSecurity.StripInvalidXmlChars(raw.Trim());
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            return trimmed;
        }

        return "urn:morion:richdata:image:" + Uri.EscapeDataString(trimmed);
    }

    internal static string MapKeyType(ExcelRichValueKeyType type) => type switch
    {
        ExcelRichValueKeyType.Double => "d",
        ExcelRichValueKeyType.Int32 => "i",
        ExcelRichValueKeyType.Boolean => "b",
        ExcelRichValueKeyType.Error => "e",
        ExcelRichValueKeyType.RichValueRef => "r",
        ExcelRichValueKeyType.ArrayRef => "a",
        ExcelRichValueKeyType.SupportingPropertyBagRef => "spb",
        _ => "s"
    };

    internal static ExcelRichValueKeyType ParseKeyType(string? raw) => raw switch
    {
        "d" => ExcelRichValueKeyType.Double,
        "i" => ExcelRichValueKeyType.Int32,
        "b" => ExcelRichValueKeyType.Boolean,
        "e" => ExcelRichValueKeyType.Error,
        "r" => ExcelRichValueKeyType.RichValueRef,
        "a" => ExcelRichValueKeyType.ArrayRef,
        "spb" => ExcelRichValueKeyType.SupportingPropertyBagRef,
        _ => ExcelRichValueKeyType.String
    };

    internal static string MapFallbackType(ExcelRichValueFallbackType type) => type switch
    {
        ExcelRichValueFallbackType.Number => "n",
        ExcelRichValueFallbackType.Boolean => "b",
        ExcelRichValueFallbackType.Error => "e",
        _ => "s"
    };

    internal static string MapArrayValueType(ExcelRichArrayValueType type) => type switch
    {
        ExcelRichArrayValueType.Int32 => "i",
        ExcelRichArrayValueType.Boolean => "b",
        ExcelRichArrayValueType.Error => "e",
        ExcelRichArrayValueType.String => "s",
        ExcelRichArrayValueType.RichValueRef => "r",
        ExcelRichArrayValueType.ArrayRef => "a",
        _ => "d"
    };

    internal static ExcelRichArrayValueType ParseArrayValueType(string? raw) => raw switch
    {
        "i" => ExcelRichArrayValueType.Int32,
        "b" => ExcelRichArrayValueType.Boolean,
        "e" => ExcelRichArrayValueType.Error,
        "s" => ExcelRichArrayValueType.String,
        "r" => ExcelRichArrayValueType.RichValueRef,
        "a" => ExcelRichArrayValueType.ArrayRef,
        _ => ExcelRichArrayValueType.Double
    };

    internal static string MapSpbValueType(ExcelSupportingPropertyBagValueType type) => type switch
    {
        ExcelSupportingPropertyBagValueType.Double => "d",
        ExcelSupportingPropertyBagValueType.Int32 => "i",
        ExcelSupportingPropertyBagValueType.Boolean => "b",
        ExcelSupportingPropertyBagValueType.SupportingPropertyBagRef => "spb",
        ExcelSupportingPropertyBagValueType.SupportingPropertyBagArrayRef => "spba",
        _ => "s"
    };

    internal static ExcelSupportingPropertyBagValueType ParseSpbValueType(string? raw) => raw switch
    {
        "d" => ExcelSupportingPropertyBagValueType.Double,
        "i" => ExcelSupportingPropertyBagValueType.Int32,
        "b" => ExcelSupportingPropertyBagValueType.Boolean,
        "spb" => ExcelSupportingPropertyBagValueType.SupportingPropertyBagRef,
        "spba" => ExcelSupportingPropertyBagValueType.SupportingPropertyBagArrayRef,
        _ => ExcelSupportingPropertyBagValueType.String
    };

    internal static string MapRichFormatPropertyType(ExcelRichStylePropertyType type) => type switch
    {
        ExcelRichStylePropertyType.Boolean => "b",
        ExcelRichStylePropertyType.Number => "n",
        ExcelRichStylePropertyType.Int32 => "i",
        _ => "s"
    };

    internal static ExcelRichStylePropertyType ParseRichFormatPropertyType(string? raw) => raw switch
    {
        "b" => ExcelRichStylePropertyType.Boolean,
        "n" => ExcelRichStylePropertyType.Number,
        "i" => ExcelRichStylePropertyType.Int32,
        _ => ExcelRichStylePropertyType.String
    };
}
