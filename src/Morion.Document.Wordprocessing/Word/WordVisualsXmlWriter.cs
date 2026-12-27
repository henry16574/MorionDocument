using System;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static class WordVisualsXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";

    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    public static bool NeedsHeaderPart(WordDocumentBuilder doc) =>
        doc.HeaderParagraph is not null
        || doc.WatermarkOptions is not null
        || doc.BackgroundOptions?.ImageBytes is not null;

    public static void AppendDocumentBackground(XElement documentRoot, WordDocumentBuilder doc)
    {
        if (!string.IsNullOrEmpty(doc.BackgroundOptions?.ColorHex))
        {
            documentRoot.Add(new XElement(W + "background",
                new XAttribute(W + "color", doc.BackgroundOptions.ColorHex)));
        }
    }

    public static XDocument BuildHeaderXml(
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        ref int imageIndex) =>
        BuildHeaderXml(doc, ctx, doc.HeaderParagraph, "word/header1.xml", doc.PageSetup, ref imageIndex);

    public static XDocument BuildHeaderXml(
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        WordParagraphBuilder? headerParagraph,
        string targetPartPath,
        WordPageSetup pageSetup,
        ref int imageIndex)
    {
        bool hasImageVisual = doc.BackgroundOptions?.ImageBytes is not null
            || doc.WatermarkOptions?.ImageBytes is not null;
        bool hasTextWatermark = doc.WatermarkOptions is not null
            && doc.WatermarkOptions.ImageBytes is null
            && !string.IsNullOrWhiteSpace(doc.WatermarkOptions.Text);

        var root = new XElement(W + "hdr",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));

        if (hasImageVisual)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "wp", Wp.NamespaceName));
        }

        if (hasTextWatermark)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "v", V.NamespaceName));
            root.Add(new XAttribute(XNamespace.Xmlns + "o", O.NamespaceName));
        }

        if (doc.BackgroundOptions?.ImageBytes is { } bgBytes && doc.BackgroundOptions.ImageInfo is { } bgInfo)
        {
            (string bgRid, string? bgSvgRid) = RegisterHeaderImage(ctx, targetPartPath, bgBytes, bgInfo, ref imageIndex);
            long pageCx = Math.Max(91440L, (long)pageSetup.EffectiveWidthTwips * 635L);
            long pageCy = Math.Max(91440L, (long)pageSetup.EffectiveHeightTwips * 635L);
            root.Add(BuildBehindDocImageParagraph(
                bgRid,
                bgSvgRid,
                ctx.DocPrId++,
                "Background Image",
                pageCx,
                pageCy,
                doc.BackgroundOptions.Opacity,
                rotationDegrees: 0.0,
                relativeHeight: 251658240L));
        }

        if (doc.WatermarkOptions is { } wm)
        {
            if (wm.ImageBytes is { } wmBytes && wm.ImageInfo is { } wmInfo)
            {
                (string wmRid, string? wmSvgRid) = RegisterHeaderImage(ctx, targetPartPath, wmBytes, wmInfo, ref imageIndex);
                (long wmCx, long wmCy) = ComputeWatermarkImageExtent(pageSetup, wmInfo, wm.ScalePercent);
                root.Add(BuildBehindDocImageParagraph(
                    wmRid,
                    wmSvgRid,
                    ctx.DocPrId++,
                    "Watermark Image",
                    wmCx,
                    wmCy,
                    wm.OpacityValue,
                    wm.RotationDegrees,
                    relativeHeight: 251659264L));
            }
            else if (!string.IsNullOrWhiteSpace(wm.Text))
            {
                root.Add(BuildVmlTextWatermarkParagraph(wm));
            }
        }

        if (headerParagraph is not null)
        {
            string prevPart = ctx.CurrentPartPath;
            ctx.CurrentPartPath = targetPartPath;
            try
            {
                root.Add(WordXmlWriter.BuildParagraphElement(headerParagraph, doc, ctx: ctx));
            }
            finally
            {
                ctx.CurrentPartPath = prevPart;
            }
        }

        if (!root.HasElements)
        {
            root.Add(new XElement(W + "p"));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static (string RasterRid, string? SvgRid) RegisterHeaderImage(
        WordBuildContext ctx,
        string targetPartPath,
        byte[] bytes,
        OoxmlImageInfo info,
        ref int imageIndex)
    {
        if (info.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = Media.OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(bytes, info.WidthPx, info.HeightPx);
            imageIndex++;
            string pngPath = $"word/media/image{imageIndex}.png";
            ctx.Package.AddBinaryPart(pngPath, pngFallback, "png", "image/png");
            string pngRid = ctx.Package.AddRelationship(targetPartPath, RelImage, $"media/image{imageIndex}.png");

            imageIndex++;
            string svgPath = $"word/media/image{imageIndex}.svg";
            ctx.Package.AddBinaryPart(svgPath, bytes, "svg", "image/svg+xml");
            string svgRid = ctx.Package.AddRelationship(targetPartPath, RelImage, $"media/image{imageIndex}.svg");
            return (pngRid, svgRid);
        }

        imageIndex++;
        string mediaPath = $"word/media/image{imageIndex}.{info.Extension}";
        ctx.Package.AddBinaryPart(mediaPath, bytes, info.Extension, info.ContentType);
        string rid = ctx.Package.AddRelationship(targetPartPath, RelImage, $"media/image{imageIndex}.{info.Extension}");
        return (rid, null);
    }

    private static (long Cx, long Cy) ComputeWatermarkImageExtent(
        WordPageSetup pageSetup,
        OoxmlImageInfo info,
        double scalePercent)
    {
        double scale = scalePercent / 100.0;
        long cx = (long)Math.Round(OoxmlUnits.PixelsToEmu(info.WidthPx) * scale);
        long cy = (long)Math.Round(OoxmlUnits.PixelsToEmu(info.HeightPx) * scale);

        long maxW = pageSetup.ContentWidthEmu;
        long maxH = Math.Max(
            91440L,
            (long)(pageSetup.EffectiveHeightTwips - pageSetup.MarginTopTwips - pageSetup.MarginBottomTwips) * 635L);

        if (cx > maxW || cy > maxH)
        {
            double fitRatio = Math.Min((double)maxW / cx, (double)maxH / cy);
            cx = (long)Math.Round(cx * fitRatio);
            cy = (long)Math.Round(cy * fitRatio);
        }

        return (Math.Max(91440L, cx), Math.Max(91440L, cy));
    }

    private static XElement BuildBehindDocImageParagraph(
        string imgRid,
        string? svgRid,
        uint docPrId,
        string name,
        long cx,
        long cy,
        double opacity,
        double rotationDegrees,
        long relativeHeight)
    {
        string cxStr = cx.ToString(CultureInfo.InvariantCulture);
        string cyStr = cy.ToString(CultureInfo.InvariantCulture);
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", imgRid));
        if (opacity < 0.9999)
        {
            int amt = Math.Clamp((int)Math.Round(opacity * 100000.0), 1000, 100000);
            blip.Add(new XElement(A + "alphaModFix", new XAttribute("amt", amt.ToString(CultureInfo.InvariantCulture))));
        }
        Media.DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);

        var xfrm = new XElement(A + "xfrm");
        if (Math.Abs(rotationDegrees) > 0.001)
        {
            int rot = (int)Math.Round(rotationDegrees * 60000.0);
            xfrm.Add(new XAttribute("rot", rot.ToString(CultureInfo.InvariantCulture)));
        }

        xfrm.Add(
            new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
            new XElement(A + "ext", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)));

        var anchor = new XElement(Wp + "anchor",
            new XAttribute("distT", "0"),
            new XAttribute("distB", "0"),
            new XAttribute("distL", "0"),
            new XAttribute("distR", "0"),
            new XAttribute("simplePos", "0"),
            new XAttribute("relativeHeight", relativeHeight.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("behindDoc", "1"),
            new XAttribute("locked", "0"),
            new XAttribute("layoutInCell", "1"),
            new XAttribute("allowOverlap", "1"),
            new XElement(Wp + "simplePos", new XAttribute("x", "0"), new XAttribute("y", "0")),
            new XElement(Wp + "positionH",
                new XAttribute("relativeFrom", "page"),
                new XElement(Wp + "align", "center")),
            new XElement(Wp + "positionV",
                new XAttribute("relativeFrom", "page"),
                new XElement(Wp + "align", "center")),
            new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
            new XElement(Wp + "effectExtent",
                new XAttribute("l", "0"),
                new XAttribute("t", "0"),
                new XAttribute("r", "0"),
                new XAttribute("b", "0")),
            new XElement(Wp + "wrapNone"),
            new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", name)),
            new XElement(Wp + "cNvGraphicFramePr",
                new XElement(A + "graphicFrameLocks",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XAttribute("noChangeAspect", "1"))),
            new XElement(A + "graphic",
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                new XElement(A + "graphicData",
                    new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                    new XElement(Pic + "pic",
                        new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                        new XElement(Pic + "nvPicPr",
                            new XElement(Pic + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", name)),
                            new XElement(Pic + "cNvPicPr")),
                        new XElement(Pic + "blipFill",
                            blip,
                            new XElement(A + "stretch", new XElement(A + "fillRect"))),
                        new XElement(Pic + "spPr",
                            xfrm,
                            new XElement(A + "prstGeom",
                                new XAttribute("prst", "rect"),
                                new XElement(A + "avLst")))))));

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "after", "0"))),
            new XElement(W + "r", new XElement(W + "drawing", anchor)));
    }

    private static XElement BuildVmlTextWatermarkParagraph(DocumentWatermarkOptions wm)
    {
        double scale = (wm.FontSizePt / 54.0) * (wm.ScalePercent / 100.0);
        double widthPt = Math.Clamp(468.0 * scale, 72.0, 900.0);
        double heightPt = Math.Clamp(117.0 * scale, 24.0, 450.0);
        double normRot = ((wm.RotationDegrees % 360.0) + 360.0) % 360.0;

        string widthStr = widthPt.ToString("0.##", CultureInfo.InvariantCulture);
        string heightStr = heightPt.ToString("0.##", CultureInfo.InvariantCulture);
        string rotStr = normRot.ToString("0.##", CultureInfo.InvariantCulture);
        string opacityStr = wm.OpacityValue.ToString("0.##", CultureInfo.InvariantCulture);
        string fontSizeStr = wm.FontSizePt.ToString("0.##", CultureInfo.InvariantCulture);
        string safeFont = OoxmlXmlSecurity.StripInvalidXmlChars(wm.FontName).Replace("\"", string.Empty, StringComparison.Ordinal);
        string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(wm.Text);

        string shapeStyle = string.Format(
            CultureInfo.InvariantCulture,
            "position:absolute;margin-left:0;margin-top:0;width:{0}pt;height:{1}pt;rotation:{2};z-index:-251657216;mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin",
            widthStr,
            heightStr,
            rotStr);

        var shapetype = new XElement(V + "shapetype",
            new XAttribute("id", "_x0000_t136"),
            new XAttribute("coordsize", "21600,21600"),
            new XAttribute(O + "spt", "136"),
            new XAttribute("adj", "10800"),
            new XAttribute("path", "m@7,l@8,m@5,21600l@6,21600e"),
            new XElement(V + "formulas",
                new XElement(V + "f", new XAttribute("eqn", "sum #0 0 10800")),
                new XElement(V + "f", new XAttribute("eqn", "prod #0 2 1")),
                new XElement(V + "f", new XAttribute("eqn", "sum 21600 0 @1")),
                new XElement(V + "f", new XAttribute("eqn", "sum 0 0 @2")),
                new XElement(V + "f", new XAttribute("eqn", "sum 21600 0 @3")),
                new XElement(V + "f", new XAttribute("eqn", "if @0 @3 0")),
                new XElement(V + "f", new XAttribute("eqn", "if @0 21600 @1")),
                new XElement(V + "f", new XAttribute("eqn", "if @0 0 @2")),
                new XElement(V + "f", new XAttribute("eqn", "if @0 @4 21600")),
                new XElement(V + "f", new XAttribute("eqn", "mid @5 @6")),
                new XElement(V + "f", new XAttribute("eqn", "mid @8 @5")),
                new XElement(V + "f", new XAttribute("eqn", "mid @7 @8")),
                new XElement(V + "f", new XAttribute("eqn", "mid @6 @7")),
                new XElement(V + "f", new XAttribute("eqn", "sum @6 0 @5"))),
            new XElement(V + "path",
                new XAttribute("textpathok", "t"),
                new XAttribute(O + "connecttype", "custom"),
                new XAttribute(O + "connectlocs", "@9,0;@10,10800;@11,21600;@12,10800"),
                new XAttribute(O + "connectangles", "270,180,90,0")),
            new XElement(V + "textpath",
                new XAttribute("on", "t"),
                new XAttribute("fitshape", "t")),
            new XElement(V + "handles",
                new XElement(V + "h",
                    new XAttribute("position", "#0,bottomRight"),
                    new XAttribute("xrange", "6629,14971"))),
            new XElement(O + "lock",
                new XAttribute(V + "ext", "edit"),
                new XAttribute("text", "t"),
                new XAttribute("shapetype", "t")));

        var shape = new XElement(V + "shape",
            new XAttribute("id", "PowerPlusWaterMarkObject1"),
            new XAttribute("type", "#_x0000_t136"),
            new XAttribute("style", shapeStyle),
            new XAttribute(O + "allowincell", "f"),
            new XAttribute("fillcolor", "#" + wm.ColorHex),
            new XAttribute("stroked", "f"),
            new XElement(V + "fill", new XAttribute("opacity", opacityStr)),
            new XElement(V + "textpath",
                new XAttribute("style", $"font-family:\"{safeFont}\";font-size:{fontSizeStr}pt"),
                new XAttribute("string", safeText)));

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "after", "0"))),
            new XElement(W + "r",
                new XElement(W + "pict", shapetype, shape)));
    }
}
