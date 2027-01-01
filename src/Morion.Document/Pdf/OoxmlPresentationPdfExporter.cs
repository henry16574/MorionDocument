using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Presentation;

namespace Morion.Document.Pdf;

/// <summary>
/// High-fidelity PresentationML (<c>.pptx/.potx/.ppsx</c>) to pure-managed PDF exporter supporting
/// <c>p:sldIdLst</c> slide order, recursive <c>p:grpSp</c> grouped-shape coordinate transforms
/// (<c>a:xfrm</c> + <c>a:chOff</c>/<c>a:chExt</c>), <c>a:schemeClr</c> theme color resolution via
/// <c>ppt/theme/theme1.xml</c> (with tint/shade/lumMod/lumOff modifiers), <c>p:bg</c> gradients &amp;
/// master backgrounds, exact <c>roundRect</c> corner radii, <c>p:cxnSp</c> connectors &amp; arrowheads,
/// <c>a:buChar</c> hanging bullets, <c>normAutofit</c> fontScale &amp; lnSpcReduction, tables with
/// <c>a:gridCol</c>/<c>gridSpan</c>/<c>rowSpan</c>, charts, images, and <c>.rels</c>-resolved speaker notes.
/// </summary>
internal static class OoxmlPresentationPdfExporter
{
    private const double EmuPerPt = 12700.0;
    private const string RelNotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";

    private readonly record struct GroupTransform(double Ax, double Bx, double Ay, double By, bool FlipH, bool FlipV)
    {
        public static GroupTransform Identity => new(1.0, 0.0, 1.0, 0.0, false, false);

        public (double X, double Y, double W, double H) MapRect(double lx, double ly, double lw, double lh)
        {
            double x0 = Ax * lx + Bx;
            double x1 = Ax * (lx + lw) + Bx;
            double y0 = Ay * ly + By;
            double y1 = Ay * (ly + lh) + By;
            return (Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        }

        public GroupTransform ComposeChild(
            double gx, double gy, double gw, double gh,
            double chx, double chy, double chw, double chh,
            bool gFlipH, bool gFlipV)
        {
            double sx = chw > 0.0 ? gw / chw : 1.0;
            double sy = chh > 0.0 ? gh / chh : 1.0;

            double lAx = gFlipH ? -sx : sx;
            double lBx = gFlipH ? gx + (chx + chw) * sx : gx - chx * sx;
            double lAy = gFlipV ? -sy : sy;
            double lBy = gFlipV ? gy + (chy + chh) * sy : gy - chy * sy;

            return new GroupTransform(
                Ax * lAx, Ax * lBx + Bx,
                Ay * lAy, Ay * lBy + By,
                FlipH ^ gFlipH, FlipV ^ gFlipV);
        }
    }

    public static void Export(
        PdfDocumentBuilder pdf,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        OoxmlPdfExportOptions options) =>
        Export(pdf, xmlDocs, binParts, options, includeHiddenSlides: false);

    internal static void Export(
        PdfDocumentBuilder pdf,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        OoxmlPdfExportOptions options,
        bool includeHiddenSlides)
    {
        XDocument presDoc = xmlDocs["ppt/presentation.xml"];
        PdfPageSize slideSize = options.PageSizeOverride ?? PdfPageSize.Slide16x9;
        XElement? sldSz = El(presDoc.Root, "sldSz");
        if (options.PageSizeOverride is null &&
            TryAttrDouble(sldSz, "cx", out double cx) &&
            TryAttrDouble(sldSz, "cy", out double cy) &&
            cx > 0 && cy > 0)
        {
            slideSize = new PdfPageSize(cx / EmuPerPt, cy / EmuPerPt);
        }

        List<string> orderedSlideParts = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs);
        int exportedPages = 0;

        foreach (string slidePart in orderedSlideParts)
        {
            if (!xmlDocs.TryGetValue(slidePart, out XDocument? sldDoc) || sldDoc.Root is null) continue;
            if (!includeHiddenSlides && PresentationPlaceholderResolver.IsSlideHidden(sldDoc.Root)) continue;

            Dictionary<string, string> themeColors = PresentationPlaceholderResolver.ResolveSlideColorMap(xmlDocs, slidePart);
            Dictionary<string, (string Type, string Target)> sldRels = OoxmlPdfExporter.LoadPartRels(xmlDocs, slidePart);

            string? notesText = null;
            double notesBandPt = 0.0;
            if (options.IncludeSpeakerNotes)
            {
                string? notesPart = sldRels.Values.FirstOrDefault(r => r.Type == RelNotesSlide).Target;
                if (!string.IsNullOrEmpty(notesPart) && xmlDocs.TryGetValue(notesPart, out XDocument? notesDoc))
                {
                    string extracted = ExtractNotesText(notesDoc);
                    if (!string.IsNullOrWhiteSpace(extracted))
                    {
                        notesText = extracted;
                        List<string> wrappedNotes = PdfWriterEngine.WrapText($"Notes: {notesText}", Math.Max(72.0, slideSize.WidthPt - 36.0), 8.5, PdfFontFamily.Sans);
                        int clampedLines = Math.Clamp(wrappedNotes.Count, 1, 3);
                        notesBandPt = Math.Clamp(clampedLines * 11.5 + 14.0, 28.0, 52.0);
                    }
                }
            }

            PdfPageSize pageSize = notesBandPt > 0.0
                ? new PdfPageSize(slideSize.WidthPt, slideSize.HeightPt + notesBandPt)
                : slideSize;

            exportedPages++;
            pdf.AddPage(pageSize, page =>
            {
                if (notesBandPt > 0.0) page.BackgroundMaxHeightPt = slideSize.HeightPt;

                if (options.IncludeBackgrounds)
                    ApplySlideBackground(page, slidePart, xmlDocs, sldRels, binParts, themeColors);

                XElement? spTree = Desc(sldDoc.Root, "spTree");
                if (spTree is not null)
                    ExportShapeContainer(page, spTree, GroupTransform.Identity, slidePart, sldRels, xmlDocs, binParts, themeColors, options);

                if (notesText is not null && notesBandPt > 0.0)
                {
                    page.AddPositionedBox(0.0, slideSize.HeightPt, slideSize.WidthPt, notesBandPt, DocumentFluentPalette.SurfaceSubtle, null, 0.0, 0.0);
                    page.AddPositionedLine(0.0, slideSize.HeightPt, slideSize.WidthPt, slideSize.HeightPt, DocumentFluentPalette.StrokeSubtle, 0.75, endArrow: false);
                    page.AddPositionedText(
                        18.0, slideSize.HeightPt + 4.0, slideSize.WidthPt - 36.0, notesBandPt - 8.0,
                        $"Notes: {notesText}", 8.5, false,
                        DocumentFluentPalette.TextSecondary, TextAlignment.Left, VerticalAlignment.Middle);
                }
            });
        }

        if (exportedPages == 0)
        {
            pdf.AddPage(slideSize, static _ => { });
        }
    }

