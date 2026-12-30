using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Presentation;

public static partial class PresentationReader
{
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;

    private static List<PresentationReadEmbeddedFont> ReadEmbeddedFonts(
        XElement presRoot,
        Dictionary<string, (string Type, string Target, bool IsExternal)> presRels)
    {
        var list = new List<PresentationReadEmbeddedFont>();
        XElement? fontLst = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "embeddedFontLst");
        if (fontLst is null) return list;

        foreach (XElement ef in fontLst.Elements().Where(e => e.Name.LocalName == "embeddedFont"))
        {
            string typeface = (string?)ef.Elements().FirstOrDefault(e => e.Name.LocalName == "font")?.Attribute("typeface") ?? string.Empty;
            string? ResolveSlot(string localName)
            {
                string? rid = (string?)ef.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Attribute(R + "id");
                return !string.IsNullOrEmpty(rid) && presRels.TryGetValue(rid, out var rel) && !rel.IsExternal ? rel.Target : null;
            }

            list.Add(new PresentationReadEmbeddedFont(
                typeface,
                ResolveSlot("regular"),
                ResolveSlot("bold"),
                ResolveSlot("italic"),
                ResolveSlot("boldItalic")));
        }

        return list;
    }

    private static PresentationReadThemeOverride? ReadThemeOverride(
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string? ovrPart = slideRels.Values
            .FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, PresentationExtendedXmlWriter.RelThemeOverride, StringComparison.Ordinal))
            .Target;
        if (string.IsNullOrEmpty(ovrPart) || !xmlDocs.TryGetValue(ovrPart, out XDocument? doc) || doc.Root is null)
        {
            return null;
        }

        var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        XElement? clrScheme = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
        if (clrScheme is not null)
        {
            foreach (XElement slot in clrScheme.Elements())
            {
                string? hex = PresentationSchemeColorHelper.ResolveColorElementHex(slot, colors);
                if (!string.IsNullOrEmpty(hex))
                {
                    colors[slot.Name.LocalName] = hex;
                }
            }
        }

        XElement? fontScheme = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "fontScheme");
        string? maj = (string?)fontScheme?.Elements().FirstOrDefault(e => e.Name.LocalName == "majorFont")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface");
        string? min = (string?)fontScheme?.Elements().FirstOrDefault(e => e.Name.LocalName == "minorFont")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "latin")?.Attribute("typeface");

        return new PresentationReadThemeOverride(ovrPart, colors, maj, min);
    }

    private static PresentationReadChart ReadStandardChartElement(
        XElement chartEl,
        uint shapeId,
        string name,
        double x,
        double y,
        double w,
        double h,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string? chartRid = (string?)chartEl.Attribute(R + "id");
        string? chartPart = !string.IsNullOrEmpty(chartRid) && slideRels.TryGetValue(chartRid, out var rel) ? rel.Target : null;
        string? chartTitle = null;
        string? chartType = null;
        OoxmlChartReadData? chartData = null;
        string? embeddedWbPath = null;

        if (!string.IsNullOrEmpty(chartPart) && xmlDocs.TryGetValue(chartPart, out XDocument? chDoc) && chDoc.Root is not null)
        {
            XElement? chartRootEl = chDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "chart");
            XElement? titleEl = chartRootEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "title");
            if (titleEl is not null)
            {
                string joined = string.Concat(titleEl.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)).Trim();
                if (joined.Length > 0) chartTitle = joined;
            }

            XElement? plotArea = chartRootEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "plotArea")
                ?? chDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "plotArea");
            chartType = plotArea?.Elements()
                .Select(e => e.Name.LocalName)
                .FirstOrDefault(n => n.EndsWith("Chart", StringComparison.Ordinal));

            try
            {
                chartData = OoxmlChartReader.Read(chDoc);
                chartTitle ??= chartData.Title;
                if (!string.IsNullOrEmpty(chartData.ExternalDataRelId))
                {
                    Dictionary<string, (string Type, string Target, bool IsExternal)> chRels = LoadPartRels(xmlDocs, chartPart);
                    if (chRels.TryGetValue(chartData.ExternalDataRelId, out var wbRel) && !wbRel.IsExternal)
                    {
                        embeddedWbPath = wbRel.Target;
                    }
                }
            }
            catch (InvalidDataException)
            {
                // Preserve basic chart metadata when encountering non-standard plot XML.
            }
        }

        PresentationReadChartStyleParts? styleParts = !string.IsNullOrEmpty(chartPart)
            ? ReadChartStyleParts(xmlDocs, chartPart)
            : null;

        return new PresentationReadChart(shapeId, name, x, y, w, h, chartRid, chartPart, chartTitle, chartType, chartData, embeddedWbPath, styleParts);
    }

    private static PresentationReadExtendedChart ReadExtendedChartElement(
        XElement cxChartEl,
        uint shapeId,
        string name,
        double x,
        double y,
        double w,
        double h,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string? rid = (string?)cxChartEl.Attribute(R + "id");
        string? partPath = !string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out var rel) && !rel.IsExternal ? rel.Target : null;
        ExtendedChartReadData? data = null;
        if (!string.IsNullOrEmpty(partPath) && xmlDocs.TryGetValue(partPath, out XDocument? cxDoc))
        {
            try
            {
                data = ExtendedChartXmlReader.Read(cxDoc);
            }
            catch (InvalidDataException)
            {
            }
        }

        return new PresentationReadExtendedChart(shapeId, name, x, y, w, h, partPath, data);
    }

    private static PresentationReadSmartArt ReadSmartArtElement(
        XElement relIdsEl,
        uint shapeId,
        string name,
        double x,
        double y,
        double w,
        double h,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string? dmRid = (string?)relIdsEl.Attribute(R + "dm");
        string? loRid = (string?)relIdsEl.Attribute(R + "lo");
        string? csRid = (string?)relIdsEl.Attribute(R + "cs");
        string? dataPart = !string.IsNullOrEmpty(dmRid) && slideRels.TryGetValue(dmRid, out var dmRel) && !dmRel.IsExternal ? dmRel.Target : null;
        string? layoutPart = !string.IsNullOrEmpty(loRid) && slideRels.TryGetValue(loRid, out var loRel) && !loRel.IsExternal ? loRel.Target : null;
        string? colorsPart = !string.IsNullOrEmpty(csRid) && slideRels.TryGetValue(csRid, out var csRel) && !csRel.IsExternal ? csRel.Target : null;
        string? drawingPart = null;
        if (!string.IsNullOrEmpty(dataPart) && xmlDocs.TryGetValue(dataPart, out XDocument? preDataDoc))
        {
            string? dspRelId = preDataDoc.Descendants()
                .Where(e => e.Name.LocalName == "dataModelExt")
                .Select(e => (string?)e.Attribute("relId"))
                .FirstOrDefault(static id => !string.IsNullOrEmpty(id));
            if (!string.IsNullOrEmpty(dspRelId) &&
                slideRels.TryGetValue(dspRelId, out var dspRel) &&
                !dspRel.IsExternal)
            {
                drawingPart = dspRel.Target;
            }

            if (string.IsNullOrEmpty(drawingPart))
            {
                string dataFile = Path.GetFileName(dataPart);
                if (dataFile.StartsWith("data", StringComparison.OrdinalIgnoreCase))
                {
                    string dir = Path.GetDirectoryName(dataPart)?.Replace('\\', '/') ?? string.Empty;
                    string siblingName = "drawing" + dataFile[4..];
                    string siblingPath = string.IsNullOrEmpty(dir) ? siblingName : $"{dir}/{siblingName}";
                    if (xmlDocs.ContainsKey(siblingPath))
                    {
                        drawingPart = siblingPath;
                    }
                }
            }
        }

        drawingPart ??= slideRels.Values
            .FirstOrDefault(r => !r.IsExternal && string.Equals(r.Type, SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal))
            .Target;

        SmartArtReadDiagram? diagram = null;
        IReadOnlyList<SmartArtNode> nodes = [];
        if (!string.IsNullOrEmpty(dataPart) && xmlDocs.TryGetValue(dataPart, out XDocument? dataDoc))
        {
            XDocument? layoutDoc = !string.IsNullOrEmpty(layoutPart) ? xmlDocs.GetValueOrDefault(layoutPart) : null;
            XDocument? colorsDoc = !string.IsNullOrEmpty(colorsPart) ? xmlDocs.GetValueOrDefault(colorsPart) : null;
            XDocument? drawingDoc = !string.IsNullOrEmpty(drawingPart) ? xmlDocs.GetValueOrDefault(drawingPart) : null;
            diagram = SmartArtXmlCodec.ReadDiagram(dataDoc, layoutDoc, colorsDoc, drawingDoc);
            nodes = diagram.Nodes;
        }

        return new PresentationReadSmartArt(shapeId, name, x, y, w, h, dataPart, drawingPart, nodes, diagram);
    }

    private static PresentationReadOleObject ReadOleObjectElement(
        XElement oleEl,
        uint shapeId,
        string name,
        double x,
        double y,
        double w,
        double h,
        Dictionary<string, (string Type, string Target, bool IsExternal)> slideRels)
    {
        string oleName = (string?)oleEl.Attribute("name") ?? name;
        string? progId = (string?)oleEl.Attribute("progId");
        bool showAsIcon = (string?)oleEl.Attribute("showAsIcon") is "1" or "true";
        string? rid = (string?)oleEl.Attribute(R + "id");
        string? objPart = !string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out var rel) && !rel.IsExternal ? rel.Target : null;

        return new PresentationReadOleObject(shapeId, oleName, progId, showAsIcon, x, y, w, h, objPart);
    }

    private static List<PresentationReadAnimation> ReadExtendedAnimations(XElement slideRoot)
    {
        XElement? timing = slideRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "timing");
        if (timing is null) return [];

        var list = new List<PresentationReadAnimation>();
        foreach (XElement cTn in timing.Descendants().Where(e => e.Name.LocalName == "cTn"))
        {
            string? presetClass = (string?)cTn.Attribute("presetClass");
            if (string.IsNullOrEmpty(presetClass)) continue;

            string category = presetClass switch
            {
                "entr" => "Entrance",
                "emph" => "Emphasis",
                "exit" => "Exit",
                "path" => "Motion",
                _ => "Other"
            };

            int? presetId = int.TryParse((string?)cTn.Attribute("presetID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ? pid : null;
            int? presetSubtype = int.TryParse((string?)cTn.Attribute("presetSubtype"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int psub) ? psub : null;
            string? trigger = (string?)cTn.Attribute("nodeType");
            XElement? spTgt = cTn.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTgt");
            uint? targetSpid = uint.TryParse((string?)spTgt?.Attribute("spid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint sid) ? sid : null;

            int? durMs = null;
            string? repeatCount = (string?)cTn.Attribute("repeatCount");
            bool autoRev = (string?)cTn.Attribute("autoRev") is "1" or "true";
            foreach (XElement innerCTn in cTn.Descendants().Where(e => e.Name.LocalName == "cTn"))
            {
                if (!durMs.HasValue && int.TryParse((string?)innerCTn.Attribute("dur"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d > 1)
                    durMs = d;
                repeatCount ??= (string?)innerCTn.Attribute("repeatCount");
                if ((string?)innerCTn.Attribute("autoRev") is "1" or "true") autoRev = true;
            }

            string? motionPath = (string?)cTn.Descendants().FirstOrDefault(e => e.Name.LocalName == "animMotion")?.Attribute("path");
            uint? interactiveTriggerSpid = null;
            XElement? enclosingSeqCTn = cTn.Ancestors()
                .FirstOrDefault(a => a.Name.LocalName == "cTn" && string.Equals((string?)a.Attribute("nodeType"), "interactiveSeq", StringComparison.Ordinal));
            if (enclosingSeqCTn is not null)
            {
                XElement? trigTgt = enclosingSeqCTn.Elements().FirstOrDefault(e => e.Name.LocalName == "stCondLst")
                    ?.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTgt");
                if (uint.TryParse((string?)trigTgt?.Attribute("spid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint tid))
                {
                    interactiveTriggerSpid = tid;
                }
            }

            list.Add(new PresentationReadAnimation(
                targetSpid,
                category,
                presetClass,
                presetId,
                presetSubtype,
                durMs,
                trigger,
                motionPath,
                interactiveTriggerSpid,
                repeatCount,
                autoRev));
        }

        return list;
    }
}
