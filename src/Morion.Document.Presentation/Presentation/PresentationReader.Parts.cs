using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

public static partial class PresentationReader
{
    private static PresentationReadMetadata ReadCoreMetadata(Dictionary<string, XDocument> xmlDocs)
    {
        if (!xmlDocs.TryGetValue("docProps/core.xml", out XDocument? coreDoc) || coreDoc.Root is null)
        {
            return new PresentationReadMetadata(null, null, null, null, null, null, null, null);
        }

        string? Val(string local) => coreDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == local)?.Value;
        DateTime? ParseUtc(string? raw) =>
            !string.IsNullOrWhiteSpace(raw) &&
            DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt)
                ? dt
                : null;

        return new PresentationReadMetadata(
            Val("title"),
            Val("creator"),
            Val("subject"),
            Val("description"),
            Val("keywords"),
            Val("category"),
            ParseUtc(Val("created")),
            ParseUtc(Val("modified")));
    }

    private static Dictionary<string, (string Type, string Target, bool IsExternal)> LoadPartRels(
        Dictionary<string, XDocument> xmlDocs,
        string sourcePart)
    {
        var map = new Dictionary<string, (string, string, bool)>(StringComparer.Ordinal);
        string relsPath = TemplatePackage.BuildRelsPath(sourcePart);
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return map;
        }

        string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;
            bool isExt = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            string resolved = isExt ? target : OoxmlPackageValidator.ResolveTargetPath(dir, target);
            map[id] = (type, resolved, isExt);
        }

        return map;
    }

    private static List<(uint SlideId, string RelId, string PartPath)> ResolveOrderedSlides(
        Dictionary<string, XDocument> xmlDocs,
        XDocument? presDoc,
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels)
    {
        var result = new List<(uint, string, string)>();
        XElement? sldIdLst = presDoc?.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "sldIdLst");
        if (sldIdLst is not null)
        {
            foreach (XElement sldId in sldIdLst.Elements().Where(e => e.Name.LocalName == "sldId"))
            {
                uint id = ParseUInt((string?)sldId.Attribute("id"));
                string? rid = (string?)sldId.Attribute(R + "id")
                    ?? (string?)sldId.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
                if (!string.IsNullOrEmpty(rid) && presRels.TryGetValue(rid, out var rel) && xmlDocs.ContainsKey(rel.Target))
                {
                    result.Add((id, rid, rel.Target));
                }
            }
        }

        if (result.Count > 0) return result;

        uint fallbackId = 256;
        List<string> fallbackSlides = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs);
        if (fallbackSlides.Count == 0 &&
            SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs) is { } sldxPart &&
            xmlDocs.ContainsKey(sldxPart))
        {
            fallbackSlides.Add(sldxPart);
        }

        foreach (string part in fallbackSlides)
        {
            result.Add((fallbackId++, string.Empty, part));
        }

        return result;
    }

    private static List<PresentationReadMaster> ReadMasters(Dictionary<string, XDocument> xmlDocs)
    {
        var list = new List<PresentationReadMaster>();
        foreach (string path in xmlDocs.Keys
            .Where(k => k.StartsWith("ppt/slideMasters/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            Dictionary<string, (string Type, string Target, bool IsExternal)> rels = LoadPartRels(xmlDocs, path);
            string? themePart = rels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationPlaceholderResolver.RelTheme, StringComparison.Ordinal)).Target;
            List<string> layoutParts = rels.Values
                .Where(r => !r.IsExternal && string.Equals(r.Type, PresentationPlaceholderResolver.RelSlideLayout, StringComparison.Ordinal))
                .Select(r => r.Target)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Dictionary<string, string> colors = PresentationSchemeColorHelper.LoadThemeColorMap(
                xmlDocs,
                themePart ?? ResolvePrimaryThemePartPath(xmlDocs),
                path);
            XElement? bg = xmlDocs[path].Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "bg");
            string? bgHex = PresentationSchemeColorHelper.ResolveColorElementHex(
                bg?.Elements().FirstOrDefault(e => e.Name.LocalName == "bgPr")?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill")
                ?? bg?.Elements().FirstOrDefault(e => e.Name.LocalName == "bgRef"),
                colors);

            list.Add(new PresentationReadMaster(path, themePart, layoutParts, bgHex, ReadHeaderFooter(xmlDocs[path].Root)));
        }

        return list;
    }

    private static List<PresentationReadLayout> ReadLayouts(Dictionary<string, XDocument> xmlDocs)
    {
        var list = new List<PresentationReadLayout>();
        foreach (string path in xmlDocs.Keys
            .Where(k => k.StartsWith("ppt/slideLayouts/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            XElement? root = xmlDocs[path].Root;
            string? masterPart = PresentationPlaceholderResolver.ResolveRelatedPart(xmlDocs, path, PresentationPlaceholderResolver.RelSlideMaster);
            string? type = (string?)root?.Attribute("type");
            string? name = (string?)root?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld")?.Attribute("name");
            list.Add(new PresentationReadLayout(path, masterPart, type, name, ReadHeaderFooter(root)));
        }

        return list;
    }

    private static List<PresentationReadSection> ReadSections(XElement presRoot, Dictionary<uint, int> slideNumberById)
    {
        var list = new List<PresentationReadSection>();
        foreach (XElement sec in presRoot.Descendants().Where(e => e.Name.LocalName == "section"))
        {
            string? id = (string?)sec.Attribute("id");
            string name = (string?)sec.Attribute("name") ?? string.Empty;
            var slideNums = new List<int>();
            foreach (XElement sldId in sec.Descendants().Where(e => e.Name.LocalName == "sldId"))
            {
                uint rawId = ParseUInt((string?)sldId.Attribute("id"));
                if (slideNumberById.TryGetValue(rawId, out int num))
                {
                    slideNums.Add(num);
                }
            }

            list.Add(new PresentationReadSection(id, name, slideNums));
        }

        return list;
    }

    private static List<PresentationReadCustomShow> ReadCustomShows(XElement presRoot, Dictionary<string, int> slideNumberByRelId)
    {
        XElement? custShowLst = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "custShowLst");
        if (custShowLst is null) return [];

        var list = new List<PresentationReadCustomShow>();
        foreach (XElement show in custShowLst.Elements().Where(e => e.Name.LocalName == "custShow"))
        {
            int id = int.TryParse((string?)show.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : list.Count;
            string name = (string?)show.Attribute("name") ?? string.Empty;
            var nums = new List<int>();
            foreach (XElement sld in show.Descendants().Where(e => e.Name.LocalName == "sld"))
            {
                string? rid = (string?)sld.Attribute(R + "id")
                    ?? (string?)sld.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
                if (!string.IsNullOrEmpty(rid) && slideNumberByRelId.TryGetValue(rid, out int num))
                {
                    nums.Add(num);
                }
            }

            list.Add(new PresentationReadCustomShow(id, name, nums));
        }

        return list;
    }

    private static PresentationReadShowProperties? ReadShowProperties(Dictionary<string, XDocument> xmlDocs)
    {
        if (!xmlDocs.TryGetValue("ppt/presProps.xml", out XDocument? doc) || doc.Root is null)
        {
            return null;
        }

        XElement? showPr = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "showPr");
        if (showPr is null) return null;

        PresentationShowType showType = showPr.Elements().Any(e => e.Name.LocalName == "kiosk")
            ? PresentationShowType.Kiosk
            : showPr.Elements().Any(e => e.Name.LocalName == "browse")
                ? PresentationShowType.Browse
                : PresentationShowType.Present;

        bool loop = (string?)showPr.Attribute("loop") is "1" or "true";
        bool showNarration = (string?)showPr.Attribute("showNarration") is "1" or "true";
        bool showAnimation = (string?)showPr.Attribute("showAnimation") is not ("0" or "false");
        bool useTimings = (string?)showPr.Attribute("useTimings") is not ("0" or "false");

        int? rangeStart = null;
        int? rangeEnd = null;
        XElement? sldRg = showPr.Elements().FirstOrDefault(e => e.Name.LocalName == "sldRg");
        if (sldRg is not null &&
            int.TryParse((string?)sldRg.Attribute("st"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int st) &&
            int.TryParse((string?)sldRg.Attribute("end"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int en))
        {
            rangeStart = st;
            rangeEnd = en;
        }

        int? customShowId = int.TryParse(
            (string?)showPr.Elements().FirstOrDefault(e => e.Name.LocalName == "custShow")?.Attribute("id"),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int cid) ? cid : null;

        string primaryTheme = ResolvePrimaryThemePartPath(xmlDocs);
        string primaryMaster = ResolvePrimaryMasterPartPath(xmlDocs);
        Dictionary<string, string> schemeColors = PresentationSchemeColorHelper.LoadThemeColorMap(xmlDocs, primaryTheme, primaryMaster);
        string? penColor = PresentationSchemeColorHelper.ResolveColorElementHex(
            showPr.Elements().FirstOrDefault(e => e.Name.LocalName == "penClr"), schemeColors);

        return new PresentationReadShowProperties(showType, loop, showNarration, showAnimation, useTimings, rangeStart, rangeEnd, customShowId, penColor);
    }

    private static PresentationReadBackground ReadBackground(
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        (XElement? bgEl, string? ownerPart) = PresentationPlaceholderResolver.ResolveBackgroundElement(xmlDocs, slidePart);
        if (bgEl is null)
        {
            return new PresentationReadBackground("none", null, null, null, null, null);
        }

        XElement? bgPr = bgEl.Elements().FirstOrDefault(e => e.Name.LocalName == "bgPr");
        if (bgPr is null)
        {
            XElement? bgRef = bgEl.Elements().FirstOrDefault(e => e.Name.LocalName == "bgRef");
            string? hex = PresentationSchemeColorHelper.ResolveColorElementHex(bgRef, schemeColors);
            return new PresentationReadBackground("themeRef", hex, null, null, null, null);
        }

        if (bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill") is { } blipFill)
        {
            string? rid = (string?)blipFill.Elements().FirstOrDefault(e => e.Name.LocalName == "blip")?.Attribute(R + "embed");
            string? imgPart = null;
            if (!string.IsNullOrEmpty(rid) && !string.IsNullOrEmpty(ownerPart))
            {
                Dictionary<string, (string Type, string Target, bool IsExternal)> ownerRels = LoadPartRels(xmlDocs, ownerPart);
                if (ownerRels.TryGetValue(rid, out var rel)) imgPart = rel.Target;
            }

            return new PresentationReadBackground("image", null, null, null, rid, imgPart);
        }

        if (bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill") is { } gradFill)
        {
            List<string?> stops = gradFill.Elements().FirstOrDefault(e => e.Name.LocalName == "gsLst")
                ?.Elements().Where(e => e.Name.LocalName == "gs")
                .Select(gs => PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors))
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList() ?? [];
            double? ang = double.TryParse((string?)gradFill.Elements().FirstOrDefault(e => e.Name.LocalName == "lin")?.Attribute("ang"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double rawAng) && double.IsFinite(rawAng) ? Math.Round(rawAng / 60000.0, 2) : null;
            return new PresentationReadBackground("gradient", stops.FirstOrDefault(), stops.Count >= 2 ? stops[^1] : null, ang, null, null);
        }

        string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(
            bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
        return new PresentationReadBackground(solid is not null ? "solid" : "none", solid, null, null, null, null);
    }

    private static bool TryReadMediaFromPic(
        XElement pic,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        out PresentationReadMedia? media)
    {
        XElement? nvPicPr = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPicPr");
        XElement? nvPr = nvPicPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPr");
        XElement? videoEl = nvPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "videoFile");
        XElement? audioEl = nvPr?.Elements().FirstOrDefault(e => e.Name.LocalName is "audioFile" or "wavAudioFile");
        XElement? p14Media = nvPr?.Descendants().FirstOrDefault(e => e.Name.LocalName == "media");

        if (videoEl is null && audioEl is null && p14Media is null)
        {
            media = null;
            return false;
        }

        string kind = videoEl is not null ? "video" : "audio";
        string name = (string?)nvPicPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name") ?? kind;
        string? rid = (string?)p14Media?.Attribute(R + "embed")
            ?? (string?)audioEl?.Attribute(R + "embed")
            ?? (string?)(videoEl ?? audioEl)?.Attribute(R + "link")
            ?? (string?)p14Media?.Attribute(R + "link");
        string? targetPath = !string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out var rel) ? rel.Target : null;

        ResolvedPlaceholderTransform xfrm = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, pic, allowZeroExtent: true);
        double x = xfrm.Found ? Math.Round(transform.MapX(xfrm.X) / EmusPerInch, 4) : 0.0;
        double y = xfrm.Found ? Math.Round(transform.MapY(xfrm.Y) / EmusPerInch, 4) : 0.0;
        double w = xfrm.Found ? Math.Round(transform.MapW(xfrm.Cx) / EmusPerInch, 4) : 0.0;
        double h = xfrm.Found ? Math.Round(transform.MapH(xfrm.Cy) / EmusPerInch, 4) : 0.0;

        media = new PresentationReadMedia(kind, name, rid, targetPath, x, y, w, h);
        return true;
    }

    private static PresentationReadImage ReadPicture(
        XElement pic,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? cNvPr = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPicPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        uint shapeId = ParseUInt((string?)cNvPr?.Attribute("id"));
        string name = (string?)cNvPr?.Attribute("name") ?? "Picture";
        string? altText = (string?)cNvPr?.Attribute("descr");

        ResolvedPlaceholderTransform xfrm = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, pic, allowZeroExtent: true);
        double x = xfrm.Found ? Math.Round(transform.MapX(xfrm.X) / EmusPerInch, 4) : 0.0;
        double y = xfrm.Found ? Math.Round(transform.MapY(xfrm.Y) / EmusPerInch, 4) : 0.0;
        double w = xfrm.Found ? Math.Round(transform.MapW(xfrm.Cx) / EmusPerInch, 4) : 0.0;
        double h = xfrm.Found ? Math.Round(transform.MapH(xfrm.Cy) / EmusPerInch, 4) : 0.0;

        XElement? blipFill = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill");
        XElement? blip = blipFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "blip");
        string? imgRid = (string?)blip?.Attribute(R + "embed");
        string? imgPart = !string.IsNullOrEmpty(imgRid) && slideRels.TryGetValue(imgRid, out var imgRel) ? imgRel.Target : null;
        string? svgRid = (string?)blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
        string? svgPart = !string.IsNullOrEmpty(svgRid) && slideRels.TryGetValue(svgRid, out var svgRel) ? svgRel.Target : null;

        XElement? srcRect = blipFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "srcRect");
        double? ParseCrop(string attr) =>
            double.TryParse((string?)srcRect?.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
                ? Math.Round(v / 1000.0, 2)
                : null;

        XElement? spPr = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
        string? borderHex = ln is not null && ln.Elements().All(e => e.Name.LocalName != "noFill")
            ? PresentationSchemeColorHelper.ResolveColorElementHex(ln.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors)
            : null;
        double? borderPt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bw) && double.IsFinite(bw) && bw > 0
            ? Math.Round(bw / EmusPerPt, 2)
            : null;
        PresentationReadLocks? picLocks = ReadLocks(pic.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPicPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPicPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "picLocks"));

        return new PresentationReadImage(
            shapeId, name, altText, x, y, w, h, Math.Round(xfrm.RotationDegrees, 2), xfrm.FlipH, xfrm.FlipV,
            imgRid, imgPart, svgRid, svgPart,
            ParseCrop("l"), ParseCrop("t"), ParseCrop("r"), ParseCrop("b"),
            borderHex, borderPt,
            ReadPictureTile(blipFill),
            ReadImageColorTransforms(blip, schemeColors),
            ReadEffects(spPr, schemeColors),
            picLocks,
            ReadLineDetails(ln));
    }

    private static void ReadGraphicFrame(
        XElement frame,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        List<PresentationReadTable> tables,
        List<PresentationReadChart> charts,
        List<PresentationReadSmartArt> smartArts,
        List<PresentationReadExtendedChart> extendedCharts,
        List<PresentationReadOleObject> oleObjects)
    {
        XElement? cNvPr = frame.Elements().FirstOrDefault(e => e.Name.LocalName == "nvGraphicFramePr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        uint shapeId = ParseUInt((string?)cNvPr?.Attribute("id"));
        string name = (string?)cNvPr?.Attribute("name") ?? "GraphicFrame";

        ResolvedPlaceholderTransform xfrm = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, frame, allowZeroExtent: true);
        double x = xfrm.Found ? Math.Round(transform.MapX(xfrm.X) / EmusPerInch, 4) : 0.0;
        double y = xfrm.Found ? Math.Round(transform.MapY(xfrm.Y) / EmusPerInch, 4) : 0.0;
        double w = xfrm.Found ? Math.Round(transform.MapW(xfrm.Cx) / EmusPerInch, 4) : 0.0;
        double h = xfrm.Found ? Math.Round(transform.MapH(xfrm.Cy) / EmusPerInch, 4) : 0.0;

        XElement? tbl = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "tbl");
        if (tbl is not null)
        {
            XElement? tblPr = tbl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblPr");
            string? styleId = tblPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "tableStyleId")?.Value;
            PresentationReadLocks? tblLocks = ReadLocks(frame.Elements().FirstOrDefault(e => e.Name.LocalName == "nvGraphicFramePr")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvGraphicFramePr")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "graphicFrameLocks"));
            bool firstRow = (string?)tblPr?.Attribute("firstRow") is "1" or "true";
            bool lastRow = (string?)tblPr?.Attribute("lastRow") is "1" or "true";
            bool firstCol = (string?)tblPr?.Attribute("firstCol") is "1" or "true";
            bool lastCol = (string?)tblPr?.Attribute("lastCol") is "1" or "true";
            bool bandRow = (string?)tblPr?.Attribute("bandRow") is "1" or "true";
            bool bandCol = (string?)tblPr?.Attribute("bandCol") is "1" or "true";
            List<double> colWidths = tbl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblGrid")
                ?.Elements().Where(e => e.Name.LocalName == "gridCol")
                .Select(gc => Math.Round(ParseDouble((string?)gc.Attribute("w")) / EmusPerInch, 4))
                .ToList() ?? [];

            var rowHeights = new List<double>();
            var rows = new List<IReadOnlyList<PresentationReadTableCell>>();
            int rIdx = 0;
            foreach (XElement tr in tbl.Elements().Where(e => e.Name.LocalName == "tr"))
            {
                rowHeights.Add(Math.Round(ParseDouble((string?)tr.Attribute("h")) / EmusPerInch, 4));
                var cells = new List<PresentationReadTableCell>();
                int cIdx = 0;
                foreach (XElement tc in tr.Elements().Where(e => e.Name.LocalName == "tc"))
                {
                    int gridSpan = int.TryParse((string?)tc.Attribute("gridSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1 ? gs : 1;
                    int rowSpan = int.TryParse((string?)tc.Attribute("rowSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rs) && rs > 1 ? rs : 1;
                    bool hMerge = (string?)tc.Attribute("hMerge") is "1" or "true";
                    bool vMerge = (string?)tc.Attribute("vMerge") is "1" or "true";

                    XElement? tcPr = tc.Elements().FirstOrDefault(e => e.Name.LocalName == "tcPr");
                    string? fill = tcPr?.Elements().Any(e => e.Name.LocalName == "noFill") == true
                        ? null
                        : PresentationSchemeColorHelper.ResolveColorElementHex(tcPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
                    string? vAlign = (string?)tcPr?.Attribute("anchor");
                    string? EdgeColor(string local)
                    {
                        XElement? edge = tcPr?.Elements().FirstOrDefault(e => e.Name.LocalName == local);
                        if (edge is null || edge.Elements().Any(e => e.Name.LocalName == "noFill")) return null;
                        return PresentationSchemeColorHelper.ResolveColorElementHex(edge.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
                    }

                    IReadOnlyList<PresentationReadParagraph> paras = ReadParagraphs(
                        tc.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"),
                        xmlDocs, slidePart, null, slideRels, schemeColors);
                    cells.Add(new PresentationReadTableCell(
                        rIdx, cIdx, gridSpan, rowSpan, hMerge, vMerge, fill, vAlign,
                        EdgeColor("lnL"), EdgeColor("lnR"), EdgeColor("lnT"), EdgeColor("lnB"), paras,
                        EdgeColor("lnTlToBr"), EdgeColor("lnBlToTr")));
                    cIdx++;
                }

                rows.Add(cells);
                rIdx++;
            }

            tables.Add(new PresentationReadTable(shapeId, name, x, y, w, h, styleId, colWidths, rowHeights, rows,
                tblLocks, firstRow, lastRow, firstCol, lastCol, bandRow, bandCol));
            return;
        }

        XElement? relIdsEl = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds");
        if (relIdsEl is not null)
        {
            smartArts.Add(ReadSmartArtElement(relIdsEl, shapeId, name, x, y, w, h, xmlDocs, slideRels));
            return;
        }

        XElement? oleEl = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "oleObj");
        if (oleEl is not null)
        {
            oleObjects.Add(ReadOleObjectElement(oleEl, shapeId, name, x, y, w, h, slideRels));
            return;
        }

        XElement? cxChartEl = frame.Descendants(Cx + "chart").FirstOrDefault();
        if (cxChartEl is not null)
        {
            extendedCharts.Add(ReadExtendedChartElement(cxChartEl, shapeId, name, x, y, w, h, xmlDocs, slideRels));
            return;
        }

        XElement? chartEl = frame.Descendants(C + "chart").FirstOrDefault();
        if (chartEl is not null)
        {
            charts.Add(ReadStandardChartElement(chartEl, shapeId, name, x, y, w, h, xmlDocs, slideRels));
        }
    }

    private static PresentationReadConnector ReadConnector(
        XElement cxnSp,
        GroupEmuTransform transform,
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? nv = cxnSp.Elements().FirstOrDefault(e => e.Name.LocalName == "nvCxnSpPr");
        XElement? cNvPr = nv?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        XElement? cNvCxn = nv?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvCxnSpPr");
        uint shapeId = ParseUInt((string?)cNvPr?.Attribute("id"));
        string name = (string?)cNvPr?.Attribute("name") ?? "Connector";

        XElement? stCxn = cNvCxn?.Elements().FirstOrDefault(e => e.Name.LocalName == "stCxn");
        XElement? endCxn = cNvCxn?.Elements().FirstOrDefault(e => e.Name.LocalName == "endCxn");
        uint? stId = stCxn is not null ? ParseUInt((string?)stCxn.Attribute("id")) : null;
        int? stIdx = int.TryParse((string?)stCxn?.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int si) ? si : null;
        uint? endId = endCxn is not null ? ParseUInt((string?)endCxn.Attribute("id")) : null;
        int? endIdx = int.TryParse((string?)endCxn?.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ei) ? ei : null;

        ResolvedPlaceholderTransform xfrm = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, cxnSp, allowZeroExtent: true);
        double x = xfrm.Found ? Math.Round(transform.MapX(xfrm.X) / EmusPerInch, 4) : 0.0;
        double y = xfrm.Found ? Math.Round(transform.MapY(xfrm.Y) / EmusPerInch, 4) : 0.0;
        double w = xfrm.Found ? Math.Round(transform.MapW(xfrm.Cx) / EmusPerInch, 4) : 0.0;
        double h = xfrm.Found ? Math.Round(transform.MapH(xfrm.Cy) / EmusPerInch, 4) : 0.0;

        XElement? spPr = cxnSp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        string preset = (string?)spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom")?.Attribute("prst") ?? "straightConnector1";
        XElement? ln = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "ln");
        string? color = PresentationSchemeColorHelper.ResolveColorElementHex(ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"), schemeColors);
        double? widthPt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bw) && double.IsFinite(bw) && bw > 0
            ? Math.Round(bw / EmusPerPt, 2)
            : null;
        string? dash = (string?)ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstDash")?.Attribute("val");
        string? headArrow = (string?)ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "headEnd")?.Attribute("type");
        string? tailArrow = (string?)ln?.Elements().FirstOrDefault(e => e.Name.LocalName == "tailEnd")?.Attribute("type");

        return new PresentationReadConnector(
            shapeId, name, preset, x, y, w, h, xfrm.FlipH, xfrm.FlipV,
            color, widthPt, dash, headArrow, tailArrow, stId, stIdx, endId, endIdx,
            ReadLineDetails(ln));
    }

    private static Dictionary<int, (string Name, string? Initials)> ReadLegacyCommentAuthors(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels)
    {
        var map = new Dictionary<int, (string, string?)>();
        string? part = presRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationEnterpriseXmlWriter.RelCommentAuthors, StringComparison.Ordinal)).Target
            ?? (xmlDocs.ContainsKey("ppt/commentAuthors.xml") ? "ppt/commentAuthors.xml" : null);
        if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? doc) || doc.Root is null) return map;

        foreach (XElement author in doc.Root.Elements().Where(e => e.Name.LocalName == "cmAuthor"))
        {
            if (int.TryParse((string?)author.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                map[id] = ((string?)author.Attribute("name") ?? string.Empty, (string?)author.Attribute("initials"));
            }
        }

        return map;
    }

    private static Dictionary<string, (string Name, string? Initials)> ReadModernCommentAuthors(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels)
    {
        var map = new Dictionary<string, (string, string?)>(StringComparer.OrdinalIgnoreCase);
        string? part = presRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationEnterpriseXmlWriter.RelModernAuthors, StringComparison.Ordinal)).Target
            ?? (xmlDocs.ContainsKey("ppt/authors.xml") ? "ppt/authors.xml" : null);
        if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? doc) || doc.Root is null) return map;

        foreach (XElement author in doc.Root.Elements().Where(e => e.Name.LocalName == "author"))
        {
            string? id = (string?)author.Attribute("id");
            if (!string.IsNullOrEmpty(id))
            {
                map[id] = ((string?)author.Attribute("name") ?? string.Empty, (string?)author.Attribute("initials"));
            }
        }

        return map;
    }

    private static List<PresentationReadComment> ReadSlideComments(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels,
        Dictionary<int, (string Name, string? Initials)> legacyAuthors,
        Dictionary<string, (string Name, string? Initials)> modernAuthors)
    {
        var comments = new List<PresentationReadComment>();
        foreach ((string type, string target, bool isExt) in slideRels.Values)
        {
            if (isExt || !xmlDocs.TryGetValue(target, out XDocument? cmDoc) || cmDoc.Root is null) continue;

            if (string.Equals(type, PresentationEnterpriseXmlWriter.RelComments, StringComparison.Ordinal))
            {
                foreach (XElement cm in cmDoc.Root.Elements().Where(e => e.Name.LocalName == "cm"))
                {
                    int authorId = int.TryParse((string?)cm.Attribute("authorId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int aid) ? aid : -1;
                    (string authorName, string? initials) = legacyAuthors.TryGetValue(authorId, out var a) ? a : (string.Empty, null);
                    string id = (string?)cm.Attribute("idx") ?? string.Empty;
                    DateTime? dt = DateTime.TryParse((string?)cm.Attribute("dt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsedDt) ? parsedDt : null;
                    XElement? pos = cm.Elements().FirstOrDefault(e => e.Name.LocalName == "pos");
                    double? px = ParseLegacyCommentCoord((string?)pos?.Attribute("x"));
                    double? py = ParseLegacyCommentCoord((string?)pos?.Attribute("y"));
                    string text = cm.Elements().FirstOrDefault(e => e.Name.LocalName == "text")?.Value ?? string.Empty;

                    comments.Add(new PresentationReadComment(id, authorName, initials, text, dt, px, py, IsModern: false, ParentCommentId: null, Status: null));
                }
            }
            else if (string.Equals(type, PresentationEnterpriseXmlWriter.RelModernComments, StringComparison.Ordinal))
            {
                foreach (XElement cm in cmDoc.Root.Elements().Where(e => e.Name.LocalName == "cm"))
                {
                    string cmId = (string?)cm.Attribute("id") ?? string.Empty;
                    string authorGuid = (string?)cm.Attribute("authorId") ?? string.Empty;
                    (string authorName, string? initials) = modernAuthors.TryGetValue(authorGuid, out var a) ? a : (string.Empty, null);
                    DateTime? dt = DateTime.TryParse((string?)cm.Attribute("created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsedDt) ? parsedDt : null;
                    string? status = (string?)cm.Attribute("status");
                    XElement? pos = cm.Elements().FirstOrDefault(e => e.Name.LocalName == "pos");
                    double? px = double.TryParse((string?)pos?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double vx) && double.IsFinite(vx) ? Math.Round(vx / EmusPerInch, 4) : null;
                    double? py = double.TryParse((string?)pos?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double vy) && double.IsFinite(vy) ? Math.Round(vy / EmusPerInch, 4) : null;
                    string text = ExtractTxBodyPlainText(cm.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"));

                    comments.Add(new PresentationReadComment(cmId, authorName, initials, text, dt, px, py, IsModern: true, ParentCommentId: null, Status: status));

                    XElement? replyLst = cm.Elements().FirstOrDefault(e => e.Name.LocalName == "replyLst");
                    if (replyLst is not null)
                    {
                        foreach (XElement reply in replyLst.Elements().Where(e => e.Name.LocalName == "reply"))
                        {
                            string rId = (string?)reply.Attribute("id") ?? string.Empty;
                            string rAuthorGuid = (string?)reply.Attribute("authorId") ?? string.Empty;
                            (string rAuthorName, string? rInitials) = modernAuthors.TryGetValue(rAuthorGuid, out var ra) ? ra : (string.Empty, null);
                            DateTime? rDt = DateTime.TryParse((string?)reply.Attribute("created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime rParsed) ? rParsed : null;
                            string rText = ExtractTxBodyPlainText(reply.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"));
                            comments.Add(new PresentationReadComment(rId, rAuthorName, rInitials, rText, rDt, null, null, IsModern: true, ParentCommentId: cmId, Status: (string?)reply.Attribute("status")));
                        }
                    }
                }
            }
        }

        return comments;
    }

    private static List<PresentationReadTag> ReadTagsFromContainer(
        Dictionary<string, XDocument> xmlDocs,
        XElement container,
        Dictionary<string, (string Type, string Target, bool IsExternal)> rels)
    {
        var tags = new List<PresentationReadTag>();
        XElement? custDataLst = container.Elements().FirstOrDefault(e => e.Name.LocalName == "custDataLst");
        if (custDataLst is null) return tags;

        foreach (XElement tagsRef in custDataLst.Elements().Where(e => e.Name.LocalName == "tags"))
        {
            string? rid = (string?)tagsRef.Attribute(R + "id")
                ?? (string?)tagsRef.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
            if (string.IsNullOrEmpty(rid) || !rels.TryGetValue(rid, out var rel) || !xmlDocs.TryGetValue(rel.Target, out XDocument? tagDoc) || tagDoc.Root is null)
            {
                continue;
            }

            foreach (XElement tag in tagDoc.Root.Elements().Where(e => e.Name.LocalName == "tag"))
            {
                string name = (string?)tag.Attribute("name") ?? string.Empty;
                string val = (string?)tag.Attribute("val") ?? string.Empty;
                tags.Add(new PresentationReadTag(name, val));
            }
        }

        return tags;
    }

    private static double? ParseLegacyCommentCoord(string? raw)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) return null;
        return Math.Round(Math.Abs(v) > 50000.0 ? v / EmusPerInch : v / 576.0, 4);
    }

    private static string ExtractTxBodyPlainText(XElement? txBody)
    {
        if (txBody is null) return string.Empty;
        return string.Join("\n", txBody.Elements()
            .Where(e => e.Name.LocalName == "p")
            .Select(OoxmlPackageInspector.ExtractDirectParagraphText));
    }
}
