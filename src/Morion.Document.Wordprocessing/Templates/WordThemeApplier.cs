using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Styling;
using Morion.Document.Word;

namespace Morion.Document.Templates;

internal static class WordThemeApplier
{
    private static readonly XNamespace W = WordStylesWriter.W;

    private const string RelWordStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string WordStylesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml";

    private static readonly string[] StyleChildOrder =
    {
        "name", "aliases", "basedOn", "next", "link", "autoRedefine", "hidden", "uiPriority",
        "semiHidden", "unhideWhenUsed", "qFormat", "locked", "personal", "personalCompose",
        "personalReply", "rsid", "pPr", "rPr", "tblPr", "trPr", "tcPr", "tblStylePr"
    };

    private static readonly string[] RPrChildOrder =
    {
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike",
        "outline", "shadow", "emboss", "imprint", "noProof", "snapToGrid", "vanish", "webHidden",
        "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect",
        "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout",
        "specVanish", "oMath", "rPrChange"
    };

    internal static void ApplyToWord(TemplatePackage pkg, OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(pkg);
        ArgumentNullException.ThrowIfNull(theme);

        OoxmlThemeApplierShared.EnsureThemePart(pkg, "word/document.xml", "word/theme/theme1.xml", "theme/theme1.xml", theme);
        UpdateWordStyles(pkg, theme);

        var editor = new WordTemplateEditor(pkg);
        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultPageBackgroundHex))
        {
            editor.SetBackgroundColor(theme.Styles.DefaultPageBackgroundHex);
            if (pkg.XmlParts.TryGetValue("word/document.xml", out XDocument? wordDoc) &&
                wordDoc.Root?.Element(W + "background") is { } bgElem)
            {
                bgElem.SetAttributeValue(W + "themeColor", null);
                bgElem.SetAttributeValue(W + "themeTint", null);
                bgElem.SetAttributeValue(W + "themeShade", null);
            }
        }

        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultWatermarkText))
        {
            editor.SetWatermark(theme.Styles.DefaultWatermarkText, wm => wm
                .Color(theme.Styles.DefaultWatermarkColorHex)
                .Opacity(theme.Styles.DefaultWatermarkOpacity)
                .Rotation(theme.Styles.DefaultWatermarkRotation));
        }
    }

    internal static void SaveWordPackage(TemplatePackage pkg, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".dotx", StringComparison.OrdinalIgnoreCase))
        {
            pkg.SetMainPartContentType("word/document.xml", OoxmlThemeApplierShared.DotxMainContentType);
            pkg.Save(path);
            return;
        }

        pkg.SetMainPartContentType("word/document.xml", OoxmlThemeApplierShared.DocxMainContentType);
        if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
        {
            string xml = FlatOpcXmlConverter.ToFlatOpcXml(pkg.ToBytes(), OoxmlDocumentKind.Word);
            OoxmlThemeApplierShared.WriteUtf8File(path, xml);
            return;
        }

        pkg.Save(path);
    }

    private static void UpdateWordStyles(TemplatePackage pkg, OoxmlTheme theme)
    {
        if (!pkg.XmlParts.TryGetValue("word/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
        {
            stylesDoc = WordStylesWriter.BuildStylesXml(new WordDocumentBuilder());
            pkg.XmlParts["word/styles.xml"] = stylesDoc;
            pkg.SetOverrideContentType("word/styles.xml", WordStylesContentType);
            XDocument docRels = pkg.GetOrCreateRels("word/document.xml");
            if (!docRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Type"), RelWordStyles, StringComparison.Ordinal)))
            {
                pkg.AddRelationship("word/document.xml", RelWordStyles, "styles.xml");
            }
        }

        XElement root = stylesDoc.Root!;
        OoxmlTypographyStyle typo = theme.Typography;
        OoxmlThemeColors colors = theme.Colors;

        XElement? docDefaults = root.Element(W + "docDefaults");
        if (docDefaults is null)
        {
            docDefaults = new XElement(W + "docDefaults");
            root.AddFirst(docDefaults);
        }

        XElement? rPrDefault = docDefaults.Element(W + "rPrDefault");
        if (rPrDefault is null)
        {
            rPrDefault = new XElement(W + "rPrDefault");
            docDefaults.AddFirst(rPrDefault);
        }

        XElement? defaultRPr = rPrDefault.Element(W + "rPr");
        if (defaultRPr is null)
        {
            defaultRPr = new XElement(W + "rPr");
            rPrDefault.Add(defaultRPr);
        }

        SetWordRunFormatting(defaultRPr, typo.BodyFont, typo.EastAsiaFont, typo.BodySizePt, colors.TextPrimary);

        XElement? pPrDefault = docDefaults.Element(W + "pPrDefault");
        if (pPrDefault is not null)
        {
            XElement? pPr = pPrDefault.Element(W + "pPr");
            XElement? spacing = pPr?.Element(W + "spacing");
            if (spacing is not null)
            {
                int lineVal = (int)Math.Max(120, Math.Round(typo.LineSpacing * 240.0));
                spacing.SetAttributeValue(W + "line", lineVal.ToString(CultureInfo.InvariantCulture));
                spacing.SetAttributeValue(W + "lineRule", "auto");
            }
        }

        UpdateNamedWordStyle(root, "Title", typo.HeadingFont, typo.EastAsiaFont, typo.TitleSizePt, colors.Primary);
        UpdateNamedWordStyle(root, "Subtitle", typo.BodyFont, typo.EastAsiaFont, typo.SubtitleSizePt, colors.TextSecondary);
        UpdateNamedWordStyle(root, "Heading1", typo.HeadingFont, typo.EastAsiaFont, typo.H1SizePt, colors.Primary);
        UpdateNamedWordStyle(root, "Heading2", typo.HeadingFont, typo.EastAsiaFont, typo.H2SizePt, colors.PrimaryDark);
        UpdateNamedWordStyle(root, "Heading3", typo.HeadingFont, typo.EastAsiaFont, typo.H3SizePt, colors.TextPrimary);
        UpdateNamedWordStyle(root, "Heading4", typo.HeadingFont, typo.EastAsiaFont, typo.H4SizePt, colors.TextPrimary);
        UpdateNamedWordStyle(root, "TOCHeading", typo.HeadingFont, typo.EastAsiaFont, null, colors.Primary);
        UpdateNamedWordStyle(root, "Hyperlink", null, null, null, colors.Hyperlink);
    }

    private static void UpdateNamedWordStyle(
        XElement stylesRoot,
        string styleId,
        string? latinFont,
        string? eastAsiaFont,
        double? sizePt,
        string colorHex)
    {
        XElement? style = stylesRoot.Elements(W + "style")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute(W + "styleId"), styleId, StringComparison.OrdinalIgnoreCase));
        if (style is null)
        {
            return;
        }

        XElement? rPr = style.Element(W + "rPr");
        if (rPr is null)
        {
            rPr = new XElement(W + "rPr");
            TemplateXmlHelpers.InsertElementInSchemaOrder(style, rPr, StyleChildOrder);
        }

        SetWordRunFormatting(rPr, latinFont, eastAsiaFont, sizePt, colorHex);
    }

    private static void SetWordRunFormatting(
        XElement rPr,
        string? latinFont,
        string? eastAsiaFont,
        double? sizePt,
        string? colorHex)
    {
        bool hasLatin = !string.IsNullOrWhiteSpace(latinFont);
        bool hasEastAsia = !string.IsNullOrWhiteSpace(eastAsiaFont);
        if (hasLatin || hasEastAsia)
        {
            XElement? rFonts = rPr.Element(W + "rFonts");
            if (rFonts is null)
            {
                rFonts = new XElement(W + "rFonts");
                TemplateXmlHelpers.InsertElementInSchemaOrder(rPr, rFonts, RPrChildOrder);
            }

            if (hasLatin)
            {
                rFonts.SetAttributeValue(W + "ascii", latinFont);
                rFonts.SetAttributeValue(W + "hAnsi", latinFont);
                rFonts.SetAttributeValue(W + "cs", latinFont);
                rFonts.SetAttributeValue(W + "asciiTheme", null);
                rFonts.SetAttributeValue(W + "hAnsiTheme", null);
                rFonts.SetAttributeValue(W + "csTheme", null);
            }

            if (hasEastAsia)
            {
                rFonts.SetAttributeValue(W + "eastAsia", eastAsiaFont);
                rFonts.SetAttributeValue(W + "eastAsiaTheme", null);
            }
        }

        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            XElement? color = rPr.Element(W + "color");
            if (color is null)
            {
                color = new XElement(W + "color");
                TemplateXmlHelpers.InsertElementInSchemaOrder(rPr, color, RPrChildOrder);
            }

            color.SetAttributeValue(W + "val", DocumentColor.NormalizeHex(colorHex));
            color.SetAttributeValue(W + "themeColor", null);
            color.SetAttributeValue(W + "themeTint", null);
            color.SetAttributeValue(W + "themeShade", null);
        }

        if (sizePt.HasValue)
        {
            string halfPt = OoxmlUnits.PointsToHalfPoints(sizePt.Value).ToString(CultureInfo.InvariantCulture);
            UpsertWordHalfPointAttr(rPr, "sz", halfPt);
            UpsertWordHalfPointAttr(rPr, "szCs", halfPt);
        }
    }

    private static void UpsertWordHalfPointAttr(XElement rPr, string localName, string halfPt)
    {
        XElement? el = rPr.Element(W + localName);
        if (el is null)
        {
            el = new XElement(W + localName);
            TemplateXmlHelpers.InsertElementInSchemaOrder(rPr, el, RPrChildOrder);
        }

        el.SetAttributeValue(W + "val", halfPt);
    }
}
