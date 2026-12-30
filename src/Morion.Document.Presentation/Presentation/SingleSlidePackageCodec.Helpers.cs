using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

public static partial class SingleSlidePackageCodec
{
    internal static bool TryReadSldxSlideSize(XElement? slideRoot, out long cx, out long cy, out string? type)
    {
        cx = 0;
        cy = 0;
        type = null;
        if (slideRoot is null) return false;

        XElement? ext = slideRoot.Element(P + "extLst")?.Elements(P + "ext")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), SldxSlideSizeExtUri, StringComparison.OrdinalIgnoreCase));
        XElement? sldSz = ext?.Element(SldxExtNs + "sldSz");
        if (sldSz is null) return false;

        if (!long.TryParse((string?)sldSz.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cx) || cx <= 0 ||
            !long.TryParse((string?)sldSz.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cy) || cy <= 0)
        {
            return false;
        }

        type = (string?)sldSz.Attribute("type");
        return true;
    }

    private static void EmbedSlideSizeExtension(XElement? slideRoot, XElement? presSldSz)
    {
        if (slideRoot is null || presSldSz is null) return;
        string? cx = (string?)presSldSz.Attribute("cx");
        string? cy = (string?)presSldSz.Attribute("cy");
        if (string.IsNullOrWhiteSpace(cx) || string.IsNullOrWhiteSpace(cy)) return;

        StripSlideSizeExtension(slideRoot);

        XElement? extLst = slideRoot.Element(P + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(P + "extLst");
            slideRoot.Add(extLst);
        }

        var sizeElem = new XElement(SldxExtNs + "sldSz",
            new XAttribute(XNamespace.Xmlns + "m", SldxExtNs.NamespaceName),
            new XAttribute("cx", cx),
            new XAttribute("cy", cy));
        string? sizeType = (string?)presSldSz.Attribute("type");
        if (!string.IsNullOrWhiteSpace(sizeType))
            sizeElem.Add(new XAttribute("type", sizeType));

        extLst.Add(new XElement(P + "ext",
            new XAttribute("uri", SldxSlideSizeExtUri),
            sizeElem));
    }

    private static void StripSlideSizeExtension(XElement? slideRoot)
    {
        XElement? extLst = slideRoot?.Element(P + "extLst");
        if (extLst is null) return;

        foreach (XElement ext in extLst.Elements(P + "ext")
            .Where(e => string.Equals((string?)e.Attribute("uri"), SldxSlideSizeExtUri, StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            ext.Remove();
        }

        if (!extLst.HasElements)
        {
            extLst.Remove();
        }
    }

    private static void RestoreSldxMasterLayoutAndTheme(TemplatePackage sldxPkg, string srcSlidePart, TemplatePackage deckPkg)
    {
        string? sldxLayoutPart = FindRelTarget(sldxPkg, srcSlidePart, "Type", RelSlideLayout, StringComparison.Ordinal)
            ?? sldxPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        string? sldxMasterPart = (sldxLayoutPart is not null ? FindRelTarget(sldxPkg, sldxLayoutPart, "Type", RelSlideMaster, StringComparison.Ordinal) : null)
            ?? sldxPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/slideMasters/slideMaster", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        string? sldxThemePart = (sldxMasterPart is not null ? FindRelTarget(sldxPkg, sldxMasterPart, "Type", RelTheme, StringComparison.Ordinal) : null)
            ?? sldxPkg.XmlParts.Keys.FirstOrDefault(k => k.StartsWith("ppt/theme/theme", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        var copiedPartMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string oldLayout in deckPkg.XmlParts.Keys
            .Where(k => k.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            deckPkg.XmlParts.Remove(oldLayout);
            deckPkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(oldLayout));
            deckPkg.RemoveOverrideContentType(oldLayout);
        }

        const string dstThemePart = "ppt/theme/theme1.xml";
        if (sldxThemePart is not null && sldxPkg.XmlParts.TryGetValue(sldxThemePart, out XDocument? sldxThemeDoc))
        {
            var clonedTheme = new XDocument(sldxThemeDoc);
            deckPkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(dstThemePart));
            CopyPartNonStructuralRelsToTemplatePackage(sldxPkg, deckPkg, sldxThemePart, dstThemePart, clonedTheme, copiedPartMap);
            deckPkg.XmlParts[dstThemePart] = clonedTheme;
            deckPkg.SetOverrideContentType(dstThemePart, CtTheme);
        }

        const string dstLayoutPart = "ppt/slideLayouts/slideLayout1.xml";
        XDocument clonedLayout = sldxLayoutPart is not null && sldxPkg.XmlParts.TryGetValue(sldxLayoutPart, out XDocument? sldxLayoutDoc)
            ? new XDocument(sldxLayoutDoc)
            : PresentationSupportXmlWriter.BuildSlideLayoutXml();
        deckPkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(dstLayoutPart));
        deckPkg.AddRelationship(dstLayoutPart, RelSlideMaster, "../slideMasters/slideMaster1.xml");
        if (sldxLayoutPart is not null)
        {
            CopyPartNonStructuralRelsToTemplatePackage(sldxPkg, deckPkg, sldxLayoutPart, dstLayoutPart, clonedLayout, copiedPartMap);
        }

        deckPkg.XmlParts[dstLayoutPart] = clonedLayout;
        deckPkg.SetOverrideContentType(dstLayoutPart, CtSlideLayout);

        const string dstMasterPart = "ppt/slideMasters/slideMaster1.xml";
        XDocument clonedMaster = sldxMasterPart is not null && sldxPkg.XmlParts.TryGetValue(sldxMasterPart, out XDocument? sldxMasterDoc)
            ? new XDocument(sldxMasterDoc)
            : PresentationSupportXmlWriter.BuildSlideMasterXml("rId1");
        deckPkg.XmlParts.Remove(TemplatePackage.BuildRelsPath(dstMasterPart));
        string masterLayoutRid = deckPkg.AddRelationship(dstMasterPart, RelSlideLayout, "../slideLayouts/slideLayout1.xml");
        deckPkg.AddRelationship(dstMasterPart, RelTheme, "../theme/theme1.xml");
        if (sldxMasterPart is not null)
        {
            CopyPartNonStructuralRelsToTemplatePackage(sldxPkg, deckPkg, sldxMasterPart, dstMasterPart, clonedMaster, copiedPartMap);
        }

        if (clonedMaster.Root is not null)
        {
            XElement? layoutIdLst = clonedMaster.Root.Element(P + "sldLayoutIdLst");
            if (layoutIdLst is null)
            {
                layoutIdLst = new XElement(P + "sldLayoutIdLst");
                TemplateXmlHelpers.InsertElementInSchemaOrder(clonedMaster.Root, layoutIdLst, SlideMasterOrder);
            }

            layoutIdLst.RemoveNodes();
            layoutIdLst.Add(new XElement(P + "sldLayoutId",
                new XAttribute("id", "2147483649"),
                new XAttribute(R + "id", masterLayoutRid)));
        }

        deckPkg.XmlParts[dstMasterPart] = clonedMaster;
        deckPkg.SetOverrideContentType(dstMasterPart, CtSlideMaster);
    }

    private static bool IsPresentationOrOtherSlidePart(string partPath, string currentSlidePart)
    {
        if (string.Equals(partPath, MainPart, StringComparison.OrdinalIgnoreCase)) return true;
        return partPath.StartsWith("ppt/slides/", StringComparison.OrdinalIgnoreCase) &&
               !partPath.StartsWith("ppt/slides/_rels/", StringComparison.OrdinalIgnoreCase) &&
               partPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(partPath, currentSlidePart, StringComparison.OrdinalIgnoreCase);
    }

    internal static void RemapDiagramDataModelExtRelIds(
        TemplatePackage pkg,
        IReadOnlyList<string> diagramDataParts,
        Dictionary<string, string> ridMap)
    {
        if (ridMap.Count == 0 || diagramDataParts.Count == 0)
        {
            return;
        }

        for (int i = 0; i < diagramDataParts.Count; i++)
        {
            if (!pkg.XmlParts.TryGetValue(diagramDataParts[i], out XDocument? dmDoc) || dmDoc.Root is null)
            {
                continue;
            }

            foreach (XElement ext in dmDoc.Root.Descendants().Where(e => e.Name.LocalName == "dataModelExt"))
            {
                string? oldDspRid = (string?)ext.Attribute("relId");
                if (!string.IsNullOrEmpty(oldDspRid) && ridMap.TryGetValue(oldDspRid, out string? newDspRid))
                {
                    ext.SetAttributeValue("relId", newDspRid);
                }
            }
        }
    }

    private static bool IsStructuralRelType(string? relType) =>
        string.Equals(relType, RelSlideLayout, StringComparison.Ordinal) ||
        string.Equals(relType, RelSlideMaster, StringComparison.Ordinal) ||
        string.Equals(relType, RelNotesMaster, StringComparison.Ordinal) ||
        string.Equals(relType, RelSlide, StringComparison.Ordinal) ||
        string.Equals(relType, RelTheme, StringComparison.Ordinal);

    private static string CopyArbitraryPartRecursiveToWriter(
        TemplatePackage srcPkg,
        OpcPackageWriter dst,
        string srcPartPath,
        string currentSlidePart,
        Dictionary<string, string> copiedPartMap,
        ref int mediaCounter,
        ref int genericCounter)
    {
        string normSrc = TemplatePackage.NormalizePartPath(srcPartPath);
        if (copiedPartMap.TryGetValue(normSrc, out string? existingDst))
        {
            return existingDst;
        }

        if (OoxmlFormatCatalog.IsMacroPartName(normSrc))
        {
            throw new NotSupportedException($"Macro part '{normSrc}' is not permitted.");
        }

        string ext = Path.GetExtension(normSrc).TrimStart('.').ToLowerInvariant();
        string? overrideCt = srcPkg.GetOverrideContentType(normSrc);
        string? defaultCt = GetSourceDefaultContentType(srcPkg, ext);

        if (srcPkg.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            string dstPath = AllocateWriterPartPath(normSrc, isMedia: normSrc.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase), ref mediaCounter, ref genericCounter);
            copiedPartMap[normSrc] = dstPath;

            if (!string.IsNullOrEmpty(overrideCt))
            {
                dst.AddBinaryPart(dstPath, binBytes);
                dst.AddOverrideContentType(dstPath, overrideCt);
            }
            else
            {
                string binCt = defaultCt ?? GuessFallbackContentType(ext);
                dst.AddBinaryPart(dstPath, binBytes, string.IsNullOrEmpty(ext) ? null : ext, binCt);
            }

            return dstPath;
        }

        if (srcPkg.XmlParts.TryGetValue(normSrc, out XDocument? srcXml))
        {
            string dstPath = AllocateWriterPartPath(normSrc, isMedia: false, ref mediaCounter, ref genericCounter);
            copiedPartMap[normSrc] = dstPath;

            var clonedXml = new XDocument(srcXml);
            dst.AddXmlPart(dstPath, clonedXml, overrideCt);
            if (string.IsNullOrEmpty(overrideCt) && !string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(defaultCt))
            {
                dst.AddDefaultContentType(ext, defaultCt);
            }

            string srcRelsPath = TemplatePackage.BuildRelsPath(normSrc);
            if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? subRels) && subRels.Root is not null)
            {
                string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
                string dstDir = Path.GetDirectoryName(dstPath)?.Replace('\\', '/') ?? string.Empty;
                foreach (XElement rel in subRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
                {
                    string subId = (string?)rel.Attribute("Id") ?? string.Empty;
                    string subType = (string?)rel.Attribute("Type") ?? string.Empty;
                    string subTarget = (string?)rel.Attribute("Target") ?? string.Empty;
                    if (string.IsNullOrEmpty(subId) || string.IsNullOrEmpty(subType) || string.IsNullOrEmpty(subTarget)) continue;

                    if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                    {
                        dst.AddRelationshipWithId(dstPath, subId, subType, subTarget, isExternal: true);
                        continue;
                    }

                    string resolvedSub = OoxmlPackageValidator.ResolveTargetPath(srcDir, subTarget);
                    if (IsPresentationOrOtherSlidePart(resolvedSub, currentSlidePart)) continue;
                    if (string.Equals(resolvedSub, currentSlidePart, StringComparison.OrdinalIgnoreCase))
                    {
                        dst.AddRelationshipWithId(dstPath, subId, subType, TemplatePackage.BuildRelativeTarget(dstDir, "ppt/slides/slide1.xml"));
                        continue;
                    }

                    if (srcPkg.XmlParts.ContainsKey(resolvedSub) || srcPkg.BinaryParts.ContainsKey(resolvedSub))
                    {
                        string dstSub = CopyArbitraryPartRecursiveToWriter(
                            srcPkg, dst, resolvedSub, currentSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
                        dst.AddRelationshipWithId(dstPath, subId, subType, TemplatePackage.BuildRelativeTarget(dstDir, dstSub));
                    }
                }
            }

            return dstPath;
        }

        throw new InvalidDataException($"Referenced part '{normSrc}' was not found in source package.");
    }

    internal static string CopyArbitraryPartRecursiveToTemplatePackage(
        TemplatePackage srcPkg,
        TemplatePackage dstPkg,
        string srcPartPath,
        Dictionary<string, string> copiedPartMap,
        string currentSlidePart = "",
        string? dstSlidePart = null)
    {
        string normSrc = TemplatePackage.NormalizePartPath(srcPartPath);
        if (copiedPartMap.TryGetValue(normSrc, out string? existingDst))
        {
            return existingDst;
        }

        if (OoxmlFormatCatalog.IsMacroPartName(normSrc))
        {
            throw new NotSupportedException($"Macro part '{normSrc}' is not permitted.");
        }

        string ext = Path.GetExtension(normSrc).TrimStart('.').ToLowerInvariant();
        string? overrideCt = srcPkg.GetOverrideContentType(normSrc);
        string? defaultCt = GetSourceDefaultContentType(srcPkg, ext);

        string dstPath = FindAvailableSubPartPath(dstPkg, normSrc);
        copiedPartMap[normSrc] = dstPath;

        if (srcPkg.BinaryParts.TryGetValue(normSrc, out byte[]? binBytes))
        {
            dstPkg.BinaryParts[dstPath] = (byte[])binBytes.Clone();
            if (!string.IsNullOrEmpty(overrideCt))
                dstPkg.SetOverrideContentType(dstPath, overrideCt);
            else if (!string.IsNullOrEmpty(ext))
                dstPkg.EnsureDefaultContentType(ext, defaultCt ?? GuessFallbackContentType(ext));
            return dstPath;
        }

        if (srcPkg.XmlParts.TryGetValue(normSrc, out XDocument? srcXml))
        {
            dstPkg.XmlParts[dstPath] = new XDocument(srcXml);
            if (!string.IsNullOrEmpty(overrideCt))
                dstPkg.SetOverrideContentType(dstPath, overrideCt);
            else if (!string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(defaultCt))
                dstPkg.EnsureDefaultContentType(ext, defaultCt);

            string srcRelsPath = TemplatePackage.BuildRelsPath(normSrc);
            if (srcPkg.XmlParts.TryGetValue(srcRelsPath, out XDocument? subRels) && subRels.Root is not null)
            {
                var dstRels = new XDocument(subRels);
                string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcRelsPath);
                string dstDir = Path.GetDirectoryName(dstPath)?.Replace('\\', '/') ?? string.Empty;
                foreach (XElement rel in dstRels.Root!.Elements().Where(e => e.Name.LocalName == "Relationship").ToList())
                {
                    if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
                    string? subTarget = (string?)rel.Attribute("Target");
                    if (string.IsNullOrEmpty(subTarget)) continue;

                    string resolvedSub = OoxmlPackageValidator.ResolveTargetPath(srcDir, subTarget);
                    if (IsPresentationOrOtherSlidePart(resolvedSub, currentSlidePart))
                    {
                        rel.Remove();
                        continue;
                    }

                    if (!string.IsNullOrEmpty(currentSlidePart) &&
                        string.Equals(resolvedSub, currentSlidePart, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(dstSlidePart))
                        {
                            rel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget(dstDir, dstSlidePart));
                        }
                        else
                        {
                            rel.Remove();
                        }

                        continue;
                    }

                    if (OoxmlFormatCatalog.IsMacroPartName(resolvedSub))
                    {
                        throw new NotSupportedException($"Macro part '{resolvedSub}' is not permitted.");
                    }

                    if (srcPkg.XmlParts.ContainsKey(resolvedSub) || srcPkg.BinaryParts.ContainsKey(resolvedSub))
                    {
                        string dstSub = CopyArbitraryPartRecursiveToTemplatePackage(
                            srcPkg, dstPkg, resolvedSub, copiedPartMap, currentSlidePart, dstSlidePart);
                        rel.SetAttributeValue("Target", TemplatePackage.BuildRelativeTarget(dstDir, dstSub));
                    }
                    else
                    {
                        rel.Remove();
                    }
                }

                if (dstRels.Root.HasElements)
                {
                    dstPkg.XmlParts[TemplatePackage.BuildRelsPath(dstPath)] = dstRels;
                }
            }

            return dstPath;
        }

        throw new InvalidDataException($"Referenced part '{normSrc}' was not found in source package.");
    }

    private static void CopyPartNonStructuralRelsToWriter(
        TemplatePackage srcPkg,
        OpcPackageWriter dst,
        string srcPart,
        string dstPart,
        XDocument dstDoc,
        string currentSlidePart,
        Dictionary<string, string> copiedPartMap,
        ref int mediaCounter,
        ref int genericCounter)
    {
        string relsPath = TemplatePackage.BuildRelsPath(srcPart);
        if (!srcPkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return;
        string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        string dstDir = Path.GetDirectoryName(dstPart)?.Replace('\\', '/') ?? string.Empty;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var unmappedRids = new HashSet<string>(StringComparer.Ordinal);

        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            if (isExt)
            {
                ridMap[id] = dst.AddRelationship(dstPart, type, target, isExternal: true);
            }
            else if (string.Equals(type, RelImage, StringComparison.Ordinal))
            {
                string srcMedia = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                if (srcPkg.BinaryParts.TryGetValue(srcMedia, out byte[]? bytes))
                {
                    string dstMedia = CopyMediaToWriterDedup(dst, bytes, srcMedia, copiedPartMap, ref mediaCounter);
                    ridMap[id] = dst.AddRelationship(dstPart, RelImage, TemplatePackage.BuildRelativeTarget(dstDir, dstMedia));
                }
            }
            else if (!IsStructuralRelType(type))
            {
                string resolved = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                if (!IsPresentationOrOtherSlidePart(resolved, currentSlidePart) &&
                    !OoxmlFormatCatalog.IsMacroPartName(resolved) &&
                    (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved)))
                {
                    string dstSub = CopyArbitraryPartRecursiveToWriter(
                        srcPkg, dst, resolved, currentSlidePart, copiedPartMap, ref mediaCounter, ref genericCounter);
                    ridMap[id] = dst.AddRelationship(dstPart, type, TemplatePackage.BuildRelativeTarget(dstDir, dstSub));
                }
                else
                {
                    unmappedRids.Add(id);
                }
            }
        }

        if (dstDoc.Root is not null)
        {
            foreach (string unmapped in unmappedRids) RemoveHyperlinksByRelId(dstDoc.Root, unmapped);
            if (ridMap.Count > 0) RemapRelIdsSinglePass(dstDoc.Root, ridMap);
        }
    }

    internal static void CopyPartNonStructuralRelsToTemplatePackage(
        TemplatePackage srcPkg,
        TemplatePackage dstPkg,
        string srcPart,
        string dstPart,
        XDocument dstDoc,
        Dictionary<string, string> copiedPartMap,
        string currentSlidePart = "",
        string? dstSlidePart = null)
    {
        string relsPath = TemplatePackage.BuildRelsPath(srcPart);
        if (!srcPkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return;
        string srcDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        string dstDir = Path.GetDirectoryName(dstPart)?.Replace('\\', '/') ?? string.Empty;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var unmappedRids = new HashSet<string>(StringComparer.Ordinal);

        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            if (isExt)
            {
                ridMap[id] = dstPkg.AddRelationship(dstPart, type, target, isExternal: true);
            }
            else if (string.Equals(type, RelImage, StringComparison.Ordinal))
            {
                string srcMedia = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                if (srcPkg.BinaryParts.TryGetValue(srcMedia, out byte[]? bytes))
                {
                    string dstMedia = CopyMediaToTemplatePackageDedup(dstPkg, bytes, srcMedia, copiedPartMap);
                    ridMap[id] = dstPkg.AddRelationship(dstPart, RelImage, TemplatePackage.BuildRelativeTarget(dstDir, dstMedia));
                }
            }
            else if (!IsStructuralRelType(type))
            {
                string resolved = OoxmlPackageValidator.ResolveTargetPath(srcDir, target);
                if (!IsPresentationOrOtherSlidePart(resolved, currentSlidePart) &&
                    !OoxmlFormatCatalog.IsMacroPartName(resolved) &&
                    (srcPkg.XmlParts.ContainsKey(resolved) || srcPkg.BinaryParts.ContainsKey(resolved)))
                {
                    string dstSub = CopyArbitraryPartRecursiveToTemplatePackage(
                        srcPkg, dstPkg, resolved, copiedPartMap, currentSlidePart, dstSlidePart);
                    ridMap[id] = dstPkg.AddRelationship(dstPart, type, TemplatePackage.BuildRelativeTarget(dstDir, dstSub));
                }
                else
                {
                    unmappedRids.Add(id);
                }
            }
        }

        if (dstDoc.Root is not null)
        {
            foreach (string unmapped in unmappedRids) RemoveHyperlinksByRelId(dstDoc.Root, unmapped);
            if (ridMap.Count > 0) RemapRelIdsSinglePass(dstDoc.Root, ridMap);
        }
    }
}