    private static void ExportShapeContainer(
        PdfPageBuilder page,
        XElement container,
        GroupTransform transform,
        string slidePart,
        Dictionary<string, (string Type, string Target)> sldRels,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        Dictionary<string, string> themeColors,
        OoxmlPdfExportOptions options)
    {
        foreach (XElement el in container.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "sp":
                    ExportSlideShape(page, el, transform, slidePart, xmlDocs, themeColors, options);
                    break;
                case "cxnSp":
                    ExportSlideConnector(page, el, transform, themeColors);
                    break;
                case "pic":
                    ExportSlidePicture(page, el, transform, slidePart, xmlDocs, sldRels, binParts, options);
                    break;
                case "graphicFrame":
                    ExportSlideGraphicFrame(page, el, transform, slidePart, sldRels, xmlDocs, themeColors, options);
                    break;
                case "grpSp":
                    ExportGroupShape(page, el, transform, slidePart, sldRels, xmlDocs, binParts, themeColors, options);
                    break;
                case "AlternateContent":
                    XElement? choice = El(el, "Choice");
                    XElement? branch = choice is not null && HasExportableShapeChild(choice)
                        ? choice
                        : El(el, "Fallback");
                    if (branch is not null)
                    {
                        ExportShapeContainer(page, branch, transform, slidePart, sldRels, xmlDocs, binParts, themeColors, options);
                    }
                    break;
            }
        }
    }

    private static bool HasExportableShapeChild(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName is "sp" or "cxnSp" or "pic" or "graphicFrame" or "grpSp" or "AlternateContent")
            {
                return true;
            }
        }

        return false;
    }

    private static void ExportGroupShape(
        PdfPageBuilder page,
        XElement grpSp,
        GroupTransform parentTransform,
        string slidePart,
        Dictionary<string, (string Type, string Target)> sldRels,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        Dictionary<string, string> themeColors,
        OoxmlPdfExportOptions options)
    {
        GroupTransform childTransform = parentTransform;
        XElement? xfrm = El(El(grpSp, "grpSpPr"), "xfrm");
        if (xfrm is not null &&
            TryAttrDouble(El(xfrm, "off"), "x", out double gxEmu) &&
            TryAttrDouble(El(xfrm, "off"), "y", out double gyEmu) &&
            TryAttrDouble(El(xfrm, "ext"), "cx", out double gcxEmu) &&
            TryAttrDouble(El(xfrm, "ext"), "cy", out double gcyEmu))
        {
            double chxEmu = TryAttrDouble(El(xfrm, "chOff"), "x", out double cxv) ? cxv : 0.0;
            double chyEmu = TryAttrDouble(El(xfrm, "chOff"), "y", out double cyv) ? cyv : 0.0;
            double chcxEmu = TryAttrDouble(El(xfrm, "chExt"), "cx", out double ccxv) && ccxv > 0 ? ccxv : gcxEmu;
            double chcyEmu = TryAttrDouble(El(xfrm, "chExt"), "cy", out double ccyv) && ccyv > 0 ? ccyv : gcyEmu;
            bool gFlipH = string.Equals((string?)xfrm.Attribute("flipH"), "1", StringComparison.Ordinal);
            bool gFlipV = string.Equals((string?)xfrm.Attribute("flipV"), "1", StringComparison.Ordinal);

            childTransform = parentTransform.ComposeChild(
                gxEmu / EmuPerPt, gyEmu / EmuPerPt, gcxEmu / EmuPerPt, gcyEmu / EmuPerPt,
                chxEmu / EmuPerPt, chyEmu / EmuPerPt, chcxEmu / EmuPerPt, chcyEmu / EmuPerPt,
                gFlipH, gFlipV);
        }

        ExportShapeContainer(page, grpSp, childTransform, slidePart, sldRels, xmlDocs, binParts, themeColors, options);
    }

    private static void ApplySlideBackground(
        PdfPageBuilder page, string slidePart, Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target)> sldRels, Dictionary<string, byte[]> binParts,
        Dictionary<string, string> themeColors)
    {
        (XElement? bgEl, string? bgOwnerPart) = PresentationPlaceholderResolver.ResolveBackgroundElement(xmlDocs, slidePart);
        XElement? bgPr = El(bgEl, "bgPr");
        if (bgPr is not null)
        {
            Dictionary<string, (string Type, string Target)> ownerRels = !string.IsNullOrEmpty(bgOwnerPart) &&
                !string.Equals(bgOwnerPart, slidePart, StringComparison.OrdinalIgnoreCase)
                ? OoxmlPdfExporter.LoadPartRels(xmlDocs, bgOwnerPart)
                : sldRels;
            string? blipRid = Attr(Desc(El(bgPr, "blipFill"), "blip"), "embed");
            if (!string.IsNullOrEmpty(blipRid) &&
                ownerRels.TryGetValue(blipRid, out var rel) &&
                binParts.TryGetValue(rel.Target, out byte[]? imgBytes))
            {
                page.BackgroundImage(imgBytes);
                return;
            }

            XElement? gradFill = El(bgPr, "gradFill");
            if (gradFill is not null)
            {
                List<string> stops = Els(El(gradFill, "gsLst"), "gs")
                    .Select(gs => ResolveColorHex(gs, themeColors))
                    .Where(h => !string.IsNullOrWhiteSpace(h))
                    .Cast<string>()
                    .ToList();
                if (stops.Count >= 2)
                {
                    double angleDeg = TryAttrDouble(El(gradFill, "lin"), "ang", out double angVal) ? angVal / 60000.0 : 135.0;
                    page.BackgroundGradient(stops[0], stops[^1], angleDeg);
                    return;
                }
            }

            string? solidHex = ResolveColorHex(El(bgPr, "solidFill"), themeColors);
            if (!string.IsNullOrWhiteSpace(solidHex))
            {
                page.BackgroundColor(solidHex);
                return;
            }
        }

        string? bgRefHex = ResolveColorHex(El(bgEl, "bgRef"), themeColors);
        if (!string.IsNullOrWhiteSpace(bgRefHex))
        {
            page.BackgroundColor(bgRefHex);
        }
    }

    private static void ExportSlideShape(
        PdfPageBuilder page, XElement sp, GroupTransform transform,
        string slidePart, Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> themeColors, OoxmlPdfExportOptions options)
    {
        string? name = (string?)Desc(sp, "cNvPr")?.Attribute("name");
        if (name?.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase) == true)
        {
            string wmText = ConcatLocalText(sp).Trim();
            if (options.IncludeWatermarks && !string.IsNullOrEmpty(wmText))
            {
                string? clr = ResolveAnyColorHex(sp, themeColors);
                page.Watermark(wmText, w => { if (!string.IsNullOrWhiteSpace(clr)) w.Color(clr); });
            }
            return;
        }

        if (!TryReadElementXfrmPt(sp, slidePart, xmlDocs, out double lx, out double ly, out double lw, out double lh, out _, out _)) return;
        (double x, double y, double w, double h) = transform.MapRect(lx, ly, lw, lh);
        if (w <= 0.1 || h <= 0.1) return;

        XElement? spPr = El(sp, "spPr");
        (string? fillHex, string? strokeHex, _) = PresentationPlaceholderResolver.ResolveStyleFillAndLine(xmlDocs, slidePart, sp, themeColors);
        if (fillHex is null && El(spPr, "gradFill") is { } shapeGrad)
        {
            fillHex = Els(El(shapeGrad, "gsLst"), "gs")
                .Select(gs => ResolveColorHex(gs, themeColors))
                .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));
        }
        XElement? ln = El(spPr, "ln");
        double strokeW = TryAttrDouble(ln, "w", out double lnEmu) && lnEmu > 0 ? Math.Clamp(lnEmu / EmuPerPt, 0.4, 6.0) : 0.75;

        double radiusPt = ComputeShapeCornerRadiusPt(spPr, w, h);
        if (fillHex is not null || strokeHex is not null)
            page.AddPositionedBox(x, y, w, h, fillHex, strokeHex, strokeW, radiusPt);

        string? shapeDescr = (string?)Desc(sp, "cNvPr")?.Attribute("descr");
        XElement? mathNode = sp.Descendants().FirstOrDefault(e => e.Name.LocalName is "oMathPara" or "oMath");
        if (mathNode is not null || (shapeDescr?.StartsWith("morion-equation-latex:", StringComparison.Ordinal) == true))
        {
            string eqLatex = string.Empty;
            if (shapeDescr?.StartsWith("morion-equation-latex:", StringComparison.Ordinal) == true)
            {
                ReadOnlySpan<char> b64 = shapeDescr.AsSpan("morion-equation-latex:".Length);
                int maxBytes = ((b64.Length + 3) / 4) * 3;
                byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1, maxBytes));
                try
                {
                    if (Convert.TryFromBase64Chars(b64, rented, out int written))
                    {
                        eqLatex = System.Text.Encoding.UTF8.GetString(rented, 0, written);
                    }
                }
                finally
                {
                    System.Buffers.ArrayPool<byte>.Shared.Return(rented);
                }
            }
            if (string.IsNullOrWhiteSpace(eqLatex) && mathNode is not null)
            {
                eqLatex = MathAstSerializer.ToLatex(OmmlXmlCodec.FromOmmlElement(mathNode));
            }
            if (!string.IsNullOrWhiteSpace(eqLatex))
            {
                string eqColor = ResolveAnyColorHex(sp, themeColors) ?? DocumentFluentPalette.TextPrimary;
                page.AddPositionedEquation(x, y, w, h, eqLatex, eq => eq.FontSize(18.0).Color(eqColor).Align(TextAlignment.Center));
                return;
            }
        }

        XElement? txBody = El(sp, "txBody");
        if (txBody is null) return;

        XElement? bodyPr = El(txBody, "bodyPr");
        // OOXML DrawingML default insets when attributes are omitted: lIns/rIns=91440 EMU (7.2pt), tIns/bIns=45720 EMU (3.6pt)
        double padL = ReadEmuPt(bodyPr, "lIns", 7.2);
        double padR = ReadEmuPt(bodyPr, "rIns", 7.2);
        double padT = ReadEmuPt(bodyPr, "tIns", 3.6);
        double padB = ReadEmuPt(bodyPr, "bIns", 3.6);
        VerticalAlignment vAlign = ((string?)bodyPr?.Attribute("anchor")) switch
        {
            "ctr" => VerticalAlignment.Middle,
            "b" => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Top
        };

        double fontScale = 1.0;
        double lnSpcReduction = 0.0;
        XElement? autofit = El(bodyPr, "normAutofit");
        if (TryAttrDouble(autofit, "fontScale", out double fsVal) && fsVal > 10000)
            fontScale = Math.Clamp(fsVal / 100000.0, 0.45, 1.0);
        if (TryAttrDouble(autofit, "lnSpcReduction", out double lnRed) && lnRed > 0)
            lnSpcReduction = Math.Clamp(lnRed / 100000.0, 0.0, 0.40);

        string defaultTextColor = fillHex is not null
            ? DocumentColor.PickContrastingTextColor(fillHex)
            : (themeColors.TryGetValue("dk1", out string? dk1) ? dk1 : DocumentFluentPalette.TextPrimary);

        var paragraphs = new List<PdfRichParagraph>();
        int autoNumCounter = 0;
        foreach (XElement p in Els(txBody, "p"))
        {
            XElement? pPr = El(p, "pPr");
            int lvl = int.TryParse((string?)pPr?.Attribute("lvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLvl) ? Math.Clamp(parsedLvl, 0, 8) : 0;
            ResolvedPlaceholderTextStyle inherited = PresentationPlaceholderResolver.ResolvePlaceholderTextDefaults(xmlDocs, slidePart, sp, lvl, themeColors);

            TextAlignment align = ((string?)pPr?.Attribute("algn") ?? inherited.Alignment) switch
            {
                "ctr" => TextAlignment.Center,
                "r" => TextAlignment.Right,
                _ => TextAlignment.Left
            };

            string? bulletChar = (string?)El(pPr, "buChar")?.Attribute("char");
            XElement? buAutoNum = El(pPr, "buAutoNum");
            if (bulletChar is null && buAutoNum is not null)
            {
                if (autoNumCounter == 0 && int.TryParse((string?)buAutoNum.Attribute("startAt"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int st) && st > 0)
                    autoNumCounter = st;
                else
                    autoNumCounter++;
                bulletChar = string.Create(CultureInfo.InvariantCulture, $"{autoNumCounter}.");
            }
            else if (buAutoNum is null)
            {
                autoNumCounter = 0;
            }
            string? bulletColorHex = ResolveColorHex(El(pPr, "buClr"), themeColors);
            double hangingIndentPt = ReadEmuPt(pPr, "marL", bulletChar is not null ? 14.0 : 0.0);

            double lineSpacing = 1.24;
            if (TryAttrDouble(El(El(pPr, "lnSpc"), "spcPct"), "val", out double pct) && pct >= 80000)
                lineSpacing = pct / 100000.0;
            lineSpacing = Math.Max(1.0, lineSpacing - lnSpcReduction);

            double spaceAfterPt = 0.0;
            if (TryAttrDouble(El(El(pPr, "spcAft"), "spcPts"), "val", out double aft) && aft > 0)
                spaceAfterPt = aft / 100.0;

            var runs = new List<PdfRichRun>();
            foreach (XElement r in p.Elements().Where(e => e.Name.LocalName is "r" or "fld"))
            {
                string txt = ConcatLocalText(r);
                if (txt.Length == 0) continue;

                XElement? rPr = El(r, "rPr");
                double fs = TryAttrDouble(rPr, "sz", out double szVal) && szVal > 100 ? szVal / 100.0 : (inherited.FontSizePt ?? 12.0);
                bool bold = rPr?.Attribute("b") is { } bAttr ? string.Equals(bAttr.Value, "1", StringComparison.Ordinal) : (inherited.Bold ?? false);
                string? clr = ResolveColorHex(El(rPr, "solidFill"), themeColors) ?? inherited.ColorHex;
                runs.Add(new PdfRichRun(txt, fs, bold, clr ?? defaultTextColor));
            }

            if (runs.Count > 0)
                paragraphs.Add(new PdfRichParagraph(runs, align, bulletChar, bulletColorHex, spaceAfterPt, lineSpacing, hangingIndentPt));
        }

        if (paragraphs.Count > 0)
            page.AddPositionedRichText(x, y, w, h, paragraphs, vAlign, padL, padR, padT, padB, fontScale);
    }

    private static void ExportSlideConnector(
        PdfPageBuilder page, XElement cxnSp, GroupTransform transform, Dictionary<string, string> themeColors)
    {
        if (!TryReadXfrmPt(cxnSp, out double lx, out double ly, out double lw, out double lh, out bool lFlipH, out bool lFlipV, allowZeroExtent: true))
            return;

        (double x, double y, double w, double h) = transform.MapRect(lx, ly, lw, lh);
        bool flipH = lFlipH ^ transform.FlipH;
        bool flipV = lFlipV ^ transform.FlipV;

        XElement? ln = El(El(cxnSp, "spPr"), "ln");
        string? strokeHex = ResolveColorHex(El(ln, "solidFill"), themeColors);
        double widthPt = TryAttrDouble(ln, "w", out double wEmu) && wEmu > 0 ? Math.Clamp(wEmu / EmuPerPt, 0.6, 6.0) : 1.5;

        string? tailType = (string?)El(ln, "tailEnd")?.Attribute("type");
        bool endArrow = !string.IsNullOrEmpty(tailType) && !string.Equals(tailType, "none", StringComparison.OrdinalIgnoreCase);

        double x1 = flipH ? x + w : x;
        double y1 = flipV ? y + h : y;
        double x2 = flipH ? x : x + w;
        double y2 = flipV ? y : y + h;

        page.AddPositionedLine(x1, y1, x2, y2, strokeHex ?? DocumentFluentPalette.BrandPrimary, widthPt, endArrow);
    }

    private static void ExportSlidePicture(
        PdfPageBuilder page, XElement pic, GroupTransform transform,
        string slidePart, Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, (string Type, string Target)> sldRels, Dictionary<string, byte[]> binParts,
        OoxmlPdfExportOptions options)
    {
        XElement? blip = Desc(pic, "blip");
        string? rid = Attr(blip, "embed");
        string? svgRid = Attr(blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip"), "embed");
        byte[]? imgBytes = null;
        if (!string.IsNullOrEmpty(rid) && sldRels.TryGetValue(rid, out var rel) && binParts.TryGetValue(rel.Target, out byte[]? primaryBytes))
        {
            imgBytes = primaryBytes;
        }

        if (imgBytes is null && !string.IsNullOrEmpty(svgRid) && sldRels.TryGetValue(svgRid, out var svgRel) && binParts.TryGetValue(svgRel.Target, out byte[]? svgBytes))
        {
            OoxmlImageInfo svgInfo = OoxmlImageHelper.Inspect(svgBytes);
            imgBytes = DrawingMlBlipHelper.BuildSvgFallbackPng(svgBytes, svgInfo.WidthPx, svgInfo.HeightPx);
        }

        if (imgBytes is null || imgBytes.Length == 0)
            return;

        if (StartsWithXmlTag(imgBytes))
        {
            try
            {
                OoxmlImageInfo svgInfo = OoxmlImageHelper.Inspect(imgBytes);
                if (svgInfo.Format == OoxmlImageFormat.Svg)
                {
                    imgBytes = DrawingMlBlipHelper.BuildSvgFallbackPng(imgBytes, svgInfo.WidthPx, svgInfo.HeightPx);
                }
            }
            catch (System.IO.InvalidDataException)
            {
            }
        }

        if (((string?)Desc(pic, "cNvPr")?.Attribute("name"))?.StartsWith("Watermark", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (options.IncludeWatermarks) page.ImageWatermark(imgBytes);
            return;
        }

        if (options.IncludeImages && TryReadElementXfrmPt(pic, slidePart, xmlDocs, out double lx, out double ly, out double lw, out double lh, out _, out _))
        {
            (double x, double y, double w, double h) = transform.MapRect(lx, ly, lw, lh);
            XElement? srcRect = El(El(pic, "blipFill"), "srcRect");
            if (srcRect is not null)
            {
                double cl = TryAttrDouble(srcRect, "l", out double lv) && lv > 0 ? Math.Clamp(lv / 100000.0, 0.0, 0.45) : 0.0;
                double ct = TryAttrDouble(srcRect, "t", out double tv) && tv > 0 ? Math.Clamp(tv / 100000.0, 0.0, 0.45) : 0.0;
                double cr = TryAttrDouble(srcRect, "r", out double rv) && rv > 0 ? Math.Clamp(rv / 100000.0, 0.0, 0.45) : 0.0;
                double cb = TryAttrDouble(srcRect, "b", out double bv) && bv > 0 ? Math.Clamp(bv / 100000.0, 0.0, 0.45) : 0.0;
                double nw = w * Math.Max(0.1, 1.0 - cl - cr);
                double nh = h * Math.Max(0.1, 1.0 - ct - cb);
                x += w * cl;
                y += h * ct;
                w = nw;
                h = nh;
            }

            if (w > 0.1 && h > 0.1) page.AddPositionedImage(x, y, w, h, imgBytes);
        }
    }

    private static void ExportSlideGraphicFrame(
        PdfPageBuilder page, XElement frame, GroupTransform transform,
        string slidePart,
        Dictionary<string, (string Type, string Target)> sldRels, Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, string> themeColors, OoxmlPdfExportOptions options)
    {
        if (!TryReadElementXfrmPt(frame, slidePart, xmlDocs, out double lx, out double ly, out double lw, out double lh, out _, out _)) return;
        (double x, double y, double w, double h) = transform.MapRect(lx, ly, lw, lh);
        if (w <= 0.1 || h <= 0.1) return;

        XElement? aTbl = Desc(frame, "tbl");
        if (aTbl is not null)
        {
            var tbl = new PdfTableBuilder();
            List<double> colWidths = Els(El(aTbl, "tblGrid"), "gridCol")
                .Select(gc => TryAttrDouble(gc, "w", out double cw) && cw > 0 ? cw : 1.0)
                .ToList();
            if (colWidths.Count > 0)
            {
                double sum = colWidths.Sum();
                if (sum > 0) tbl.ColumnWidthsPercent(colWidths.Select(cw => (cw / sum) * 100.0).ToArray());
            }

            bool first = true;
            var explicitRowHeights = new List<double>();
            double scaleY = Math.Abs(transform.Ay);
            foreach (XElement tr in Els(aTbl, "tr"))
            {
                double rowHPt = TryAttrDouble(tr, "h", out double hEmu) && hEmu > 0 ? (hEmu / EmuPerPt) * scaleY : 0.0;
                explicitRowHeights.Add(rowHPt);

                Action<PdfTableRowBuilder> buildRow = row =>
                {
                    foreach (XElement tc in Els(tr, "tc"))
                    {
                        if (string.Equals((string?)tc.Attribute("hMerge"), "1", StringComparison.Ordinal) ||
                            string.Equals((string?)tc.Attribute("vMerge"), "1", StringComparison.Ordinal))
                            continue;

                        string text = string.Join("\n", Els(El(tc, "txBody"), "p").Select(ConcatLocalText)).Trim();
                        XElement? tcPr = El(tc, "tcPr");
                        string? fillHex = ResolveColorHex(El(tcPr, "solidFill"), themeColors);
                        VerticalAlignment vAlign = ((string?)tcPr?.Attribute("anchor")) switch
                        {
                            "t" => VerticalAlignment.Top,
                            "b" => VerticalAlignment.Bottom,
                            _ => VerticalAlignment.Middle
                        };
                        TextAlignment hAlign = ((string?)El(El(El(tc, "txBody"), "p"), "pPr")?.Attribute("algn")) switch
                        {
                            "ctr" => TextAlignment.Center,
                            "r" => TextAlignment.Right,
                            _ => TextAlignment.Left
                        };
                        XElement? rPr = Desc(tc, "rPr");
                        string? textHex = ResolveColorHex(El(rPr, "solidFill"), themeColors);
                        double? fsPt = TryAttrDouble(rPr, "sz", out double sz) && sz > 100 ? sz / 100.0 : null;
                        bool? bold = string.Equals((string?)rPr?.Attribute("b"), "1", StringComparison.Ordinal) ? true : null;
                        int gridSpan = int.TryParse((string?)tc.Attribute("gridSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1 ? gs : 1;
                        int rowSpan = int.TryParse((string?)tc.Attribute("rowSpan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rs) && rs > 1 ? rs : 1;
                        double padT = TryAttrDouble(tcPr, "marT", out double mt) && mt >= 0 ? Math.Clamp(mt / EmuPerPt, 0.0, 36.0) : 3.6;
                        double padR = TryAttrDouble(tcPr, "marR", out double mr) && mr >= 0 ? Math.Clamp(mr / EmuPerPt, 0.0, 36.0) : 7.2;
                        double padB = TryAttrDouble(tcPr, "marB", out double mb) && mb >= 0 ? Math.Clamp(mb / EmuPerPt, 0.0, 36.0) : 3.6;
                        double padL = TryAttrDouble(tcPr, "marL", out double ml) && ml >= 0 ? Math.Clamp(ml / EmuPerPt, 0.0, 36.0) : 7.2;
                        XElement? lnSample = El(tcPr, "lnB") ?? El(tcPr, "lnT") ?? El(tcPr, "lnL") ?? El(tcPr, "lnR");
                        string? borderHex = lnSample is not null && El(lnSample, "noFill") is null ? ResolveColorHex(El(lnSample, "solidFill"), themeColors) : null;
                        double borderW = lnSample is not null && TryAttrDouble(lnSample, "w", out double bwEmu) && bwEmu > 0 ? Math.Clamp(bwEmu / EmuPerPt, 0.25, 6.0) : 0.75;

                        row.AddCell(text, cell =>
                        {
                            if (gridSpan > 1) cell.ColSpan(gridSpan);
                            if (rowSpan > 1) cell.RowSpan(rowSpan);
                            if (fillHex is not null) cell.Shading(fillHex);
                            if (textHex is not null) cell.Color(textHex);
                            if (fsPt.HasValue) cell.FontSize(Math.Min(fsPt.Value, 36.0));
                            if (bold == true) cell.Bold();
                            cell.PaddingPt(padT, padR, padB, padL);
                            if (borderHex is not null) cell.Borders(borderHex, borderW);
                            cell.Align(hAlign).VerticalAlign(vAlign);
                        });
                    }
                };

                if (first) { tbl.AddHeaderRow(buildRow); first = false; }
                else tbl.AddRow(buildRow);
            }

            if (tbl.Rows.Count > 0) page.AddPositionedTableWithRowHeights(x, y, w, h, tbl, explicitRowHeights.ToArray());
            return;
        }

        XElement? relIds = Desc(frame, "relIds");
        if (relIds is not null)
        {
            string? dmRid = Attr(relIds, "dm");
            if (!string.IsNullOrEmpty(dmRid) && sldRels.TryGetValue(dmRid, out var dmRel) &&
                xmlDocs.TryGetValue(dmRel.Target, out XDocument? dataDoc))
            {
                IReadOnlyList<string> lines = SmartArtXmlCodec.ExtractPlainTextLines(dataDoc);
                if (lines.Count > 0)
                {
                    double gap = 6.0;
                    double nodeW = Math.Max(24.0, (w - (gap * Math.Max(0, lines.Count - 1))) / lines.Count);
                    double nodeH = Math.Min(h, 48.0);
                    double nodeY = y + Math.Max(0.0, (h - nodeH) * 0.5);
                    for (int idx = 0; idx < lines.Count; idx++)
                    {
                        double nx = x + (idx * (nodeW + gap));
                        page.AddPositionedBox(nx, nodeY, nodeW, nodeH, "EFF6FF", "0F6CBD", 1.0, 4.0);
                        page.AddPositionedText(nx + 4.0, nodeY + 4.0, Math.Max(10.0, nodeW - 8.0), Math.Max(10.0, nodeH - 8.0),
                            lines[idx], 10.0, bold: false, "0F172A", TextAlignment.Center, VerticalAlignment.Middle);
                    }
                }
            }
            return;
        }

        XElement? cxChart = frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "chart" && e.Name.NamespaceName == ExtendedChartXmlWriter.ChartExNamespace);
        if (options.IncludeCharts && cxChart is not null)
        {
            string? cxRid = Attr(cxChart, "id");
            if (!string.IsNullOrEmpty(cxRid) && sldRels.TryGetValue(cxRid, out var cxRel) &&
                xmlDocs.TryGetValue(cxRel.Target, out XDocument? cxDoc))
            {
                try
                {
                    ExtendedChartReadData cxData = ExtendedChartXmlReader.Read(cxDoc);
                    var fallback = new ChartBuilder().Type(ChartType.Column);
                    if (!string.IsNullOrWhiteSpace(cxData.Title)) fallback.Title(cxData.Title);
                    if (cxData.Series.Count > 0)
                    {
                        fallback.Categories(cxData.Series[0].Categories);
                        foreach (ExtendedChartSeries s in cxData.Series)
                            fallback.AddSeries(string.IsNullOrWhiteSpace(s.Name) ? "Series" : s.Name, s.Values);
                        page.AddPositionedChart(x, y, w, h, fallback);
                    }
                }
                catch (System.IO.InvalidDataException) { }
            }
            return;
        }

        string? chartRid = Attr(Desc(frame, "chart"), "id");
        if (options.IncludeCharts &&
            !string.IsNullOrEmpty(chartRid) &&
            sldRels.TryGetValue(chartRid, out var rel) &&
            xmlDocs.TryGetValue(rel.Target, out XDocument? chDoc))
        {
            page.AddPositionedChart(x, y, w, h, OoxmlPdfExporter.ParseChartSpace(chDoc));
        }
    }

    private static string? ResolveColorHex(XElement? container, Dictionary<string, string> themeColors)
    {
        if (container is null) return null;

        XElement? colorNode = El(container, "srgbClr") ?? El(container, "schemeClr") ?? El(container, "sysClr");
        if (colorNode is null) return null;

        string? baseHex = colorNode.Name.LocalName switch
        {
            "srgbClr" => DocumentColor.TryNormalizeHex((string?)colorNode.Attribute("val"), out string s) ? s : null,
            "sysClr" => DocumentColor.TryNormalizeHex((string?)colorNode.Attribute("lastClr"), out string sy) ? sy : null,
            "schemeClr" when (string?)colorNode.Attribute("val") is { } slot && themeColors.TryGetValue(slot, out string? mapped) => mapped,
            _ => null
        };

        if (baseHex is null) return null;
        return ApplyDrawingMlColorTransforms(baseHex, colorNode);
    }

    private static string? ResolveAnyColorHex(XElement root, Dictionary<string, string> themeColors)
    {
        foreach (XElement el in root.Descendants())
        {
            if (el.Name.LocalName is "srgbClr" or "schemeClr" or "sysClr" && el.Parent is not null)
            {
                string? resolved = ResolveColorHex(el.Parent, themeColors);
                if (resolved is not null) return resolved;
            }
        }
        return null;
    }

    private static string ApplyDrawingMlColorTransforms(string hex, XElement colorNode)
    {
        if (!colorNode.HasElements) return hex;

        double r = Convert.ToInt32(hex[..2], 16) / 255.0;
        double g = Convert.ToInt32(hex.Substring(2, 2), 16) / 255.0;
        double b = Convert.ToInt32(hex.Substring(4, 2), 16) / 255.0;

        double? lumMod = TryAttrDouble(El(colorNode, "lumMod"), "val", out double lm) ? lm / 100000.0 : null;
        double? lumOff = TryAttrDouble(El(colorNode, "lumOff"), "val", out double lo) ? lo / 100000.0 : null;
        double? tint = TryAttrDouble(El(colorNode, "tint"), "val", out double ti) ? ti / 100000.0 : null;
        double? shade = TryAttrDouble(El(colorNode, "shade"), "val", out double sh) ? sh / 100000.0 : null;

        if (tint.HasValue)
        {
            double t = Math.Clamp(tint.Value, 0.0, 1.0);
            r = r * t + (1.0 - t); g = g * t + (1.0 - t); b = b * t + (1.0 - t);
        }
        if (shade.HasValue)
        {
            double s = Math.Clamp(shade.Value, 0.0, 1.0);
            r *= s; g *= s; b *= s;
        }
        if (lumMod.HasValue || lumOff.HasValue)
        {
            RgbToHsl(r, g, b, out double h, out double s, out double l);
            l = Math.Clamp(l * (lumMod ?? 1.0) + (lumOff ?? 0.0), 0.0, 1.0);
            HslToRgb(h, s, l, out r, out g, out b);
        }

        int ri = Math.Clamp((int)Math.Round(r * 255.0), 0, 255);
        int gi = Math.Clamp((int)Math.Round(g * 255.0), 0, 255);
        int bi = Math.Clamp((int)Math.Round(b * 255.0), 0, 255);
        return string.Create(CultureInfo.InvariantCulture, $"{ri:X2}{gi:X2}{bi:X2}");
    }

    private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        l = (max + min) * 0.5;
        double d = max - min;
        if (d < 1e-6) { h = 0; s = 0; return; }
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        h = max == r ? ((g - b) / d + (g < b ? 6.0 : 0.0)) / 6.0
          : max == g ? ((b - r) / d + 2.0) / 6.0
          : ((r - g) / d + 4.0) / 6.0;
    }

    private static void HslToRgb(double h, double s, double l, out double r, out double g, out double b)
    {
        if (s < 1e-6) { r = g = b = l; return; }
        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;
        static double Hue(double pVal, double qVal, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return pVal + (qVal - pVal) * 6.0 * t;
            if (t < 0.5) return qVal;
            if (t < 2.0 / 3.0) return pVal + (qVal - pVal) * (2.0 / 3.0 - t) * 6.0;
            return pVal;
        }
        r = Hue(p, q, h + 1.0 / 3.0); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3.0);
    }

    private static double ComputeShapeCornerRadiusPt(XElement? spPr, double wPt, double hPt)
    {
        XElement? prstGeom = El(spPr, "prstGeom");
        string? prst = (string?)prstGeom?.Attribute("prst");
        if (string.Equals(prst, "ellipse", StringComparison.OrdinalIgnoreCase)) return Math.Min(wPt, hPt) * 0.48;
        if (!string.Equals(prst, "roundRect", StringComparison.OrdinalIgnoreCase)) return 0.0;

        XElement? gd = Els(El(prstGeom, "avLst"), "gd")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "adj", StringComparison.Ordinal));
        string? fmla = (string?)gd?.Attribute("fmla");
        if (!string.IsNullOrWhiteSpace(fmla) &&
            fmla.StartsWith("val ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(fmla.AsSpan(4).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int adj))
        {
            return PresentationTypographyHelper.RoundRectAdjToRadiusPt(adj, wPt, hPt);
        }

        return Math.Min(8.0, Math.Min(wPt, hPt) * 0.16667);
    }

    private static string ExtractNotesText(XDocument notesDoc) =>
        string.Join(" ", notesDoc.Descendants()
            .Where(sp => sp.Name.LocalName == "sp" && (string?)Desc(sp, "ph")?.Attribute("type") != "sldNum")
            .Select(ConcatLocalText)).Trim();

    private static bool TryReadElementXfrmPt(
        XElement el, string slidePart, Dictionary<string, XDocument> xmlDocs,
        out double x, out double y, out double w, out double h,
        out bool flipH, out bool flipV, bool allowZeroExtent = false)
    {
        if (TryReadXfrmPt(el, out x, out y, out w, out h, out flipH, out flipV, allowZeroExtent))
        {
            return true;
        }

        ResolvedPlaceholderTransform resolved = PresentationPlaceholderResolver.ResolveShapeTransform(xmlDocs, slidePart, el, allowZeroExtent);
        if (!resolved.Found)
        {
            return false;
        }

        x = resolved.X / EmuPerPt;
        y = resolved.Y / EmuPerPt;
        w = resolved.Cx / EmuPerPt;
        h = resolved.Cy / EmuPerPt;
        flipH = resolved.FlipH;
        flipV = resolved.FlipV;
        return allowZeroExtent ? (w > 0 || h > 0) : (w > 0 && h > 0);
    }

    private static bool TryReadXfrmPt(
        XElement el, out double x, out double y, out double w, out double h,
        out bool flipH, out bool flipV, bool allowZeroExtent = false)
    {
        x = y = w = h = 0; flipH = flipV = false;
        XElement? xfrm = El(El(el, "spPr"), "xfrm") ?? El(el, "xfrm") ?? Desc(el, "xfrm");
        XElement? off = El(xfrm, "off"), ext = El(xfrm, "ext");
        if (!TryAttrDouble(off, "x", out double ox) || !TryAttrDouble(off, "y", out double oy) ||
            !TryAttrDouble(ext, "cx", out double cx) || !TryAttrDouble(ext, "cy", out double cy))
            return false;

        x = ox / EmuPerPt; y = oy / EmuPerPt; w = cx / EmuPerPt; h = cy / EmuPerPt;
        flipH = string.Equals((string?)xfrm?.Attribute("flipH"), "1", StringComparison.Ordinal);
        flipV = string.Equals((string?)xfrm?.Attribute("flipV"), "1", StringComparison.Ordinal);
        return allowZeroExtent ? (w > 0 || h > 0) : (w > 0 && h > 0);
    }

    private static double ReadEmuPt(XElement? el, string attrName, double defaultPt) =>
        TryAttrDouble(el, attrName, out double val) && val >= 0 ? val / EmuPerPt : defaultPt;

    private static string ConcatLocalText(XElement root) => string.Concat(root.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
    private static XElement? El(XElement? parent, string localName) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
    private static IEnumerable<XElement> Els(XElement? parent, string localName) => parent?.Elements().Where(e => e.Name.LocalName == localName) ?? [];
    private static XElement? Desc(XElement? parent, string localName) => parent?.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
    private static string? Attr(XElement? el, string localName) => (string?)el?.Attributes().FirstOrDefault(a => a.Name.LocalName == localName);
    private static bool TryAttrDouble(XElement? el, string localAttr, out double val)
    {
        val = 0;
        string? raw = Attr(el, localAttr);
        return !string.IsNullOrEmpty(raw) &&
               double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) &&
               double.IsFinite(val);
    }

    private static bool StartsWithXmlTag(byte[] bytes)
    {
        int i = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            i = 3;
        }

        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            i++;
        }

        return i < bytes.Length && bytes[i] == (byte)'<';
    }
}
