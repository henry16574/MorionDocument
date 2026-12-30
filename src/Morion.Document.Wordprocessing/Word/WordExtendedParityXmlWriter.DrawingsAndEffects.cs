using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Word;

internal static partial class WordExtendedParityXmlWriter
{
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";

    public static bool DocumentNeedsExtendedNamespaces(WordDocumentBuilder doc)
    {
        if (WordOoxmlParityXmlWriter.DocumentUsesWord2010PlusExtensions(doc))
        {
            return true;
        }

        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            WordBlock block = blocks[i];
            if (block is WordDrawingShapeBlock or WordDrawingShapeGroupBlock)
            {
                return true;
            }

            if (block is WordParagraphBlock pb && ParagraphHasTextEffects(pb.Paragraph))
            {
                return true;
            }

            if (block is WordTableBlock tb && TableHasTextEffects(tb.Table))
            {
                return true;
            }
        }

        return false;
    }

    public static XElement BuildFloatingOrCroppedImageParagraph(
        OoxmlImageInfo info,
        WordImageBuilder options,
        string imgRid,
        uint docPrId,
        WordDocumentBuilder doc,
        DocumentImageEffectOptions? eff,
        bool rasterProcessed,
        string? svgRid = null)
    {
        long maxContentCx = doc.PageSetup.ContentWidthEmu;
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
            long naturalCx = OoxmlUnits.PixelsToEmu(info.WidthPx);
            long capCx = options.MaxWidthInchesValue.HasValue
                ? Math.Min(maxContentCx, OoxmlUnits.InchesToEmu(options.MaxWidthInchesValue.Value))
                : maxContentCx;
            cx = Math.Min(naturalCx, capCx);
            cy = (long)Math.Round(cx * aspect);
        }

        cx = Math.Max(91440L, cx);
        cy = Math.Max(91440L, cy);
        string cxStr = cx.ToString(CultureInfo.InvariantCulture);
        string cyStr = cy.ToString(CultureInfo.InvariantCulture);
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);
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

        var blipFill = new XElement(Pic + "blipFill", blip);
        if (options.CropValue is { HasCrop: true } crop)
        {
            var srcRect = new XElement(A + "srcRect");
            if (crop.LeftPercent > 0) srcRect.Add(new XAttribute("l", PercentToPerThousand(crop.LeftPercent)));
            if (crop.TopPercent > 0) srcRect.Add(new XAttribute("t", PercentToPerThousand(crop.TopPercent)));
            if (crop.RightPercent > 0) srcRect.Add(new XAttribute("r", PercentToPerThousand(crop.RightPercent)));
            if (crop.BottomPercent > 0) srcRect.Add(new XAttribute("b", PercentToPerThousand(crop.BottomPercent)));
            blipFill.Add(srcRect);
        }

        blipFill.Add(new XElement(A + "stretch", new XElement(A + "fillRect")));

        var graphic = new XElement(A + "graphic",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XElement(A + "graphicData",
                new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                new XElement(Pic + "pic",
                    new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                    new XElement(Pic + "nvPicPr",
                        new XElement(Pic + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}")),
                        new XElement(Pic + "cNvPicPr")),
                    blipFill,
                    spPr)));

        var cNvGraphicFramePr = new XElement(Wp + "cNvGraphicFramePr",
            new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName), new XAttribute("noChangeAspect", "1")));
        var docPr = new XElement(Wp + "docPr",
            new XAttribute("id", idStr),
            new XAttribute("name", $"Picture {idStr}"),
            new XAttribute("descr", alt));

        XElement container = options.FloatingLayoutValue is { WrapStyle: not WordImageWrapStyle.Inline } layout
            ? BuildAnchorContainer(layout, cx, cy, docPr, cNvGraphicFramePr, graphic, docPrId)
            : BuildInlineContainer(cx, cy, docPr, cNvGraphicFramePr, graphic);

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", new XElement(W + "drawing", container)));
    }

    public static XElement BuildDrawingShapeParagraph(
        WordDrawingShapeDefinition shape,
        WordDocumentBuilder doc,
        WordBuildContext ctx)
    {
        uint id = ctx.DocPrId++;
        long cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(shape.WidthInches));
        long cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(shape.HeightInches));
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(shape.Name) ? $"Shape {id}" : shape.Name);

        XElement wsp = BuildWspElement(shape, cx, cy, doc, ctx, includeCNvPr: false, childId: id);
        var graphic = new XElement(A + "graphic",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XElement(A + "graphicData",
                new XAttribute("uri", Wps.NamespaceName),
                wsp));

        var docPr = new XElement(Wp + "docPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name));
        var cNvFrame = new XElement(Wp + "cNvGraphicFramePr");
        XElement container = shape.FloatingLayout is { WrapStyle: not WordImageWrapStyle.Inline } layout
            ? BuildAnchorContainer(layout, cx, cy, docPr, cNvFrame, graphic, id)
            : BuildInlineContainer(cx, cy, docPr, cNvFrame, graphic);

        XElement fallback = BuildShapeVmlFallback(shape, doc);
        return WrapInAlternateContentParagraph("wps", container, fallback);
    }

    public static XElement BuildDrawingShapeGroupParagraph(
        WordDrawingShapeGroupDefinition group,
        WordDocumentBuilder doc,
        WordBuildContext ctx)
    {
        uint groupId = ctx.DocPrId++;
        long cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(group.WidthInches));
        long cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(group.HeightInches));
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(group.Name) ? $"ShapeGroup {groupId}" : group.Name);

        var wgp = new XElement(Wpg + "wgp",
            new XAttribute(XNamespace.Xmlns + "wpg", Wpg.NamespaceName),
            new XElement(Wpg + "cNvGrpSpPr"),
            new XElement(Wpg + "grpSpPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "chOff", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(A + "chExt", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))))));

        var combinedText = new StringBuilder();
        for (int i = 0; i < group.Shapes.Count; i++)
        {
            WordDrawingShapeDefinition child = group.Shapes[i];
            uint childId = ctx.DocPrId++;
            long childCx = Math.Max(91440L, OoxmlUnits.InchesToEmu(child.WidthInches));
            long childCy = Math.Max(91440L, OoxmlUnits.InchesToEmu(child.HeightInches));
            wgp.Add(BuildWspElement(child, childCx, childCy, doc, ctx, includeCNvPr: true, childId: childId));

            if (!string.IsNullOrWhiteSpace(child.Text))
            {
                if (combinedText.Length > 0) combinedText.Append(' ');
                combinedText.Append(child.Text);
            }
        }

        var graphic = new XElement(A + "graphic",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XElement(A + "graphicData",
                new XAttribute("uri", Wpg.NamespaceName),
                wgp));

        var docPr = new XElement(Wp + "docPr", new XAttribute("id", groupId.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name));
        var cNvFrame = new XElement(Wp + "cNvGraphicFramePr");
        XElement container = group.FloatingLayout is { WrapStyle: not WordImageWrapStyle.Inline } layout
            ? BuildAnchorContainer(layout, cx, cy, docPr, cNvFrame, graphic, groupId)
            : BuildInlineContainer(cx, cy, docPr, cNvFrame, graphic);

        string wPt = (group.WidthInches * 72.0).ToString("0.##", CultureInfo.InvariantCulture);
        string hPt = (group.HeightInches * 72.0).ToString("0.##", CultureInfo.InvariantCulture);
        var fallback = new XElement(W + "pict",
            new XElement(V + "rect",
                new XAttribute(XNamespace.Xmlns + "v", V.NamespaceName),
                new XAttribute("style", $"width:{wPt}pt;height:{hPt}pt"),
                new XElement(V + "textbox",
                    new XElement(W + "txbxContent",
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", OoxmlXmlSecurity.StripInvalidXmlChars(combinedText.ToString()))))))));

        return WrapInAlternateContentParagraph("wpg", container, fallback);
    }

    public static void AppendRunTextEffects(XElement rPr, WordRunTextEffects? effects)
    {
        if (effects is not { HasAny: true })
        {
            return;
        }

        if (effects.Glow is { } glow)
        {
            long radEmu = Math.Max(0L, OoxmlUnits.PointsToEmu(glow.RadiusPt));
            int alpha = PercentToPerThousand(glow.AlphaPercent);
            rPr.Add(new XElement(W14 + "glow",
                new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                new XAttribute(W14 + "rad", radEmu.ToString(CultureInfo.InvariantCulture)),
                new XElement(W14 + "srgbClr",
                    new XAttribute(W14 + "val", DocumentColor.NormalizeHex(glow.ColorHex)),
                    new XElement(W14 + "alpha", new XAttribute(W14 + "val", alpha.ToString(CultureInfo.InvariantCulture))))));
        }

        if (effects.Shadow is { } shadow)
        {
            long blurEmu = Math.Max(0L, OoxmlUnits.PointsToEmu(shadow.BlurRadiusPt));
            long distEmu = Math.Max(0L, OoxmlUnits.PointsToEmu(shadow.DistancePt));
            int dir = (int)Math.Round(((shadow.DirectionDegrees % 360.0) + 360.0) % 360.0 * 60000.0);
            int alpha = PercentToPerThousand(shadow.AlphaPercent);
            rPr.Add(new XElement(W14 + "shadow",
                new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                new XAttribute(W14 + "blurRad", blurEmu.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "dist", distEmu.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "dir", dir.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "sx", "100000"),
                new XAttribute(W14 + "sy", "100000"),
                new XAttribute(W14 + "kx", "0"),
                new XAttribute(W14 + "ky", "0"),
                new XAttribute(W14 + "algn", "tl"),
                new XElement(W14 + "srgbClr",
                    new XAttribute(W14 + "val", DocumentColor.NormalizeHex(shadow.ColorHex)),
                    new XElement(W14 + "alpha", new XAttribute(W14 + "val", alpha.ToString(CultureInfo.InvariantCulture))))));
        }

        if (effects.Reflection is { } refl)
        {
            long blurEmu = Math.Max(0L, OoxmlUnits.PointsToEmu(refl.BlurRadiusPt));
            long distEmu = Math.Max(0L, OoxmlUnits.PointsToEmu(refl.DistancePt));
            rPr.Add(new XElement(W14 + "reflection",
                new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                new XAttribute(W14 + "blurRad", blurEmu.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "stA", PercentToPerThousand(refl.StartAlphaPercent).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "stPos", "0"),
                new XAttribute(W14 + "endA", PercentToPerThousand(refl.EndAlphaPercent).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "endPos", PercentToPerThousand(refl.EndPositionPercent).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "dist", distEmu.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W14 + "dir", "5400000"),
                new XAttribute(W14 + "fadeDir", "5400000"),
                new XAttribute(W14 + "sx", "100000"),
                new XAttribute(W14 + "sy", "-100000"),
                new XAttribute(W14 + "kx", "0"),
                new XAttribute(W14 + "ky", "0"),
                new XAttribute(W14 + "algn", "bl")));
        }
    }

    public static void WriteRunTextEffectsUtf8(ref PooledUtf8XmlWriter w, WordRunTextEffects? effects)
    {
        if (effects is not { HasAny: true })
        {
            return;
        }

        if (effects.Glow is { } glow)
        {
            w.WriteRaw("<w14:glow w14:rad=\""u8);
            w.WriteLong(Math.Max(0L, OoxmlUnits.PointsToEmu(glow.RadiusPt)));
            w.WriteRaw("\"><w14:srgbClr w14:val=\""u8);
            w.WriteXmlAttrSanitized(DocumentColor.NormalizeHex(glow.ColorHex));
            w.WriteRaw("\"><w14:alpha w14:val=\""u8);
            w.WriteInt(PercentToPerThousand(glow.AlphaPercent));
            w.WriteRaw("\"/></w14:srgbClr></w14:glow>"u8);
        }

        if (effects.Shadow is { } shadow)
        {
            int dir = (int)Math.Round(((shadow.DirectionDegrees % 360.0) + 360.0) % 360.0 * 60000.0);
            w.WriteRaw("<w14:shadow w14:blurRad=\""u8);
            w.WriteLong(Math.Max(0L, OoxmlUnits.PointsToEmu(shadow.BlurRadiusPt)));
            w.WriteRaw("\" w14:dist=\""u8);
            w.WriteLong(Math.Max(0L, OoxmlUnits.PointsToEmu(shadow.DistancePt)));
            w.WriteRaw("\" w14:dir=\""u8);
            w.WriteInt(dir);
            w.WriteRaw("\" w14:sx=\"100000\" w14:sy=\"100000\" w14:kx=\"0\" w14:ky=\"0\" w14:algn=\"tl\"><w14:srgbClr w14:val=\""u8);
            w.WriteXmlAttrSanitized(DocumentColor.NormalizeHex(shadow.ColorHex));
            w.WriteRaw("\"><w14:alpha w14:val=\""u8);
            w.WriteInt(PercentToPerThousand(shadow.AlphaPercent));
            w.WriteRaw("\"/></w14:srgbClr></w14:shadow>"u8);
        }

        if (effects.Reflection is { } refl)
        {
            w.WriteRaw("<w14:reflection w14:blurRad=\""u8);
            w.WriteLong(Math.Max(0L, OoxmlUnits.PointsToEmu(refl.BlurRadiusPt)));
            w.WriteRaw("\" w14:stA=\""u8);
            w.WriteInt(PercentToPerThousand(refl.StartAlphaPercent));
            w.WriteRaw("\" w14:stPos=\"0\" w14:endA=\""u8);
            w.WriteInt(PercentToPerThousand(refl.EndAlphaPercent));
            w.WriteRaw("\" w14:endPos=\""u8);
            w.WriteInt(PercentToPerThousand(refl.EndPositionPercent));
            w.WriteRaw("\" w14:dist=\""u8);
            w.WriteLong(Math.Max(0L, OoxmlUnits.PointsToEmu(refl.DistancePt)));
            w.WriteRaw("\" w14:dir=\"5400000\" w14:fadeDir=\"5400000\" w14:sx=\"100000\" w14:sy=\"-100000\" w14:kx=\"0\" w14:ky=\"0\" w14:algn=\"bl\"/>"u8);
        }
    }

    private static XElement BuildInlineContainer(long cx, long cy, XElement docPr, XElement cNvFrame, XElement graphic) =>
        new(Wp + "inline",
            new XAttribute("distT", "0"),
            new XAttribute("distB", "0"),
            new XAttribute("distL", "0"),
            new XAttribute("distR", "0"),
            new XElement(Wp + "extent", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))),
            new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
            docPr,
            cNvFrame,
            graphic);

    private static XElement BuildAnchorContainer(
        WordFloatingImageLayout layout,
        long cx,
        long cy,
        XElement docPr,
        XElement cNvFrame,
        XElement graphic,
        uint zIndex)
    {
        string hRel = string.IsNullOrWhiteSpace(layout.HorizontalRelativeFrom) ? "column" : layout.HorizontalRelativeFrom;
        string vRel = string.IsNullOrWhiteSpace(layout.VerticalRelativeFrom) ? "paragraph" : layout.VerticalRelativeFrom;
        const double maxSafeInches = 1_000_000.0;
        long hOff = double.IsFinite(layout.HorizontalOffsetInches)
            ? OoxmlUnits.InchesToEmu(Math.Clamp(layout.HorizontalOffsetInches, -maxSafeInches, maxSafeInches))
            : 0L;
        long vOff = double.IsFinite(layout.VerticalOffsetInches)
            ? OoxmlUnits.InchesToEmu(Math.Clamp(layout.VerticalOffsetInches, -maxSafeInches, maxSafeInches))
            : 0L;
        long distT = double.IsFinite(layout.DistTopInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(layout.DistTopInches, maxSafeInches)))
            : 0L;
        long distB = double.IsFinite(layout.DistBottomInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(layout.DistBottomInches, maxSafeInches)))
            : 0L;
        long distL = double.IsFinite(layout.DistLeftInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(layout.DistLeftInches, maxSafeInches)))
            : 0L;
        long distR = double.IsFinite(layout.DistRightInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(layout.DistRightInches, maxSafeInches)))
            : 0L;
        string behindDoc = layout.WrapStyle == WordImageWrapStyle.BehindText ? "1" : "0";
        uint relHeight = 251658240u + zIndex;

        return new XElement(Wp + "anchor",
            new XAttribute("distT", distT.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("distB", distB.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("distL", distL.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("distR", distR.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("simplePos", "0"),
            new XAttribute("relativeHeight", relHeight.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("behindDoc", behindDoc),
            new XAttribute("locked", "0"),
            new XAttribute("layoutInCell", "1"),
            new XAttribute("allowOverlap", layout.AllowOverlap ? "1" : "0"),
            new XElement(Wp + "simplePos", new XAttribute("x", "0"), new XAttribute("y", "0")),
            new XElement(Wp + "positionH", new XAttribute("relativeFrom", hRel),
                new XElement(Wp + "posOffset", hOff.ToString(CultureInfo.InvariantCulture))),
            new XElement(Wp + "positionV", new XAttribute("relativeFrom", vRel),
                new XElement(Wp + "posOffset", vOff.ToString(CultureInfo.InvariantCulture))),
            new XElement(Wp + "extent", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))),
            new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
            BuildWrapElement(layout.WrapStyle, layout.WrapSide),
            docPr,
            cNvFrame,
            graphic);
    }

    private static XElement BuildWrapElement(WordImageWrapStyle style, WordImageWrapSide side)
    {
        string wrapText = side switch
        {
            WordImageWrapSide.Left => "left",
            WordImageWrapSide.Right => "right",
            WordImageWrapSide.Largest => "largest",
            _ => "bothSides"
        };

        return style switch
        {
            WordImageWrapStyle.Square => new XElement(Wp + "wrapSquare", new XAttribute("wrapText", wrapText)),
            WordImageWrapStyle.Tight => new XElement(Wp + "wrapTight", new XAttribute("wrapText", wrapText), BuildSquareWrapPolygon()),
            WordImageWrapStyle.Through => new XElement(Wp + "wrapThrough", new XAttribute("wrapText", wrapText), BuildSquareWrapPolygon()),
            WordImageWrapStyle.TopAndBottom => new XElement(Wp + "wrapTopAndBottom"),
            _ => new XElement(Wp + "wrapNone")
        };
    }

    private static XElement BuildSquareWrapPolygon() =>
        new(Wp + "wrapPolygon",
            new XAttribute("edited", "0"),
            new XElement(Wp + "start", new XAttribute("x", "0"), new XAttribute("y", "0")),
            new XElement(Wp + "lineTo", new XAttribute("x", "0"), new XAttribute("y", "21600")),
            new XElement(Wp + "lineTo", new XAttribute("x", "21600"), new XAttribute("y", "21600")),
            new XElement(Wp + "lineTo", new XAttribute("x", "21600"), new XAttribute("y", "0")),
            new XElement(Wp + "lineTo", new XAttribute("x", "0"), new XAttribute("y", "0")));

    private static XElement BuildWspElement(
        WordDrawingShapeDefinition shape,
        long cx,
        long cy,
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        bool includeCNvPr,
        uint childId)
    {
        var wsp = new XElement(Wps + "wsp", new XAttribute(XNamespace.Xmlns + "wps", Wps.NamespaceName));
        if (includeCNvPr)
        {
            string nm = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(shape.Name) ? $"Shape {childId}" : shape.Name);
            wsp.Add(new XElement(Wps + "cNvPr",
                new XAttribute("id", childId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("name", nm)));
        }

        var cNvSpPr = new XElement(Wps + "cNvSpPr");
        if (shape.IsTextBox)
        {
            cNvSpPr.Add(new XAttribute("txBox", "1"));
        }

        wsp.Add(cNvSpPr);

        long offX = includeCNvPr && double.IsFinite(shape.GroupOffsetXInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(shape.GroupOffsetXInches, 1_000_000.0)))
            : 0L;
        long offY = includeCNvPr && double.IsFinite(shape.GroupOffsetYInches)
            ? Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Min(shape.GroupOffsetYInches, 1_000_000.0)))
            : 0L;
        var spPr = new XElement(Wps + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", offX.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", offY.ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "prstGeom", new XAttribute("prst", FormatShapePreset(shape.Preset)), new XElement(A + "avLst")));

        if (!string.IsNullOrWhiteSpace(shape.FillColorHex))
        {
            spPr.Add(new XElement(A + "solidFill",
                new XElement(A + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(shape.FillColorHex)))));
        }

        if (!string.IsNullOrWhiteSpace(shape.BorderColorHex) && double.IsFinite(shape.BorderWidthPt) && shape.BorderWidthPt > 0.0)
        {
            long lnW = Math.Max(6350L, OoxmlUnits.PointsToEmu(Math.Min(shape.BorderWidthPt, 100_000_000.0)));
            spPr.Add(new XElement(A + "ln",
                new XAttribute("w", lnW.ToString(CultureInfo.InvariantCulture)),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(shape.BorderColorHex))))));
        }

        wsp.Add(spPr);

        if (shape.Paragraphs.Count > 0 || !string.IsNullOrEmpty(shape.Text))
        {
            var txbxContent = new XElement(W + "txbxContent");
            if (shape.Paragraphs.Count > 0)
            {
                for (int i = 0; i < shape.Paragraphs.Count; i++)
                {
                    txbxContent.Add(WordXmlWriter.BuildParagraphElement(shape.Paragraphs[i], doc, ctx: ctx));
                }
            }
            else
            {
                txbxContent.Add(new XElement(W + "p",
                    new XElement(W + "r", new XElement(W + "t", OoxmlXmlSecurity.StripInvalidXmlChars(shape.Text!)))));
            }

            wsp.Add(new XElement(Wps + "txbx", txbxContent));
        }

        string anchor = shape.VerticalTextAlignment switch
        {
            VerticalAlignment.Top => "t",
            VerticalAlignment.Bottom => "b",
            _ => "ctr"
        };
        wsp.Add(new XElement(Wps + "bodyPr",
            new XAttribute("rot", "0"),
            new XAttribute("vert", "horz"),
            new XAttribute("wrap", "square"),
            new XAttribute("lIns", "91440"),
            new XAttribute("tIns", "45720"),
            new XAttribute("rIns", "91440"),
            new XAttribute("bIns", "45720"),
            new XAttribute("anchor", anchor)));

        return wsp;
    }

    private static XElement BuildShapeVmlFallback(WordDrawingShapeDefinition shape, WordDocumentBuilder doc)
    {
        string wPt = (shape.WidthInches * 72.0).ToString("0.##", CultureInfo.InvariantCulture);
        string hPt = (shape.HeightInches * 72.0).ToString("0.##", CultureInfo.InvariantCulture);
        string vmlName = shape.Preset switch
        {
            WordDrawingShapePreset.RoundedRectangle => "roundrect",
            WordDrawingShapePreset.Ellipse => "oval",
            _ => "rect"
        };

        var vShape = new XElement(V + vmlName,
            new XAttribute(XNamespace.Xmlns + "v", V.NamespaceName),
            new XAttribute("style", $"width:{wPt}pt;height:{hPt}pt"));
        if (!string.IsNullOrWhiteSpace(shape.FillColorHex))
        {
            vShape.Add(new XAttribute("fillcolor", "#" + DocumentColor.NormalizeHex(shape.FillColorHex)));
        }

        if (!string.IsNullOrWhiteSpace(shape.BorderColorHex))
        {
            vShape.Add(new XAttribute("strokecolor", "#" + DocumentColor.NormalizeHex(shape.BorderColorHex)));
        }

        if (shape.Paragraphs.Count > 0 || !string.IsNullOrEmpty(shape.Text))
        {
            var txbxContent = new XElement(W + "txbxContent");
            if (shape.Paragraphs.Count > 0)
            {
                for (int i = 0; i < shape.Paragraphs.Count; i++)
                {
                    txbxContent.Add(WordXmlWriter.BuildParagraphElement(shape.Paragraphs[i], doc, ctx: null));
                }
            }
            else
            {
                txbxContent.Add(new XElement(W + "p",
                    new XElement(W + "r", new XElement(W + "t", OoxmlXmlSecurity.StripInvalidXmlChars(shape.Text!)))));
            }

            vShape.Add(new XElement(V + "textbox", txbxContent));
        }

        return new XElement(W + "pict", vShape);
    }

    private static XElement WrapInAlternateContentParagraph(string requiresPrefix, XElement drawingContainer, XElement fallbackPict) =>
        new(W + "p",
            new XElement(W + "r",
                new XElement(Mc + "AlternateContent",
                    new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                    new XElement(Mc + "Choice",
                        new XAttribute("Requires", requiresPrefix),
                        new XElement(W + "drawing", drawingContainer)),
                    new XElement(Mc + "Fallback", fallbackPict))));

    private static string FormatShapePreset(WordDrawingShapePreset preset) => preset switch
    {
        WordDrawingShapePreset.RoundedRectangle => "roundRect",
        WordDrawingShapePreset.Ellipse => "ellipse",
        WordDrawingShapePreset.Diamond => "diamond",
        WordDrawingShapePreset.Triangle => "triangle",
        WordDrawingShapePreset.RightArrow => "rightArrow",
        WordDrawingShapePreset.LeftArrow => "leftArrow",
        WordDrawingShapePreset.Callout => "wedgeRoundRectCallout",
        WordDrawingShapePreset.Star5 => "star5",
        WordDrawingShapePreset.Cloud => "cloud",
        _ => "rect"
    };

    private static int PercentToPerThousand(double percent) =>
        (int)Math.Round(Math.Clamp(percent, 0.0, 100.0) * 1000.0);

    private static bool ParagraphHasTextEffects(WordParagraphBuilder p)
    {
        if (p.HasSingleRun)
        {
            return p.SingleRun?.TextEffectsValue?.HasAny == true;
        }

        if (p.HasSinglePlainText || p.HasNoRuns)
        {
            return false;
        }

        List<WordRunBuilder> runs = p.Runs;
        for (int i = 0; i < runs.Count; i++)
        {
            if (runs[i].TextEffectsValue?.HasAny == true)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TableHasTextEffects(WordTableBuilder table)
    {
        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            if (rows[r].HasPlainCellsOnly) continue;
            List<WordTableCellBuilder> cells = rows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                List<WordParagraphBuilder> paras = cells[c].Paragraphs;
                for (int p = 0; p < paras.Count; p++)
                {
                    if (ParagraphHasTextEffects(paras[p])) return true;
                }
            }
        }

        return false;
    }
}
