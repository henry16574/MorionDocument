using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Word;

public static partial class WordDocumentReader
{
    private const string RelFootnotesSuffix = "/footnotes";
    private const string RelEndnotesSuffix = "/endnotes";
    private const string RelNumberingSuffix = "/numbering";
    private const string RelCustomXmlSuffix = "/customXml";
    private const string RelCustomXmlPropsSuffix = "/customXmlProps";

    internal sealed class WordReadContext
    {
        public Dictionary<(int NumId, int Level), (string? Format, string? LevelText)> NumberingLevels { get; }
        public List<WordReadContentControl> ContentControls { get; } = new();
        public List<WordReadImage> Images { get; } = new();
        public List<WordReadTextBox> TextBoxes { get; } = new();
        public List<WordReadField> Fields { get; } = new();
        public List<WordReadFormattingRevision> FormattingRevisions { get; } = new();
        public List<WordReadDrawingShape> Shapes { get; } = new();
        public List<WordReadLegacyFormField> LegacyFormFields { get; } = new();
        public List<WordReadSmartTag> SmartTags { get; } = new();
        public List<WordReadEquation> Equations { get; } = new();
        public List<WordReadEditableRange> EditableRanges { get; } = new();

        public WordReadContext(Dictionary<(int NumId, int Level), (string? Format, string? LevelText)> numberingLevels)
        {
            NumberingLevels = numberingLevels;
        }
    }

    private sealed class ActiveComplexField
    {
        public StringBuilder Instruction { get; } = new();
        public StringBuilder Result { get; } = new();
        public bool InResult { get; set; }
        public WordReadLegacyFormField? PendingFormField { get; set; }
    }

