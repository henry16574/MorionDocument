using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Presentation;

namespace Morion.Document.Styling;

/// <summary>
/// DrawingML (<c>theme1.xml</c>), Office <c>.thmx</c> archive, and OOXML package theme codec.
/// </summary>
public static class OoxmlThemeXmlCodec
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XName XmlnsA = XNamespace.Xmlns + "a";
    private static readonly XName A_theme = A + "theme";
    private static readonly XName A_themeElements = A + "themeElements";
    private static readonly XName A_clrScheme = A + "clrScheme";
    private static readonly XName A_fontScheme = A + "fontScheme";
    private static readonly XName A_majorFont = A + "majorFont";
    private static readonly XName A_minorFont = A + "minorFont";
    private static readonly XName A_latin = A + "latin";
    private static readonly XName A_ea = A + "ea";
    private static readonly XName A_cs = A + "cs";
    private static readonly XName A_fmtScheme = A + "fmtScheme";
    private static readonly XName A_fillStyleLst = A + "fillStyleLst";
    private static readonly XName A_lnStyleLst = A + "lnStyleLst";
    private static readonly XName A_effectStyleLst = A + "effectStyleLst";
    private static readonly XName A_bgFillStyleLst = A + "bgFillStyleLst";
    private static readonly XName A_srgbClr = A + "srgbClr";
    private static readonly XName A_solidFill = A + "solidFill";
    private static readonly XName A_schemeClr = A + "schemeClr";
    private static readonly XName A_effectStyle = A + "effectStyle";
    private static readonly XName A_effectLst = A + "effectLst";
    private static readonly XName A_ln = A + "ln";
    private static readonly XName A_prstDash = A + "prstDash";
    private static readonly XName A_themeManager = A + "themeManager";

    private static readonly XName A_dk1 = A + "dk1";
    private static readonly XName A_lt1 = A + "lt1";
    private static readonly XName A_dk2 = A + "dk2";
    private static readonly XName A_lt2 = A + "lt2";
    private static readonly XName A_accent1 = A + "accent1";
    private static readonly XName A_accent2 = A + "accent2";
    private static readonly XName A_accent3 = A + "accent3";
    private static readonly XName A_accent4 = A + "accent4";
    private static readonly XName A_accent5 = A + "accent5";
    private static readonly XName A_accent6 = A + "accent6";
    private static readonly XName A_hlink = A + "hlink";
    private static readonly XName A_folHlink = A + "folHlink";

    private static readonly System.Text.Encoding Utf8NoBom = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly (OoxmlTheme Preset, byte[] Utf8Bytes)[] CachedPresetThemesUtf8 = BuildCachedPresetThemesUtf8();

    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string RelThemeManager = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/thememanager";

    internal static byte[] GetDrawingMlThemeUtf8(OoxmlTheme theme)
    {
        for (int i = 0; i < CachedPresetThemesUtf8.Length; i++)
        {
            if (ReferenceEquals(theme, CachedPresetThemesUtf8[i].Preset))
            {
                return CachedPresetThemesUtf8[i].Utf8Bytes;
            }
        }

        return SerializeThemeXmlToUtf8(BuildDrawingMlThemeXml(theme));
    }

    internal static byte[] SerializeThemeXmlToUtf8(XDocument doc)
    {
        using var ms = new MemoryStream(2048);
        var settings = new System.Xml.XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        };
        using (var writer = System.Xml.XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }

        return ms.ToArray();
    }

    private static (OoxmlTheme Preset, byte[] Utf8Bytes)[] BuildCachedPresetThemesUtf8()
    {
        IReadOnlyList<OoxmlTheme> presets = OoxmlThemePresets.All;
        var cache = new (OoxmlTheme, byte[])[presets.Count];
        for (int i = 0; i < presets.Count; i++)
        {
            cache[i] = (presets[i], SerializeThemeXmlToUtf8(BuildDrawingMlThemeXml(presets[i])));
        }

        return cache;
    }

    /// <summary>Performs the build drawing ml theme xml operation.</summary>
    public static XDocument BuildDrawingMlThemeXml(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        OoxmlThemeColors c = theme.Colors;
        OoxmlTypographyStyle t = theme.Typography;

        string lt1 = theme.IsDark ? c.Canvas : c.Card;
        string lt2 = theme.IsDark ? c.Card : c.Canvas;

        var clrScheme = new XElement(A_clrScheme,
            new XAttribute("name", theme.Name),
            ColorSlot(A_dk1, c.TextPrimary), ColorSlot(A_lt1, lt1),
            ColorSlot(A_dk2, c.TextSecondary), ColorSlot(A_lt2, lt2),
            ColorSlot(A_accent1, c.Primary), ColorSlot(A_accent2, c.Accent),
            ColorSlot(A_accent3, c.Success), ColorSlot(A_accent4, c.Warning),
            ColorSlot(A_accent5, c.Danger), ColorSlot(A_accent6, c.PrimaryDark),
            ColorSlot(A_hlink, c.Hyperlink), ColorSlot(A_folHlink, c.FollowedHyperlink));

        var fontScheme = new XElement(A_fontScheme,
            new XAttribute("name", $"{theme.Name}Fonts"),
            new XElement(A_majorFont,
                new XElement(A_latin, new XAttribute("typeface", t.HeadingFont)),
                new XElement(A_ea, new XAttribute("typeface", t.EastAsiaFont)),
                new XElement(A_cs, new XAttribute("typeface", t.HeadingFont))),
            new XElement(A_minorFont,
                new XElement(A_latin, new XAttribute("typeface", t.BodyFont)),
                new XElement(A_ea, new XAttribute("typeface", t.EastAsiaFont)),
                new XElement(A_cs, new XAttribute("typeface", t.BodyFont))));

        var fmtScheme = new XElement(A_fmtScheme,
            new XAttribute("name", $"{theme.Name}Fmt"),
            new XElement(A_fillStyleLst, PhSolidFill(), PhSolidFill(), PhSolidFill()),
            new XElement(A_lnStyleLst, MakeThemeLine("9525"), MakeThemeLine("19050"), MakeThemeLine("25400")),
            new XElement(A_effectStyleLst, EmptyEffectStyle(), EmptyEffectStyle(), EmptyEffectStyle()),
            new XElement(A_bgFillStyleLst, PhSolidFill(), PhSolidFill(), PhSolidFill()));

        var root = new XElement(A_theme,
            new XAttribute(XmlnsA, A.NamespaceName),
            new XAttribute("name", theme.Name),
            new XElement(A_themeElements, clrScheme, fontScheme, fmtScheme));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    /// <summary>Performs the build thmx package operation.</summary>
    public static byte[] BuildThmxPackage(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var pkg = new OpcPackageWriter();

        pkg.AddTrustedUtf8XmlPart("theme/theme/theme1.xml", GetDrawingMlThemeUtf8(theme),
            "/theme/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");

        var themeManagerDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(A_themeManager, new XAttribute(XmlnsA, A.NamespaceName)));
        pkg.AddXmlPart("theme/theme/themeManager.xml", themeManagerDoc,
            "application/vnd.openxmlformats-officedocument.themeManager+xml");

        pkg.AddRelationship(string.Empty, RelTheme, "theme/theme/theme1.xml");
        pkg.AddRelationship(string.Empty, RelThemeManager, "theme/theme/themeManager.xml");
        pkg.AddRelationship("theme/theme/themeManager.xml", RelTheme, "theme1.xml");
        return pkg.ToBytes();
    }

    /// <summary>Performs the parse drawing ml theme xml operation.</summary>
    public static OoxmlTheme ParseDrawingMlThemeXml(XDocument doc, string? themeNameOverride = null) =>
        ParseDrawingMlThemeXmlCore(doc, themeNameOverride, fallbackName: null);

    internal static OoxmlTheme ParseDrawingMlThemeXmlWithFallback(XDocument doc, string? fallbackName) =>
        ParseDrawingMlThemeXmlCore(doc, themeNameOverride: null, fallbackName);

    private static OoxmlTheme ParseDrawingMlThemeXmlCore(XDocument doc, string? themeNameOverride, string? fallbackName)
    {
        ArgumentNullException.ThrowIfNull(doc);
        XElement? themeEl = doc.Root?.Name.LocalName == "theme"
            ? doc.Root
            : doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "theme");
        if (themeEl is null)
        {
            throw new InvalidDataException("XML document does not contain a DrawingML <a:theme> element.");
        }

        string? xmlThemeName = (string?)themeEl.Attribute("name");
        string name = !string.IsNullOrWhiteSpace(themeNameOverride)
            ? themeNameOverride.Trim()
            : (!string.IsNullOrWhiteSpace(xmlThemeName)
                ? xmlThemeName.Trim()
                : (!string.IsNullOrWhiteSpace(fallbackName) ? fallbackName.Trim() : "Imported"));

        XElement? themeElements = Child(themeEl, "themeElements");
        XElement? clrScheme = Child(themeElements, "clrScheme");
        XElement? fontScheme = Child(themeElements, "fontScheme");

        string dk1 = ReadSlotColor(clrScheme, "dk1", DocumentFluentPalette.TextPrimary);
        string lt1 = ReadSlotColor(clrScheme, "lt1", DocumentFluentPalette.SurfaceCard);
        string dk2 = ReadSlotColor(clrScheme, "dk2", DocumentFluentPalette.TextSecondary);
        string lt2 = ReadSlotColor(clrScheme, "lt2", DocumentFluentPalette.SurfaceCanvas);
        string accent1 = ReadSlotColor(clrScheme, "accent1", DocumentFluentPalette.BrandPrimary);
        string accent2 = ReadSlotColor(clrScheme, "accent2", DocumentFluentPalette.BrandAccent);
        string accent3 = ReadSlotColor(clrScheme, "accent3", DocumentFluentPalette.SemanticSuccess);
        string accent4 = ReadSlotColor(clrScheme, "accent4", DocumentFluentPalette.SemanticWarning);
        string accent5 = ReadSlotColor(clrScheme, "accent5", DocumentFluentPalette.SemanticDanger);
        string accent6 = ReadSlotColor(clrScheme, "accent6", DocumentFluentPalette.BrandPrimaryDark);
        string hlink = ReadSlotColor(clrScheme, "hlink", accent1);
        string folHlink = ReadSlotColor(clrScheme, "folHlink", "7030A0");

        bool isDark = ComputeLuminance(lt1) < ComputeLuminance(dk1);
        string canvas = isDark ? lt1 : lt2;
        string card = isDark ? lt2 : lt1;

        var colors = new OoxmlThemeColors
        {
            Primary = accent1,
            PrimaryDark = accent6,
            PrimaryTint = OoxmlThemeBuilder.BlendHex(accent1, canvas, 0.85),
            Accent = accent2,
            Canvas = canvas,
            Card = card,
            Subtle = OoxmlThemeBuilder.BlendHex(card, canvas, 0.50),
            CodeBackground = isDark ? OoxmlThemeBuilder.BlendHex(canvas, "000000", 0.25) : OoxmlThemeBuilder.BlendHex(canvas, "E6E6E6", 0.35),
            StrokeSubtle = OoxmlThemeBuilder.BlendHex(card, dk1, isDark ? 0.14 : 0.12),
            StrokeStrong = OoxmlThemeBuilder.BlendHex(card, dk1, isDark ? 0.28 : 0.24),
            TextPrimary = dk1,
            TextSecondary = dk2,
            TextMuted = OoxmlThemeBuilder.BlendHex(dk2, canvas, 0.30),
            TextOnPrimary = ComputeLuminance(accent1) > 0.50 ? "000000" : "FFFFFF",
            Success = accent3,
            SuccessTint = OoxmlThemeBuilder.BlendHex(accent3, canvas, 0.85),
            Warning = accent4,
            WarningTint = OoxmlThemeBuilder.BlendHex(accent4, canvas, 0.85),
            Danger = accent5,
            DangerTint = OoxmlThemeBuilder.BlendHex(accent5, canvas, 0.85),
            Hyperlink = hlink,
            FollowedHyperlink = folHlink,
            ChartPalette = new[] { accent1, accent2, accent3, accent4, accent5, accent6 }
        };

        var typography = ParseFontScheme(fontScheme);
        var styles = isDark
            ? new OoxmlDocumentStyleDefaults
            {
                DefaultPageBackgroundHex = canvas,
                ExcelTableStyle = "TableStyleDark1",
                ExcelPivotStyle = "PivotStyleDark2"
            }
            : new OoxmlDocumentStyleDefaults();

        return new OoxmlTheme(name, null, isDark, null, "1.0", colors, typography, styles);
    }

    /// <summary>Performs the extract theme from package operation.</summary>
    public static OoxmlTheme ExtractThemeFromPackage(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        byte[] bytes = File.ReadAllBytes(path);
        return ExtractThemeFromBytes(bytes, Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Performs the extract theme from package operation.</summary>
    public static OoxmlTheme ExtractThemeFromPackage(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return ExtractThemeFromBytes(bytes, null);
    }

    /// <summary>Performs the extract theme from package operation.</summary>
    public static OoxmlTheme ExtractThemeFromPackage(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = FlatOpcXmlConverter.ReadStreamBytes(stream);
        return ExtractThemeFromBytes(bytes, null);
    }

    private static OoxmlTheme ExtractThemeFromBytes(byte[] bytes, string? fallbackName)
    {
        byte[] packageBytes = FlatOpcXmlConverter.IsFlatOpcXml(bytes)
            ? FlatOpcXmlConverter.FromFlatOpcXml(bytes)
            : bytes;
        using var ms = new MemoryStream(packageBytes, writable: false);
        return ExtractThemeFromPackage(ms, fallbackName);
    }

    private static OoxmlTheme ExtractThemeFromPackage(Stream stream, string? fallbackName)
    {
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var partNames = new List<string>();
        long totalUncompressed = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
                partNames.Add(norm);
                if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                    norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                {
                    using Stream entryStream = entry.Open();
                    xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(entryStream, ref totalUncompressed, norm);
                }
            }
        }

        if (OoxmlFormatCatalog.HasMacroParts(partNames, xmlDocs.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled Open XML packages are strictly prohibited when extracting themes.");
        }

        string? author = null;
        string? description = null;
        if (xmlDocs.TryGetValue("docProps/core.xml", out XDocument? coreDoc))
        {
            author = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value;
            description = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "description")?.Value;
        }

        OoxmlDocumentKind docKind = OoxmlPackageValidator.DetectDocumentKind(xmlDocs);
        OoxmlTheme baseTheme = docKind switch
        {
            OoxmlDocumentKind.Presentation or OoxmlDocumentKind.PresentationSlide => ExtractPresentationTheme(xmlDocs, fallbackName),
            OoxmlDocumentKind.Word => ExtractWordTheme(xmlDocs, fallbackName),
            OoxmlDocumentKind.Spreadsheet => ExtractSpreadsheetTheme(xmlDocs, fallbackName),
            _ => ExtractThmxTheme(xmlDocs, fallbackName)
        };

        if (!string.IsNullOrWhiteSpace(author) || !string.IsNullOrWhiteSpace(description))
        {
            return baseTheme.ToBuilder()
                .Author(string.IsNullOrWhiteSpace(author) ? baseTheme.Author : author)
                .Description(string.IsNullOrWhiteSpace(description) ? baseTheme.Description : description)
                .Build();
        }

        return baseTheme;
    }

    private static OoxmlTheme ExtractThmxTheme(Dictionary<string, XDocument> xmlDocs, string? fallbackName)
    {
        XDocument? themeDoc = FindThemeXml(xmlDocs, "theme/theme/theme1.xml", "theme/");
        return themeDoc is not null
            ? ParseDrawingMlThemeXmlWithFallback(themeDoc, fallbackName)
            : throw new InvalidDataException("Package does not contain a DrawingML theme part (theme/theme/theme1.xml).");
    }

    private static OoxmlTheme ExtractPresentationTheme(Dictionary<string, XDocument> xmlDocs, string? fallbackName)
    {
        XDocument? themeDoc = FindThemeXml(xmlDocs, "ppt/theme/theme1.xml", "ppt/theme/");
        bool hasThemeXml = themeDoc is not null;
        OoxmlTheme baseTheme = hasThemeXml
            ? ParseDrawingMlThemeXml(themeDoc!, null)
            : OoxmlThemePresets.FluentLight.ToBuilder(fallbackName ?? "PresentationTheme").Build();

        OoxmlThemeBuilder builder = baseTheme.ToBuilder();

        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? presDoc))
        {
            XElement? sldSz = presDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "sldSz");
            if (sldSz is not null)
            {
                bool is4x3 = string.Equals((string?)sldSz.Attribute("type"), "screen4x3", StringComparison.OrdinalIgnoreCase);
                if (!is4x3 &&
                    long.TryParse((string?)sldSz.Attribute("cx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) &&
                    long.TryParse((string?)sldSz.Attribute("cy"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) &&
                    cy > 0)
                {
                    is4x3 = (double)cx / cy < 1.5;
                }

                builder.PresentationStyle(is4x3 ? SlideSizePreset.Standard4x3 : SlideSizePreset.Widescreen16x9,
                    baseTheme.Styles.PresentationFooterText, baseTheme.Styles.PresentationShowSlideNumber,
                    baseTheme.Styles.PresentationTransitionKind);
            }
        }

        string? firstSlidePath = OoxmlPackageInspector.GetOrderedSlidePartPaths(xmlDocs).FirstOrDefault();
        XDocument? firstSlide = firstSlidePath is not null && xmlDocs.TryGetValue(firstSlidePath, out XDocument? resolvedFirst)
            ? resolvedFirst
            : null;

        if (firstSlide is not null) ExtractPresentationSlideDetails(firstSlide, builder, hasThemeXml);
        return builder.Build();
    }

    private static void ExtractPresentationSlideDetails(XDocument slideDoc, OoxmlThemeBuilder builder, bool hasThemeXml)
    {
        XElement? bgPr = slideDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "bgPr");
        if (bgPr is not null)
        {
            XElement? gradFill = Child(bgPr, "gradFill");
            if (gradFill is not null)
            {
                var stops = new List<string>();
                foreach (XElement srgb in gradFill.Descendants().Where(e => e.Name.LocalName == "srgbClr"))
                {
                    if (TryNormalizeOoxmlColor((string?)srgb.Attribute("val"), out string normStop))
                    {
                        stops.Add(normStop);
                    }
                }
                if (stops.Count >= 2)
                {
                    double angle = long.TryParse((string?)Child(gradFill, "lin")?.Attribute("ang"),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out long angRaw) ? angRaw / 60000.0 : 135.0;
                    builder.Background(stops[0], stops[^1], angle);
                }
            }
            else
            {
                string? solidHex = (string?)Child(Child(bgPr, "solidFill"), "srgbClr")?.Attribute("val");
                if (TryNormalizeOoxmlColor(solidHex, out string norm))
                {
                    builder.Background(norm);
                    if (!hasThemeXml)
                    {
                        builder.Canvas(norm);
                        if (ComputeLuminance(norm) < 0.25) builder.DarkMode(true);
                    }
                }
            }
        }

        string? childLocal = slideDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "transition")
            ?.Elements().FirstOrDefault()?.Name.LocalName;
        SlideTransitionKind kind = childLocal switch
        {
            "fade" => SlideTransitionKind.Fade,
            "push" => SlideTransitionKind.Push,
            "wipe" => SlideTransitionKind.Wipe,
            "split" => SlideTransitionKind.Split,
            "cut" => SlideTransitionKind.Cut,
            "dissolve" => SlideTransitionKind.Dissolve,
            "cover" => SlideTransitionKind.Cover,
            _ => SlideTransitionKind.None
        };
        if (kind != SlideTransitionKind.None)
        {
            OoxmlTheme current = builder.Build();
            builder.PresentationStyle(current.Styles.PresentationSlideSize, current.Styles.PresentationFooterText,
                current.Styles.PresentationShowSlideNumber, kind);
        }
    }

    private static OoxmlTheme ExtractWordTheme(Dictionary<string, XDocument> xmlDocs, string? fallbackName)
    {
        XDocument? themeDoc = FindThemeXml(xmlDocs, "word/theme/theme1.xml", "word/theme/");
        bool hasThemeXml = themeDoc is not null;
        OoxmlTheme baseTheme = hasThemeXml
            ? ParseDrawingMlThemeXml(themeDoc!, null)
            : OoxmlThemePresets.FluentLight.ToBuilder(fallbackName ?? "WordTheme").Build();

        OoxmlThemeBuilder builder = baseTheme.ToBuilder();
        if (xmlDocs.TryGetValue("word/styles.xml", out XDocument? stylesDoc))
        {
            ExtractWordStylesDetails(stylesDoc, builder, hasThemeXml);
        }

        if (xmlDocs.TryGetValue("word/document.xml", out XDocument? docXml))
        {
            if (TryNormalizeOoxmlColor(AttrVal(Child(docXml.Root, "background"), "color"), out string normBg))
            {
                builder.Background(normBg);
                if (!hasThemeXml && ComputeLuminance(normBg) < 0.25) builder.DarkMode(true).Canvas(normBg);
            }

            XElement? pgMar = docXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "pgMar");
            if (double.TryParse(AttrVal(pgMar, "top"), NumberStyles.Float, CultureInfo.InvariantCulture, out double topTwips) && double.IsFinite(topTwips) && topTwips > 0)
            {
                double marginInches = Math.Round(topTwips / 1440.0, 2);
                if (marginInches > 0)
                {
                    OoxmlTheme cur = builder.Build();
                    builder.WordStyle(cur.Styles.WordTablePreset, cur.Styles.WordHeaderText,
                        cur.Styles.WordFooterText, cur.Styles.WordIncludePageNumbers, marginInches);
                }
            }
        }

        return builder.Build();
    }

    private static void ExtractWordStylesDetails(XDocument stylesDoc, OoxmlThemeBuilder builder, bool hasThemeXml)
    {
        OoxmlTheme current = builder.Build();
        string headingFont = current.Typography.HeadingFont;
        string bodyFont = current.Typography.BodyFont;
        string eastAsiaFont = current.Typography.EastAsiaFont;
        double bodyPt = current.Typography.BodySizePt;
        double h1Pt = current.Typography.H1SizePt;
        double titlePt = current.Typography.TitleSizePt;

        XElement? rPrDef = Child(stylesDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rPrDefault"), "rPr");
        if (rPrDef is not null)
        {
            XElement? rFonts = Child(rPrDef, "rFonts");
            string? ascii = AttrVal(rFonts, "ascii");
            string? ea = AttrVal(rFonts, "eastAsia");
            if (!string.IsNullOrWhiteSpace(ascii))
            {
                bodyFont = ascii;
                if (!hasThemeXml) headingFont = ascii;
            }
            if (!string.IsNullOrWhiteSpace(ea)) eastAsiaFont = ea;
            if (TryReadHalfPoints(rPrDef, out double szPt)) bodyPt = szPt;
            if (!hasThemeXml && TryNormalizeOoxmlColor(AttrVal(Child(rPrDef, "color"), "val"), out string normText))
            {
                builder.TextColors(normText);
            }
        }

        foreach (XElement style in stylesDoc.Descendants().Where(e => e.Name.LocalName == "style"))
        {
            string? styleId = AttrVal(style, "styleId");
            XElement? rPr = Child(style, "rPr");
            if (rPr is null || string.IsNullOrEmpty(styleId)) continue;

            if (string.Equals(styleId, "Heading1", StringComparison.OrdinalIgnoreCase))
            {
                string? hFont = AttrVal(Child(rPr, "rFonts"), "ascii");
                if (!string.IsNullOrWhiteSpace(hFont)) headingFont = hFont;
                if (TryReadHalfPoints(rPr, out double h1)) h1Pt = h1;
            }
            else if (string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase) && TryReadHalfPoints(rPr, out double tPt))
            {
                titlePt = tPt;
            }
            else if (!hasThemeXml &&
                     (string.Equals(styleId, "TOCHeading", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(styleId, "Hyperlink", StringComparison.OrdinalIgnoreCase)) &&
                     TryNormalizeOoxmlColor(AttrVal(Child(rPr, "color"), "val"), out string accent))
            {
                builder.Primary(accent).Links(accent);
            }
        }

        builder.Fonts(headingFont, bodyFont, eastAsiaFont, current.Typography.MonoFont)
               .FontSizes(bodyPt, h1Pt, titlePt, current.Typography.ExcelFontSizePt, current.Typography.LineSpacing);
    }

    private static OoxmlTheme ExtractSpreadsheetTheme(Dictionary<string, XDocument> xmlDocs, string? fallbackName)
    {
        XDocument? themeDoc = FindThemeXml(xmlDocs, "xl/theme/theme1.xml", "xl/theme/");
        bool hasThemeXml = themeDoc is not null;
        OoxmlTheme baseTheme = hasThemeXml
            ? ParseDrawingMlThemeXml(themeDoc!, null)
            : OoxmlThemePresets.FluentLight.ToBuilder(fallbackName ?? "SpreadsheetTheme").Build();

        OoxmlThemeBuilder builder = baseTheme.ToBuilder();

        if (xmlDocs.TryGetValue("xl/styles.xml", out XDocument? stylesDoc))
        {
            XElement? firstFont = Child(stylesDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "fonts"), "font");
            if (firstFont is not null)
            {
                string? fontName = (string?)Child(firstFont, "name")?.Attribute("val");
                string? szVal = (string?)Child(firstFont, "sz")?.Attribute("val");
                double excelPt = double.TryParse(szVal, NumberStyles.Float, CultureInfo.InvariantCulture, out double pt) && double.IsFinite(pt) && pt > 0
                    ? pt : baseTheme.Typography.ExcelFontSizePt;

                string hFont = !string.IsNullOrWhiteSpace(fontName) && !hasThemeXml ? fontName : baseTheme.Typography.HeadingFont;
                string bFont = !string.IsNullOrWhiteSpace(fontName) ? fontName : baseTheme.Typography.BodyFont;
                builder.Fonts(hFont, bFont, baseTheme.Typography.EastAsiaFont, baseTheme.Typography.MonoFont)
                       .FontSizes(baseTheme.Typography.BodySizePt, baseTheme.Typography.H1SizePt,
                           baseTheme.Typography.TitleSizePt, excelPt, baseTheme.Typography.LineSpacing);
            }

            if (!hasThemeXml)
            {
                string? headerFill = stylesDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "fills")
                    ?.Elements().Where(e => e.Name.LocalName == "fill").Skip(2)
                    .Select(f => (string?)f.Descendants().FirstOrDefault(e => e.Name.LocalName == "fgColor")?.Attribute("rgb"))
                    .FirstOrDefault(rgb => TryNormalizeOoxmlColor(rgb, out string norm) &&
                                           norm is not ("FFFFFF" or "FAFAFA" or "F5F5F5"));
                if (TryNormalizeOoxmlColor(headerFill, out string normPrimary)) builder.Primary(normPrimary);
            }

            XElement? tableStyles = stylesDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "tableStyles");
            if (tableStyles is not null)
            {
                builder.ExcelStyle((string?)tableStyles.Attribute("defaultTableStyle"), (string?)tableStyles.Attribute("defaultPivotStyle"));
            }
        }

        return builder.Build();
    }

    private static XDocument? FindThemeXml(Dictionary<string, XDocument> xmlDocs, string preferredPath, string folderPrefix) =>
        xmlDocs.TryGetValue(preferredPath, out XDocument? exact) && exact.Root?.Name.LocalName == "theme"
            ? exact
            : xmlDocs.Where(kvp => kvp.Key.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase) &&
                                   kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                                   kvp.Value.Root?.Name.LocalName == "theme")
                     .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                     .Select(kvp => kvp.Value)
                     .FirstOrDefault();

    private static OoxmlTypographyStyle ParseFontScheme(XElement? fontScheme)
    {
        if (fontScheme is null) return new OoxmlTypographyStyle();
        XElement? major = Child(fontScheme, "majorFont");
        XElement? minor = Child(fontScheme, "minorFont");

        string heading = ReadTypeface(major, "latin") ?? "Segoe UI";
        return new OoxmlTypographyStyle
        {
            HeadingFont = heading,
            BodyFont = ReadTypeface(minor, "latin") ?? heading,
            EastAsiaFont = ReadTypeface(major, "ea") ?? ReadTypeface(minor, "ea") ?? "Microsoft JhengHei"
        };
    }

    private static string? ReadTypeface(XElement? fontGroup, string childLocalName)
    {
        string? typeface = (string?)Child(fontGroup, childLocalName)?.Attribute("typeface");
        return string.IsNullOrWhiteSpace(typeface) ? null : typeface.Trim();
    }

    private static string ReadSlotColor(XElement? clrScheme, string slotName, string fallback)
    {
        XElement? slot = Child(clrScheme, slotName);
        if (slot is null) return fallback;
        if (TryNormalizeOoxmlColor((string?)Child(slot, "srgbClr")?.Attribute("val"), out string srgb)) return srgb;

        XElement? prstClr = Child(slot, "prstClr");
        if (prstClr is not null)
        {
            string? prst = ((string?)prstClr.Attribute("val"))?.Trim();
            string? prstHex = prst?.ToLowerInvariant() switch
            {
                "black" => "000000",
                "white" => "FFFFFF",
                "red" => "FF0000",
                "green" => "008000",
                "blue" => "0000FF",
                "yellow" => "FFFF00",
                "cyan" or "aqua" => "00FFFF",
                "magenta" or "fuchsia" => "FF00FF",
                "gray" or "grey" => "808080",
                "darkgray" or "darkgrey" => "A9A9A9",
                "lightgray" or "lightgrey" => "D3D3D3",
                "navy" => "000080",
                "teal" => "008080",
                "purple" => "800080",
                "maroon" => "800000",
                "olive" => "808000",
                "silver" => "C0C0C0",
                "orange" => "FFA500",
                _ => null
            };
            if (prstHex is not null) return prstHex;
        }

        XElement? scrgbClr = Child(slot, "scrgbClr");
        if (scrgbClr is not null &&
            TryParseScrgbChannel((string?)scrgbClr.Attribute("r"), out byte sr) &&
            TryParseScrgbChannel((string?)scrgbClr.Attribute("g"), out byte sg) &&
            TryParseScrgbChannel((string?)scrgbClr.Attribute("b"), out byte sb))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sr:X2}{sg:X2}{sb:X2}");
        }

        XElement? sysClr = Child(slot, "sysClr");
        if (TryNormalizeOoxmlColor((string?)sysClr?.Attribute("lastClr"), out string lastClr)) return lastClr;
        return (string?)sysClr?.Attribute("val") switch
        {
            "windowText" => "000000",
            "window" => "FFFFFF",
            _ => fallback
        };
    }

    private static bool TryParseScrgbChannel(string? raw, out byte channel)
    {
        channel = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        ReadOnlySpan<char> s = raw.AsSpan().Trim();
        if (s.EndsWith("%", StringComparison.Ordinal))
        {
            if (!double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) || !double.IsFinite(pct)) return false;
            channel = (byte)Math.Round(Math.Clamp(pct, 0.0, 100.0) * 2.55);
            return true;
        }

        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double thousandths) || !double.IsFinite(thousandths)) return false;
        channel = (byte)Math.Round(Math.Clamp(thousandths / 100000.0, 0.0, 1.0) * 255.0);
        return true;
    }

    private static bool TryNormalizeOoxmlColor(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            normalized = string.Empty;
            return false;
        }
        try { normalized = DocumentColor.NormalizeHex(raw); return true; }
        catch (ArgumentException) { normalized = string.Empty; return false; }
    }

    private static bool TryReadHalfPoints(XElement rPr, out double pt)
    {
        if (double.TryParse(AttrVal(Child(rPr, "sz"), "val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double halfPt) && double.IsFinite(halfPt) && halfPt > 0)
        {
            pt = halfPt / 2.0;
            return true;
        }
        pt = 0;
        return false;
    }

    private static double ComputeLuminance(string hex)
    {
        byte r = byte.Parse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte g = byte.Parse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte b = byte.Parse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
    }

    private static XElement? Child(XElement? parent, string localName) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static string? AttrVal(XElement? elem, string localName) =>
        (string?)elem?.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static XElement ColorSlot(XName name, string hex) =>
        new(name, new XElement(A_srgbClr, new XAttribute("val", hex)));

    private static XElement PhSolidFill() =>
        new(A_solidFill, new XElement(A_schemeClr, new XAttribute("val", "phClr")));

    private static XElement EmptyEffectStyle() =>
        new(A_effectStyle, new XElement(A_effectLst));

    private static XElement MakeThemeLine(string width) =>
        new(A_ln,
            new XAttribute("w", width),
            new XAttribute("cap", "flat"),
            new XAttribute("cmpd", "sng"),
            new XAttribute("algn", "ctr"),
            PhSolidFill(),
            new XElement(A_prstDash, new XAttribute("val", "solid")));
}
