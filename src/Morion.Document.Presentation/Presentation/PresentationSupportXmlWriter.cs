using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

internal static class PresentationSupportXmlWriter
{
    internal static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly XName XmlnsP = XNamespace.Xmlns + "p";
    private static readonly XName XmlnsA = XNamespace.Xmlns + "a";
    private static readonly XName XmlnsR = XNamespace.Xmlns + "r";

    private static readonly XName A_theme = A + "theme";
    private static readonly XName A_themeElements = A + "themeElements";
    private static readonly XName A_clrScheme = A + "clrScheme";
    private static readonly XName A_fontScheme = A + "fontScheme";
    private static readonly XName A_majorFont = A + "majorFont";
    private static readonly XName A_minorFont = A + "minorFont";
    private static readonly XName A_latin = A + "latin";
    private static readonly XName A_ea = A + "ea";
    private static readonly XName A_cs = A + "cs";
    private static readonly XName A_schemeClr = A + "schemeClr";
    private static readonly XName A_srgbClr = A + "srgbClr";
    private static readonly XName A_defPPr = A + "defPPr";
    private static readonly XName A_lvl1pPr = A + "lvl1pPr";
    private static readonly XName A_defRPr = A + "defRPr";
    private static readonly XName A_xfrm = A + "xfrm";
    private static readonly XName A_off = A + "off";
    private static readonly XName A_ext = A + "ext";
    private static readonly XName A_chOff = A + "chOff";
    private static readonly XName A_chExt = A + "chExt";
    private static readonly XName A_spLocks = A + "spLocks";
    private static readonly XName A_prstGeom = A + "prstGeom";
    private static readonly XName A_avLst = A + "avLst";
    private static readonly XName A_bodyPr = A + "bodyPr";
    private static readonly XName A_lstStyle = A + "lstStyle";
    private static readonly XName A_p = A + "p";
    private static readonly XName A_endParaRPr = A + "endParaRPr";
    private static readonly XName A_masterClrMapping = A + "masterClrMapping";

    private static readonly XName P_sldMaster = P + "sldMaster";
    private static readonly XName P_sldLayoutIdLst = P + "sldLayoutIdLst";
    private static readonly XName P_sldLayoutId = P + "sldLayoutId";
    private static readonly XName P_cSld = P + "cSld";
    private static readonly XName P_bg = P + "bg";
    private static readonly XName P_bgRef = P + "bgRef";
    private static readonly XName P_sldLayout = P + "sldLayout";
    private static readonly XName P_clrMapOvr = P + "clrMapOvr";
    private static readonly XName P_clrMap = P + "clrMap";
    private static readonly XName P_spTree = P + "spTree";
    private static readonly XName P_nvGrpSpPr = P + "nvGrpSpPr";
    private static readonly XName P_grpSpPr = P + "grpSpPr";
    private static readonly XName P_sp = P + "sp";
    private static readonly XName P_nvSpPr = P + "nvSpPr";
    private static readonly XName P_cNvPr = P + "cNvPr";
    private static readonly XName P_cNvSpPr = P + "cNvSpPr";
    private static readonly XName P_cNvGrpSpPr = P + "cNvGrpSpPr";
    private static readonly XName P_nvPr = P + "nvPr";
    private static readonly XName P_ph = P + "ph";
    private static readonly XName P_spPr = P + "spPr";
    private static readonly XName P_txBody = P + "txBody";
    private static readonly XName P_notesMaster = P + "notesMaster";
    private static readonly XName P_notesStyle = P + "notesStyle";
    private static readonly XName P_presentationPr = P + "presentationPr";
    private static readonly XName P_viewPr = P + "viewPr";
    private static readonly XName P_normalViewPr = P + "normalViewPr";
    private static readonly XName P_restoredLeft = P + "restoredLeft";
    private static readonly XName P_restoredTop = P + "restoredTop";
    private static readonly XName R_id = R + "id";

