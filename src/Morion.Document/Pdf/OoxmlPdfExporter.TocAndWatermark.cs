using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

public static partial class OoxmlPdfExporter
{
    [GeneratedRegex(@"rotation\s*:\s*([-+]?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex VmlRotationRegex();

    [GeneratedRegex(@"font-size\s*:\s*([-+]?\d+(?:\.\d+)?)\s*pt", RegexOptions.IgnoreCase)]
    private static partial Regex VmlFontSizeRegex();

    [GeneratedRegex(@"font-family\s*:\s*[""']?([^;""']+)[""']?", RegexOptions.IgnoreCase)]
    private static partial Regex VmlFontFamilyRegex();

    [GeneratedRegex(@"TOC\s+\\o\s+[""']1-(\d+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex TocMaxLevelRegex();

    private static void ExtractHeaderVisuals(
        PdfDocumentBuilder pdf,
        XElement hdrRoot,
        string targetPart,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        OoxmlPdfExportOptions options)
    {
        Dictionary<string, (string Type, string Target)> hdrRels = LoadPartRels(xmlDocs, targetPart);
        foreach (XElement p in Els(hdrRoot, "p"))
        {
            XElement? vShape = Desc(p, "shape");
            string? wmText = (string?)El(vShape, "textpath")?.Attribute("string");
            if (options.IncludeWatermarks && !string.IsNullOrWhiteSpace(wmText))
            {
                string? fill = (string?)vShape?.Attribute("fillcolor");
                string? shapeStyle = (string?)vShape?.Attribute("style");
                string? textStyle = (string?)El(vShape, "textpath")?.Attribute("style");
                string? rawOpacity = (string?)El(vShape, "fill")?.Attribute("opacity");
                double opacity = ParseVmlOpacity(rawOpacity, 0.25);
                double rotation = ParseVmlRotation(shapeStyle, -45.0);
                double fontSize = ParseVmlFontSize(textStyle, 54.0);
                string? fontFamily = ParseVmlFontFamily(textStyle);

                pdf.WithWatermark(wmText, w =>
                {
                    if (!string.IsNullOrWhiteSpace(fill) && DocumentColor.TryNormalizeHex(fill, out string norm))
                    {
                        w.Color(norm);
                    }
                    w.Opacity(opacity).Rotation(rotation);
                    if (fontSize > 1.0)
                    {
                        w.FontSize(fontSize);
                    }
                    if (!string.IsNullOrWhiteSpace(fontFamily))
                    {
                        w.Font(fontFamily, fontSize > 1.0 ? fontSize : 54.0);
                    }
                });
                continue;
            }

            if (options.IncludeWatermarks && vShape is not null)
            {
                XElement? imageData = Desc(vShape, "imagedata");
                string? vmlRid = Attr(imageData, "id") ?? Attr(imageData, "relid");
                if (!string.IsNullOrEmpty(vmlRid) &&
                    hdrRels.TryGetValue(vmlRid, out var vmlMedia) &&
                    binParts.TryGetValue(vmlMedia.Target, out byte[]? vmlBytes))
                {
                    string? vmlStyle = (string?)vShape.Attribute("style");
                    double rotation = ParseVmlRotation(vmlStyle, 0.0);
                    pdf.WithImageWatermark(vmlBytes, w => w.Rotation(rotation).Opacity(0.25));
                    continue;
                }
            }

            XElement? anchor = p.Descendants().FirstOrDefault(e =>
                e.Name.LocalName == "anchor" && (string?)e.Attribute("behindDoc") == "1");
            if (anchor is null)
            {
                continue;
            }

            string? rid = Attr(Desc(anchor, "blip"), "embed");
            if (string.IsNullOrEmpty(rid) ||
                !hdrRels.TryGetValue(rid, out var media) ||
                !binParts.TryGetValue(media.Target, out byte[]? imgBytes))
            {
                continue;
            }

            string? docPrName = (string?)El(anchor, "docPr")?.Attribute("name");
            if (docPrName?.Contains("Background", StringComparison.OrdinalIgnoreCase) == true && options.IncludeBackgrounds)
            {
                pdf.WithBackgroundImage(imgBytes);
            }
            else if (options.IncludeWatermarks)
            {
                double opacity = 0.25;
                XElement? alphaMod = Desc(anchor, "alphaModFix");
                if (TryAttrDouble(alphaMod, "amt", out double amt) && amt > 0.0)
                {
                    opacity = Math.Clamp(amt / 100000.0, 0.05, 1.0);
                }

                double rotation = 0.0;
                XElement? xfrm = Desc(anchor, "xfrm");
                if (TryAttrDouble(xfrm, "rot", out double rotUnits))
                {
                    rotation = rotUnits / 60000.0;
                }

                double scalePct = 100.0;
                XElement? ext = El(anchor, "extent");
                if (TryAttrDouble(ext, "cx", out double cxEmu) && cxEmu > 0.0)
                {
                    double wPt = cxEmu / 12700.0;
                    // Default reference page watermark span ~ 380 pt at 100%
                    scalePct = Math.Clamp((wPt / 380.0) * 100.0, 20.0, 200.0);
                }

                pdf.WithImageWatermark(imgBytes, w => w.Opacity(opacity).Rotation(rotation).Scale(scalePct));
            }
        }
    }

    private static bool TryExportWordSdt(
        PdfDocumentBuilder pdf,
        XElement sdt,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        Dictionary<string, (string Type, string Target)> docRels,
        OoxmlPdfExportOptions options,
        double printableWidthPt,
        List<string> bullets)
    {
        XElement? sdtPr = El(sdt, "sdtPr");
        XElement? sdtContent = El(sdt, "sdtContent");
        if (sdtContent is null)
        {
            return true;
        }

        if (IsWordTocSdtElement(sdt, sdtPr, sdtContent))
        {
            FlushBullets(pdf, bullets);
            string? tagVal = Attr(El(sdtPr, "tag"), "val");
            // Per A2 1:1 WYSIWYG parity contract: IndexOnly TOCs live in the left panel / PDF /Outlines bookmarks only
            // and never emit a TOC block into PDF body pages.
            if (string.Equals(tagVal, "morion:toc:index", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            PdfTocBlock tocBlock = ParseTocBlockFromParagraphs(
                Els(sdtContent, "p").ToList(),
                tagVal);
            if (tocBlock.DisplayMode == WordTocDisplayMode.StaticContent ||
                (string.IsNullOrWhiteSpace(tagVal) && tocBlock.StaticEntries.Count > 0))
            {
                pdf.AddTocBlock(tocBlock);
            }
            return true;
        }

        foreach (XElement inner in sdtContent.Elements())
        {
            if (inner.Name.LocalName == "p")
            {
                if (HasActiveWordListNumbering(inner))
                {
                    string bt = ExtractWordParagraphText(inner);
                    if (!string.IsNullOrWhiteSpace(bt)) bullets.Add(bt);
                    continue;
                }
                FlushBullets(pdf, bullets);
                ExportWordParagraph(pdf, inner, xmlDocs, binParts, docRels, options, printableWidthPt);
            }
            else if (inner.Name.LocalName == "tbl")
            {
                FlushBullets(pdf, bullets);
                WordTableBuilder tbl = ParseWordTable(inner, printableWidthPt);
                if (tbl.Rows.Count > 0)
                {
                    pdf.AddTable(t =>
                    {
                        t.Style(tbl.Preset).WidthPercent(tbl.WidthPercentValue);
                        if (tbl.ColumnPercents is { Length: > 0 } pcts) t.ColumnWidthsPercent(pcts);
                        t.Rows.AddRange(tbl.Rows);
                    });
                }
            }
        }

        return true;
    }

    private static bool TryExportBareWordTocSequence(
        PdfDocumentBuilder pdf,
        List<XElement> bodyElements,
        ref int index,
        List<string> bullets)
    {
        XElement first = bodyElements[index];
        string? styleId = Attr(El(El(first, "pPr"), "pStyle"), "val");
        bool isTocHeading = string.Equals(styleId, "TOCHeading", StringComparison.OrdinalIgnoreCase);
        bool isTocField = !isTocHeading && ParagraphContainsTocInstruction(first);
        if (!isTocHeading && !isTocField)
        {
            return false;
        }

        var collected = new List<XElement> { first };
        int cursor = index + 1;
        while (cursor < bodyElements.Count && bodyElements[cursor].Name.LocalName == "p")
        {
            XElement candidate = bodyElements[cursor];
            string? cStyle = Attr(El(El(candidate, "pPr"), "pStyle"), "val");
            if ((cStyle is not null && cStyle.StartsWith("TOC", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(cStyle, "TOCHeading", StringComparison.OrdinalIgnoreCase)) ||
                ParagraphContainsTocInstruction(candidate))
            {
                collected.Add(candidate);
                cursor++;
            }
            else
            {
                break;
            }
        }

        bool hasTocEntryOrField = isTocField || collected.Count > 1;
        if (!hasTocEntryOrField)
        {
            return false;
        }

        FlushBullets(pdf, bullets);
        PdfTocBlock block = ParseTocBlockFromParagraphs(collected, tagVal: null);
        pdf.AddTocBlock(block);
        index = cursor - 1;
        return true;
    }

    private static bool IsWordTocSdtElement(XElement sdt, XElement? sdtPr, XElement sdtContent)
    {
        string? tagVal = Attr(El(sdtPr, "tag"), "val");
        if (!string.IsNullOrWhiteSpace(tagVal) &&
            tagVal.StartsWith("morion:toc:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string? gallery = Attr(Desc(sdtPr, "docPartGallery"), "val");
        if (string.Equals(gallery, "Table of Contents", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (XElement p in Els(sdtContent, "p"))
        {
            string? style = Attr(El(El(p, "pPr"), "pStyle"), "val");
            if (style is not null && style.StartsWith("TOC", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (ParagraphContainsTocInstruction(p))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ParagraphContainsTocInstruction(XElement p)
    {
        foreach (XElement instr in p.Descendants().Where(e => e.Name.LocalName == "instrText"))
        {
            if (instr.Value.Contains("TOC", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static PdfTocBlock ParseTocBlockFromParagraphs(List<XElement> paragraphs, string? tagVal)
    {
        string title = string.Empty;
        int maxLevel = 3;
        bool showPageNumbers = true;
        bool useDottedLeader = true;
        bool isStatic = string.Equals(tagVal, "morion:toc:static", StringComparison.OrdinalIgnoreCase);
        var entries = new List<PdfTocRenderEntry>();

        foreach (XElement p in paragraphs)
        {
            XElement? pPr = El(p, "pPr");
            string? pStyle = Attr(El(pPr, "pStyle"), "val");

            foreach (XElement instr in p.Descendants().Where(e => e.Name.LocalName == "instrText"))
            {
                string iv = instr.Value;
                Match ml = TocMaxLevelRegex().Match(iv);
                if (ml.Success && int.TryParse(ml.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvlParsed))
                {
                    maxLevel = Math.Clamp(lvlParsed, 1, 6);
                }

                if (iv.Contains(@"\n", StringComparison.Ordinal))
                {
                    showPageNumbers = false;
                }
            }

            if (string.Equals(pStyle, "TOCHeading", StringComparison.OrdinalIgnoreCase))
            {
                string t = ExtractWordParagraphText(p).Trim();
                if (!string.IsNullOrEmpty(t))
                {
                    title = t;
                }
                continue;
            }

            if (string.Equals(pStyle, "TOCSummary", StringComparison.OrdinalIgnoreCase))
            {
                string summary = ExtractWordParagraphText(p).Trim();
                if (!string.IsNullOrEmpty(summary) && entries.Count > 0)
                {
                    PdfTocRenderEntry last = entries[^1];
                    string combined = string.IsNullOrEmpty(last.SummaryContent) ? summary : $"{last.SummaryContent} {summary}";
                    entries[^1] = last with { SummaryContent = combined };
                }
                continue;
            }

            XElement? tabEl = Desc(El(pPr, "tabs"), "tab");
            if (string.Equals(Attr(tabEl, "leader"), "none", StringComparison.OrdinalIgnoreCase))
            {
                useDottedLeader = false;
            }

            string rawText = ExtractTocEntryTextWithTabs(p);
            if (string.IsNullOrWhiteSpace(rawText) ||
                rawText.Contains("更新功能變數", StringComparison.Ordinal))
            {
                continue;
            }

            int level = pStyle?.ToUpperInvariant() switch
            {
                "TOC1" => 1,
                "TOC2" => 2,
                "TOC3" => 3,
                "TOC4" => 4,
                "TOC5" => 5,
                "TOC6" => 6,
                _ => 1
            };

            string entryTitle = rawText.Trim();
            int entryPage = 1;
            int tabIdx = entryTitle.LastIndexOf('\t');
            if (tabIdx > 0)
            {
                string tail = entryTitle[(tabIdx + 1)..].Trim();
                if (int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPg))
                {
                    entryPage = Math.Max(1, parsedPg);
                    entryTitle = entryTitle[..tabIdx].Trim();
                }
            }

            if (!string.IsNullOrEmpty(entryTitle))
            {
                entries.Add(new PdfTocRenderEntry(level, entryTitle, entryPage));
            }
        }

        return new PdfTocBlock(
            title,
            maxLevel,
            showPageNumbers,
            useDottedLeader,
            isStatic ? WordTocDisplayMode.StaticContent : WordTocDisplayMode.IndexOnly,
            entries);
    }

    private static string ExtractTocEntryTextWithTabs(XElement p)
    {
        var sb = new System.Text.StringBuilder();
        var stack = new Stack<bool>();
        WalkParagraphWithFields(p, sb, stack, preserveTabs: true);
        return sb.ToString();
    }

    private static double ParseVmlOpacity(string? rawOpacity, double fallback)
    {
        if (string.IsNullOrWhiteSpace(rawOpacity))
        {
            return fallback;
        }

        string s = rawOpacity.Trim();
        if ((s.EndsWith('f') || s.EndsWith('F')) &&
            double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double fixedVal) &&
            double.IsFinite(fixedVal))
        {
            return Math.Clamp(fixedVal / 65536.0, 0.05, 1.0);
        }

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double decVal) &&
            double.IsFinite(decVal))
        {
            return Math.Clamp(decVal, 0.05, 1.0);
        }

        return fallback;
    }

    private static double ParseVmlRotation(string? style, double fallback)
    {
        if (string.IsNullOrWhiteSpace(style))
        {
            return fallback;
        }

        Match m = VmlRotationRegex().Match(style);
        if (m.Success &&
            double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double deg) &&
            double.IsFinite(deg))
        {
            return deg;
        }

        return fallback;
    }

    private static double ParseVmlFontSize(string? style, double fallback)
    {
        if (string.IsNullOrWhiteSpace(style))
        {
            return fallback;
        }

        Match m = VmlFontSizeRegex().Match(style);
        if (m.Success &&
            double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pt) &&
            double.IsFinite(pt) &&
            pt > 0)
        {
            return pt;
        }

        return fallback;
    }

    private static string? ParseVmlFontFamily(string? style)
    {
        if (string.IsNullOrWhiteSpace(style))
        {
            return null;
        }

        Match m = VmlFontFamilyRegex().Match(style);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }
}
