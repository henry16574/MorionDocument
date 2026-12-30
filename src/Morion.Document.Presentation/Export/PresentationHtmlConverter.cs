using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static partial class PresentationHtmlConverter
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const double EmuPerPoint = 12700.0;

    private readonly record struct GroupEmuTransform(
        double OffX,
        double OffY,
        double ScaleX,
        double ScaleY,
        double ChOffX,
        double ChOffY)
    {
        public static GroupEmuTransform Identity => new(0.0, 0.0, 1.0, 1.0, 0.0, 0.0);

        public double MapX(double rawX) => OffX + (rawX - ChOffX) * ScaleX;
        public double MapY(double rawY) => OffY + (rawY - ChOffY) * ScaleY;
        public double MapW(double rawW) => rawW * ScaleX;
        public double MapH(double rawH) => rawH * ScaleY;
    }

    private readonly record struct ResolvedBox(
        double XPercent,
        double YPercent,
        double WPercent,
        double HPercent,
        double AbsXEmu,
        double AbsYEmu,
        double AbsWEmu,
        double AbsHEmu,
        double RotationDeg,
        bool FlipH,
        bool FlipV);

    public static string Convert(TemplatePackage pkg, OoxmlHtmlExportOptions options) =>
        Convert(pkg, options, includeHiddenSlides: false);

    internal static string Convert(TemplatePackage pkg, OoxmlHtmlExportOptions options, bool includeHiddenSlides)
    {
        XDocument presDoc = pkg.GetRequiredXml("ppt/presentation.xml");
        XElement presRoot = presDoc.Root ?? throw new InvalidOperationException("ppt/presentation.xml has no root.");

        XElement? sldSz = presRoot.Element(P + "sldSz");
        double slideCx = double.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cx) && double.IsFinite(cx) && cx > 0 ? cx : 12192000.0;
        double slideCy = double.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cy) && double.IsFinite(cy) && cy > 0 ? cy : 6858000.0;

        (string? coreTitle, string? author, string? subject) = HtmlExportShared.ExtractCoreMetadata(pkg);
        string title = !string.IsNullOrWhiteSpace(options.TitleOverride)
            ? options.TitleOverride!
            : (!string.IsNullOrWhiteSpace(coreTitle) ? coreTitle! : "Presentation");

        Dictionary<string, HtmlRelEntry> presRels = HtmlExportShared.GetRelationships(pkg, "ppt/presentation.xml");
        var slideParts = new List<string>();
        foreach (XElement sldId in presRoot.Element(P + "sldIdLst")?.Elements(P + "sldId") ?? Enumerable.Empty<XElement>())
        {
            string? rid = (string?)sldId.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && presRels.TryGetValue(rid, out HtmlRelEntry entry))
            {
                slideParts.Add(entry.Target);
            }
        }

        var slideIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < slideParts.Count; i++)
        {
            slideIndexMap[slideParts[i]] = i + 1;
        }

        string aspectRatio = string.Create(CultureInfo.InvariantCulture, $"{slideCx / 914400.0:0.###} / {slideCy / 914400.0:0.###}");
        string extraCss = $".slide-stage {{ aspect-ratio: {aspectRatio}; }} .slide-group {{ position: absolute; inset: 0; pointer-events: none; }} .slide-group a.slide-el {{ pointer-events: auto; }}";

        var sb = new StringBuilder(8192);
        sb.Append(HtmlExportShared.BuildDocumentHead(title, author, subject, options, extraCss));
        sb.AppendLine("<body>");
        sb.AppendLine("<main class=\"morion-shell\">");

        for (int i = 0; i < slideParts.Count; i++)
        {
            Dictionary<string, string> schemeColors = PresentationPlaceholderResolver.ResolveSlideColorMap(pkg.XmlParts, slideParts[i]);
            RenderSlideCard(sb, pkg, slideParts[i], i + 1, slideCx, slideCy, slideIndexMap, schemeColors, options, includeHiddenSlides);
        }

        sb.AppendLine("</main>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    private static void RenderSlideCard(
        StringBuilder sb,
        TemplatePackage pkg,
        string slidePart,
        int slideNum,
        double slideCx,
        double slideCy,
        Dictionary<string, int> slideIndexMap,
        IReadOnlyDictionary<string, string> schemeColors,
        OoxmlHtmlExportOptions options,
        bool includeHiddenSlides)
    {
        if (!pkg.XmlParts.TryGetValue(slidePart, out XDocument? slideDoc) || slideDoc.Root is null)
        {
            return;
        }

        if (!includeHiddenSlides && PresentationPlaceholderResolver.IsSlideHidden(slideDoc.Root))
        {
            return;
        }

        Dictionary<string, HtmlRelEntry> slideRels = HtmlExportShared.GetRelationships(pkg, slidePart);
        XElement? cSld = slideDoc.Root.Element(P + "cSld");
        (XElement? bgEl, string? bgOwnerPart) = PresentationPlaceholderResolver.ResolveBackgroundElement(pkg.XmlParts, slidePart);
        Dictionary<string, HtmlRelEntry> bgRels = !string.IsNullOrEmpty(bgOwnerPart) &&
            !string.Equals(bgOwnerPart, slidePart, StringComparison.OrdinalIgnoreCase)
            ? HtmlExportShared.GetRelationships(pkg, bgOwnerPart)
            : slideRels;
        string bgCss = BuildSlideBackgroundCss(bgEl, pkg, bgRels, schemeColors, options);

        sb.AppendLine(CultureInfo.InvariantCulture, $"<section class=\"slide-card\" id=\"slide-{slideNum.ToString(CultureInfo.InvariantCulture)}\">");
        sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"slide-stage\" style=\"{bgCss}\">");

        XElement? spTree = cSld?.Element(P + "spTree");
        if (spTree is not null)
        {
            RenderShapeContainer(sb, spTree, GroupEmuTransform.Identity, pkg, slidePart, slideRels, slideCx, slideCy, slideIndexMap, schemeColors, options);
        }

        sb.AppendLine("</div>");

        if (options.IncludeSpeakerNotes)
        {
            string? notesText = ExtractNotesText(pkg, slidePart);
            if (!string.IsNullOrWhiteSpace(notesText))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"slide-notes\"><strong>Slide {slideNum.ToString(CultureInfo.InvariantCulture)} Notes:</strong> {HtmlExportShared.Encode(notesText)}</div>");
            }
        }

        sb.AppendLine("</section>");
    }

    private static void RenderShapeContainer(
        StringBuilder sb,
        XElement container,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        double slideCx,
        double slideCy,
        Dictionary<string, int> slideIndexMap,
        IReadOnlyDictionary<string, string> schemeColors,
        OoxmlHtmlExportOptions options)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp")
            {
                RenderShape(sb, child, transform, pkg, slidePart, slideCx, slideCy, slideRels, slideIndexMap, schemeColors, options);
            }
            else if (child.Name == P + "grpSp")
            {
                RenderGroupShape(sb, child, transform, pkg, slidePart, slideRels, slideCx, slideCy, slideIndexMap, schemeColors, options);
            }
            else if (child.Name == P + "pic")
            {
                RenderPicture(sb, child, transform, pkg, slidePart, slideRels, slideCx, slideCy, options);
            }
            else if (child.Name == P + "graphicFrame")
            {
                RenderGraphicFrame(sb, child, transform, pkg, slidePart, slideRels, slideCx, slideCy, slideIndexMap, schemeColors, options);
            }
            else if (child.Name == P + "cxnSp")
            {
                RenderConnector(sb, child, transform, slideCx, slideCy, schemeColors);
            }
            else if (child.Name.LocalName == "AlternateContent")
            {
                XElement? branch = SelectSupportedHtmlAlternateContentBranch(child, options);
                if (branch is not null)
                {
                    RenderShapeContainer(sb, branch, transform, pkg, slidePart, slideRels, slideCx, slideCy, slideIndexMap, schemeColors, options);
                }
            }
        }
    }

    private static XElement? SelectSupportedHtmlAlternateContentBranch(XElement altContent, OoxmlHtmlExportOptions options)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            if (HasSupportedHtmlSlideChild(choice, options))
            {
                return choice;
            }
        }

        return altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
    }

    private static bool HasSupportedHtmlSlideChild(XElement container, OoxmlHtmlExportOptions options)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp" || child.Name == P + "grpSp" || child.Name == P + "pic" || child.Name == P + "cxnSp")
            {
                return true;
            }

            if (child.Name == P + "graphicFrame")
            {
                if (child.Descendants().Any(e => e.Name.LocalName == "relIds") ||
                    child.Descendants(A + "tbl").Any() ||
                    (options.IncludeChartsAsSvg && (
                        child.Descendants(C + "chart").Any() ||
                        child.Descendants().Any(e => e.Name.LocalName == "chart" &&
                            string.Equals(e.Name.NamespaceName, ExtendedChartXmlWriter.ChartExNamespace, StringComparison.Ordinal)))))
                {
                    return true;
                }

                continue;
            }

            if (child.Name.LocalName == "AlternateContent" && SelectSupportedHtmlAlternateContentBranch(child, options) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static void RenderGroupShape(
        StringBuilder sb,
        XElement grpSp,
        GroupEmuTransform parentTransform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        double slideCx,
        double slideCy,
        Dictionary<string, int> slideIndexMap,
        IReadOnlyDictionary<string, string> schemeColors,
        OoxmlHtmlExportOptions options)
    {
        string groupName = (string?)grpSp.Element(P + "nvGrpSpPr")?.Element(P + "cNvPr")?.Attribute("name") ?? "Group";
        GroupEmuTransform childTransform = ComposeGroupTransform(grpSp, parentTransform);

        sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"slide-group\" data-group=\"{HtmlExportShared.Encode(groupName)}\">");
        RenderShapeContainer(sb, grpSp, childTransform, pkg, slidePart, slideRels, slideCx, slideCy, slideIndexMap, schemeColors, options);
        sb.AppendLine("</div>");
    }

    private static GroupEmuTransform ComposeGroupTransform(XElement grpSp, GroupEmuTransform parent)
    {
        XElement? xfrm = grpSp.Element(P + "grpSpPr")?.Element(A + "xfrm");
        if (xfrm is null)
        {
            return parent;
        }

        XElement? off = xfrm.Element(A + "off");
        XElement? ext = xfrm.Element(A + "ext");
        XElement? chOff = xfrm.Element(A + "chOff");
        XElement? chExt = xfrm.Element(A + "chExt");

        if (!double.TryParse((string?)off?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offX) || !double.IsFinite(offX) ||
            !double.TryParse((string?)off?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offY) || !double.IsFinite(offY) ||
            !double.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extW) || !double.IsFinite(extW) ||
            !double.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extH) || !double.IsFinite(extH))
        {
            return parent;
        }

        double chOffX = double.TryParse((string?)chOff?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cox) && double.IsFinite(cox) ? cox : offX;
        double chOffY = double.TryParse((string?)chOff?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double coy) && double.IsFinite(coy) ? coy : offY;
        double chExtW = double.TryParse((string?)chExt?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cew) && double.IsFinite(cew) ? cew : extW;
        double chExtH = double.TryParse((string?)chExt?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ceh) && double.IsFinite(ceh) ? ceh : extH;

        double absOffX = parent.MapX(offX);
        double absOffY = parent.MapY(offY);
        double absExtW = parent.MapW(extW);
        double absExtH = parent.MapH(extH);

        double childScaleX = chExtW > 1e-6 ? absExtW / chExtW : parent.ScaleX;
        double childScaleY = chExtH > 1e-6 ? absExtH / chExtH : parent.ScaleY;
        return new GroupEmuTransform(absOffX, absOffY, childScaleX, childScaleY, chOffX, chOffY);
    }

    private static string BuildSlideBackgroundCss(
        XElement? bgEl,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> slideRels,
        IReadOnlyDictionary<string, string> schemeColors,
        OoxmlHtmlExportOptions options)
    {
        XElement? bgPr = bgEl?.Element(P + "bgPr");
        if (bgPr is null)
        {
            string? bgRefHex = PresentationSchemeColorHelper.ResolveColorElementHex(bgEl?.Element(P + "bgRef"), schemeColors);
            if (!string.IsNullOrEmpty(bgRefHex))
            {
                return $"background-color:{HtmlExportShared.NormalizeCssHex(bgRefHex)};";
            }

            if (schemeColors.TryGetValue("bg1", out string? bg1))
            {
                return $"background-color:{HtmlExportShared.NormalizeCssHex(bg1, "FFFFFF")};";
            }

            return "background-color:#FFFFFF;";
        }

        if (bgPr.Element(A + "blipFill") is { } blipFill && options.EmbedImagesAsBase64)
        {
            string? rid = (string?)blipFill.Element(A + "blip")?.Attribute(R + "embed");
            if (!string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out HtmlRelEntry rel))
            {
                string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, rel.Target);
                if (!string.IsNullOrEmpty(dataUri))
                {
                    return $"background-image:url('{dataUri}');background-size:cover;background-position:center;";
                }
            }
        }

        if (bgPr.Element(A + "gradFill") is { } grad)
        {
            var stops = grad.Element(A + "gsLst")?.Elements(A + "gs").ToList() ?? [];
            if (stops.Count >= 2)
            {
                string c1 = HtmlExportShared.NormalizeCssHex(
                    PresentationSchemeColorHelper.ResolveColorElementHex(stops[0], schemeColors),
                    "0F6CBD");
                string c2 = HtmlExportShared.NormalizeCssHex(
                    PresentationSchemeColorHelper.ResolveColorElementHex(stops[^1], schemeColors),
                    "115EA3");
                double ang = double.TryParse((string?)grad.Element(A + "lin")?.Attribute("ang"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double rawAng) && double.IsFinite(rawAng)
                    ? (((rawAng / 60000.0) + 90.0) % 360.0 + 360.0) % 360.0
                    : 135.0;
                return string.Create(CultureInfo.InvariantCulture, $"background:linear-gradient({ang:0.#}deg,{c1},{c2});");
            }
        }

        string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(bgPr.Element(A + "solidFill"), schemeColors);
        return $"background-color:{HtmlExportShared.NormalizeCssHex(solid, "FFFFFF")};";
    }

    private static string? ExtractNotesText(TemplatePackage pkg, string slidePart)
    {
        string slideRelsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (!pkg.XmlParts.TryGetValue(slideRelsPath, out XDocument? relsDoc)) return null;

        string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(slideRelsPath);
        string? notesTarget = relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship")
            .FirstOrDefault(e =>
                string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal) &&
                !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("Target")?.Value;

        if (string.IsNullOrEmpty(notesTarget)) return null;
        string notesPath = OoxmlPackageValidator.ResolveTargetPath(dir, notesTarget);
        if (!pkg.XmlParts.TryGetValue(notesPath, out XDocument? notesDoc)) return null;

        var lines = new List<string>();
        foreach (XElement sp in notesDoc.Descendants(P + "sp"))
        {
            string? phType = (string?)sp.Element(P + "nvSpPr")?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type");
            if (phType is not null &&
                (phType.Equals("sldImg", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("sldNum", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("hdr", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("ftr", StringComparison.OrdinalIgnoreCase) ||
                 phType.Equals("dt", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            XElement? txBody = sp.Element(P + "txBody");
            if (txBody is null) continue;

            foreach (XElement p in txBody.Elements(A + "p"))
            {
                string line = OoxmlPackageInspector.ExtractDirectParagraphText(p).Trim();
                if (!string.IsNullOrEmpty(line)) lines.Add(line);
            }
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private static ResolvedBox ReadElementTransform(
        XElement element, XElement? ownXfrm, GroupEmuTransform groupTransform,
        TemplatePackage pkg, string slidePart, double slideCx, double slideCy)
    {
        ResolvedBox box = ReadTransform(ownXfrm, groupTransform, slideCx, slideCy);
        if (box.WPercent > 0 || box.HPercent > 0) return box;

        ResolvedPlaceholderTransform inherited = PresentationPlaceholderResolver.ResolveShapeTransform(pkg.XmlParts, slidePart, element);
        if (!inherited.Found) return box;

        double absX = groupTransform.MapX(inherited.X), absY = groupTransform.MapY(inherited.Y);
        double absW = groupTransform.MapW(inherited.Cx), absH = groupTransform.MapH(inherited.Cy);
        return new ResolvedBox(
            absX / slideCx * 100.0, absY / slideCy * 100.0, absW / slideCx * 100.0, absH / slideCy * 100.0,
            absX, absY, absW, absH, inherited.RotationDegrees, inherited.FlipH, inherited.FlipV);
    }

    private static ResolvedBox ReadTransform(XElement? xfrm, GroupEmuTransform groupTransform, double slideCx, double slideCy)
    {
        if (xfrm is null) return new ResolvedBox(0, 0, 0, 0, 0, 0, 0, 0, 0, false, false);

        double rawX = double.TryParse((string?)xfrm.Element(A + "off")?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double xv) && double.IsFinite(xv) ? xv : 0.0;
        double rawY = double.TryParse((string?)xfrm.Element(A + "off")?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double yv) && double.IsFinite(yv) ? yv : 0.0;
        double rawW = double.TryParse((string?)xfrm.Element(A + "ext")?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wv) && double.IsFinite(wv) ? wv : 0.0;
        double rawH = double.TryParse((string?)xfrm.Element(A + "ext")?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double hv) && double.IsFinite(hv) ? hv : 0.0;
        double absX = groupTransform.MapX(rawX), absY = groupTransform.MapY(rawY), absW = groupTransform.MapW(rawW), absH = groupTransform.MapH(rawH);
        double rot = double.TryParse((string?)xfrm.Attribute("rot"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rv) && double.IsFinite(rv) ? rv / 60000.0 : 0.0;
        bool flipH = string.Equals((string?)xfrm.Attribute("flipH"), "1", StringComparison.Ordinal);
        bool flipV = string.Equals((string?)xfrm.Attribute("flipV"), "1", StringComparison.Ordinal);

        return new ResolvedBox(
            absX / slideCx * 100.0, absY / slideCy * 100.0, absW / slideCx * 100.0, absH / slideCy * 100.0,
            absX, absY, absW, absH, rot, flipH, flipV);
    }
}
