using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class PresentationTemplateEditor
{
    private void BindPresentationImageShapes(
        XDocument slideDoc,
        string slidePart,
        TemplateDataBinder.BindingScope scope,
        TemplateBindOptions options)
    {
        XElement? spTree = slideDoc.Root?.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is null)
        {
            return;
        }

        uint nextShapeId = GetMaxShapeId(spTree) + 1;
        foreach (XElement sp in slideDoc.Descendants(P + "sp").ToList())
        {
            string text = TemplateDataBinder.ReadParagraphText(sp, A + "t");
            if (!TemplateDataBinder.TryParseStandaloneTag(text.AsSpan(), out TemplateDataBinder.TagToken imgTag) ||
                imgTag.Kind != TemplateDataBinder.TokenKind.Image)
            {
                continue;
            }

            if (!scope.TryResolve(imgTag.Expression.AsSpan(), out TemplateDataValue val) ||
                val.Kind != TemplateValueKind.Image ||
                val.ImageValue is null)
            {
                if (options.RemoveUnmatchedTags)
                {
                    foreach (XElement p in sp.Descendants(A + "p"))
                    {
                        TemplateDataBinder.BindParagraphInline(p, A + "r", A + "t", scope, options, preserveImageTags: false);
                    }
                }

                continue;
            }

            if (!TryResolveShapeTransformBounds(sp, slidePart, out long x, out long y, out long boxCx, out long boxCy))
            {
                continue;
            }

            TemplateImageValue imgVal = val.ImageValue;
            (string relId, string? svgRelId, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
                RegisterSlideImageMedia(slidePart, imgVal.Bytes, imgVal.Effects);

            double? reqW = imgTag.ImageWidthInches ?? imgVal.WidthInches;
            double? reqH = imgTag.ImageHeightInches ?? imgVal.HeightInches;
            double aspect = (double)info.HeightPx / Math.Max(1, info.WidthPx);
            long cx;
            long cy;
            if (reqW.HasValue && reqH.HasValue)
            {
                cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(reqW.Value));
                cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(reqH.Value));
            }
            else if (reqW.HasValue)
            {
                cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(reqW.Value));
                cy = Math.Max(91440L, (long)Math.Round(cx * aspect));
            }
            else if (reqH.HasValue)
            {
                cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(reqH.Value));
                cx = Math.Max(91440L, (long)Math.Round(cy / Math.Max(1e-6, aspect)));
            }
            else
            {
                double ratio = Math.Min((double)boxCx / Math.Max(1, info.WidthPx), (double)boxCy / Math.Max(1, info.HeightPx));
                cx = Math.Max(91440L, (long)Math.Round(info.WidthPx * ratio));
                cy = Math.Max(91440L, (long)Math.Round(info.HeightPx * ratio));
            }

            string idStr = (nextShapeId++).ToString(CultureInfo.InvariantCulture);
            string altName = OoxmlXmlSecurity.StripInvalidXmlChars(imgVal.AltText ?? $"Picture {idStr}");
            var cNvPr = new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", altName));
            if (!string.IsNullOrWhiteSpace(imgVal.AltText))
            {
                cNvPr.SetAttributeValue("descr", altName);
            }

            var blip = new XElement(A + "blip", new XAttribute(R + "embed", relId));
            var spPr = new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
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

            sp.ReplaceWith(pic);
        }
    }

    internal (string RelId, string? SvgRelId, OoxmlImageInfo Info, DocumentImageEffectOptions? EffectiveEffects, bool RasterProcessed)
        RegisterSlideImageMedia(string slidePart, byte[] rawBytes, DocumentImageEffectOptions? effects)
    {
        byte[] finalBytes = rawBytes;
        DocumentImageEffectOptions? eff = effects is { HasAnyEffect: true } ? effects.ResolveEffective() : null;
        bool rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(finalBytes, eff);
        if (rasterProcessed)
        {
            finalBytes = DocumentImageEffectProcessor.Apply(finalBytes, eff);
        }

        OoxmlImageInfo info = OoxmlImageHelper.Inspect(finalBytes);
        if (info.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(finalBytes, info.WidthPx, info.HeightPx);
            int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
            string pngPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{pngNum}.png");
            _package.BinaryParts[pngPath] = pngFallback;
            _package.EnsureDefaultContentType("png", "image/png");
            string pngRelId = _package.AddRelationship(slidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", pngPath));

            int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
            string svgPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{svgNum}.svg");
            _package.BinaryParts[svgPath] = finalBytes;
            _package.EnsureDefaultContentType("svg", "image/svg+xml");
            string svgRelId = _package.AddRelationship(slidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", svgPath));
            return (pngRelId, svgRelId, info, eff, rasterProcessed);
        }

        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "ppt/media/");
        string mediaPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaNum}.{info.Extension}");
        _package.BinaryParts[mediaPath] = finalBytes;
        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        string relId = _package.AddRelationship(slidePart, RelImage, TemplatePackage.BuildRelativeTarget("ppt/slides", mediaPath));
        return (relId, null, info, eff, rasterProcessed);
    }

    private XDocument? TryGetSlideNotesDocument(string slidePart)
    {
        string slideRelsPath = TemplatePackage.BuildRelsPath(slidePart);
        if (!_package.XmlParts.TryGetValue(slideRelsPath, out XDocument? slideRels) || slideRels.Root is null)
        {
            return null;
        }

        string slideDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(slideRelsPath);
        string? notesTarget = slideRels.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), RelNotesSlide, StringComparison.Ordinal))
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        if (string.IsNullOrWhiteSpace(notesTarget))
        {
            return null;
        }

        string notesPart = OoxmlPackageValidator.ResolveTargetPath(slideDir, notesTarget);
        return _package.XmlParts.TryGetValue(notesPart, out XDocument? notesDoc) ? notesDoc : null;
    }

    private bool TryResolveShapeTransformBounds(
        XElement sp, string slidePart, out long x, out long y, out long cx, out long cy)
    {
        Presentation.ResolvedPlaceholderTransform resolved =
            Presentation.PresentationPlaceholderResolver.ResolveShapeTransform(_package.XmlParts, slidePart, sp);
        if (resolved.Found)
        {
            x = resolved.X;
            y = resolved.Y;
            cx = resolved.Cx;
            cy = resolved.Cy;
            return true;
        }

        x = y = cx = cy = 0;
        return false;
    }
}
