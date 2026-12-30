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

        XElement? lastSectPr = EnumerateLiveSectionProperties(body).LastOrDefault();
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
                    XElement? numPr = GetActiveNumPr(elem);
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

    private struct FieldRenderState
    {
        private Stack<bool>? _frames;
        private int _instrDepth;

        public readonly bool IsInInstruction => _instrDepth > 0;

        public void Begin()
        {
            (_frames ??= new Stack<bool>(4)).Push(false);
            _instrDepth++;
        }

        public void Separate()
        {
            if (_frames is { Count: > 0 } && !_frames.Peek())
            {
                _frames.Pop();
                _frames.Push(true);
                _instrDepth--;
            }
        }

        public void End()
        {
            if (_frames is { Count: > 0 } && !_frames.Pop())
            {
                _instrDepth--;
            }
        }
    }

    private static void RenderParagraphInner(
        StringBuilder sb, XElement p, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels,
        OoxmlHtmlExportOptions options, out bool hasMediaOnly)
    {
        bool anyDrawing = false, anyText = false;
        var fieldState = new FieldRenderState();
        RenderInlineChildren(sb, p, pkg, docRels, options, ref anyDrawing, ref anyText, ref fieldState);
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
        ref FieldRenderState fieldState)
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
                RenderInlineChildren(linkText, child, pkg, docRels, options, ref anyDrawing, ref anyText, ref fieldState);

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
                    RenderInlineChildren(sb, sdtContent, pkg, docRels, options, ref anyDrawing, ref anyText, ref fieldState);
                }
                continue;
            }

            if (child.Name.LocalName == "AlternateContent")
            {
                XElement? choice = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Choice");
                if (choice is not null)
                {
                    RenderInlineChildren(sb, choice, pkg, docRels, options, ref anyDrawing, ref anyText, ref fieldState);
                }
                continue;
            }

            if (child.Name == W + "ins" || child.Name == W + "moveTo" || child.Name == W + "fldSimple" ||
                child.Name == W + "smartTag" || child.Name == W + "customXml" || child.Name == W + "dir" || child.Name == W + "bdo")
            {
                RenderInlineChildren(sb, child, pkg, docRels, options, ref anyDrawing, ref anyText, ref fieldState);
                continue;
            }

            if (child.Name.LocalName is "oMathPara" or "oMath")
            {
                if (!fieldState.IsInInstruction)
                {
                    string eqText = Equations.OmmlXmlCodec.ExtractLinearText(child);
                    if (!string.IsNullOrWhiteSpace(eqText))
                    {
                        anyText = true;
                        sb.Append(CultureInfo.InvariantCulture,
                            $"<span class=\"math-eq\" style=\"font-family:'Cambria Math',serif;\">{HtmlExportShared.Encode(eqText)}</span>");
                    }
                }
                continue;
            }

            if (child.Name == W + "r")
            {
                XElement? fldChar = child.Element(W + "fldChar");
                if (fldChar is not null)
                {
                    string? fType = (string?)fldChar.Attribute(W + "fldCharType");
                    if (fType == "begin") fieldState.Begin();
                    else if (fType == "separate") fieldState.Separate();
                    else if (fType == "end") fieldState.End();
                    continue;
                }
                if (fieldState.IsInInstruction) continue;
                RenderRun(sb, child, pkg, docRels, options, ref anyDrawing, ref anyText);
            }
        }
    }

    private static void RenderRun(
        StringBuilder sb, XElement r, TemplatePackage pkg, Dictionary<string, HtmlRelEntry> docRels,
        OoxmlHtmlExportOptions options, ref bool anyDrawing, ref bool anyText)
    {
        XElement? rPr = r.Element(W + "rPr");
        var runTextSb = new StringBuilder();

        static void FlushText(StringBuilder dst, StringBuilder textBuf, XElement? runPr, ref bool hasText)
        {
            if (textBuf.Length == 0) return;
            hasText = true;
            AppendFormattedRunText(dst, textBuf.ToString(), runPr);
            textBuf.Clear();
        }

        foreach (XElement rc in r.Elements())
        {
            if (rc.Name == W + "t")
            {
                runTextSb.Append(rc.Value);
            }
            else if (rc.Name == W + "tab" || rc.Name == W + "ptab")
            {
                runTextSb.Append('\t');
            }
            else if (rc.Name == W + "noBreakHyphen")
            {
                runTextSb.Append('-');
            }
            else if (rc.Name == W + "br" || rc.Name == W + "cr")
            {
                FlushText(sb, runTextSb, rPr, ref anyText);
                if (rc.Name == W + "cr" || !string.Equals((string?)rc.Attribute(W + "type"), "page", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("<br />");
                }
            }
            else if (rc.Name == W + "drawing")
            {
                FlushText(sb, runTextSb, rPr, ref anyText);
                anyDrawing = true;
                RenderDrawing(sb, rc, pkg, docRels, options);
            }
            else if (rc.Name == W + "footnoteReference" && options.IncludeCommentsAndFootnotes)
            {
                FlushText(sb, runTextSb, rPr, ref anyText);
                string id = HtmlExportShared.Encode((string?)rc.Attribute(W + "id") ?? "1");
                sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"fn-ref\"><a href=\"#fn-{id}\">[{id}]</a></sup>");
                anyText = true;
            }
            else if (rc.Name == W + "endnoteReference" && options.IncludeCommentsAndFootnotes)
            {
                FlushText(sb, runTextSb, rPr, ref anyText);
                string id = HtmlExportShared.Encode((string?)rc.Attribute(W + "id") ?? "1");
                sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"en-ref\"><a href=\"#en-{id}\">[e{id}]</a></sup>");
                anyText = true;
            }
            else if (rc.Name == W + "commentReference" && options.IncludeCommentsAndFootnotes)
            {
                FlushText(sb, runTextSb, rPr, ref anyText);
                string id = HtmlExportShared.Encode((string?)rc.Attribute(W + "id") ?? "1");
                sb.Append(CultureInfo.InvariantCulture, $"<sup class=\"cm-ref\"><a href=\"#cm-{id}\">[c{id}]</a></sup>");
                anyText = true;
            }
        }

        FlushText(sb, runTextSb, rPr, ref anyText);
    }

    private static void AppendFormattedRunText(StringBuilder sb, string text, XElement? rPr)
    {
        string encoded = HtmlExportShared.Encode(text);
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
}
