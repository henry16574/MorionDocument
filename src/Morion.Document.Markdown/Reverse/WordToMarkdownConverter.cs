using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Markdown.Core.Rendering;

namespace Morion.Document.Markdown.Reverse;

/// <summary>將 Word (<c>.docx</c> / <c>.dotx</c> / Flat OPC <c>.xml</c>) 轉換為保留格式、表格、引用、註腳、超連結、OMML 公式與圖片的 Markdown。</summary>
internal static partial class WordToMarkdownConverter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Pkg = "http://schemas.microsoft.com/office/2006/xmlPackage";

    public static DocumentToMarkdownResult Convert(byte[] bytes, DocumentToMarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var warnings = new List<string>();
        Dictionary<string, byte[]> rawParts = LoadParts(bytes, out Dictionary<string, XDocument> xmlParts, warnings);

        EnsureNoMacros(rawParts, xmlParts);
        if (!xmlParts.TryGetValue("word/document.xml", out XDocument? docXml) || docXml.Root is null)
        {
            throw new InvalidDataException("Word document does not contain word/document.xml.");
        }

        XElement body = docXml.Root.Element(W + "body") ?? throw new InvalidDataException("word/document.xml missing <w:body>.");
        Dictionary<string, (string Type, string Target)> rels = ReadRelationships(xmlParts, "word/document.xml");
        Dictionary<string, int> styleHeadings = ReadStyleHeadingLevels(xmlParts);
        Dictionary<(string NumId, int Level), bool> orderedLists = ReadOrderedLists(xmlParts);

        var assets = new List<MarkdownDocumentAsset>();
        var sb = new StringBuilder(2048);

        if (options.IncludeYamlFrontMatter && xmlParts.TryGetValue("docProps/core.xml", out XDocument? coreXml))
        {
            EmitCoreMetadataYaml(sb, coreXml);
        }

        int headingCount = 0;
        int paragraphCount = 0;
        int tableCount = 0;
        int equationCount = 0;
        bool inList = false;

        EmitBodyContainer(body, rawParts, rels, styleHeadings, orderedLists, options, assets, warnings, sb,
            ref headingCount, ref paragraphCount, ref tableCount, ref equationCount, ref inList);

        if (inList)
        {
            sb.AppendLine();
        }

        EmitFootnotes(xmlParts, sb);
        EmitEndnotes(xmlParts, sb);

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["paragraphs"] = paragraphCount.ToString(CultureInfo.InvariantCulture),
            ["headings"] = headingCount.ToString(CultureInfo.InvariantCulture),
            ["tables"] = tableCount.ToString(CultureInfo.InvariantCulture),
            ["equations"] = equationCount.ToString(CultureInfo.InvariantCulture),
            ["images"] = assets.Count.ToString(CultureInfo.InvariantCulture)
        };

        return new DocumentToMarkdownResult(sb.ToString().TrimEnd() + "\n", MarkdownSourceDocumentKind.Word, assets, stats, warnings);
    }

    private static void EmitBodyContainer(
        XElement container,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        Dictionary<string, int> styleHeadings,
        Dictionary<(string NumId, int Level), bool> orderedLists,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb,
        ref int headingCount,
        ref int paragraphCount,
        ref int tableCount,
        ref int equationCount,
        ref bool inList)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name == W + "p")
            {
                paragraphCount++;
                EmitParagraph(child, rawParts, rels, styleHeadings, orderedLists, options, assets, warnings, sb, ref headingCount, ref equationCount, ref inList);
            }
            else if (child.Name == W + "tbl")
            {
                if (inList)
                {
                    sb.AppendLine();
                    inList = false;
                }

                tableCount++;
                EmitTable(child, rawParts, rels, options, assets, warnings, sb, ref equationCount);
            }
            else if (child.Name == W + "sdt" && child.Element(W + "sdtContent") is { } sdtContent)
            {
                EmitBodyContainer(sdtContent, rawParts, rels, styleHeadings, orderedLists, options, assets, warnings, sb,
                    ref headingCount, ref paragraphCount, ref tableCount, ref equationCount, ref inList);
            }
        }
    }

    private static void EmitParagraph(
        XElement p,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        Dictionary<string, int> styleHeadings,
        Dictionary<(string NumId, int Level), bool> orderedLists,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb,
        ref int headingCount,
        ref int equationCount,
        ref bool inList)
    {
        XElement? pPr = p.Element(W + "pPr");
        string? styleVal = (string?)pPr?.Element(W + "pStyle")?.Attribute(W + "val");
        int headingLevel = ResolveHeadingLevel(pPr, styleVal, styleHeadings);

        XElement? oMathPara = p.Element(M + "oMathPara");
        if (oMathPara is not null && p.Elements(W + "r").All(r => string.IsNullOrWhiteSpace(r.Value)))
        {
            XElement? eq = oMathPara.Element(M + "oMath");
            if (eq is not null)
            {
                string latex = MorionDocument.OmmlToLatex(eq);
                if (!string.IsNullOrWhiteSpace(latex))
                {
                    if (inList)
                    {
                        sb.AppendLine();
                        inList = false;
                    }

                    equationCount++;
                    sb.AppendLine("$$").AppendLine(latex.Trim()).AppendLine("$$").AppendLine();
                    return;
                }
            }
        }

        string lineText = RenderParagraphContent(p, rawParts, rels, options, assets, warnings, isHeading: headingLevel > 0, ref equationCount).Trim();
        if (string.IsNullOrEmpty(lineText))
        {
            return;
        }

        if (headingLevel > 0)
        {
            if (inList)
            {
                sb.AppendLine();
                inList = false;
            }

            headingCount++;
            sb.Append('#', Math.Clamp(headingLevel, 1, 6)).Append(' ').AppendLine(lineText).AppendLine();
            return;
        }

        XElement? numPr = pPr?.Element(W + "numPr");
        string numId = (string?)numPr?.Element(W + "numId")?.Attribute(W + "val") ?? string.Empty;
        if (numPr is not null && !string.IsNullOrEmpty(numId) && !string.Equals(numId, "0", StringComparison.Ordinal))
        {
            int ilvl = int.TryParse((string?)numPr.Element(W + "ilvl")?.Attribute(W + "val"), CultureInfo.InvariantCulture, out int lvl) ? Math.Clamp(lvl, 0, 8) : 0;
            bool ordered = orderedLists.TryGetValue((numId, ilvl), out bool isOrd)
                ? isOrd
                : (orderedLists.TryGetValue((numId, 0), out bool isOrd0) && isOrd0);
            sb.Append(' ', ilvl * 2).Append(ordered ? "1. " : "- ").AppendLine(lineText);
            inList = true;
            return;
        }

        if (inList)
        {
            sb.AppendLine();
            inList = false;
        }

        if (IsBlockquoteParagraph(pPr, styleVal, out int quoteDepth))
        {
            var prefixSb = new StringBuilder(quoteDepth * 2);
            for (int d = 0; d < quoteDepth; d++)
            {
                prefixSb.Append("> ");
            }
            string prefix = prefixSb.ToString();
            ReadOnlySpan<char> span = lineText.AsSpan();
            foreach (Range r in span.Split('\n'))
            {
                sb.Append(prefix).Append(span[r].TrimEnd('\r')).AppendLine();
            }
            sb.AppendLine();
            return;
        }

        sb.AppendLine(lineText).AppendLine();
    }

    private static bool IsBlockquoteParagraph(XElement? pPr, string? styleVal, out int depth)
    {
        depth = 0;
        if (pPr is null)
        {
            return false;
        }

        bool isQuoteStyle = string.Equals(styleVal, "Quote", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(styleVal, "IntenseQuote", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(styleVal, "BlockText", StringComparison.OrdinalIgnoreCase);

        XElement? pBdr = pPr.Element(W + "pBdr");
        bool hasLeftQuoteBar = pBdr is not null &&
                               HasActiveBorder(pBdr.Element(W + "left")) &&
                               !HasActiveBorder(pBdr.Element(W + "top")) &&
                               !HasActiveBorder(pBdr.Element(W + "right")) &&
                               !HasActiveBorder(pBdr.Element(W + "bottom"));

        if (!isQuoteStyle && !hasLeftQuoteBar)
        {
            return false;
        }

        string? leftIndStr = (string?)pPr.Element(W + "ind")?.Attribute(W + "left")
                             ?? (string?)pPr.Element(W + "ind")?.Attribute(W + "start");
        if (int.TryParse(leftIndStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int leftTwips) && leftTwips > 720)
        {
            depth = Math.Clamp((leftTwips + 180) / 540, 1, 6);
        }
        else
        {
            depth = 1;
        }

        return true;
    }

    private static bool HasActiveBorder(XElement? borderEl)
    {
        if (borderEl is null)
        {
            return false;
        }

        string? val = (string?)borderEl.Attribute(W + "val");
        return !string.IsNullOrEmpty(val) &&
               !string.Equals(val, "none", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(val, "nil", StringComparison.OrdinalIgnoreCase);
    }

    private static string RenderParagraphContent(
        XElement p,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        bool isHeading,
        ref int equationCount)
    {
        var sb = new StringBuilder();
        AppendParagraphChildNodes(p, rawParts, rels, options, assets, warnings, isHeading, sb, ref equationCount);
        return sb.ToString();
    }

    private static void AppendParagraphChildNodes(
        XElement container,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        bool isHeading,
        StringBuilder sb,
        ref int equationCount)
    {
        foreach (XElement node in container.Elements())
        {
            if (node.Name == W + "del" || node.Name == W + "moveFrom")
            {
                continue;
            }
            else if (node.Name == W + "ins" || node.Name == W + "moveTo")
            {
                AppendParagraphChildNodes(node, rawParts, rels, options, assets, warnings, isHeading, sb, ref equationCount);
            }
            else if (node.Name == W + "r")
            {
                AppendRun(node, rawParts, rels, options, assets, warnings, isHeading, sb);
            }
            else if (node.Name == W + "hyperlink")
            {
                string? rid = (string?)node.Attribute(R + "id");
                string? anchor = (string?)node.Attribute(W + "anchor");
                var labelSb = new StringBuilder();
                AppendParagraphChildNodes(node, rawParts, rels, options, assets, warnings, isHeading, labelSb, ref equationCount);
                string rawLabel = labelSb.ToString();

                string? targetUrl = null;
                if (!string.IsNullOrEmpty(rid) && rels.TryGetValue(rid, out (string Type, string Target) rel))
                {
                    targetUrl = !string.IsNullOrEmpty(anchor) ? $"{rel.Target}#{anchor}" : rel.Target;
                }
                else if (!string.IsNullOrEmpty(anchor))
                {
                    targetUrl = $"#{anchor}";
                }

                if (!string.IsNullOrEmpty(targetUrl) && !MarkdownHtmlRenderer.IsDangerousUrl(targetUrl))
                {
                    SplitOuterWhitespace(rawLabel, out ReadOnlySpan<char> lead, out ReadOnlySpan<char> core, out ReadOnlySpan<char> trail);
                    if (core.IsEmpty)
                    {
                        sb.Append(rawLabel);
                    }
                    else
                    {
                        sb.Append(lead)
                          .Append('[')
                          .Append(core)
                          .Append("](")
                          .Append(FormatMarkdownLinkDestination(targetUrl))
                          .Append(')')
                          .Append(trail);
                    }
                }
                else
                {
                    sb.Append(rawLabel);
                }
            }
            else if (node.Name == W + "sdt" && node.Element(W + "sdtContent") is { } sdtContent)
            {
                AppendParagraphChildNodes(sdtContent, rawParts, rels, options, assets, warnings, isHeading, sb, ref equationCount);
            }
            else if (node.Name == M + "oMath")
            {
                string latex = MorionDocument.OmmlToLatex(node);
                if (!string.IsNullOrWhiteSpace(latex))
                {
                    equationCount++;
                    sb.Append('$').Append(latex.Trim()).Append('$');
                }
            }
            else if (node.Name == M + "oMathPara" && node.Element(M + "oMath") is { } eq)
            {
                string latex = MorionDocument.OmmlToLatex(eq);
                if (!string.IsNullOrWhiteSpace(latex))
                {
                    equationCount++;
                    sb.Append("$$").Append(latex.Trim()).Append("$$");
                }
            }
        }
    }

    private static void AppendRun(
        XElement run,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        bool suppressBold,
        StringBuilder sb)
    {
        foreach (XElement blip in run.Descendants(A + "blip"))
        {
            string? rId = ResolveBlipRelId(blip);
            if (string.IsNullOrEmpty(rId)) continue;
            if (rels.TryGetValue(rId, out (string Type, string Target) rel) &&
                rawParts.TryGetValue(rel.Target, out byte[]? imgBytes))
            {
                string? alt = blip.Ancestors()
                    .FirstOrDefault(e => e.Name.LocalName == "drawing")
                    ?.Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "docPr")
                    ?.Attribute("descr")?.Value;
                EmitImageToken(imgBytes, Path.GetExtension(rel.Target), options, assets, sb, alt);
            }
            else
            {
                warnings.Add($"Unresolved image relationship '{rId}' in word/document.xml.");
            }
        }

        foreach (XElement fnRef in run.Elements(W + "footnoteReference"))
        {
            string? id = (string?)fnRef.Attribute(W + "id");
            if (!string.IsNullOrEmpty(id) && id is not "0" and not "-1")
            {
                sb.Append("[^").Append(id).Append(']');
            }
        }

        foreach (XElement enRef in run.Elements(W + "endnoteReference"))
        {
            string? id = (string?)enRef.Attribute(W + "id");
            if (!string.IsNullOrEmpty(id) && id is not "0" and not "-1")
            {
                sb.Append("[^en").Append(id).Append(']');
            }
        }

        XElement? rPr = run.Element(W + "rPr");
        bool bold = !suppressBold && IsFlagEnabled(rPr?.Element(W + "b"));
        bool italic = IsFlagEnabled(rPr?.Element(W + "i"));
        bool strike = IsFlagEnabled(rPr?.Element(W + "strike")) || IsFlagEnabled(rPr?.Element(W + "dstrike"));
        string? hlVal = (string?)rPr?.Element(W + "highlight")?.Attribute(W + "val");
        string? shdFill = (string?)rPr?.Element(W + "shd")?.Attribute(W + "fill");
        bool highlight = (!string.IsNullOrEmpty(hlVal) && !string.Equals(hlVal, "none", StringComparison.OrdinalIgnoreCase)) ||
                         string.Equals(shdFill, "FEF08A", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(shdFill, "FFF176", StringComparison.OrdinalIgnoreCase);
        string? vertAlign = (string?)rPr?.Element(W + "vertAlign")?.Attribute(W + "val");
        XElement? rFonts = rPr?.Element(W + "rFonts");
        string? fontName = (string?)rFonts?.Attribute(W + "ascii")
                           ?? (string?)rFonts?.Attribute(W + "hAnsi")
                           ?? (string?)rFonts?.Attribute(W + "cs");
        bool isMono = fontName is not null &&
                      (fontName.Contains("Consolas", StringComparison.OrdinalIgnoreCase) ||
                       fontName.Contains("Mono", StringComparison.OrdinalIgnoreCase) ||
                       fontName.Contains("Courier", StringComparison.OrdinalIgnoreCase));

        var segBuffer = new StringBuilder();
        foreach (XElement child in run.Elements())
        {
            if (child.Name == W + "t")
            {
                segBuffer.Append(child.Value);
            }
            else if (child.Name == W + "tab")
            {
                segBuffer.Append(' ');
            }
            else if (child.Name == W + "noBreakHyphen")
            {
                segBuffer.Append('-');
            }
            else if (child.Name == W + "br" || child.Name == W + "cr")
            {
                if (segBuffer.Length > 0)
                {
                    AppendFormattedSegment(sb, segBuffer.ToString(), bold, italic, strike, highlight, vertAlign, isMono);
                    segBuffer.Clear();
                }
                sb.Append("  \n");
            }
        }

        if (segBuffer.Length > 0)
        {
            AppendFormattedSegment(sb, segBuffer.ToString(), bold, italic, strike, highlight, vertAlign, isMono);
        }
    }

    internal static void AppendFormattedSegment(
        StringBuilder sb,
        string segment,
        bool bold,
        bool italic,
        bool strike,
        bool highlight,
        string? vertAlign,
        bool isMono)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return;
        }

        SplitOuterWhitespace(segment, out ReadOnlySpan<char> lead, out ReadOnlySpan<char> core, out ReadOnlySpan<char> trail);
        if (core.IsEmpty)
        {
            sb.Append(segment);
            return;
        }

        sb.Append(lead);
        string formatted = core.ToString();
        if (isMono)
        {
            formatted = FormatInlineCodeSpan(formatted);
            if (highlight) formatted = $"=={formatted}==";
            if (strike) formatted = $"~~{formatted}~~";
        }
        else
        {
            if (string.Equals(vertAlign, "superscript", StringComparison.OrdinalIgnoreCase)) formatted = $"^{formatted}^";
            else if (string.Equals(vertAlign, "subscript", StringComparison.OrdinalIgnoreCase)) formatted = $"~{formatted}~";
            if (highlight) formatted = $"=={formatted}==";
            if (strike) formatted = $"~~{formatted}~~";
            if (bold && italic) formatted = $"***{formatted}***";
            else if (bold) formatted = $"**{formatted}**";
            else if (italic) formatted = $"*{formatted}*";
        }

        sb.Append(formatted).Append(trail);
    }

    internal static string FormatInlineCodeSpan(string code)
    {
        if (!code.Contains('`', StringComparison.Ordinal))
        {
            return $"`{code}`";
        }

        int maxRun = 0;
        int currentRun = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '`')
            {
                currentRun++;
                if (currentRun > maxRun) maxRun = currentRun;
            }
            else
            {
                currentRun = 0;
            }
        }

        string fence = new('`', maxRun + 1);
        bool needsPad = code[0] == '`' || code[^1] == '`' || (code[0] == ' ' && code[^1] == ' ');
        return needsPad ? $"{fence} {code} {fence}" : $"{fence}{code}{fence}";
    }

    internal static void SplitOuterWhitespace(
        string text,
        out ReadOnlySpan<char> leading,
        out ReadOnlySpan<char> core,
        out ReadOnlySpan<char> trailing)
    {
        ReadOnlySpan<char> span = text.AsSpan();
        int start = 0;
        while (start < span.Length && char.IsWhiteSpace(span[start]))
        {
            start++;
        }

        if (start == span.Length)
        {
            leading = span;
            core = ReadOnlySpan<char>.Empty;
            trailing = ReadOnlySpan<char>.Empty;
            return;
        }

        int end = span.Length - 1;
        while (end >= start && char.IsWhiteSpace(span[end]))
        {
            end--;
        }

        leading = span[..start];
        core = span[start..(end + 1)];
        trailing = span[(end + 1)..];
    }

    internal static string FormatMarkdownLinkDestination(string url)
    {
        string clean = url.Replace("\r", string.Empty, StringComparison.Ordinal)
                          .Replace("\n", string.Empty, StringComparison.Ordinal)
                          .Trim();
        bool needsAngleBrackets = false;
        for (int i = 0; i < clean.Length; i++)
        {
            char ch = clean[i];
            if (ch is ' ' or '\t' or '(' or ')')
            {
                needsAngleBrackets = true;
                break;
            }
        }

        if (!needsAngleBrackets)
        {
            return clean;
        }

        string escaped = clean.Replace("<", "%3C", StringComparison.Ordinal)
                              .Replace(">", "%3E", StringComparison.Ordinal);
        return $"<{escaped}>";
    }

    private static void EmitTable(
        XElement tbl,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, (string Type, string Target)> rels,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb,
        ref int equationCount)
    {
        List<XElement> rows = tbl.Elements(W + "tr").ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var grid = new List<List<string>>(rows.Count);
        int maxCols = 0;
        for (int rIdx = 0; rIdx < rows.Count; rIdx++)
        {
            XElement tr = rows[rIdx];
            bool isHeaderRow = rIdx == 0;
            var rowCells = new List<string>();
            foreach (XElement tc in tr.Elements(W + "tc"))
            {
                var cellParts = new List<string>();
                foreach (XElement cp in tc.Elements(W + "p"))
                {
                    string part = RenderParagraphContent(cp, rawParts, rels, options, assets, warnings, isHeading: isHeaderRow, ref equationCount).Trim();
                    if (!string.IsNullOrEmpty(part)) cellParts.Add(part);
                }
                string cellText = string.Join(" ", cellParts).Trim();
                rowCells.Add(cellText.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal));
            }
            maxCols = Math.Max(maxCols, rowCells.Count);
            grid.Add(rowCells);
        }

        if (maxCols == 0)
        {
            return;
        }

        sb.Append('|');
        for (int c = 0; c < maxCols; c++)
        {
            sb.Append(' ').Append(c < grid[0].Count ? grid[0][c] : string.Empty).Append(" |");
        }
        sb.AppendLine();

        sb.Append('|');
        for (int c = 0; c < maxCols; c++)
        {
            sb.Append(" --- |");
        }
        sb.AppendLine();

        for (int r = 1; r < grid.Count; r++)
        {
            sb.Append('|');
            for (int c = 0; c < maxCols; c++)
            {
                sb.Append(' ').Append(c < grid[r].Count ? grid[r][c] : string.Empty).Append(" |");
            }
            sb.AppendLine();
        }
        sb.AppendLine();
    }

    internal static void EmitImageToken(
        byte[] imgBytes,
        string? extHint,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        StringBuilder sb,
        string? altText = null)
    {
        (string ext, string contentType) = MarkdownOutlineAndStatsHelper.InferImageExtension(imgBytes, extHint);
        string? cleanAlt = string.IsNullOrWhiteSpace(altText)
            ? null
            : altText.Replace("\r", " ", StringComparison.Ordinal)
                     .Replace("\n", " ", StringComparison.Ordinal)
                     .Trim();

        if (options.ImageMode == MarkdownExportImageMode.Omit)
        {
            string label = cleanAlt is null ? "image" : cleanAlt.Replace("-->", "-- >", StringComparison.Ordinal);
            sb.Append("<!-- image: ").Append(label).Append(" -->");
            return;
        }

        string? escapedAlt = cleanAlt?.Replace("[", "\\[", StringComparison.Ordinal)
                                      .Replace("]", "\\]", StringComparison.Ordinal);

        if (options.ImageMode == MarkdownExportImageMode.EmbeddedBase64)
        {
            string b64 = System.Convert.ToBase64String(imgBytes);
            sb.Append("![")
              .Append(escapedAlt ?? "image")
              .Append("](data:")
              .Append(contentType)
              .Append(";base64,")
              .Append(b64)
              .Append(')');
            return;
        }

        int num = assets.Count + 1;
        string fileName = string.Create(CultureInfo.InvariantCulture, $"img_{num:D2}{ext}");
        string relPath = $"{options.AssetsDirectoryName}/{fileName}";
        assets.Add(new MarkdownDocumentAsset(relPath, fileName, contentType, imgBytes));
        sb.Append("![").Append(escapedAlt ?? fileName).Append("](").Append(FormatMarkdownLinkDestination(relPath)).Append(')');
    }
}
