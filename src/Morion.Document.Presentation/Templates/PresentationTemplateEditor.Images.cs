using System;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using Morion.Document.Media;
using Morion.Document.Presentation;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    /// <summary>
    /// Inserts an image onto the specified 1-based slide at the given position and bounding box,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    /// <param name="slide1Based">1-based target slide index.</param>
    /// <param name="imageBytes">Raw encoded image bytes (PNG, JPEG, BMP, GIF, WebP, or SVG).</param>
    /// <param name="xInches">Left coordinate in inches from the slide's left edge.</param>
    /// <param name="yInches">Top coordinate in inches from the slide's top edge.</param>
    /// <param name="maxWidthInches">Maximum (or exact when <paramref name="preserveAspectRatio"/> is <see langword="false"/>) width in inches.</param>
    /// <param name="maxHeightInches">Maximum (or exact when <paramref name="preserveAspectRatio"/> is <see langword="false"/>) height in inches.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    /// <param name="altText">Optional accessibility alternative text embedded on <c>p:cNvPr/@descr</c>.</param>
    /// <param name="preserveAspectRatio">When <see langword="true"/> (default), fits proportionally inside <paramref name="maxWidthInches"/> x <paramref name="maxHeightInches"/>.</param>
    /// <returns>This editor instance for fluent chaining.</returns>
    public PresentationTemplateEditor AddImageToSlide(
        int slide1Based,
        byte[] imageBytes,
        double xInches,
        double yInches,
        double maxWidthInches,
        double maxHeightInches,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        bool preserveAspectRatio = true)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        PresentationTypographyHelper.ThrowIfNotFinite(xInches);
        PresentationTypographyHelper.ThrowIfNotFinite(yInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxWidthInches);
        PresentationTypographyHelper.ThrowIfNotFinitePositive(maxHeightInches);

        string slidePart = ResolveSlidePartByIndex(slide1Based);
        XDocument slideDoc = _package.GetRequiredXml(slidePart);
        XElement spTree = slideDoc.Root?.Element(P + "cSld")?.Element(P + "spTree")
            ?? throw new InvalidDataException($"Slide '{slidePart}' is missing <p:spTree>.");

        (string relId, string? svgRelId, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
            RegisterSlideImageMedia(slidePart, imageBytes, effects);

        long x = OoxmlUnits.InchesToEmu(xInches);
        long y = OoxmlUnits.InchesToEmu(yInches);
        long maxW = OoxmlUnits.InchesToEmu(maxWidthInches);
        long maxH = OoxmlUnits.InchesToEmu(maxHeightInches);
        long cx;
        long cy;

        if (preserveAspectRatio)
        {
            double ratio = Math.Min((double)maxW / Math.Max(1, info.WidthPx), (double)maxH / Math.Max(1, info.HeightPx));
            cx = Math.Max(91440L, (long)Math.Round(info.WidthPx * ratio));
            cy = Math.Max(91440L, (long)Math.Round(info.HeightPx * ratio));
        }
        else
        {
            cx = Math.Max(91440L, maxW);
            cy = Math.Max(91440L, maxH);
        }

        uint shapeId = GetMaxShapeId(spTree) + 1;
        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);
        string name = $"Picture {idStr}";
        string? descr = string.IsNullOrWhiteSpace(altText) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(altText);

        var cNvPr = new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", name));
        if (!string.IsNullOrEmpty(descr))
        {
            cNvPr.Add(new XAttribute("descr", descr));
        }

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", relId));
        var spPr = new XElement(P + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off",
                    new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "ext",
                    new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, eff, rasterProcessed);
        if (svgRelId is not null)
        {
            DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRelId);
        }

        var pic = new XElement(P + "pic",
            new XElement(P + "nvPicPr",
                cNvPr,
                new XElement(P + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1"))),
                new XElement(P + "nvPr")),
            new XElement(P + "blipFill",
                blip,
                new XElement(A + "stretch", new XElement(A + "fillRect"))),
            spPr);

        spTree.Add(pic);
        return this;
    }

    /// <summary>
    /// Inserts an image loaded from disk onto the specified 1-based slide at the given position and bounding box,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    public PresentationTemplateEditor AddImageToSlide(
        int slide1Based,
        string imagePath,
        double xInches,
        double yInches,
        double maxWidthInches,
        double maxHeightInches,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        bool preserveAspectRatio = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AddImageToSlide(
            slide1Based,
            File.ReadAllBytes(imagePath),
            xInches,
            yInches,
            maxWidthInches,
            maxHeightInches,
            effects,
            altText,
            preserveAspectRatio);
    }
}