    internal static IReadOnlyList<(string PartPath, string TypeCode, string DisplayName)> StandardLayoutCatalog { get; } =
    [
        ("ppt/slideLayouts/slideLayout1.xml", "blank", "Blank"),
        ("ppt/slideLayouts/slideLayout2.xml", "title", "Title Slide"),
        ("ppt/slideLayouts/slideLayout3.xml", "obj", "Title and Content"),
        ("ppt/slideLayouts/slideLayout4.xml", "twoObj", "Two Content"),
        ("ppt/slideLayouts/slideLayout5.xml", "secHead", "Section Header")
    ];

    internal static readonly string[] StandardLayoutSlashPartUris =
    [
        "/ppt/slideLayouts/slideLayout1.xml",
        "/ppt/slideLayouts/slideLayout2.xml",
        "/ppt/slideLayouts/slideLayout3.xml",
        "/ppt/slideLayouts/slideLayout4.xml",
        "/ppt/slideLayouts/slideLayout5.xml"
    ];

    internal static readonly string[] StandardLayoutRelsPaths =
    [
        "ppt/slideLayouts/_rels/slideLayout1.xml.rels",
        "ppt/slideLayouts/_rels/slideLayout2.xml.rels",
        "ppt/slideLayouts/_rels/slideLayout3.xml.rels",
        "ppt/slideLayouts/_rels/slideLayout4.xml.rels",
        "ppt/slideLayouts/_rels/slideLayout5.xml.rels"
    ];

    internal static readonly string[] StandardLayoutRelativeFromMaster =
    [
        "../slideLayouts/slideLayout1.xml",
        "../slideLayouts/slideLayout2.xml",
        "../slideLayouts/slideLayout3.xml",
        "../slideLayouts/slideLayout4.xml",
        "../slideLayouts/slideLayout5.xml"
    ];

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly XmlWriterSettings Utf8Settings = new()
    {
        Encoding = Utf8NoBom,
        Indent = false,
        OmitXmlDeclaration = false,
        CloseOutput = false
    };

    internal static readonly byte[] DefaultThemeUtf8 = SerializeToUtf8(BuildThemeXml(new PresentationThemeBuilder()));
    internal static readonly byte[] DefaultSlideMasterUtf8 = SerializeToUtf8(BuildSlideMasterXml(["rId1", "rId2", "rId3", "rId4", "rId5"]));
    internal static readonly byte[] PresPropsUtf8 = SerializeToUtf8(BuildPresPropsXml());
    internal static readonly byte[] ViewPropsUtf8 = SerializeToUtf8(BuildViewPropsXml());
    internal static readonly byte[] TableStylesUtf8 = SerializeToUtf8(BuildTableStylesXml());
    internal static readonly byte[] NotesMasterUtf8 = SerializeToUtf8(BuildNotesMasterXml());
    internal static readonly byte[][] Widescreen16x9LayoutsUtf8 = BuildCachedStandardLayoutsUtf8(13.333333, 7.5);
    internal static readonly byte[][] Standard4x3LayoutsUtf8 = BuildCachedStandardLayoutsUtf8(10.0, 7.5);

