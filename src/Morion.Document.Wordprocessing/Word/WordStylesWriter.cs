using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal static class WordStylesWriter
{
    internal static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly XName XmlnsW = XNamespace.Xmlns + "w";
    private static readonly XName W_styles = W + "styles";
    private static readonly XName W_docDefaults = W + "docDefaults";
    private static readonly XName W_rPrDefault = W + "rPrDefault";
    private static readonly XName W_pPrDefault = W + "pPrDefault";
    private static readonly XName W_rPr = W + "rPr";
    private static readonly XName W_pPr = W + "pPr";
    private static readonly XName W_rFonts = W + "rFonts";
    private static readonly XName W_ascii = W + "ascii";
    private static readonly XName W_hAnsi = W + "hAnsi";
    private static readonly XName W_eastAsia = W + "eastAsia";
    private static readonly XName W_cs = W + "cs";
    private static readonly XName W_color = W + "color";
    private static readonly XName W_val = W + "val";
    private static readonly XName W_sz = W + "sz";
    private static readonly XName W_szCs = W + "szCs";
    private static readonly XName W_spacing = W + "spacing";
    private static readonly XName W_before = W + "before";
    private static readonly XName W_after = W + "after";
    private static readonly XName W_line = W + "line";
    private static readonly XName W_lineRule = W + "lineRule";
    private static readonly XName W_style = W + "style";
    private static readonly XName W_type = W + "type";
    private static readonly XName W_styleId = W + "styleId";
    private static readonly XName W_default = W + "default";
    private static readonly XName W_name = W + "name";
    private static readonly XName W_basedOn = W + "basedOn";
    private static readonly XName W_next = W + "next";
    private static readonly XName W_qFormat = W + "qFormat";
    private static readonly XName W_outlineLvl = W + "outlineLvl";
    private static readonly XName W_b = W + "b";
    private static readonly XName W_bCs = W + "bCs";
    private static readonly XName W_i = W + "i";
    private static readonly XName W_iCs = W + "iCs";
    private static readonly XName W_u = W + "u";
    private static readonly XName W_vertAlign = W + "vertAlign";
    private static readonly XName W_keepNext = W + "keepNext";
    private static readonly XName W_pBdr = W + "pBdr";
    private static readonly XName W_left = W + "left";
    private static readonly XName W_space = W + "space";
    private static readonly XName W_ind = W + "ind";
    private static readonly XName W_hanging = W + "hanging";

    private static readonly XName W_numbering = W + "numbering";
    private static readonly XName W_abstractNum = W + "abstractNum";
    private static readonly XName W_abstractNumId = W + "abstractNumId";
    private static readonly XName W_multiLevelType = W + "multiLevelType";
    private static readonly XName W_lvl = W + "lvl";
    private static readonly XName W_ilvl = W + "ilvl";
    private static readonly XName W_start = W + "start";
    private static readonly XName W_numFmt = W + "numFmt";
    private static readonly XName W_lvlText = W + "lvlText";
    private static readonly XName W_lvlJc = W + "lvlJc";
    private static readonly XName W_num = W + "num";
    private static readonly XName W_numId = W + "numId";
    private static readonly XName W_lvlOverride = W + "lvlOverride";
    private static readonly XName W_startOverride = W + "startOverride";

    private static readonly string[] BulletGlyphs = ["\u2022", "\u25E6", "\u25AA", "\u2022", "\u25E6", "\u25AA", "\u2022", "\u25E6", "\u25AA"];
    private static readonly string[] NumFormats = ["decimal", "lowerLetter", "lowerRoman", "decimal", "lowerLetter", "lowerRoman", "decimal", "lowerLetter", "lowerRoman"];

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly XmlWriterSettings Utf8Settings = new()
    {
        Encoding = Utf8NoBom,
        Indent = false,
        OmitXmlDeclaration = false,
        CloseOutput = false
    };

    private static readonly byte[] DefaultStylesUtf8 = BuildCachedDefaultStylesUtf8();
    private static readonly byte[] DefaultNumberingUtf8 = BuildCachedDefaultNumberingUtf8();
    private static readonly (OoxmlTheme Preset, byte[] StylesUtf8)[] CachedPresetStylesUtf8 = BuildCachedPresetStylesUtf8();

    internal static byte[]? TryGetCachedStylesUtf8(WordDocumentBuilder doc)
    {
        if (doc.CustomStyles.Count > 0)
        {
            return null;
        }

        OoxmlTheme? theme = doc.Theme;
        if (theme is null)
        {
            if (doc.DefaultFontSizePt == 10.5 &&
                string.Equals(doc.DefaultAsciiFont, "Segoe UI", StringComparison.Ordinal) &&
                string.Equals(doc.DefaultEastAsiaFont, "Microsoft JhengHei", StringComparison.Ordinal) &&
                string.Equals(doc.DefaultTextColorHex, DocumentFluentPalette.TextPrimary, StringComparison.Ordinal))
            {
                return DefaultStylesUtf8;
            }

            return null;
        }

        for (int i = 0; i < CachedPresetStylesUtf8.Length; i++)
        {
            OoxmlTheme preset = CachedPresetStylesUtf8[i].Preset;
            if (ReferenceEquals(theme, preset))
            {
                double expectedPt = preset.Typography.BodySizePt > 0 ? preset.Typography.BodySizePt : 10.5;
                if (doc.DefaultFontSizePt == expectedPt &&
                    string.Equals(doc.DefaultAsciiFont, preset.Typography.BodyFont, StringComparison.Ordinal) &&
                    string.Equals(doc.DefaultEastAsiaFont, preset.Typography.EastAsiaFont, StringComparison.Ordinal) &&
                    string.Equals(doc.DefaultTextColorHex, preset.Colors.TextPrimary, StringComparison.Ordinal))
                {
                    return CachedPresetStylesUtf8[i].StylesUtf8;
                }

                return null;
            }
        }

        return null;
    }

    internal static byte[]? TryGetCachedNumberingUtf8(WordDocumentBuilder doc)
    {
        if (doc.ListRestartDefinitions.Count > 0 || doc.CustomNumberings.Count > 0)
        {
            return null;
        }

        if (string.Equals(doc.DefaultAsciiFont, "Segoe UI", StringComparison.Ordinal) &&
            string.Equals(doc.DefaultEastAsiaFont, "Microsoft JhengHei", StringComparison.Ordinal))
        {
            return DefaultNumberingUtf8;
        }

        return null;
    }

    private static byte[] SerializeToUtf8(XDocument xdoc)
    {
        using var ms = new MemoryStream(4096);
        using (var xw = XmlWriter.Create(ms, Utf8Settings))
        {
            xdoc.Save(xw);
        }

        return ms.ToArray();
    }

    private static byte[] BuildCachedDefaultStylesUtf8()
    {
        var defaultDoc = new WordDocumentBuilder();
        return SerializeToUtf8(BuildStylesXml(defaultDoc));
    }

    private static byte[] BuildCachedDefaultNumberingUtf8()
    {
        var defaultDoc = new WordDocumentBuilder();
        return SerializeToUtf8(BuildNumberingXml(defaultDoc));
    }

    private static (OoxmlTheme Preset, byte[] StylesUtf8)[] BuildCachedPresetStylesUtf8()
    {
        IReadOnlyList<OoxmlTheme> presets = OoxmlThemePresets.All;
        var cache = new (OoxmlTheme, byte[])[presets.Count];
        for (int i = 0; i < presets.Count; i++)
        {
            var themedDoc = new WordDocumentBuilder().WithTheme(presets[i]);
            cache[i] = (presets[i], SerializeToUtf8(BuildStylesXml(themedDoc)));
        }

        return cache;
    }

    public static XDocument BuildStylesXml(WordDocumentBuilder doc)
    {
        string szHalf = OoxmlUnits.PointsToHalfPoints(doc.DefaultFontSizePt).ToString(CultureInfo.InvariantCulture);
        OoxmlTheme? theme = doc.Theme;
        string lineVal = theme is not null
            ? ((int)Math.Round(theme.Typography.LineSpacing * 240.0)).ToString(CultureInfo.InvariantCulture)
            : "276";

        var rPrDefault = new XElement(W_rPrDefault,
            new XElement(W_rPr,
                new XElement(W_rFonts,
                    new XAttribute(W_ascii, doc.DefaultAsciiFont),
                    new XAttribute(W_hAnsi, doc.DefaultAsciiFont),
                    new XAttribute(W_eastAsia, doc.DefaultEastAsiaFont),
                    new XAttribute(W_cs, doc.DefaultAsciiFont)),
                new XElement(W_color, new XAttribute(W_val, doc.DefaultTextColorHex)),
                new XElement(W_sz, new XAttribute(W_val, szHalf)),
                new XElement(W_szCs, new XAttribute(W_val, szHalf))));

        var pPrDefault = new XElement(W_pPrDefault,
            new XElement(W_pPr,
                new XElement(W_spacing,
                    new XAttribute(W_after, "120"),
                    new XAttribute(W_line, lineVal),
                    new XAttribute(W_lineRule, "auto"))));

        var root = new XElement(W_styles,
            new XAttribute(XmlnsW, W.NamespaceName),
            new XElement(W_docDefaults, rPrDefault, pPrDefault),
            BuildParagraphStyle("Normal", "Normal", isDefault: true, basedOn: null, next: null, qFormat: true),
            BuildParagraphStyle("Title", "Title", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true,
                theme: theme, sizePt: theme?.Typography.TitleSizePt, colorHex: theme?.Colors.TextPrimary, bold: true, useHeadingFont: true),
            BuildParagraphStyle("Subtitle", "Subtitle", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true,
                theme: theme, sizePt: theme?.Typography.SubtitleSizePt, colorHex: theme?.Colors.TextSecondary, bold: false, useHeadingFont: false),
            BuildParagraphStyle("Heading1", "heading 1", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true, outlineLvl: 0,
                theme: theme, sizePt: theme?.Typography.H1SizePt, colorHex: theme?.Colors.Primary, bold: true, useHeadingFont: true),
            BuildParagraphStyle("Heading2", "heading 2", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true, outlineLvl: 1,
                theme: theme, sizePt: theme?.Typography.H2SizePt, colorHex: theme?.Colors.TextPrimary, bold: true, useHeadingFont: true),
            BuildParagraphStyle("Heading3", "heading 3", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true, outlineLvl: 2,
                theme: theme, sizePt: theme?.Typography.H3SizePt, colorHex: theme?.Colors.TextPrimary, bold: true, useHeadingFont: true),
            BuildParagraphStyle("Heading4", "heading 4", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: true, outlineLvl: 3,
                theme: theme, sizePt: theme?.Typography.H4SizePt, colorHex: theme?.Colors.TextPrimary, bold: true, useHeadingFont: true),
            BuildQuoteStyle(theme),
            BuildTocHeadingStyle(theme),
            BuildTocLevelStyle("TOC1", "toc 1", leftIndentTwips: 0, afterTwips: 80),
            BuildTocLevelStyle("TOC2", "toc 2", leftIndentTwips: 220, afterTwips: 60),
            BuildTocLevelStyle("TOC3", "toc 3", leftIndentTwips: 440, afterTwips: 60),
            BuildParagraphStyle("TOCSummary", "TOC Summary", isDefault: false, basedOn: "Normal", next: "Normal", qFormat: false,
                theme: theme, sizePt: 9.5, colorHex: theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary),
            BuildHyperlinkCharacterStyle(theme),
            BuildAnnotationParagraphStyle("FootnoteText", "footnote text"),
            BuildFootnoteReferenceCharacterStyle(),
            BuildAnnotationParagraphStyle("EndnoteText", "endnote text"),
            BuildEndnoteReferenceCharacterStyle(),
            BuildAnnotationParagraphStyle("CommentText", "annotation text"),
            BuildCommentReferenceCharacterStyle());

        for (int i = 0; i < doc.CustomStyles.Count; i++)
        {
            root.Add(WordOoxmlParityXmlWriter.BuildCustomStyleElement(doc.CustomStyles[i]));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildNumberingXml(WordDocumentBuilder doc, OpcPackageWriter? pkg = null)
    {
        var bulletAbstract = new XElement(W_abstractNum,
            new XAttribute(W_abstractNumId, "1"),
            new XElement(W_multiLevelType, new XAttribute(W_val, "hybridMultilevel")));

        for (int lvl = 0; lvl < 9; lvl++)
        {
            int leftTwips = (lvl + 1) * 480;
            bulletAbstract.Add(new XElement(W_lvl,
                new XAttribute(W_ilvl, lvl.ToString(CultureInfo.InvariantCulture)),
                new XElement(W_start, new XAttribute(W_val, "1")),
                new XElement(W_numFmt, new XAttribute(W_val, "bullet")),
                new XElement(W_lvlText, new XAttribute(W_val, BulletGlyphs[lvl])),
                new XElement(W_lvlJc, new XAttribute(W_val, "left")),
                new XElement(W_pPr,
                    new XElement(W_ind,
                        new XAttribute(W_left, leftTwips.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute(W_hanging, "280"))),
                new XElement(W_rPr,
                    new XElement(W_rFonts,
                        new XAttribute(W_ascii, doc.DefaultAsciiFont),
                        new XAttribute(W_hAnsi, doc.DefaultAsciiFont),
                        new XAttribute(W_eastAsia, doc.DefaultEastAsiaFont)))));
        }

        var decimalAbstract = new XElement(W_abstractNum,
            new XAttribute(W_abstractNumId, "2"),
            new XElement(W_multiLevelType, new XAttribute(W_val, "hybridMultilevel")));

        for (int lvl = 0; lvl < 9; lvl++)
        {
            int leftTwips = (lvl + 1) * 480;
            string lvlText = string.Create(CultureInfo.InvariantCulture, $"%{lvl + 1}.");
            decimalAbstract.Add(new XElement(W_lvl,
                new XAttribute(W_ilvl, lvl.ToString(CultureInfo.InvariantCulture)),
                new XElement(W_start, new XAttribute(W_val, "1")),
                new XElement(W_numFmt, new XAttribute(W_val, NumFormats[lvl])),
                new XElement(W_lvlText, new XAttribute(W_val, lvlText)),
                new XElement(W_lvlJc, new XAttribute(W_val, "left")),
                new XElement(W_pPr,
                    new XElement(W_ind,
                        new XAttribute(W_left, leftTwips.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute(W_hanging, "320")))));
        }

        var root = new XElement(W_numbering,
            new XAttribute(XmlnsW, W.NamespaceName),
            bulletAbstract,
            decimalAbstract,
            new XElement(W_num,
                new XAttribute(W_numId, "1"),
                new XElement(W_abstractNumId, new XAttribute(W_val, "1"))),
            new XElement(W_num,
                new XAttribute(W_numId, "2"),
                new XElement(W_abstractNumId, new XAttribute(W_val, "2"))));

        for (int i = 0; i < doc.ListRestartDefinitions.Count; i++)
        {
            WordListRestartDefinition restart = doc.ListRestartDefinitions[i];
            root.Add(new XElement(W_num,
                new XAttribute(W_numId, restart.NumId.ToString(CultureInfo.InvariantCulture)),
                new XElement(W_abstractNumId, new XAttribute(W_val, restart.AbstractNumId.ToString(CultureInfo.InvariantCulture))),
                new XElement(W_lvlOverride,
                    new XAttribute(W_ilvl, restart.Level.ToString(CultureInfo.InvariantCulture)),
                    new XElement(W_startOverride, new XAttribute(W_val, restart.StartAt.ToString(CultureInfo.InvariantCulture))))));
        }

        WordExtendedParityXmlWriter.AppendCustomNumberingElements(root, doc, pkg);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement BuildParagraphStyle(
        string styleId,
        string name,
        bool isDefault,
        string? basedOn,
        string? next,
        bool qFormat,
        int? outlineLvl = null,
        OoxmlTheme? theme = null,
        double? sizePt = null,
        string? colorHex = null,
        bool bold = false,
        bool useHeadingFont = false)
    {
        var style = new XElement(W_style,
            new XAttribute(W_type, "paragraph"),
            new XAttribute(W_styleId, styleId));
        if (isDefault)
        {
            style.Add(new XAttribute(W_default, "1"));
        }

        style.Add(new XElement(W_name, new XAttribute(W_val, name)));
        if (!string.IsNullOrEmpty(basedOn))
        {
            style.Add(new XElement(W_basedOn, new XAttribute(W_val, basedOn)));
        }

        if (!string.IsNullOrEmpty(next))
        {
            style.Add(new XElement(W_next, new XAttribute(W_val, next)));
        }

        if (qFormat)
        {
            style.Add(new XElement(W_qFormat));
        }

        if (outlineLvl.HasValue)
        {
            style.Add(new XElement(W_pPr,
                new XElement(W_outlineLvl, new XAttribute(W_val, outlineLvl.Value.ToString(CultureInfo.InvariantCulture)))));
        }

        if (theme is not null && sizePt.HasValue && !string.IsNullOrEmpty(colorHex))
        {
            string latin = useHeadingFont ? theme.Typography.HeadingFont : theme.Typography.BodyFont;
            string sz = OoxmlUnits.PointsToHalfPoints(sizePt.Value).ToString(CultureInfo.InvariantCulture);
            var rPr = new XElement(W_rPr,
                new XElement(W_rFonts,
                    new XAttribute(W_ascii, latin),
                    new XAttribute(W_hAnsi, latin),
                    new XAttribute(W_eastAsia, theme.Typography.EastAsiaFont),
                    new XAttribute(W_cs, latin)));
            if (bold)
            {
                rPr.Add(new XElement(W_b));
                rPr.Add(new XElement(W_bCs));
            }

            rPr.Add(
                new XElement(W_color, new XAttribute(W_val, colorHex)),
                new XElement(W_sz, new XAttribute(W_val, sz)),
                new XElement(W_szCs, new XAttribute(W_val, sz)));
            style.Add(rPr);
        }

        return style;
    }

    private static XElement BuildQuoteStyle(OoxmlTheme? theme)
    {
        string borderHex = theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary;
        string textHex = theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        return new XElement(W_style,
            new XAttribute(W_type, "paragraph"),
            new XAttribute(W_styleId, "Quote"),
            new XElement(W_name, new XAttribute(W_val, "Quote")),
            new XElement(W_basedOn, new XAttribute(W_val, "Normal")),
            new XElement(W_next, new XAttribute(W_val, "Normal")),
            new XElement(W_qFormat),
            new XElement(W_pPr,
                new XElement(W_pBdr,
                    new XElement(W_left,
                        new XAttribute(W_val, "single"),
                        new XAttribute(W_sz, "18"),
                        new XAttribute(W_space, "8"),
                        new XAttribute(W_color, borderHex))),
                new XElement(W_ind, new XAttribute(W_left, "240"))),
            new XElement(W_rPr,
                new XElement(W_i),
                new XElement(W_iCs),
                new XElement(W_color, new XAttribute(W_val, textHex))));
    }

    private static XElement BuildTocHeadingStyle(OoxmlTheme? theme)
    {
        string color = theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary;
        var rPr = new XElement(W_rPr);
        if (theme is not null)
        {
            rPr.Add(new XElement(W_rFonts,
                new XAttribute(W_ascii, theme.Typography.HeadingFont),
                new XAttribute(W_hAnsi, theme.Typography.HeadingFont),
                new XAttribute(W_eastAsia, theme.Typography.EastAsiaFont),
                new XAttribute(W_cs, theme.Typography.HeadingFont)));
        }

        rPr.Add(
            new XElement(W_b),
            new XElement(W_bCs),
            new XElement(W_color, new XAttribute(W_val, color)),
            new XElement(W_sz, new XAttribute(W_val, "28")),
            new XElement(W_szCs, new XAttribute(W_val, "28")));

        return new XElement(W_style,
            new XAttribute(W_type, "paragraph"),
            new XAttribute(W_styleId, "TOCHeading"),
            new XElement(W_name, new XAttribute(W_val, "TOC Heading")),
            new XElement(W_basedOn, new XAttribute(W_val, "Heading1")),
            new XElement(W_next, new XAttribute(W_val, "Normal")),
            new XElement(W_qFormat),
            new XElement(W_pPr,
                new XElement(W_keepNext),
                new XElement(W_spacing, new XAttribute(W_before, "120"), new XAttribute(W_after, "80"))),
            rPr);
    }

    private static XElement BuildTocLevelStyle(string styleId, string name, int leftIndentTwips, int afterTwips)
    {
        var pPr = new XElement(W_pPr,
            new XElement(W_spacing, new XAttribute(W_after, afterTwips.ToString(CultureInfo.InvariantCulture))));
        if (leftIndentTwips > 0)
        {
            pPr.Add(new XElement(W_ind, new XAttribute(W_left, leftIndentTwips.ToString(CultureInfo.InvariantCulture))));
        }

        return new XElement(W_style,
            new XAttribute(W_type, "paragraph"),
            new XAttribute(W_styleId, styleId),
            new XElement(W_name, new XAttribute(W_val, name)),
            new XElement(W_basedOn, new XAttribute(W_val, "Normal")),
            new XElement(W_next, new XAttribute(W_val, "Normal")),
            pPr);
    }

    private static XElement BuildHyperlinkCharacterStyle(OoxmlTheme? theme) =>
        new(W_style,
            new XAttribute(W_type, "character"),
            new XAttribute(W_styleId, "Hyperlink"),
            new XElement(W_name, new XAttribute(W_val, "Hyperlink")),
            new XElement(W_rPr,
                new XElement(W_color, new XAttribute(W_val, theme?.Colors.Hyperlink ?? DocumentFluentPalette.BrandPrimary)),
                new XElement(W_u, new XAttribute(W_val, "single"))));

    private static XElement BuildAnnotationParagraphStyle(string styleId, string name) =>
        new(W_style,
            new XAttribute(W_type, "paragraph"),
            new XAttribute(W_styleId, styleId),
            new XElement(W_name, new XAttribute(W_val, name)),
            new XElement(W_basedOn, new XAttribute(W_val, "Normal")),
            new XElement(W_pPr,
                new XElement(W_spacing,
                    new XAttribute(W_after, "0"),
                    new XAttribute(W_line, "240"),
                    new XAttribute(W_lineRule, "auto"))),
            new XElement(W_rPr,
                new XElement(W_sz, new XAttribute(W_val, "18")),
                new XElement(W_szCs, new XAttribute(W_val, "18"))));

    private static XElement BuildFootnoteReferenceCharacterStyle() =>
        new(W_style,
            new XAttribute(W_type, "character"),
            new XAttribute(W_styleId, "FootnoteReference"),
            new XElement(W_name, new XAttribute(W_val, "footnote reference")),
            new XElement(W_rPr,
                new XElement(W_vertAlign, new XAttribute(W_val, "superscript"))));

    private static XElement BuildEndnoteReferenceCharacterStyle() =>
        new(W_style,
            new XAttribute(W_type, "character"),
            new XAttribute(W_styleId, "EndnoteReference"),
            new XElement(W_name, new XAttribute(W_val, "endnote reference")),
            new XElement(W_rPr,
                new XElement(W_vertAlign, new XAttribute(W_val, "superscript"))));

    private static XElement BuildCommentReferenceCharacterStyle() =>
        new(W_style,
            new XAttribute(W_type, "character"),
            new XAttribute(W_styleId, "CommentReference"),
            new XElement(W_name, new XAttribute(W_val, "annotation reference")),
            new XElement(W_rPr,
                new XElement(W_sz, new XAttribute(W_val, "16")),
                new XElement(W_szCs, new XAttribute(W_val, "16"))));
}
