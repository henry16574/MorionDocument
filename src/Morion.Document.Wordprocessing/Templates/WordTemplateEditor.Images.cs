using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    /// <summary>
    /// Appends an inline image with optional blending effects at the end of the Word document body.
    /// </summary>
    /// <param name="imageBytes">Raw encoded image bytes (PNG, JPEG, BMP, GIF, WebP, or SVG).</param>
    /// <param name="maxWidthInches">Maximum width in inches while preserving aspect ratio.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    /// <param name="altText">Optional accessibility alternative text.</param>
    /// <param name="alignment">Horizontal paragraph alignment.</param>
    public WordTemplateEditor AppendImage(
        byte[] imageBytes,
        double maxWidthInches,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ValidatePositiveFiniteImageDimension(maxWidthInches, nameof(maxWidthInches));
        var options = BuildWordImageBuilder(maxWidthInches, effects, altText, alignment);
        return AppendImageInternal(imageBytes, options);
    }

    /// <summary>
    /// Appends an inline image loaded from disk with optional blending effects at the end of the Word document body.
    /// </summary>
    /// <param name="imagePath">Path to the source image file.</param>
    /// <param name="maxWidthInches">Maximum width in inches while preserving aspect ratio.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    /// <param name="altText">Optional accessibility alternative text.</param>
    /// <param name="alignment">Horizontal paragraph alignment.</param>
    public WordTemplateEditor AppendImage(
        string imagePath,
        double maxWidthInches,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AppendImage(File.ReadAllBytes(imagePath), maxWidthInches, effects, altText, alignment);
    }

    /// <summary>
    /// Inserts an inline image paragraph immediately before paragraph(s) containing <paramref name="anchorText"/>.
    /// </summary>
    /// <param name="anchorText">Text substring used to locate target paragraph(s).</param>
    /// <param name="imageBytes">Raw encoded image bytes.</param>
    /// <param name="maxWidthInches">Maximum width in inches while preserving aspect ratio.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    /// <param name="altText">Optional accessibility alternative text.</param>
    /// <param name="alignment">Horizontal paragraph alignment.</param>
    /// <param name="firstMatchOnly">When <see langword="true"/>, inserts before only the first matching paragraph; otherwise before every match.</param>
    public WordTemplateEditor InsertImageBefore(
        string anchorText,
        byte[] imageBytes,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool firstMatchOnly = true) =>
        InsertImageRelativeToAnchor(anchorText, imageBytes, maxWidthInches, effects, altText, alignment, insertBefore: true, firstMatchOnly);

    /// <summary>
    /// Inserts an inline image from disk immediately before paragraph(s) containing <paramref name="anchorText"/>.
    /// </summary>
    public WordTemplateEditor InsertImageBefore(
        string anchorText,
        string imagePath,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool firstMatchOnly = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return InsertImageBefore(anchorText, File.ReadAllBytes(imagePath), maxWidthInches, effects, altText, alignment, firstMatchOnly);
    }

    /// <summary>
    /// Inserts an inline image paragraph immediately after paragraph(s) containing <paramref name="anchorText"/>.
    /// </summary>
    /// <param name="anchorText">Text substring used to locate target paragraph(s).</param>
    /// <param name="imageBytes">Raw encoded image bytes.</param>
    /// <param name="maxWidthInches">Maximum width in inches while preserving aspect ratio.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    /// <param name="altText">Optional accessibility alternative text.</param>
    /// <param name="alignment">Horizontal paragraph alignment.</param>
    /// <param name="firstMatchOnly">When <see langword="true"/>, inserts after only the first matching paragraph; otherwise after every match.</param>
    public WordTemplateEditor InsertImageAfter(
        string anchorText,
        byte[] imageBytes,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool firstMatchOnly = true) =>
        InsertImageRelativeToAnchor(anchorText, imageBytes, maxWidthInches, effects, altText, alignment, insertBefore: false, firstMatchOnly);

    /// <summary>
    /// Inserts an inline image from disk immediately after paragraph(s) containing <paramref name="anchorText"/>.
    /// </summary>
    public WordTemplateEditor InsertImageAfter(
        string anchorText,
        string imagePath,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool firstMatchOnly = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return InsertImageAfter(anchorText, File.ReadAllBytes(imagePath), maxWidthInches, effects, altText, alignment, firstMatchOnly);
    }

    /// <summary>
    /// Inserts an inline image paragraph relative to the 0-based body paragraph at <paramref name="paragraphIndex0Based"/>.
    /// </summary>
    public WordTemplateEditor InsertImageAtParagraph(
        int paragraphIndex0Based,
        byte[] imageBytes,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool insertBefore = false)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ValidatePositiveFiniteImageDimension(maxWidthInches, nameof(maxWidthInches));

        List<XElement> paragraphs = GetBodyElement().Elements(W + "p").ToList();
        if ((uint)paragraphIndex0Based >= (uint)paragraphs.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(paragraphIndex0Based),
                $"Paragraph index {paragraphIndex0Based} is out of range (paragraph count: {paragraphs.Count}).");
        }

        var options = BuildWordImageBuilder(maxWidthInches, effects, altText, alignment);
        (string imgRid, string? svgRid, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
            RegisterMainBodyImage(imageBytes, options.Effects);

        XElement imgParagraph = BuildImageParagraphElement(imgRid, svgRid, info, options, eff, rasterProcessed);
        if (insertBefore)
        {
            paragraphs[paragraphIndex0Based].AddBeforeSelf(imgParagraph);
        }
        else
        {
            paragraphs[paragraphIndex0Based].AddAfterSelf(imgParagraph);
        }

        return this;
    }

    /// <summary>
    /// Inserts an inline image from disk relative to the 0-based body paragraph at <paramref name="paragraphIndex0Based"/>.
    /// </summary>
    public WordTemplateEditor InsertImageAtParagraph(
        int paragraphIndex0Based,
        string imagePath,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center,
        bool insertBefore = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return InsertImageAtParagraph(paragraphIndex0Based, File.ReadAllBytes(imagePath), maxWidthInches, effects, altText, alignment, insertBefore);
    }

    /// <summary>
    /// Inserts an inline image paragraph at the very beginning of the Word document body.
    /// </summary>
    public WordTemplateEditor InsertImageAtStart(
        byte[] imageBytes,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ValidatePositiveFiniteImageDimension(maxWidthInches, nameof(maxWidthInches));

        var options = BuildWordImageBuilder(maxWidthInches, effects, altText, alignment);
        (string imgRid, string? svgRid, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
            RegisterMainBodyImage(imageBytes, options.Effects);

        XElement imgParagraph = BuildImageParagraphElement(imgRid, svgRid, info, options, eff, rasterProcessed);
        XElement body = GetBodyElement();
        XElement? firstChild = body.Elements().FirstOrDefault();
        if (firstChild is not null)
        {
            firstChild.AddBeforeSelf(imgParagraph);
        }
        else
        {
            body.Add(imgParagraph);
        }

        return this;
    }

    /// <summary>
    /// Inserts an inline image from disk at the very beginning of the Word document body.
    /// </summary>
    public WordTemplateEditor InsertImageAtStart(
        string imagePath,
        double maxWidthInches = 5.5,
        DocumentImageEffectOptions? effects = null,
        string? altText = null,
        TextAlignment alignment = TextAlignment.Center)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return InsertImageAtStart(File.ReadAllBytes(imagePath), maxWidthInches, effects, altText, alignment);
    }

    private WordTemplateEditor InsertImageRelativeToAnchor(
        string anchorText,
        byte[] imageBytes,
        double maxWidthInches,
        DocumentImageEffectOptions? effects,
        string? altText,
        TextAlignment alignment,
        bool insertBefore,
        bool firstMatchOnly)
    {
        ArgumentException.ThrowIfNullOrEmpty(anchorText);
        ArgumentNullException.ThrowIfNull(imageBytes);
        ValidatePositiveFiniteImageDimension(maxWidthInches, nameof(maxWidthInches));

        List<XElement> matches = GetBodyElement().Descendants(W + "p")
            .Where(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)).Contains(anchorText, StringComparison.Ordinal))
            .ToList();

        if (matches.Count == 0)
        {
            throw new InvalidOperationException($"No paragraph containing '{anchorText}' was found.");
        }

        if (firstMatchOnly && matches.Count > 1)
        {
            matches = [matches[0]];
        }

        var options = BuildWordImageBuilder(maxWidthInches, effects, altText, alignment);
        (string imgRid, string? svgRid, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
            RegisterMainBodyImage(imageBytes, options.Effects);

        foreach (XElement targetP in matches)
        {
            XElement imgParagraph = BuildImageParagraphElement(imgRid, svgRid, info, options, eff, rasterProcessed);
            if (insertBefore)
            {
                targetP.AddBeforeSelf(imgParagraph);
            }
            else
            {
                targetP.AddAfterSelf(imgParagraph);
            }
        }

        return this;
    }

    private WordTemplateEditor AppendImageInternal(byte[] bytes, WordImageBuilder options)
    {
        (string imgRid, string? svgRid, OoxmlImageInfo info, DocumentImageEffectOptions? eff, bool rasterProcessed) =
            RegisterMainBodyImage(bytes, options.Effects);

        InsertBeforeTrailingSectPr(BuildImageParagraphElement(imgRid, svgRid, info, options, eff, rasterProcessed));

        if (!string.IsNullOrWhiteSpace(options.CaptionText))
        {
            WordDocumentBuilder snapshot = CreatePageSetupSnapshot();
            var cap = new WordParagraphBuilder().Align(options.Alignment).SpacingBeforePt(2).SpacingAfterPt(8);
            cap.AddRun(options.CaptionText!, r => r.Italic().FontSize(9.0).Color(DocumentFluentPalette.TextSecondary));
            InsertBeforeTrailingSectPr(WordXmlWriter.BuildParagraphElement(cap, snapshot));
        }

        return this;
    }

    private (string ImgRid, string? SvgRid, OoxmlImageInfo Info, DocumentImageEffectOptions? EffectiveEffects, bool RasterProcessed)
        RegisterMainBodyImage(byte[] rawBytes, DocumentImageEffectOptions? effects)
    {
        byte[] finalBytes = rawBytes;
        DocumentImageEffectOptions? eff = effects is { HasAnyEffect: true } ? effects.ResolveEffective() : null;
        bool rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(rawBytes, eff);
        if (rasterProcessed)
        {
            finalBytes = DocumentImageEffectProcessor.Apply(rawBytes, eff);
        }

        OoxmlImageInfo info = OoxmlImageHelper.Inspect(finalBytes);
        string imgRid;
        string? svgRid = null;
        if (info.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(finalBytes, info.WidthPx, info.HeightPx);
            int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            _package.BinaryParts[$"word/media/image{pngNum.ToString(CultureInfo.InvariantCulture)}.png"] = pngFallback;
            _package.EnsureDefaultContentType("png", "image/png");
            imgRid = _package.AddRelationship(MainPartPath, RelImage, $"media/image{pngNum.ToString(CultureInfo.InvariantCulture)}.png");

            int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            _package.BinaryParts[$"word/media/image{svgNum.ToString(CultureInfo.InvariantCulture)}.svg"] = finalBytes;
            _package.EnsureDefaultContentType("svg", "image/svg+xml");
            svgRid = _package.AddRelationship(MainPartPath, RelImage, $"media/image{svgNum.ToString(CultureInfo.InvariantCulture)}.svg");
        }
        else
        {
            int imgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "word/media/");
            string imgNumStr = imgNum.ToString(CultureInfo.InvariantCulture);
            _package.BinaryParts[$"word/media/image{imgNumStr}.{info.Extension}"] = finalBytes;
            _package.EnsureDefaultContentType(info.Extension, info.ContentType);
            imgRid = _package.AddRelationship(MainPartPath, RelImage, $"media/image{imgNumStr}.{info.Extension}");
        }

        EnsureDocumentRootNamespaces();
        return (imgRid, svgRid, info, eff, rasterProcessed);
    }

    private XElement BuildImageParagraphElement(
        string imgRid,
        string? svgRid,
        OoxmlImageInfo info,
        WordImageBuilder options,
        DocumentImageEffectOptions? eff,
        bool rasterProcessed)
    {
        WordDocumentBuilder snapshot = CreatePageSetupSnapshot();
        long maxContentCx = snapshot.PageSetup.ContentWidthEmu;
        double aspect = (double)info.HeightPx / Math.Max(1, info.WidthPx);
        long cx;
        long cy;

        if (options.WidthInchesValue.HasValue && options.HeightInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
        }
        else if (options.WidthInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = (long)Math.Round(cx * aspect);
        }
        else if (options.HeightInchesValue.HasValue)
        {
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
            cx = (long)Math.Round(cy / aspect);
        }
        else
        {
            long capCx = options.MaxWidthInchesValue.HasValue
                ? Math.Min(maxContentCx, OoxmlUnits.InchesToEmu(options.MaxWidthInchesValue.Value))
                : maxContentCx;
            cx = Math.Min(OoxmlUnits.PixelsToEmu(info.WidthPx), capCx);
            cy = (long)Math.Round(cx * aspect);
        }

        string cxStr = Math.Max(91440L, cx).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, cy).ToString(CultureInfo.InvariantCulture);
        string idStr = GetNextDocPrId().ToString(CultureInfo.InvariantCulture);
        string alt = OoxmlXmlSecurity.StripInvalidXmlChars(options.AltTextValue ?? $"Image {idStr}");
        string jc = options.Alignment switch
        {
            TextAlignment.Left => "left",
            TextAlignment.Right => "right",
            _ => "center"
        };

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", imgRid));
        var spPr = new XElement(Pic + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr))),
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, eff, rasterProcessed);
        DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}"), new XAttribute("descr", alt)),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName), new XAttribute("noChangeAspect", "1"))),
                new XElement(A + "graphic",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData",
                        new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                        new XElement(Pic + "pic",
                            new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                            new XElement(Pic + "nvPicPr",
                                new XElement(Pic + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}")),
                                new XElement(Pic + "cNvPicPr")),
                            new XElement(Pic + "blipFill",
                                blip,
                                new XElement(A + "stretch", new XElement(A + "fillRect"))),
                            spPr)))));

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", drawing));
    }

    private static void ValidatePositiveFiniteImageDimension(double value, string paramName)
    {
        if (!double.IsFinite(value) || !(value > 0.0))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Max width must be a positive finite number.");
        }
    }

    private static WordImageBuilder BuildWordImageBuilder(
        double maxWidthInches,
        DocumentImageEffectOptions? effects,
        string? altText,
        TextAlignment alignment)
    {
        var b = new WordImageBuilder().MaxWidthInches(maxWidthInches).Align(alignment);
        if (effects is not null)
        {
            b.WithEffects(effects);
        }

        if (!string.IsNullOrWhiteSpace(altText))
        {
            b.AltText(altText);
        }

        return b;
    }
}