    internal static byte[]? TryGetCachedThemeUtf8(PresentationThemeBuilder theme)
    {
        if (theme.ObjectDefaultsOptions is { HasAny: true } || theme.ExtraColorSchemes is { Count: > 0 })
        {
            return null;
        }

        if (theme.SourceTheme is { } src)
        {
            if (string.Equals(theme.PrimaryColorHex, src.Colors.Primary, StringComparison.Ordinal) &&
                string.Equals(theme.AccentColorHex, src.Colors.Accent, StringComparison.Ordinal) &&
                string.Equals(theme.BackgroundColorHex, src.Colors.Canvas, StringComparison.Ordinal) &&
                string.Equals(theme.HeadingFontName, src.Typography.HeadingFont, StringComparison.Ordinal) &&
                string.Equals(theme.BodyFontName, src.Typography.BodyFont, StringComparison.Ordinal) &&
                string.Equals(theme.EastAsiaFontName, src.Typography.EastAsiaFont, StringComparison.Ordinal))
            {
                return OoxmlThemeXmlCodec.GetDrawingMlThemeUtf8(src);
            }

            return null;
        }

        if (string.Equals(theme.PrimaryColorHex, DocumentFluentPalette.BrandPrimary, StringComparison.Ordinal) &&
            string.Equals(theme.AccentColorHex, DocumentFluentPalette.BrandAccent, StringComparison.Ordinal) &&
            string.Equals(theme.BackgroundColorHex, DocumentFluentPalette.SurfaceCanvas, StringComparison.Ordinal) &&
            string.Equals(theme.HeadingFontName, "Segoe UI", StringComparison.Ordinal) &&
            string.Equals(theme.BodyFontName, "Segoe UI", StringComparison.Ordinal) &&
            string.Equals(theme.EastAsiaFontName, "Microsoft JhengHei", StringComparison.Ordinal))
        {
            return DefaultThemeUtf8;
        }

        return null;
    }

    internal static byte[][]? TryGetCachedStandardLayoutsUtf8(double slideWidthInches, double slideHeightInches)
    {
        if (Math.Abs(slideHeightInches - 7.5) < 1e-6)
        {
            if (Math.Abs(slideWidthInches - 13.333333) < 1e-5)
            {
                return Widescreen16x9LayoutsUtf8;
            }

            if (Math.Abs(slideWidthInches - 10.0) < 1e-6)
            {
                return Standard4x3LayoutsUtf8;
            }
        }

        return null;
    }

    private static byte[] SerializeToUtf8(XDocument doc)
    {
        using var ms = new MemoryStream(2048);
        using (var writer = XmlWriter.Create(ms, Utf8Settings))
        {
            doc.Save(writer);
        }

        return ms.ToArray();
    }

    private static byte[][] BuildCachedStandardLayoutsUtf8(double widthInches, double heightInches)
    {
        var arr = new byte[StandardLayoutCatalog.Count][];
        for (int i = 0; i < StandardLayoutCatalog.Count; i++)
        {
            (_, string typeCode, string displayName) = StandardLayoutCatalog[i];
            arr[i] = SerializeToUtf8(BuildStandardSlideLayoutXml(typeCode, displayName, widthInches, heightInches));
        }

        return arr;
    }

