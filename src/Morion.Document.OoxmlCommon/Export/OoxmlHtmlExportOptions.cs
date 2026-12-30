using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Export;

/// <summary>
/// Options controlling HTML5 export for Word, PowerPoint, and Excel OOXML packages.
/// </summary>
public sealed class OoxmlHtmlExportOptions
{
    /// <summary>Gets or sets the title override.</summary>
    public string? TitleOverride { get; set; }
    /// <summary>Gets or sets the include default styles.</summary>
    public bool IncludeDefaultStyles { get; set; } = true;
    /// <summary>Gets or sets the embed images as base64.</summary>
    public bool EmbedImagesAsBase64 { get; set; } = true;
    /// <summary>Gets or sets the include charts as svg.</summary>
    public bool IncludeChartsAsSvg { get; set; } = true;
    /// <summary>Gets or sets the include speaker notes.</summary>
    public bool IncludeSpeakerNotes { get; set; } = true;
    /// <summary>Gets or sets the include comments and footnotes.</summary>
    public bool IncludeCommentsAndFootnotes { get; set; } = true;
    /// <summary>Gets or sets the dark mode.</summary>
    public bool DarkMode { get; set; }
    /// <summary>Gets or sets the theme.</summary>
    public OoxmlTheme? Theme { get; set; }
}

internal readonly record struct HtmlRelEntry(string Target, bool IsExternal);

internal static class HtmlExportShared
{
    public static string Encode(string? text) =>
        WebUtility.HtmlEncode(text ?? string.Empty);

