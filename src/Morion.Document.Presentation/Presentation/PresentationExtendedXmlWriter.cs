using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Presentation;

/// <summary>
/// ECMA-376 and Office 2016–365 XML writers for extended PresentationML features:
/// custom masters/layouts, placeholder bindings, <c>a:themeOverride</c>, full <c>a:fmtScheme</c>,
/// 9-level <c>p:txStyles</c>, SmartArt (<c>dgm:*</c>), Extended Charts (<c>cx:*</c>),
/// 3D shapes (<c>a:scene3d</c>/<c>a:sp3d</c>), embedded fonts (<c>p:embeddedFontLst</c>),
/// and embedded OLE objects (<c>p:oleObj</c>).
/// </summary>
internal static class PresentationExtendedXmlWriter
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;

    internal const string RelThemeOverride = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/themeOverride";
    internal const string CtThemeOverride = "application/vnd.openxmlformats-officedocument.themeOverride+xml";
    internal const string RelFont = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/font";
    internal const string CtFontData = "application/x-fontdata";
    internal const string CtFontTtf = "application/x-font-ttf";
    internal const string CtFontOdttf = "application/vnd.openxmlformats-officedocument.obfuscatedFont";
    internal const string RelOleObject = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject";
    internal const string CtOleObject = "application/vnd.openxmlformats-officedocument.oleObject";
    internal const string DiagramGraphicUri = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
    internal const string OleGraphicUri = "http://schemas.openxmlformats.org/presentationml/2006/ole";

    private static readonly string[] ThemeColorSlotOrder =
    [
        "dk1", "lt1", "dk2", "lt2",
        "accent1", "accent2", "accent3", "accent4", "accent5", "accent6",
        "hlink", "folHlink"
    ];

    private static readonly byte[] MinimalPreviewPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x60, 0x90, 0xC8, 0xF8,
        0x0F, 0x00, 0x02, 0x88, 0x01, 0x80, 0x71, 0x26,
        0x98, 0x4B, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45,
        0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    public static XElement BuildFullFormatScheme(string name = "MorionFluentFmt")
    {
        return new XElement(A + "fmtScheme",
            new XAttribute("name", name),
            new XElement(A + "fillStyleLst",
                new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr"))),
                new XElement(A + "gradFill",
                    new XAttribute("rotWithShape", "1"),
                    new XElement(A + "gsLst",
                        new XElement(A + "gs", new XAttribute("pos", "0"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "lumMod", new XAttribute("val", "110000")),
                                new XElement(A + "satMod", new XAttribute("val", "105000")),
                                new XElement(A + "tint", new XAttribute("val", "67000")))),
                        new XElement(A + "gs", new XAttribute("pos", "50000"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "lumMod", new XAttribute("val", "105000")),
                                new XElement(A + "satMod", new XAttribute("val", "103000")),
                                new XElement(A + "tint", new XAttribute("val", "73000")))),
                        new XElement(A + "gs", new XAttribute("pos", "100000"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "lumMod", new XAttribute("val", "105000")),
                                new XElement(A + "satMod", new XAttribute("val", "109000")),
                                new XElement(A + "tint", new XAttribute("val", "81000"))))),
                    new XElement(A + "lin", new XAttribute("ang", "5400000"), new XAttribute("scaled", "0"))),
                new XElement(A + "gradFill",
                    new XAttribute("rotWithShape", "1"),
                    new XElement(A + "gsLst",
                        new XElement(A + "gs", new XAttribute("pos", "0"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "satMod", new XAttribute("val", "103000")),
                                new XElement(A + "lumMod", new XAttribute("val", "102000")),
                                new XElement(A + "tint", new XAttribute("val", "94000")))),
                        new XElement(A + "gs", new XAttribute("pos", "100000"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "shade", new XAttribute("val", "85000")),
                                new XElement(A + "satMod", new XAttribute("val", "120000"))))),
                    new XElement(A + "lin", new XAttribute("ang", "5400000"), new XAttribute("scaled", "0")))),
            new XElement(A + "lnStyleLst",
                BuildThemeLine("6350", "flat", "sng", "ctr", "95000"),
                BuildThemeLine("12700", "flat", "sng", "ctr", null),
                BuildThemeLine("19050", "flat", "sng", "ctr", null)),
            new XElement(A + "effectStyleLst",
                new XElement(A + "effectStyle", new XElement(A + "effectLst")),
                new XElement(A + "effectStyle",
                    new XElement(A + "effectLst",
                        new XElement(A + "outerShdw",
                            new XAttribute("blurRad", "57150"),
                            new XAttribute("dist", "19050"),
                            new XAttribute("dir", "5400000"),
                            new XAttribute("algn", "ctr"),
                            new XAttribute("rotWithShape", "0"),
                            new XElement(A + "srgbClr", new XAttribute("val", "000000"),
                                new XElement(A + "alpha", new XAttribute("val", "63000")))))),
                new XElement(A + "effectStyle",
                    new XElement(A + "effectLst",
                        new XElement(A + "outerShdw",
                            new XAttribute("blurRad", "76200"),
                            new XAttribute("dist", "38100"),
                            new XAttribute("dir", "5400000"),
                            new XAttribute("algn", "ctr"),
                            new XAttribute("rotWithShape", "0"),
                            new XElement(A + "srgbClr", new XAttribute("val", "000000"),
                                new XElement(A + "alpha", new XAttribute("val", "40000"))))))),
            new XElement(A + "bgFillStyleLst",
                new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr"))),
                new XElement(A + "solidFill",
                    new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                        new XElement(A + "tint", new XAttribute("val", "95000")),
                        new XElement(A + "satMod", new XAttribute("val", "170000")))),
                new XElement(A + "gradFill",
                    new XAttribute("rotWithShape", "1"),
                    new XElement(A + "gsLst",
                        new XElement(A + "gs", new XAttribute("pos", "0"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "tint", new XAttribute("val", "93000")),
                                new XElement(A + "satMod", new XAttribute("val", "150000")))),
                        new XElement(A + "gs", new XAttribute("pos", "100000"),
                            new XElement(A + "schemeClr", new XAttribute("val", "phClr"),
                                new XElement(A + "shade", new XAttribute("val", "90000")),
                                new XElement(A + "satMod", new XAttribute("val", "120000"))))),
                    new XElement(A + "lin", new XAttribute("ang", "5400000"), new XAttribute("scaled", "0")))));
    }

    public static XElement BuildNineLevelTextStyles(double titlePt = 32.0, double bodyLevel1Pt = 18.0)
    {
        var titleStyle = new XElement(P + "titleStyle");
        var bodyStyle = new XElement(P + "bodyStyle");
        var otherStyle = new XElement(P + "otherStyle",
            new XElement(A + "defPPr",
                new XElement(A + "defRPr", new XAttribute("lang", "en-US"))));

        int titleSzBase = Math.Max(1400, (int)Math.Round(titlePt * 100.0));
        int bodySzBase = Math.Max(1000, (int)Math.Round(bodyLevel1Pt * 100.0));

        for (int lvl = 1; lvl <= 9; lvl++)
        {
            string tag = string.Create(CultureInfo.InvariantCulture, $"lvl{lvl}pPr");
            int titleSz = Math.Max(1200, titleSzBase - ((lvl - 1) * 200));
            int bodySz = Math.Max(1000, bodySzBase - ((lvl - 1) * 100));
            long marL = 274320L * lvl;

            titleStyle.Add(new XElement(A + tag,
                new XAttribute("algn", "l"),
                new XAttribute("eaLnBrk", "1"),
                new XAttribute("hangingPunct", "1"),
                new XElement(A + "defRPr",
                    new XAttribute("sz", titleSz.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("kern", "1200"),
                    new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"))),
                    new XElement(A + "latin", new XAttribute("typeface", "+mj-lt")),
                    new XElement(A + "ea", new XAttribute("typeface", "+mj-ea")),
                    new XElement(A + "cs", new XAttribute("typeface", "+mj-cs")))));

            bodyStyle.Add(new XElement(A + tag,
                new XAttribute("marL", marL.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("indent", "-274320"),
                new XAttribute("algn", "l"),
                new XAttribute("eaLnBrk", "1"),
                new XAttribute("hangingPunct", "1"),
                new XElement(A + "defRPr",
                    new XAttribute("sz", bodySz.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("kern", "1200"),
                    new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"))),
                    new XElement(A + "latin", new XAttribute("typeface", "+mn-lt")),
                    new XElement(A + "ea", new XAttribute("typeface", "+mn-ea")),
                    new XElement(A + "cs", new XAttribute("typeface", "+mn-cs")))));

            otherStyle.Add(new XElement(A + tag,
                new XAttribute("marL", (457200L * (lvl - 1)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("algn", "l"),
                new XAttribute("eaLnBrk", "1"),
                new XAttribute("hangingPunct", "1"),
                new XElement(A + "defRPr",
                    new XAttribute("sz", bodySz.ToString(CultureInfo.InvariantCulture)),
                    new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "tx1"))),
                    new XElement(A + "latin", new XAttribute("typeface", "+mn-lt")),
                    new XElement(A + "ea", new XAttribute("typeface", "+mn-ea")),
                    new XElement(A + "cs", new XAttribute("typeface", "+mn-cs")))));
        }

        return new XElement(P + "txStyles", titleStyle, bodyStyle, otherStyle);
    }

    public static XDocument BuildCustomSlideMasterXml(
        IReadOnlyList<string> layoutRelIds,
        CustomSlideMasterBuilder? customMaster,
        PresentationHeaderFooterOptions? headerFooter = null)
    {
        var layoutIdLst = new XElement(P + "sldLayoutIdLst");
        for (int i = 0; i < layoutRelIds.Count; i++)
        {
            uint layoutId = (uint)(2147483649u + i);
            layoutIdLst.Add(new XElement(P + "sldLayoutId",
                new XAttribute("id", layoutId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(R + "id", layoutRelIds[i])));
        }

        XElement bgEl = !string.IsNullOrEmpty(customMaster?.BackgroundColorHex)
            ? new XElement(P + "bg",
                new XElement(P + "bgPr",
                    new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", customMaster.BackgroundColorHex))),
                    new XElement(A + "effectLst")))
            : new XElement(P + "bg",
                new XElement(P + "bgRef",
                    new XAttribute("idx", "1001"),
                    new XElement(A + "schemeClr", new XAttribute("val", "bg1"))));

        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        if (customMaster is { MasterPlaceholders.Count: > 0 })
        {
            uint id = 2;
            foreach (SlidePlaceholderDefinition ph in customMaster.MasterPlaceholders)
            {
                spTree.Add(BuildPlaceholderDefinitionShape(id++, ph));
            }
        }

        var cSld = new XElement(P + "cSld");
        if (!string.IsNullOrWhiteSpace(customMaster?.MasterName))
        {
            cSld.Add(new XAttribute("name", customMaster.MasterName));
        }

        cSld.Add(bgEl, spTree);

        var root = new XElement(P + "sldMaster",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            cSld,
            PresentationSupportXmlWriter.BuildColorMap(),
            layoutIdLst);
        if (headerFooter is not null)
        {
            root.Add(PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter));
        }

        root.Add(BuildNineLevelTextStyles(
            customMaster?.TitleFontSizePtValue ?? 32.0,
            customMaster?.BodyLevel1FontSizePtValue ?? 18.0));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildCustomSlideLayoutXml(CustomSlideLayoutBuilder layout, PresentationHeaderFooterOptions? headerFooter = null)
    {
        XElement spTree = PresentationSupportXmlWriter.BuildEmptyShapeTree();
        uint id = 2;
        foreach (SlidePlaceholderDefinition ph in layout.Placeholders)
        {
            spTree.Add(BuildPlaceholderDefinitionShape(id++, ph));
        }

        var cSld = new XElement(P + "cSld", new XAttribute("name", layout.LayoutName));
        if (!string.IsNullOrEmpty(layout.BackgroundColorHex))
        {
            cSld.Add(new XElement(P + "bg",
                new XElement(P + "bgPr",
                    new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", layout.BackgroundColorHex))),
                    new XElement(A + "effectLst"))));
        }

        cSld.Add(spTree);

        var root = new XElement(P + "sldLayout",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XAttribute("type", layout.LayoutTypeCode),
            new XAttribute("preserve", "1"),
            cSld,
            new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));
        if (headerFooter is not null)
        {
            root.Add(PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildThemeOverrideXml(SlideThemeOverrideBuilder ovr, PresentationThemeBuilder baseTheme)
    {
        var root = new XElement(A + "themeOverride",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName));

        if (ovr.HasColorOverrides)
        {
            var clrScheme = new XElement(A + "clrScheme", new XAttribute("name", ovr.SchemeNameValue));
            foreach (string slot in ThemeColorSlotOrder)
            {
                string hex = ovr.ColorSlots.TryGetValue(slot, out string? custom)
                    ? custom
                    : ResolveDefaultSlotHex(slot, baseTheme);
                clrScheme.Add(new XElement(A + slot, new XElement(A + "srgbClr", new XAttribute("val", hex))));
            }

            root.Add(clrScheme);
        }

        if (ovr.HasFontOverrides)
        {
            string maj = ovr.MajorFontName ?? baseTheme.HeadingFontName;
            string min = ovr.MinorFontName ?? baseTheme.BodyFontName;
            string ea = ovr.EastAsiaFontName ?? baseTheme.EastAsiaFontName;
            root.Add(new XElement(A + "fontScheme",
                new XAttribute("name", ovr.SchemeNameValue),
                new XElement(A + "majorFont",
                    new XElement(A + "latin", new XAttribute("typeface", maj)),
                    new XElement(A + "ea", new XAttribute("typeface", ea)),
                    new XElement(A + "cs", new XAttribute("typeface", maj))),
                new XElement(A + "minorFont",
                    new XElement(A + "latin", new XAttribute("typeface", min)),
                    new XElement(A + "ea", new XAttribute("typeface", ea)),
                    new XElement(A + "cs", new XAttribute("typeface", min)))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XElement BuildPlaceholderContentShape(
        SlidePlaceholderContentModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides)
    {
        var phEl = new XElement(P + "ph", new XAttribute("type", model.PlaceholderType));
        if (!string.IsNullOrEmpty(model.PlaceholderIndex))
        {
            phEl.Add(new XAttribute("idx", model.PlaceholderIndex));
        }

        XElement txBody;
        if (model.RichText is not null)
        {
            var bodyPr = new XElement(A + "bodyPr");
            if (!string.IsNullOrWhiteSpace(model.RichText.WordArtWarpPresetValue))
            {
                bodyPr.Add(new XElement(A + "prstTxWarp",
                    new XAttribute("prst", model.RichText.WordArtWarpPresetValue),
                    new XElement(A + "avLst")));
            }

            txBody = new XElement(P + "txBody", bodyPr, new XElement(A + "lstStyle"));
            int fieldCounter = 0;
            foreach (SlideRichParagraphBuilder p in model.RichText.Paragraphs)
            {
                txBody.Add(PresentationAdvancedWriter.BuildRichParagraph(
                    p,
                    model.RichText.DefaultFontSizePtValue,
                    model.RichText.DefaultTextColorHex,
                    model.RichText.DefaultFontFamilyName,
                    theme,
                    pkg,
                    slidePart,
                    totalSlides,
                    shapeId,
                    ref fieldCounter));
            }
        }
        else
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(model.PlainText ?? string.Empty);
            string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);
            var bodyPr = new XElement(A + "bodyPr");
            if (!string.IsNullOrWhiteSpace(model.TextStyle?.WordArtWarpPresetValue))
            {
                bodyPr.Add(new XElement(A + "prstTxWarp",
                    new XAttribute("prst", model.TextStyle.WordArtWarpPresetValue),
                    new XElement(A + "avLst")));
            }

            XElement rPr = model.TextStyle is not null
                ? PresentationElementsWriter.BuildRunPr(
                    OoxmlUnits.PointsToHundredthPoints(model.TextStyle.FontSizePtValue).ToString(CultureInfo.InvariantCulture),
                    model.TextStyle.IsBold,
                    model.TextStyle.IsItalic,
                    model.TextStyle.TextColorHex,
                    model.TextStyle.FontFamilyName ?? theme.BodyFontName,
                    theme.EastAsiaFontName,
                    lang: lang,
                    theme: theme)
                : new XElement(A + "rPr", new XAttribute("lang", lang));

            txBody = new XElement(P + "txBody",
                bodyPr,
                new XElement(A + "lstStyle"),
                new XElement(A + "p",
                    new XElement(A + "r", rPr, PresentationElementsWriter.BuildTextElement(clean)),
                    new XElement(A + "endParaRPr", new XAttribute("lang", lang))));
        }

        string idStr = shapeId.ToString(CultureInfo.InvariantCulture);
        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Placeholder {model.PlaceholderType} {idStr}")),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr", phEl)),
            new XElement(P + "spPr"),
            txBody);
    }

    public static XElement BuildExtendedChartGraphicFrame(
        SlideExtendedChartModel model,
        uint shapeId,
        OpcPackageWriter pkg,
        string slidePart,
        ref int chartExCounter)
    {
        chartExCounter++;
        string partPath = string.Create(CultureInfo.InvariantCulture, $"ppt/charts/chartEx{chartExCounter}.xml");
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model.Chart);
        pkg.AddXmlPart(partPath, XDocument.Parse(xml), ExtendedChartXmlWriter.ChartExContentType);
        string rid = pkg.AddRelationship(
            slidePart,
            ExtendedChartXmlWriter.ChartExRelType,
            string.Create(CultureInfo.InvariantCulture, $"../charts/chartEx{chartExCounter}.xml"));

        return WrapGraphicFrame(
            shapeId,
            $"Extended Chart {shapeId}",
            model.XInches,
            model.YInches,
            model.WInches,
            model.HInches,
            ExtendedChartXmlWriter.ChartExNamespace,
            new XElement(Cx + "chart",
                new XAttribute(XNamespace.Xmlns + "cx", Cx.NamespaceName),
                new XAttribute(R + "id", rid)),
            lockNoGrp: true);
    }

    public static XElement BuildSmartArtGraphicFrame(
        SlideSmartArtModel model,
        uint shapeId,
        OpcPackageWriter pkg,
        string slidePart,
        ref int diagramCounter)
    {
        diagramCounter++;
        int n = diagramCounter;
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model.Diagram);

        string dataPart = string.Create(CultureInfo.InvariantCulture, $"ppt/diagrams/data{n}.xml");
        string layoutPart = string.Create(CultureInfo.InvariantCulture, $"ppt/diagrams/layout{n}.xml");
        string colorsPart = string.Create(CultureInfo.InvariantCulture, $"ppt/diagrams/colors{n}.xml");
        string stylePart = string.Create(CultureInfo.InvariantCulture, $"ppt/diagrams/quickStyle{n}.xml");
        string drawingPart = string.Create(CultureInfo.InvariantCulture, $"ppt/diagrams/drawing{n}.xml");

        pkg.AddXmlPart(dataPart, XDocument.Parse(parts.DataXml), SmartArtXmlCodec.DataContentType);
        pkg.AddXmlPart(layoutPart, XDocument.Parse(parts.LayoutXml), SmartArtXmlCodec.LayoutContentType);
        pkg.AddXmlPart(colorsPart, XDocument.Parse(parts.ColorsXml), SmartArtXmlCodec.ColorsContentType);
        pkg.AddXmlPart(stylePart, XDocument.Parse(parts.QuickStyleXml), SmartArtXmlCodec.QuickStyleContentType);
        pkg.AddXmlPart(drawingPart, XDocument.Parse(parts.DrawingXml), SmartArtXmlCodec.DrawingContentType);

        string dmRid = pkg.AddRelationship(slidePart, SmartArtXmlCodec.DataRelType, string.Create(CultureInfo.InvariantCulture, $"../diagrams/data{n}.xml"));
        string loRid = pkg.AddRelationship(slidePart, SmartArtXmlCodec.LayoutRelType, string.Create(CultureInfo.InvariantCulture, $"../diagrams/layout{n}.xml"));
        string csRid = pkg.AddRelationship(slidePart, SmartArtXmlCodec.ColorsRelType, string.Create(CultureInfo.InvariantCulture, $"../diagrams/colors{n}.xml"));
        string qsRid = pkg.AddRelationship(slidePart, SmartArtXmlCodec.QuickStyleRelType, string.Create(CultureInfo.InvariantCulture, $"../diagrams/quickStyle{n}.xml"));
        _ = pkg.AddRelationship(slidePart, SmartArtXmlCodec.DrawingRelType, string.Create(CultureInfo.InvariantCulture, $"../diagrams/drawing{n}.xml"));

        return WrapGraphicFrame(
            shapeId,
            $"SmartArt Diagram {shapeId}",
            model.XInches,
            model.YInches,
            model.WInches,
            model.HInches,
            DiagramGraphicUri,
            new XElement(Dgm + "relIds",
                new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
                new XAttribute(R + "dm", dmRid),
                new XAttribute(R + "lo", loRid),
                new XAttribute(R + "qs", qsRid),
                new XAttribute(R + "cs", csRid)),
            lockNoGrp: false);
    }

    public static XElement BuildOleObjectGraphicFrame(
        SlideOleObjectModel model,
        uint shapeId,
        uint previewShapeId,
        OpcPackageWriter pkg,
        string slidePart,
        ref int oleCounter,
        ref int mediaCounter)
    {
        oleCounter++;
        string olePart = string.Create(CultureInfo.InvariantCulture, $"ppt/embeddings/oleObject{oleCounter}.bin");
        pkg.AddBinaryPart(olePart, model.ObjectBytes);
        pkg.AddOverrideContentType(olePart, CtOleObject);
        string oleRid = pkg.AddRelationship(
            slidePart,
            RelOleObject,
            string.Create(CultureInfo.InvariantCulture, $"../embeddings/oleObject{oleCounter}.bin"));

        mediaCounter++;
        byte[] previewBytes = model.PreviewImageBytes ?? MinimalPreviewPng;
        OoxmlImageInfo previewInfo = OoxmlImageHelper.Inspect(previewBytes);
        string previewPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.{previewInfo.Extension}");
        pkg.AddBinaryPart(previewPath, previewBytes, previewInfo.Extension, previewInfo.ContentType);
        string previewRid = pkg.AddRelationship(
            slidePart,
            PresentationEnterpriseXmlWriter.RelImage,
            string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.{previewInfo.Extension}"));

        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);
        long cx = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.WInches));
        long cy = Math.Max(91440L, OoxmlUnits.InchesToEmu(model.HInches));

        var oleObj = new XElement(P + "oleObj",
            new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(model.Name)),
            new XAttribute(R + "id", oleRid),
            new XAttribute("imgW", cx.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("imgH", cy.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("progId", OoxmlXmlSecurity.StripInvalidXmlChars(model.ProgId)));
        if (model.ShowAsIcon)
        {
            oleObj.Add(new XAttribute("showAsIcon", "1"));
        }

        oleObj.Add(
            new XElement(P + "embed"),
            new XElement(P + "pic",
                new XElement(P + "nvPicPr",
                    new XElement(P + "cNvPr",
                        new XAttribute("id", previewShapeId.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(model.Name) + " Preview")),
                    new XElement(P + "cNvPicPr"),
                    new XElement(P + "nvPr")),
                new XElement(P + "blipFill",
                    new XElement(A + "blip", new XAttribute(R + "embed", previewRid)),
                    new XElement(A + "stretch", new XElement(A + "fillRect"))),
                new XElement(P + "spPr",
                    new XElement(A + "xfrm",
                        new XElement(A + "off", new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                        new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
                    new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")))));

        return WrapGraphicFrame(
            shapeId,
            OoxmlXmlSecurity.StripInvalidXmlChars(model.Name),
            model.XInches,
            model.YInches,
            model.WInches,
            model.HInches,
            OleGraphicUri,
            oleObj,
            lockNoGrp: false);
    }

    public static XElement BuildEmbeddedFontListElement(
        IReadOnlyList<SlideEmbeddedFontModel> fonts,
        OpcPackageWriter pkg)
    {
        var byTypeface = new Dictionary<string, Dictionary<SlideEmbeddedFontStyle, string>>(StringComparer.OrdinalIgnoreCase);
        var orderedTypefaces = new List<string>();
        int fontCounter = 0;

        foreach (SlideEmbeddedFontModel font in fonts)
        {
            fontCounter++;
            string partPath = string.Create(CultureInfo.InvariantCulture, $"ppt/fonts/font{fontCounter}.{font.Extension}");
            pkg.AddBinaryPart(partPath, font.FontBytes);
            pkg.AddOverrideContentType(partPath, font.ContentType);
            string rid = pkg.AddTrustedRelationship(
                "ppt/_rels/presentation.xml.rels",
                RelFont,
                string.Create(CultureInfo.InvariantCulture, $"fonts/font{fontCounter}.{font.Extension}"));

            if (!byTypeface.TryGetValue(font.Typeface, out Dictionary<SlideEmbeddedFontStyle, string>? slotMap))
            {
                slotMap = new Dictionary<SlideEmbeddedFontStyle, string>();
                byTypeface[font.Typeface] = slotMap;
                orderedTypefaces.Add(font.Typeface);
            }

            slotMap[font.Style] = rid;
        }

        var list = new XElement(P + "embeddedFontLst");
        foreach (string typeface in orderedTypefaces)
        {
            Dictionary<SlideEmbeddedFontStyle, string> slots = byTypeface[typeface];
            var ef = new XElement(P + "embeddedFont",
                new XElement(P + "font", new XAttribute("typeface", OoxmlXmlSecurity.StripInvalidXmlChars(typeface))));
            if (slots.TryGetValue(SlideEmbeddedFontStyle.Regular, out string? reg))
                ef.Add(new XElement(P + "regular", new XAttribute(R + "id", reg)));
            if (slots.TryGetValue(SlideEmbeddedFontStyle.Bold, out string? bold))
                ef.Add(new XElement(P + "bold", new XAttribute(R + "id", bold)));
            if (slots.TryGetValue(SlideEmbeddedFontStyle.Italic, out string? italic))
                ef.Add(new XElement(P + "italic", new XAttribute(R + "id", italic)));
            if (slots.TryGetValue(SlideEmbeddedFontStyle.BoldItalic, out string? bi))
                ef.Add(new XElement(P + "boldItalic", new XAttribute(R + "id", bi)));
            list.Add(ef);
        }

        return list;
    }

    public static XElement BuildScene3DElement(SlideShape3DOptions opts) =>
        new(A + "scene3d",
            new XElement(A + "camera", new XAttribute("prst", opts.CameraPresetValue)),
            new XElement(A + "lightRig",
                new XAttribute("rig", opts.LightRigPresetValue),
                new XAttribute("dir", opts.LightDirectionValue)));

    public static XElement BuildShape3DElement(SlideShape3DOptions opts)
    {
        var sp3d = new XElement(A + "sp3d");
        if (opts.ExtrusionHeightPtValue.HasValue)
            sp3d.Add(new XAttribute("extrusionH", OoxmlUnits.PointsToEmu(opts.ExtrusionHeightPtValue.Value).ToString(CultureInfo.InvariantCulture)));
        if (opts.ContourWidthPtValue.HasValue)
            sp3d.Add(new XAttribute("contourW", OoxmlUnits.PointsToEmu(opts.ContourWidthPtValue.Value).ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrEmpty(opts.MaterialPresetValue))
            sp3d.Add(new XAttribute("prstMaterial", opts.MaterialPresetValue));

        if (opts.TopBevelSpec is { } top)
        {
            sp3d.Add(new XElement(A + "bevelT",
                new XAttribute("w", OoxmlUnits.PointsToEmu(top.WidthPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("h", OoxmlUnits.PointsToEmu(top.HeightPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("prst", top.Preset)));
        }

        if (opts.BottomBevelSpec is { } bot)
        {
            sp3d.Add(new XElement(A + "bevelB",
                new XAttribute("w", OoxmlUnits.PointsToEmu(bot.WidthPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("h", OoxmlUnits.PointsToEmu(bot.HeightPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("prst", bot.Preset)));
        }

        if (!string.IsNullOrEmpty(opts.ExtrusionColorHexValue))
        {
            sp3d.Add(new XElement(A + "extrusionClr",
                new XElement(A + "srgbClr", new XAttribute("val", opts.ExtrusionColorHexValue))));
        }

        if (!string.IsNullOrEmpty(opts.ContourColorHexValue))
        {
            sp3d.Add(new XElement(A + "contourClr",
                new XElement(A + "srgbClr", new XAttribute("val", opts.ContourColorHexValue))));
        }

        return sp3d;
    }

    private static XElement BuildPlaceholderDefinitionShape(uint id, SlidePlaceholderDefinition ph)
    {
        var phEl = new XElement(P + "ph", new XAttribute("type", ph.PlaceholderType));
        if (!string.IsNullOrEmpty(ph.PlaceholderIndex))
            phEl.Add(new XAttribute("idx", ph.PlaceholderIndex));

        var lstStyle = new XElement(A + "lstStyle");
        if (ph.DefaultFontSizePt.HasValue || !string.IsNullOrEmpty(ph.DefaultTextColorHex))
        {
            var defRPr = new XElement(A + "defRPr");
            if (ph.DefaultFontSizePt.HasValue)
                defRPr.Add(new XAttribute("sz", OoxmlUnits.PointsToHundredthPoints(ph.DefaultFontSizePt.Value).ToString(CultureInfo.InvariantCulture)));
            if (!string.IsNullOrEmpty(ph.DefaultTextColorHex))
                defRPr.Add(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", ph.DefaultTextColorHex))));
            lstStyle.Add(new XElement(A + "lvl1pPr", defRPr));
        }

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", ph.Name)),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr", phEl)),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off",
                        new XAttribute("x", OoxmlUnits.InchesToEmu(ph.XInches).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", OoxmlUnits.InchesToEmu(ph.YInches).ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext",
                        new XAttribute("cx", OoxmlUnits.InchesToEmu(ph.WInches).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", OoxmlUnits.InchesToEmu(ph.HInches).ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                lstStyle,
                new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")))));
    }

    private static XElement BuildThemeLine(string widthEmu, string cap, string cmpd, string algn, string? shadeVal)
    {
        var clr = new XElement(A + "schemeClr", new XAttribute("val", "phClr"));
        if (!string.IsNullOrEmpty(shadeVal))
            clr.Add(new XElement(A + "shade", new XAttribute("val", shadeVal)));

        return new XElement(A + "ln",
            new XAttribute("w", widthEmu),
            new XAttribute("cap", cap),
            new XAttribute("cmpd", cmpd),
            new XAttribute("algn", algn),
            new XElement(A + "solidFill", clr),
            new XElement(A + "prstDash", new XAttribute("val", "solid")),
            new XElement(A + "miter", new XAttribute("lim", "800000")));
    }

    private static XElement WrapGraphicFrame(
        uint shapeId,
        string name,
        double xIn,
        double yIn,
        double wIn,
        double hIn,
        string graphicDataUri,
        XElement content,
        bool lockNoGrp)
    {
        var cNvGraphicFramePr = new XElement(P + "cNvGraphicFramePr");
        if (lockNoGrp)
            cNvGraphicFramePr.Add(new XElement(A + "graphicFrameLocks", new XAttribute("noGrp", "1")));

        return new XElement(P + "graphicFrame",
            new XElement(P + "nvGraphicFramePr",
                new XElement(P + "cNvPr", new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                cNvGraphicFramePr,
                new XElement(P + "nvPr")),
            new XElement(P + "xfrm",
                new XElement(A + "off",
                    new XAttribute("x", OoxmlUnits.InchesToEmu(xIn).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", OoxmlUnits.InchesToEmu(yIn).ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "ext",
                    new XAttribute("cx", Math.Max(91440L, OoxmlUnits.InchesToEmu(wIn)).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("cy", Math.Max(91440L, OoxmlUnits.InchesToEmu(hIn)).ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "graphic",
                new XElement(A + "graphicData",
                    new XAttribute("uri", graphicDataUri),
                    content)));
    }

    private static string ResolveDefaultSlotHex(string slot, PresentationThemeBuilder baseTheme) => slot switch
    {
        "dk1" => DocumentFluentPalette.TextPrimary,
        "lt1" => "FFFFFF",
        "dk2" => DocumentFluentPalette.TextSecondary,
        "lt2" => baseTheme.BackgroundColorHex,
        "accent1" => baseTheme.PrimaryColorHex,
        "accent2" => baseTheme.AccentColorHex,
        "accent3" => DocumentFluentPalette.SemanticSuccess,
        "accent4" => DocumentFluentPalette.SemanticWarning,
        "accent5" => DocumentFluentPalette.SemanticDanger,
        "accent6" => DocumentFluentPalette.BrandPrimaryDark,
        "hlink" => baseTheme.PrimaryColorHex,
        _ => "7030A0"
    };
}
