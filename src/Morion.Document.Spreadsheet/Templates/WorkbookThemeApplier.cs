using System;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

internal static class WorkbookThemeApplier
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly string[] ExcelFontChildOrder =
    {
        "b", "i", "strike", "condense", "extend", "outline", "shadow", "u", "vertAlign",
        "sz", "color", "name", "family", "charset", "scheme"
    };

    internal static void ApplyToWorkbook(TemplatePackage pkg, OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(pkg);
        ArgumentNullException.ThrowIfNull(theme);

        OoxmlThemeApplierShared.EnsureThemePart(pkg, "xl/workbook.xml", "xl/theme/theme1.xml", "theme/theme1.xml", theme);

        if (!pkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
        {
            return;
        }

        XElement? firstFont = stylesDoc.Root.Element(S + "fonts")?.Element(S + "font");
        if (firstFont is not null)
        {
            string fontSizeStr = theme.Typography.ExcelFontSizePt.ToString("G", CultureInfo.InvariantCulture);
            UpsertExcelFontChild(firstFont, "sz", fontSizeStr);

            string fontName = string.IsNullOrWhiteSpace(theme.Typography.BodyFont)
                ? theme.Typography.EastAsiaFont
                : theme.Typography.BodyFont;
            UpsertExcelFontChild(firstFont, "name", OoxmlXmlSecurity.StripInvalidXmlChars(fontName));
            firstFont.Element(S + "scheme")?.Remove();
        }

        if (stylesDoc.Root.Element(S + "tableStyles") is { } tableStyles)
        {
            if (!string.IsNullOrWhiteSpace(theme.Styles.ExcelTableStyle))
            {
                tableStyles.SetAttributeValue("defaultTableStyle", theme.Styles.ExcelTableStyle);
            }

            if (!string.IsNullOrWhiteSpace(theme.Styles.ExcelPivotStyle))
            {
                tableStyles.SetAttributeValue("defaultPivotStyle", theme.Styles.ExcelPivotStyle);
            }
        }
    }

    internal static void SaveWorkbookPackage(TemplatePackage pkg, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string ext = Path.GetExtension(path);
        pkg.SetMainPartContentType("xl/workbook.xml",
            string.Equals(ext, ".xltx", StringComparison.OrdinalIgnoreCase)
                ? OoxmlThemeApplierShared.XltxMainContentType
                : OoxmlThemeApplierShared.XlsxMainContentType);
        pkg.Save(path);
    }

    private static void UpsertExcelFontChild(XElement fontElem, string localName, string value)
    {
        XElement? child = fontElem.Element(S + localName);
        if (child is null)
        {
            child = new XElement(S + localName);
            TemplateXmlHelpers.InsertElementInSchemaOrder(fontElem, child, ExcelFontChildOrder);
        }

        child.SetAttributeValue("val", value);
    }
}
