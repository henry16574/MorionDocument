using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Core.Rendering;

namespace Morion.Document.Markdown.Reverse;

/// <summary>將 PowerPoint (<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c> / <c>.sldx</c> / Flat OPC <c>.xml</c>) 轉換為結構化 Markdown 簡報文件。</summary>
internal static class PresentationToMarkdownConverter
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    public static DocumentToMarkdownResult Convert(byte[] bytes, DocumentToMarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var warnings = new List<string>();
        Dictionary<string, byte[]> rawParts = WordToMarkdownConverter.LoadParts(bytes, out Dictionary<string, XDocument> xmlParts, warnings);
        WordToMarkdownConverter.EnsureNoMacros(rawParts, xmlParts);

        var slidePaths = ResolveSlidePaths(xmlParts);
        var assets = new List<MarkdownDocumentAsset>();
        var sb = new StringBuilder(2048);

        if (options.IncludeYamlFrontMatter && xmlParts.TryGetValue("docProps/core.xml", out XDocument? coreXml))
        {
            WordToMarkdownConverter.EmitCoreMetadataYaml(sb, coreXml);
        }

        int equationCount = 0;
        for (int i = 0; i < slidePaths.Count; i++)
        {
            if (i > 0)
            {
                sb.AppendLine("---").AppendLine();
            }

            string slidePath = slidePaths[i];
            if (!xmlParts.TryGetValue(slidePath, out XDocument? sldDoc) || sldDoc.Root is null)
            {
                warnings.Add($"Slide part '{slidePath}' is missing or could not be parsed.");
                continue;
            }
            Dictionary<string, (string Type, string Target)> rels = WordToMarkdownConverter.ReadRelationships(xmlParts, slidePath);

            EmitSlide(sldDoc.Root, i + 1, rawParts, xmlParts, rels, options, assets, warnings, sb, ref equationCount);
        }

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["slides"] = slidePaths.Count.ToString(CultureInfo.InvariantCulture),
            ["equations"] = equationCount.ToString(CultureInfo.InvariantCulture),
            ["images"] = assets.Count.ToString(CultureInfo.InvariantCulture)
        };

        return new DocumentToMarkdownResult(sb.ToString().TrimEnd() + "\n", MarkdownSourceDocumentKind.Presentation, assets, stats, warnings);
    }

    private static List<string> ResolveSlidePaths(Dictionary<string, XDocument> xmlParts)
    {
        var paths = new List<string>();
        if (xmlParts.TryGetValue("ppt/presentation.xml", out XDocument? presXml) && presXml.Root is not null)
        {
            Dictionary<string, (string Type, string Target)> rels = WordToMarkdownConverter.ReadRelationships(xmlParts, "ppt/presentation.xml");
            foreach (XElement sldId in presXml.Root.Element(P + "sldIdLst")?.Elements(P + "sldId") ?? Enumerable.Empty<XElement>())
            {
                string? rid = (string?)sldId.Attribute(R + "id");
                if (!string.IsNullOrEmpty(rid) && rels.TryGetValue(rid, out (string Type, string Target) rel))
                {
                    paths.Add(rel.Target);
                }
            }
        }
        else
        {
            foreach (string key in xmlParts.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(key);
                }
            }
        }

        return paths;
    }

    private static void EmitSlide(
        XElement slideRoot,
        int slideNumber,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, XDocument> xmlParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb,
        ref int equationCount)
    {
        XElement? spTree = slideRoot.Element(P + "cSld")?.Element(P + "spTree");
        bool wroteHeading = false;

        if (spTree is not null)
        {
            XElement? hoistedTitleParagraph = FindFirstPrimaryTitleParagraph(spTree);
            if (hoistedTitleParagraph is not null)
            {
                string titleText = RenderDrawingParagraphContent(hoistedTitleParagraph, rels, suppressBold: true, ref equationCount).Trim();
                if (!string.IsNullOrEmpty(titleText))
                {
                    sb.Append(slideNumber == 1 ? "# " : "## ").AppendLine(titleText).AppendLine();
                    wroteHeading = true;
                }
            }

            EmitShapeTree(spTree, slideNumber, rawParts, rels, options, assets, warnings, sb, hoistedTitleParagraph, ref wroteHeading, ref equationCount);
        }

        sb.AppendLine();

        if (options.IncludeSpeakerNotes)
        {
            foreach ((string _, string Target) rel in rels.Values)
            {
                if (rel.Target.Contains("notesSlide", StringComparison.OrdinalIgnoreCase) &&
                    xmlParts.TryGetValue(rel.Target, out XDocument? noteDoc) && noteDoc.Root is not null)
                {
                    string notesText = ExtractSpeakerNotesBody(noteDoc.Root);
                    if (!string.IsNullOrWhiteSpace(notesText))
                    {
                        sb.AppendLine("> [!NOTE]");
                        sb.Append("> Speaker Notes: ").AppendLine(notesText).AppendLine();
                    }
                }
            }
        }
    }

    private static bool IsPrimaryTitleShape(XElement sp)
    {
        XElement? nvSpPr = sp.Element(P + "nvSpPr");
        string? phType = (string?)nvSpPr?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type");
        string? shapeName = (string?)nvSpPr?.Element(P + "cNvPr")?.Attribute("name");
        return string.Equals(phType, "title", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(phType, "ctrTitle", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(shapeName, "Slide Title", StringComparison.OrdinalIgnoreCase) ||
               (shapeName is not null && shapeName.StartsWith("Title ", StringComparison.OrdinalIgnoreCase));
    }

    private static XElement? FindFirstPrimaryTitleParagraph(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp" && IsPrimaryTitleShape(child))
            {
                XElement? txBody = child.Element(P + "txBody");
                if (txBody is null) continue;
                foreach (XElement p in txBody.Elements(A + "p"))
                {
                    if (TryExtractSoleEquationBlock(p, out _)) continue;
                    bool hasText = p.Elements()
                        .Where(e => e.Name == A + "r" || e.Name == A + "fld")
                        .Any(e => !string.IsNullOrWhiteSpace((string?)e.Element(A + "t")));
                    if (hasText)
                    {
                        return p;
                    }
                }
            }
            else if (child.Name == P + "grpSp")
            {
                XElement? nested = FindFirstPrimaryTitleParagraph(child);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static string ExtractSpeakerNotesBody(XElement notesRoot)
    {
        XElement? spTree = notesRoot.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is null)
        {
            return string.Empty;
        }

        var paragraphs = new List<string>();
        CollectNotesParagraphs(spTree, paragraphs);
        return string.Join(" ", paragraphs).Trim();
    }

    private static void CollectNotesParagraphs(XElement container, List<string> paragraphs)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "grpSp")
            {
                CollectNotesParagraphs(child, paragraphs);
            }
            else if (child.Name == P + "sp")
            {
                string? phType = (string?)child.Element(P + "nvSpPr")?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type");
                if (string.Equals(phType, "sldImg", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(phType, "sldNum", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(phType, "hdr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(phType, "ftr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(phType, "dt", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                XElement? txBody = child.Element(P + "txBody");
                if (txBody is null) continue;
                foreach (XElement p in txBody.Elements(A + "p"))
                {
                    string line = string.Concat(p.Elements()
                        .Where(e => e.Name == A + "r" || e.Name == A + "fld")
                        .Select(e => (string?)e.Element(A + "t") ?? string.Empty))
                        .Replace("\r", " ", StringComparison.Ordinal)
                        .Replace("\n", " ", StringComparison.Ordinal)
                        .Trim();
                    if (!string.IsNullOrEmpty(line))
                    {
                        paragraphs.Add(line);
                    }
                }
            }
        }
    }

    private static void EmitShapeTree(
        XElement container,
        int slideNumber,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb,
        XElement? hoistedTitleParagraph,
        ref bool wroteHeading,
        ref int equationCount)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == P + "sp")
            {
                XElement? nvSpPr = child.Element(P + "nvSpPr");
                string? phType = (string?)nvSpPr?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type");
                bool isTitle = IsPrimaryTitleShape(child) ||
                               (!wroteHeading && hoistedTitleParagraph is null && string.Equals(phType, "subTitle", StringComparison.OrdinalIgnoreCase));

                XElement? txBody = child.Element(P + "txBody");
                if (txBody is null) continue;

                foreach (XElement p in txBody.Elements(A + "p"))
                {
                    if (ReferenceEquals(p, hoistedTitleParagraph))
                    {
                        continue;
                    }

                    if (TryExtractSoleEquationBlock(p, out string? soleLatex))
                    {
                        equationCount++;
                        sb.AppendLine("$$").AppendLine(soleLatex!).AppendLine("$$").AppendLine();
                        continue;
                    }

                    bool suppressBold = isTitle && !wroteHeading;
                    string text = RenderDrawingParagraphContent(p, rels, suppressBold, ref equationCount).Trim();
                    if (string.IsNullOrEmpty(text)) continue;

                    if (isTitle && !wroteHeading)
                    {
                        sb.Append(slideNumber == 1 ? "# " : "## ").AppendLine(text).AppendLine();
                        wroteHeading = true;
                    }
                    else
                    {
                        int lvl = int.TryParse((string?)p.Element(A + "pPr")?.Attribute("lvl"), CultureInfo.InvariantCulture, out int parsedLvl)
                            ? Math.Clamp(parsedLvl, 0, 6)
                            : 0;
                        sb.Append(' ', lvl * 2).Append("- ").AppendLine(text);
                    }
                }
            }
            else if (child.Name == P + "grpSp")
            {
                EmitShapeTree(child, slideNumber, rawParts, rels, options, assets, warnings, sb, hoistedTitleParagraph, ref wroteHeading, ref equationCount);
            }
            else if (child.Name == P + "graphicFrame")
            {
                foreach (XElement tbl in child.Descendants(A + "tbl"))
                {
                    sb.AppendLine();
                    EmitSlideTable(tbl, rels, sb, ref equationCount);
                }
            }
            else if (child.Name == P + "pic")
            {
                string? rId = WordToMarkdownConverter.ResolveBlipRelId(child.Element(P + "blipFill")?.Element(A + "blip"));
                if (!string.IsNullOrEmpty(rId))
                {
                    if (rels.TryGetValue(rId, out (string Type, string Target) rel) &&
                        rawParts.TryGetValue(rel.Target, out byte[]? imgBytes))
                    {
                        XElement? cNvPr = child.Element(P + "nvPicPr")?.Element(P + "cNvPr");
                        string? alt = (string?)cNvPr?.Attribute("descr");
                        var imgSb = new StringBuilder();
                        WordToMarkdownConverter.EmitImageToken(imgBytes, Path.GetExtension(rel.Target), options, assets, imgSb, alt);
                        if (imgSb.Length > 0)
                        {
                            string imgMarkdown = imgSb.ToString();
                            string? picLink = ResolveHyperlinkClickUrl(cNvPr, rels);
                            if (!string.IsNullOrEmpty(picLink) && options.ImageMode != MarkdownExportImageMode.Omit)
                            {
                                imgMarkdown = $"[{imgMarkdown}]({WordToMarkdownConverter.FormatMarkdownLinkDestination(picLink)})";
                            }
                            sb.AppendLine().AppendLine(imgMarkdown);
                        }
                    }
                    else
                    {
                        warnings.Add($"Slide {slideNumber}: unresolved image relationship '{rId}'.");
                    }
                }
            }
        }
    }

    private static bool TryExtractSoleEquationBlock(XElement p, out string? latex)
    {
        latex = null;
        bool hasNonEmptyTextRun = p.Elements()
            .Where(e => e.Name == A + "r" || e.Name == A + "fld")
            .Any(e => !string.IsNullOrWhiteSpace((string?)e.Element(A + "t")));
        if (hasNonEmptyTextRun)
        {
            return false;
        }

        List<XElement> mathNodes = CollectDirectOrChoiceMathElements(p);
        if (mathNodes.Count != 1)
        {
            return false;
        }

        string converted = MorionDocument.OmmlToLatex(mathNodes[0]);
        if (string.IsNullOrWhiteSpace(converted))
        {
            return false;
        }

        latex = converted.Trim();
        return true;
    }

    private static List<XElement> CollectDirectOrChoiceMathElements(XElement container)
    {
        var list = new List<XElement>();
        foreach (XElement child in container.Elements())
        {
            if (child.Name == M + "oMath")
            {
                list.Add(child);
            }
            else if (child.Name == M + "oMathPara")
            {
                list.AddRange(child.Elements(M + "oMath"));
            }
            else if (child.Name == Mc + "AlternateContent")
            {
                XElement? choice = child.Element(Mc + "Choice");
                if (choice is not null)
                {
                    list.AddRange(choice.Descendants(M + "oMath"));
                }
            }
            else if (child.Name != A + "r" && child.Name != A + "fld" && child.Name != A + "pPr" && child.Name != A + "endParaRPr")
            {
                list.AddRange(child.Descendants(M + "oMath"));
            }
        }
        return list;
    }

    private static string RenderDrawingParagraphContent(
        XElement p,
        Dictionary<string, (string Type, string Target)> rels,
        bool suppressBold,
        ref int equationCount)
    {
        var sb = new StringBuilder();
        AppendDrawingChildren(p, rels, suppressBold, sb, ref equationCount);
        return sb.ToString();
    }

    private static void AppendDrawingChildren(
        XElement container,
        Dictionary<string, (string Type, string Target)> rels,
        bool suppressBold,
        StringBuilder sb,
        ref int equationCount)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == A + "r" || child.Name == A + "fld")
            {
                AppendDrawingRun(child, rels, suppressBold, sb);
            }
            else if (child.Name == A + "br")
            {
                sb.Append(' ');
            }
            else if (child.Name == M + "oMath")
            {
                string latex = MorionDocument.OmmlToLatex(child);
                if (!string.IsNullOrWhiteSpace(latex))
                {
                    equationCount++;
                    sb.Append('$').Append(latex.Trim()).Append('$');
                }
            }
            else if (child.Name == M + "oMathPara")
            {
                foreach (XElement eq in child.Elements(M + "oMath"))
                {
                    string latex = MorionDocument.OmmlToLatex(eq);
                    if (!string.IsNullOrWhiteSpace(latex))
                    {
                        equationCount++;
                        sb.Append('$').Append(latex.Trim()).Append('$');
                    }
                }
            }
            else if (child.Name == Mc + "AlternateContent")
            {
                XElement? choice = child.Element(Mc + "Choice");
                if (choice is not null && choice.Descendants(M + "oMath").Any())
                {
                    foreach (XElement eq in choice.Descendants(M + "oMath"))
                    {
                        string latex = MorionDocument.OmmlToLatex(eq);
                        if (!string.IsNullOrWhiteSpace(latex))
                        {
                            equationCount++;
                            sb.Append('$').Append(latex.Trim()).Append('$');
                        }
                    }
                }
                else if (child.Element(Mc + "Fallback") is { } fallback)
                {
                    AppendDrawingChildren(fallback, rels, suppressBold, sb, ref equationCount);
                }
            }
            else if (child.Name != A + "pPr" && child.Name != A + "endParaRPr")
            {
                foreach (XElement eq in child.Descendants(M + "oMath"))
                {
                    string latex = MorionDocument.OmmlToLatex(eq);
                    if (!string.IsNullOrWhiteSpace(latex))
                    {
                        equationCount++;
                        sb.Append('$').Append(latex.Trim()).Append('$');
                    }
                }
            }
        }
    }

    private static void AppendDrawingRun(
        XElement r,
        Dictionary<string, (string Type, string Target)> rels,
        bool suppressBold,
        StringBuilder sb)
    {
        string raw = (string?)r.Element(A + "t") ?? string.Empty;
        if (string.IsNullOrEmpty(raw)) return;

        XElement? rPr = r.Element(A + "rPr");
        bool bold = !suppressBold && ((string?)rPr?.Attribute("b") is "1" or "true");
        bool italic = (string?)rPr?.Attribute("i") is "1" or "true";
        string? strikeAttr = (string?)rPr?.Attribute("strike");
        bool strike = string.Equals(strikeAttr, "sngStrike", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(strikeAttr, "dblStrike", StringComparison.OrdinalIgnoreCase);
        int baseline = int.TryParse((string?)rPr?.Attribute("baseline"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bl) ? bl : 0;
        string? vertAlign = baseline > 0 ? "superscript" : (baseline < 0 ? "subscript" : null);
        string? font = (string?)rPr?.Element(A + "latin")?.Attribute("typeface")
                       ?? (string?)rPr?.Element(A + "ea")?.Attribute("typeface")
                       ?? (string?)rPr?.Element(A + "cs")?.Attribute("typeface");
        bool isMono = font is not null &&
                      (font.Contains("Consolas", StringComparison.OrdinalIgnoreCase) ||
                       font.Contains("Mono", StringComparison.OrdinalIgnoreCase) ||
                       font.Contains("Courier", StringComparison.OrdinalIgnoreCase));

        var runSb = new StringBuilder();
        WordToMarkdownConverter.AppendFormattedSegment(runSb, raw, bold, italic, strike, highlight: false, vertAlign, isMono);
        string formatted = runSb.ToString();

        string? linkUrl = ResolveHyperlinkClickUrl(rPr, rels);
        if (!string.IsNullOrEmpty(linkUrl))
        {
            WordToMarkdownConverter.SplitOuterWhitespace(formatted, out ReadOnlySpan<char> lead, out ReadOnlySpan<char> core, out ReadOnlySpan<char> trail);
            if (!core.IsEmpty)
            {
                sb.Append(lead)
                  .Append('[')
                  .Append(core)
                  .Append("](")
                  .Append(WordToMarkdownConverter.FormatMarkdownLinkDestination(linkUrl))
                  .Append(')')
                  .Append(trail);
                return;
            }
        }

        sb.Append(formatted);
    }

    private static string? ResolveHyperlinkClickUrl(
        XElement? propertyElement,
        Dictionary<string, (string Type, string Target)> rels)
    {
        string? rid = (string?)propertyElement?.Element(A + "hlinkClick")?.Attribute(R + "id");
        if (string.IsNullOrEmpty(rid) || !rels.TryGetValue(rid, out (string Type, string Target) rel))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(rel.Target) ||
            rel.Target.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
            MarkdownHtmlRenderer.IsDangerousUrl(rel.Target))
        {
            return null;
        }

        return rel.Target;
    }

    private static void EmitSlideTable(
        XElement tbl,
        Dictionary<string, (string Type, string Target)> rels,
        StringBuilder sb,
        ref int equationCount)
    {
        List<XElement> rows = tbl.Elements(A + "tr").ToList();
        if (rows.Count == 0) return;

        int maxCols = rows.Max(r => r.Elements(A + "tc").Count());
        if (maxCols == 0) return;

        for (int r = 0; r < rows.Count; r++)
        {
            List<XElement> cells = rows[r].Elements(A + "tc").ToList();
            bool isHeaderRow = r == 0;
            sb.Append('|');
            for (int c = 0; c < maxCols; c++)
            {
                string val = string.Empty;
                if (c < cells.Count)
                {
                    var cellParts = new List<string>();
                    foreach (XElement p in cells[c].Elements(A + "txBody").Elements(A + "p"))
                    {
                        string part = RenderDrawingParagraphContent(p, rels, suppressBold: isHeaderRow, ref equationCount).Trim();
                        if (!string.IsNullOrEmpty(part))
                        {
                            cellParts.Add(part);
                        }
                    }

                    val = string.Join(" ", cellParts)
                        .Replace("|", "\\|", StringComparison.Ordinal)
                        .Replace("\r", " ", StringComparison.Ordinal)
                        .Replace("\n", " ", StringComparison.Ordinal)
                        .Trim();
                }

                sb.Append(' ').Append(val).Append(" |");
            }
            sb.AppendLine();

            if (r == 0)
            {
                sb.Append('|');
                for (int c = 0; c < maxCols; c++) sb.Append(" --- |");
                sb.AppendLine();
            }
        }
        sb.AppendLine();
    }
}