    public static string? SanitizeLinkUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        string trimmed = rawUrl.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsControl(trimmed[i]))
            {
                return null;
            }
        }

        if (trimmed.StartsWith('#'))
        {
            return trimmed;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
            (string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, "mailto", StringComparison.OrdinalIgnoreCase)))
        {
            return trimmed;
        }

        return null;
    }

    public static string NormalizeCssHex(string? hex, string fallback = "000000")
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return "#" + fallback;
        }

        try
        {
            return "#" + DocumentColor.NormalizeHex(hex, fallback);
        }
        catch (ArgumentException)
        {
            return "#" + fallback;
        }
    }

    public static string? BuildImageDataUri(TemplatePackage pkg, string partPath)
    {
        string norm;
        try
        {
            norm = TemplatePackage.NormalizePartPath(partPath);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        if (!pkg.BinaryParts.TryGetValue(norm, out byte[]? bytes) || bytes.Length == 0)
        {
            string unescaped;
            try
            {
                unescaped = TemplatePackage.NormalizePartPath(Uri.UnescapeDataString(partPath));
            }
            catch (InvalidDataException)
            {
                return null;
            }

            if (string.Equals(unescaped, norm, StringComparison.OrdinalIgnoreCase) ||
                !pkg.BinaryParts.TryGetValue(unescaped, out bytes) ||
                bytes.Length == 0)
            {
                return null;
            }

            norm = unescaped;
        }

        string contentType;
        try
        {
            OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
            contentType = info.ContentType;
        }
        catch (InvalidDataException)
        {
            contentType = Path.GetExtension(norm).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                ".svg" => "image/svg+xml",
                _ => "application/octet-stream"
            };
        }

        return $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";
    }

    public static string BuildDrawingMlImageEffectCss(XElement? blip, XElement? spPr, bool includeOpacity = true)
    {
        var css = new StringBuilder();
        if (includeOpacity && blip is not null)
        {
            XElement? alphaMod = blip.Elements().FirstOrDefault(e => e.Name.LocalName == "alphaModFix");
            if (double.TryParse((string?)alphaMod?.Attribute("amt"), NumberStyles.Float, CultureInfo.InvariantCulture, out double amt) &&
                amt >= 0 && amt < 99999)
            {
                css.Append(CultureInfo.InvariantCulture, $"opacity:{amt / 100000.0:0.##};");
            }
        }

        if (spPr is not null)
        {
            XElement? prstGeom = spPr.Elements().FirstOrDefault(e => e.Name.LocalName == "prstGeom");
            string? prst = (string?)prstGeom?.Attribute("prst");
            if (string.Equals(prst, "ellipse", StringComparison.OrdinalIgnoreCase))
            {
                css.Append("border-radius:50%;");
            }
            else if (string.Equals(prst, "roundRect", StringComparison.OrdinalIgnoreCase))
            {
                XElement? gd = prstGeom?.Descendants().FirstOrDefault(e => e.Name.LocalName == "gd" && (string?)e.Attribute("name") == "adj");
                string? fmla = (string?)gd?.Attribute("fmla");
                double pct = 8.0;
                if (!string.IsNullOrWhiteSpace(fmla) &&
                    fmla.StartsWith("val ", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(fmla.AsSpan(4).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double adj) &&
                    double.IsFinite(adj))
                {
                    pct = Math.Clamp(adj / 1000.0, 0.0, 50.0);
                }
                css.Append(CultureInfo.InvariantCulture, $"border-radius:{pct:0.##}%;");
            }

            XElement? effectLst = spPr.Elements().FirstOrDefault(e => e.Name.LocalName == "effectLst");
            if (effectLst is not null)
            {
                XElement? blur = effectLst.Elements().FirstOrDefault(e => e.Name.LocalName == "blur");
                if (double.TryParse((string?)blur?.Attribute("rad"), NumberStyles.Float, CultureInfo.InvariantCulture, out double blurEmu) && double.IsFinite(blurEmu) && blurEmu > 0)
                {
                    double blurPx = Math.Clamp(blurEmu / 9525.0, 0.5, 40.0);
                    css.Append(CultureInfo.InvariantCulture, $"filter:blur({blurPx:0.##}px);");
                }

                XElement? outerShdw = effectLst.Elements().FirstOrDefault(e => e.Name.LocalName == "outerShdw");
                if (outerShdw is not null)
                {
                    double shBlurPx = double.TryParse((string?)outerShdw.Attribute("blurRad"), NumberStyles.Float, CultureInfo.InvariantCulture, out double bEmu) && double.IsFinite(bEmu) ? Math.Clamp(bEmu / 9525.0, 0.0, 200.0) : 6.0;
                    double distPx = double.TryParse((string?)outerShdw.Attribute("dist"), NumberStyles.Float, CultureInfo.InvariantCulture, out double dEmu) && double.IsFinite(dEmu) ? Math.Clamp(dEmu / 9525.0, 0.0, 200.0) : 4.0;
                    double deg = double.TryParse((string?)outerShdw.Attribute("dir"), NumberStyles.Float, CultureInfo.InvariantCulture, out double dirRaw) && double.IsFinite(dirRaw) ? dirRaw / 60000.0 : 90.0;
                    double ox = Math.Cos(deg * Math.PI / 180.0) * distPx;
                    double oy = Math.Sin(deg * Math.PI / 180.0) * distPx;
                    double shAlpha = double.TryParse((string?)outerShdw.Descendants().FirstOrDefault(e => e.Name.LocalName == "alpha")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double aVal) && double.IsFinite(aVal)
                        ? Math.Clamp(aVal / 100000.0, 0.0, 1.0)
                        : 0.25;
                    css.Append(CultureInfo.InvariantCulture, $"box-shadow:{ox:0.##}px {oy:0.##}px {shBlurPx:0.##}px rgba(0,0,0,{shAlpha:0.##});");
                }
            }
        }

        return css.ToString();
    }

    public static Dictionary<string, HtmlRelEntry> GetRelationships(TemplatePackage pkg, string sourcePartPath)
    {
        var map = new Dictionary<string, HtmlRelEntry>(StringComparer.Ordinal);
        string relsPath = string.IsNullOrEmpty(sourcePartPath)
            ? "_rels/.rels"
            : TemplatePackage.BuildRelsPath(sourcePartPath);

        if (!pkg.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return map;
        }

        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target))
            {
                continue;
            }

            bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            string resolved = isExternal ? target : OoxmlPackageValidator.ResolveTargetPath(sourceDir, target);
            map[id] = new HtmlRelEntry(resolved, isExternal);
        }

        return map;
    }

    public static (string? Title, string? Author, string? Subject) ExtractCoreMetadata(TemplatePackage pkg)
    {
        if (!pkg.XmlParts.TryGetValue("docProps/core.xml", out XDocument? coreDoc) || coreDoc.Root is null)
        {
            return (null, null, null);
        }

        string? title = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value;
        string? author = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value;
        string? subject = coreDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "subject")?.Value;
        return (title, author, subject);
    }

    public static string BuildDocumentHead(
        string title,
        string? author,
        string? subject,
        OoxmlHtmlExportOptions options,
        string? extraCss = null)
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
        sb.Append("<title>").Append(Encode(title)).AppendLine("</title>");
        if (!string.IsNullOrWhiteSpace(author))
        {
            sb.Append("<meta name=\"author\" content=\"").Append(Encode(author)).AppendLine("\">");
        }
        if (!string.IsNullOrWhiteSpace(subject))
        {
            sb.Append("<meta name=\"description\" content=\"").Append(Encode(subject)).AppendLine("\">");
        }

        if (options.IncludeDefaultStyles)
        {
            sb.AppendLine("<style>");
            sb.AppendLine(GetFluentCss(options));
            if (!string.IsNullOrEmpty(extraCss))
            {
                sb.AppendLine(extraCss);
            }
            sb.AppendLine("</style>");
        }

        sb.AppendLine("</head>");
        return sb.ToString();
    }

    public static string RenderWatermarkOverlay(string? text, string? imageDataUri, double opacity = 0.2, double rotationDeg = -35.0, string colorHex = "8A8A8A")
    {
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrEmpty(imageDataUri))
        {
            return string.Empty;
        }

        string opStr = Math.Clamp(opacity, 0.05, 1.0).ToString("0.##", CultureInfo.InvariantCulture);
        string rotStr = rotationDeg.ToString("0.##", CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(imageDataUri))
        {
            return $"<div class=\"morion-watermark\" aria-hidden=\"true\" style=\"opacity:{opStr};transform:translate(-50%,-50%) rotate({rotStr}deg);\"><img src=\"{imageDataUri}\" alt=\"\" style=\"max-width:420px;max-height:240px;object-fit:contain;\" /></div>";
        }

        string color = NormalizeCssHex(colorHex, DocumentFluentPalette.TextMuted);
        return $"<div class=\"morion-watermark\" aria-hidden=\"true\" style=\"opacity:{opStr};color:{color};transform:translate(-50%,-50%) rotate({rotStr}deg);\">{Encode(text)}</div>";
    }

    private static string GetFluentCss(OoxmlHtmlExportOptions options)
    {
        OoxmlTheme? theme = options.Theme;
        bool darkMode = options.DarkMode;

        string canvas = theme is not null ? NormalizeCssHex(theme.Colors.Canvas, DocumentFluentPalette.SurfaceCanvas) : (darkMode ? "#" + DocumentFluentPalette.DarkCanvas : "#" + DocumentFluentPalette.SurfaceCanvas);
        string card = theme is not null ? NormalizeCssHex(theme.Colors.Card, DocumentFluentPalette.SurfaceCard) : (darkMode ? "#" + DocumentFluentPalette.DarkCard : "#" + DocumentFluentPalette.SurfaceCard);
        string subtle = theme is not null ? NormalizeCssHex(theme.Colors.Subtle, DocumentFluentPalette.SurfaceSubtle) : (darkMode ? "#242424" : "#" + DocumentFluentPalette.SurfaceSubtle);
        string codeBg = theme is not null ? NormalizeCssHex(theme.Colors.CodeBackground, DocumentFluentPalette.SurfaceCode) : (darkMode ? "#1A1A1A" : "#" + DocumentFluentPalette.SurfaceCode);
        string stroke = theme is not null ? NormalizeCssHex(theme.Colors.StrokeSubtle, DocumentFluentPalette.StrokeSubtle) : (darkMode ? "#" + DocumentFluentPalette.DarkStroke : "#" + DocumentFluentPalette.StrokeSubtle);
        string textPrimary = theme is not null ? NormalizeCssHex(theme.Colors.TextPrimary, DocumentFluentPalette.TextPrimary) : (darkMode ? "#" + DocumentFluentPalette.DarkTextPrimary : "#" + DocumentFluentPalette.TextPrimary);
        string textSecondary = theme is not null ? NormalizeCssHex(theme.Colors.TextSecondary, DocumentFluentPalette.TextSecondary) : (darkMode ? "#" + DocumentFluentPalette.DarkTextSecondary : "#" + DocumentFluentPalette.TextSecondary);
        string brand = theme is not null ? NormalizeCssHex(theme.Colors.Primary, DocumentFluentPalette.BrandPrimary) : "#" + DocumentFluentPalette.BrandPrimary;
        string brandTint = theme is not null ? NormalizeCssHex(theme.Colors.PrimaryTint, DocumentFluentPalette.BrandPrimaryTint) : (darkMode ? "#163554" : "#" + DocumentFluentPalette.BrandPrimaryTint);
        string linkColor = theme is not null ? NormalizeCssHex(theme.Colors.Hyperlink, DocumentFluentPalette.BrandPrimary) : brand;
        string bodyFont = theme is not null
            ? BuildCssFontStack(theme.Typography.BodyFont, theme.Typography.EastAsiaFont, "system-ui, -apple-system, sans-serif")
            : "\"Segoe UI Variable Text\", \"Segoe UI\", \"Microsoft JhengHei\", system-ui, -apple-system, sans-serif";
        string headingFont = theme is not null
            ? BuildCssFontStack(theme.Typography.HeadingFont, theme.Typography.EastAsiaFont, "system-ui, -apple-system, sans-serif")
            : bodyFont;

        return $$"""
        :root {
          --bg-canvas: {{canvas}};
          --bg-card: {{card}};
          --bg-subtle: {{subtle}};
          --bg-code: {{codeBg}};
          --stroke: {{stroke}};
          --text-primary: {{textPrimary}};
          --text-secondary: {{textSecondary}};
          --brand: {{brand}};
          --brand-tint: {{brandTint}};
          --brand-link: {{linkColor}};
          --font-body: {{bodyFont}};
          --font-heading: {{headingFont}};
          --radius-card: 8px;
          --radius-ctrl: 4px;
        }
        * { box-sizing: border-box; }
        body {
          margin: 0;
          padding: 24px 16px;
          background: var(--bg-canvas);
          color: var(--text-primary);
          font-family: var(--font-body);
          line-height: 1.55;
        }
        a { color: var(--brand-link); text-decoration: underline; }
        .morion-shell { max-width: 1080px; margin: 0 auto; position: relative; }
        .morion-page {
          position: relative;
          background: var(--bg-card);
          border: 1px solid var(--stroke);
          border-radius: var(--radius-card);
          padding: 40px 48px;
          box-shadow: 0 4px 16px rgba(0, 0, 0, 0.08);
          overflow: hidden;
        }
        .morion-header, .morion-footer {
          font-size: 0.85rem;
          color: var(--text-secondary);
          border-bottom: 1px solid var(--stroke);
          padding-bottom: 10px;
          margin-bottom: 20px;
        }
        .morion-footer { border-bottom: none; border-top: 1px solid var(--stroke); padding-top: 10px; margin-top: 24px; margin-bottom: 0; }
        .morion-watermark {
          position: absolute;
          top: 50%;
          left: 50%;
          font-size: 3.5rem;
          font-weight: 700;
          letter-spacing: 0.08em;
          pointer-events: none;
          user-select: none;
          z-index: 1;
          white-space: nowrap;
        }
        .morion-content { position: relative; z-index: 2; }
        h1.doc-title { font-family: var(--font-heading); font-size: 2rem; margin: 0 0 8px; }
        p.doc-subtitle { font-size: 1.15rem; color: var(--text-secondary); margin: 0 0 20px; }
        h1, h2, h3, h4 { font-family: var(--font-heading); margin: 1.3em 0 0.45em; line-height: 1.25; }
        h1 { color: var(--brand); font-size: 1.55rem; }
        h2 { font-size: 1.3rem; }
        h3 { font-size: 1.12rem; }
        h4 { font-size: 1rem; }
        p { margin: 0 0 0.75em; }
        table { width: 100%; border-collapse: collapse; margin: 14px 0; font-size: 0.94rem; }
        th, td { border: 1px solid var(--stroke); padding: 8px 10px; vertical-align: top; }
        figure.doc-image { margin: 16px 0; text-align: center; }
        figure.doc-image img { max-width: 100%; height: auto; border-radius: var(--radius-ctrl); }
        figure.doc-chart { margin: 16px 0; text-align: center; }
        figure.doc-chart svg { max-width: 100%; height: auto; border-radius: var(--radius-card); }
        hr.page-break { border: none; border-top: 2px dashed var(--stroke); margin: 28px 0; page-break-after: always; }
        .doc-footnotes, .doc-comments {
          margin-top: 28px;
          padding: 16px 20px;
          background: var(--bg-subtle);
          border: 1px solid var(--stroke);
          border-radius: var(--radius-card);
        }
        .comment-card { padding: 8px 0; border-bottom: 1px solid var(--stroke); }
        .comment-card:last-child { border-bottom: none; }
        .comment-meta { font-size: 0.82rem; color: var(--text-secondary); }
        .slide-card {
          background: var(--bg-card);
          border: 1px solid var(--stroke);
          border-radius: var(--radius-card);
          margin: 0 auto 28px;
          overflow: hidden;
          box-shadow: 0 4px 16px rgba(0, 0, 0, 0.08);
        }
        .slide-stage { position: relative; width: 100%; aspect-ratio: 16 / 9; overflow: hidden; }
        .slide-el { position: absolute; box-sizing: border-box; overflow: hidden; }
        .slide-notes { padding: 14px 20px; background: var(--bg-subtle); border-top: 1px solid var(--stroke); font-size: 0.92rem; }
        .wb-tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 14px; }
        .wb-tab {
          background: var(--bg-card);
          color: var(--text-primary);
          border: 1px solid var(--stroke);
          border-radius: var(--radius-ctrl);
          padding: 7px 14px;
          cursor: pointer;
          font-weight: 600;
        }
        .wb-tab[aria-selected="true"] { background: var(--brand-tint); border-color: var(--brand); color: var(--brand); }
        .wb-panel { background: var(--bg-card); border: 1px solid var(--stroke); border-radius: var(--radius-card); padding: 18px; overflow-x: auto; }
        .wb-panel[hidden] { display: none; }
        .wb-num { text-align: right; font-variant-numeric: tabular-nums; }
        .wb-charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 16px; margin-top: 18px; }
        .wb-databar { position: relative; }
        .wb-databar-fill { position: absolute; left: 0; top: 2px; bottom: 2px; opacity: 0.25; pointer-events: none; }
        @media (max-width: 720px) {
          .morion-page { padding: 20px 16px; }
        }
        @media print {
          body { background: #FFFFFF; color: #000000; padding: 0; }
          .morion-page, .slide-card, .wb-panel { box-shadow: none; border-color: #D1D1D1; }
          .wb-tabs { display: none; }
          .wb-panel[hidden] { display: block !important; page-break-before: always; }
        }
        """;
    }

    private static string BuildCssFontStack(string primaryFont, string? eastAsiaFont, string fallback)
    {
        string p = SanitizeCssFontName(primaryFont, "Segoe UI");
        string? ea = string.IsNullOrWhiteSpace(eastAsiaFont) ? null : SanitizeCssFontName(eastAsiaFont, "Microsoft JhengHei");
        return ea is not null && !string.Equals(p, ea, StringComparison.OrdinalIgnoreCase)
            ? $"\"{p}\", \"{ea}\", {fallback}"
            : $"\"{p}\", {fallback}";
    }

    private static string SanitizeCssFontName(string raw, string fallback)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c) || c is ' ' or '-' or '_') sb.Append(c);
        }
        string clean = sb.ToString().Trim();
        return clean.Length > 0 ? clean : fallback;
    }
}