    public static XDocument BuildThemeXml(PresentationThemeBuilder theme)
    {
        string headingFont = OoxmlXmlSecurity.StripInvalidXmlChars(theme.HeadingFontName);
        string bodyFont = OoxmlXmlSecurity.StripInvalidXmlChars(theme.BodyFontName);
        string eaFont = OoxmlXmlSecurity.StripInvalidXmlChars(theme.EastAsiaFontName);

        XDocument doc;
        if (theme.SourceTheme is { } src)
        {
            OoxmlTheme effective = src.ToBuilder()
                .Primary(theme.PrimaryColorHex)
                .Accent(theme.AccentColorHex)
                .Canvas(theme.BackgroundColorHex)
                .Fonts(headingFont, bodyFont, eaFont, src.Typography.MonoFont)
                .Build();
            doc = OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(effective);
        }
        else
        {
            var clrScheme = new XElement(A_clrScheme,
                new XAttribute("name", "MorionFluent"),
                ColorSlot("dk1", DocumentFluentPalette.TextPrimary),
                ColorSlot("lt1", "FFFFFF"),
                ColorSlot("dk2", DocumentFluentPalette.TextSecondary),
                ColorSlot("lt2", theme.BackgroundColorHex),
                ColorSlot("accent1", theme.PrimaryColorHex),
                ColorSlot("accent2", theme.AccentColorHex),
                ColorSlot("accent3", DocumentFluentPalette.SemanticSuccess),
                ColorSlot("accent4", DocumentFluentPalette.SemanticWarning),
                ColorSlot("accent5", DocumentFluentPalette.SemanticDanger),
                ColorSlot("accent6", DocumentFluentPalette.BrandPrimaryDark),
                ColorSlot("hlink", theme.PrimaryColorHex),
                ColorSlot("folHlink", "7030A0"));

            var fontScheme = new XElement(A_fontScheme,
                new XAttribute("name", "MorionFluentFonts"),
                new XElement(A_majorFont,
                    new XElement(A_latin, new XAttribute("typeface", headingFont)),
                    new XElement(A_ea, new XAttribute("typeface", eaFont)),
                    new XElement(A_cs, new XAttribute("typeface", headingFont))),
                new XElement(A_minorFont,
                    new XElement(A_latin, new XAttribute("typeface", bodyFont)),
                    new XElement(A_ea, new XAttribute("typeface", eaFont)),
                    new XElement(A_cs, new XAttribute("typeface", bodyFont))));

            XElement fmtScheme = PresentationExtendedXmlWriter.BuildFullFormatScheme("MorionFluentFmt");

            var root = new XElement(A_theme,
                new XAttribute(XmlnsA, A.NamespaceName),
                new XAttribute("name", "MorionFluentTheme"),
                new XElement(A_themeElements, clrScheme, fontScheme, fmtScheme));

            doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        }

        if (doc.Root is not null)
        {
            if (theme.ObjectDefaultsOptions is { HasAny: true } objDef)
            {
                doc.Root.Element(A + "objectDefaults")?.Remove();
                XElement? afterObjDef = doc.Root.Element(A + "extraClrSchemeLst")
                    ?? doc.Root.Element(A + "custClrLst")
                    ?? doc.Root.Element(A + "extLst");
                XElement objDefEl = PresentationCompletenessXmlWriter.BuildThemeObjectDefaultsElement(objDef);
                if (afterObjDef is not null) afterObjDef.AddBeforeSelf(objDefEl);
                else doc.Root.Add(objDefEl);
            }

            if (theme.ExtraColorSchemes is { Count: > 0 } extraSchemes)
            {
                doc.Root.Element(A + "extraClrSchemeLst")?.Remove();
                XElement? afterExtra = doc.Root.Element(A + "custClrLst") ?? doc.Root.Element(A + "extLst");
                XElement extraEl = PresentationCompletenessXmlWriter.BuildExtraColorSchemeListElement(extraSchemes, theme);
                if (afterExtra is not null) afterExtra.AddBeforeSelf(extraEl);
                else doc.Root.Add(extraEl);
            }
        }

        return doc;
    }

    public static XDocument BuildSlideMasterXml(string layoutRelId) =>
        BuildSlideMasterXml([layoutRelId], headerFooter: null);

