using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Presentation;

internal static class PresentationAdvancedWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string RelHyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    private const string RelSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";

    internal readonly record struct ResolvedActionLink(
        string? RelId,
        string? ActionUri,
        string? Tooltip);

    public static ResolvedActionLink? ResolveActionLink(
        SlideHyperlinkTarget? target,
        OpcPackageWriter? pkg,
        string? slidePart,
        int totalSlides)
    {
        if (target is null)
        {
            return null;
        }

        if (target.ShowJumpAction.HasValue)
        {
            return new ResolvedActionLink(
                null,
                DrawingMlEnumMaps.ToShowJumpActionUri(target.ShowJumpAction.Value),
                target.Tooltip);
        }

        if (pkg is null || string.IsNullOrEmpty(slidePart))
        {
            return null;
        }

        if (target.TargetSlide1Based.HasValue)
        {
            int targetSlide = target.TargetSlide1Based.Value;
            if (targetSlide < 1 || targetSlide > totalSlides)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(target),
                    targetSlide,
                    $"Target slide {targetSlide} is outside valid range 1..{totalSlides}.");
            }

            string rid = pkg.AddRelationship(slidePart, RelSlide, $"slide{targetSlide}.xml");
            return new ResolvedActionLink(rid, "ppaction://hlinksldjump", target.Tooltip);
        }

        if (!string.IsNullOrWhiteSpace(target.ExternalUrl))
        {
            string rid = pkg.AddRelationship(slidePart, RelHyperlink, target.ExternalUrl, isExternal: true);
            return new ResolvedActionLink(rid, null, target.Tooltip);
        }

        return null;
    }

    public static (string RelId, bool IsSlideJump)? ResolveHyperlink(
        SlideHyperlinkTarget? target,
        OpcPackageWriter? pkg,
        string? slidePart,
        int totalSlides)
    {
        ResolvedActionLink? resolved = ResolveActionLink(target, pkg, slidePart, totalSlides);
        if (resolved is null || string.IsNullOrEmpty(resolved.Value.RelId))
        {
            return null;
        }

        return (resolved.Value.RelId, string.Equals(resolved.Value.ActionUri, "ppaction://hlinksldjump", StringComparison.Ordinal));
    }

    public static XElement BuildHlinkClick(string relId, bool isSlideJump) =>
        BuildHlinkElement("hlinkClick", new ResolvedActionLink(relId, isSlideJump ? "ppaction://hlinksldjump" : null, null));

    public static XElement BuildHlinkClick(ResolvedActionLink link) =>
        BuildHlinkElement("hlinkClick", link);

    public static XElement BuildHlinkHover(ResolvedActionLink link) =>
        BuildHlinkElement("hlinkHover", link);

    public static XElement BuildHlinkMouseOver(ResolvedActionLink link) =>
        BuildHlinkElement("hlinkMouseOver", link);

    private static XElement BuildHlinkElement(string localName, ResolvedActionLink link)
    {
        // ECMA-376 CT_Hyperlink / OpenXML SDK requires r:id (empty string for ppaction://hlinkshowjump).
        var hlink = new XElement(A + localName, new XAttribute(R + "id", link.RelId ?? string.Empty));
        if (!string.IsNullOrEmpty(link.ActionUri))
        {
            hlink.Add(new XAttribute("action", link.ActionUri));
        }

        if (!string.IsNullOrEmpty(link.Tooltip))
        {
            hlink.Add(new XAttribute("tooltip", OoxmlXmlSecurity.StripInvalidXmlChars(link.Tooltip)));
        }

        return hlink;
    }

    public static XElement? BuildTransitionElement(SlideTransitionModel? transition) =>
        PresentationTransitionsWriter.BuildTransitionElement(transition);

    public static XElement BuildChartGraphicFrame(
        SlideChartModel model,
        uint shapeId,
        OpcPackageWriter pkg,
        string slidePart,
        ref int chartCounter)
    {
        chartCounter++;
        string chartPart = $"ppt/charts/chart{chartCounter}.xml";
        OoxmlChartModel chartModel = model.Chart.ToModel();
        string? extRelId = chartModel.EmbeddedWorkbookRelId;
        if (model.EmbedWorkbook &&
            string.IsNullOrEmpty(extRelId) &&
            (chartModel.Series.Count > 0 || chartModel.SecondarySeries.Count > 0))
        {
            byte[] xlsxBytes = ChartEmbeddedWorkbookBuilder.BuildMinimalXlsx(chartModel);
            string xlsxPart = string.Create(CultureInfo.InvariantCulture, $"ppt/embeddings/Microsoft_Excel_Worksheet{chartCounter}.xlsx");
            pkg.AddBinaryPart(xlsxPart, xlsxBytes, "xlsx", ChartEmbeddedWorkbookBuilder.EmbeddedWorkbookContentType);
            extRelId = pkg.AddRelationship(
                chartPart,
                ChartEmbeddedWorkbookBuilder.EmbeddedPackageRelationshipType,
                string.Create(CultureInfo.InvariantCulture, $"../embeddings/Microsoft_Excel_Worksheet{chartCounter}.xlsx"));
        }

        if (chartModel.IncludeStyleParts)
        {
            string stylePart = string.Create(CultureInfo.InvariantCulture, $"ppt/charts/style{chartCounter}.xml");
            string accent = chartModel.PaletteColors.Count > 0 ? chartModel.PaletteColors[0] : ChartBuilder.DefaultPaletteColors[0];
            pkg.AddXmlPart(stylePart, XDocument.Parse(ChartStyleXmlWriter.BuildDefaultChartStyleXml(accent)), ChartStyleXmlWriter.StyleContentType);
            pkg.AddRelationship(chartPart, ChartStyleXmlWriter.StyleRelType, string.Create(CultureInfo.InvariantCulture, $"style{chartCounter}.xml"));

            string colorStylePart = string.Create(CultureInfo.InvariantCulture, $"ppt/charts/colors{chartCounter}.xml");
            pkg.AddXmlPart(colorStylePart, XDocument.Parse(ChartStyleXmlWriter.BuildDefaultChartColorStyleXml(chartModel.PaletteColors)), ChartStyleXmlWriter.ColorStyleContentType);
            pkg.AddRelationship(chartPart, ChartStyleXmlWriter.ColorStyleRelType, string.Create(CultureInfo.InvariantCulture, $"colors{chartCounter}.xml"));
        }

        string? userShapesRelId = chartModel.UserShapesRelId;
        if (chartModel.UserShapes is { Count: > 0 } && string.IsNullOrEmpty(userShapesRelId))
        {
            string drawingPart = string.Create(CultureInfo.InvariantCulture, $"ppt/drawings/chartDrawing{chartCounter}.xml");
            pkg.AddXmlPart(drawingPart, XDocument.Parse(ChartStyleXmlWriter.BuildUserShapesXml(chartModel.UserShapes)), ChartStyleXmlWriter.DrawingContentType);
            userShapesRelId = pkg.AddRelationship(
                chartPart,
                ChartStyleXmlWriter.DrawingRelType,
                string.Create(CultureInfo.InvariantCulture, $"../drawings/chartDrawing{chartCounter}.xml"));
        }

        if (!string.Equals(extRelId, chartModel.EmbeddedWorkbookRelId, StringComparison.Ordinal) ||
            !string.Equals(userShapesRelId, chartModel.UserShapesRelId, StringComparison.Ordinal))
        {
            chartModel = WithCompanionRelIds(chartModel, extRelId, userShapesRelId);
        }

        pkg.AddXmlPart(
            chartPart,
            ChartXmlWriter.BuildChartSpaceXml(chartModel),
            "application/vnd.openxmlformats-officedocument.drawingml.chart+xml");
        string chartRid = pkg.AddRelationship(slidePart, RelChart, $"../charts/chart{chartCounter}.xml");

        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);
        long cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.WInches));
        long cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.HInches));
        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);

        return new XElement(P + "graphicFrame",
            new XElement(P + "nvGraphicFramePr",
                new XElement(P + "cNvPr",
                    new XAttribute("id", idStr),
                    new XAttribute("name", $"Chart {shapeId}")),
                new XElement(P + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr")),
            new XElement(P + "xfrm",
                new XElement(A + "off",
                    new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "ext",
                    new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "graphic",
                new XElement(A + "graphicData",
                    new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/chart"),
                    new XElement(C + "chart",
                        new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
                        new XAttribute(R + "id", chartRid)))));
    }

    public static XElement BuildConnector(SlideConnectorModel model, uint shapeId)
    {
        long x = OoxmlUnits.InchesToEmu(Math.Min(model.X1Inches, model.X2Inches));
        long y = OoxmlUnits.InchesToEmu(Math.Min(model.Y1Inches, model.Y2Inches));
        long cx = Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Abs(model.X2Inches - model.X1Inches)));
        long cy = Math.Max(0L, OoxmlUnits.InchesToEmu(Math.Abs(model.Y2Inches - model.Y1Inches)));

        var xfrm = new XElement(A + "xfrm");
        if (model.X2Inches < model.X1Inches)
        {
            xfrm.Add(new XAttribute("flipH", "1"));
        }

        if (model.Y2Inches < model.Y1Inches)
        {
            xfrm.Add(new XAttribute("flipV", "1"));
        }

        xfrm.Add(
            new XElement(A + "off",
                new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
            new XElement(A + "ext",
                new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))));

        SlideConnectorBuilder? adv = model.Advanced;
        string presetName = adv?.ResolvePresetName() ?? "straightConnector1";
        var ln = new XElement(A + "ln",
            new XAttribute("w", OoxmlUnits.PointsToEmu(model.WidthPt).ToString(CultureInfo.InvariantCulture)),
            new XElement(A + "solidFill",
                new XElement(A + "srgbClr", new XAttribute("val", model.ColorHex))));

        if (adv is not null && adv.DashStyleValue != DrawingLineDashStyle.Solid)
        {
            ln.Add(new XElement(A + "prstDash", new XAttribute("val", DrawingMlEnumMaps.ToDashString(adv.DashStyleValue))));
        }

        if (adv is not null && adv.HeadArrowKind != DrawingArrowHeadKind.None)
        {
            ln.Add(new XElement(A + "headEnd",
                new XAttribute("type", DrawingMlEnumMaps.ToArrowKindString(adv.HeadArrowKind)),
                new XAttribute("w", DrawingMlEnumMaps.ToArrowSizeString(adv.HeadArrowWidth)),
                new XAttribute("len", DrawingMlEnumMaps.ToArrowSizeString(adv.HeadArrowLength))));
        }

        if (adv is not null)
        {
            if (adv.TailArrowKind != DrawingArrowHeadKind.None)
            {
                ln.Add(new XElement(A + "tailEnd",
                    new XAttribute("type", DrawingMlEnumMaps.ToArrowKindString(adv.TailArrowKind)),
                    new XAttribute("w", DrawingMlEnumMaps.ToArrowSizeString(adv.TailArrowWidth)),
                    new XAttribute("len", DrawingMlEnumMaps.ToArrowSizeString(adv.TailArrowLength))));
            }
        }
        else if (model.EndArrow)
        {
            ln.Add(new XElement(A + "tailEnd", new XAttribute("type", "triangle")));
        }

        if (adv is not null)
        {
            PresentationCompletenessXmlWriter.ApplyExtendedLineProperties(
                ln, adv.CompoundLineKind, adv.CustomDashStops, adv.CapStyleValue, adv.JoinStyleValue);
        }

        var cNvCxnSpPr = new XElement(P + "cNvCxnSpPr");
        if (adv?.StartShapeId is uint stId)
        {
            cNvCxnSpPr.Add(new XElement(A + "stCxn",
                new XAttribute("id", stId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("idx", adv.StartSiteIndex.ToString(CultureInfo.InvariantCulture))));
        }

        if (adv?.EndShapeId is uint endId)
        {
            cNvCxnSpPr.Add(new XElement(A + "endCxn",
                new XAttribute("id", endId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("idx", adv.EndSiteIndex.ToString(CultureInfo.InvariantCulture))));
        }

        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);
        return new XElement(P + "cxnSp",
            new XElement(P + "nvCxnSpPr",
                new XElement(P + "cNvPr",
                    new XAttribute("id", idStr),
                    new XAttribute("name", $"Connector {idStr}")),
                cNvCxnSpPr,
                new XElement(P + "nvPr")),
            new XElement(P + "spPr",
                xfrm,
                new XElement(A + "prstGeom",
                    new XAttribute("prst", presetName),
                    new XElement(A + "avLst")),
                ln));
    }

    public static XElement BuildRichTextBox(
        SlideRichTextModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides)
    {
        SlideRichTextBuilder rt = model.RichText;
        string prst = rt.CornerRadiusPtValue is > 0.0 ? "roundRect" : "rect";
        XElement spPr = PresentationElementsWriter.BuildShapePr(
            model.XInches,
            model.YInches,
            model.WInches,
            model.HInches,
            prst,
            rt.FillColorHex,
            rt.BorderColorHex,
            rt.BorderWidthPtValue,
            rt.CornerRadiusPtValue,
            theme,
            SchemeColorHint.Surface,
            SchemeColorHint.General,
            rotationDegrees: rt.RotationDegrees,
            flipH: rt.FlipHorizontalValue,
            flipV: rt.FlipVerticalValue,
            extendedEffects: rt.ExtendedEffectsOptions);

        string anchor = rt.VAlignment switch
        {
            VerticalAlignment.Middle => "ctr",
            VerticalAlignment.Bottom => "b",
            _ => "t"
        };

        var plainParagraphs = new List<string>(rt.Paragraphs.Count);
        foreach (SlideRichParagraphBuilder para in rt.Paragraphs)
        {
            var sb = new StringBuilder();
            foreach (SlideRichRunBuilder run in para.Runs) sb.Append(run.Text);
            plainParagraphs.Add(sb.ToString());
        }

        XElement bodyPr = PresentationElementsWriter.BuildBodyPr(
            anchor,
            rt.HorizontalPaddingInches,
            rt.VerticalPaddingInches,
            rt.AutoFitEnabled,
            plainParagraphs,
            model.WInches,
            model.HInches,
            rt.DefaultFontSizePtValue,
            lineSpacing: 1.24,
            spaceAfterPt: 4.0,
            isBold: false,
            autoFitModeOverride: rt.AutoFitModeOverride,
            verticalText: rt.VerticalTextDirection,
            wordArtWarpPreset: rt.WordArtWarpPresetValue);
        PresentationCompletenessXmlWriter.ApplyExtendedBodyPr(bodyPr, rt.BodyLayoutOptions);

        var txBody = new XElement(P + "txBody",
            bodyPr,
            new XElement(A + "lstStyle"));

        int fieldCounter = 0;
        if (rt.Paragraphs.Count == 0)
        {
            txBody.Add(new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
        }
        else
        {
            foreach (SlideRichParagraphBuilder para in rt.Paragraphs)
            {
                txBody.Add(BuildRichParagraph(para, rt.DefaultFontSizePtValue, rt.DefaultTextColorHex, rt.DefaultFontFamilyName, theme, pkg, slidePart, totalSlides, shapeId, ref fieldCounter));
            }
        }

        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);
        var cNvPr = new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"RichTextBox {idStr}"));
        if (!string.IsNullOrWhiteSpace(rt.AltTextValue))
        {
            cNvPr.Add(new XAttribute("descr", OoxmlXmlSecurity.StripInvalidXmlChars(rt.AltTextValue)));
        }

        var cNvSpPr = new XElement(P + "cNvSpPr", new XAttribute("txBox", "1"));
        if (rt.LocksOptions is { HasAny: true } rtLocks)
        {
            cNvSpPr.Add(PresentationCompletenessXmlWriter.BuildLocksElement("spLocks", rtLocks));
        }

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                cNvPr,
                cNvSpPr,
                new XElement(P + "nvPr")),
            spPr,
            txBody);
    }

    internal static XElement BuildRichParagraph(
        SlideRichParagraphBuilder para,
        double defaultFontSizePt,
        string defaultTextColorHex,
        string? defaultFontFamilyName,
        PresentationThemeBuilder theme,
        OpcPackageWriter? pkg,
        string? slidePart,
        int totalSlides,
        uint shapeId,
        ref int fieldCounter)
    {
        var pPr = new XElement(A + "pPr",
            new XAttribute("algn", PresentationElementsWriter.ToDrawAlignment(para.Alignment)),
            new XAttribute("eaLnBrk", "1"),
            new XAttribute("hangingPunct", "1"));

        if (para.OutlineLevel > 0)
        {
            pPr.Add(new XAttribute("lvl", para.OutlineLevel.ToString(CultureInfo.InvariantCulture)));
        }

        bool hasBulletOrNumber = para.IsBullet || !string.IsNullOrEmpty(para.AutoNumberScheme);
        if (hasBulletOrNumber)
        {
            long marL = 274320L * (para.OutlineLevel + 1);
            pPr.Add(new XAttribute("marL", marL.ToString(CultureInfo.InvariantCulture)));
            pPr.Add(new XAttribute("indent", "-274320"));
        }
        else if (para.OutlineLevel > 0)
        {
            long marL = 274320L * para.OutlineLevel;
            pPr.Add(new XAttribute("marL", marL.ToString(CultureInfo.InvariantCulture)));
        }

        if (para.IsRightToLeft)
        {
            pPr.Add(new XAttribute("rtl", "1"));
        }

        if (para.LineSpacingMultiple.HasValue)
        {
            int pct = (int)Math.Round(para.LineSpacingMultiple.Value * 100000.0);
            pPr.Add(new XElement(A + "lnSpc",
                new XElement(A + "spcPct", new XAttribute("val", pct.ToString(CultureInfo.InvariantCulture)))));
        }

        if (para.SpaceBeforePtValue.HasValue)
        {
            pPr.Add(new XElement(A + "spcBef",
                new XElement(A + "spcPts", new XAttribute("val",
                    OoxmlUnits.PointsToHundredthPoints(para.SpaceBeforePtValue.Value).ToString(CultureInfo.InvariantCulture)))));
        }

        if (para.SpaceAfterPtValue.HasValue)
        {
            pPr.Add(new XElement(A + "spcAft",
                new XElement(A + "spcPts", new XAttribute("val",
                    OoxmlUnits.PointsToHundredthPoints(para.SpaceAfterPtValue.Value).ToString(CultureInfo.InvariantCulture)))));
        }

        if (!string.IsNullOrEmpty(para.AutoNumberScheme))
        {
            pPr.Add(new XElement(A + "buClr",
                PresentationSchemeColorHelper.BuildColorElement(theme.PrimaryColorHex, theme, SchemeColorHint.Accent)));
            var autoNum = new XElement(A + "buAutoNum", new XAttribute("type", OoxmlXmlSecurity.StripInvalidXmlChars(para.AutoNumberScheme)));
            if (para.AutoNumberStartAt > 1)
            {
                autoNum.Add(new XAttribute("startAt", para.AutoNumberStartAt.ToString(CultureInfo.InvariantCulture)));
            }

            pPr.Add(autoNum);
        }
        else if (para.IsBullet)
        {
            string safeBullet = OoxmlXmlSecurity.StripInvalidXmlChars(para.BulletChar);
            if (safeBullet.Length == 0) safeBullet = "\u2022";
            pPr.Add(new XElement(A + "buClr",
                PresentationSchemeColorHelper.BuildColorElement(theme.PrimaryColorHex, theme, SchemeColorHint.Accent)));
            pPr.Add(new XElement(A + "buChar", new XAttribute("char", safeBullet)));
        }

        PresentationCompletenessXmlWriter.AppendTabStopList(pPr, para.TabStops);

        var pElem = new XElement(A + "p", pPr);
        double lastFontSize = defaultFontSizePt;
        string lastLang = "en-US";
        string defaultLinkHex = theme.SourceTheme?.Colors.Hyperlink ?? theme.PrimaryColorHex;

        foreach (SlideRichRunBuilder run in para.Runs)
        {
            double pt = run.FontSizePtValue ?? defaultFontSizePt;
            lastFontSize = pt;
            string sz = OoxmlUnits.PointsToHundredthPoints(pt).ToString(CultureInfo.InvariantCulture);
            string font = run.FontFamilyName ?? defaultFontFamilyName ?? theme.BodyFontName;
            string color = run.TextColorHex ?? (run.LinkTarget is not null ? defaultLinkHex : defaultTextColorHex);
            bool underline = run.UnderlineOverride ?? (run.LinkTarget is not null);
            bool isHeading = string.Equals(font, theme.HeadingFontName, StringComparison.OrdinalIgnoreCase) &&
                (!string.Equals(theme.HeadingFontName, theme.BodyFontName, StringComparison.OrdinalIgnoreCase) ||
                 (run.IsBold && pt >= 22.0));

            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(run.Text)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);
            lastLang = lang;
            ResolvedActionLink? resolvedClick = ResolveActionLink(run.LinkTarget, pkg, slidePart, totalSlides);
            ResolvedActionLink? resolvedHover = ResolveActionLink(run.HoverLinkTarget, pkg, slidePart, totalSlides);
            SchemeColorHint hint = resolvedClick.HasValue ? SchemeColorHint.Hyperlink : SchemeColorHint.Text;

            if (!string.IsNullOrEmpty(run.FieldType))
            {
                fieldCounter++;
                string fldId = DrawingMlEnumMaps.CreateDeterministicGuid($"fld-{slidePart}-{shapeId}-{fieldCounter}-{run.FieldType}");
                XElement fldRPr = PresentationElementsWriter.BuildRunPr(
                    sz, run.IsBold, run.IsItalic, color, font, theme.EastAsiaFontName,
                    underline: underline, lang: lang, theme: theme, colorHint: hint, isHeading: isHeading,
                    strikethrough: run.IsStrikethrough, doubleStrikethrough: run.IsDoubleStrikethrough,
                    baselinePermille: run.BaselinePermilleValue, clickLink: resolvedClick, hoverLink: resolvedHover);
                PresentationCompletenessXmlWriter.ApplyExtendedRunPr(fldRPr, run.ExtraFormatting);
                pElem.Add(new XElement(A + "fld",
                    new XAttribute("id", fldId),
                    new XAttribute("type", OoxmlXmlSecurity.StripInvalidXmlChars(run.FieldType)),
                    fldRPr,
                    PresentationElementsWriter.BuildTextElement(clean)));
                continue;
            }

            string[] segments = clean.Split('\n');
            for (int segIdx = 0; segIdx < segments.Length; segIdx++)
            {
                if (segIdx > 0)
                {
                    pElem.Add(new XElement(A + "br",
                        new XElement(A + "rPr", new XAttribute("lang", lang), new XAttribute("sz", sz))));
                }

                string seg = segments[segIdx];
                if (seg.Length == 0 && segments.Length > 1)
                {
                    continue;
                }

                XElement rPr = PresentationElementsWriter.BuildRunPr(
                    sz, run.IsBold, run.IsItalic, color, font, theme.EastAsiaFontName,
                    underline: underline, lang: lang, theme: theme, colorHint: hint, isHeading: isHeading,
                    strikethrough: run.IsStrikethrough, doubleStrikethrough: run.IsDoubleStrikethrough,
                    baselinePermille: run.BaselinePermilleValue, clickLink: resolvedClick, hoverLink: resolvedHover);
                PresentationCompletenessXmlWriter.ApplyExtendedRunPr(rPr, run.ExtraFormatting);

                pElem.Add(new XElement(A + "r", rPr, PresentationElementsWriter.BuildTextElement(seg)));
            }
        }

        string endSz = OoxmlUnits.PointsToHundredthPoints(lastFontSize).ToString(CultureInfo.InvariantCulture);
        pElem.Add(new XElement(A + "endParaRPr", new XAttribute("lang", lastLang), new XAttribute("sz", endSz)));
        return pElem;
    }

    private static OoxmlChartModel WithCompanionRelIds(OoxmlChartModel m, string? embeddedWorkbookRelId, string? userShapesRelId) => new()
    {
        ChartType = m.ChartType,
        SecondaryChartType = m.SecondaryChartType,
        Title = m.Title,
        Categories = m.Categories,
        CategoryFormulaRef = m.CategoryFormulaRef,
        Series = m.Series,
        SecondarySeries = m.SecondarySeries,
        LegendPosition = m.LegendPosition,
        LegendOverlay = m.LegendOverlay,
        CategoryAxis = m.CategoryAxis,
        ValueAxis = m.ValueAxis,
        SecondaryValueAxis = m.SecondaryValueAxis,
        ShowDataLabels = m.ShowDataLabels,
        DataLabelsShowPercent = m.DataLabelsShowPercent,
        DataLabelsShowCategory = m.DataLabelsShowCategory,
        HoleSizePercent = m.HoleSizePercent,
        ScatterStyle = m.ScatterStyle,
        RadarStyle = m.RadarStyle,
        BubbleScalePercent = m.BubbleScalePercent,
        PaletteColors = m.PaletteColors,
        EmbeddedWorkbookRelId = embeddedWorkbookRelId,
        EmbeddedWorkbookAutoUpdate = m.EmbeddedWorkbookAutoUpdate,
        View3D = m.View3D,
        PivotSourceName = m.PivotSourceName,
        PivotSourceFormatId = m.PivotSourceFormatId,
        IncludeStyleParts = m.IncludeStyleParts,
        OfPieSplitPosition = m.OfPieSplitPosition,
        UserShapes = m.UserShapes,
        UserShapesRelId = userShapesRelId
    };
}
