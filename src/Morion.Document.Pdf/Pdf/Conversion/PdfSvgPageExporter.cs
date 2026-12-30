using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed SVG page exporter that converts parsed PDF pages (background fills/gradients,
/// vector rectangles, lines/rules, embedded raster images, and positioned text runs) into standalone
/// W3C SVG 1.1 documents without external rendering engines.
/// </summary>
internal static class PdfSvgPageExporter
{
    public static IReadOnlyList<string> ExportPages(
        byte[] pdfBytes,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (doc.PageCount == 0)
            return [];

        var targetPages = ResolvePages(pageNumbers1Based, doc.PageCount);
        var svgs = new List<string>(targetPages.Count);
        foreach (int pageNum in targetPages)
        {
            PdfReaderPage page = doc.GetPage(pageNum);
            PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, page);
            svgs.Add(BuildPageSvg(layout));
        }

        return svgs;
    }

    internal static string BuildPageSvg(PdfPageLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var sb = new StringBuilder(4096);
        string wStr = F(layout.WidthPt);
        string hStr = F(layout.HeightPt);

        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{wStr}pt\" height=\"{hStr}pt\" viewBox=\"0 0 {wStr} {hStr}\">\n");

        // Page backdrop
        string bgFill = NormalizeSvgColor(layout.BackgroundColorHex, "#FFFFFF");
        if (!string.IsNullOrWhiteSpace(layout.BackgroundGradientEndHex))
        {
            string bgEnd = NormalizeSvgColor(layout.BackgroundGradientEndHex, "#FFFFFF");
            double rad = layout.BackgroundGradientAngle * Math.PI / 180.0;
            double x2 = 0.5 + 0.5 * Math.Cos(rad);
            double y2 = 0.5 + 0.5 * Math.Sin(rad);
            double x1 = 1.0 - x2;
            double y1 = 1.0 - y2;
            sb.Append(CultureInfo.InvariantCulture,
                $"  <defs>\n    <linearGradient id=\"pageBgGrad\" x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\">\n" +
                $"      <stop offset=\"0%\" stop-color=\"{WebUtility.HtmlEncode(bgFill)}\" />\n" +
                $"      <stop offset=\"100%\" stop-color=\"{WebUtility.HtmlEncode(bgEnd)}\" />\n" +
                $"    </linearGradient>\n  </defs>\n");
            sb.Append(CultureInfo.InvariantCulture,
                $"  <rect x=\"0\" y=\"0\" width=\"{wStr}\" height=\"{hStr}\" fill=\"url(#pageBgGrad)\" />\n");
        }
        else
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"  <rect x=\"0\" y=\"0\" width=\"{wStr}\" height=\"{hStr}\" fill=\"{WebUtility.HtmlEncode(bgFill)}\" />\n");
        }

        if (layout.BackgroundImage is { EncodedBytes.Length: > 0 } bgImg)
        {
            AppendImageElement(sb, bgImg);
        }

        // Unified draw-order list so overlapping rectangles, paths, images, rules, and text preserve PDF z-order
        IReadOnlyList<PdfLayoutPath> layoutPaths = layout.Paths ?? [];
        var drawItems = new List<(int DrawOrder, int KindRank, int Index)>(
            layout.Rectangles.Count + layoutPaths.Count + layout.Images.Count + layout.Rules.Count + layout.TextRuns.Count);

        for (int i = 0; i < layout.Rectangles.Count; i++)
            drawItems.Add((layout.Rectangles[i].DrawOrder, 0, i));
        for (int i = 0; i < layoutPaths.Count; i++)
            drawItems.Add((layoutPaths[i].DrawOrder, 1, i));
        for (int i = 0; i < layout.Images.Count; i++)
            drawItems.Add((layout.Images[i].DrawOrder, 2, i));
        for (int i = 0; i < layout.Rules.Count; i++)
            drawItems.Add((layout.Rules[i].DrawOrder, 3, i));
        for (int i = 0; i < layout.TextRuns.Count; i++)
        {
            PdfLayoutTextRun run = layout.TextRuns[i];
            // ISO 32000-1 §9.3.6: Text rendering mode 3 is invisible (e.g. OCR searchable text layer)
            if (run.TextRenderMode == 3 || string.IsNullOrEmpty(run.Text)) continue;
            drawItems.Add((run.DrawOrder, 4, i));
        }

        drawItems.Sort(static (a, b) =>
        {
            int c = a.DrawOrder.CompareTo(b.DrawOrder);
            if (c != 0) return c;
            c = a.KindRank.CompareTo(b.KindRank);
            return c != 0 ? c : a.Index.CompareTo(b.Index);
        });

        foreach ((int _, int kind, int idx) in drawItems)
        {
            switch (kind)
            {
                case 0:
                {
                    PdfLayoutRect rect = layout.Rectangles[idx];
                    bool hasFill = !string.IsNullOrWhiteSpace(rect.FillColorHex);
                    bool hasStroke = !string.IsNullOrWhiteSpace(rect.StrokeColorHex) && rect.StrokeWidthPt > 0.0;
                    string fillAttr = hasFill ? WebUtility.HtmlEncode(NormalizeSvgColor(rect.FillColorHex, "#000000")) : "none";
                    string strokeAttr = hasStroke ? WebUtility.HtmlEncode(NormalizeSvgColor(rect.StrokeColorHex, "#000000")) : "none";
                    string opacityAttr = rect.Opacity < 0.999
                        ? (hasFill ? $" fill-opacity=\"{F(rect.Opacity)}\"" : string.Empty) +
                          (hasStroke ? $" stroke-opacity=\"{F(rect.Opacity)}\"" : string.Empty)
                        : string.Empty;
                    string strokeWidthAttr = hasStroke ? $" stroke-width=\"{F(rect.StrokeWidthPt)}\"" : string.Empty;
                    string radiusAttr = rect.CornerRadiusPt > 0.05
                        ? $" rx=\"{F(rect.CornerRadiusPt)}\" ry=\"{F(rect.CornerRadiusPt)}\""
                        : string.Empty;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"  <rect x=\"{F(rect.LeftPt)}\" y=\"{F(rect.TopPt)}\" width=\"{F(rect.WidthPt)}\" height=\"{F(rect.HeightPt)}\"{radiusAttr} fill=\"{fillAttr}\" stroke=\"{strokeAttr}\"{strokeWidthAttr}{opacityAttr} />\n");
                    break;
                }
                case 1:
                    AppendPathElement(sb, layoutPaths[idx]);
                    break;
                case 2:
                    AppendImageElement(sb, layout.Images[idx]);
                    break;
                case 3:
                {
                    PdfLayoutRule rule = layout.Rules[idx];
                    string strokeHex = NormalizeSvgColor(rule.ColorHex, "#1F2937");
                    sb.Append(CultureInfo.InvariantCulture,
                        $"  <line x1=\"{F(rule.X1Pt)}\" y1=\"{F(rule.Y1Pt)}\" x2=\"{F(rule.X2Pt)}\" y2=\"{F(rule.Y2Pt)}\" stroke=\"{WebUtility.HtmlEncode(strokeHex)}\" stroke-width=\"{F(Math.Max(0.4, rule.WidthPt))}\" />\n");
                    break;
                }
                case 4:
                {
                    PdfLayoutTextRun run = layout.TextRuns[idx];
                    string cleanText = OoxmlXmlSecurity.StripInvalidXmlChars(run.Text);
                    if (string.IsNullOrEmpty(cleanText)) break;
                    string fill = NormalizeSvgColor(run.ColorHex, "#111827");
                    string family = run.IsMonospace
                        ? "Consolas, 'Courier New', monospace"
                        : "Arial, 'Noto Sans TC', sans-serif";
                    string weight = run.IsBold ? " font-weight=\"bold\"" : string.Empty;
                    string style = run.IsItalic ? " font-style=\"italic\"" : string.Empty;
                    string opacityAttr = run.Opacity < 0.999 ? $" fill-opacity=\"{F(run.Opacity)}\"" : string.Empty;
                    double anchorX = run.OriginXPt ?? run.LeftPt;
                    double baselineY = run.BaselineTopDownPt > 0.01 ? run.BaselineTopDownPt : run.TopPt + run.FontSizePt * 0.85;
                    string transformAttr = Math.Abs(run.RotationDegrees) > 0.05
                        ? string.Create(CultureInfo.InvariantCulture, $" transform=\"rotate({F(-run.RotationDegrees)} {F(anchorX)} {F(baselineY)})\"")
                        : string.Empty;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"  <text x=\"{F(anchorX)}\" y=\"{F(baselineY)}\" font-family=\"{WebUtility.HtmlEncode(family)}\" font-size=\"{F(run.FontSizePt)}\" fill=\"{WebUtility.HtmlEncode(fill)}\"{weight}{style}{opacityAttr}{transformAttr}>{WebUtility.HtmlEncode(cleanText)}</text>\n");
                    break;
                }
            }
        }

        sb.Append("</svg>\n");
        return sb.ToString();
    }

    private static void AppendPathElement(StringBuilder sb, PdfLayoutPath path)
    {
        if (path.Segments.Count < 2) return;
        var d = new StringBuilder(path.Segments.Count * 20);
        for (int i = 0; i < path.Segments.Count; i++)
        {
            PdfPathSegment seg = path.Segments[i];
            if (i > 0) d.Append(' ');
            switch (seg.Verb)
            {
                case PdfPathVerb.MoveTo:
                    d.Append(CultureInfo.InvariantCulture, $"M {F(seg.X1Pt)} {F(seg.Y1Pt)}");
                    break;
                case PdfPathVerb.LineTo:
                    d.Append(CultureInfo.InvariantCulture, $"L {F(seg.X1Pt)} {F(seg.Y1Pt)}");
                    break;
                case PdfPathVerb.CubicTo:
                    d.Append(CultureInfo.InvariantCulture, $"C {F(seg.X1Pt)} {F(seg.Y1Pt)} {F(seg.X2Pt)} {F(seg.Y2Pt)} {F(seg.X3Pt)} {F(seg.Y3Pt)}");
                    break;
                case PdfPathVerb.Close:
                    d.Append('Z');
                    break;
            }
        }

        bool hasFill = !string.IsNullOrWhiteSpace(path.FillColorHex);
        bool hasStroke = !string.IsNullOrWhiteSpace(path.StrokeColorHex) && path.StrokeWidthPt > 0.0;
        string fillAttr = hasFill ? WebUtility.HtmlEncode(NormalizeSvgColor(path.FillColorHex, "#000000")) : "none";
        string strokeAttr = hasStroke ? WebUtility.HtmlEncode(NormalizeSvgColor(path.StrokeColorHex, "#000000")) : "none";
        string strokeW = hasStroke ? $" stroke-width=\"{F(path.StrokeWidthPt)}\"" : string.Empty;
        string fillRule = hasFill && path.EvenOddFill ? " fill-rule=\"evenodd\"" : string.Empty;
        string fillOpacity = hasFill && path.FillOpacity < 0.999 ? $" fill-opacity=\"{F(path.FillOpacity)}\"" : string.Empty;
        string strokeOpacity = hasStroke && path.StrokeOpacity < 0.999 ? $" stroke-opacity=\"{F(path.StrokeOpacity)}\"" : string.Empty;
        sb.Append(CultureInfo.InvariantCulture,
            $"  <path d=\"{d}\" fill=\"{fillAttr}\" stroke=\"{strokeAttr}\"{strokeW}{fillRule}{fillOpacity}{strokeOpacity} />\n");
    }

    private static void AppendImageElement(StringBuilder sb, PdfLayoutImage img)
    {
        if (img.EncodedBytes.Length == 0) return;
        string mime = img.ImageInfo.Format switch
        {
            OoxmlImageFormat.Jpeg => "image/jpeg",
            OoxmlImageFormat.Gif => "image/gif",
            OoxmlImageFormat.Bmp => "image/bmp",
            OoxmlImageFormat.WebP => "image/webp",
            OoxmlImageFormat.Svg => "image/svg+xml",
            _ => "image/png"
        };
        string b64 = Convert.ToBase64String(img.EncodedBytes);
        string opacityAttr = img.Opacity < 0.999 ? $" opacity=\"{F(img.Opacity)}\"" : string.Empty;
        sb.Append(CultureInfo.InvariantCulture,
            $"  <image x=\"{F(img.LeftPt)}\" y=\"{F(img.TopPt)}\" width=\"{F(img.WidthPt)}\" height=\"{F(img.HeightPt)}\"{opacityAttr} href=\"data:{mime};base64,{b64}\" />\n");
    }

    private static List<int> ResolvePages(IEnumerable<int>? pageNumbers1Based, int pageCount)
    {
        if (pageNumbers1Based is null)
        {
            var all = new List<int>(pageCount);
            for (int i = 1; i <= pageCount; i++) all.Add(i);
            return all;
        }

        var selected = new List<int>();
        foreach (int p in pageNumbers1Based)
        {
            if (p < 1 || p > pageCount)
                throw new ArgumentOutOfRangeException(nameof(pageNumbers1Based), p,
                    string.Create(CultureInfo.InvariantCulture, $"Page {p} is outside valid range 1..{pageCount}."));
            selected.Add(p);
        }
        return selected;
    }

    private static string NormalizeSvgColor(string? raw, string fallbackWithHash)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallbackWithHash;
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('#')) return trimmed;
        if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }
        return DocumentColor.TryNormalizeHex(trimmed, out string norm) ? "#" + norm : "#" + trimmed;
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
