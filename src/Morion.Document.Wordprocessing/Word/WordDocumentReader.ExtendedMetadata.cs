using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Word;

public static partial class WordDocumentReader
{
    private const string RelCommentsExtendedSuffix = "/commentsExtended";
    private const string RelCommentsIdsSuffix = "/commentsIds";
    private const string RelCommentsExtensibleSuffix = "/commentsExtensible";
    private const string RelPeopleSuffix = "/people";
    private const string RelFontTableSuffix = "/fontTable";

    private static List<WordReadThreadedCommentInfo> ParseThreadedComments(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels)
    {
        var result = new List<WordReadThreadedCommentInfo>();
        string? commentsPath = FindRelTargetPath(docRels, RelCommentsSuffix) ?? "word/comments.xml";
        XDocument? commentsDoc = LoadXmlPart(xmlMap, commentsPath);
        if (commentsDoc?.Root is null) return result;

        var exMap = new Dictionary<string, (string? ParentParaId, bool IsResolved)>(StringComparer.OrdinalIgnoreCase);
        string? exPath = FindRelTargetPath(docRels, RelCommentsExtendedSuffix) ?? "word/commentsExtended.xml";
        XDocument? exDoc = LoadXmlPart(xmlMap, exPath);
        if (exDoc?.Root is not null)
        {
            foreach (XElement ce in exDoc.Root.Elements().Where(e => e.Name.LocalName == "commentEx"))
            {
                string? paraId = GetLocalAttr(ce, "paraId");
                if (string.IsNullOrEmpty(paraId)) continue;
                string? parentParaId = GetLocalAttr(ce, "paraIdParent");
                string? doneStr = GetLocalAttr(ce, "done");
                bool done = string.Equals(doneStr, "1", StringComparison.Ordinal) ||
                            string.Equals(doneStr, "true", StringComparison.OrdinalIgnoreCase);
                exMap[paraId] = (parentParaId, done);
            }
        }

        var paraToDurable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? idsPath = FindRelTargetPath(docRels, RelCommentsIdsSuffix) ?? "word/commentsIds.xml";
        XDocument? idsDoc = LoadXmlPart(xmlMap, idsPath);
        if (idsDoc?.Root is not null)
        {
            foreach (XElement cid in idsDoc.Root.Elements().Where(e => e.Name.LocalName == "commentId"))
            {
                string? paraId = GetLocalAttr(cid, "paraId");
                string? durableId = GetLocalAttr(cid, "durableId");
                if (!string.IsNullOrEmpty(paraId) && !string.IsNullOrEmpty(durableId))
                {
                    paraToDurable[paraId] = durableId;
                }
            }
        }

        var durableToDate = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        string? cexPath = FindRelTargetPath(docRels, RelCommentsExtensibleSuffix) ?? "word/commentsExtensible.xml";
        XDocument? cexDoc = LoadXmlPart(xmlMap, cexPath);
        if (cexDoc?.Root is not null)
        {
            foreach (XElement cex in cexDoc.Root.Elements().Where(e => e.Name.LocalName == "commentExtensible"))
            {
                string? durableId = GetLocalAttr(cex, "durableId");
                DateTime? dt = ParseOptionalUtc(GetLocalAttr(cex, "dateUtc"));
                if (!string.IsNullOrEmpty(durableId) && dt.HasValue)
                {
                    durableToDate[durableId] = dt.Value;
                }
            }
        }

        var paraToCommentId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rawEntries = new List<(string Id, string Author, string Text, string? ParaId, DateTime? Date, List<WordReadParagraph> Paras)>();
        string commentsDir = Path.GetDirectoryName(commentsPath)?.Replace('\\', '/') ?? "word";
        Dictionary<string, RelEntry> commentRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(commentsPath)), commentsDir);

        foreach (XElement cm in commentsDoc.Root.Elements().Where(e => e.Name.LocalName == "comment"))
        {
            string id = GetLocalAttr(cm, "id") ?? string.Empty;
            string author = GetLocalAttr(cm, "author") ?? string.Empty;
            DateTime? cmDate = ParseOptionalUtc(GetLocalAttr(cm, "date"));

            var paras = new List<WordReadParagraph>();
            var tables = new List<WordReadTable>();
            ParseContainerChildren(cm, commentRels, styleHeadingLevels, paras, tables, null, null, readCtx: null);

            string? lastParaId = null;
            foreach (XElement p in cm.Elements().Where(e => e.Name.LocalName == "p"))
            {
                string? pid = GetLocalAttr(p, "paraId");
                if (!string.IsNullOrEmpty(pid))
                {
                    lastParaId = pid;
                    if (!string.IsNullOrEmpty(id))
                    {
                        paraToCommentId[pid] = id;
                    }
                }
            }

            rawEntries.Add((id, author, JoinParagraphTexts(paras), lastParaId, cmDate, paras));
        }

        for (int i = 0; i < rawEntries.Count; i++)
        {
            (string id, string author, string text, string? paraId, DateTime? cmDate, List<WordReadParagraph> paras) = rawEntries[i];
            string? parentParaId = null;
            bool isResolved = false;
            if (!string.IsNullOrEmpty(paraId) && exMap.TryGetValue(paraId, out (string? ParentParaId, bool IsResolved) exInfo))
            {
                parentParaId = exInfo.ParentParaId;
                isResolved = exInfo.IsResolved;
            }

            string? parentCommentId = !string.IsNullOrEmpty(parentParaId) && paraToCommentId.TryGetValue(parentParaId, out string? pcid)
                ? pcid
                : null;
            string? durableId = !string.IsNullOrEmpty(paraId) && paraToDurable.TryGetValue(paraId, out string? did)
                ? did
                : null;
            DateTime? finalDate = !string.IsNullOrEmpty(durableId) && durableToDate.TryGetValue(durableId, out DateTime cexDt)
                ? cexDt
                : cmDate;

            result.Add(new WordReadThreadedCommentInfo(
                id, author, text, paraId, parentParaId, parentCommentId, isResolved, durableId, finalDate, paras));
        }

        return result;
    }

    private static List<WordReadPerson> ParsePeople(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadPerson>();
        string? peoplePath = FindRelTargetPath(docRels, RelPeopleSuffix) ?? "word/people.xml";
        XDocument? doc = LoadXmlPart(xmlMap, peoplePath);
        if (doc?.Root is null) return result;

        foreach (XElement personEl in doc.Root.Elements().Where(e => e.Name.LocalName == "person"))
        {
            string? author = GetLocalAttr(personEl, "author");
            if (string.IsNullOrWhiteSpace(author)) continue;
            XElement? presence = personEl.Elements().FirstOrDefault(e => e.Name.LocalName == "presenceInfo");
            result.Add(new WordReadPerson(
                author,
                GetLocalAttr(presence, "providerId"),
                GetLocalAttr(presence, "userId")));
        }

        return result;
    }

    private static (string? WrapStyle, double? CropLeft, double? CropTop, double? CropRight, double? CropBottom) ParseWrapAndCropInfo(
        XElement anchorOrInline,
        XElement? blip)
    {
        string? wrapStyle = null;
        if (anchorOrInline.Name.LocalName == "anchor")
        {
            if (anchorOrInline.Elements().Any(e => e.Name.LocalName == "wrapSquare")) wrapStyle = "square";
            else if (anchorOrInline.Elements().Any(e => e.Name.LocalName == "wrapTight")) wrapStyle = "tight";
            else if (anchorOrInline.Elements().Any(e => e.Name.LocalName == "wrapTopAndBottom")) wrapStyle = "topAndBottom";
            else if (anchorOrInline.Elements().Any(e => e.Name.LocalName == "wrapThrough")) wrapStyle = "through";
            else if (anchorOrInline.Elements().Any(e => e.Name.LocalName == "wrapNone"))
            {
                bool behind = string.Equals(GetLocalAttr(anchorOrInline, "behindDoc"), "1", StringComparison.Ordinal);
                wrapStyle = behind ? "behindText" : "inFrontOfText";
            }
        }
        else
        {
            wrapStyle = "inline";
        }

        double? cropL = null, cropT = null, cropR = null, cropB = null;
        XElement? blipFill = blip?.Parent;
        XElement? srcRect = blipFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "srcRect");
        if (srcRect is not null)
        {
            cropL = ParsePerThousandPercent(GetLocalAttr(srcRect, "l"));
            cropT = ParsePerThousandPercent(GetLocalAttr(srcRect, "t"));
            cropR = ParsePerThousandPercent(GetLocalAttr(srcRect, "r"));
            cropB = ParsePerThousandPercent(GetLocalAttr(srcRect, "b"));
        }

        return (wrapStyle, cropL, cropT, cropR, cropB);
    }

    private static void ParseDrawingShapesInContainer(
        XElement anchorOrInline,
        string containerName,
        long cx,
        long cy,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        WordReadContext readCtx)
    {
        XElement? graphicData = anchorOrInline.Descendants().FirstOrDefault(e => e.Name.LocalName == "graphicData");
        if (graphicData is null) return;

        foreach (XElement child in graphicData.Elements())
        {
            if (child.Name.LocalName == "wsp")
            {
                readCtx.Shapes.Add(ParseWspElement(child, containerName, cx, cy, rels, styleHeadingLevels));
            }
            else if (child.Name.LocalName == "wgp")
            {
                var children = new List<WordReadDrawingShape>();
                foreach (XElement sub in child.Elements())
                {
                    if (sub.Name.LocalName == "wsp")
                    {
                        children.Add(ParseWspElement(sub, string.Empty, 0, 0, rels, styleHeadingLevels));
                    }
                }

                string groupText = string.Join("\n", children.Where(c => c.Text.Length > 0).Select(c => c.Text));
                readCtx.Shapes.Add(new WordReadDrawingShape(
                    containerName,
                    "group",
                    IsTextBox: false,
                    IsGroup: true,
                    WidthInches: cx > 0 ? cx / 914400.0 : null,
                    HeightInches: cy > 0 ? cy / 914400.0 : null,
                    Text: groupText,
                    FillColorHex: null,
                    Children: children));
            }
        }
    }

    private static WordReadDrawingShape ParseWspElement(
        XElement wsp,
        string fallbackName,
        long fallbackCx,
        long fallbackCy,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels)
    {
        XElement? cNvPr = wsp.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");
        string name = GetLocalAttr(cNvPr, "name") ?? fallbackName;

        XElement? cNvSpPr = wsp.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvSpPr");
        bool isTxBoxAttr = string.Equals(GetLocalAttr(cNvSpPr, "txBox"), "1", StringComparison.Ordinal) ||
                           string.Equals(GetLocalAttr(cNvSpPr, "txBox"), "true", StringComparison.OrdinalIgnoreCase);

        XElement? spPr = wsp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        string? preset = GetLocalAttr(spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom"), "prst");
        string? fillHex = GetLocalAttr(
            spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "srgbClr"),
            "val");

        XElement? ext = spPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        long cx = long.TryParse(GetLocalAttr(ext, "cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedCx) ? parsedCx : fallbackCx;
        long cy = long.TryParse(GetLocalAttr(ext, "cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedCy) ? parsedCy : fallbackCy;

        string text = string.Empty;
        XElement? txbx = wsp.Elements().FirstOrDefault(e => e.Name.LocalName == "txbx");
        XElement? txbxContent = txbx?.Elements().FirstOrDefault(e => e.Name.LocalName == "txbxContent");
        if (txbxContent is not null)
        {
            var paras = new List<WordReadParagraph>();
            var tables = new List<WordReadTable>();
            ParseContainerChildren(txbxContent, rels, styleHeadingLevels, paras, tables, null, null, readCtx: null);
            text = JoinParagraphTexts(paras);
        }

        return new WordReadDrawingShape(
            name,
            preset,
            IsTextBox: isTxBoxAttr || txbx is not null,
            IsGroup: false,
            WidthInches: cx > 0 ? cx / 914400.0 : null,
            HeightInches: cy > 0 ? cy / 914400.0 : null,
            Text: text,
            FillColorHex: fillHex,
            Children: Array.Empty<WordReadDrawingShape>());
    }

    private static WordReadLegacyFormField? TryParseLegacyFormField(XElement ffData)
    {
        string name = GetLocalAttr(ffData.Elements().FirstOrDefault(e => e.Name.LocalName == "name"), "val") ?? string.Empty;
        XElement? enabledEl = ffData.Elements().FirstOrDefault(e => e.Name.LocalName == "enabled");
        bool enabled = enabledEl is null || IsToggleEnabled(enabledEl);

        XElement? checkBox = ffData.Elements().FirstOrDefault(e => e.Name.LocalName == "checkBox");
        if (checkBox is not null)
        {
            XElement? checkedEl = checkBox.Elements().FirstOrDefault(e => e.Name.LocalName == "checked")
                ?? checkBox.Elements().FirstOrDefault(e => e.Name.LocalName == "default");
            bool isChecked = checkedEl is not null && IsToggleEnabled(checkedEl);
            return new WordReadLegacyFormField(
                WordLegacyFormFieldKind.CheckBox, name, enabled, null, null, null, isChecked, Array.Empty<string>(), null);
        }

        XElement? ddList = ffData.Elements().FirstOrDefault(e => e.Name.LocalName == "ddList");
        if (ddList is not null)
        {
            var entries = new List<string>();
            foreach (XElement le in ddList.Elements().Where(e => e.Name.LocalName == "listEntry"))
            {
                entries.Add(GetLocalAttr(le, "val") ?? string.Empty);
            }

            int? sel = TryParseInt(GetLocalAttr(ddList.Elements().FirstOrDefault(e => e.Name.LocalName == "result"), "val"))
                ?? TryParseInt(GetLocalAttr(ddList.Elements().FirstOrDefault(e => e.Name.LocalName == "default"), "val"));
            string? selectedText = sel.HasValue && (uint)sel.Value < (uint)entries.Count ? entries[sel.Value] : null;
            return new WordReadLegacyFormField(
                WordLegacyFormFieldKind.DropDownList, name, enabled, null, selectedText, null, null, entries, sel);
        }

        XElement? textInput = ffData.Elements().FirstOrDefault(e => e.Name.LocalName == "textInput");
        if (textInput is not null)
        {
            string? defText = GetLocalAttr(textInput.Elements().FirstOrDefault(e => e.Name.LocalName == "default"), "val");
            int? maxLen = TryParseInt(GetLocalAttr(textInput.Elements().FirstOrDefault(e => e.Name.LocalName == "maxLength"), "val"));
            return new WordReadLegacyFormField(
                WordLegacyFormFieldKind.TextInput, name, enabled, defText, defText, maxLen, null, Array.Empty<string>(), null);
        }

        return null;
    }

    private static List<WordReadBibliographySource> ParseBibliographySources(List<WordReadCustomXmlPart> customXmlParts)
    {
        var result = new List<WordReadBibliographySource>();
        for (int i = 0; i < customXmlParts.Count; i++)
        {
            string xml = customXmlParts[i].XmlContent;
            if (!xml.Contains("Sources", StringComparison.Ordinal)) continue;

            XDocument doc;
            try
            {
                doc = OoxmlXmlSecurity.ParseSecureXDocument(xml);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                continue;
            }

            if (doc.Root?.Name.LocalName != "Sources") continue;
            foreach (XElement src in doc.Root.Elements().Where(e => e.Name.LocalName == "Source"))
            {
                string tag = src.Elements().FirstOrDefault(e => e.Name.LocalName == "Tag")?.Value ?? string.Empty;
                if (string.IsNullOrWhiteSpace(tag)) continue;

                var authors = new List<WordBibliographyAuthor>();
                foreach (XElement person in src.Descendants().Where(e => e.Name.LocalName == "Person"))
                {
                    string first = person.Elements().FirstOrDefault(e => e.Name.LocalName == "First")?.Value ?? string.Empty;
                    string last = person.Elements().FirstOrDefault(e => e.Name.LocalName == "Last")?.Value ?? string.Empty;
                    string? middle = person.Elements().FirstOrDefault(e => e.Name.LocalName == "Middle")?.Value;
                    authors.Add(new WordBibliographyAuthor(first, last, middle));
                }

                result.Add(new WordReadBibliographySource(
                    tag,
                    src.Elements().FirstOrDefault(e => e.Name.LocalName == "SourceType")?.Value,
                    src.Elements().FirstOrDefault(e => e.Name.LocalName == "Title")?.Value,
                    src.Elements().FirstOrDefault(e => e.Name.LocalName == "Year")?.Value,
                    src.Elements().FirstOrDefault(e => e.Name.LocalName == "City")?.Value,
                    src.Elements().FirstOrDefault(e => e.Name.LocalName == "Publisher")?.Value,
                    authors));
            }
        }

        return result;
    }

    private static WordReadMailMergeSettings? ParseMailMergeSettings(XDocument? settingsXml, Dictionary<string, XDocument> xmlMap)
    {
        XElement? mm = settingsXml?.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "mailMerge");
        if (mm is null) return null;

        Dictionary<string, RelEntry> settingsRels = ParseRelationships(LoadXmlPart(xmlMap, "word/_rels/settings.xml.rels"), "word");
        string? dsRid = GetLocalAttr(mm.Elements().FirstOrDefault(e => e.Name.LocalName == "dataSource"), "id");
        string? dataSourceUri = !string.IsNullOrEmpty(dsRid) && settingsRels.TryGetValue(dsRid, out RelEntry rel)
            ? rel.ResolvedPath
            : null;

        return new WordReadMailMergeSettings(
            GetLocalAttr(mm.Elements().FirstOrDefault(e => e.Name.LocalName == "mainDocumentType"), "val"),
            GetLocalAttr(mm.Elements().FirstOrDefault(e => e.Name.LocalName == "dataType"), "val"),
            dataSourceUri,
            GetLocalAttr(mm.Elements().FirstOrDefault(e => e.Name.LocalName == "query"), "val"),
            GetLocalAttr(mm.Elements().FirstOrDefault(e => e.Name.LocalName == "connectString"), "val"),
            mm.Elements().Any(e => e.Name.LocalName == "linkToQuery"));
    }

    private static List<WordReadFontInfo> ParseFontTable(Dictionary<string, XDocument> xmlMap, Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadFontInfo>();
        string? path = FindRelTargetPath(docRels, RelFontTableSuffix) ?? "word/fontTable.xml";
        XDocument? doc = LoadXmlPart(xmlMap, path);
        if (doc?.Root is null) return result;

        foreach (XElement f in doc.Root.Elements().Where(e => e.Name.LocalName == "font"))
        {
            string? name = GetLocalAttr(f, "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            result.Add(new WordReadFontInfo(
                name,
                GetLocalAttr(f.Elements().FirstOrDefault(e => e.Name.LocalName == "charset"), "val"),
                GetLocalAttr(f.Elements().FirstOrDefault(e => e.Name.LocalName == "family"), "val"),
                GetLocalAttr(f.Elements().FirstOrDefault(e => e.Name.LocalName == "pitch"), "val")));
        }

        return result;
    }

    private static List<WordReadAltChunk> ParseAltChunks(XElement? body, Dictionary<string, RelEntry> docRels, XDocument? ctDoc)
    {
        var result = new List<WordReadAltChunk>();
        if (body is null) return result;

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ctDoc?.Root is not null)
        {
            foreach (XElement el in ctDoc.Root.Elements())
            {
                if (el.Name.LocalName == "Override")
                {
                    string? pn = (string?)el.Attribute("PartName");
                    string? ct = (string?)el.Attribute("ContentType");
                    if (!string.IsNullOrEmpty(pn) && !string.IsNullOrEmpty(ct)) overrides[pn.TrimStart('/')] = ct;
                }
                else if (el.Name.LocalName == "Default")
                {
                    string? ext = (string?)el.Attribute("Extension");
                    string? ct = (string?)el.Attribute("ContentType");
                    if (!string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(ct)) defaults[ext] = ct;
                }
            }
        }

        foreach (XElement chunk in body.Elements().Where(e => e.Name.LocalName == "altChunk"))
        {
            string? rid = GetLocalAttr(chunk, "id");
            if (string.IsNullOrEmpty(rid)) continue;
            string? path = docRels.TryGetValue(rid, out RelEntry rel) ? rel.ResolvedPath : null;
            string? ct = null;
            if (!string.IsNullOrEmpty(path))
            {
                if (!overrides.TryGetValue(path, out ct))
                {
                    int dot = path.LastIndexOf('.');
                    if (dot >= 0 && dot + 1 < path.Length)
                    {
                        defaults.TryGetValue(path[(dot + 1)..], out ct);
                    }
                }
            }

            result.Add(new WordReadAltChunk(rid, path, ct));
        }

        return result;
    }

    private static WordReadNoteProperties? ParseNoteProperties(XElement? container, string localName)
    {
        XElement? pr = container?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        if (pr is null) return null;

        return new WordReadNoteProperties(
            GetLocalAttr(pr.Elements().FirstOrDefault(e => e.Name.LocalName == "pos"), "val"),
            GetLocalAttr(pr.Elements().FirstOrDefault(e => e.Name.LocalName == "numFmt"), "val"),
            TryParseInt(GetLocalAttr(pr.Elements().FirstOrDefault(e => e.Name.LocalName == "numStart"), "val")),
            GetLocalAttr(pr.Elements().FirstOrDefault(e => e.Name.LocalName == "numRestart"), "val"));
    }

    private static string? FindRelTargetPath(Dictionary<string, RelEntry> rels, string suffix)
    {
        foreach (RelEntry rel in rels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return rel.ResolvedPath;
            }
        }

        return null;
    }

    private static double? ParsePerThousandPercent(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v / 1000.0 : null;
}