    private static Dictionary<(int NumId, int Level), (string? Format, string? LevelText)> ParseNumberingLookup(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var map = new Dictionary<(int, int), (string?, string?)>();
        string numPath = "word/numbering.xml";
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelNumberingSuffix, StringComparison.OrdinalIgnoreCase))
            {
                numPath = rel.ResolvedPath;
                break;
            }
        }

        XDocument? numDoc = LoadXmlPart(xmlMap, numPath);
        if (numDoc?.Root is null)
        {
            return map;
        }

        var abstractMap = new Dictionary<(int AbstractId, int Level), (string? Format, string? LevelText)>();
        foreach (XElement abs in numDoc.Root.Elements())
        {
            if (abs.Name.LocalName != "abstractNum") continue;
            if (!int.TryParse(GetLocalAttr(abs, "abstractNumId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int absId)) continue;

            foreach (XElement lvl in abs.Elements())
            {
                if (lvl.Name.LocalName != "lvl") continue;
                if (!int.TryParse(GetLocalAttr(lvl, "ilvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ilvl)) continue;
                string? fmt = GetLocalAttr(lvl.Elements().FirstOrDefault(e => e.Name.LocalName == "numFmt"), "val");
                string? txt = GetLocalAttr(lvl.Elements().FirstOrDefault(e => e.Name.LocalName == "lvlText"), "val");
                abstractMap[(absId, ilvl)] = (fmt, txt);
            }
        }

        foreach (XElement num in numDoc.Root.Elements())
        {
            if (num.Name.LocalName != "num") continue;
            if (!int.TryParse(GetLocalAttr(num, "numId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int numId)) continue;
            XElement? absRef = num.Elements().FirstOrDefault(e => e.Name.LocalName == "abstractNumId");
            if (!int.TryParse(GetLocalAttr(absRef, "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int absId)) continue;

            for (int lvl = 0; lvl < 9; lvl++)
            {
                if (abstractMap.TryGetValue((absId, lvl), out (string? Format, string? LevelText) info))
                {
                    map[(numId, lvl)] = info;
                }
            }

            foreach (XElement ovr in num.Elements())
            {
                if (ovr.Name.LocalName != "lvlOverride") continue;
                if (!int.TryParse(GetLocalAttr(ovr, "ilvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ilvl)) continue;
                XElement? ovrLvl = ovr.Elements().FirstOrDefault(e => e.Name.LocalName == "lvl");
                if (ovrLvl is not null)
                {
                    string? fmt = GetLocalAttr(ovrLvl.Elements().FirstOrDefault(e => e.Name.LocalName == "numFmt"), "val");
                    string? txt = GetLocalAttr(ovrLvl.Elements().FirstOrDefault(e => e.Name.LocalName == "lvlText"), "val");
                    map[(numId, ilvl)] = (fmt, txt);
                }
            }
        }

        return map;
    }

    private static List<WordReadFootnote> ParseFootnotes(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels)
    {
        string path = "word/footnotes.xml";
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelFootnotesSuffix, StringComparison.OrdinalIgnoreCase))
            {
                path = rel.ResolvedPath;
                break;
            }
        }

        XDocument? doc = LoadXmlPart(xmlMap, path);
        if (doc?.Root is null) return new List<WordReadFootnote>();

        string dir = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "word";
        Dictionary<string, RelEntry> noteRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(path)), dir);
        var list = new List<WordReadFootnote>();
        foreach (XElement fn in doc.Root.Elements())
        {
            if (fn.Name.LocalName != "footnote") continue;
            string? typeVal = GetLocalAttr(fn, "type");
            if (typeVal is "separator" or "continuationSeparator" or "continuationNotice") continue;

            string id = GetLocalAttr(fn, "id") ?? string.Empty;
            var paras = new List<WordReadParagraph>();
            var tables = new List<WordReadTable>();
            ParseContainerChildren(fn, noteRels, styleHeadingLevels, paras, tables, null, null, readCtx: null);
            list.Add(new WordReadFootnote(id, JoinParagraphTexts(paras), paras));
        }

        return list;
    }

    private static List<WordReadEndnote> ParseEndnotes(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels)
    {
        string path = "word/endnotes.xml";
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelEndnotesSuffix, StringComparison.OrdinalIgnoreCase))
            {
                path = rel.ResolvedPath;
                break;
            }
        }

        XDocument? doc = LoadXmlPart(xmlMap, path);
        if (doc?.Root is null) return new List<WordReadEndnote>();

        string dir = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "word";
        Dictionary<string, RelEntry> noteRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(path)), dir);
        var list = new List<WordReadEndnote>();
        foreach (XElement en in doc.Root.Elements())
        {
            if (en.Name.LocalName != "endnote") continue;
            string? typeVal = GetLocalAttr(en, "type");
            if (typeVal is "separator" or "continuationSeparator" or "continuationNotice") continue;

            string id = GetLocalAttr(en, "id") ?? string.Empty;
            var paras = new List<WordReadParagraph>();
            var tables = new List<WordReadTable>();
            ParseContainerChildren(en, noteRels, styleHeadingLevels, paras, tables, null, null, readCtx: null);
            list.Add(new WordReadEndnote(id, JoinParagraphTexts(paras), paras));
        }

        return list;
    }

    private static List<WordReadCustomXmlPart> ParseCustomXmlParts(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var list = new List<WordReadCustomXmlPart>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (RelEntry rel in docRels.Values)
        {
            if (rel.IsExternal || !rel.Type.EndsWith(RelCustomXmlSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(rel.ResolvedPath)) continue;
            if (!xmlMap.TryGetValue(rel.ResolvedPath, out XDocument? itemDoc)) continue;

            string? itemId = null;
            string dir = Path.GetDirectoryName(rel.ResolvedPath)?.Replace('\\', '/') ?? "customXml";
            Dictionary<string, RelEntry> itemRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(rel.ResolvedPath)), dir);
            foreach (RelEntry subRel in itemRels.Values)
            {
                if (!subRel.IsExternal && subRel.Type.EndsWith(RelCustomXmlPropsSuffix, StringComparison.OrdinalIgnoreCase) &&
                    xmlMap.TryGetValue(subRel.ResolvedPath, out XDocument? propsDoc) && propsDoc.Root is not null)
                {
                    itemId = GetLocalAttr(propsDoc.Root, "itemID");
                    break;
                }
            }

            list.Add(new WordReadCustomXmlPart(rel.ResolvedPath, itemId, itemDoc.ToString(SaveOptions.DisableFormatting)));
        }

        return list;
    }

    private static WordReadContentControl ParseContentControl(XElement sdtEl)
    {
        XElement? sdtPr = sdtEl.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtPr");
        XElement? sdtContent = sdtEl.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");

        WordContentControlKind kind = WordContentControlKind.RichText;
        string? tag = null, alias = null, id = null;
        WordContentControlLock lockMode = WordContentControlLock.Unlocked;
        bool? isChecked = null;
        DateTime? dateValue = null;
        string? dateFormat = null;
        List<WordContentControlListItem>? listItems = null;
        string? xpath = null, storeItemId = null, prefixMappings = null;

        if (sdtPr is not null)
        {
            foreach (XElement prop in sdtPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "tag": tag = GetLocalAttr(prop, "val"); break;
                    case "alias": alias = GetLocalAttr(prop, "val"); break;
                    case "id": id = GetLocalAttr(prop, "val"); break;
                    case "lock":
                        string? lVal = GetLocalAttr(prop, "val");
                        lockMode = lVal switch
                        {
                            "sdtLocked" => WordContentControlLock.SdtLocked,
                            "contentLocked" => WordContentControlLock.ContentLocked,
                            "sdtContentLocked" => WordContentControlLock.SdtContentLocked,
                            _ => WordContentControlLock.Unlocked
                        };
                        break;
                    case "dataBinding":
                        xpath = GetLocalAttr(prop, "xpath");
                        storeItemId = GetLocalAttr(prop, "storeItemID");
                        prefixMappings = GetLocalAttr(prop, "prefixMappings");
                        break;
                    case "text": kind = WordContentControlKind.PlainText; break;
                    case "richText": kind = WordContentControlKind.RichText; break;
                    case "picture": kind = WordContentControlKind.Picture; break;
                    case "dropDownList":
                        kind = WordContentControlKind.DropDownList;
                        listItems = ParseSdtListItems(prop);
                        break;
                    case "comboBox":
                        kind = WordContentControlKind.ComboBox;
                        listItems = ParseSdtListItems(prop);
                        break;
                    case "date":
                        kind = WordContentControlKind.DatePicker;
                        dateValue = ParseOptionalUtc(GetLocalAttr(prop, "fullDate"));
                        dateFormat = GetLocalAttr(prop.Elements().FirstOrDefault(e => e.Name.LocalName == "dateFormat"), "val");
                        break;
                    case "checkbox":
                        kind = WordContentControlKind.CheckBox;
                        XElement? chkEl = prop.Elements().FirstOrDefault(e => e.Name.LocalName == "checked");
                        string? chkVal = GetLocalAttr(chkEl, "val");
                        isChecked = string.Equals(chkVal, "1", StringComparison.Ordinal) ||
                                    string.Equals(chkVal, "true", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "repeatingSection":
                        kind = WordContentControlKind.RepeatingSection;
                        break;
                }
            }
        }

        string text = ExtractPlainTextFromSdtContent(sdtContent);
        return new WordReadContentControl(
            kind, tag, alias, id, lockMode, text, isChecked, dateValue, dateFormat,
            listItems, xpath, storeItemId, prefixMappings);
    }

    private static List<WordContentControlListItem> ParseSdtListItems(XElement listContainer)
    {
        var items = new List<WordContentControlListItem>();
        foreach (XElement li in listContainer.Elements())
        {
            if (li.Name.LocalName != "listItem") continue;
            string disp = GetLocalAttr(li, "displayText") ?? string.Empty;
            string val = GetLocalAttr(li, "value") ?? disp;
            items.Add(new WordContentControlListItem(disp, val));
        }

        return items;
    }

    private static string ExtractPlainTextFromSdtContent(XElement? sdtContent)
    {
        if (sdtContent is null) return string.Empty;
        var sb = new StringBuilder();
        bool firstPara = true;
        foreach (XElement el in sdtContent.Descendants())
        {
            switch (el.Name.LocalName)
            {
                case "p":
                    if (!firstPara && sb.Length > 0) sb.Append('\n');
                    firstPara = false;
                    break;
                case "t": sb.Append(el.Value); break;
                case "tab": sb.Append('\t'); break;
                case "br":
                case "cr": sb.Append('\n'); break;
            }
        }

        return sb.ToString();
    }

    private static void ParseDrawingElement(
        XElement drawingEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        WordReadContext readCtx)
    {
        foreach (XElement anchorOrInline in drawingEl.Elements())
        {
            bool isFloating = anchorOrInline.Name.LocalName == "anchor";
            if (!isFloating && anchorOrInline.Name.LocalName != "inline") continue;

            XElement? extent = anchorOrInline.Elements().FirstOrDefault(e => e.Name.LocalName == "extent");
            long.TryParse(GetLocalAttr(extent, "cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx);
            long.TryParse(GetLocalAttr(extent, "cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy);

            XElement? docPr = anchorOrInline.Elements().FirstOrDefault(e => e.Name.LocalName == "docPr");
            string name = GetLocalAttr(docPr, "name") ?? string.Empty;
            string? alt = GetLocalAttr(docPr, "descr");

            XElement? blip = anchorOrInline.Descendants().FirstOrDefault(e => e.Name.LocalName == "blip");
            if (blip is not null)
            {
                string? relId = GetLocalAttr(blip, "embed") ?? GetLocalAttr(blip, "link");
                if (!string.IsNullOrEmpty(relId))
                {
                    string? targetPath = rels.TryGetValue(relId, out RelEntry rel) ? rel.ResolvedPath : null;
                    XElement? svgBlip = blip.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip");
                    string? svgRelId = GetLocalAttr(svgBlip, "embed");
                    (string? wrapStyle, double? cropL, double? cropT, double? cropR, double? cropB) =
                        ParseWrapAndCropInfo(anchorOrInline, blip);
                    readCtx.Images.Add(new WordReadImage(
                        relId, targetPath, svgRelId, name, alt, cx, cy, isFloating,
                        wrapStyle, cropL, cropT, cropR, cropB));
                }
            }

            ParseDrawingShapesInContainer(anchorOrInline, name, cx, cy, rels, styleHeadingLevels, readCtx);

            foreach (XElement txbx in anchorOrInline.Descendants().Where(e => e.Name.LocalName == "txbxContent"))
            {
                var tbParas = new List<WordReadParagraph>();
                var tbTables = new List<WordReadTable>();
                ParseContainerChildren(txbx, rels, styleHeadingLevels, tbParas, tbTables, null, null, readCtx: null);
                readCtx.TextBoxes.Add(new WordReadTextBox(JoinParagraphTexts(tbParas), tbParas, tbTables));
            }
        }
    }

    private static List<WordReadSection> ParseSections(XElement? body, Dictionary<string, RelEntry> docRels)
    {
        var sections = new List<WordReadSection>();
        if (body is null) return sections;

        var sectPrList = new List<XElement>();
        foreach (XElement p in body.Elements())
        {
            if (p.Name.LocalName == "p")
            {
                XElement? pSect = p.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "sectPr");
                if (pSect is not null) sectPrList.Add(pSect);
            }
            else if (p.Name.LocalName == "sectPr")
            {
                sectPrList.Add(p);
            }
        }

        for (int i = 0; i < sectPrList.Count; i++)
        {
            sections.Add(ParseSectionElement(sectPrList[i], i, docRels));
        }

        return sections;
    }

    private static WordReadSection ParseSectionElement(XElement sectPr, int sectionIndex, Dictionary<string, RelEntry> docRels)
    {
        string? breakType = GetLocalAttr(sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "type"), "val");
        XElement? pgSz = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "pgSz");
        int? wTwips = TryParseInt(GetLocalAttr(pgSz, "w"));
        int? hTwips = TryParseInt(GetLocalAttr(pgSz, "h"));
        PageOrientation orient = string.Equals(GetLocalAttr(pgSz, "orient"), "landscape", StringComparison.OrdinalIgnoreCase)
            ? PageOrientation.Landscape
            : PageOrientation.Portrait;

        XElement? pgMar = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "pgMar");
        int? mTop = TryParseInt(GetLocalAttr(pgMar, "top"));
        int? mRight = TryParseInt(GetLocalAttr(pgMar, "right"));
        int? mBottom = TryParseInt(GetLocalAttr(pgMar, "bottom"));
        int? mLeft = TryParseInt(GetLocalAttr(pgMar, "left"));
        int? mHeader = TryParseInt(GetLocalAttr(pgMar, "header"));
        int? mFooter = TryParseInt(GetLocalAttr(pgMar, "footer"));
        int? mGutter = TryParseInt(GetLocalAttr(pgMar, "gutter"));

        XElement? cols = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "cols");
        int colCount = TryParseInt(GetLocalAttr(cols, "num")) ?? 1;
        int? colSpace = TryParseInt(GetLocalAttr(cols, "space"));
        bool colSep = cols is not null && IsOptionalOnAttrTrue(GetLocalAttr(cols, "sep"));
        bool colEqual = cols is null || !IsOptionalOffAttr(GetLocalAttr(cols, "equalWidth"));

        XElement? titlePg = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "titlePg");
        bool diffFirst = titlePg is not null && IsToggleEnabled(titlePg);

        XElement? pgNum = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "pgNumType");
        int? pgNumStart = TryParseInt(GetLocalAttr(pgNum, "start"));
        string? pgNumFmt = GetLocalAttr(pgNum, "fmt");

        string? vAlign = GetLocalAttr(sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "vAlign"), "val");
        bool hasBorders = sectPr.Elements().Any(e => e.Name.LocalName == "pgBorders");

        XElement? textDirEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "textDirection");
        XElement? bidiEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "bidi");
        WordWritingDirection dir = WordWritingDirectionHelper.FromOoxml(
            GetLocalAttr(textDirEl, "val"),
            bidiEl is not null && IsToggleEnabled(bidiEl));

        var hdrPaths = new Dictionary<WordHeaderFooterKind, string>();
        var ftrPaths = new Dictionary<WordHeaderFooterKind, string>();
        foreach (XElement refEl in sectPr.Elements())
        {
            bool isHdr = refEl.Name.LocalName == "headerReference";
            bool isFtr = refEl.Name.LocalName == "footerReference";
            if (!isHdr && !isFtr) continue;
            string? rId = GetLocalAttr(refEl, "id");
            if (string.IsNullOrEmpty(rId) || !docRels.TryGetValue(rId, out RelEntry rel) || rel.IsExternal) continue;
            WordHeaderFooterKind kind = ParseHeaderFooterKind(GetLocalAttr(refEl, "type"));
            if (isHdr) hdrPaths[kind] = rel.ResolvedPath;
            else ftrPaths[kind] = rel.ResolvedPath;
        }

        XElement? lnNumEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "lnNumType");
        WordReadLineNumbering? lineNumbering = lnNumEl is not null
            ? new WordReadLineNumbering(
                TryParseInt(GetLocalAttr(lnNumEl, "countBy")),
                TryParseInt(GetLocalAttr(lnNumEl, "start")),
                TryParseInt(GetLocalAttr(lnNumEl, "distance")),
                GetLocalAttr(lnNumEl, "restart"))
            : null;

        XElement? paperSrcEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "paperSrc");
        int? paperFirst = TryParseInt(GetLocalAttr(paperSrcEl, "first"));
        int? paperOther = TryParseInt(GetLocalAttr(paperSrcEl, "other"));

        XElement? formProtEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "formProt");
        bool? formProt = formProtEl is not null ? IsToggleEnabled(formProtEl) : null;

        XElement? printerEl = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "printerSettings");
        string? printerRid = GetLocalAttr(printerEl, "id");
        string? printerPath = !string.IsNullOrEmpty(printerRid) && docRels.TryGetValue(printerRid, out RelEntry pRel) && !pRel.IsExternal
            ? pRel.ResolvedPath
            : null;

        WordReadNoteProperties? secFnPr = ParseNoteProperties(sectPr, "footnotePr");
        WordReadNoteProperties? secEnPr = ParseNoteProperties(sectPr, "endnotePr");

        return new WordReadSection(
            sectionIndex, breakType, wTwips, hTwips, orient,
            mTop, mRight, mBottom, mLeft, mHeader, mFooter, mGutter,
            colCount, colSpace, colSep, colEqual, diffFirst,
            pgNumStart, pgNumFmt, vAlign, dir, hasBorders, hdrPaths, ftrPaths,
            lineNumbering, paperFirst, paperOther, formProt, printerRid, printerPath, secFnPr, secEnPr);
    }

    private static void CollectFormattingRevisionsAndEditableRanges(
        XElement body,
        List<WordReadFormattingRevision> revisions,
        List<WordReadEditableRange> editableRanges)
    {
        foreach (XElement el in body.Descendants())
        {
            string local = el.Name.LocalName;
            if (local is "rPrChange" or "pPrChange" or "tblPrChange" or "trPrChange" or "tcPrChange" or "sectPrChange" or "tblGridChange")
            {
                revisions.Add(new WordReadFormattingRevision(
                    local,
                    GetLocalAttr(el, "id"),
                    GetLocalAttr(el, "author") ?? string.Empty,
                    ParseOptionalUtc(GetLocalAttr(el, "date"))));
            }
            else if (local == "permStart")
            {
                string id = GetLocalAttr(el, "id") ?? string.Empty;
                editableRanges.Add(new WordReadEditableRange(id, GetLocalAttr(el, "edGrp"), GetLocalAttr(el, "ed")));
            }
        }
    }

    private static WordReadBorders? ParseBordersElement(XElement? bordersEl)
    {
        if (bordersEl is null) return null;
        WordReadBorder? top = null, left = null, bottom = null, right = null, insideH = null, insideV = null, tl2br = null, tr2bl = null;
        foreach (XElement edge in bordersEl.Elements())
        {
            WordReadBorder parsed = ParseSingleBorder(edge);
            switch (edge.Name.LocalName)
            {
                case "top": top = parsed; break;
                case "left":
                case "start": left = parsed; break;
                case "bottom": bottom = parsed; break;
                case "right":
                case "end": right = parsed; break;
                case "insideH": insideH = parsed; break;
                case "insideV": insideV = parsed; break;
                case "tl2br": tl2br = parsed; break;
                case "tr2bl": tr2bl = parsed; break;
            }
        }

        if (top is null && left is null && bottom is null && right is null &&
            insideH is null && insideV is null && tl2br is null && tr2bl is null)
        {
            return null;
        }

        return new WordReadBorders(top, left, bottom, right, insideH, insideV, tl2br, tr2bl);
    }

    private static WordReadBorder ParseSingleBorder(XElement edge)
    {
        string style = GetLocalAttr(edge, "val") ?? "none";
        string? rawColor = GetLocalAttr(edge, "color");
        string? colorHex = !string.IsNullOrWhiteSpace(rawColor) &&
                           !string.Equals(rawColor, "auto", StringComparison.OrdinalIgnoreCase) &&
                           DocumentColor.TryNormalizeHex(rawColor, out string norm)
            ? norm
            : null;
        double? widthPt = TryParseDouble(GetLocalAttr(edge, "sz")) is { } sz ? sz / 8.0 : null;
        int? spacePt = TryParseInt(GetLocalAttr(edge, "space"));
        return new WordReadBorder(style, colorHex, widthPt, spacePt);
    }

    private static string? ParseShadingFillHex(XElement shdEl)
    {
        string? fill = GetLocalAttr(shdEl, "fill");
        if (!string.IsNullOrWhiteSpace(fill) &&
            !string.Equals(fill, "auto", StringComparison.OrdinalIgnoreCase) &&
            DocumentColor.TryNormalizeHex(fill, out string norm))
        {
            return norm;
        }

        return null;
    }

    private const int MaxThreadLocalTextBuilderCapacity = 64 * 1024;

    [ThreadStatic]
    private static StringBuilder? t_reusableTextBuilder;

    private static StringBuilder RentTextBuilder(int minCapacity = 256)
    {
        StringBuilder? sb = t_reusableTextBuilder;
        if (sb is not null)
        {
            t_reusableTextBuilder = null;
            sb.Clear();
            if (sb.Capacity < minCapacity)
            {
                sb.EnsureCapacity(minCapacity);
            }

            return sb;
        }

        return new StringBuilder(minCapacity);
    }

    private static void ReturnTextBuilder(StringBuilder sb)
    {
        if (sb.Capacity <= MaxThreadLocalTextBuilderCapacity)
        {
            sb.Clear();
            t_reusableTextBuilder = sb;
        }
    }

    private static string BuildAllText(
        string fullText,
        List<WordReadTable> tables,
        List<WordReadHeaderFooter> headers,
        List<WordReadHeaderFooter> footers,
        List<WordReadFootnote> footnotes,
        List<WordReadEndnote> endnotes,
        List<WordReadComment> comments,
        List<WordReadTextBox> textBoxes)
    {
        if (tables.Count == 0 &&
            headers.Count == 0 &&
            footers.Count == 0 &&
            footnotes.Count == 0 &&
            endnotes.Count == 0 &&
            comments.Count == 0 &&
            textBoxes.Count == 0)
        {
            return fullText;
        }

        StringBuilder sb = RentTextBuilder(fullText.Length + 256);
        try
        {
            AppendNonEmptyLine(sb, fullText);
            AppendTableTexts(sb, tables);
            foreach (WordReadHeaderFooter h in headers)
            {
                AppendNonEmptyLine(sb, h.Text);
                AppendTableTexts(sb, h.Tables);
            }

            foreach (WordReadHeaderFooter f in footers)
            {
                AppendNonEmptyLine(sb, f.Text);
                AppendTableTexts(sb, f.Tables);
            }

            foreach (WordReadFootnote fn in footnotes) AppendNonEmptyLine(sb, fn.Text);
            foreach (WordReadEndnote en in endnotes) AppendNonEmptyLine(sb, en.Text);
            foreach (WordReadComment cm in comments) AppendNonEmptyLine(sb, cm.Text);
            foreach (WordReadTextBox tb in textBoxes)
            {
                AppendNonEmptyLine(sb, tb.Text);
                AppendTableTexts(sb, tb.Tables);
            }

            return sb.ToString();
        }
        finally
        {
            ReturnTextBuilder(sb);
        }
    }

    private static void AppendTableTexts(StringBuilder sb, IReadOnlyList<WordReadTable> tables)
    {
        for (int t = 0; t < tables.Count; t++)
        {
            IReadOnlyList<WordReadTableRow> rows = tables[t].Rows;
            for (int r = 0; r < rows.Count; r++)
            {
                IReadOnlyList<WordReadTableCell> cells = rows[r].Cells;
                for (int c = 0; c < cells.Count; c++)
                {
                    AppendNonEmptyLine(sb, cells[c].Text);
                    if (cells[c].NestedTables.Count > 0)
                    {
                        AppendTableTexts(sb, cells[c].NestedTables);
                    }
                }
            }
        }
    }

    private static void AppendNonEmptyLine(StringBuilder sb, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (sb.Length > 0) sb.AppendLine();
        sb.Append(text);
    }

    private static string JoinParagraphTexts(List<WordReadParagraph> paragraphs)
    {
        if (paragraphs.Count == 0)
        {
            return string.Empty;
        }

        if (paragraphs.Count == 1)
        {
            return paragraphs[0].Text;
        }

        string? singleNonEmpty = null;
        int nonEmptyCount = 0;
        for (int i = 0; i < paragraphs.Count; i++)
        {
            string t = paragraphs[i].Text;
            if (t.Length > 0)
            {
                singleNonEmpty = t;
                nonEmptyCount++;
            }
        }

        if (nonEmptyCount == 0)
        {
            return string.Empty;
        }

        if (nonEmptyCount == 1)
        {
            return singleNonEmpty!;
        }

        StringBuilder sb = RentTextBuilder();
        try
        {
            for (int i = 0; i < paragraphs.Count; i++)
            {
                if (paragraphs[i].Text.Length == 0) continue;
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(paragraphs[i].Text);
            }

            return sb.ToString();
        }
        finally
        {
            ReturnTextBuilder(sb);
        }
    }

    private static int? TryParseInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) ? val : null;

    private static double? TryParseDouble(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val) ? val : null;

    private static bool IsOptionalOnAttrTrue(string? val) =>
        string.Equals(val, "1", StringComparison.Ordinal) ||
        string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(val, "on", StringComparison.OrdinalIgnoreCase);

    private static bool IsOptionalOffAttr(string? val) =>
        string.Equals(val, "0", StringComparison.Ordinal) ||
        string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(val, "off", StringComparison.OrdinalIgnoreCase);
}
