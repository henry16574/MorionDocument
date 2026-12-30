using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Presentation;

namespace Morion.Document;

/// <summary>
/// Inspects PresentationML packages (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) for per-slide inventory and speaker notes.
/// </summary>
public static class PresentationSlideInspector
{
    private const string RelNotesSlideType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private static readonly XNamespace PNs = PresentationSupportXmlWriter.P;
    private static readonly XNamespace RNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// Inspects a presentation package (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) and returns
    /// structured per-slide inventory in exact <c>ppt/presentation.xml</c> <c>&lt;p:sldIdLst&gt;</c> order.
    /// </summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return InspectPresentationSlides(fs);
    }

    /// <summary>
    /// Inspects a presentation package from bytes and returns structured per-slide inventory in <c>&lt;p:sldIdLst&gt;</c> order.
    /// </summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return InspectPresentationSlides(ms);
    }

    /// <summary>
    /// Inspects a presentation package from a stream and returns structured per-slide inventory in <c>&lt;p:sldIdLst&gt;</c> order.
    /// </summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        using var ms = new MemoryStream(rawBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        var parts = new List<string>();
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

        long totalUncompressed = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;

            parts.Add(norm);
            if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);
            }
        }

        if (OoxmlFormatCatalog.HasMacroParts(parts, xmlDocs.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be inspected.");
        }

        return InspectPresentationSlidesFromXml(xmlDocs);
    }

    internal static PresentationSlidesInspectionReport InspectPresentationSlidesFromXml(Dictionary<string, XDocument> xmlDocs)
    {
        double slideW = 13.333333;
        double slideH = 7.5;
        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) && presDoc.Root is not null)
        {
            XElement? sldSz = presDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "sldSz");
            if (long.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) &&
                long.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) &&
                cx > 0 && cy > 0)
            {
                slideW = cx / (double)OoxmlUnits.EmusPerInch;
                slideH = cy / (double)OoxmlUnits.EmusPerInch;
            }
        }

        else if (SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs) is { } sldxPart &&
                 xmlDocs.TryGetValue(sldxPart, out XDocument? sldxDoc) &&
                 SingleSlidePackageCodec.TryReadSldxSlideSize(sldxDoc.Root, out long sldxCx, out long sldxCy, out _))
        {
            slideW = sldxCx / (double)OoxmlUnits.EmusPerInch;
            slideH = sldxCy / (double)OoxmlUnits.EmusPerInch;
        }

        string primaryThemePart = PresentationReader.ResolvePrimaryThemePartPath(xmlDocs);
        string? themeName = xmlDocs.TryGetValue(primaryThemePart, out XDocument? themeDoc)
            ? (string?)themeDoc.Root?.Attribute("name")
            : null;

        List<string> orderedSlideParts = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs);
        if (orderedSlideParts.Count == 0 &&
            SingleSlidePackageCodec.FindSldxSlidePart(xmlDocs) is { } sldxFallbackPart &&
            xmlDocs.ContainsKey(sldxFallbackPart))
        {
            orderedSlideParts.Add(sldxFallbackPart);
        }

        var slides = new List<PresentationSlideInfo>(orderedSlideParts.Count);

        for (int i = 0; i < orderedSlideParts.Count; i++)
        {
            string slidePart = orderedSlideParts[i];
            if (!xmlDocs.TryGetValue(slidePart, out XDocument? sldDoc) || sldDoc.Root is null)
            {
                continue;
            }

            slides.Add(InspectSingleSlide(i + 1, slidePart, sldDoc, xmlDocs));
        }

        return new PresentationSlidesInspectionReport(
            Math.Round(slideW, 4),
            Math.Round(slideH, 4),
            slides.Count,
            themeName,
            slides);
    }

    private static PresentationSlideInfo InspectSingleSlide(
        int slideNumber,
        string slidePart,
        XDocument sldDoc,
        Dictionary<string, XDocument> xmlDocs)
    {
        int shapeCount = 0;
        int tableCount = 0;
        int chartCount = 0;
        int imageCount = 0;
        int connectorCount = 0;
        var textLines = new List<string>();
        var bounds = new List<SlideElementBoundsInfo>();

        string? explicitTitle = null;
        string? headerZoneCandidate = null;
        double headerZoneFontPt = 0.0;
        string? largestFontCandidate = null;
        double largestFontPt = 0.0;

        bool isHidden = PresentationPlaceholderResolver.IsSlideHidden(sldDoc.Root);
        XElement? spTree = sldDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "spTree");
        if (spTree is not null)
        {
            InspectShapeContainer(
                spTree,
                GroupTransform.Identity,
                slidePart,
                xmlDocs,
                ref shapeCount,
                ref tableCount,
                ref chartCount,
                ref imageCount,
                ref connectorCount,
                textLines,
                bounds,
                ref explicitTitle,
                ref headerZoneCandidate,
                ref headerZoneFontPt,
                ref largestFontCandidate,
                ref largestFontPt);
        }

        string title = explicitTitle
            ?? headerZoneCandidate
            ?? largestFontCandidate
            ?? (textLines.Count > 0 ? textLines[0] : string.Empty);

        string? speakerNotes = ResolveSlideSpeakerNotes(slidePart, xmlDocs);

        return new PresentationSlideInfo(
            slideNumber,
            slidePart,
            title,
            shapeCount,
            tableCount,
            chartCount,
            imageCount,
            connectorCount,
            textLines,
            speakerNotes,
            bounds,
            isHidden);
    }

    private readonly record struct GroupTransform(double OffsetX, double OffsetY, double ScaleX, double ScaleY)
    {
        public static GroupTransform Identity => new(0.0, 0.0, 1.0, 1.0);

        public (double XIn, double YIn, double WIn, double HIn) ApplyToInches(long xEmu, long yEmu, long cxEmu, long cyEmu)
        {
            double px = OffsetX + (xEmu * ScaleX);
            double py = OffsetY + (yEmu * ScaleY);
            double pw = cxEmu * ScaleX;
            double ph = cyEmu * ScaleY;
            return (
                px / OoxmlUnits.EmusPerInch,
                py / OoxmlUnits.EmusPerInch,
                pw / OoxmlUnits.EmusPerInch,
                ph / OoxmlUnits.EmusPerInch);
        }
    }

    private static void InspectShapeContainer(
        XElement container,
        GroupTransform transform,
        string slidePart,
        Dictionary<string, XDocument> xmlDocs,
        ref int shapeCount,
        ref int tableCount,
        ref int chartCount,
        ref int imageCount,
        ref int connectorCount,
        List<string> textLines,
        List<SlideElementBoundsInfo> bounds,
        ref string? explicitTitle,
        ref string? headerZoneCandidate,
        ref double headerZoneFontPt,
        ref string? largestFontCandidate,
        ref double largestFontPt)
    {
        foreach (XElement el in container.Elements())
        {
            string local = el.Name.LocalName;
            if (local is "nvGrpSpPr" or "grpSpPr" or "extLst") continue;

            if (local == "AlternateContent")
            {
                XElement? branch = SelectSupportedAlternateContentBranch(el);
                if (branch is not null)
                {
                    InspectShapeContainer(
                        branch, transform, slidePart, xmlDocs,
                        ref shapeCount, ref tableCount, ref chartCount, ref imageCount, ref connectorCount,
                        textLines, bounds, ref explicitTitle, ref headerZoneCandidate, ref headerZoneFontPt,
                        ref largestFontCandidate, ref largestFontPt);
                }
                continue;
            }

            if (local == "grpSp")
            {
                GroupTransform childTransform = ComposeGroupTransform(el, transform);
                InspectShapeContainer(
                    el,
                    childTransform,
                    slidePart,
                    xmlDocs,
                    ref shapeCount,
                    ref tableCount,
                    ref chartCount,
                    ref imageCount,
                    ref connectorCount,
                    textLines,
                    bounds,
                    ref explicitTitle,
                    ref headerZoneCandidate,
                    ref headerZoneFontPt,
                    ref largestFontCandidate,
                    ref largestFontPt);
                continue;
            }

            string name = (string?)el.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name") ?? local;
            double xIn = 0.0, yIn = 0.0, wIn = 0.0, hIn = 0.0;
            if (TryReadOwnBoundsEmu(el, out long rx, out long ry, out long rcx, out long rcy) && (rcx > 0 || rcy > 0))
            {
                (xIn, yIn, wIn, hIn) = transform.ApplyToInches(rx, ry, rcx, rcy);
            }
            else if (local is "sp" or "pic" or "graphicFrame")
            {
                ResolvedPlaceholderTransform resolved = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, el);
                if (resolved.Found)
                {
                    (xIn, yIn, wIn, hIn) = transform.ApplyToInches(resolved.X, resolved.Y, resolved.Cx, resolved.Cy);
                }
            }

            if (local == "sp")
            {
                shapeCount++;
                List<string> shapeLines = ExtractElementParagraphLines(el);
                textLines.AddRange(shapeLines);
                (double? minPt, double maxPt) = ExtractFontSizeRangePt(el);

                string joined = string.Join(" ", shapeLines).Trim();
                string? preview = string.IsNullOrEmpty(joined) ? null : (joined.Length > 80 ? joined[..80] + "…" : joined);

                if (explicitTitle is null &&
                    !string.IsNullOrEmpty(joined) &&
                    (name.Contains("Title", StringComparison.OrdinalIgnoreCase) ||
                     el.Descendants().Any(ph => ph.Name.LocalName == "ph" &&
                        ((string?)ph.Attribute("type") is "title" or "ctrTitle"))))
                {
                    explicitTitle = shapeLines[0];
                }

                if (!string.IsNullOrEmpty(joined) &&
                    !name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase))
                {
                    if (yIn < 1.35 && maxPt >= 18.0 && maxPt > headerZoneFontPt)
                    {
                        headerZoneFontPt = maxPt;
                        headerZoneCandidate = shapeLines[0];
                    }

                    if (maxPt > largestFontPt && yIn < 3.5)
                    {
                        largestFontPt = maxPt;
                        largestFontCandidate = shapeLines[0];
                    }
                }

                if (wIn > 0 || hIn > 0)
                {
                    bounds.Add(new SlideElementBoundsInfo(
                        name, "shape",
                        Math.Round(xIn, 3), Math.Round(yIn, 3), Math.Round(wIn, 3), Math.Round(hIn, 3),
                        preview, minPt));
                }
            }
            else if (local == "cxnSp")
            {
                connectorCount++;
                bounds.Add(new SlideElementBoundsInfo(
                    name, "connector",
                    Math.Round(xIn, 3), Math.Round(yIn, 3), Math.Round(wIn, 3), Math.Round(hIn, 3)));
            }
            else if (local == "pic")
            {
                imageCount++;
                bounds.Add(new SlideElementBoundsInfo(
                    name, "image",
                    Math.Round(xIn, 3), Math.Round(yIn, 3), Math.Round(wIn, 3), Math.Round(hIn, 3)));
            }
            else if (local == "graphicFrame")
            {
                bool hasTable = el.Descendants().Any(e => e.Name.LocalName == "tbl");
                bool hasChart = el.Descendants().Any(e => e.Name.LocalName == "chart");
                string kind = hasTable ? "table" : (hasChart ? "chart" : "graphic");
                if (hasTable)
                {
                    tableCount++;
                    foreach (XElement tr in el.Descendants().Where(e => e.Name.LocalName == "tr"))
                    {
                        string rowText = string.Join(" | ", tr.Elements().Where(e => e.Name.LocalName == "tc")
                            .Select(ExtractTableCellText));
                        if (!string.IsNullOrWhiteSpace(rowText)) textLines.Add(rowText);
                    }
                }
                else if (hasChart)
                {
                    chartCount++;
                }

                (double? minPt, _) = ExtractFontSizeRangePt(el);
                bounds.Add(new SlideElementBoundsInfo(
                    name, kind,
                    Math.Round(xIn, 3), Math.Round(yIn, 3), Math.Round(wIn, 3), Math.Round(hIn, 3),
                    null, minPt));
            }
        }
    }

    private static GroupTransform ComposeGroupTransform(XElement grpSp, GroupTransform parent)
    {
        XElement? grpSpPr = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr");
        XElement? xfrm = grpSpPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        if (xfrm is null)
        {
            return parent;
        }

        XElement? off = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        if (!long.TryParse((string?)off?.Attribute("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long gx) ||
            !long.TryParse((string?)off?.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long gy) ||
            !long.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long gcx) ||
            !long.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long gcy))
        {
            return parent;
        }

        XElement? chOff = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chOff");
        XElement? chExt = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chExt");
        if (!long.TryParse((string?)chOff?.Attribute("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long chX) ||
            !long.TryParse((string?)chOff?.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long chY) ||
            !long.TryParse((string?)chExt?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long chCx) ||
            !long.TryParse((string?)chExt?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long chCy))
        {
            chX = gx;
            chY = gy;
            chCx = gcx;
            chCy = gcy;
        }

        double localSx = chCx > 0 ? (double)gcx / chCx : 1.0;
        double localSy = chCy > 0 ? (double)gcy / chCy : 1.0;

        return new GroupTransform(
            parent.OffsetX + ((gx - (chX * localSx)) * parent.ScaleX),
            parent.OffsetY + ((gy - (chY * localSy)) * parent.ScaleY),
            parent.ScaleX * localSx,
            parent.ScaleY * localSy);
    }

    private static bool TryReadOwnBoundsEmu(XElement element, out long x, out long y, out long cx, out long cy)
    {
        x = y = cx = cy = 0;
        XElement? xfrm = element.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm")
            ?? element.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm")
            ?? element.Descendants().FirstOrDefault(e => e.Name.LocalName == "xfrm");

        XElement? off = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        return long.TryParse((string?)off?.Attribute("x"), NumberStyles.Integer, CultureInfo.InvariantCulture, out x) &&
               long.TryParse((string?)off?.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out y) &&
               long.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cx) &&
               long.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cy);
    }

    internal static string? ResolveSlideSpeakerNotes(string slidePart, Dictionary<string, XDocument> xmlDocs)
    {
        string relsPath = BuildRelsPath(slidePart);
        if (!xmlDocs.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return null;
        }

        string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        string? notesTarget = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), RelNotesSlideType, StringComparison.Ordinal) &&
                        !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        if (string.IsNullOrWhiteSpace(notesTarget))
        {
            return null;
        }

        string notesPart = OoxmlPackageValidator.ResolveTargetPath(dir, notesTarget);
        if (!xmlDocs.TryGetValue(notesPart, out XDocument? notesDoc) || notesDoc.Root is null)
        {
            return null;
        }

        var lines = new List<string>();
        foreach (XElement sp in notesDoc.Descendants().Where(e => e.Name.LocalName == "sp"))
        {
            string? phType = (string?)sp.Descendants().FirstOrDefault(e => e.Name.LocalName == "ph")?.Attribute("type");
            if (phType is not null &&
                (phType.Equals("sldImg", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("sldNum", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("hdr", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("ftr", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("dt", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            foreach (XElement p in sp.Descendants().Where(e => e.Name.LocalName == "p"))
            {
                string line = OoxmlPackageInspector.ExtractDirectParagraphText(p).Trim();
                if (line.Length > 0) lines.Add(line);
            }
        }

        return lines.Count > 0 ? string.Join("\n", lines) : null;
    }

    private static XElement? SelectSupportedAlternateContentBranch(XElement altContent)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            if (HasSupportedSlideChild(choice))
            {
                return choice;
            }
        }

        return altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
    }

    private static bool HasSupportedSlideChild(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == PNs + "sp" || child.Name == PNs + "pic" || child.Name == PNs + "cxnSp" || child.Name == PNs + "grpSp")
            {
                return true;
            }

            if (child.Name == PNs + "graphicFrame")
            {
                if (child.Descendants().Any(e => e.Name.LocalName is "tbl" or "chart" or "relIds" or "oleObj"))
                {
                    return true;
                }

                continue;
            }

            if (child.Name.LocalName == "AlternateContent" && SelectSupportedAlternateContentBranch(child) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractTableCellText(XElement tc)
    {
        IEnumerable<XElement> paragraphs = tc.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody")
            ?.Elements().Where(e => e.Name.LocalName == "p")
            ?? tc.Descendants().Where(e => e.Name.LocalName == "p");
        return string.Join(" ", paragraphs
            .Select(static p => OoxmlPackageInspector.ExtractDirectParagraphText(p).Trim())
            .Where(static s => s.Length > 0));
    }

    private static List<string> ExtractElementParagraphLines(XElement element)
    {
        var lines = new List<string>();
        foreach (XElement p in element.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            string line = OoxmlPackageInspector.ExtractDirectParagraphText(p).Trim();
            if (line.Length > 0) lines.Add(line);
        }

        return lines;
    }

    private static (double? MinPt, double MaxPt) ExtractFontSizeRangePt(XElement element)
    {
        double? minPt = null;
        double maxPt = 0.0;
        foreach (XElement r in element.Descendants().Where(e => e.Name.LocalName == "r"))
        {
            string txt = string.Concat(r.Elements().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
            if (string.IsNullOrWhiteSpace(txt)) continue;
            XElement? rPr = r.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");
            if (double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) && sz > 0)
            {
                double pt = sz / 100.0;
                minPt = minPt.HasValue ? Math.Min(minPt.Value, pt) : pt;
                maxPt = Math.Max(maxPt, pt);
            }
        }

        return (minPt, maxPt);
    }

    private static string BuildRelsPath(string partPath)
    {
        int slash = partPath.LastIndexOf('/');
        return slash < 0
            ? $"_rels/{partPath}.rels"
            : $"{partPath[..slash]}/_rels/{partPath[(slash + 1)..]}.rels";
    }
}

/// <summary>
/// Backward-compatible <see cref="OoxmlPackageInspector"/> extension members for PresentationML slide inspection.
/// </summary>
public static class OoxmlPackageInspectorPresentationExtensions
{
    extension(OoxmlPackageInspector)
    {
        /// <summary>
        /// Inspects a presentation package (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) and returns
        /// structured per-slide inventory in exact <c>ppt/presentation.xml</c> <c>&lt;p:sldIdLst&gt;</c> order.
        /// </summary>
        public static PresentationSlidesInspectionReport InspectPresentationSlides(string path) =>
            PresentationSlideInspector.InspectPresentationSlides(path);

        /// <summary>
        /// Inspects a presentation package from bytes and returns structured per-slide inventory in <c>&lt;p:sldIdLst&gt;</c> order.
        /// </summary>
        public static PresentationSlidesInspectionReport InspectPresentationSlides(byte[] bytes) =>
            PresentationSlideInspector.InspectPresentationSlides(bytes);

        /// <summary>
        /// Inspects a presentation package from a stream and returns structured per-slide inventory in <c>&lt;p:sldIdLst&gt;</c> order.
        /// </summary>
        public static PresentationSlidesInspectionReport InspectPresentationSlides(Stream stream) =>
            PresentationSlideInspector.InspectPresentationSlides(stream);
    }
}
