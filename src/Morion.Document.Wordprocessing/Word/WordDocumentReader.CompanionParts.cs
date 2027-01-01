using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Core;
using Morion.Document.Diagrams;
using Morion.Document.Equations;

namespace Morion.Document.Word;

public static partial class WordDocumentReader
{
    private const string RelGlossarySuffix = "/glossaryDocument";
    private const string RelDocumentTasksSuffix = "/documenttasks";
    private const string RelWebSettingsSuffix = "/webSettings";
    private const string RelStylesWithEffectsSuffix = "/stylesWithEffects";
    private const string RelPrinterSettingsSuffix = "/printerSettings";
    private const string RelRecipientDataSuffix = "/recipientData";
    private const string RelFontSuffix = "/font";
    private const string RelChartSuffix = "/chart";
    private const string RelChartExSuffix = "/chartEx";

    private static WordReadCompanionBundle ParseCompanionParts(
        ZipArchive archive,
        Dictionary<string, XDocument> xmlMap,
        XDocument docXml,
        XElement? body,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels,
        XDocument? settingsXml,
        List<WordReadCustomXmlPart> customXmlParts,
        WordReadContext readCtx)
    {
        List<WordReadGlossaryEntry> glossaryEntries = ParseGlossaryEntries(xmlMap, docRels, styleHeadingLevels);
        List<WordReadDocumentTask> tasks = ParseDocumentTasks(xmlMap, docRels);
        WordReadWebSettings? webSettings = ParseWebSettings(xmlMap, docRels);
        bool hasStylesWithEffects = HasStylesWithEffectsPart(xmlMap, docRels);
        long totalBinaryBytes = 0;
        List<WordReadPrinterSettings> printerSettings = ParsePrinterSettingsParts(archive, body, docRels, ref totalBinaryBytes);
        List<WordReadMailMergeRecipient> recipients = ParseMailMergeRecipients(settingsXml, xmlMap);
        List<WordReadEmbeddedFont> embeddedFonts = ParseEmbeddedFonts(archive, xmlMap, docRels, ref totalBinaryBytes);
        WordReadCoverPageProperties? coverPageProps = ParseCoverPageProperties(customXmlParts);
        List<WordReadSmartArtDiagram> smartArts = ParseSmartArtDiagrams(body, xmlMap, docRels);
        List<WordReadChart> charts = ParseCharts(body, xmlMap, docRels);
        List<WordReadExtendedChart> extendedCharts = ParseExtendedCharts(body, xmlMap, docRels);
        byte[]? thumbnailBytes = OoxmlThumbnailCodec.ReadThumbnail(archive);
        WordReadDocumentSettings? docSettings = ParseDocumentSettings(settingsXml);
        IReadOnlyDictionary<string, string> docVars = docSettings?.DocumentVariables
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        string? bgHex = ParseDocumentBackgroundColor(docXml);
        List<WordReadEditableRange> editableRanges = readCtx.EditableRanges;

        return new WordReadCompanionBundle
        {
            GlossaryEntries = glossaryEntries,
            Tasks = tasks,
            WebSettings = webSettings,
            HasStylesWithEffects = hasStylesWithEffects,
            PrinterSettingsParts = printerSettings,
            MailMergeRecipients = recipients,
            EmbeddedFonts = embeddedFonts,
            SmartTags = readCtx.SmartTags,
            CoverPageProperties = coverPageProps,
            SmartArtDiagrams = smartArts,
            Charts = charts,
            ExtendedCharts = extendedCharts,
            ThumbnailBytes = thumbnailBytes,
            DocumentVariables = docVars,
            DocumentSettings = docSettings,
            Equations = readCtx.Equations,
            BackgroundColorHex = bgHex,
            EditableRanges = editableRanges
        };
    }

    private static List<WordReadGlossaryEntry> ParseGlossaryEntries(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        Dictionary<string, int> styleHeadingLevels)
    {
        var result = new List<WordReadGlossaryEntry>();
        string? path = FindRelTargetPath(docRels, RelGlossarySuffix) ?? "word/glossary/document.xml";
        XDocument? doc = LoadXmlPart(xmlMap, path);
        if (doc?.Root is null) return result;

        XElement? docParts = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "docParts");
        if (docParts is null) return result;

