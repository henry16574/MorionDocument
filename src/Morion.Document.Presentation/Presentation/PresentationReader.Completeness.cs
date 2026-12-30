using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Equations;

namespace Morion.Document.Presentation;

public static partial class PresentationReader
{
    private static PresentationReadPhotoAlbum? ReadPhotoAlbum(XElement presRoot)
    {
        XElement? el = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "photoAlbum");
        if (el is null) return null;

        bool bw = (string?)el.Attribute("bw") is "1" or "true";
        bool showCaptions = (string?)el.Attribute("showCaptions") is "1" or "true";
        PhotoAlbumLayout layout = ((string?)el.Attribute("layout")) switch
        {
            "1pic" => PhotoAlbumLayout.OnePicture,
            "2pic" => PhotoAlbumLayout.TwoPictures,
            "4pic" => PhotoAlbumLayout.FourPictures,
            "1picTitle" => PhotoAlbumLayout.OnePictureWithTitle,
            "2picTitle" => PhotoAlbumLayout.TwoPicturesWithTitle,
            "4picTitle" => PhotoAlbumLayout.FourPicturesWithTitle,
            _ => PhotoAlbumLayout.FitToSlide
        };
        PhotoAlbumFrameShape frame = ((string?)el.Attribute("frame")) switch
        {
            "frameStyle2" => PhotoAlbumFrameShape.Style2,
            "frameStyle3" => PhotoAlbumFrameShape.Style3,
            "frameStyle4" => PhotoAlbumFrameShape.Style4,
            "frameStyle5" => PhotoAlbumFrameShape.Style5,
            "frameStyle6" => PhotoAlbumFrameShape.Style6,
            "frameStyle7" => PhotoAlbumFrameShape.Style7,
            _ => PhotoAlbumFrameShape.Style1
        };
        return new PresentationReadPhotoAlbum(bw, showCaptions, layout, frame);
    }

    private static PresentationReadViewProperties? ReadViewProperties(Dictionary<string, XDocument> xmlDocs)
    {
        if (!xmlDocs.TryGetValue("ppt/viewProps.xml", out XDocument? doc) || doc.Root is null) return null;

        XElement root = doc.Root;
        PresentationViewKind lastView = ((string?)root.Attribute("lastView")) switch
        {
            "sldMasterView" => PresentationViewKind.SlideMasterView,
            "notesView" => PresentationViewKind.NotesView,
            "handoutView" => PresentationViewKind.HandoutView,
            "notesMasterView" => PresentationViewKind.NotesMasterView,
            "outlineView" => PresentationViewKind.OutlineView,
            "sldSorterView" => PresentationViewKind.SlideSorterView,
            "sldThumbnailView" => PresentationViewKind.SlideThumbnailView,
            _ => PresentationViewKind.SlideView
        };
        bool showComments = (string?)root.Attribute("showComments") is not ("0" or "false");

        XElement? normal = root.Elements().FirstOrDefault(e => e.Name.LocalName == "normalViewPr");
        double? leftPct = ParsePercentThousandths((string?)normal?.Elements().FirstOrDefault(e => e.Name.LocalName == "restoredLeft")?.Attribute("sz"));
        double? topPct = ParsePercentThousandths((string?)normal?.Elements().FirstOrDefault(e => e.Name.LocalName == "restoredTop")?.Attribute("sz"));
        PresentationSplitterBarState? vertBar = ParseSplitterBar((string?)normal?.Attribute("vertBarState"));
        PresentationSplitterBarState? horzBar = ParseSplitterBar((string?)normal?.Attribute("horzBarState"));

        XElement? slideView = root.Elements().FirstOrDefault(e => e.Name.LocalName == "slideViewPr");
        XElement? slideCSld = slideView?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSldViewPr");
        int? slideZoom = ParseZoomPercent(slideCSld?.Elements().FirstOrDefault(e => e.Name.LocalName == "cViewPr"));
        bool? snapGrid = ParseOptionalBool((string?)slideCSld?.Attribute("snapToGrid"));
        bool? snapObj = ParseOptionalBool((string?)slideCSld?.Attribute("snapToObjects"));
        bool? showGuides = ParseOptionalBool((string?)slideCSld?.Attribute("showGuides"));

        var guides = new List<PresentationViewGuide>();
        XElement? guideLst = slideCSld?.Elements().FirstOrDefault(e => e.Name.LocalName == "guideLst");
        if (guideLst is not null)
        {
            foreach (XElement g in guideLst.Elements().Where(e => e.Name.LocalName == "guide"))
            {
                bool isHorz = string.Equals((string?)g.Attribute("orient"), "horz", StringComparison.OrdinalIgnoreCase);
                int pos = int.TryParse((string?)g.Attribute("pos"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 0;
                guides.Add(new PresentationViewGuide(isHorz, pos));
            }
        }

        XElement? notesView = root.Elements().FirstOrDefault(e => e.Name.LocalName == "notesViewPr");
        int? notesZoom = ParseZoomPercent(notesView?.Elements().FirstOrDefault(e => e.Name.LocalName == "cSldViewPr")?.Elements().FirstOrDefault(e => e.Name.LocalName == "cViewPr"));

        XElement? sorterView = root.Elements().FirstOrDefault(e => e.Name.LocalName == "sorterViewPr");
        int? sorterZoom = ParseZoomPercent(sorterView?.Elements().FirstOrDefault(e => e.Name.LocalName == "cViewPr"));
        bool? sorterFmt = ParseOptionalBool((string?)sorterView?.Attribute("showFormatting"));

        XElement? gridSpc = root.Elements().FirstOrDefault(e => e.Name.LocalName == "gridSpacing");
        long? gridCx = long.TryParse((string?)gridSpc?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) ? cx : null;
        long? gridCy = long.TryParse((string?)gridSpc?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) ? cy : null;

        return new PresentationReadViewProperties(
            lastView, showComments, leftPct, topPct, vertBar, horzBar,
            slideZoom, snapGrid, snapObj, showGuides, guides,
            notesZoom, sorterZoom, sorterFmt, gridCx, gridCy);
    }

    private static PresentationReadModifyVerifier? ReadModifyVerifier(XElement presRoot)
    {
        XElement? el = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "modifyVerifier");
        if (el is null) return null;

        int? sid = int.TryParse((string?)el.Attribute("cryptAlgorithmSid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sidVal) ? sidVal : null;
        string algo = (string?)el.Attribute("algorithmName") ?? sid switch
        {
            12 => "SHA-256",
            13 => "SHA-384",
            _ => "SHA-512"
        };
        string hash = (string?)el.Attribute("hashValue") ?? (string?)el.Attribute("hashData") ?? string.Empty;
        string salt = (string?)el.Attribute("saltValue") ?? (string?)el.Attribute("saltData") ?? string.Empty;
        int spin = int.TryParse((string?)el.Attribute("spinValue") ?? (string?)el.Attribute("spinCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sp) ? sp : 0;
        string? providerType = (string?)el.Attribute("cryptProviderType");

        return new PresentationReadModifyVerifier(algo, hash, salt, spin, providerType, sid);
    }

    private static PresentationReadKinsoku? ReadKinsoku(XElement presRoot)
    {
        XElement? el = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "kinsoku");
        if (el is null) return null;
        return new PresentationReadKinsoku(
            (string?)el.Attribute("lang"),
            (string?)el.Attribute("invalStChars"),
            (string?)el.Attribute("invalEndChars"));
    }

    private static PresentationReadFlags ReadPresentationFlags(XElement presRoot)
    {
        int firstSlideNum = int.TryParse((string?)presRoot.Attribute("firstSlideNum"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int f) ? f : 1;
        bool showSpecial = (string?)presRoot.Attribute("showSpecialPlsOnTitleSld") is not ("0" or "false");
        bool rtl = (string?)presRoot.Attribute("rtl") is "1" or "true";
        bool strict = (string?)presRoot.Attribute("strictFirstAndLastChars") is not ("0" or "false");
        bool saveSubset = (string?)presRoot.Attribute("saveSubsetFonts") is "1" or "true";
        bool autoCompress = (string?)presRoot.Attribute("autoCompressPictures") is not ("0" or "false");
        bool embedTtf = (string?)presRoot.Attribute("embedTrueTypeFonts") is "1" or "true";
        bool removePersonal = (string?)presRoot.Attribute("removePersonalInfoOnSave") is "1" or "true";
        return new PresentationReadFlags(firstSlideNum, showSpecial, rtl, strict, saveSubset, autoCompress, embedTtf, removePersonal);
    }

    private static (List<PresentationReadSmartTag> SmartTags, List<PresentationReadCustomData> CustomData) ReadSmartTagsAndCustomData(
        Dictionary<string, XDocument> xmlDocs,
        XElement container,
        Dictionary<string, (string Type, string Target, bool IsExternal)> rels)
    {
        var smartTags = new List<PresentationReadSmartTag>();
        var customData = new List<PresentationReadCustomData>();
        var rids = new List<string>();

        XElement? custDataLst = container.Elements().FirstOrDefault(e => e.Name.LocalName == "custDataLst");
        if (custDataLst is not null)
        {
            foreach (XElement cd in custDataLst.Elements().Where(e => e.Name.LocalName == "custData"))
            {
                string? rid = (string?)cd.Attribute(R + "id")
                    ?? (string?)cd.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
                if (!string.IsNullOrEmpty(rid)) rids.Add(rid);
            }
        }

        // Also support defensive readback of legacy p:smartTags if present in third-party decks.
        XElement? legacySmartTags = container.Elements().FirstOrDefault(e => e.Name.LocalName == "smartTags");
        if (legacySmartTags is not null)
        {
            string? rid = (string?)legacySmartTags.Attribute(R + "id")
                ?? (string?)legacySmartTags.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
            if (!string.IsNullOrEmpty(rid)) rids.Add(rid);
        }

        foreach (string rid in rids)
        {
            if (!rels.TryGetValue(rid, out var rel) || rel.IsExternal ||
                !xmlDocs.TryGetValue(rel.Target, out XDocument? partDoc) || partDoc.Root is null)
            {
                continue;
            }

            customData.Add(new PresentationReadCustomData(rel.Target, partDoc.ToString(SaveOptions.DisableFormatting)));

            if (string.Equals(partDoc.Root.Name.LocalName, "smartTags", StringComparison.OrdinalIgnoreCase))
            {
                foreach (XElement st in partDoc.Root.Elements().Where(e => string.Equals(e.Name.LocalName, "smartTag", StringComparison.OrdinalIgnoreCase)))
                {
                    string name = (string?)st.Attribute("name") ?? string.Empty;
                    string val = (string?)st.Attribute("val") ?? st.Value;
                    string? uri = (string?)st.Attribute("uri");
                    smartTags.Add(new PresentationReadSmartTag(name, val, uri, rel.Target));
                }
            }
        }

        return (smartTags, customData);
    }

    private static PresentationReadHeaderFooter? ReadHeaderFooter(XElement? ownerRoot)
    {
        XElement? hf = ownerRoot?.Elements().FirstOrDefault(e => e.Name.LocalName == "hf");
        if (hf is null) return null;
        return new PresentationReadHeaderFooter(
            (string?)hf.Attribute("hdr") is not ("0" or "false"),
            (string?)hf.Attribute("ftr") is not ("0" or "false"),
            (string?)hf.Attribute("sldNum") is not ("0" or "false"),
            (string?)hf.Attribute("dt") is not ("0" or "false"));
    }

    private static PresentationReadNotesMaster? ReadNotesMaster(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels)
    {
        const string relNotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
        string? part = presRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, relNotesMaster, StringComparison.Ordinal)).Target;
        if (string.IsNullOrEmpty(part) || !xmlDocs.TryGetValue(part, out XDocument? doc) || doc.Root is null) return null;

        Dictionary<string, (string Type, string Target, bool IsExternal)> rels = LoadPartRels(xmlDocs, part);
        string? theme = rels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationPlaceholderResolver.RelTheme, StringComparison.Ordinal)).Target;
        return new PresentationReadNotesMaster(part, theme, ReadHeaderFooter(doc.Root));
    }

    private static PresentationReadHandoutMaster? ReadHandoutMaster(
        Dictionary<string, XDocument> xmlDocs,
        string? handoutPart)
    {
        if (string.IsNullOrEmpty(handoutPart) || !xmlDocs.TryGetValue(handoutPart, out XDocument? doc) || doc.Root is null) return null;

        Dictionary<string, (string Type, string Target, bool IsExternal)> rels = LoadPartRels(xmlDocs, handoutPart);
        string? theme = rels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationPlaceholderResolver.RelTheme, StringComparison.Ordinal)).Target;
        string? hdrText = null;
        string? ftrText = null;
        foreach (XElement sp in doc.Root.Descendants().Where(e => e.Name.LocalName == "sp"))
        {
            string? phType = (string?)sp.Descendants().FirstOrDefault(e => e.Name.LocalName == "ph")?.Attribute("type");
            if (string.Equals(phType, "hdr", StringComparison.Ordinal))
                hdrText = ExtractTxBodyPlainText(sp.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"));
            else if (string.Equals(phType, "ftr", StringComparison.Ordinal))
                ftrText = ExtractTxBodyPlainText(sp.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody"));
        }

        return new PresentationReadHandoutMaster(handoutPart, theme, ReadHeaderFooter(doc.Root), hdrText, ftrText);
    }

    private static List<PresentationReadTableStyle> ReadTableStyles(Dictionary<string, XDocument> xmlDocs)
    {
        var list = new List<PresentationReadTableStyle>();
        if (!xmlDocs.TryGetValue("ppt/tableStyles.xml", out XDocument? doc) || doc.Root is null) return list;

        string? defId = (string?)doc.Root.Attribute("def");
        foreach (XElement st in doc.Root.Elements().Where(e => e.Name.LocalName == "tblStyle"))
        {
            string id = (string?)st.Attribute("styleId") ?? string.Empty;
            string name = (string?)st.Attribute("styleName") ?? string.Empty;
            list.Add(new PresentationReadTableStyle(id, name, string.Equals(id, defId, StringComparison.OrdinalIgnoreCase)));
        }

        return list;
    }

    internal static string ResolvePrimaryMasterPartPath(Dictionary<string, XDocument> xmlDocs)
    {
        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) && presDoc.Root is not null)
        {
            Dictionary<string, (string Type, string Target, bool IsExternal)> presRels = LoadPartRels(xmlDocs, "ppt/presentation.xml");
            XElement? firstMasterId = presDoc.Root
                .Elements().FirstOrDefault(e => e.Name.LocalName == "sldMasterIdLst")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "sldMasterId");
            string? masterRid = (string?)firstMasterId?.Attribute(R + "id")
                ?? (string?)firstMasterId?.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace == R);
            if (!string.IsNullOrEmpty(masterRid) &&
                presRels.TryGetValue(masterRid, out var masterRel) &&
                !masterRel.IsExternal &&
                xmlDocs.ContainsKey(masterRel.Target))
            {
                return masterRel.Target;
            }
        }

        if (xmlDocs.ContainsKey("ppt/slideMasters/slideMaster1.xml"))
        {
            return "ppt/slideMasters/slideMaster1.xml";
        }

        return xmlDocs.Keys
            .Where(k => k.StartsWith("ppt/slideMasters/", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault() ?? "ppt/slideMasters/slideMaster1.xml";
    }

    internal static string ResolvePrimaryThemePartPath(Dictionary<string, XDocument> xmlDocs)
    {
        string primaryMaster = ResolvePrimaryMasterPartPath(xmlDocs);
        string? masterTheme = PresentationPlaceholderResolver.ResolveRelatedPart(
            xmlDocs, primaryMaster, PresentationPlaceholderResolver.RelTheme);
        if (!string.IsNullOrEmpty(masterTheme) && xmlDocs.ContainsKey(masterTheme))
        {
            return masterTheme;
        }

        string? fallbackMasterTheme = PresentationPlaceholderResolver.ResolveRelatedPart(
            xmlDocs, "ppt/slideMasters/slideMaster1.xml", PresentationPlaceholderResolver.RelTheme);
        if (!string.IsNullOrEmpty(fallbackMasterTheme) && xmlDocs.ContainsKey(fallbackMasterTheme))
        {
            return fallbackMasterTheme;
        }

        return "ppt/theme/theme1.xml";
    }

    private static PresentationReadThemeInfo? ReadThemeInfo(Dictionary<string, XDocument> xmlDocs)
    {
        string themePart = ResolvePrimaryThemePartPath(xmlDocs);
        if (!xmlDocs.TryGetValue(themePart, out XDocument? doc) || doc.Root is null) return null;

        XElement? objDef = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "objectDefaults");
        bool hasObj = objDef is not null;
        bool hasSp = objDef?.Elements().Any(e => e.Name.LocalName == "spDef") == true;
        bool hasLn = objDef?.Elements().Any(e => e.Name.LocalName == "lnDef") == true;
        bool hasTx = objDef?.Elements().Any(e => e.Name.LocalName == "txDef") == true;

        var extraNames = new List<string>();
        XElement? extraLst = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "extraClrSchemeLst");
        if (extraLst is not null)
        {
            foreach (XElement extra in extraLst.Elements().Where(e => e.Name.LocalName == "extraClrScheme"))
            {
                string? name = (string?)extra.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme")?.Attribute("name");
                if (!string.IsNullOrEmpty(name)) extraNames.Add(name);
            }
        }

        return new PresentationReadThemeInfo(themePart, (string?)doc.Root.Attribute("name"), hasObj, hasSp, hasLn, hasTx, extraNames);
    }

    private static PresentationReadSlideSyncData? ReadSlideSyncData(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string? syncPart = slideRels.Values
            .FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationCompletenessXmlWriter.RelSlideSyncData, StringComparison.Ordinal))
            .Target;
        if (string.IsNullOrEmpty(syncPart) || !xmlDocs.TryGetValue(syncPart, out XDocument? doc) || doc.Root is null) return null;

        string serverId = (string?)doc.Root.Attribute("serverSldId") ?? string.Empty;
        DateTime? modUtc = DateTime.TryParse((string?)doc.Root.Attribute("serverSldModifiedTime"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime mt) ? mt : null;
        DateTime? insUtc = DateTime.TryParse((string?)doc.Root.Attribute("clientInsertedTime"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime it) ? it : null;
        return new PresentationReadSlideSyncData(syncPart, serverId, modUtc, insUtc);
    }

    private static PresentationReadPictureTile? ReadPictureTile(XElement? blipFill)
    {
        XElement? tile = blipFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "tile");
        if (tile is null) return null;

        long tx = long.TryParse((string?)tile.Attribute("tx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long vtx) ? vtx : 0L;
        long ty = long.TryParse((string?)tile.Attribute("ty"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long vty) ? vty : 0L;
        double sx = ParsePercentThousandths((string?)tile.Attribute("sx")) ?? 100.0;
        double sy = ParsePercentThousandths((string?)tile.Attribute("sy")) ?? 100.0;
        return new PresentationReadPictureTile(tx, ty, sx, sy, (string?)tile.Attribute("flip"), (string?)tile.Attribute("algn"));
    }

    private static PresentationReadImageColorTransforms? ReadImageColorTransforms(
        XElement? blip,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        if (blip is null) return null;

        XElement? biLevel = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "biLevel");
        XElement? grayscl = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "grayscl");
        XElement? lum = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "lum");
        XElement? duotone = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "duotone");
        XElement? clrChange = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "clrChange");

        if (biLevel is null && grayscl is null && lum is null && duotone is null && clrChange is null) return null;

        double? thresh = ParsePercentThousandths((string?)biLevel?.Attribute("thresh"));
        double? bright = ParsePercentThousandths((string?)lum?.Attribute("bright"));
        double? contrast = ParsePercentThousandths((string?)lum?.Attribute("contrast"));

        string? duo1 = null;
        string? duo2 = null;
        if (duotone is not null)
        {
            List<XElement> duoChildren = duotone.Elements().ToList();
            if (duoChildren.Count >= 1) duo1 = PresentationSchemeColorHelper.ResolveColorElementHex(new XElement("c", duoChildren[0]), schemeColors);
            if (duoChildren.Count >= 2) duo2 = PresentationSchemeColorHelper.ResolveColorElementHex(new XElement("c", duoChildren[1]), schemeColors);
        }

        string? ccFrom = PresentationSchemeColorHelper.ResolveColorElementHex(clrChange?.Elements().FirstOrDefault(e => e.Name.LocalName == "clrFrom"), schemeColors);
        string? ccTo = PresentationSchemeColorHelper.ResolveColorElementHex(clrChange?.Elements().FirstOrDefault(e => e.Name.LocalName == "clrTo"), schemeColors);
        bool? ccUseA = clrChange is not null
            ? !((string?)clrChange.Attribute("useA") is { } useAVal &&
                (string.Equals(useAVal, "0", StringComparison.Ordinal) ||
                 string.Equals(useAVal, "false", StringComparison.OrdinalIgnoreCase)))
            : null;

        return new PresentationReadImageColorTransforms(thresh, grayscl is not null, bright, contrast, duo1, duo2, ccFrom, ccTo, ccUseA);
    }

    private static PresentationReadEffects? ReadEffects(XElement? spPr, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? effLst = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "effectLst");
        if (effLst is null || !effLst.HasElements) return null;

        XElement? blur = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "blur");
        XElement? glow = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "glow");
        XElement? outer = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "outerShdw");
        XElement? inner = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "innerShdw");
        XElement? prst = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "prstShdw");
        XElement? refl = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "reflection");
        XElement? soft = effLst.Elements().FirstOrDefault(e => e.Name.LocalName == "softEdge");

        return new PresentationReadEffects(
            ParseEmuToPt((string?)blur?.Attribute("rad")),
            PresentationSchemeColorHelper.ResolveColorElementHex(glow, schemeColors),
            ParseEmuToPt((string?)glow?.Attribute("rad")),
            ParseEmuToPt((string?)outer?.Attribute("blurRad")),
            ParseEmuToPt((string?)outer?.Attribute("dist")),
            ParseEmuToPt((string?)inner?.Attribute("blurRad")),
            ParseEmuToPt((string?)inner?.Attribute("dist")),
            PresentationSchemeColorHelper.ResolveColorElementHex(inner, schemeColors),
            (string?)prst?.Attribute("prst"),
            PresentationSchemeColorHelper.ResolveColorElementHex(prst, schemeColors),
            refl is not null,
            ParseEmuToPt((string?)refl?.Attribute("blurRad")),
            ParseEmuToPt((string?)soft?.Attribute("rad")));
    }

    private static PresentationReadLineDetails? ReadLineDetails(XElement? ln)
    {
        if (ln is null) return null;

        string? cmpd = (string?)ln.Attribute("cmpd");
        string? cap = (string?)ln.Attribute("cap");
        string? join = ln.Elements().Any(e => e.Name.LocalName == "bevel") ? "bevel"
            : ln.Elements().Any(e => e.Name.LocalName == "miter") ? "miter"
            : ln.Elements().Any(e => e.Name.LocalName == "round") ? "round"
            : null;

        var custDash = new List<DrawingCustomDashStop>();
        XElement? cdEl = ln.Elements().FirstOrDefault(e => e.Name.LocalName == "custDash");
        if (cdEl is not null)
        {
            foreach (XElement ds in cdEl.Elements().Where(e => e.Name.LocalName == "ds"))
            {
                double d = ParsePercentThousandths((string?)ds.Attribute("d")) ?? 100.0;
                double sp = ParsePercentThousandths((string?)ds.Attribute("sp")) ?? 100.0;
                custDash.Add(new DrawingCustomDashStop(d, sp));
            }
        }

        string? head = (string?)ln.Elements().FirstOrDefault(e => e.Name.LocalName == "headEnd")?.Attribute("type");
        string? tail = (string?)ln.Elements().FirstOrDefault(e => e.Name.LocalName == "tailEnd")?.Attribute("type");

        if (cmpd is null && cap is null && join is null && custDash.Count == 0 && head is null && tail is null)
            return null;

        return new PresentationReadLineDetails(cmpd, cap, join, custDash, head, tail);
    }

    private static PresentationReadLocks? ReadLocks(XElement? locksEl)
    {
        if (locksEl is null) return null;
        bool Flag(string attr) => (string?)locksEl.Attribute(attr) is "1" or "true";
        return new PresentationReadLocks(
            Flag("noGrp"), Flag("noUngrp"), Flag("noSelect"), Flag("noRot"), Flag("noChangeAspect"),
            Flag("noMove"), Flag("noResize"), Flag("noEditPoints"), Flag("noAdjustHandles"),
            Flag("noChangeArrowheads"), Flag("noChangeShapeType"), Flag("noTextEdit"),
            Flag("noCrop"), Flag("noDrilldown"));
    }

    private static PresentationReadTextBodyLayout? ReadTextBodyLayout(XElement? bodyPr)
    {
        if (bodyPr is null) return null;

        int? numCol = int.TryParse((string?)bodyPr.Attribute("numCol"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nc) ? nc : null;
        double? spcCol = long.TryParse((string?)bodyPr.Attribute("spcCol"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sc) ? Math.Round(sc / EmusPerInch, 4) : null;
        double? rot = double.TryParse((string?)bodyPr.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) && double.IsFinite(r) ? Math.Round(r / 60000.0, 2) : null;
        bool? fromWordArt = ParseOptionalBool((string?)bodyPr.Attribute("fromWordArt"));
        bool? upright = ParseOptionalBool((string?)bodyPr.Attribute("upright"));

        if (!numCol.HasValue && !spcCol.HasValue && !rot.HasValue && !fromWordArt.HasValue && !upright.HasValue)
            return null;

        return new PresentationReadTextBodyLayout(numCol, spcCol, rot, fromWordArt, upright);
    }

    private static List<PresentationReadTabStop>? ReadTabStops(XElement? pPr)
    {
        XElement? tabLst = pPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "tabLst");
        if (tabLst is null) return null;

        var list = new List<PresentationReadTabStop>();
        foreach (XElement tab in tabLst.Elements().Where(e => e.Name.LocalName == "tab"))
        {
            double posIn = Math.Round(ParseDouble((string?)tab.Attribute("pos")) / EmusPerInch, 4);
            string algn = (string?)tab.Attribute("algn") ?? "l";
            list.Add(new PresentationReadTabStop(posIn, algn));
        }

        return list.Count > 0 ? list : null;
    }

    private static PresentationReadPatternFill? ReadPatternFill(XElement? spPr, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? patt = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "pattFill");
        if (patt is null) return null;
        string prst = (string?)patt.Attribute("prst") ?? string.Empty;
        string? fg = PresentationSchemeColorHelper.ResolveColorElementHex(patt.Elements().FirstOrDefault(e => e.Name.LocalName == "fgClr"), schemeColors);
        string? bg = PresentationSchemeColorHelper.ResolveColorElementHex(patt.Elements().FirstOrDefault(e => e.Name.LocalName == "bgClr"), schemeColors);
        return new PresentationReadPatternFill(prst, fg, bg);
    }

    private static PresentationReadShape3D? ReadShape3D(XElement? spPr, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? scene = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "scene3d");
        XElement? sp3d = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "sp3d");
        if (scene is null && sp3d is null) return null;

        XElement? cam = scene?.Elements().FirstOrDefault(e => e.Name.LocalName == "camera");
        XElement? rig = scene?.Elements().FirstOrDefault(e => e.Name.LocalName == "lightRig");
        return new PresentationReadShape3D(
            (string?)cam?.Attribute("prst"),
            (string?)rig?.Attribute("rig"),
            (string?)rig?.Attribute("dir"),
            (string?)sp3d?.Attribute("prstMaterial"),
            ParseEmuToPt((string?)sp3d?.Attribute("extrusionH")),
            PresentationSchemeColorHelper.ResolveColorElementHex(sp3d?.Elements().FirstOrDefault(e => e.Name.LocalName == "extrusionClr"), schemeColors),
            ParseEmuToPt((string?)sp3d?.Attribute("contourW")),
            PresentationSchemeColorHelper.ResolveColorElementHex(sp3d?.Elements().FirstOrDefault(e => e.Name.LocalName == "contourClr"), schemeColors),
            (string?)sp3d?.Elements().FirstOrDefault(e => e.Name.LocalName == "bevelT")?.Attribute("prst"),
            (string?)sp3d?.Elements().FirstOrDefault(e => e.Name.LocalName == "bevelB")?.Attribute("prst"));
    }

    private static PresentationReadEquation? TryReadEquationFromShape(
        XElement sp,
        uint shapeId,
        string shapeName,
        string? altText,
        double xIn,
        double yIn,
        double wIn,
        double hIn)
    {
        XElement? ommlEl = sp.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
        if (ommlEl is null) return null;

        string? latex = null;
        const string prefix = "morion-equation-latex:";
        if (!string.IsNullOrEmpty(altText) && altText.StartsWith(prefix, StringComparison.Ordinal))
        {
            try
            {
                latex = Encoding.UTF8.GetString(Convert.FromBase64String(altText[prefix.Length..]));
            }
            catch (FormatException)
            {
                latex = null;
            }
        }

        string linear = OmmlXmlCodec.ExtractLinearText(ommlEl);
        return new PresentationReadEquation(shapeId, shapeName, latex, linear, xIn, yIn, wIn, hIn);
    }

    private static PresentationReadChartStyleParts? ReadChartStyleParts(
        Dictionary<string, XDocument> xmlDocs,
        string chartPart)
    {
        Dictionary<string, (string Type, string Target, bool IsExternal)> chRels = LoadPartRels(xmlDocs, chartPart);
        string? stylePath = chRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, ChartStyleXmlWriter.StyleRelType, StringComparison.Ordinal)).Target;
        string? colorStylePath = chRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, ChartStyleXmlWriter.ColorStyleRelType, StringComparison.Ordinal)).Target;
        string? drawingPath = chRels.Values.FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, ChartStyleXmlWriter.DrawingRelType, StringComparison.Ordinal)).Target;

        if (stylePath is null && colorStylePath is null && drawingPath is null) return null;

        IReadOnlyList<ChartUserShapeModel> shapes = [];
        if (!string.IsNullOrEmpty(drawingPath) && xmlDocs.TryGetValue(drawingPath, out XDocument? drawingDoc))
        {
            try
            {
                shapes = OoxmlChartReader.ReadUserShapes(drawingDoc);
            }
            catch (InvalidDataException)
            {
            }
        }

        return new PresentationReadChartStyleParts(stylePath, colorStylePath, drawingPath, shapes);
    }

    private static double? ParsePercentThousandths(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? Math.Round(v / 1000.0, 2)
            : null;

    private static double? ParseEmuToPt(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? Math.Round(v / EmusPerPt, 2)
            : null;

    private static bool? ParseOptionalBool(string? raw) => raw switch
    {
        "1" or "true" => true,
        "0" or "false" => false,
        _ => null
    };

    private static PresentationSplitterBarState? ParseSplitterBar(string? raw) => raw switch
    {
        "minimized" => PresentationSplitterBarState.Minimized,
        "maximized" => PresentationSplitterBarState.Maximized,
        "restored" => PresentationSplitterBarState.Restored,
        _ => null
    };

    private static int? ParseZoomPercent(XElement? cViewPr)
    {
        XElement? sx = cViewPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "scale")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "sx");
        if (sx is null) return null;
        if (double.TryParse((string?)sx.Attribute("n"), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) &&
            double.TryParse((string?)sx.Attribute("d"), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) &&
            double.IsFinite(n) && double.IsFinite(d) && n >= 0.0 && d > 0.0)
        {
            double pct = Math.Round((n / d) * 100.0);
            if (double.IsFinite(pct) && pct >= 0.0 && pct <= int.MaxValue)
            {
                return (int)pct;
            }
        }

        return null;
    }
}
