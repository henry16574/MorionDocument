using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static class PresentationHtmlConverter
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
        double slideCx = double.TryParse((string?)sldSz?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cx) && cx > 0 ? cx : 12192000.0;
        double slideCy = double.TryParse((string?)sldSz?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cy) && cy > 0 ? cy : 6858000.0;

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
                RenderShape(sb, child, transform, pkg, slidePart, slideCx, slideCy, slideRels, slideIndexMap, schemeColors);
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
        }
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

        if (!double.TryParse((string?)off?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offX) ||
            !double.TryParse((string?)off?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offY) ||
            !double.TryParse((string?)ext?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extW) ||
            !double.TryParse((string?)ext?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double extH))
        {
            return parent;
        }

        double chOffX = double.TryParse((string?)chOff?.Attribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cox) ? cox : offX;
        double chOffY = double.TryParse((string?)chOff?.Attribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out double coy) ? coy : offY;
        double chExtW = double.TryParse((string?)chExt?.Attribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cew) ? cew : extW;
        double chExtH = double.TryParse((string?)chExt?.Attribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ceh) ? ceh : extH;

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
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double rawAng)
                    ? (rawAng / 60000.0 + 90.0) % 360.0
                    : 135.0;
                return string.Create(CultureInfo.InvariantCulture, $"background:linear-gradient({ang:0.#}deg,{c1},{c2});");
            }
        }

        string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(bgPr.Element(A + "solidFill"), schemeColors);
        return $"background-color:{HtmlExportShared.NormalizeCssHex(solid, "FFFFFF")};";
    }

    private static void RenderShape(
        StringBuilder sb,
        XElement sp,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        double slideCx,
        double slideCy,
        Dictionary<string, HtmlRelEntry> slideRels,
        Dictionary<string, int> slideIndexMap,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? spPr = sp.Element(P + "spPr");
        ResolvedBox box = ReadElementTransform(sp, spPr?.Element(A + "xfrm"), transform, pkg, slidePart, slideCx, slideCy);
        if (box.WPercent <= 0 && box.HPercent <= 0) return;

        string name = (string?)sp.Element(P + "nvSpPr")?.Element(P + "cNvPr")?.Attribute("name") ?? string.Empty;
        bool isWatermark = name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase);

        XElement? prstGeom = PresentationPlaceholderResolver.ResolvePresetGeometry(pkg.XmlParts, slidePart, sp);
        string? prst = (string?)prstGeom?.Attribute("prst");
        (string? fillHex, string? borderHex, _) = PresentationPlaceholderResolver.ResolveStyleFillAndLine(pkg.XmlParts, slidePart, sp, schemeColors);
        XElement? ln = spPr?.Element(A + "ln");
        double borderPx = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lnEmu) && lnEmu > 0
            ? Math.Clamp((lnEmu / EmuPerPoint) * (96.0 / 72.0), 1.0, 6.0)
            : 1.0;

        var css = new StringBuilder();
        css.Append(CultureInfo.InvariantCulture, $"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;");
        AppendTransformCss(css, box);

        if (isWatermark)
        {
            css.Append("pointer-events:none;z-index:1;display:flex;align-items:center;justify-content:center;");
        }
        else
        {
            css.Append("z-index:2;padding:2px 4px;");
        }

        if (spPr?.Element(A + "gradFill") is { } shapeGrad && TryBuildGradientCss(shapeGrad, schemeColors, out string gradCss))
        {
            css.Append(gradCss);
        }
        else if (!string.IsNullOrEmpty(fillHex))
        {
            css.Append(CultureInfo.InvariantCulture, $"background-color:{HtmlExportShared.NormalizeCssHex(fillHex)};");
        }

        if (!string.IsNullOrEmpty(borderHex))
        {
            string borderStyle = ResolveCssBorderStyle((string?)ln?.Element(A + "prstDash")?.Attribute("val"));
            css.Append(CultureInfo.InvariantCulture, $"border:{borderPx:0.##}px {borderStyle} {HtmlExportShared.NormalizeCssHex(borderHex)};");
        }

        if (string.Equals(prst, "roundRect", StringComparison.OrdinalIgnoreCase))
        {
            double radiusPx = ComputeRoundRectBorderRadiusPx(prstGeom, box.AbsWEmu, box.AbsHEmu);
            css.Append(radiusPx <= 0.01
                ? "border-radius:0;"
                : string.Create(CultureInfo.InvariantCulture, $"border-radius:{radiusPx:0.##}px;"));
        }
        else if (string.Equals(prst, "ellipse", StringComparison.OrdinalIgnoreCase))
        {
            css.Append("border-radius:50%;");
        }

        string? shapeHref = ResolveActionHref(sp.Element(P + "nvSpPr")?.Element(P + "cNvPr")?.Element(A + "hlinkClick"), slideRels, slideIndexMap);
        string innerHtml = RenderTxBodyHtml(sp.Element(P + "txBody"), pkg, slidePart, sp, slideRels, slideIndexMap, schemeColors);

        if (shapeHref is not null)
        {
            string targetAttr = shapeHref.StartsWith('#') ? string.Empty : " target=\"_blank\" rel=\"noopener noreferrer\"";
            sb.AppendLine(CultureInfo.InvariantCulture, $"<a class=\"slide-el\" href=\"{HtmlExportShared.Encode(shapeHref)}\"{targetAttr} style=\"{css}text-decoration:none;\">{innerHtml}</a>");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"slide-el\" style=\"{css}\">{innerHtml}</div>");
        }
    }

    private static double ComputeRoundRectBorderRadiusPx(XElement? prstGeom, double widthEmu, double heightEmu)
    {
        double widthPt = Math.Max(0.1, widthEmu / EmuPerPoint);
        double heightPt = Math.Max(0.1, heightEmu / EmuPerPoint);
        int adj = 16667; // ECMA-376 default roundRect adjustment.

        XElement? gd = prstGeom?.Element(A + "avLst")?.Elements(A + "gd")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "adj", StringComparison.Ordinal));
        string? fmla = (string?)gd?.Attribute("fmla");
        if (!string.IsNullOrWhiteSpace(fmla) &&
            fmla.StartsWith("val ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(fmla.AsSpan(4).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedAdj))
        {
            adj = parsedAdj;
        }

        double radiusPt = PresentationTypographyHelper.RoundRectAdjToRadiusPt(adj, widthPt, heightPt);
        return radiusPt * (96.0 / 72.0);
    }

    private static string RenderTxBodyHtml(
        XElement? txBody,
        TemplatePackage pkg,
        string slidePart,
        XElement? ownerShape,
        Dictionary<string, HtmlRelEntry> slideRels,
        Dictionary<string, int> slideIndexMap,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        if (txBody is null) return string.Empty;
        var sb = new StringBuilder();
        string? vert = (string?)txBody.Element(A + "bodyPr")?.Attribute("vert");
        string vertCss = vert switch
        {
            "eaVert" or "vert" => "writing-mode:vertical-rl;",
            "vert270" => "writing-mode:vertical-lr;",
            _ => string.Empty
        };

        int autoNumCounter = 0;
        foreach (XElement p in txBody.Elements(A + "p"))
        {
            XElement? pPr = p.Element(A + "pPr");
            int lvl = int.TryParse((string?)pPr?.Attribute("lvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLvl) ? Math.Clamp(parsedLvl, 0, 8) : 0;
            ResolvedPlaceholderTextStyle inherited = ownerShape is not null
                ? PresentationPlaceholderResolver.ResolvePlaceholderTextDefaults(pkg.XmlParts, slidePart, ownerShape, lvl, schemeColors)
                : default;

            string algn = ((string?)pPr?.Attribute("algn") ?? inherited.Alignment) switch
            {
                "ctr" => "center",
                "r" => "right",
                "just" => "justify",
                _ => "left"
            };
            bool isRtl = (string?)pPr?.Attribute("rtl") is "1" or "true";
            string dirAttr = isRtl ? " dir=\"rtl\"" : string.Empty;
            string? bullet = (string?)pPr?.Element(A + "buChar")?.Attribute("char");
            XElement? buAutoNum = pPr?.Element(A + "buAutoNum");
            if (buAutoNum is not null)
            {
                if (autoNumCounter == 0 && int.TryParse((string?)buAutoNum.Attribute("startAt"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int startAt) && startAt > 0)
                {
                    autoNumCounter = startAt;
                }
                else
                {
                    autoNumCounter++;
                }

                bullet = string.Create(CultureInfo.InvariantCulture, $"{autoNumCounter}.");
            }
            else
            {
                autoNumCounter = 0;
            }

            string? bulletColor = PresentationSchemeColorHelper.ResolveColorElementHex(pPr?.Element(A + "buClr"), schemeColors);
            sb.Append(CultureInfo.InvariantCulture, $"<div{dirAttr} style=\"text-align:{algn};margin:0 0 2px;{vertCss}\">");
            if (!string.IsNullOrEmpty(bullet))
            {
                string buStyle = string.IsNullOrEmpty(bulletColor)
                    ? string.Empty
                    : $" style=\"color:{HtmlExportShared.NormalizeCssHex(bulletColor)};\"";
                sb.Append(CultureInfo.InvariantCulture, $"<span{buStyle}>{HtmlExportShared.Encode(bullet)} </span>");
            }

            foreach (XElement child in p.Elements())
            {
                if (child.Name == A + "br")
                {
                    sb.Append("<br />");
                    continue;
                }

                if (child.Name.LocalName == "AlternateContent")
                {
                    XElement? omml = child.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
                    string eqText = omml is not null
                        ? Equations.OmmlXmlCodec.ExtractLinearText(omml)
                        : string.Concat(child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback")
                            ?.Descendants(A + "t").Select(t => t.Value) ?? Enumerable.Empty<string>());
                    if (!string.IsNullOrWhiteSpace(eqText))
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"<span class=\"math-eq\" style=\"font-family:'Cambria Math',serif;\">{HtmlExportShared.Encode(eqText)}</span>");
                    }
                    continue;
                }

                if (child.Name != A + "r" && child.Name != A + "fld")
                {
                    continue;
                }

                string text = child.Element(A + "t")?.Value ?? string.Empty;
                if (string.IsNullOrEmpty(text)) continue;

                XElement? rPr = child.Element(A + "rPr");
                bool bold = rPr?.Attribute("b") is { } bAttr ? bAttr.Value is "1" or "true" : (inherited.Bold ?? false);
                bool italic = rPr?.Attribute("i") is { } iAttr ? iAttr.Value is "1" or "true" : (inherited.Italic ?? false);
                string? uAttr = (string?)rPr?.Attribute("u");
                bool underline = !string.IsNullOrEmpty(uAttr) && !string.Equals(uAttr, "none", StringComparison.OrdinalIgnoreCase);
                string? strikeAttr = (string?)rPr?.Attribute("strike");
                bool strike = !string.IsNullOrEmpty(strikeAttr) && !string.Equals(strikeAttr, "noStrike", StringComparison.OrdinalIgnoreCase);
                XElement? solidFill = rPr?.Element(A + "solidFill");
                string? color = PresentationSchemeColorHelper.ResolveColorElementHex(solidFill, schemeColors) ?? inherited.ColorHex;
                string? alpha = (string?)solidFill?.Descendants(A + "alpha").FirstOrDefault()?.Attribute("val");
                double szPt = double.TryParse((string?)rPr?.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out double szHun) && double.IsFinite(szHun) && szHun > 0
                    ? szHun / 100.0 : (inherited.FontSizePt ?? 14.0);

                var rCss = new StringBuilder();
                rCss.Append(CultureInfo.InvariantCulture, $"font-size:{Math.Max(9.0, szPt * 0.9):0.#}px;");
                if (!string.IsNullOrEmpty(color))
                {
                    rCss.Append(CultureInfo.InvariantCulture, $"color:{HtmlExportShared.NormalizeCssHex(color)};");
                }

                if (double.TryParse(alpha, NumberStyles.Float, CultureInfo.InvariantCulture, out double alphaVal) && double.IsFinite(alphaVal) && alphaVal < 100000)
                {
                    rCss.Append(CultureInfo.InvariantCulture, $"opacity:{alphaVal / 100000.0:0.##};");
                }

                if (bold) rCss.Append("font-weight:700;");
                if (italic) rCss.Append("font-style:italic;");
                if (underline && strike) rCss.Append("text-decoration:underline line-through;");
                else if (underline) rCss.Append("text-decoration:underline;");
                else if (strike) rCss.Append("text-decoration:line-through;");

                string span = $"<span style=\"{rCss}\">{HtmlExportShared.Encode(text)}</span>";
                string? href = ResolveActionHref(rPr?.Element(A + "hlinkClick"), slideRels, slideIndexMap);
                if (href is not null)
                {
                    string targetAttr = href.StartsWith('#') ? string.Empty : " target=\"_blank\" rel=\"noopener noreferrer\"";
                    sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{HtmlExportShared.Encode(href)}\"{targetAttr}>{span}</a>");
                }
                else
                {
                    sb.Append(span);
                }
            }

            sb.Append("</div>");
        }

        return sb.ToString();
    }

    private static void RenderPicture(
        StringBuilder sb,
        XElement pic,
        GroupEmuTransform transform,
        TemplatePackage pkg,
        string slidePart,
        Dictionary<string, HtmlRelEntry> slideRels,
        double slideCx,
        double slideCy,
        OoxmlHtmlExportOptions options)
    {
        if (!options.EmbedImagesAsBase64) return;
        XElement? spPr = pic.Element(P + "spPr");
        ResolvedBox box = ReadElementTransform(pic, spPr?.Element(A + "xfrm"), transform, pkg, slidePart, slideCx, slideCy);
        XElement? blip = pic.Element(P + "blipFill")?.Element(A + "blip");
        string? svgRid = (string?)blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
        string? rid = !string.IsNullOrEmpty(svgRid) && slideRels.ContainsKey(svgRid)
            ? svgRid
            : (string?)blip?.Attribute(R + "embed");
        if (string.IsNullOrEmpty(rid) || !slideRels.TryGetValue(rid, out HtmlRelEntry rel)) return;
        string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, rel.Target);
        if (string.IsNullOrEmpty(dataUri)) return;

        double opacity = double.TryParse((string?)blip?.Element(A + "alphaModFix")?.Attribute("amt"),
            NumberStyles.Float, CultureInfo.InvariantCulture, out double amt) && double.IsFinite(amt) ? amt / 100000.0 : 1.0;

        XElement? picCNvPr = pic.Element(P + "nvPicPr")?.Element(P + "cNvPr");
        string alt = (string?)picCNvPr?.Attribute("descr") ?? (string?)picCNvPr?.Attribute("name") ?? "Slide image";
        var xformSb = new StringBuilder();
        AppendTransformCss(xformSb, box);
        string opCss = opacity < 0.999 ? string.Create(CultureInfo.InvariantCulture, $"opacity:{opacity:0.##};") : string.Empty;
        string cropCss = BuildSrcRectCropCss(pic.Element(P + "blipFill")?.Element(A + "srcRect"));
        string fitMode = cropCss.Length > 0 ? "cover" : "contain";
        string effectCss = HtmlExportShared.BuildDrawingMlImageEffectCss(blip, spPr, includeOpacity: false);

        sb.AppendLine(CultureInfo.InvariantCulture,
            $"<img class=\"slide-el\" src=\"{dataUri}\" alt=\"{HtmlExportShared.Encode(alt)}\" style=\"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;object-fit:{fitMode};{xformSb}{cropCss}{opCss}{effectCss}\" />");
    }

    private static void RenderGraphicFrame(
        StringBuilder sb,
        XElement frame,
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
        ResolvedBox box = ReadElementTransform(frame, frame.Element(P + "xfrm"), transform, pkg, slidePart, slideCx, slideCy);
        XElement? relIdsEl = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "relIds");
        if (relIdsEl is not null)
        {
            string? dmRid = (string?)relIdsEl.Attribute(R + "dm");
            if (!string.IsNullOrEmpty(dmRid) && slideRels.TryGetValue(dmRid, out HtmlRelEntry dmRel) &&
                pkg.XmlParts.TryGetValue(dmRel.Target, out XDocument? dataDoc))
            {
                IReadOnlyList<string> lines = SmartArtXmlCodec.ExtractPlainTextLines(dataDoc);
                if (lines.Count > 0)
                {
                    var dSb = new StringBuilder();
                    dSb.Append("<div style=\"display:flex;flex-wrap:wrap;gap:6px;align-items:center;justify-content:center;width:100%;height:100%;padding:4px;\">");
                    foreach (string line in lines)
                        dSb.Append(CultureInfo.InvariantCulture, $"<div style=\"background:#EFF6FF;border:1px solid #0F6CBD;border-radius:6px;padding:6px 10px;font-size:12px;color:#0F172A;\">{HtmlExportShared.Encode(line)}</div>");
                    dSb.Append("</div>");
                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"<div class=\"slide-el slide-smartart\" style=\"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;\">{dSb}</div>");
                }
            }
            return;
        }

        XElement? cxEl = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "chart" && e.Name.NamespaceName == ExtendedChartXmlWriter.ChartExNamespace);
        if (cxEl is not null && options.IncludeChartsAsSvg)
        {
            string? cxRid = (string?)cxEl.Attribute(R + "id");
            if (!string.IsNullOrEmpty(cxRid) && slideRels.TryGetValue(cxRid, out HtmlRelEntry cxRel) &&
                pkg.XmlParts.TryGetValue(cxRel.Target, out XDocument? cxDoc))
            {
                try
                {
                    ExtendedChartReadData cxData = ExtendedChartXmlReader.Read(cxDoc);
                    string cxTitle = HtmlExportShared.Encode(cxData.Title ?? cxData.ChartType.ToString());
                    sb.AppendLine(CultureInfo.InvariantCulture,
                        $"<div class=\"slide-el slide-chartex\" style=\"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;border:1px solid #CBD5E1;border-radius:6px;padding:8px;background:#FFFFFF;\"><div style=\"font-weight:700;font-size:13px;margin-bottom:4px;\">{cxTitle} ({cxData.ChartType})</div></div>");
                }
                catch (System.IO.InvalidDataException) { }
            }
            return;
        }

        XElement? chartEl = frame.Descendants(C + "chart").FirstOrDefault();
        if (chartEl is not null && options.IncludeChartsAsSvg)
        {
            string? rid = (string?)chartEl.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && slideRels.TryGetValue(rid, out HtmlRelEntry rel) &&
                pkg.XmlParts.TryGetValue(rel.Target, out XDocument? chartDoc))
            {
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"<div class=\"slide-el\" style=\"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;\">{OoxmlChartSvgRenderer.RenderChartSvg(chartDoc)}</div>");
            }
            return;
        }

        XElement? tbl = frame.Descendants(A + "tbl").FirstOrDefault();
        if (tbl is not null)
        {
            var tSb = new StringBuilder();
            tSb.Append("<table style=\"margin:0;width:100%;height:100%;font-size:12px;\">");
            foreach (XElement tr in tbl.Elements(A + "tr"))
            {
                tSb.Append("<tr>");
                foreach (XElement tc in tr.Elements(A + "tc"))
                {
                    if ((string?)tc.Attribute("hMerge") is "1" or "true" ||
                        (string?)tc.Attribute("vMerge") is "1" or "true")
                    {
                        continue;
                    }

                    int colSpan = int.TryParse((string?)tc.Attribute("gridSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1 ? gs : 1;
                    int rowSpan = int.TryParse((string?)tc.Attribute("rowSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rs) && rs > 1 ? rs : 1;
                    string spanAttrs = string.Empty;
                    if (colSpan > 1) spanAttrs += $" colspan=\"{colSpan.ToString(CultureInfo.InvariantCulture)}\"";
                    if (rowSpan > 1) spanAttrs += $" rowspan=\"{rowSpan.ToString(CultureInfo.InvariantCulture)}\"";

                    string? fill = PresentationSchemeColorHelper.ResolveColorElementHex(tc.Element(A + "tcPr")?.Element(A + "solidFill"), schemeColors);
                    string cellStyle = string.IsNullOrEmpty(fill) ? string.Empty : $" style=\"background-color:{HtmlExportShared.NormalizeCssHex(fill)};\"";
                    tSb.Append(CultureInfo.InvariantCulture, $"<td{spanAttrs}{cellStyle}>{RenderTxBodyHtml(tc.Element(A + "txBody"), pkg, slidePart, null, slideRels, slideIndexMap, schemeColors)}</td>");
                }
                tSb.Append("</tr>");
            }
            tSb.Append("</table>");
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"<div class=\"slide-el\" style=\"left:{box.XPercent:0.###}%;top:{box.YPercent:0.###}%;width:{box.WPercent:0.###}%;height:{box.HPercent:0.###}%;overflow:auto;\">{tSb}</div>");
        }
    }

    private static void RenderConnector(
        StringBuilder sb,
        XElement cxn,
        GroupEmuTransform transform,
        double slideCx,
        double slideCy,
        IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? spPr = cxn.Element(P + "spPr");
        ResolvedBox box = ReadTransform(spPr?.Element(A + "xfrm"), transform, slideCx, slideCy);
        XElement? ln = spPr?.Element(A + "ln");
        string? rawColor = PresentationSchemeColorHelper.ResolveColorElementHex(ln?.Element(A + "solidFill"), schemeColors);
        string color = HtmlExportShared.NormalizeCssHex(rawColor, DocumentFluentPalette.BrandPrimary);
        double strokePt = double.TryParse((string?)ln?.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wEmu) && wEmu > 0
            ? Math.Clamp(wEmu / EmuPerPoint, 0.8, 6.0)
            : 1.5;

        string? tailType = (string?)ln?.Element(A + "tailEnd")?.Attribute("type");
        string? headType = (string?)ln?.Element(A + "headEnd")?.Attribute("type");
        bool hasTailArrow = !string.IsNullOrEmpty(tailType) && !string.Equals(tailType, "none", StringComparison.OrdinalIgnoreCase);
        bool hasHeadArrow = !string.IsNullOrEmpty(headType) && !string.Equals(headType, "none", StringComparison.OrdinalIgnoreCase);
        string dashAttr = ResolveSvgDashArray((string?)ln?.Element(A + "prstDash")?.Attribute("val"));

        double slideWPt = slideCx / EmuPerPoint;
        double slideHPt = slideCy / EmuPerPoint;
        double xPt = box.AbsXEmu / EmuPerPoint;
        double yPt = box.AbsYEmu / EmuPerPoint;
        double wPt = Math.Max(0.0, box.AbsWEmu / EmuPerPoint);
        double hPt = Math.Max(0.0, box.AbsHEmu / EmuPerPoint);

        double padPt = Math.Max(8.0, strokePt * 4.0);
        double svgXPt = xPt - padPt;
        double svgYPt = yPt - padPt;
        double vbW = Math.Max(padPt * 2.0, wPt + padPt * 2.0);
        double vbH = Math.Max(padPt * 2.0, hPt + padPt * 2.0);

        double x1 = box.FlipH ? padPt + wPt : padPt;
        double y1 = box.FlipV ? padPt + hPt : padPt;
        double x2 = box.FlipH ? padPt : padPt + wPt;
        double y2 = box.FlipV ? padPt : padPt + hPt;

        double dx = x2 - x1;
        double dy = y2 - y1;
        double len = Math.Sqrt(dx * dx + dy * dy);
        double arrowLen = Math.Max(6.5, strokePt * 3.8);
        double arrowHalfW = arrowLen * 0.48;

        double lineX1 = x1;
        double lineY1 = y1;
        double lineX2 = x2;
        double lineY2 = y2;
        if (len > 0.1)
        {
            double ux = dx / len;
            double uy = dy / len;
            if (hasTailArrow && len > arrowLen)
            {
                lineX2 -= ux * (arrowLen * 0.72);
                lineY2 -= uy * (arrowLen * 0.72);
            }

            if (hasHeadArrow && len > arrowLen)
            {
                lineX1 += ux * (arrowLen * 0.72);
                lineY1 += uy * (arrowLen * 0.72);
            }
        }

        double leftPct = svgXPt / slideWPt * 100.0;
        double topPct = svgYPt / slideHPt * 100.0;
        double widthPct = vbW / slideWPt * 100.0;
        double heightPct = vbH / slideHPt * 100.0;

        var svg = new StringBuilder(256);
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg class=\"slide-el slide-connector\" viewBox=\"0 0 {vbW:0.##} {vbH:0.##}\" style=\"left:{leftPct:0.###}%;top:{topPct:0.###}%;width:{widthPct:0.###}%;height:{heightPct:0.###}%;overflow:visible;pointer-events:none;z-index:3;\">");
        svg.Append(CultureInfo.InvariantCulture,
            $"<line x1=\"{lineX1:0.##}\" y1=\"{lineY1:0.##}\" x2=\"{lineX2:0.##}\" y2=\"{lineY2:0.##}\" stroke=\"{color}\" stroke-width=\"{strokePt:0.##}\" stroke-linecap=\"round\"{dashAttr} />");

        if (len > 0.1 && hasTailArrow)
        {
            AppendArrowHeadPolygon(svg, x2, y2, dx / len, dy / len, arrowLen, arrowHalfW, color);
        }

        if (len > 0.1 && hasHeadArrow)
        {
            AppendArrowHeadPolygon(svg, x1, y1, -dx / len, -dy / len, arrowLen, arrowHalfW, color);
        }

        svg.Append("</svg>");
        sb.AppendLine(svg.ToString());
    }

    private static void AppendArrowHeadPolygon(
        StringBuilder svg,
        double tipX,
        double tipY,
        double ux,
        double uy,
        double arrowLen,
        double arrowHalfW,
        string color)
    {
        double baseX = tipX - ux * arrowLen;
        double baseY = tipY - uy * arrowLen;
        double px = -uy * arrowHalfW;
        double py = ux * arrowHalfW;
        svg.Append(CultureInfo.InvariantCulture,
            $"<polygon points=\"{tipX:0.##},{tipY:0.##} {baseX + px:0.##},{baseY + py:0.##} {baseX - px:0.##},{baseY - py:0.##}\" fill=\"{color}\" />");
    }

    private static void AppendTransformCss(StringBuilder css, ResolvedBox box)
    {
        bool hasRot = Math.Abs(box.RotationDeg) > 0.01;
        if (!hasRot && !box.FlipH && !box.FlipV) return;
        css.Append("transform:");
        if (hasRot) css.Append(CultureInfo.InvariantCulture, $"rotate({box.RotationDeg:0.##}deg) ");
        if (box.FlipH) css.Append("scaleX(-1) ");
        if (box.FlipV) css.Append("scaleY(-1)");
        css.Append(';');
    }

    private static bool TryBuildGradientCss(XElement grad, IReadOnlyDictionary<string, string> schemeColors, out string css)
    {
        css = string.Empty;
        List<XElement> stops = grad.Element(A + "gsLst")?.Elements(A + "gs").ToList() ?? [];
        if (stops.Count < 2) return false;
        string c1 = HtmlExportShared.NormalizeCssHex(PresentationSchemeColorHelper.ResolveColorElementHex(stops[0], schemeColors), "0F6CBD");
        string c2 = HtmlExportShared.NormalizeCssHex(PresentationSchemeColorHelper.ResolveColorElementHex(stops[^1], schemeColors), "115EA3");
        double ang = double.TryParse((string?)grad.Element(A + "lin")?.Attribute("ang"), NumberStyles.Float, CultureInfo.InvariantCulture, out double rawAng)
            ? (rawAng / 60000.0 + 90.0) % 360.0 : 135.0;
        css = string.Create(CultureInfo.InvariantCulture, $"background:linear-gradient({ang:0.#}deg,{c1},{c2});");
        return true;
    }

    private static string ResolveCssBorderStyle(string? prstDash) => prstDash switch
    {
        "dot" or "sysDot" => "dotted",
        "dash" or "lgDash" or "dashDot" or "lgDashDot" or "lgDashDotDot" or "sysDash" or "sysDashDot" or "sysDashDotDot" => "dashed",
        _ => "solid"
    };

    private static string BuildSrcRectCropCss(XElement? srcRect)
    {
        if (srcRect is null) return string.Empty;
        static double Pct(XElement el, string attr) =>
            double.TryParse((string?)el.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0
                ? Math.Clamp(v / 1000.0, 0.0, 95.0) : 0.0;
        double l = Pct(srcRect, "l"), t = Pct(srcRect, "t"), r = Pct(srcRect, "r"), b = Pct(srcRect, "b");
        return (l > 0 || t > 0 || r > 0 || b > 0)
            ? string.Create(CultureInfo.InvariantCulture, $"clip-path:inset({t:0.##}% {r:0.##}% {b:0.##}% {l:0.##}%);")
            : string.Empty;
    }

    private static string ResolveSvgDashArray(string? prstDash) => prstDash switch
    {
        "dash" or "sysDash" => " stroke-dasharray=\"6,3\"",
        "dot" or "sysDot" => " stroke-dasharray=\"2,3\"",
        "dashDot" or "sysDashDot" => " stroke-dasharray=\"6,3,2,3\"",
        _ => string.Empty
    };

    private static string? ResolveActionHref(
        XElement? hlink,
        Dictionary<string, HtmlRelEntry> slideRels,
        Dictionary<string, int> slideIndexMap)
    {
        if (hlink is null) return null;
        string? rid = (string?)hlink.Attribute(R + "id");
        if (string.IsNullOrEmpty(rid) || !slideRels.TryGetValue(rid, out HtmlRelEntry rel)) return null;

        if (!rel.IsExternal && slideIndexMap.TryGetValue(rel.Target, out int targetSlide))
        {
            return $"#slide-{targetSlide.ToString(CultureInfo.InvariantCulture)}";
        }

        return HtmlExportShared.SanitizeLinkUrl(rel.Target);
    }

    private static string? ExtractNotesText(TemplatePackage pkg, string slidePart)
    {
        string slideRelsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (!pkg.XmlParts.TryGetValue(slideRelsPath, out XDocument? relsDoc)) return null;

        string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(slideRelsPath);
        string? notesTarget = relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal))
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