    public static XDocument BuildSlideMasterXml(IReadOnlyList<string> layoutRelIds, PresentationHeaderFooterOptions? headerFooter = null)
    {
        var layoutIdLst = new XElement(P_sldLayoutIdLst);
        for (int i = 0; i < layoutRelIds.Count; i++)
        {
            uint layoutId = (uint)(2147483649u + i);
            layoutIdLst.Add(new XElement(P_sldLayoutId,
                new XAttribute("id", layoutId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(R_id, layoutRelIds[i])));
        }

        var root = new XElement(P_sldMaster,
            new XAttribute(XmlnsP, P.NamespaceName),
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute(XmlnsR, R.NamespaceName),
            new XElement(P_cSld,
                new XElement(P_bg,
                    new XElement(P_bgRef,
                        new XAttribute("idx", "1001"),
                        new XElement(A_schemeClr, new XAttribute("val", "bg1")))),
                BuildEmptyShapeTree()),
            BuildColorMap(),
            layoutIdLst);
        if (headerFooter is not null)
        {
            root.Add(PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter));
        }

        root.Add(PresentationExtendedXmlWriter.BuildNineLevelTextStyles());

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildSlideLayoutXml() =>
        BuildStandardSlideLayoutXml("blank", "Blank", 13.333333, 7.5);

    public static XDocument BuildStandardSlideLayoutXml(
        string typeCode,
        string displayName,
        double slideWidthInches,
        double slideHeightInches,
        PresentationHeaderFooterOptions? headerFooter = null)
    {
        XElement spTree = BuildEmptyShapeTree();
        double w = Math.Max(6.0, slideWidthInches);
        double h = Math.Max(4.0, slideHeightInches);
        double marginX = w >= 11.0 ? 0.70 : 0.55;
        double contentW = w - (marginX * 2.0);

        switch (typeCode)
        {
            case "title":
                spTree.Add(BuildPlaceholderShape(2, "Title 1", "ctrTitle", null, marginX, h * 0.30, contentW, 1.35));
                spTree.Add(BuildPlaceholderShape(3, "Subtitle 2", "subTitle", "1", marginX, h * 0.52, contentW, 0.95));
                break;

            case "obj":
                spTree.Add(BuildPlaceholderShape(2, "Title 1", "title", null, marginX, 0.42, contentW, 0.78));
                spTree.Add(BuildPlaceholderShape(3, "Content Placeholder 2", "body", "1", marginX, 1.40, contentW, h - 2.05));
                break;

            case "twoObj":
            {
                double gap = 0.36;
                double colW = (contentW - gap) * 0.5;
                spTree.Add(BuildPlaceholderShape(2, "Title 1", "title", null, marginX, 0.42, contentW, 0.78));
                spTree.Add(BuildPlaceholderShape(3, "Content Placeholder 2", "body", "1", marginX, 1.40, colW, h - 2.05));
                spTree.Add(BuildPlaceholderShape(4, "Content Placeholder 3", "body", "2", marginX + colW + gap, 1.40, colW, h - 2.05));
                break;
            }

            case "secHead":
                spTree.Add(BuildPlaceholderShape(2, "Title 1", "title", null, marginX, h * 0.34, contentW, 1.25));
                spTree.Add(BuildPlaceholderShape(3, "Text Placeholder 2", "body", "1", marginX, h * 0.54, contentW, 0.90));
                break;
        }

        var root = new XElement(P_sldLayout,
            new XAttribute(XmlnsP, P.NamespaceName),
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute(XmlnsR, R.NamespaceName),
            new XAttribute("type", typeCode),
            new XAttribute("preserve", "1"),
            new XElement(P_cSld,
                new XAttribute("name", displayName),
                spTree),
            new XElement(P_clrMapOvr, new XElement(A_masterClrMapping)));
        if (headerFooter is not null)
        {
            root.Add(PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement BuildPlaceholderShape(
        uint id,
        string name,
        string phType,
        string? idx,
        double xIn,
        double yIn,
        double wIn,
        double hIn)
    {
        var ph = new XElement(P_ph, new XAttribute("type", phType));
        if (!string.IsNullOrEmpty(idx))
        {
            ph.Add(new XAttribute("idx", idx));
        }

        return new XElement(P_sp,
            new XElement(P_nvSpPr,
                new XElement(P_cNvPr, new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P_cNvSpPr, new XElement(A_spLocks, new XAttribute("noGrp", "1"))),
                new XElement(P_nvPr, ph)),
            new XElement(P_spPr,
                new XElement(A_xfrm,
                    new XElement(A_off,
                        new XAttribute("x", OoxmlUnits.InchesToEmu(xIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", OoxmlUnits.InchesToEmu(yIn).ToString(CultureInfo.InvariantCulture))),
                    new XElement(A_ext,
                        new XAttribute("cx", OoxmlUnits.InchesToEmu(wIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", OoxmlUnits.InchesToEmu(hIn).ToString(CultureInfo.InvariantCulture)))),
                new XElement(A_prstGeom, new XAttribute("prst", "rect"), new XElement(A_avLst))),
            new XElement(P_txBody,
                new XElement(A_bodyPr, new XAttribute("wrap", "square")),
                new XElement(A_lstStyle),
                new XElement(A_p, new XElement(A_endParaRPr, new XAttribute("lang", "zh-TW")))));
    }

    public static XDocument BuildNotesMasterXml(PresentationHeaderFooterOptions? headerFooter = null)
    {
        var spTree = BuildEmptyShapeTree();
        spTree.Add(new XElement(P_sp,
            new XElement(P_nvSpPr,
                new XElement(P_cNvPr, new XAttribute("id", "2"), new XAttribute("name", "Notes Placeholder")),
                new XElement(P_cNvSpPr, new XElement(A_spLocks, new XAttribute("noGrp", "1"))),
                new XElement(P_nvPr, new XElement(P_ph, new XAttribute("type", "body"), new XAttribute("idx", "1")))),
            new XElement(P_spPr),
            new XElement(P_txBody,
                new XElement(A_bodyPr),
                new XElement(A_lstStyle),
                new XElement(A_p, new XElement(A_endParaRPr, new XAttribute("lang", "en-US"))))));

        var root = new XElement(P_notesMaster,
            new XAttribute(XmlnsP, P.NamespaceName),
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute(XmlnsR, R.NamespaceName),
            new XElement(P_cSld, spTree),
            BuildColorMap());
        if (headerFooter is not null)
        {
            root.Add(PresentationCompletenessXmlWriter.BuildHeaderFooterElement(headerFooter));
        }

        root.Add(new XElement(P_notesStyle,
            new XElement(A_lvl1pPr,
                new XElement(A_defRPr, new XAttribute("sz", "1200")))));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildPresPropsXml()
    {
        var root = new XElement(P_presentationPr,
            new XAttribute(XmlnsP, P.NamespaceName),
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute(XmlnsR, R.NamespaceName));
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildViewPropsXml()
    {
        var root = new XElement(P_viewPr,
            new XAttribute(XmlnsP, P.NamespaceName),
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute(XmlnsR, R.NamespaceName),
            new XElement(P_normalViewPr,
                new XElement(P_restoredLeft, new XAttribute("sz", "15620")),
                new XElement(P_restoredTop, new XAttribute("sz", "94660"))));
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildTableStylesXml() =>
        PresentationEnterpriseXmlWriter.BuildTableStylesXml();

    internal static XElement BuildEmptyShapeTree() =>
        new(P_spTree,
            new XElement(P_nvGrpSpPr,
                new XElement(P_cNvPr, new XAttribute("id", "1"), new XAttribute("name", string.Empty)),
                new XElement(P_cNvGrpSpPr),
                new XElement(P_nvPr)),
            new XElement(P_grpSpPr,
                new XElement(A_xfrm,
                    new XElement(A_off, new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(A_ext, new XAttribute("cx", "0"), new XAttribute("cy", "0")),
                    new XElement(A_chOff, new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(A_chExt, new XAttribute("cx", "0"), new XAttribute("cy", "0")))));

    internal static XElement BuildColorMap() =>
        new(P_clrMap,
            new XAttribute("bg1", "lt1"),
            new XAttribute("tx1", "dk1"),
            new XAttribute("bg2", "lt2"),
            new XAttribute("tx2", "dk2"),
            new XAttribute("accent1", "accent1"),
            new XAttribute("accent2", "accent2"),
            new XAttribute("accent3", "accent3"),
            new XAttribute("accent4", "accent4"),
            new XAttribute("accent5", "accent5"),
            new XAttribute("accent6", "accent6"),
            new XAttribute("hlink", "hlink"),
            new XAttribute("folHlink", "folHlink"));

    private static XElement ColorSlot(string name, string hex) =>
        new(A + name, new XElement(A_srgbClr, new XAttribute("val", hex)));
}
