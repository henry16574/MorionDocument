using System;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetVisualsXmlWriter
{
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    public static XElement? BuildSheetPrElement(WorksheetBuilder ws, XNamespace s)
    {
        bool hasTabColor = !string.IsNullOrEmpty(ws.TabColorHex);
        bool hasOutlinePr = ws.OutlinePrConfig is not null;
        bool hasFitToPage = ws.PageSetupConfig.FitToWidthPages.HasValue;
        if (!hasTabColor && !hasOutlinePr && !hasFitToPage)
        {
            return null;
        }

        // Strict ECMA-376 CT_SheetPr child order: tabColor, outlinePr, pageSetUpPr.
        var sheetPr = new XElement(s + "sheetPr");
        if (hasTabColor)
        {
            sheetPr.Add(new XElement(s + "tabColor", new XAttribute("rgb", ws.TabColorHex!)));
        }

        if (ws.OutlinePrConfig is { } outlinePr)
        {
            var ol = new XElement(s + "outlinePr");
            if (!outlinePr.SummaryBelow) ol.Add(new XAttribute("summaryBelow", "0"));
            if (!outlinePr.SummaryRight) ol.Add(new XAttribute("summaryRight", "0"));
            sheetPr.Add(ol);
        }

        if (hasFitToPage)
        {
            sheetPr.Add(new XElement(s + "pageSetUpPr", new XAttribute("fitToPage", "1")));
        }

        return sheetPr;
    }

    public static XElement? BuildHeaderFooterElement(WorksheetBuilder ws, XNamespace s)
    {
        ExcelHeaderFooterOptions? cfg = ws.PageSetupConfig.HeaderFooterConfig;
        string? oddHeader = cfg?.OddHeader;

        DocumentWatermarkOptions? wm = ws.WatermarkOptions;
        if (wm is not null && !string.IsNullOrWhiteSpace(wm.Text))
        {
            oddHeader = FormatWatermarkHeaderText(wm);
        }

        string? oddFooter = cfg?.OddFooter;
        string? evenHeader = cfg?.EvenHeader;
        string? evenFooter = cfg?.EvenFooter;
        string? firstHeader = cfg?.FirstHeader;
        string? firstFooter = cfg?.FirstFooter;

        if (string.IsNullOrEmpty(oddHeader) &&
            string.IsNullOrEmpty(oddFooter) &&
            string.IsNullOrEmpty(evenHeader) &&
            string.IsNullOrEmpty(evenFooter) &&
            string.IsNullOrEmpty(firstHeader) &&
            string.IsNullOrEmpty(firstFooter))
        {
            return null;
        }

        var hf = new XElement(s + "headerFooter");
        bool diffOddEven = (cfg?.DifferentOddEven ?? false) || !string.IsNullOrEmpty(evenHeader) || !string.IsNullOrEmpty(evenFooter);
        bool diffFirst = (cfg?.DifferentFirst ?? false) || !string.IsNullOrEmpty(firstHeader) || !string.IsNullOrEmpty(firstFooter);
        if (diffOddEven) hf.Add(new XAttribute("differentOddEven", "1"));
        if (diffFirst) hf.Add(new XAttribute("differentFirst", "1"));

        // Strict ECMA-376 CT_HeaderFooter sequence: oddHeader, oddFooter, evenHeader, evenFooter, firstHeader, firstFooter.
        if (!string.IsNullOrEmpty(oddHeader)) hf.Add(new XElement(s + "oddHeader", OoxmlXmlSecurity.StripInvalidXmlChars(oddHeader)));
        if (!string.IsNullOrEmpty(oddFooter)) hf.Add(new XElement(s + "oddFooter", OoxmlXmlSecurity.StripInvalidXmlChars(oddFooter)));
        if (!string.IsNullOrEmpty(evenHeader)) hf.Add(new XElement(s + "evenHeader", OoxmlXmlSecurity.StripInvalidXmlChars(evenHeader)));
        if (!string.IsNullOrEmpty(evenFooter)) hf.Add(new XElement(s + "evenFooter", OoxmlXmlSecurity.StripInvalidXmlChars(evenFooter)));
        if (!string.IsNullOrEmpty(firstHeader)) hf.Add(new XElement(s + "firstHeader", OoxmlXmlSecurity.StripInvalidXmlChars(firstHeader)));
        if (!string.IsNullOrEmpty(firstFooter)) hf.Add(new XElement(s + "firstFooter", OoxmlXmlSecurity.StripInvalidXmlChars(firstFooter)));
        return hf;
    }

    internal static string FormatWatermarkHeaderText(DocumentWatermarkOptions wm)
    {
        string safeFont = OoxmlXmlSecurity.StripInvalidXmlChars(wm.FontName)
            .Replace("\"", string.Empty, StringComparison.Ordinal);
        int fontSize = Math.Clamp((int)Math.Round(wm.FontSizePt), 6, 409);
        string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(wm.Text)
            .Replace("&", "&&", StringComparison.Ordinal);

        return string.Format(
            CultureInfo.InvariantCulture,
            "&C&\"{0},Regular\"&{1}&K{2}{3}",
            safeFont,
            fontSize,
            wm.ColorHex,
            safeText);
    }

    public static XElement? EmitPictureElement(
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string sheetPart,
        ref int mediaCounter,
        XNamespace s,
        XNamespace r)
    {
        byte[]? bytes = null;
        OoxmlImageInfo? info = null;

        if (ws.BackgroundImageOptions?.ImageBytes is { } bgBytes && ws.BackgroundImageOptions.ImageInfo is { } bgInfo)
        {
            bytes = bgBytes;
            info = bgInfo;
        }
        else if (ws.WatermarkOptions?.ImageBytes is { } wmBytes && ws.WatermarkOptions.ImageInfo is { } wmInfo)
        {
            bytes = wmBytes;
            info = wmInfo;
        }

        if (bytes is null || info is null)
        {
            return null;
        }

        OoxmlImageInfo resolvedInfo = info.Value;
        if (resolvedInfo.Format == OoxmlImageFormat.Svg)
        {
            bytes = Media.OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(bytes, resolvedInfo.WidthPx, resolvedInfo.HeightPx);
            resolvedInfo = OoxmlImageHelper.Inspect(bytes);
        }

        mediaCounter++;
        string mediaPath = $"xl/media/image{mediaCounter}.{resolvedInfo.Extension}";
        pkg.AddBinaryPart(mediaPath, bytes, resolvedInfo.Extension, resolvedInfo.ContentType);
        string rid = pkg.AddRelationship(sheetPart, RelImage, $"../media/image{mediaCounter}.{resolvedInfo.Extension}");
        return new XElement(s + "picture", new XAttribute(r + "id", rid));
    }
}
