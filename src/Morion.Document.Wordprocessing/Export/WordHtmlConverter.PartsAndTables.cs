using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static partial class WordHtmlConverter
{
    private static XElement? GetActiveNumPr(XElement pEl)
    {
        XElement? numPr = pEl.Element(W + "pPr")?.Element(W + "numPr");
        if (numPr is null) return null;
        string? rawNumId = (string?)numPr.Element(W + "numId")?.Attribute(W + "val");
        return string.Equals(rawNumId, "0", StringComparison.Ordinal) ? null : numPr;
    }

    private static IEnumerable<XElement> EnumerateLiveSectionProperties(XElement body)
    {
        foreach (XElement child in body.Elements())
        {
            if (child.Name == W + "p")
            {
                XElement? sectPr = child.Element(W + "pPr")?.Element(W + "sectPr");
                if (sectPr is not null) yield return sectPr;
            }
            else if (child.Name == W + "sectPr")
            {
                yield return child;
            }
        }
    }

    private static void RenderTable(
        StringBuilder sb, XElement tbl, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels,
        Dictionary<(string NumId, int Level), bool> orderedListMap, OoxmlHtmlExportOptions options)
    {
        List<XElement> rows = tbl.Elements(W + "tr").ToList();
        if (rows.Count == 0) return;

        var cellGrid = new List<List<(XElement Tc, int ColSpan, int RowSpan, bool IsCont, bool Skip)>>(rows.Count);
        foreach (XElement row in rows)
        {
            var rowCells = new List<(XElement, int, int, bool, bool)>();
            foreach (XElement tc in row.Elements(W + "tc"))
            {
                XElement? tcPr = tc.Element(W + "tcPr");
                int colSpan = int.TryParse((string?)tcPr?.Element(W + "gridSpan")?.Attribute(W + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) ? Math.Max(1, gs) : 1;
                XElement? vMerge = tcPr?.Element(W + "vMerge");
                bool isCont = vMerge is not null && !string.Equals((string?)vMerge.Attribute(W + "val"), "restart", StringComparison.OrdinalIgnoreCase);
                rowCells.Add((tc, colSpan, 1, isCont, false));
            }
            cellGrid.Add(rowCells);
        }

        var rowIsHeader = new bool[rows.Count];
        for (int r = 0; r < rows.Count; r++)
        {
            rowIsHeader[r] = rows[r].Element(W + "trPr")?.Element(W + "tblHeader") is not null;
        }

        for (int r = 0; r < cellGrid.Count; r++)
        {
            int colPos = 0;
            for (int c = 0; c < cellGrid[r].Count; c++)
            {
                var cur = cellGrid[r][c];
                if (!cur.Skip && cur.Tc.Element(W + "tcPr")?.Element(W + "vMerge") is not null)
                {
                    int span = 1;
                    for (int r2 = r + 1; r2 < cellGrid.Count; r2++)
                    {
                        if (rowIsHeader[r2] != rowIsHeader[r])
                        {
                            break;
                        }

                        int? match = FindCellAtCol(cellGrid[r2], colPos, cur.ColSpan);
                        if (match.HasValue && cellGrid[r2][match.Value].IsCont && !cellGrid[r2][match.Value].Skip)
                        {
                            var mCell = cellGrid[r2][match.Value];
                            cellGrid[r2][match.Value] = (mCell.Tc, mCell.ColSpan, 1, true, true);
                            span++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    cellGrid[r][c] = (cur.Tc, cur.ColSpan, span, cur.IsCont, false);
                }
                colPos += cur.ColSpan;
            }
        }

        bool tblRtl = IsToggleEnabled(tbl.Element(W + "tblPr")?.Element(W + "bidiVisual"));
        sb.AppendLine(tblRtl ? "<table dir=\"rtl\">" : "<table>");
        AppendTableColGroup(sb, tbl);
        bool inHead = false, inBody = false;
        for (int r = 0; r < rows.Count; r++)
        {
            bool isHeader = rowIsHeader[r];
            if (isHeader && !inHead) { if (inBody) { sb.AppendLine("</tbody>"); inBody = false; } sb.AppendLine("<thead>"); inHead = true; }
            else if (!isHeader && !inBody) { if (inHead) { sb.AppendLine("</thead>"); inHead = false; } sb.AppendLine("<tbody>"); inBody = true; }

            sb.Append("<tr>");
            foreach (var (tc, colSpan, rowSpan, _, skip) in cellGrid[r])
            {
                if (skip) continue;
                string cellTag = isHeader ? "th" : "td";
                var cellCss = new StringBuilder();
                XElement? tcPr = tc.Element(W + "tcPr");
                string? fill = (string?)tcPr?.Element(W + "shd")?.Attribute(W + "fill");
                if (!string.IsNullOrEmpty(fill) && !string.Equals(fill, "auto", StringComparison.OrdinalIgnoreCase))
                    cellCss.Append(CultureInfo.InvariantCulture, $"background-color:{HtmlExportShared.NormalizeCssHex(fill)};");
                string? safeVAlign = MapSafeVerticalAlign((string?)tcPr?.Element(W + "vAlign")?.Attribute(W + "val"));
                if (safeVAlign is not null)
                    cellCss.Append(CultureInfo.InvariantCulture, $"vertical-align:{safeVAlign};");
                string? safeJc = MapWordTextAlign((string?)tc.Element(W + "p")?.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val"));
                if (safeJc is not null)
                    cellCss.Append("text-align:").Append(safeJc).Append(';');

                sb.Append('<').Append(cellTag);
                if (isHeader) sb.Append(" scope=\"col\"");
                if (colSpan > 1) sb.Append(CultureInfo.InvariantCulture, $" colspan=\"{colSpan.ToString(CultureInfo.InvariantCulture)}\"");
                if (rowSpan > 1) sb.Append(CultureInfo.InvariantCulture, $" rowspan=\"{rowSpan.ToString(CultureInfo.InvariantCulture)}\"");
                if (cellCss.Length > 0) sb.Append(CultureInfo.InvariantCulture, $" style=\"{cellCss}\"");
                sb.Append('>');

                bool hasRichBlockContent = tc.Elements().Any(e =>
                    e.Name == W + "tbl" ||
                    e.Name == W + "sdt" ||
                    e.Name == W + "customXml" ||
                    e.Name.LocalName is "oMathPara" or "oMath" ||
                    (e.Name == W + "p" && GetActiveNumPr(e) is not null));
                if (hasRichBlockContent)
                {
                    RenderBodyChildren(sb, tc, pkg, docRels, orderedListMap, options);
                }
                else
                {
                    List<XElement> paras = tc.Elements(W + "p").ToList();
                    for (int pi = 0; pi < paras.Count; pi++)
                    {
                        if (pi > 0) sb.Append("<br />");
                        RenderParagraphInner(sb, paras[pi], pkg, docRels, options, out _);
                    }
                }
                sb.Append("</").Append(cellTag).Append('>');
            }
            sb.AppendLine("</tr>");
        }
        if (inHead) sb.AppendLine("</thead>");
        if (inBody) sb.AppendLine("</tbody>");
        sb.AppendLine("</table>");
    }

    private static void AppendTableColGroup(StringBuilder sb, XElement tbl)
    {
        XElement? tblGrid = tbl.Element(W + "tblGrid");
        if (tblGrid is null) return;

        var widths = new List<double>();
        double total = 0.0;
        foreach (XElement gridCol in tblGrid.Elements(W + "gridCol"))
        {
            if (double.TryParse((string?)gridCol.Attribute(W + "w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) &&
                double.IsFinite(w) && w > 0.0)
            {
                widths.Add(w);
                total += w;
            }
        }

        if (widths.Count == 0 || !double.IsFinite(total) || total <= 0.0) return;

        sb.Append("<colgroup>");
        foreach (double w in widths)
        {
            double pct = (w / total) * 100.0;
            sb.Append(CultureInfo.InvariantCulture, $"<col style=\"width:{pct:0.##}%;\" />");
        }
        sb.AppendLine("</colgroup>");
    }

    private static int? FindCellAtCol(List<(XElement Tc, int ColSpan, int RowSpan, bool IsCont, bool Skip)> row, int targetCol, int expectedColSpan)
    {
        int col = 0;
        for (int i = 0; i < row.Count; i++)
        {
            if (col == targetCol && row[i].ColSpan == expectedColSpan) return i;
            if (col > targetCol) break;
            col += row[i].ColSpan;
        }
        return null;
    }

    private static void RenderEndnotesSection(StringBuilder sb, TemplatePackage pkg)
    {
        if (!pkg.XmlParts.TryGetValue("word/endnotes.xml", out XDocument? enDoc) || enDoc.Root is null) return;
        var notes = enDoc.Root.Elements(W + "endnote")
            .Where(f => (string?)f.Attribute(W + "type") is not ("separator" or "continuationSeparator" or "continuationNotice")).ToList();
        if (notes.Count == 0) return;

        sb.AppendLine("<section class=\"doc-endnotes\"><h2>Endnotes</h2><ol>");
        foreach (XElement en in notes)
        {
            string id = HtmlExportShared.Encode((string?)en.Attribute(W + "id") ?? string.Empty);
            string text = ExtractAnnotationPlainText(en);
            sb.AppendLine(CultureInfo.InvariantCulture, $"<li id=\"en-{id}\">{HtmlExportShared.Encode(text)}</li>");
        }
        sb.AppendLine("</ol></section>");
    }

    private static void RenderFootnotesSection(StringBuilder sb, TemplatePackage pkg)
    {
        if (!pkg.XmlParts.TryGetValue("word/footnotes.xml", out XDocument? fnDoc) || fnDoc.Root is null) return;
        var notes = fnDoc.Root.Elements(W + "footnote")
            .Where(f => (string?)f.Attribute(W + "type") is not ("separator" or "continuationSeparator" or "continuationNotice")).ToList();
        if (notes.Count == 0) return;

        sb.AppendLine("<section class=\"doc-footnotes\"><h2>Footnotes</h2><ol>");
        foreach (XElement fn in notes)
        {
            string id = HtmlExportShared.Encode((string?)fn.Attribute(W + "id") ?? string.Empty);
            string text = ExtractAnnotationPlainText(fn);
            sb.AppendLine(CultureInfo.InvariantCulture, $"<li id=\"fn-{id}\">{HtmlExportShared.Encode(text)}</li>");
        }
        sb.AppendLine("</ol></section>");
    }

    private static void RenderCommentsSection(StringBuilder sb, TemplatePackage pkg)
    {
        if (!pkg.XmlParts.TryGetValue("word/comments.xml", out XDocument? cmDoc) || cmDoc.Root is null) return;
        var comments = cmDoc.Root.Elements(W + "comment").ToList();
        if (comments.Count == 0) return;

        sb.AppendLine("<aside class=\"doc-comments\"><h2>Comments</h2>");
        foreach (XElement cm in comments)
        {
            string id = HtmlExportShared.Encode((string?)cm.Attribute(W + "id") ?? string.Empty);
            string author = HtmlExportShared.Encode((string?)cm.Attribute(W + "author") ?? "Author");
            string date = HtmlExportShared.Encode((string?)cm.Attribute(W + "date") ?? string.Empty);
            string text = HtmlExportShared.Encode(ExtractAnnotationPlainText(cm));
            sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"comment-card\" id=\"cm-{id}\"><div class=\"comment-meta\"><strong>{author}</strong> {date}</div><div>{text}</div></div>");
        }
        sb.AppendLine("</aside>");
    }

    private static string ExtractAnnotationPlainText(XElement container)
    {
        var sb = new StringBuilder();
        AppendTextSkippingFallback(container, sb);
        return sb.ToString().Trim();
    }

    private static void AppendTextSkippingFallback(XElement container, StringBuilder sb)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName == "Fallback") continue;
            if (child.Name == W + "t")
            {
                sb.Append(child.Value);
            }
            else
            {
                AppendTextSkippingFallback(child, sb);
            }
        }
    }

    private static string? ResolveSectionPartPath(
        XElement body,
        Dictionary<string, HtmlRelEntry> docRels,
        string refLocalName,
        string fallbackPartPath,
        TemplatePackage pkg)
    {
        string? firstCandidate = null;
        foreach (XElement sectPr in EnumerateLiveSectionProperties(body))
        {
            foreach (XElement refEl in sectPr.Elements(W + refLocalName))
            {
                string? rid = (string?)refEl.Attribute(R + "id");
                if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out HtmlRelEntry entry) ||
                    !pkg.XmlParts.ContainsKey(entry.Target))
                {
                    continue;
                }

                string? refType = (string?)refEl.Attribute(W + "type");
                if (string.IsNullOrEmpty(refType) || string.Equals(refType, "default", StringComparison.OrdinalIgnoreCase))
                {
                    return entry.Target;
                }

                firstCandidate ??= entry.Target;
            }
        }

        if (firstCandidate is not null)
        {
            return firstCandidate;
        }

        return pkg.XmlParts.ContainsKey(fallbackPartPath) ? fallbackPartPath : null;
    }

    private static bool IsBehindDocAnchor(XElement anchor)
    {
        string? val = (string?)anchor.Attribute("behindDoc");
        return string.Equals(val, "1", StringComparison.Ordinal) ||
               string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static (string WatermarkHtml, string? BgImageCss, string HeaderHtml) ExtractHeaderVisuals(
        TemplatePackage pkg,
        string? headerPartPath,
        OoxmlHtmlExportOptions options)
    {
        if (string.IsNullOrEmpty(headerPartPath) || !pkg.XmlParts.TryGetValue(headerPartPath, out XDocument? hdr) || hdr.Root is null)
            return (string.Empty, null, string.Empty);

        Dictionary<string, HtmlRelEntry> hdrRels = HtmlExportShared.GetRelationships(pkg, headerPartPath);
        string watermarkHtml = string.Empty;
        string? bgImageCss = null;
        var headerLines = new List<string>();

        foreach (XElement p in hdr.Root.Descendants(W + "p"))
        {
            if (p.Descendants(V + "shape").FirstOrDefault() is { } vShape)
            {
                string? wmText = (string?)vShape.Element(V + "textpath")?.Attribute("string");
                string? fillHex = (string?)vShape.Attribute("fillcolor");
                double opacity = ParseVmlOpacity((string?)vShape.Element(V + "fill")?.Attribute("opacity"), 0.25);
                if (!string.IsNullOrWhiteSpace(wmText))
                    watermarkHtml = HtmlExportShared.RenderWatermarkOverlay(wmText, null, opacity, -35.0, fillHex ?? DocumentFluentPalette.TextMuted);
                continue;
            }

            if (p.Descendants(Wp + "anchor").FirstOrDefault(IsBehindDocAnchor) is { } anchor)
            {
                string name = (string?)anchor.Element(Wp + "docPr")?.Attribute("name") ?? string.Empty;
                XElement? anchorBlip = anchor.Descendants(A + "blip").FirstOrDefault();
                string? svgRid = (string?)anchorBlip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
                string? rid = !string.IsNullOrEmpty(svgRid) && hdrRels.ContainsKey(svgRid)
                    ? svgRid
                    : (string?)anchorBlip?.Attribute(R + "embed");
                if (!string.IsNullOrEmpty(rid) && hdrRels.TryGetValue(rid, out HtmlRelEntry rel) && options.EmbedImagesAsBase64)
                {
                    string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, rel.Target);
                    if (!string.IsNullOrEmpty(dataUri))
                    {
                        if (name.Contains("Background", StringComparison.OrdinalIgnoreCase))
                            bgImageCss = $"background-image:url('{dataUri}');background-size:cover;background-position:center;";
                        else
                            watermarkHtml = HtmlExportShared.RenderWatermarkOverlay(null, dataUri, 0.22, -30.0);
                    }
                }
                continue;
            }

            string renderedLine = RenderBandParagraphHtml(p, pkg, hdrRels, options);
            if (!string.IsNullOrEmpty(renderedLine)) headerLines.Add(renderedLine);
        }

        return (watermarkHtml, bgImageCss, string.Join(string.Empty, headerLines));
    }

    private static string ExtractFooterHtml(TemplatePackage pkg, string? footerPartPath, OoxmlHtmlExportOptions options)
    {
        if (string.IsNullOrEmpty(footerPartPath) || !pkg.XmlParts.TryGetValue(footerPartPath, out XDocument? ftr) || ftr.Root is null)
            return string.Empty;

        Dictionary<string, HtmlRelEntry> ftrRels = HtmlExportShared.GetRelationships(pkg, footerPartPath);
        var footerLines = new List<string>();
        foreach (XElement p in ftr.Root.Descendants(W + "p"))
        {
            string renderedLine = RenderBandParagraphHtml(p, pkg, ftrRels, options);
            if (!string.IsNullOrEmpty(renderedLine)) footerLines.Add(renderedLine);
        }

        return string.Join(string.Empty, footerLines);
    }

    private static string RenderBandParagraphHtml(
        XElement p,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> partRels,
        OoxmlHtmlExportOptions options)
    {
        var inner = new StringBuilder();
        RenderParagraphInner(inner, p, pkg, partRels, options, out _);
        string content = inner.ToString().Trim();
        if (string.IsNullOrEmpty(content))
        {
            return string.Empty;
        }

        string? safeAlign = MapWordTextAlign((string?)p.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val"));
        string alignCss = safeAlign is not null ? $"text-align:{safeAlign};" : string.Empty;

        return string.IsNullOrEmpty(alignCss)
            ? $"<div>{content}</div>"
            : $"<div style=\"{alignCss}\">{content}</div>";
    }

    private static Dictionary<(string NumId, int Level), bool> LoadOrderedListMap(TemplatePackage pkg)
    {
        var map = new Dictionary<(string NumId, int Level), bool>();
        if (!pkg.XmlParts.TryGetValue("word/numbering.xml", out XDocument? numDoc) || numDoc.Root is null) return map;

        var absLevels = new Dictionary<(string AbsId, int Level), bool>();
        foreach (XElement abs in numDoc.Root.Elements(W + "abstractNum"))
        {
            string? absId = (string?)abs.Attribute(W + "abstractNumId");
            if (string.IsNullOrEmpty(absId)) continue;
            foreach (XElement lvl in abs.Elements(W + "lvl"))
            {
                int ilvl = int.TryParse((string?)lvl.Attribute(W + "ilvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) ? l : 0;
                string? fmt = (string?)lvl.Element(W + "numFmt")?.Attribute(W + "val");
                absLevels[(absId, ilvl)] = IsOrderedNumFmt(fmt);
            }
        }

        foreach (XElement num in numDoc.Root.Elements(W + "num"))
        {
            string? numId = (string?)num.Attribute(W + "numId");
            string? absId = (string?)num.Element(W + "abstractNumId")?.Attribute(W + "val");
            if (string.IsNullOrEmpty(numId) || string.IsNullOrEmpty(absId)) continue;

            for (int l = 0; l <= 8; l++)
            {
                if (absLevels.TryGetValue((absId, l), out bool isOrd))
                {
                    map[(numId, l)] = isOrd;
                }
            }

            foreach (XElement ov in num.Elements(W + "lvlOverride"))
            {
                int ilvl = int.TryParse((string?)ov.Attribute(W + "ilvl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int l) ? l : 0;
                string? fmt = (string?)ov.Element(W + "lvl")?.Element(W + "numFmt")?.Attribute(W + "val");
                if (!string.IsNullOrEmpty(fmt))
                {
                    map[(numId, ilvl)] = IsOrderedNumFmt(fmt);
                }
            }
        }
        return map;
    }

    private static bool IsOrderedNumFmt(string? fmt) =>
        !string.IsNullOrEmpty(fmt) &&
        !string.Equals(fmt, "bullet", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(fmt, "none", StringComparison.OrdinalIgnoreCase);

    private static string? MapSafeVerticalAlign(string? vAlign) => vAlign?.Trim().ToLowerInvariant() switch
    {
        "top" => "top",
        "center" or "middle" => "middle",
        "bottom" => "bottom",
        _ => null
    };

    private static string? MapWordTextAlign(string? jc) => jc?.Trim().ToLowerInvariant() switch
    {
        "left" => "left",
        "center" => "center",
        "right" => "right",
        "both" or "distribute" => "justify",
        "start" => "start",
        "end" => "end",
        _ => null
    };

    private static bool TryGetHeadingLevel(string? styleId, int? outlineLvl, out int level)
    {
        if (outlineLvl.HasValue)
        {
            if (outlineLvl.Value is >= 0 and <= 8)
            {
                level = outlineLvl.Value + 1;
                return true;
            }

            if (outlineLvl.Value == 9)
            {
                level = 0;
                return false;
            }
        }

        if (!string.IsNullOrEmpty(styleId) && styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h >= 1)
        { level = h; return true; }
        level = 0;
        return false;
    }

    private static double ParseVmlOpacity(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
        if (trimmed.EndsWith("f", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double fixedPt) &&
            double.IsFinite(fixedPt))
        {
            return Math.Clamp(fixedPt / 65536.0, 0.0, 1.0);
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            double.IsFinite(parsed))
        {
            return Math.Clamp(parsed, 0.0, 1.0);
        }

        return fallback;
    }

    private static string BuildParagraphCss(XElement? pPr)
    {
        if (pPr is null) return string.Empty;
        var css = new StringBuilder();
        string? safeJc = MapWordTextAlign((string?)pPr.Element(W + "jc")?.Attribute(W + "val"));
        if (safeJc is not null)
            css.Append("text-align:").Append(safeJc).Append(';');
        string? fill = (string?)pPr.Element(W + "shd")?.Attribute(W + "fill");
        if (!string.IsNullOrEmpty(fill) && !string.Equals(fill, "auto", StringComparison.OrdinalIgnoreCase))
            css.Append(CultureInfo.InvariantCulture, $"background-color:{HtmlExportShared.NormalizeCssHex(fill)};padding:10px 14px;border-radius:4px;");
        string? leftColor = (string?)pPr.Element(W + "pBdr")?.Element(W + "left")?.Attribute(W + "color");
        if (!string.IsNullOrEmpty(leftColor) && !string.Equals(leftColor, "auto", StringComparison.OrdinalIgnoreCase))
            css.Append(CultureInfo.InvariantCulture, $"border-left:4px solid {HtmlExportShared.NormalizeCssHex(leftColor)};padding-left:12px;");
        return css.ToString();
    }

    private static bool IsToggleEnabled(XElement? el) =>
        el is not null && (string?)el.Attribute(W + "val") is not ("0" or "false");

    private static string MapHighlightColor(string hl) => hl.ToLowerInvariant() switch
    {
        "yellow" => "#FFF4CE",
        "green" => "#DFF6DD",
        "cyan" => "#D2F4F7",
        "magenta" => "#F9DDF6",
        "blue" => "#CFE4FA",
        "red" => "#FDE7E9",
        "lightgray" => "#E6E6E6",
        _ => "#FFF4CE"
    };
}
