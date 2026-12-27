using System;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Media;

/// <summary>
/// Schema-valid ECMA-376 DrawingML XML builder for image opacity, preset geometry,
/// and ordered <c>a:effectLst</c> elements (avoiding duplicate blur/shadow over baked RGBA PNGs).
/// </summary>
internal static class DrawingMlImageEffectWriter
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static XElement? BuildAlphaModFix(DocumentImageEffectOptions? eff, bool rasterProcessed)
    {
        if (eff is null || rasterProcessed || eff.Opacity >= 0.9999)
        {
            return null;
        }

        int amt = Math.Clamp((int)Math.Round(eff.Opacity * 100000.0), 0, 100000);
        return new XElement(A + "alphaModFix", new XAttribute("amt", amt.ToString(CultureInfo.InvariantCulture)));
    }

    public static XElement ResolvePresetGeometry(DocumentImageEffectOptions? eff, bool rasterProcessed)
    {
        if (eff is null || rasterProcessed)
        {
            return new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"));
        }

        if (eff.ShapeMask is ImageShapeMask.Circle or ImageShapeMask.Ellipse)
        {
            return new XElement(A + "prstGeom", new XAttribute("prst", "ellipse"), new XElement(A + "avLst"));
        }

        if (eff.ShapeMask == ImageShapeMask.RoundedRectangle || eff.CornerRadiusRatio > 0.0)
        {
            double ratio = eff.CornerRadiusRatio > 0.0 ? eff.CornerRadiusRatio : 0.08;
            int adj = Math.Clamp((int)Math.Round(ratio * 100000.0), 0, 50000);
            return new XElement(A + "prstGeom",
                new XAttribute("prst", "roundRect"),
                new XElement(A + "avLst",
                    new XElement(A + "gd",
                        new XAttribute("name", "adj"),
                        new XAttribute("fmla", string.Create(CultureInfo.InvariantCulture, $"val {adj}")))));
        }

        return new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"));
    }

    /// <summary>
    /// Builds a schema-valid <c>a:effectLst</c> strictly ordered per ECMA-376 <c>CT_EffectList</c>:
    /// <c>a:blur</c>, <c>a:glow</c>, <c>a:outerShdw</c>, <c>a:softEdge</c>.
    /// </summary>
    public static XElement? BuildEffectList(DocumentImageEffectOptions? eff, bool rasterProcessed)
    {
        if (eff is null)
        {
            return null;
        }

        var effectLst = new XElement(A + "effectLst");

        if (!rasterProcessed && eff.SoftFocusBlurPx > 0.0)
        {
            long blurRad = Math.Max(0L, OoxmlUnits.PixelsToEmu((int)Math.Round(eff.SoftFocusBlurPx)));
            effectLst.Add(new XElement(A + "blur", new XAttribute("rad", blurRad.ToString(CultureInfo.InvariantCulture))));
        }

        if (!rasterProcessed && !string.IsNullOrWhiteSpace(eff.GlowColorHex) && eff.GlowRadiusPt > 0.0)
        {
            long glowRad = Math.Max(0L, OoxmlUnits.PointsToEmu(eff.GlowRadiusPt));
            string hex = DocumentColor.NormalizeHex(eff.GlowColorHex);
            effectLst.Add(new XElement(A + "glow",
                new XAttribute("rad", glowRad.ToString(CultureInfo.InvariantCulture)),
                new XElement(A + "srgbClr",
                    new XAttribute("val", hex),
                    new XElement(A + "alpha", new XAttribute("val", "60000")))));
        }

        if (!rasterProcessed && eff.DropShadow && eff.ShadowOpacity > 0.0)
        {
            long blurRad = Math.Max(0L, OoxmlUnits.PixelsToEmu((int)Math.Round(eff.ShadowBlurPx)));
            double distPx = Math.Sqrt(eff.ShadowOffsetX * eff.ShadowOffsetX + eff.ShadowOffsetY * eff.ShadowOffsetY);
            long distEmu = Math.Max(0L, OoxmlUnits.PixelsToEmu((int)Math.Round(distPx)));
            double angleDeg = ((Math.Atan2(eff.ShadowOffsetY, eff.ShadowOffsetX) * 180.0 / Math.PI) % 360.0 + 360.0) % 360.0;
            long dir = (long)Math.Round(angleDeg * 60000.0);
            int shadowAlpha = Math.Clamp((int)Math.Round(eff.ShadowOpacity * 100000.0), 0, 100000);

            effectLst.Add(new XElement(A + "outerShdw",
                new XAttribute("blurRad", blurRad.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dist", distEmu.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dir", dir.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("algn", "tl"),
                new XElement(A + "srgbClr",
                    new XAttribute("val", "000000"),
                    new XElement(A + "alpha", new XAttribute("val", shadowAlpha.ToString(CultureInfo.InvariantCulture))))));
        }

        if (!rasterProcessed && eff.SoftEdgePx > 0.0)
        {
            long softRad = Math.Max(0L, OoxmlUnits.PixelsToEmu((int)Math.Round(eff.SoftEdgePx)));
            effectLst.Add(new XElement(A + "softEdge", new XAttribute("rad", softRad.ToString(CultureInfo.InvariantCulture))));
        }

        return effectLst.HasElements ? effectLst : null;
    }

    public static void ApplyToBlipAndShapePr(
        XElement blip,
        XElement spPr,
        DocumentImageEffectOptions? eff,
        bool rasterProcessed)
    {
        if (eff is null)
        {
            return;
        }

        XElement? alphaModFix = BuildAlphaModFix(eff, rasterProcessed);
        if (alphaModFix is not null)
        {
            if (blip.Element(A + "alphaModFix") is { } existingAlpha)
            {
                existingAlpha.ReplaceWith(alphaModFix);
            }
            else if (blip.Element(A + "extLst") is { } blipExtLst)
            {
                blipExtLst.AddBeforeSelf(alphaModFix);
            }
            else
            {
                blip.Add(alphaModFix);
            }
        }

        XElement? existingPrstGeom = spPr.Element(A + "prstGeom");
        XElement resolvedPrstGeom = ResolvePresetGeometry(eff, rasterProcessed);
        if (existingPrstGeom is not null)
        {
            existingPrstGeom.ReplaceWith(resolvedPrstGeom);
        }
        else if (spPr.Element(A + "xfrm") is { } xfrm)
        {
            xfrm.AddAfterSelf(resolvedPrstGeom);
        }
        else
        {
            spPr.AddFirst(resolvedPrstGeom);
        }

        XElement? effectLst = BuildEffectList(eff, rasterProcessed);
        if (effectLst is not null)
        {
            if (spPr.Element(A + "effectLst") is { } existingEffectLst)
            {
                existingEffectLst.ReplaceWith(effectLst);
            }
            else if ((spPr.Element(A + "scene3d") ?? spPr.Element(A + "sp3d") ?? spPr.Element(A + "extLst")) is { } afterEffect)
            {
                afterEffect.AddBeforeSelf(effectLst);
            }
            else
            {
                spPr.Add(effectLst);
            }
        }
    }
}
