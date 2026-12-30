using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

public static partial class PresentationLayoutAuditor
{
    private static void CollectAuditedElements(
        XElement container,
        AuditGroupTransform transform,
        IReadOnlyDictionary<string, XDocument> xmlDocs,
        string slidePart,
        IReadOnlyDictionary<string, string> schemeColors,
        List<AuditedElement> elements,
        ref int order)
    {
        foreach (XElement el in container.Elements())
        {
            string local = el.Name.LocalName;
            if (local is "nvGrpSpPr" or "grpSpPr" or "extLst")
            {
                continue;
            }

            if (local == "AlternateContent")
            {
                XElement? branch = SelectSupportedAlternateContentBranch(el);
                if (branch is not null)
                {
                    CollectAuditedElements(branch, transform, xmlDocs, slidePart, schemeColors, elements, ref order);
                }

                continue;
            }

            if (local == "grpSp")
            {
                AuditGroupTransform childTransform = ComposeChildGroupTransform(el, transform);
                CollectAuditedElements(el, childTransform, xmlDocs, slidePart, schemeColors, elements, ref order);
                continue;
            }

            string name = (string?)el.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvPr")?.Attribute("name") ?? local;
            if (name.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool allowZeroExtent = local == "cxnSp";
            ResolvedPlaceholderTransform resolved = PresentationPlaceholderResolver.ResolveShapeTransform(
                xmlDocs, slidePart, el, allowZeroExtent: allowZeroExtent);
            if (!resolved.Found)
            {
                continue;
            }

            double rawX = resolved.X / (double)OoxmlUnits.EmusPerInch;
            double rawY = resolved.Y / (double)OoxmlUnits.EmusPerInch;
            double rawW = resolved.Cx / (double)OoxmlUnits.EmusPerInch;
            double rawH = resolved.Cy / (double)OoxmlUnits.EmusPerInch;

            double x = transform.MapX(rawX);
            double y = transform.MapY(rawY);
            double w = transform.MapW(rawW);
            double h = transform.MapH(rawH);

            string kind = local switch
            {
                "sp" => "shape",
                "cxnSp" => "connector",
                "pic" => "image",
                "graphicFrame" => el.Descendants().Any(d => d.Name.LocalName == "tbl") ? "table"
                    : (el.Descendants().Any(d => d.Name.LocalName == "chart") ? "chart" : "graphic"),
                _ => local
            };

            if (kind == "table")
            {
                long rowEmuSum = 0;
                foreach (XElement tr in el.Descendants().Where(d => d.Name.LocalName == "tr"))
                {
                    if (long.TryParse((string?)tr.Attribute("h"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long trH) && trH > 0)
                    {
                        rowEmuSum += trH;
                    }
                }

                if (rowEmuSum > 0)
                {
                    double actualRowsH = transform.MapH(rowEmuSum / (double)OoxmlUnits.EmusPerInch);
                    if (actualRowsH > h) h = actualRowsH;
                }
            }

            bool hasText = local == "sp" && el.Descendants().Any(t => t.Name.LocalName == "t" && !string.IsNullOrWhiteSpace(t.Value));
            bool isForeground = hasText || kind is "table" or "chart" or "image";
            string? fillHex = local == "sp"
                ? PresentationPlaceholderResolver.ResolveStyleFillAndLine(xmlDocs, slidePart, el, schemeColors).FillHex
                : null;

            elements.Add(new AuditedElement(order++, name, kind, x, y, w, h, hasText, isForeground, fillHex, el));
        }
    }

    private static XElement? SelectSupportedAlternateContentBranch(XElement altContent)
    {
        foreach (XElement choice in altContent.Elements().Where(e => e.Name.LocalName == "Choice"))
        {
            if (HasSupportedAuditChild(choice))
            {
                return choice;
            }
        }

        return altContent.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
    }

    private static bool HasSupportedAuditChild(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp" || child.Name == P + "pic" || child.Name == P + "cxnSp" || child.Name == P + "grpSp")
            {
                return true;
            }

            if (child.Name == P + "graphicFrame")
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

    private static AuditGroupTransform ComposeChildGroupTransform(XElement grpSp, AuditGroupTransform parent)
    {
        XElement? grpSpPr = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr");
        XElement? xfrm = grpSpPr?.Elements().FirstOrDefault(e => e.Name.LocalName == "xfrm");
        if (xfrm is null)
        {
            return parent;
        }

        XElement? off = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
        XElement? ext = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
        XElement? chOff = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chOff");
        XElement? chExt = xfrm.Elements().FirstOrDefault(e => e.Name.LocalName == "chExt");

        if (!TryReadEmuPairInches(off, "x", "y", out double offX, out double offY) ||
            !TryReadEmuPairInches(ext, "cx", "cy", out double extW, out double extH))
        {
            return parent;
        }

        double chOffX = offX;
        double chOffY = offY;
        double chExtW = extW;
        double chExtH = extH;
        if (TryReadEmuPairInches(chOff, "x", "y", out double parsedChOffX, out double parsedChOffY))
        {
            chOffX = parsedChOffX;
            chOffY = parsedChOffY;
        }

        if (TryReadEmuPairInches(chExt, "cx", "cy", out double parsedChExtW, out double parsedChExtH))
        {
            chExtW = parsedChExtW;
            chExtH = parsedChExtH;
        }

        double mappedOffX = parent.MapX(offX);
        double mappedOffY = parent.MapY(offY);
        double mappedW = parent.MapW(extW);
        double mappedH = parent.MapH(extH);
        double scaleX = chExtW > 1e-6 ? mappedW / chExtW : parent.ScaleX;
        double scaleY = chExtH > 1e-6 ? mappedH / chExtH : parent.ScaleY;
        return new AuditGroupTransform(mappedOffX, mappedOffY, scaleX, scaleY, chOffX, chOffY);
    }

    private static bool TryReadEmuPairInches(
        XElement? el,
        string attrA,
        string attrB,
        out double aIn,
        out double bIn)
    {
        aIn = 0.0;
        bIn = 0.0;
        if (el is null)
        {
            return false;
        }

        if (!long.TryParse((string?)el.Attribute(attrA), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawA) ||
            !long.TryParse((string?)el.Attribute(attrB), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawB))
        {
            return false;
        }

        aIn = rawA / (double)OoxmlUnits.EmusPerInch;
        bIn = rawB / (double)OoxmlUnits.EmusPerInch;
        return true;
    }

    private static string ResolveSlideBackgroundHex(
        Dictionary<string, XDocument> xmlDocs,
        string slidePart,
        Dictionary<string, string> schemeColors)
    {
        (XElement? bgEl, _) = PresentationPlaceholderResolver.ResolveBackgroundElement(xmlDocs, slidePart);
        if (bgEl is not null)
        {
            string? bg = ResolveElementBgHex(bgEl, schemeColors);
            if (!string.IsNullOrEmpty(bg)) return bg!;
        }

        if (schemeColors.TryGetValue("bg1", out string? bg1) && DocumentColor.TryNormalizeHex(bg1, out string normBg1))
        {
            return normBg1;
        }

        if (schemeColors.TryGetValue("lt1", out string? lt1) && DocumentColor.TryNormalizeHex(lt1, out string normLt1))
        {
            return normLt1;
        }

        return "FFFFFF";
    }

    private static string? ResolveElementBgHex(XElement root, IReadOnlyDictionary<string, string> schemeColors)
    {
        XElement? bgPr = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "bgPr");
        if (bgPr is null)
        {
            XElement? bgRef = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "bgRef");
            return PresentationSchemeColorHelper.ResolveColorElementHex(bgRef, schemeColors);
        }

        string? solid = PresentationSchemeColorHelper.ResolveColorElementHex(
            bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill"),
            schemeColors);
        if (!string.IsNullOrEmpty(solid)) return solid;

        XElement? gradFill = bgPr.Elements().FirstOrDefault(e => e.Name.LocalName == "gradFill");
        if (gradFill is not null)
        {
            foreach (XElement gs in gradFill.Descendants().Where(e => e.Name.LocalName == "gs"))
            {
                string? stopHex = PresentationSchemeColorHelper.ResolveColorElementHex(gs, schemeColors);
                if (!string.IsNullOrEmpty(stopHex)) return stopHex;
            }
        }

        return null;
    }

    private static bool Encloses(AuditedElement outer, AuditedElement inner) =>
        outer.X <= inner.X + 0.04 &&
        outer.Y <= inner.Y + 0.04 &&
        outer.X + outer.W >= inner.X + inner.W - 0.04 &&
        outer.Y + outer.H >= inner.Y + inner.H - 0.04 &&
        (outer.W * outer.H) > (inner.W * inner.H * 1.15);
}
