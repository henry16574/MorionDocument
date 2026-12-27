using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static class WordHtmlConverter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";

    public static string Convert(TemplatePackage pkg, OoxmlHtmlExportOptions options)
    {
        XDocument docXml = pkg.GetRequiredXml("word/document.xml");
        XElement docRoot = docXml.Root ?? throw new InvalidOperationException("word/document.xml has no root.");
        XElement body = docRoot.Element(W + "body") ?? throw new InvalidOperationException("word/document.xml has no <w:body>.");

        (string? coreTitle, string? author, string? subject) = HtmlExportShared.ExtractCoreMetadata(pkg);
        string title = !string.IsNullOrWhiteSpace(options.TitleOverride)
            ? options.TitleOverride!
            : (!string.IsNullOrWhiteSpace(coreTitle) ? coreTitle! : "Word Document");

        Dictionary<string, HtmlRelEntry> docRels = HtmlExportShared.GetRelationships(pkg, "word/document.xml");
        Dictionary<(string NumId, int Level), bool> orderedListMap = LoadOrderedListMap(pkg);
        string? headerPartPath = ResolveSectionPartPath(body, docRels, "headerReference", "word/header1.xml", pkg);
        string? footerPartPath = ResolveSectionPartPath(body, docRels, "footerReference", "word/footer1.xml", pkg);
        (string watermarkHtml, string? bgImageCss, string headerHtml) = ExtractHeaderVisuals(pkg, headerPartPath, options);
        string footerHtml = ExtractFooterHtml(pkg, footerPartPath, options);

        XElement? lastSectPr = body.Descendants(W + "sectPr").LastOrDefault();
        bool sectionRtl = IsToggleEnabled(lastSectPr?.Element(W + "bidi"));
        string? textDir = (string?)lastSectPr?.Element(W + "textDirection")?.Attribute(W + "val");
        string writingModeCss = textDir switch
        {
            "tbRl" or "tbRlV" => "writing-mode:vertical-rl;",
            "btLr" or "lrTbV" => "writing-mode:vertical-lr;",
            _ => string.Empty
        };

        string? bgColor = (string?)docRoot.Element(W + "background")?.Attribute(W + "color");
        string pageStyle = string.IsNullOrWhiteSpace(bgColor) ? string.Empty : $"background-color:{HtmlExportShared.NormalizeCssHex(bgColor)};";
        if (!string.IsNullOrEmpty(bgImageCss)) pageStyle += bgImageCss;
        if (!string.IsNullOrEmpty(writingModeCss)) pageStyle += writingModeCss;

        var sb = new StringBuilder(8192);
        sb.Append(HtmlExportShared.BuildDocumentHead(title, author, subject, options));
        sb.AppendLine("<body>\n<main class=\"morion-shell\">");
        sb.Append("<article class=\"morion-page\"");
        if (sectionRtl) sb.Append(" dir=\"rtl\"");
        if (!string.IsNullOrEmpty(pageStyle)) sb.Append(CultureInfo.InvariantCulture, $" style=\"{pageStyle}\"");
        sb.AppendLine(">");
        sb.Append(watermarkHtml);
        sb.AppendLine("<div class=\"morion-content\">");

        if (!string.IsNullOrWhiteSpace(headerHtml))
            sb.Append("<header class=\"morion-header\">").Append(headerHtml).AppendLine("</header>");

        RenderBodyChildren(sb, body, pkg, docRels, orderedListMap, options);

        if (options.IncludeCommentsAndFootnotes)
        {
            RenderFootnotesSection(sb, pkg);
            RenderEndnotesSection(sb, pkg);
            RenderCommentsSection(sb, pkg);
        }

        if (!string.IsNullOrWhiteSpace(footerHtml))
            sb.Append("<footer class=\"morion-footer\">").Append(footerHtml).AppendLine("</footer>");

        sb.AppendLine("</div>\n</article>\n</main>\n</body>\n</html>");
        return sb.ToString();
    }

    private static void RenderBodyChildren(
        StringBuilder sb, XElement body, TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> docRels, Dictionary<(string NumId, int Level), bool> orderedListMap, OoxmlHtmlExportOptions options)
    {
        var listStack = new Stack<(string NumId, int Level, bool Ordered)>();
        void CloseAllLists()
        {
            while (listStack.Count > 0)
            {
                var top = listStack.Pop();
                sb.AppendLine(top.Ordered ? "</li></ol>" : "</li></ul>");
            }
        }

        void RenderElements(IEnumerable<XElement> elements)
        {
            foreach (XElement elem in elements)
            {
                if (elem.Name == W + "sdt")
                {
                    if (elem.Element(W + "sdtContent") is { } sdtContent)
                    {
                        RenderElements(sdtContent.Elements());
                    }
                    continue;
                }

                if (elem.Name == W + "customXml")
                {
                    RenderElements(elem.Elements());
                    continue;
                }

                if (elem.Name.LocalName is "oMathPara" or "oMath")
                {
                    CloseAllLists();
                    RenderMathBlock(sb, elem);
                    continue;
                }

                if (elem.Name == W + "p")
                {
                    XElement? numPr = elem.Element(W + "pPr")?.Element(W + "numPr");
                    if (numPr is not null)
                    {
                        string numId = (string?)numPr.Element(W + "numId")?.Attribute(W + "val") ?? "1";
                        int ilvl = int.TryParse((string?)numPr.Element(W + "ilvl")?.Attribute(W + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl)
                            ? Math.Clamp(lvl, 0, 8)
                            : 0;
                        bool isOrdered = ResolveListOrdered(orderedListMap, numId, ilvl);

                        if (listStack.Count > 0)
                        {
                            string rootNumId = listStack.Last().NumId;
                            if (!string.Equals(rootNumId, numId, StringComparison.Ordinal))
                            {
                                CloseAllLists();
                            }
                            else
                            {
                                while (listStack.Count > 0 && listStack.Peek().Level > ilvl)
                                {
                                    var popped = listStack.Pop();
                                    sb.AppendLine(popped.Ordered ? "</li></ol>" : "</li></ul>");
                                }

                                if (listStack.Count > 0 && listStack.Peek().Level == ilvl && listStack.Peek().Ordered != isOrdered)
                                {
                                    var popped = listStack.Pop();
                                    sb.AppendLine(popped.Ordered ? "</li></ol>" : "</li></ul>");
                                }
                            }
                        }

                        if (listStack.Count == 0)
                        {
                            sb.Append(isOrdered ? "<ol><li>" : "<ul><li>");
                            listStack.Push((numId, ilvl, isOrdered));
                        }
                        else if (ilvl > listStack.Peek().Level)
                        {
                            sb.Append(isOrdered ? "<ol><li>" : "<ul><li>");
                            listStack.Push((numId, ilvl, isOrdered));
                        }
                        else
                        {
                            sb.Append("</li>\n<li>");
                        }

                        RenderParagraphInner(sb, elem, pkg, docRels, options, out _);
                        continue;
                    }

                    CloseAllLists();
                    RenderParagraphElement(sb, elem, pkg, docRels, options);
                }
                else if (elem.Name == W + "tbl")
                {
                    CloseAllLists();
                    RenderTable(sb, elem, pkg, docRels, orderedListMap, options);
                }
            }
        }

        RenderElements(body.Elements());
        CloseAllLists();
    }

    private static bool ResolveListOrdered(Dictionary<(string NumId, int Level), bool> map, string numId, int ilvl) =>
        map.TryGetValue((numId, ilvl), out bool ord)
            ? ord
            : (map.TryGetValue((numId, 0), out bool ord0) && ord0);

    private static void RenderMathBlock(StringBuilder sb, XElement omml)
    {
        string linear = Equations.OmmlXmlCodec.ExtractLinearText(omml);
        if (!string.IsNullOrWhiteSpace(linear))
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"<div class=\"math-eq\" style=\"text-align:center;font-family:'Cambria Math',serif;margin:8px 0;\">{HtmlExportShared.Encode(linear)}</div>");
        }
    }

    private static void RenderParagraphElement(
        StringBuilder sb, XElement p, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels, OoxmlHtmlExportOptions options)
    {
        if (p.Descendants(W + "br").Any(b => string.Equals((string?)b.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase)) &&
            string.IsNullOrWhiteSpace(string.Concat(p.Descendants(W + "t").Select(t => t.Value))))
        {
            sb.AppendLine("<hr class=\"page-break\" />");
            return;
        }

        XElement? pPr = p.Element(W + "pPr");
        string? styleId = (string?)pPr?.Element(W + "pStyle")?.Attribute(W + "val");
        int? outlineLvl = int.TryParse((string?)pPr?.Element(W + "outlineLvl")?.Attribute(W + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ol) ? ol : null;

        string tag = "p";
        string cssClass = string.Empty;
        if (string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase)) { cssClass = "doc-title"; tag = "h1"; }
        else if (string.Equals(styleId, "Subtitle", StringComparison.OrdinalIgnoreCase)) { cssClass = "doc-subtitle"; }
        else if (TryGetHeadingLevel(styleId, outlineLvl, out int hLevel)) { tag = "h" + Math.Clamp(hLevel, 1, 4).ToString(CultureInfo.InvariantCulture); }

        string? bmId = (string?)p.Elements(W + "bookmarkStart").FirstOrDefault()?.Attribute(W + "name");
        string styleAttr = BuildParagraphCss(pPr);

        var inner = new StringBuilder();
        RenderParagraphInner(inner, p, pkg, docRels, options, out bool hasMediaOnly);
        string content = inner.ToString();

        if (hasMediaOnly && tag == "p" && string.IsNullOrWhiteSpace(styleAttr))
        {
            sb.AppendLine(content);
            return;
        }

        if (string.IsNullOrEmpty(content) && pPr?.Element(W + "pBdr")?.Element(W + "bottom") is not null)
        {
            sb.AppendLine("<hr />");
            return;
        }

        bool isParaRtl = IsToggleEnabled(pPr?.Element(W + "bidi"));
        sb.Append('<').Append(tag);
        if (!string.IsNullOrWhiteSpace(bmId)) sb.Append(" id=\"").Append(HtmlExportShared.Encode(bmId)).Append('"');
        if (isParaRtl) sb.Append(" dir=\"rtl\"");
        if (!string.IsNullOrEmpty(cssClass)) sb.Append(" class=\"").Append(cssClass).Append('"');
        if (!string.IsNullOrEmpty(styleAttr)) sb.Append(" style=\"").Append(styleAttr).Append('"');
        sb.Append('>').Append(content).Append("</").Append(tag).AppendLine(">");

        if (pPr?.Element(W + "sectPr") is not null) sb.AppendLine("<hr class=\"page-break\" />");
    }

    private static void RenderParagraphInner(
        StringBuilder sb, XElement p, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels,
        OoxmlHtmlExportOptions options, out bool hasMediaOnly)
    {
        bool anyDrawing = false, anyText = false, inFieldInstr = false, inFieldResult = false;
        RenderInlineChildren(sb, p, pkg, docRels, options, ref anyDrawing, ref anyText, ref inFieldInstr, ref inFieldResult);
        hasMediaOnly = anyDrawing && !anyText;
    }

    private static void RenderInlineChildren(
        StringBuilder sb,
        XElement container,
        TemplatePackage pkg,
        Dictionary<string, HtmlRelEntry> docRels,
        OoxmlHtmlExportOptions options,
        ref bool anyDrawing,
        ref bool anyText,
        ref bool inFieldInstr,
        ref bool inFieldResult)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == W + "hyperlink")
            {
                string? rid = (string?)child.Attribute(R + "id");
                string? anchor = (string?)child.Attribute(W + "anchor");
                string? url = !string.IsNullOrEmpty(rid) && docRels.TryGetValue(rid, out HtmlRelEntry entry)
                    ? HtmlExportShared.SanitizeLinkUrl(entry.Target)
                    : (!string.IsNullOrWhiteSpace(anchor) ? HtmlExportShared.SanitizeLinkUrl("#" + anchor.Trim()) : null);

                var linkText = new StringBuilder();
                RenderInlineChildren(linkText, child, pkg, docRels, options, ref anyDrawing, ref anyText, ref inFieldInstr, ref inFieldResult);

                if (url is not null)
                {
                    string extra = url.StartsWith('#') ? string.Empty : " target=\"_blank\" rel=\"noopener noreferrer\"";
                    sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{HtmlExportShared.Encode(url)}\"{extra}>{linkText}</a>");
                }
                else
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<span class=\"unsafe-link\">{linkText}</span>");
                }
                continue;
            }

            if (child.Name == W + "sdt")
            {
                if (child.Element(W + "sdtContent") is { } sdtContent)
                {
                    RenderInlineChildren(sb, sdtContent, pkg, docRels, options, ref anyDrawing, ref anyText, ref inFieldInstr, ref inFieldResult);
                }
                continue;
            }

            if (child.Name == W + "ins" || child.Name == W + "moveTo" || child.Name == W + "fldSimple" ||
                child.Name == W + "smartTag" || child.Name == W + "customXml" || child.Name == W + "dir" || child.Name == W + "bdo")
            {
                RenderInlineChildren(sb, child, pkg, docRels, options, ref anyDrawing, ref anyText, ref inFieldInstr, ref inFieldResult);
                continue;
            }

            if (child.Name.LocalName is "oMathPara" or "oMath")
            {
                string eqText = Equations.OmmlXmlCodec.ExtractLinearText(child);
                if (!string.IsNullOrWhiteSpace(eqText))
                {
                    anyText = true;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<span class=\"math-eq\" style=\"font-family:'Cambria Math',serif;\">{HtmlExportShared.Encode(eqText)}</span>");
                }
                continue;
            }

            if (child.Name == W + "r")
            {
                XElement? fldChar = child.Element(W + "fldChar");
                if (fldChar is not null)
                {
                    string? fType = (string?)fldChar.Attribute(W + "fldCharType");
                    if (fType == "begin") { inFieldInstr = true; inFieldResult = false; }
                    else if (fType == "separate") { inFieldInstr = false; inFieldResult = true; }
                    else if (fType == "end") { inFieldInstr = false; inFieldResult = false; }
                    continue;
                }
                if (inFieldInstr && !inFieldResult) continue;
                RenderRun(sb, child, pkg, docRels, options, ref anyDrawing, ref anyText);
            }
        }
    }

    private static void RenderRun(
        StringBuilder sb, XElement r, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels,
        OoxmlHtmlExportOptions options, ref bool anyDrawing, ref bool anyText)
    {
        if (r.Element(W + "drawing") is { } drawing)
        {
            anyDrawing = true;
            RenderDrawing(sb, drawing, pkg, docRels, options);
            return;
        }
        if (r.Element(W + "br") is { } br)
        {
            if (!string.Equals((string?)br.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase)) sb.Append("<br />");
            return;
        }
        if (r.Element(W + "footnoteReference") is { } fnRef && options.IncludeCommentsAndFootnotes)
        {
            string id = HtmlExportShared.Encode((string?)fnRef.Attribute(W + "id") ?? "1");
            sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"fn-ref\"><a href=\"#fn-{id}\">[{id}]</a></sup>");
            anyText = true;
            return;
        }
        if (r.Element(W + "commentReference") is { } cmRef && options.IncludeCommentsAndFootnotes)
        {
            string id = HtmlExportShared.Encode((string?)cmRef.Attribute(W + "id") ?? "1");
            sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"cm-ref\"><a href=\"#cm-{id}\">[c{id}]</a></sup>");
            anyText = true;
            return;
        }

        var runTextSb = new StringBuilder();
        foreach (XElement rc in r.Elements())
        {
            if (rc.Name == W + "t") runTextSb.Append(rc.Value);
            else if (rc.Name == W + "tab" || rc.Name == W + "ptab") runTextSb.Append('\t');
            else if (rc.Name == W + "noBreakHyphen") runTextSb.Append('-');
        }

        string text = runTextSb.ToString();
        if (string.IsNullOrEmpty(text)) return;

        anyText = true;
        string encoded = HtmlExportShared.Encode(text);
        XElement? rPr = r.Element(W + "rPr");
        if (rPr is null) { sb.Append(encoded); return; }

        bool bold = IsToggleEnabled(rPr.Element(W + "b"));
        bool italic = IsToggleEnabled(rPr.Element(W + "i"));
        bool strike = IsToggleEnabled(rPr.Element(W + "strike")) || IsToggleEnabled(rPr.Element(W + "dstrike"));
        bool runRtl = IsToggleEnabled(rPr.Element(W + "rtl"));
        string? uVal = (string?)rPr.Element(W + "u")?.Attribute(W + "val");
        bool underline = rPr.Element(W + "u") is not null && !string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase);
        string? hl = (string?)rPr.Element(W + "highlight")?.Attribute(W + "val");
        string? color = (string?)rPr.Element(W + "color")?.Attribute(W + "val");
        string? szHalf = (string?)rPr.Element(W + "sz")?.Attribute(W + "val");
        string? fontAscii = (string?)rPr.Element(W + "rFonts")?.Attribute(W + "ascii");

        var spanCss = new StringBuilder();
        if (!string.IsNullOrEmpty(color) && !string.Equals(color, "auto", StringComparison.OrdinalIgnoreCase))
            spanCss.Append(CultureInfo.InvariantCulture, $"color:{HtmlExportShared.NormalizeCssHex(color)};");
        if (double.TryParse(szHalf, NumberStyles.Float, CultureInfo.InvariantCulture, out double halfPt) && double.IsFinite(halfPt) && halfPt > 0)
            spanCss.Append(CultureInfo.InvariantCulture, $"font-size:{halfPt / 2.0:0.#}pt;");
        if (!string.IsNullOrEmpty(fontAscii) && fontAscii.Contains("Consolas", StringComparison.OrdinalIgnoreCase))
            spanCss.Append("font-family:Consolas,monospace;");

        string wrapped = spanCss.Length > 0 ? $"<span style=\"{spanCss}\">{encoded}</span>" : encoded;
        if (runRtl) wrapped = $"<bdo dir=\"rtl\">{wrapped}</bdo>";
        if (!string.IsNullOrEmpty(hl) && !string.Equals(hl, "none", StringComparison.OrdinalIgnoreCase))
            wrapped = $"<mark style=\"background-color:{MapHighlightColor(hl)};\">{wrapped}</mark>";
        if (strike) wrapped = $"<del>{wrapped}</del>";
        if (underline) wrapped = $"<u>{wrapped}</u>";
        if (italic) wrapped = $"<em>{wrapped}</em>";
        if (bold) wrapped = $"<strong>{wrapped}</strong>";
        sb.Append(wrapped);
    }

    private static void RenderDrawing(
        StringBuilder sb, XElement drawing, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels, OoxmlHtmlExportOptions options)
    {
        XElement? chartEl = drawing.Descendants(C + "chart").FirstOrDefault();
        if (chartEl is not null && options.IncludeChartsAsSvg)
        {
            string? chartRid = (string?)chartEl.Attribute(R + "id");
            if (!string.IsNullOrEmpty(chartRid) && docRels.TryGetValue(chartRid, out HtmlRelEntry entry) &&
                pkg.XmlParts.TryGetValue(entry.Target, out XDocument? chartDoc))
            {
                sb.Append("<figure class=\"doc-chart\">").Append(OoxmlChartSvgRenderer.RenderChartSvg(chartDoc)).Append("</figure>");
            }
            return;
        }

        XElement? blip = drawing.Descendants(A + "blip").FirstOrDefault();
        if (blip is not null && options.EmbedImagesAsBase64)
        {
            string? svgRid = (string?)blip.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
            string? imgRid = !string.IsNullOrEmpty(svgRid) && docRels.ContainsKey(svgRid)
                ? svgRid
                : (string?)blip.Attribute(R + "embed");
            if (!string.IsNullOrEmpty(imgRid) && docRels.TryGetValue(imgRid, out HtmlRelEntry entry))
            {
                string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, entry.Target);
                if (!string.IsNullOrEmpty(dataUri))
                {
                    string alt = (string?)drawing.Descendants(Wp + "docPr").FirstOrDefault()?.Attribute("descr") ?? "Embedded image";
                    XElement? spPr = drawing.Descendants().FirstOrDefault(e => e.Name.LocalName == "spPr");
                    string effectCss = HtmlExportShared.BuildDrawingMlImageEffectCss(blip, spPr);
                    string styleAttr = string.IsNullOrEmpty(effectCss) ? string.Empty : $" style=\"{effectCss}\"";
                    sb.Append(CultureInfo.InvariantCulture, $"<figure class=\"doc-image\"><img src=\"{dataUri}\" alt=\"{HtmlExportShared.Encode(alt)}\"{styleAttr} /></figure>");
                }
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
                    (e.Name == W + "p" && e.Element(W + "pPr")?.Element(W + "numPr") is not null));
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
            if (double.TryParse((string?)gridCol.Attribute(W + "w"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && w > 0.0)
            {
                widths.Add(w);
                total += w;
            }
        }

        if (widths.Count == 0 || total <= 0.0) return;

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
            string text = string.Concat(en.Descendants(W + "t").Select(t => t.Value)).Trim();
            sb.AppendLine(CultureInfo.InvariantCulture, $"<li id=\"en-{id}\">{HtmlExportShared.Encode(text)}</li>");
        }
        sb.AppendLine("</ol></section>");
    }

    private static void RenderFootnotesSection(StringBuilder sb, TemplatePackage pkg)
    {
        if (!pkg.XmlParts.TryGetValue("word/footnotes.xml", out XDocument? fnDoc) || fnDoc.Root is null) return;
        var notes = fnDoc.Root.Elements(W + "footnote")
            .Where(f => (string?)f.Attribute(W + "type") is not ("separator" or "continuationSeparator")).ToList();
        if (notes.Count == 0) return;

        sb.AppendLine("<section class=\"doc-footnotes\"><h2>Footnotes</h2><ol>");
        foreach (XElement fn in notes)
        {
            string id = HtmlExportShared.Encode((string?)fn.Attribute(W + "id") ?? string.Empty);
            string text = string.Concat(fn.Descendants(W + "t").Select(t => t.Value)).Trim();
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
            string text = HtmlExportShared.Encode(string.Concat(cm.Descendants(W + "t").Select(t => t.Value)).Trim());
            sb.AppendLine(CultureInfo.InvariantCulture, $"<div class=\"comment-card\" id=\"cm-{id}\"><div class=\"comment-meta\"><strong>{author}</strong> {date}</div><div>{text}</div></div>");
        }
        sb.AppendLine("</aside>");
    }

    private static string? ResolveSectionPartPath(
        XElement body,
        Dictionary<string, HtmlRelEntry> docRels,
        string refLocalName,
        string fallbackPartPath,
        TemplatePackage pkg)
    {
        string? firstCandidate = null;
        foreach (XElement sectPr in body.Descendants(W + "sectPr"))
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
                double opacity = double.TryParse((string?)vShape.Element(V + "fill")?.Attribute("opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out double op) ? op : 0.25;
                if (!string.IsNullOrWhiteSpace(wmText))
                    watermarkHtml = HtmlExportShared.RenderWatermarkOverlay(wmText, null, opacity, -35.0, fillHex ?? DocumentFluentPalette.TextMuted);
                continue;
            }

            if (p.Descendants(Wp + "anchor").FirstOrDefault() is { } anchor)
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
        if (!string.IsNullOrEmpty(styleId) && styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h >= 1)
        { level = h; return true; }
        if (outlineLvl.HasValue && outlineLvl.Value >= 0) { level = outlineLvl.Value + 1; return true; }
        level = 0;
        return false;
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
