using System;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

internal static class PresentationVisualsWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;

    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    internal static string? ResolveInheritedCustomBackgroundHex(
        PresentationSlideBuilder slide,
        PresentationBuilder pres)
    {
        int stdCount = PresentationSupportXmlWriter.StandardLayoutCatalog.Count;
        int customCount = pres.CustomMaster?.CustomLayouts.Count ?? 0;
        int layoutCount = stdCount + customCount;
        int clampedLayoutIdx = Math.Clamp(slide.LayoutIndex1Based, 1, layoutCount);
        if (clampedLayoutIdx > stdCount && pres.CustomMaster is { CustomLayouts: { Count: > 0 } layouts })
        {
            int customIdx = clampedLayoutIdx - stdCount - 1;
            if ((uint)customIdx < (uint)layouts.Count && !string.IsNullOrEmpty(layouts[customIdx].BackgroundColorHex))
            {
                return layouts[customIdx].BackgroundColorHex;
            }
        }

        return !string.IsNullOrEmpty(pres.CustomMaster?.BackgroundColorHex)
            ? pres.CustomMaster.BackgroundColorHex
            : null;
    }

    public static XElement? BuildBackgroundElement(
        PresentationSlideBuilder slide,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        ref int mediaCounter)
    {
        DocumentBackgroundOptions? bg = slide.BackgroundOptions;

        if (bg?.ImageBytes is { } imgBytes && bg.ImageInfo is { } imgInfo)
        {
            (string imgRid, string? svgRid) = RegisterSlideImage(pkg, slidePart, imgBytes, imgInfo, ref mediaCounter);
            var blip = new XElement(A + "blip", new XAttribute(R + "embed", imgRid));
            if (bg.Opacity < 0.9999)
            {
                int amt = Math.Clamp((int)Math.Round(bg.Opacity * 100000.0), 5000, 100000);
                blip.Add(new XElement(A + "alphaModFix", new XAttribute("amt", amt.ToString(CultureInfo.InvariantCulture))));
            }
            Media.DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);

            return new XElement(P + "bg",
                new XElement(P + "bgPr",
                    new XElement(A + "blipFill",
                        new XAttribute("dpi", "0"),
                        new XAttribute("rotWithShape", "1"),
                        blip,
                        new XElement(A + "stretch", new XElement(A + "fillRect"))),
                    new XElement(A + "effectLst")));
        }

        if (bg is { ColorHex: not null, GradientEndColorHex: not null })
        {
            double deg = double.IsFinite(bg.GradientAngleDegrees) ? bg.GradientAngleDegrees : 0.0;
            double normDeg = ((deg % 360.0) + 360.0) % 360.0;
            int ang = (int)Math.Round(normDeg * 60000.0) % 21600000;

            return new XElement(P + "bg",
                new XElement(P + "bgPr",
                    new XElement(A + "gradFill",
                        new XElement(A + "gsLst",
                            new XElement(A + "gs",
                                new XAttribute("pos", "0"),
                                new XElement(A + "srgbClr", new XAttribute("val", bg.ColorHex))),
                            new XElement(A + "gs",
                                new XAttribute("pos", "100000"),
                                new XElement(A + "srgbClr", new XAttribute("val", bg.GradientEndColorHex)))),
                        new XElement(A + "lin",
                            new XAttribute("ang", ang.ToString(CultureInfo.InvariantCulture)),
                            new XAttribute("scaled", "1"))),
                    new XElement(A + "effectLst")));
        }

        if (bg is null && slide.BackgroundHex is null && ResolveInheritedCustomBackgroundHex(slide, pres) is not null)
        {
            return null;
        }

        string bgHex = slide.BackgroundHex ?? pres.Theme.BackgroundColorHex;
        return new XElement(P + "bg",
            new XElement(P + "bgPr",
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", bgHex))),
                new XElement(A + "effectLst")));
    }

    public static void AppendWatermarkIfPresent(
        XElement spTree,
        PresentationSlideBuilder slide,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        ref uint shapeId,
        ref int mediaCounter)
    {
        DocumentWatermarkOptions? wm = slide.WatermarkOptions ?? pres.DefaultWatermarkOptions;
        if (wm is null)
        {
            return;
        }

        long slideW = OoxmlUnits.InchesToEmu(pres.SlideWidthInches);
        long slideH = OoxmlUnits.InchesToEmu(pres.SlideHeightInches);
        int rot = (int)Math.Round(wm.RotationDegrees * 60000.0);
        int alphaAmt = Math.Clamp((int)Math.Round(wm.OpacityValue * 100000.0), 5000, 100000);
        uint id = shapeId++;
        string idStr = id.ToString(CultureInfo.InvariantCulture);

        if (wm.ImageBytes is { } imgBytes && wm.ImageInfo is { } imgInfo)
        {
            (string imgRid, string? svgRid) = RegisterSlideImage(pkg, slidePart, imgBytes, imgInfo, ref mediaCounter);
            double scale = wm.ScalePercent / 100.0;
            long maxW = Math.Max(91440L, (long)Math.Round(slideW * 0.7 * scale));
            long maxH = Math.Max(91440L, (long)Math.Round(slideH * 0.7 * scale));
            double ratio = Math.Min((double)maxW / imgInfo.WidthPx, (double)maxH / imgInfo.HeightPx);
            long cx = Math.Max(91440L, (long)Math.Round(imgInfo.WidthPx * ratio));
            long cy = Math.Max(91440L, (long)Math.Round(imgInfo.HeightPx * ratio));
            long x = (slideW - cx) / 2;
            long y = (slideH - cy) / 2;

            var wmBlip = new XElement(A + "blip",
                new XAttribute(R + "embed", imgRid),
                new XElement(A + "alphaModFix", new XAttribute("amt", alphaAmt.ToString(CultureInfo.InvariantCulture))));
            Media.DrawingMlBlipHelper.AppendSvgBlipExtension(wmBlip, svgRid);

            spTree.Add(new XElement(P + "pic",
                new XElement(P + "nvPicPr",
                    new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Watermark {idStr}")),
                    new XElement(P + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1"))),
                    new XElement(P + "nvPr")),
                new XElement(P + "blipFill",
                    wmBlip,
                    new XElement(A + "stretch", new XElement(A + "fillRect"))),
                new XElement(P + "spPr",
                    BuildXfrm(x, y, cx, cy, rot),
                    new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")))));
            return;
        }

        if (!string.IsNullOrWhiteSpace(wm.Text))
        {
            double scale = wm.ScalePercent / 100.0;
            long cx = Math.Max(914400L, (long)Math.Round(slideW * 0.85 * scale));
            long cy = Math.Max(914400L, (long)Math.Round(OoxmlUnits.PointsToEmu(wm.FontSizePt * 1.8) * scale));
            long x = (slideW - cx) / 2;
            long y = (slideH - cy) / 2;

            string sz = OoxmlUnits.PointsToHundredthPoints(wm.FontSizePt).ToString(CultureInfo.InvariantCulture);
            string safeFont = OoxmlXmlSecurity.StripInvalidXmlChars(wm.FontName);
            string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(wm.Text);

            var rPr = new XElement(A + "rPr",
                new XAttribute("lang", "en-US"),
                new XAttribute("sz", sz),
                new XAttribute("b", "1"),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr",
                        new XAttribute("val", wm.ColorHex),
                        new XElement(A + "alpha", new XAttribute("val", alphaAmt.ToString(CultureInfo.InvariantCulture))))),
                new XElement(A + "latin", new XAttribute("typeface", safeFont)),
                new XElement(A + "ea", new XAttribute("typeface", safeFont)),
                new XElement(A + "cs", new XAttribute("typeface", safeFont)));

            spTree.Add(new XElement(P + "sp",
                new XElement(P + "nvSpPr",
                    new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Watermark {idStr}")),
                    new XElement(P + "cNvSpPr", new XAttribute("txBox", "1")),
                    new XElement(P + "nvPr")),
                new XElement(P + "spPr",
                    BuildXfrm(x, y, cx, cy, rot),
                    new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")),
                    new XElement(A + "noFill")),
                new XElement(P + "txBody",
                    new XElement(A + "bodyPr", new XAttribute("wrap", "square"), new XAttribute("anchor", "ctr")),
                    new XElement(A + "lstStyle"),
                    new XElement(A + "p",
                        new XElement(A + "pPr", new XAttribute("algn", "ctr")),
                        new XElement(A + "r", rPr, new XElement(A + "t", safeText)),
                        new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"), new XAttribute("sz", sz))))));
        }
    }

    internal static (string RasterRid, string? SvgRid) RegisterSlideImage(
        OpcPackageWriter pkg,
        string slidePart,
        byte[] bytes,
        OoxmlImageInfo info,
        ref int mediaCounter)
    {
        if (info.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = Media.OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(bytes, info.WidthPx, info.HeightPx);
            mediaCounter++;
            string pngPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.png");
            pkg.AddBinaryPart(pngPath, pngFallback, "png", "image/png");
            string pngRid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.png"));

            mediaCounter++;
            string svgPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.svg");
            pkg.AddBinaryPart(svgPath, bytes, "svg", "image/svg+xml");
            string svgRid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.svg"));
            return (pngRid, svgRid);
        }

        mediaCounter++;
        string mediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.{info.Extension}");
        pkg.AddBinaryPart(mediaPath, bytes, info.Extension, info.ContentType);
        string rid = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.{info.Extension}"));
        return (rid, null);
    }

    private static XElement BuildXfrm(long x, long y, long cx, long cy, int rot)
    {
        var xfrm = new XElement(A + "xfrm");
        if (rot != 0)
        {
            xfrm.Add(new XAttribute("rot", rot.ToString(CultureInfo.InvariantCulture)));
        }

        xfrm.Add(
            new XElement(A + "off",
                new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
            new XElement(A + "ext",
                new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))));
        return xfrm;
    }
}