        string dir = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "word/glossary";
        Dictionary<string, RelEntry> glossaryRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(path)), dir);

        foreach (XElement dp in docParts.Elements().Where(e => e.Name.LocalName == "docPart"))
        {
            XElement? pr = dp.Elements().FirstOrDefault(e => e.Name.LocalName == "docPartPr");
            string name = GetLocalAttr(pr?.Elements().FirstOrDefault(e => e.Name.LocalName == "name"), "val") ?? string.Empty;
            XElement? cat = pr?.Elements().FirstOrDefault(e => e.Name.LocalName == "category");
            string? category = GetLocalAttr(cat?.Elements().FirstOrDefault(e => e.Name.LocalName == "name"), "val");
            string? gallery = GetLocalAttr(cat?.Elements().FirstOrDefault(e => e.Name.LocalName == "gallery"), "val");
            string? description = GetLocalAttr(pr?.Elements().FirstOrDefault(e => e.Name.LocalName == "description"), "val");
            string? guid = GetLocalAttr(pr?.Elements().FirstOrDefault(e => e.Name.LocalName == "guid"), "val");

            var paras = new List<WordReadParagraph>();
            var tables = new List<WordReadTable>();
            XElement? body = dp.Elements().FirstOrDefault(e => e.Name.LocalName == "docPartBody");
            if (body is not null)
            {
                ParseContainerChildren(body, glossaryRels, styleHeadingLevels, paras, tables, null, null, readCtx: null);
            }

            result.Add(new WordReadGlossaryEntry(name, category, gallery, description, guid, JoinParagraphTexts(paras), paras));
        }

        return result;
    }

    private static List<WordReadDocumentTask> ParseDocumentTasks(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadDocumentTask>();
        string? path = FindRelTargetPath(docRels, RelDocumentTasksSuffix) ?? "word/tasks.xml";
        XDocument? doc = LoadXmlPart(xmlMap, path);
        if (doc?.Root is null) return result;

        foreach (XElement taskEl in doc.Root.Elements().Where(e => e.Name.LocalName == "Task"))
        {
            string taskId = GetLocalAttr(taskEl, "id") ?? string.Empty;
            XElement? anchor = taskEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Anchor");
            string? commentAnchorId = GetLocalAttr(anchor?.Elements().FirstOrDefault(e => e.Name.LocalName == "Comment"), "id");

            string? title = null;
            string? authorName = null;
            string? authorUserId = null;
            string? assigneeName = null;
            string? assigneeUserId = null;
            int? percentComplete = null;
            DateTime? startDate = null;
            DateTime? dueDate = null;
            int? priority = null;
            int eventCount = 0;

            XElement? history = taskEl.Elements().FirstOrDefault(e => e.Name.LocalName == "History");
            if (history is not null)
            {
                foreach (XElement ev in history.Elements().Where(e => e.Name.LocalName == "Event"))
                {
                    eventCount++;
                    XElement? attr = ev.Elements().FirstOrDefault(e => e.Name.LocalName == "Attribution");
                    if (attr is not null && authorName is null)
                    {
                        authorName = GetLocalAttr(attr, "userName");
                        authorUserId = GetLocalAttr(attr, "userId");
                    }

                    foreach (XElement child in ev.Elements())
                    {
                        switch (child.Name.LocalName)
                        {
                            case "SetTitle":
                                title = GetLocalAttr(child, "title");
                                break;
                            case "Assign":
                                assigneeName = GetLocalAttr(child, "userName");
                                assigneeUserId = GetLocalAttr(child, "userId");
                                break;
                            case "Unassign":
                            case "UnassignAll":
                                assigneeName = null;
                                assigneeUserId = null;
                                break;
                            case "Progress":
                                percentComplete = TryParseInt(GetLocalAttr(child, "percentComplete"));
                                break;
                            case "Schedule":
                                if (ParseOptionalUtc(GetLocalAttr(child, "startDate")) is { } st) startDate = st;
                                if (ParseOptionalUtc(GetLocalAttr(child, "dueDate")) is { } due) dueDate = due;
                                break;
                            case "Priority":
                                priority = TryParseInt(GetLocalAttr(child, "value"));
                                break;
                        }
                    }
                }
            }

            result.Add(new WordReadDocumentTask(
                taskId, title, authorName, authorUserId, assigneeName, assigneeUserId,
                percentComplete, startDate, dueDate, commentAnchorId, priority, eventCount));
        }

        return result;
    }

    private static WordReadWebSettings? ParseWebSettings(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        string? path = FindRelTargetPath(docRels, RelWebSettingsSuffix) ?? "word/webSettings.xml";
        XDocument? doc = LoadXmlPart(xmlMap, path);
        XElement? root = doc?.Root;
        if (root is null) return null;

        bool optimizeForBrowser = false;
        bool allowPng = false;
        bool? relyOnVml = null;
        bool doNotSaveAsSingleFile = false;
        bool doNotRelyOnCss = false;
        bool doNotOrganizeInFolder = false;
        bool doNotUseLongFileNames = false;
        string? encoding = null;
        int? ppi = null;
        var divs = new List<WordReadWebDiv>();

        foreach (XElement child in root.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "optimizeForBrowser": optimizeForBrowser = IsToggleEnabled(child); break;
                case "allowPNG": allowPng = IsToggleEnabled(child); break;
                case "relyOnVML": relyOnVml = IsToggleEnabled(child); break;
                case "doNotSaveAsSingleFile": doNotSaveAsSingleFile = IsToggleEnabled(child); break;
                case "doNotRelyOnCSS": doNotRelyOnCss = IsToggleEnabled(child); break;
                case "doNotOrganizeInFolder": doNotOrganizeInFolder = IsToggleEnabled(child); break;
                case "doNotUseLongFileNames": doNotUseLongFileNames = IsToggleEnabled(child); break;
                case "encoding": encoding = GetLocalAttr(child, "val"); break;
                case "pixelsPerInch": ppi = TryParseInt(GetLocalAttr(child, "val")); break;
                case "divs":
                    foreach (XElement d in child.Elements().Where(e => e.Name.LocalName == "div"))
                    {
                        int id = TryParseInt(GetLocalAttr(d, "id")) ?? 0;
                        int? ml = TryParseInt(GetLocalAttr(d.Elements().FirstOrDefault(e => e.Name.LocalName == "marLeft"), "val"));
                        int? mr = TryParseInt(GetLocalAttr(d.Elements().FirstOrDefault(e => e.Name.LocalName == "marRight"), "val"));
                        int? mt = TryParseInt(GetLocalAttr(d.Elements().FirstOrDefault(e => e.Name.LocalName == "marTop"), "val"));
                        int? mb = TryParseInt(GetLocalAttr(d.Elements().FirstOrDefault(e => e.Name.LocalName == "marBottom"), "val"));
                        bool bq = d.Elements().FirstOrDefault(e => e.Name.LocalName == "blockQuote") is { } bqe && IsToggleEnabled(bqe);
                        bool bd = d.Elements().FirstOrDefault(e => e.Name.LocalName == "bodyDiv") is { } bde && IsToggleEnabled(bde);
                        divs.Add(new WordReadWebDiv(id, ml, mr, mt, mb, bq, bd));
                    }
                    break;
            }
        }

        return new WordReadWebSettings(
            optimizeForBrowser, allowPng, relyOnVml, doNotSaveAsSingleFile,
            doNotRelyOnCss, doNotOrganizeInFolder, doNotUseLongFileNames, encoding, ppi, divs);
    }

    private static bool HasStylesWithEffectsPart(
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        string? relPath = FindRelTargetPath(docRels, RelStylesWithEffectsSuffix);
        if (!string.IsNullOrEmpty(relPath) && xmlMap.ContainsKey(relPath))
        {
            return true;
        }

        return xmlMap.ContainsKey("word/stylesWithEffects.xml");
    }

    private static List<WordReadPrinterSettings> ParsePrinterSettingsParts(
        ZipArchive archive,
        XElement? body,
        Dictionary<string, RelEntry> docRels,
        ref long totalBinaryBytes)
    {
        var result = new List<WordReadPrinterSettings>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (body is not null)
        {
            var sectPrList = new List<XElement>();
            foreach (XElement child in body.Elements())
            {
                if (child.Name.LocalName == "p")
                {
                    XElement? pSect = child.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "sectPr");
                    if (pSect is not null) sectPrList.Add(pSect);
                }
                else if (child.Name.LocalName == "sectPr")
                {
                    sectPrList.Add(child);
                }
            }

            for (int s = 0; s < sectPrList.Count; s++)
            {
                XElement? psEl = sectPrList[s].Elements().FirstOrDefault(e => e.Name.LocalName == "printerSettings");
                string? rid = GetLocalAttr(psEl, "id");
                if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out RelEntry rel) || rel.IsExternal) continue;
                byte[]? bytes = ReadBinaryEntryBytes(archive, rel.ResolvedPath, ref totalBinaryBytes);
                if (bytes is not null)
                {
                    seenPaths.Add(rel.ResolvedPath);
                    result.Add(new WordReadPrinterSettings(rid, rel.ResolvedPath, s, bytes));
                }
            }
        }

        foreach (KeyValuePair<string, RelEntry> kvp in docRels)
        {
            RelEntry rel = kvp.Value;
            if (rel.IsExternal || !rel.Type.EndsWith(RelPrinterSettingsSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seenPaths.Add(rel.ResolvedPath)) continue;
            byte[]? bytes = ReadBinaryEntryBytes(archive, rel.ResolvedPath, ref totalBinaryBytes);
            if (bytes is not null)
            {
                result.Add(new WordReadPrinterSettings(kvp.Key, rel.ResolvedPath, -1, bytes));
            }
        }

        return result;
    }

    private static List<WordReadMailMergeRecipient> ParseMailMergeRecipients(
        XDocument? settingsXml,
        Dictionary<string, XDocument> xmlMap)
    {
        var result = new List<WordReadMailMergeRecipient>();
        Dictionary<string, RelEntry> settingsRels = ParseRelationships(LoadXmlPart(xmlMap, "word/_rels/settings.xml.rels"), "word");
        string? recipPath = null;

        XElement? odsoRecip = settingsXml?.Root?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "mailMerge")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "odso")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "recipientData");
        string? rid = GetLocalAttr(odsoRecip, "id");
        if (!string.IsNullOrEmpty(rid) && settingsRels.TryGetValue(rid, out RelEntry rel) && !rel.IsExternal)
        {
            recipPath = rel.ResolvedPath;
        }

        recipPath ??= FindRelTargetPath(settingsRels, RelRecipientDataSuffix) ?? "word/recipientData.xml";
        XDocument? doc = LoadXmlPart(xmlMap, recipPath);
        if (doc?.Root is null) return result;

        foreach (XElement rd in doc.Root.Elements().Where(e => e.Name.LocalName == "recipientData"))
        {
            XElement? activeEl = rd.Elements().FirstOrDefault(e => e.Name.LocalName == "active");
            bool active = activeEl is null || IsToggleEnabled(activeEl);
            int column = TryParseInt(GetLocalAttr(rd.Elements().FirstOrDefault(e => e.Name.LocalName == "column"), "val")) ?? 0;
            string b64 = GetLocalAttr(rd.Elements().FirstOrDefault(e => e.Name.LocalName == "uniqueTag"), "val") ?? string.Empty;
            byte[] decoded;
            try
            {
                decoded = string.IsNullOrWhiteSpace(b64) ? Array.Empty<byte>() : Convert.FromBase64String(b64.Trim());
            }
            catch (FormatException)
            {
                decoded = Array.Empty<byte>();
            }

            result.Add(new WordReadMailMergeRecipient(active, column, b64, decoded));
        }

        return result;
    }

    private static List<WordReadEmbeddedFont> ParseEmbeddedFonts(
        ZipArchive archive,
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        ref long totalBinaryBytes)
    {
        var result = new List<WordReadEmbeddedFont>();
        string fontTablePath = FindRelTargetPath(docRels, RelFontTableSuffix) ?? "word/fontTable.xml";
        XDocument? ftDoc = LoadXmlPart(xmlMap, fontTablePath);
        if (ftDoc?.Root is null) return result;

        string dir = Path.GetDirectoryName(fontTablePath)?.Replace('\\', '/') ?? "word";
        Dictionary<string, RelEntry> ftRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(fontTablePath)), dir);

        foreach (XElement fontEl in ftDoc.Root.Elements().Where(e => e.Name.LocalName == "font"))
        {
            string? fontName = GetLocalAttr(fontEl, "name");
            if (string.IsNullOrWhiteSpace(fontName)) continue;

            foreach (XElement child in fontEl.Elements())
            {
                WordEmbeddedFontVariant? variant = child.Name.LocalName switch
                {
                    "embedRegular" => WordEmbeddedFontVariant.Regular,
                    "embedBold" => WordEmbeddedFontVariant.Bold,
                    "embedItalic" => WordEmbeddedFontVariant.Italic,
                    "embedBoldItalic" => WordEmbeddedFontVariant.BoldItalic,
                    _ => null
                };
                if (!variant.HasValue) continue;

                string? rid = GetLocalAttr(child, "id");
                if (string.IsNullOrEmpty(rid) || !ftRels.TryGetValue(rid, out RelEntry rel) || rel.IsExternal) continue;
                if (!rel.Type.EndsWith(RelFontSuffix, StringComparison.OrdinalIgnoreCase)) continue;

                byte[]? rawPartBytes = ReadBinaryEntryBytes(archive, rel.ResolvedPath, ref totalBinaryBytes);
                if (rawPartBytes is null) continue;

                string? fontKeyStr = GetLocalAttr(child, "fontKey");
                Guid? fontKey = !string.IsNullOrWhiteSpace(fontKeyStr) && Guid.TryParse(fontKeyStr.Trim(), out Guid parsed)
                    ? parsed
                    : null;
                bool subsetted = IsOptionalOnAttrTrue(GetLocalAttr(child, "subsetted"));

                byte[] decoded = fontKey.HasValue
                    ? WordFontObfuscator.Deobfuscate(rawPartBytes, fontKey.Value)
                    : rawPartBytes;

                result.Add(new WordReadEmbeddedFont(
                    fontName, variant.Value, rid, rel.ResolvedPath, fontKey, subsetted, decoded));
            }
        }

        return result;
    }

    private static WordReadCoverPageProperties? ParseCoverPageProperties(List<WordReadCustomXmlPart> customXmlParts)
    {
        for (int i = 0; i < customXmlParts.Count; i++)
        {
            string xml = customXmlParts[i].XmlContent;
            if (!xml.Contains("CoverPageProperties", StringComparison.Ordinal)) continue;

            XDocument doc;
            try
            {
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(xml), writable: false);
                doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                continue;
            }

            XElement? root = doc.Root;
            if (root is null ||
                !string.Equals(root.Name.LocalName, "CoverPageProperties", StringComparison.Ordinal) ||
                !string.Equals(root.Name.NamespaceName, WordCompanionPartsXmlWriter.CoverPagePropsNamespace, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? publishDate = root.Elements().FirstOrDefault(e => e.Name.LocalName == "PublishDate")?.Value;
            string? abs = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Abstract")?.Value;
            string? addr = root.Elements().FirstOrDefault(e => e.Name.LocalName == "CompanyAddress")?.Value;
            string? phone = root.Elements().FirstOrDefault(e => e.Name.LocalName == "CompanyPhone")?.Value;
            string? fax = root.Elements().FirstOrDefault(e => e.Name.LocalName == "CompanyFax")?.Value;
            string? email = root.Elements().FirstOrDefault(e => e.Name.LocalName == "CompanyEmail")?.Value;
            return new WordReadCoverPageProperties(publishDate, abs, addr, phone, fax, email);
        }

        return null;
    }

    private static List<WordReadSmartArtDiagram> ParseSmartArtDiagrams(
        XElement? body,
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadSmartArtDiagram>();
        if (body is null || docRels.Count == 0) return result;

        bool hasDiagramDataRel = false;
        List<string>? drawingPartPaths = null;
        foreach (RelEntry rel in docRels.Values)
        {
            if (rel.IsExternal) continue;
            if (string.Equals(rel.Type, SmartArtXmlCodec.DataRelType, StringComparison.OrdinalIgnoreCase))
            {
                hasDiagramDataRel = true;
            }
            else if (string.Equals(rel.Type, SmartArtXmlCodec.DrawingRelType, StringComparison.OrdinalIgnoreCase))
            {
                (drawingPartPaths ??= new List<string>(2)).Add(rel.ResolvedPath);
            }
        }

        if (!hasDiagramDataRel) return result;
        drawingPartPaths?.Sort(StringComparer.OrdinalIgnoreCase);

        int diagramIdx = 0;
        foreach (XElement drawingEl in body.Descendants().Where(e => e.Name.LocalName == "drawing"))
        {
            XElement? container = drawingEl.Elements().FirstOrDefault(e => e.Name.LocalName is "inline" or "anchor");
            if (container is null) continue;

            XElement? relIds = container.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds");
            if (relIds is null) continue;

            string? dmRid = GetLocalAttr(relIds, "dm");
            if (string.IsNullOrEmpty(dmRid) || !docRels.TryGetValue(dmRid, out RelEntry dmRel) || dmRel.IsExternal) continue;
            if (!xmlMap.TryGetValue(dmRel.ResolvedPath, out XDocument? dataDoc)) continue;

            string? loRid = GetLocalAttr(relIds, "lo");
            XDocument? layoutDoc = !string.IsNullOrEmpty(loRid) && docRels.TryGetValue(loRid, out RelEntry loRel) && !loRel.IsExternal
                ? LoadXmlPart(xmlMap, loRel.ResolvedPath)
                : null;

            string? csRid = GetLocalAttr(relIds, "cs");
            XDocument? colorsDoc = !string.IsNullOrEmpty(csRid) && docRels.TryGetValue(csRid, out RelEntry csRel) && !csRel.IsExternal
                ? LoadXmlPart(xmlMap, csRel.ResolvedPath)
                : null;

            XDocument? drawingDoc = ResolveDiagramDrawingDoc(dataDoc, dmRel.ResolvedPath, xmlMap, docRels, drawingPartPaths, diagramIdx);
            diagramIdx++;

            (string name, long cx, long cy) = ReadDrawingMetadata(container);
            SmartArtReadDiagram readDiagram = SmartArtXmlCodec.ReadDiagram(dataDoc, layoutDoc, colorsDoc, drawingDoc);
            result.Add(new WordReadSmartArtDiagram(dmRel.ResolvedPath, name, cx, cy, readDiagram));
        }

        return result;
    }

    private static List<WordReadChart> ParseCharts(
        XElement? body,
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadChart>();
        if (body is null || docRels.Count == 0) return result;

        bool hasChartRel = false;
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelChartSuffix, StringComparison.OrdinalIgnoreCase))
            {
                hasChartRel = true;
                break;
            }
        }

        if (!hasChartRel) return result;

        foreach (XElement drawingEl in body.Descendants().Where(e => e.Name.LocalName == "drawing"))
        {
            XElement? container = drawingEl.Elements().FirstOrDefault(e => e.Name.LocalName is "inline" or "anchor");
            if (container is null) continue;

            XElement? chartRef = container.Descendants().FirstOrDefault(e =>
                e.Name.LocalName == "chart" &&
                string.Equals(e.Name.NamespaceName, "http://schemas.openxmlformats.org/drawingml/2006/chart", StringComparison.OrdinalIgnoreCase));
            if (chartRef is null) continue;

            string? rid = GetLocalAttr(chartRef, "id");
            if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out RelEntry rel) || rel.IsExternal) continue;
            if (!rel.Type.EndsWith(RelChartSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!xmlMap.TryGetValue(rel.ResolvedPath, out XDocument? chartDoc)) continue;

            OoxmlChartReadData parsed = OoxmlChartReader.Read(chartDoc);
            string chartDir = Path.GetDirectoryName(rel.ResolvedPath)?.Replace('\\', '/') ?? "word/charts";
            Dictionary<string, RelEntry> chartRels = ParseRelationships(LoadXmlPart(xmlMap, BuildRelsPath(rel.ResolvedPath)), chartDir);

            string? embeddedWbPath = null;
            if (!string.IsNullOrEmpty(parsed.ExternalDataRelId) &&
                chartRels.TryGetValue(parsed.ExternalDataRelId, out RelEntry wbRel) && !wbRel.IsExternal)
            {
                embeddedWbPath = wbRel.ResolvedPath;
            }

            bool hasStyle = chartRels.Values.Any(r => !r.IsExternal && string.Equals(r.Type, ChartStyleXmlWriter.StyleRelType, StringComparison.OrdinalIgnoreCase));
            bool hasColorStyle = chartRels.Values.Any(r => !r.IsExternal && string.Equals(r.Type, ChartStyleXmlWriter.ColorStyleRelType, StringComparison.OrdinalIgnoreCase));

            IReadOnlyList<ChartUserShapeModel> userShapes = Array.Empty<ChartUserShapeModel>();
            if (!string.IsNullOrEmpty(parsed.UserShapesRelId) &&
                chartRels.TryGetValue(parsed.UserShapesRelId, out RelEntry usRel) && !usRel.IsExternal &&
                xmlMap.TryGetValue(usRel.ResolvedPath, out XDocument? usDoc))
            {
                userShapes = OoxmlChartReader.ReadUserShapes(usDoc);
            }

            (string name, long cx, long cy) = ReadDrawingMetadata(container);
            result.Add(new WordReadChart(rid, rel.ResolvedPath, name, cx, cy, parsed, embeddedWbPath, hasStyle, hasColorStyle, userShapes));
        }

        return result;
    }

    private static List<WordReadExtendedChart> ParseExtendedCharts(
        XElement? body,
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels)
    {
        var result = new List<WordReadExtendedChart>();
        if (body is null || docRels.Count == 0) return result;

        bool hasChartExRel = false;
        foreach (RelEntry rel in docRels.Values)
        {
            if (!rel.IsExternal && rel.Type.EndsWith(RelChartExSuffix, StringComparison.OrdinalIgnoreCase))
            {
                hasChartExRel = true;
                break;
            }
        }

        if (!hasChartExRel) return result;

        foreach (XElement drawingEl in body.Descendants().Where(e => e.Name.LocalName == "drawing"))
        {
            XElement? container = drawingEl.Elements().FirstOrDefault(e => e.Name.LocalName is "inline" or "anchor");
            if (container is null) continue;

            XElement? cxRef = container.Descendants().FirstOrDefault(e =>
                e.Name.LocalName == "chart" &&
                string.Equals(e.Name.NamespaceName, ExtendedChartXmlWriter.ChartExNamespace, StringComparison.OrdinalIgnoreCase));
            if (cxRef is null) continue;

            string? rid = GetLocalAttr(cxRef, "id");
            if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out RelEntry rel) || rel.IsExternal) continue;
            if (!rel.Type.EndsWith(RelChartExSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!xmlMap.TryGetValue(rel.ResolvedPath, out XDocument? chartExDoc)) continue;

            ExtendedChartReadData parsed = ExtendedChartXmlReader.Read(chartExDoc);
            (string name, long cx, long cy) = ReadDrawingMetadata(container);
            result.Add(new WordReadExtendedChart(rid, rel.ResolvedPath, name, cx, cy, parsed));
        }

        return result;
    }

    private static WordReadDocumentSettings? ParseDocumentSettings(XDocument? settingsXml)
    {
        XElement? root = settingsXml?.Root;
        if (root is null) return null;

        WordReadWriteProtection? writeProt = null;
        WordReadDocumentProtection? docProt = null;
        string? view = null;
        int? zoomPercent = null;
        string? zoomPreset = null;
        bool trackRevisions = false;
        double? defaultTabStopPt = null;
        double? hyphenationZonePt = null;
        string? charSpacing = null;
        bool bookFold = false;
        bool mirrorMargins = false;
        bool? updateFields = null;
        bool evenAndOdd = false;
        bool displayBg = false;
        bool embedTtf = false;
        bool saveSubset = false;
        string? decimalSym = null;
        string? listSep = null;
        string? spellState = null;
        string? gramState = null;
        var compatList = new List<WordCompatibilitySetting>();
        var docVars = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (XElement child in root.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "writeProtection":
                    writeProt = new WordReadWriteProtection(
                        IsOptionalOnAttrTrue(GetLocalAttr(child, "recommended")),
                        GetLocalAttr(child, "algorithmName"),
                        GetLocalAttr(child, "hashValue") ?? GetLocalAttr(child, "hash"),
                        GetLocalAttr(child, "saltValue") ?? GetLocalAttr(child, "salt"),
                        TryParseInt(GetLocalAttr(child, "spinCount") ?? GetLocalAttr(child, "cryptSpinCount")));
                    break;
                case "documentProtection":
                    docProt = new WordReadDocumentProtection(
                        GetLocalAttr(child, "edit"),
                        IsOptionalOnAttrTrue(GetLocalAttr(child, "enforcement")),
                        IsOptionalOnAttrTrue(GetLocalAttr(child, "formatting")),
                        GetLocalAttr(child, "algorithmName"),
                        GetLocalAttr(child, "hashValue") ?? GetLocalAttr(child, "hash"),
                        GetLocalAttr(child, "saltValue") ?? GetLocalAttr(child, "salt"),
                        TryParseInt(GetLocalAttr(child, "spinCount") ?? GetLocalAttr(child, "cryptSpinCount")));
                    break;
                case "view": view = GetLocalAttr(child, "val"); break;
                case "zoom":
                    zoomPercent = TryParseInt(GetLocalAttr(child, "percent"));
                    zoomPreset = GetLocalAttr(child, "val");
                    break;
                case "trackRevisions": trackRevisions = IsToggleEnabled(child); break;
                case "defaultTabStop":
                    if (TryParseDouble(GetLocalAttr(child, "val")) is { } dtTwips) defaultTabStopPt = dtTwips / 20.0;
                    break;
                case "hyphenationZone":
                    if (TryParseDouble(GetLocalAttr(child, "val")) is { } hzTwips) hyphenationZonePt = hzTwips / 20.0;
                    break;
                case "characterSpacingControl": charSpacing = GetLocalAttr(child, "val"); break;
                case "bookFoldPrinting": bookFold = IsToggleEnabled(child); break;
                case "mirrorMargins": mirrorMargins = IsToggleEnabled(child); break;
                case "updateFields": updateFields = IsToggleEnabled(child); break;
                case "evenAndOddHeaders": evenAndOdd = IsToggleEnabled(child); break;
                case "displayBackgroundShape": displayBg = IsToggleEnabled(child); break;
                case "embedTrueTypeFonts": embedTtf = IsToggleEnabled(child); break;
                case "saveSubsetFonts": saveSubset = IsToggleEnabled(child); break;
                case "decimalSymbol": decimalSym = GetLocalAttr(child, "val"); break;
                case "listSeparator": listSep = GetLocalAttr(child, "val"); break;
                case "proofState":
                    spellState = GetLocalAttr(child, "spelling");
                    gramState = GetLocalAttr(child, "grammar");
                    break;
                case "compat":
                    foreach (XElement cs in child.Elements().Where(e => e.Name.LocalName == "compatSetting"))
                    {
                        string? name = GetLocalAttr(cs, "name");
                        if (string.IsNullOrEmpty(name)) continue;
                        compatList.Add(new WordCompatibilitySetting(
                            name,
                            GetLocalAttr(cs, "uri") ?? string.Empty,
                            GetLocalAttr(cs, "val") ?? string.Empty));
                    }
                    break;
                case "docVars":
                    foreach (XElement dv in child.Elements().Where(e => e.Name.LocalName == "docVar"))
                    {
                        string? name = GetLocalAttr(dv, "name");
                        if (!string.IsNullOrEmpty(name))
                        {
                            docVars[name] = GetLocalAttr(dv, "val") ?? string.Empty;
                        }
                    }
                    break;
            }
        }

        return new WordReadDocumentSettings(
            writeProt, docProt, view, zoomPercent, zoomPreset, trackRevisions,
            defaultTabStopPt, hyphenationZonePt, charSpacing, bookFold, mirrorMargins,
            updateFields, evenAndOdd, displayBg, embedTtf, saveSubset, decimalSym,
            listSep, spellState, gramState, compatList, docVars);
    }

    private static string? ParseDocumentBackgroundColor(XDocument docXml)
    {
        XElement? bg = docXml.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "background");
        string? raw = GetLocalAttr(bg, "color");
        return !string.IsNullOrWhiteSpace(raw) &&
               !string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase) &&
               DocumentColor.TryNormalizeHex(raw, out string norm)
            ? norm
            : null;
    }

    private static void RecordSmartTagFromElement(XElement smartTagEl, WordReadContext? readCtx)
    {
        if (readCtx is null) return;
        string? uri = GetLocalAttr(smartTagEl, "uri");
        string? elem = GetLocalAttr(smartTagEl, "element");
        var attrs = new List<WordSmartTagProperty>();
        XElement? pr = smartTagEl.Elements().FirstOrDefault(e => e.Name.LocalName == "smartTagPr");
        if (pr is not null)
        {
            foreach (XElement a in pr.Elements().Where(e => e.Name.LocalName == "attr"))
            {
                string? name = GetLocalAttr(a, "name");
                if (!string.IsNullOrEmpty(name))
                {
                    attrs.Add(new WordSmartTagProperty(name, GetLocalAttr(a, "val") ?? string.Empty, GetLocalAttr(a, "uri")));
                }
            }
        }

        var sb = new StringBuilder();
        foreach (XElement t in smartTagEl.Descendants().Where(e => e.Name.LocalName == "t"))
        {
            sb.Append(t.Value);
        }

        readCtx.SmartTags.Add(new WordReadSmartTag(uri, elem, sb.ToString(), attrs));
    }

    private static void RecordEquationFromElement(XElement ommlEl, bool isDisplayMode, WordReadContext? readCtx)
    {
        if (readCtx is null) return;
        MathRowNode ast = OmmlXmlCodec.FromOmmlElement(ommlEl);
        string latex = MathAstSerializer.ToLatex(ast);
        string linear = MathAstSerializer.ToUnicodeLinear(ast);
        if (!string.IsNullOrWhiteSpace(latex) || !string.IsNullOrWhiteSpace(linear))
        {
            readCtx.Equations.Add(new WordReadEquation(latex, linear, isDisplayMode));
        }
    }

    private static (string Name, long Cx, long Cy) ReadDrawingMetadata(XElement container)
    {
        XElement? extent = container.Elements().FirstOrDefault(e => e.Name.LocalName == "extent");
        long.TryParse(GetLocalAttr(extent, "cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx);
        long.TryParse(GetLocalAttr(extent, "cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy);
        XElement? docPr = container.Elements().FirstOrDefault(e => e.Name.LocalName == "docPr");
        string name = GetLocalAttr(docPr, "name") ?? string.Empty;
        return (name, cx, cy);
    }

    private static XDocument? ResolveDiagramDrawingDoc(
        XDocument dataDoc,
        string dataPartPath,
        Dictionary<string, XDocument> xmlMap,
        Dictionary<string, RelEntry> docRels,
        List<string>? drawingPartPaths,
        int fallbackIndex)
    {
        // 1. Prefer explicit MS-ODRAWXML dsp:dataModelExt/@relId reference when present.
        string? dspRelId = dataDoc.Descendants()
            .Where(e => e.Name.LocalName == "dataModelExt")
            .Select(e => GetLocalAttr(e, "relId"))
            .FirstOrDefault(static id => !string.IsNullOrEmpty(id));
        if (!string.IsNullOrEmpty(dspRelId) &&
            docRels.TryGetValue(dspRelId, out RelEntry dspRel) &&
            !dspRel.IsExternal)
        {
            XDocument? linked = LoadXmlPart(xmlMap, dspRel.ResolvedPath);
            if (linked is not null) return linked;
        }

        // 2. Match sibling numbered part (e.g. word/diagrams/data2.xml -> word/diagrams/drawing2.xml).
        string fileName = Path.GetFileName(dataPartPath);
        if (fileName.StartsWith("data", StringComparison.OrdinalIgnoreCase))
        {
            string dir = Path.GetDirectoryName(dataPartPath)?.Replace('\\', '/') ?? string.Empty;
            string siblingName = "drawing" + fileName[4..];
            string siblingPath = string.IsNullOrEmpty(dir) ? siblingName : $"{dir}/{siblingName}";
            XDocument? matched = LoadXmlPart(xmlMap, siblingPath);
            if (matched is not null) return matched;
        }

        // 3. Deterministic fallback by sorted drawing part index.
        if (drawingPartPaths is not null && fallbackIndex < drawingPartPaths.Count)
        {
            return LoadXmlPart(xmlMap, drawingPartPaths[fallbackIndex]);
        }

        return null;
    }

    private static byte[]? ReadBinaryEntryBytes(ZipArchive archive, string normalizedPartPath, ref long totalBinaryBytes)
    {
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.Equals(norm, normalizedPartPath, StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                return OoxmlXmlSecurity.ReadBoundedBytes(s, ref totalBinaryBytes, normalizedPartPath);
            }
        }

        return null;
    }
}
