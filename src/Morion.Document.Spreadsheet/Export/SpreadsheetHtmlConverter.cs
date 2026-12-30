using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static class SpreadsheetHtmlConverter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private sealed record StyleMap(
        Dictionary<int, (bool Bold, bool Italic, string? ColorHex)> Fonts,
        Dictionary<int, string?> Fills,
        Dictionary<int, string> NumFmts,
        List<(int NumFmtId, int FontId, int FillId, string? HAlign, string? VAlign, bool WrapText)> Xfs,
        List<(string? FillHex, string? FontHex, bool Bold)> Dxfs);

    private sealed record CfCellEffect(string? BgHex, string? FgHex, bool Bold, double? DataBarPct, string? DataBarHex);

    private readonly record struct ColumnSpec(double? WidthChars, bool Hidden);
    private readonly record struct RowSpec(double? HeightPt, bool Hidden);

    public static string Convert(TemplatePackage pkg, OoxmlHtmlExportOptions options)
    {
        XDocument wbDoc = pkg.GetRequiredXml("xl/workbook.xml");
        XElement wbRoot = wbDoc.Root ?? throw new InvalidOperationException("xl/workbook.xml has no root.");

        (string? coreTitle, string? author, string? subject) = HtmlExportShared.ExtractCoreMetadata(pkg);
        string title = !string.IsNullOrWhiteSpace(options.TitleOverride)
            ? options.TitleOverride!
            : (!string.IsNullOrWhiteSpace(coreTitle) ? coreTitle! : "Workbook");

        List<string> sharedStrings = LoadSharedStrings(pkg);
        StyleMap styles = LoadStyles(pkg);
        Dictionary<string, HtmlRelEntry> wbRels = HtmlExportShared.GetRelationships(pkg, "xl/workbook.xml");

        var sheets = new List<(string Name, string PartPath)>();
        foreach (XElement sh in wbRoot.Descendants(S + "sheet"))
        {
            string name = (string?)sh.Attribute("name") ?? $"Sheet{(sheets.Count + 1).ToString(CultureInfo.InvariantCulture)}";
            string? rid = (string?)sh.Attribute(R + "id");
            if (!string.IsNullOrEmpty(rid) && wbRels.TryGetValue(rid, out HtmlRelEntry rel))
            {
                sheets.Add((name, rel.Target));
            }
        }

        var sb = new StringBuilder(8192);
        sb.Append(HtmlExportShared.BuildDocumentHead(title, author, subject, options));
        sb.AppendLine("<body>");
        sb.AppendLine("<main class=\"morion-shell\">");

        sb.AppendLine("<div class=\"wb-tabs\" role=\"tablist\">");
        for (int i = 0; i < sheets.Count; i++)
        {
            string? tabHex = ExtractSheetTabColor(pkg, sheets[i].PartPath);
            string badgeStyle = string.IsNullOrEmpty(tabHex)
                ? string.Empty
                : $" style=\"border-bottom:3px solid {HtmlExportShared.NormalizeCssHex(tabHex)};\"";
            string selected = i == 0 ? "true" : "false";
            sb.AppendLine(CultureInfo.InvariantCulture, $"<button type=\"button\" class=\"wb-tab\" role=\"tab\" aria-selected=\"{selected}\" data-sheet-tab=\"sheet-panel-{i.ToString(CultureInfo.InvariantCulture)}\"{badgeStyle}>{HtmlExportShared.Encode(sheets[i].Name)}</button>");
        }
        sb.AppendLine("</div>");

        for (int i = 0; i < sheets.Count; i++)
        {
            RenderSheetPanel(sb, pkg, sheets[i].Name, sheets[i].PartPath, i, sharedStrings, styles, options);
        }

        sb.AppendLine("<script>");
        sb.AppendLine("(function(){var tabs=document.querySelectorAll('[data-sheet-tab]');tabs.forEach(function(btn){btn.addEventListener('click',function(){var target=btn.getAttribute('data-sheet-tab');tabs.forEach(function(b){b.setAttribute('aria-selected',b===btn?'true':'false');var p=document.getElementById(b.getAttribute('data-sheet-tab'));if(p){p.hidden=(b!==btn);}});});});})();");
        sb.AppendLine("</script>");
        sb.AppendLine("</main>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    private static void RenderSheetPanel(
        StringBuilder sb,
        TemplatePackage pkg,
        string sheetName,
        string sheetPart,
        int index,
        List<string> sharedStrings,
        StyleMap styles,
        OoxmlHtmlExportOptions options)
    {
        string hiddenAttr = index == 0 ? string.Empty : " hidden";
        sb.AppendLine(CultureInfo.InvariantCulture, $"<section class=\"wb-panel\" id=\"sheet-panel-{index.ToString(CultureInfo.InvariantCulture)}\" role=\"tabpanel\"{hiddenAttr}>");

        if (!pkg.XmlParts.TryGetValue(sheetPart, out XDocument? wsDoc) || wsDoc.Root is null)
        {
            sb.AppendLine("</section>");
            return;
        }

        XElement wsRoot = wsDoc.Root;
        Dictionary<string, HtmlRelEntry> sheetRels = HtmlExportShared.GetRelationships(pkg, sheetPart);

        string? wmText = ParseHeaderWatermarkText((string?)wsRoot.Element(S + "headerFooter")?.Element(S + "oddHeader")?.Value);
        if (!string.IsNullOrWhiteSpace(wmText))
        {
            sb.AppendLine(HtmlExportShared.RenderWatermarkOverlay(wmText, null, 0.14, -25.0, DocumentFluentPalette.TextMuted));
        }

        string? picRid = (string?)wsRoot.Element(S + "picture")?.Attribute(R + "id");
        if (options.EmbedImagesAsBase64 && !string.IsNullOrEmpty(picRid) && sheetRels.TryGetValue(picRid, out HtmlRelEntry picRel))
        {
            string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, picRel.Target);
            if (!string.IsNullOrEmpty(dataUri))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"<div style=\"margin-bottom:8px;font-size:0.82rem;color:var(--text-secondary);\">Background Image: <img src=\"{dataUri}\" alt=\"Sheet Background\" style=\"height:24px;vertical-align:middle;border-radius:3px;\"/></div>");
            }
        }

        RenderWorksheetTable(sb, wsRoot, sheetName, sheetRels, sharedStrings, styles);
        RenderSheetDrawings(sb, pkg, wsRoot, sheetRels, options);
        sb.AppendLine("</section>");
    }

    private static void RenderWorksheetTable(
        StringBuilder sb,
        XElement wsRoot,
        string sheetName,
        Dictionary<string, HtmlRelEntry> sheetRels,
        List<string> sharedStrings,
        StyleMap styles)
    {
        var cells = new Dictionary<(int Row, int Col), XElement>();
        var numericValues = new Dictionary<(int Row, int Col), double>();
        var displayTexts = new Dictionary<(int Row, int Col), string>();
        var rowSpecs = new Dictionary<int, RowSpec>();
        int maxR = 0;
        int maxC = 0;

        foreach (XElement rowEl in wsRoot.Element(S + "sheetData")?.Elements(S + "row") ?? Enumerable.Empty<XElement>())
        {
            if (int.TryParse((string?)rowEl.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rowIdx) && rowIdx > 0)
            {
                double? ht = double.TryParse((string?)rowEl.Attribute("ht"), NumberStyles.Float, CultureInfo.InvariantCulture, out double htVal) && htVal > 0
                    ? htVal
                    : null;
                bool hidden = string.Equals((string?)rowEl.Attribute("hidden"), "1", StringComparison.Ordinal);
                if (ht.HasValue || hidden)
                {
                    rowSpecs[rowIdx] = new RowSpec(ht, hidden);
                }
            }

            foreach (XElement cEl in rowEl.Elements(S + "c"))
            {
                string? rRef = (string?)cEl.Attribute("r");
                if (string.IsNullOrEmpty(rRef)) continue;
                (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(rRef);
                cells[(r, c)] = cEl;
                if (r > maxR) maxR = r;
                if (c > maxC) maxC = c;

                string? t = (string?)cEl.Attribute("t");
                string? v = cEl.Element(S + "v")?.Value;
                if (t is null or "n" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                {
                    numericValues[(r, c)] = num;
                }

                (string disp, _) = FormatCellDisplay(cEl, sharedStrings, styles);
                displayTexts[(r, c)] = disp;
            }
        }

        Dictionary<int, ColumnSpec> colSpecs = ParseColumnSpecs(wsRoot);

        const int maxHtmlCells = 250_000;
        const int maxHtmlRows = 50_000;
        const int maxHtmlCols = 512;

        if (maxC > maxHtmlCols) maxC = maxHtmlCols;
        if (maxR > maxHtmlRows) maxR = maxHtmlRows;
        if (maxR > 0 && maxC > 0 && (long)maxR * maxC > maxHtmlCells)
        {
            maxR = Math.Max(1, maxHtmlCells / maxC);
        }

        int populatedMaxR = maxR;
        int populatedMaxC = maxC;

        var mergeOrigins = new Dictionary<(int Row, int Col), (int RowSpan, int ColSpan)>();
        var mergeCovered = new HashSet<(int Row, int Col)>();
        foreach (XElement mc in wsRoot.Element(S + "mergeCells")?.Elements(S + "mergeCell") ?? Enumerable.Empty<XElement>())
        {
            string? mRef = (string?)mc.Attribute("ref");
            if (string.IsNullOrEmpty(mRef)) continue;
            (int r1, int c1, int r2, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(mRef);
            if (r1 <= 0 || c1 <= 0) continue;

            // Clamp unbounded merges (e.g. A1:XFD1048576) to populated table bounds plus safe cap.
            int capR = populatedMaxR > 0 ? Math.Min(maxHtmlRows, Math.Max(populatedMaxR, r1 + 64)) : Math.Min(maxHtmlRows, r1 + 64);
            int capC = populatedMaxC > 0 ? Math.Min(maxHtmlCols, Math.Max(populatedMaxC, c1 + 32)) : Math.Min(maxHtmlCols, c1 + 32);
            if (r1 > capR || c1 > capC) continue;
            int cr2 = Math.Min(r2, capR);
            int cc2 = Math.Min(c2, capC);
            if ((long)(cr2 - r1 + 1) * (cc2 - c1 + 1) > maxHtmlCells) continue;

            if (cr2 > maxR) maxR = cr2;
            if (cc2 > maxC) maxC = cc2;
            mergeOrigins[(r1, c1)] = (cr2 - r1 + 1, cc2 - c1 + 1);
            for (int r = r1; r <= cr2; r++)
            {
                for (int c = c1; c <= cc2; c++)
                {
                    if (r != r1 || c != c1) mergeCovered.Add((r, c));
                }
            }
        }

        if (maxR > 0 && maxC > 0 && (long)maxR * maxC > maxHtmlCells)
        {
            maxR = Math.Max(1, maxHtmlCells / maxC);
            if (mergeOrigins.Count > 0)
            {
                foreach (var key in mergeOrigins.Keys.ToList())
                {
                    if (key.Row > maxR)
                    {
                        mergeOrigins.Remove(key);
                    }
                    else
                    {
                        var curSpan = mergeOrigins[key];
                        int clampedRowSpan = Math.Min(curSpan.RowSpan, maxR - key.Row + 1);
                        mergeOrigins[key] = (clampedRowSpan, curSpan.ColSpan);
                    }
                }
            }
        }

        var hyperlinks = new Dictionary<(int Row, int Col), (string? Url, string? Tooltip)>();
        foreach (XElement hl in wsRoot.Element(S + "hyperlinks")?.Elements(S + "hyperlink") ?? Enumerable.Empty<XElement>())
        {
            string? cRef = (string?)hl.Attribute("ref");
            if (string.IsNullOrWhiteSpace(cRef) || !A1Range.TryParse(cRef.AsSpan().Trim(), out A1Range hlRange)) continue;
            string? rid = (string?)hl.Attribute(R + "id");
            string? location = (string?)hl.Attribute("location");
            string? url = !string.IsNullOrEmpty(rid) && sheetRels.TryGetValue(rid, out HtmlRelEntry rel)
                ? HtmlExportShared.SanitizeLinkUrl(rel.Target)
                : (!string.IsNullOrEmpty(location) ? "#" : null);
            string? tooltip = (string?)hl.Attribute("tooltip");
            int r1 = Math.Max(1, hlRange.Start.Row);
            int c1 = Math.Max(1, hlRange.Start.Column);
            int r2 = Math.Min(hlRange.End.Row, maxR);
            int c2 = Math.Min(hlRange.End.Column, maxC);
            for (int r = r1; r <= r2; r++)
            {
                for (int c = c1; c <= c2; c++)
                {
                    hyperlinks[(r, c)] = (url, tooltip);
                }
            }
        }

        Dictionary<(int Row, int Col), CfCellEffect> cfEffects = EvaluateConditionalFormatting(wsRoot, numericValues, displayTexts, styles, maxR, maxC);

        if (maxR == 0 || maxC == 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"<p><em>{HtmlExportShared.Encode(sheetName)} (empty)</em></p>");
            return;
        }

        bool sheetRtl = wsRoot.Element(S + "sheetViews")?.Elements(S + "sheetView")
            .Any(sv => (string?)sv.Attribute("rightToLeft") is "1" or "true") == true;
        sb.AppendLine(sheetRtl ? "<table dir=\"rtl\">" : "<table>");
        AppendWorksheetColGroup(sb, maxC, colSpecs);
        for (int r = 1; r <= maxR; r++)
        {
            if (rowSpecs.TryGetValue(r, out RowSpec rSpec))
            {
                var trStyle = new StringBuilder();
                if (rSpec.HeightPt.HasValue) trStyle.Append(CultureInfo.InvariantCulture, $"height:{rSpec.HeightPt.Value:0.#}pt;");
                if (rSpec.Hidden) trStyle.Append("display:none;");
                sb.Append(trStyle.Length > 0 ? $"<tr style=\"{trStyle}\">" : "<tr>");
            }
            else
            {
                sb.Append("<tr>");
            }

            for (int c = 1; c <= maxC; c++)
            {
                if (mergeCovered.Contains((r, c))) continue;
                cells.TryGetValue((r, c), out XElement? cEl);

                (string displayText, bool isNumeric) = FormatCellDisplay(cEl, sharedStrings, styles);
                var cellCss = new StringBuilder();
                ApplyCellStyle(cEl, styles, isNumeric, cellCss);
                if (colSpecs.TryGetValue(c, out ColumnSpec cSpec) && cSpec.Hidden)
                {
                    cellCss.Append("display:none;");
                }

                if (cfEffects.TryGetValue((r, c), out CfCellEffect? cf))
                {
                    if (!string.IsNullOrEmpty(cf.BgHex)) cellCss.Append(CultureInfo.InvariantCulture, $"background-color:{HtmlExportShared.NormalizeCssHex(cf.BgHex)};");
                    if (!string.IsNullOrEmpty(cf.FgHex)) cellCss.Append(CultureInfo.InvariantCulture, $"color:{HtmlExportShared.NormalizeCssHex(cf.FgHex)};");
                    if (cf.Bold) cellCss.Append("font-weight:700;");
                }

                sb.Append("<td");
                if (isNumeric) sb.Append(" class=\"wb-num\"");
                if (mergeOrigins.TryGetValue((r, c), out var span))
                {
                    if (span.ColSpan > 1) sb.Append(CultureInfo.InvariantCulture, $" colspan=\"{span.ColSpan.ToString(CultureInfo.InvariantCulture)}\"");
                    if (span.RowSpan > 1) sb.Append(CultureInfo.InvariantCulture, $" rowspan=\"{span.RowSpan.ToString(CultureInfo.InvariantCulture)}\"");
                }
                if (cf?.DataBarPct is not null)
                {
                    cellCss.Append("position:relative;");
                }
                if (cellCss.Length > 0) sb.Append(CultureInfo.InvariantCulture, $" style=\"{cellCss}\"");
                sb.Append('>');

                if (cf?.DataBarPct is not null)
                {
                    string barColor = HtmlExportShared.NormalizeCssHex(cf.DataBarHex, DocumentFluentPalette.BrandPrimary);
                    sb.Append(CultureInfo.InvariantCulture, $"<span class=\"wb-databar-fill\" style=\"width:{cf.DataBarPct.Value:0.#}%;background:{barColor};border-right:1px solid {barColor};\"></span>");
                }

                string encodedText = HtmlExportShared.Encode(displayText);
                string cellContent;
                if (hyperlinks.TryGetValue((r, c), out var hl) && hl.Url is not null)
                {
                    string targetAttr = hl.Url.StartsWith('#') ? string.Empty : " target=\"_blank\" rel=\"noopener noreferrer\"";
                    string titleAttr = string.IsNullOrEmpty(hl.Tooltip) ? string.Empty : $" title=\"{HtmlExportShared.Encode(hl.Tooltip)}\"";
                    cellContent = $"<a href=\"{HtmlExportShared.Encode(hl.Url)}\"{targetAttr}{titleAttr}>{encodedText}</a>";
                }
                else
                {
                    cellContent = encodedText;
                }

                if (cf?.DataBarPct is not null)
                {
                    sb.Append("<span style=\"position:relative;z-index:1;\">").Append(cellContent).Append("</span>");
                }
                else
                {
                    sb.Append(cellContent);
                }

                sb.Append("</td>");
            }
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");
    }

    private static Dictionary<int, ColumnSpec> ParseColumnSpecs(XElement wsRoot)
    {
        var specs = new Dictionary<int, ColumnSpec>();
        foreach (XElement col in wsRoot.Element(S + "cols")?.Elements(S + "col") ?? Enumerable.Empty<XElement>())
        {
            if (!int.TryParse((string?)col.Attribute("min"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minCol) ||
                !int.TryParse((string?)col.Attribute("max"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxCol) ||
                minCol < 1 || maxCol < minCol)
            {
                continue;
            }

            double? width = double.TryParse((string?)col.Attribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wVal) && wVal > 0
                ? wVal
                : null;
            bool hidden = string.Equals((string?)col.Attribute("hidden"), "1", StringComparison.Ordinal);
            int clampedMax = Math.Min(maxCol, minCol + 512);
            for (int c = minCol; c <= clampedMax; c++)
            {
                specs[c] = new ColumnSpec(width, hidden);
            }
        }

        return specs;
    }

    private static void AppendWorksheetColGroup(StringBuilder sb, int maxC, Dictionary<int, ColumnSpec> colSpecs)
    {
        if (colSpecs.Count == 0)
        {
            return;
        }

        sb.Append("<colgroup>");
        for (int c = 1; c <= maxC; c++)
        {
            if (colSpecs.TryGetValue(c, out ColumnSpec spec))
            {
                if (spec.Hidden)
                {
                    sb.Append("<col style=\"display:none;\" />");
                }
                else if (spec.WidthChars.HasValue)
                {
                    int px = (int)Math.Clamp(Math.Round(spec.WidthChars.Value * 7.5 + 12.0), 36.0, 520.0);
                    sb.Append(CultureInfo.InvariantCulture, $"<col style=\"width:{px.ToString(CultureInfo.InvariantCulture)}px;\" />");
                }
                else
                {
                    sb.Append("<col />");
                }
            }
            else
            {
                sb.Append("<col />");
            }
        }
        sb.AppendLine("</colgroup>");
    }

    private static void RenderSheetDrawings(
        StringBuilder sb,
        TemplatePackage pkg,
        XElement wsRoot,
        Dictionary<string, HtmlRelEntry> sheetRels,
        OoxmlHtmlExportOptions options)
    {
        string? drawingRid = (string?)wsRoot.Element(S + "drawing")?.Attribute(R + "id");
        if (string.IsNullOrEmpty(drawingRid) || !sheetRels.TryGetValue(drawingRid, out HtmlRelEntry drawingRel) ||
            !pkg.XmlParts.TryGetValue(drawingRel.Target, out XDocument? drawingDoc) || drawingDoc.Root is null)
        {
            return;
        }

        Dictionary<string, HtmlRelEntry> drawingRels = HtmlExportShared.GetRelationships(pkg, drawingRel.Target);
        var chartsHtml = new List<string>();
        var imagesHtml = new List<string>();

        if (options.IncludeChartsAsSvg)
        {
            foreach (XElement ch in drawingDoc.Root.Descendants(C + "chart"))
            {
                string? cRid = (string?)ch.Attribute(R + "id");
                if (!string.IsNullOrEmpty(cRid) && drawingRels.TryGetValue(cRid, out HtmlRelEntry cRel) &&
                    pkg.XmlParts.TryGetValue(cRel.Target, out XDocument? chartDoc))
                {
                    chartsHtml.Add($"<figure class=\"doc-chart\">{OoxmlChartSvgRenderer.RenderChartSvg(chartDoc)}</figure>");
                }
            }
        }

        if (options.EmbedImagesAsBase64)
        {
            foreach (XElement pic in drawingDoc.Root.Descendants(Xdr + "pic"))
            {
                XElement? blip = pic.Descendants(A + "blip").FirstOrDefault();
                string? svgRid = (string?)blip?.Descendants().FirstOrDefault(e => e.Name.LocalName == "svgBlip")?.Attribute(R + "embed");
                string? iRid = !string.IsNullOrEmpty(svgRid) && drawingRels.ContainsKey(svgRid)
                    ? svgRid
                    : (string?)blip?.Attribute(R + "embed");
                if (!string.IsNullOrEmpty(iRid) && drawingRels.TryGetValue(iRid, out HtmlRelEntry iRel))
                {
                    string? dataUri = HtmlExportShared.BuildImageDataUri(pkg, iRel.Target);
                    if (!string.IsNullOrEmpty(dataUri))
                    {
                        imagesHtml.Add($"<figure class=\"doc-image\"><img src=\"{dataUri}\" alt=\"Sheet image\" /></figure>");
                    }
                }
            }
        }

        if (imagesHtml.Count > 0)
        {
            sb.AppendLine("<div class=\"wb-media\">").Append(string.Concat(imagesHtml)).AppendLine("</div>");
        }
        if (chartsHtml.Count > 0)
        {
            sb.AppendLine("<div class=\"wb-charts\">").Append(string.Concat(chartsHtml)).AppendLine("</div>");
        }
    }

    private static Dictionary<(int Row, int Col), CfCellEffect> EvaluateConditionalFormatting(
        XElement wsRoot,
        Dictionary<(int Row, int Col), double> numericValues,
        Dictionary<(int Row, int Col), string> displayTexts,
        StyleMap styles,
        int maxRowBound,
        int maxColBound)
    {
        var result = new Dictionary<(int Row, int Col), CfCellEffect>();
        if (maxRowBound <= 0 || maxColBound <= 0) return result;

        const int maxCfCells = 250_000;
        foreach (XElement cf in wsRoot.Elements(S + "conditionalFormatting"))
        {
            string? sqref = (string?)cf.Attribute("sqref");
            if (string.IsNullOrEmpty(sqref)) continue;

            var rangeCoords = new List<(int R, int C)>();
            var rangeNums = new List<((int R, int C) Pos, double Val)>();
            foreach (string rangeToken in sqref.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!A1Range.TryParse(rangeToken.AsSpan(), out A1Range cfRange)) continue;
                int r1 = cfRange.Start.Row;
                int c1 = cfRange.Start.Column;
                int r2 = cfRange.End.Row;
                int c2 = cfRange.End.Column;
                if (r1 > maxRowBound || c1 > maxColBound) continue;
                int cr1 = Math.Max(1, r1);
                int cc1 = Math.Max(1, c1);
                int cr2 = Math.Min(r2, maxRowBound);
                int cc2 = Math.Min(c2, maxColBound);
                for (int r = cr1; r <= cr2 && rangeCoords.Count < maxCfCells; r++)
                {
                    for (int c = cc1; c <= cc2 && rangeCoords.Count < maxCfCells; c++)
                    {
                        rangeCoords.Add((r, c));
                        if (numericValues.TryGetValue((r, c), out double v)) rangeNums.Add(((r, c), v));
                    }
                }
            }

            if (rangeCoords.Count == 0) continue;
            double minV = rangeNums.Count > 0 ? rangeNums.Min(x => x.Val) : 0.0;
            double maxV = rangeNums.Count > 0 ? rangeNums.Max(x => x.Val) : 0.0;
            double span = Math.Max(1e-9, maxV - minV);
            double avgV = rangeNums.Count > 0 ? rangeNums.Average(x => x.Val) : 0.0;

            foreach (XElement rule in cf.Elements(S + "cfRule"))
            {
                string? type = (string?)rule.Attribute("type");
                if (type == "dataBar" && rangeNums.Count > 0)
                {
                    string? barColor = (string?)rule.Element(S + "dataBar")?.Element(S + "color")?.Attribute("rgb");
                    double baseMin = minV >= 0.0 && maxV > 0.0 && Math.Abs(maxV - minV) < 1e-9 ? 0.0 : minV;
                    double barSpan = Math.Max(1e-9, maxV - baseMin);
                    foreach (var (pos, val) in rangeNums)
                    {
                        double pct = Math.Clamp((val - baseMin) / barSpan * 100.0, 5.0, 100.0);
                        MergeCfEffect(result, pos, new CfCellEffect(null, null, false, pct, barColor));
                    }
                }
                else if (type == "colorScale" && rangeNums.Count > 0)
                {
                    var colors = rule.Element(S + "colorScale")?.Elements(S + "color")
                        .Select(e => (string?)e.Attribute("rgb")).Where(x => !string.IsNullOrEmpty(x)).Cast<string>().ToList();
                    if (colors is { Count: >= 2 })
                    {
                        foreach (var (pos, val) in rangeNums)
                        {
                            double t = Math.Clamp((val - minV) / span, 0.0, 1.0);
                            string col = InterpolateColorScaleHex(colors, t);
                            MergeCfEffect(result, pos, new CfCellEffect(col, null, false, null, null));
                        }
                    }
                }
                else if (int.TryParse((string?)rule.Attribute("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dxfId) &&
                         dxfId >= 0 && dxfId < styles.Dxfs.Count)
                {
                    var dxf = styles.Dxfs[dxfId];
                    if (type == "cellIs" && rangeNums.Count > 0)
                    {
                        string? op = (string?)rule.Attribute("operator");
                        var formulas = rule.Elements(S + "formula").Select(f => f.Value).ToList();
                        if (formulas.Count >= 1 && double.TryParse(formulas[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double f1))
                        {
                            foreach (var (pos, val) in rangeNums)
                            {
                                bool match = op switch
                                {
                                    "greaterThan" => val > f1,
                                    "lessThan" => val < f1,
                                    "greaterThanOrEqual" => val >= f1,
                                    "lessThanOrEqual" => val <= f1,
                                    "equal" => Math.Abs(val - f1) < 1e-9,
                                    "notEqual" => Math.Abs(val - f1) >= 1e-9,
                                    "between" when formulas.Count >= 2 && double.TryParse(formulas[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double f2)
                                        => val >= Math.Min(f1, f2) && val <= Math.Max(f1, f2),
                                    "notBetween" when formulas.Count >= 2 && double.TryParse(formulas[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double f2)
                                        => val < Math.Min(f1, f2) || val > Math.Max(f1, f2),
                                    _ => false
                                };
                                if (match)
                                {
                                    MergeCfEffect(result, pos, new CfCellEffect(dxf.FillHex, dxf.FontHex, dxf.Bold, null, null));
                                }
                            }
                        }
                    }
                    else if (type is "containsText" or "notContainsText" or "beginsWith" or "endsWith")
                    {
                        string? needle = (string?)rule.Attribute("text");
                        if (!string.IsNullOrEmpty(needle))
                        {
                            foreach ((int R, int C) pos in rangeCoords)
                            {
                                string cellText = displayTexts.GetValueOrDefault(pos, string.Empty);
                                bool match = type switch
                                {
                                    "containsText" => cellText.Contains(needle, StringComparison.OrdinalIgnoreCase),
                                    "notContainsText" => !cellText.Contains(needle, StringComparison.OrdinalIgnoreCase),
                                    "beginsWith" => cellText.StartsWith(needle, StringComparison.OrdinalIgnoreCase),
                                    "endsWith" => cellText.EndsWith(needle, StringComparison.OrdinalIgnoreCase),
                                    _ => false
                                };
                                if (match)
                                {
                                    MergeCfEffect(result, pos, new CfCellEffect(dxf.FillHex, dxf.FontHex, dxf.Bold, null, null));
                                }
                            }
                        }
                    }
                    else if (type == "aboveAverage" && rangeNums.Count > 0)
                    {
                        bool above = !string.Equals((string?)rule.Attribute("aboveAverage"), "0", StringComparison.Ordinal);
                        bool equalAvg = string.Equals((string?)rule.Attribute("equalAverage"), "1", StringComparison.Ordinal);
                        foreach (var (pos, val) in rangeNums)
                        {
                            bool match = above
                                ? (equalAvg ? val >= avgV : val > avgV)
                                : (equalAvg ? val <= avgV : val < avgV);
                            if (match)
                            {
                                MergeCfEffect(result, pos, new CfCellEffect(dxf.FillHex, dxf.FontHex, dxf.Bold, null, null));
                            }
                        }
                    }
                    else if (type == "top10" && rangeNums.Count > 0)
                    {
                        int rank = int.TryParse((string?)rule.Attribute("rank"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rVal) && rVal > 0 ? rVal : 10;
                        bool bottom = string.Equals((string?)rule.Attribute("bottom"), "1", StringComparison.Ordinal);
                        List<double> sorted = rangeNums.Select(x => x.Val).OrderBy(v => v).ToList();
                        int takeCount = Math.Clamp(rank, 1, sorted.Count);
                        double threshold = bottom ? sorted[takeCount - 1] : sorted[sorted.Count - takeCount];
                        foreach (var (pos, val) in rangeNums)
                        {
                            if (bottom ? val <= threshold : val >= threshold)
                            {
                                MergeCfEffect(result, pos, new CfCellEffect(dxf.FillHex, dxf.FontHex, dxf.Bold, null, null));
                            }
                        }
                    }
                }
            }
        }
        return result;
    }

    private static void MergeCfEffect(
        Dictionary<(int Row, int Col), CfCellEffect> map,
        (int Row, int Col) pos,
        CfCellEffect incoming)
    {
        if (map.TryGetValue(pos, out CfCellEffect? existing))
        {
            map[pos] = new CfCellEffect(
                incoming.BgHex ?? existing.BgHex,
                incoming.FgHex ?? existing.FgHex,
                existing.Bold || incoming.Bold,
                incoming.DataBarPct ?? existing.DataBarPct,
                incoming.DataBarHex ?? existing.DataBarHex);
        }
        else
        {
            map[pos] = incoming;
        }
    }

    private static string InterpolateColorScaleHex(List<string> colors, double t)
    {
        if (colors.Count == 2)
        {
            return LerpRgbHex(colors[0], colors[1], t);
        }

        if (t <= 0.5)
        {
            return LerpRgbHex(colors[0], colors[1], t * 2.0);
        }

        return LerpRgbHex(colors[1], colors[^1], (t - 0.5) * 2.0);
    }

    private static string LerpRgbHex(string hexA, string hexB, double t)
    {
        string a = DocumentColor.NormalizeHex(hexA, "FFFFFF");
        string b = DocumentColor.NormalizeHex(hexB, "FFFFFF");
        double clamped = Math.Clamp(t, 0.0, 1.0);

        byte ar = byte.Parse(a.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte ag = byte.Parse(a.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte ab = byte.Parse(a.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte br = byte.Parse(b.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte bg = byte.Parse(b.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte bb = byte.Parse(b.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        byte rr = (byte)Math.Clamp((int)Math.Round(ar + (br - ar) * clamped), 0, 255);
        byte rg = (byte)Math.Clamp((int)Math.Round(ag + (bg - ag) * clamped), 0, 255);
        byte rb = (byte)Math.Clamp((int)Math.Round(ab + (bb - ab) * clamped), 0, 255);
        return string.Create(6, (rr, rg, rb), static (span, rgb) =>
        {
            rgb.rr.TryFormat(span[..2], out _, "X2", CultureInfo.InvariantCulture);
            rgb.rg.TryFormat(span.Slice(2, 2), out _, "X2", CultureInfo.InvariantCulture);
            rgb.rb.TryFormat(span.Slice(4, 2), out _, "X2", CultureInfo.InvariantCulture);
        });
    }

    private static (string Text, bool IsNumeric) FormatCellDisplay(XElement? cEl, List<string> sharedStrings, StyleMap styles)
    {
        if (cEl is null) return (string.Empty, false);
        string? t = (string?)cEl.Attribute("t");
        string? v = cEl.Element(S + "v")?.Value;

        if (t == "s")
        {
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx < sharedStrings.Count)
            {
                return (sharedStrings[idx], false);
            }
            return (string.Empty, false);
        }
        if (t == "inlineStr")
        {
            return (ExtractPlainTextSkippingPhonetic(cEl), false);
        }
        if (t == "b")
        {
            return (v == "1" ? "TRUE" : "FALSE", false);
        }
        if (t == "str" || t == "e")
        {
            if (v is not null) return (v, false);
            if (cEl.Element(S + "f") is { } strF) return ("=" + strF.Value, false);
            return (string.Empty, false);
        }
        if (cEl.Element(S + "f") is { } fEl && string.IsNullOrEmpty(v))
        {
            return ("=" + fEl.Value, false);
        }
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
        {
            string? fmtCode = ResolveCellNumFmt(cEl, styles);
            if (!string.IsNullOrEmpty(fmtCode))
            {
                if (fmtCode.Contains('%', StringComparison.Ordinal))
                {
                    return ((num * 100.0).ToString("0.##", CultureInfo.InvariantCulture) + "%", true);
                }
                if (fmtCode.Contains('$', StringComparison.Ordinal))
                {
                    return ("$" + num.ToString("#,##0.00", CultureInfo.InvariantCulture), true);
                }
                if (fmtCode.Contains("#,##0.00", StringComparison.Ordinal))
                {
                    return (num.ToString("#,##0.00", CultureInfo.InvariantCulture), true);
                }
            }
            return (num.ToString("G15", CultureInfo.InvariantCulture), true);
        }

        return (v ?? string.Empty, false);
    }

    private static string? ResolveCellNumFmt(XElement cEl, StyleMap styles)
    {
        if (!int.TryParse((string?)cEl.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sIdx) ||
            sIdx < 0 || sIdx >= styles.Xfs.Count) return null;
        int numFmtId = styles.Xfs[sIdx].NumFmtId;
        if (styles.NumFmts.TryGetValue(numFmtId, out string? code)) return code;
        return numFmtId switch { 1 => "0", 2 => "0.00", 3 => "#,##0", 4 => "#,##0.00", 9 => "0%", 10 => "0.00%", _ => null };
    }

    private static void ApplyCellStyle(XElement? cEl, StyleMap styles, bool isNumeric, StringBuilder css)
    {
        if (cEl is null) return;
        if (!int.TryParse((string?)cEl.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sIdx) ||
            sIdx < 0 || sIdx >= styles.Xfs.Count) return;

        var xf = styles.Xfs[sIdx];
        if (styles.Fonts.TryGetValue(xf.FontId, out var font))
        {
            if (font.Bold) css.Append("font-weight:700;");
            if (font.Italic) css.Append("font-style:italic;");
            if (!string.IsNullOrEmpty(font.ColorHex)) css.Append(CultureInfo.InvariantCulture, $"color:{HtmlExportShared.NormalizeCssHex(font.ColorHex)};");
        }
        if (styles.Fills.TryGetValue(xf.FillId, out string? fillHex) && !string.IsNullOrEmpty(fillHex))
        {
            css.Append(CultureInfo.InvariantCulture, $"background-color:{HtmlExportShared.NormalizeCssHex(fillHex)};");
        }
        if (!string.IsNullOrEmpty(xf.HAlign))
        {
            string? safeHAlign = xf.HAlign.ToLowerInvariant() switch
            {
                "left" => "left",
                "center" => "center",
                "right" => "right",
                "justify" => "justify",
                "start" => "start",
                "end" => "end",
                _ => null
            };
            if (safeHAlign is not null)
            {
                css.Append(CultureInfo.InvariantCulture, $"text-align:{safeHAlign};");
            }
            else if (isNumeric)
            {
                css.Append("text-align:right;");
            }
        }
        else if (isNumeric)
        {
            css.Append("text-align:right;");
        }
        if (!string.IsNullOrEmpty(xf.VAlign))
        {
            string? safeVAlign = xf.VAlign.ToLowerInvariant() switch
            {
                "top" => "top",
                "center" or "middle" => "middle",
                "bottom" => "bottom",
                "baseline" => "baseline",
                _ => null
            };
            if (safeVAlign is not null)
            {
                css.Append(CultureInfo.InvariantCulture, $"vertical-align:{safeVAlign};");
            }
        }
        if (xf.WrapText)
        {
            css.Append("white-space:pre-wrap;");
        }
    }

    private static string? ExtractSheetTabColor(TemplatePackage pkg, string sheetPart) =>
        pkg.XmlParts.TryGetValue(sheetPart, out XDocument? doc)
            ? (string?)doc.Root?.Element(S + "sheetPr")?.Element(S + "tabColor")?.Attribute("rgb")
            : null;

    private static string? ParseHeaderWatermarkText(string? oddHeader)
    {
        if (string.IsNullOrWhiteSpace(oddHeader) || !oddHeader.StartsWith("&C&\"", StringComparison.Ordinal))
        {
            return null;
        }

        int closeQuote = oddHeader.IndexOf('"', 4);
        if (closeQuote < 0 || closeQuote + 2 >= oddHeader.Length || oddHeader[closeQuote + 1] != '&')
        {
            return null;
        }

        int pos = closeQuote + 2;
        int sizeStart = pos;
        while (pos < oddHeader.Length && char.IsAsciiDigit(oddHeader[pos])) pos++;
        if (pos == sizeStart || pos + 8 > oddHeader.Length || oddHeader[pos] != '&' || oddHeader[pos + 1] != 'K')
        {
            return null;
        }

        for (int k = 0; k < 6; k++)
        {
            if (!Uri.IsHexDigit(oddHeader[pos + 2 + k])) return null;
        }

        string text = oddHeader[(pos + 8)..].Replace("&&", "&", StringComparison.Ordinal).Trim();
        return text.Length > 0 ? text : null;
    }

    private static string ExtractPlainTextSkippingPhonetic(XElement container)
    {
        var sb = new StringBuilder();
        foreach (XElement tEl in container.Descendants(S + "t"))
        {
            if (tEl.Ancestors(S + "rPh").Any()) continue;
            sb.Append(tEl.Value);
        }
        return sb.ToString();
    }

    private static bool IsXmlToggleTrue(XElement? el)
    {
        if (el is null) return false;
        string? val = (string?)el.Attribute("val");
        return val is null || (!string.Equals(val, "0", StringComparison.Ordinal) &&
                               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> LoadSharedStrings(TemplatePackage pkg)
    {
        var list = new List<string>();
        if (!pkg.XmlParts.TryGetValue("xl/sharedStrings.xml", out XDocument? sst) || sst.Root is null) return list;
        foreach (XElement si in sst.Root.Elements(S + "si"))
        {
            list.Add(ExtractPlainTextSkippingPhonetic(si));
        }
        return list;
    }

    private static StyleMap LoadStyles(TemplatePackage pkg)
    {
        var fonts = new Dictionary<int, (bool, bool, string?)>();
        var fills = new Dictionary<int, string?>();
        var numFmts = new Dictionary<int, string>();
        var xfs = new List<(int, int, int, string?, string?, bool)>();
        var dxfs = new List<(string?, string?, bool)>();

        if (!pkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? doc) || doc.Root is null)
        {
            return new StyleMap(fonts, fills, numFmts, xfs, dxfs);
        }

        foreach (XElement nf in doc.Root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? Enumerable.Empty<XElement>())
        {
            if (int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                numFmts[id] = (string?)nf.Attribute("formatCode") ?? string.Empty;
            }
        }

        int fIdx = 0;
        foreach (XElement f in doc.Root.Element(S + "fonts")?.Elements(S + "font") ?? Enumerable.Empty<XElement>())
        {
            fonts[fIdx++] = (IsXmlToggleTrue(f.Element(S + "b")), IsXmlToggleTrue(f.Element(S + "i")), (string?)f.Element(S + "color")?.Attribute("rgb"));
        }

        int fillIdx = 0;
        foreach (XElement fl in doc.Root.Element(S + "fills")?.Elements(S + "fill") ?? Enumerable.Empty<XElement>())
        {
            XElement? pf = fl.Element(S + "patternFill");
            string? rgb = string.Equals((string?)pf?.Attribute("patternType"), "solid", StringComparison.OrdinalIgnoreCase)
                ? (string?)pf?.Element(S + "fgColor")?.Attribute("rgb") : null;
            fills[fillIdx++] = rgb;
        }

        foreach (XElement xf in doc.Root.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            int nfId = int.TryParse((string?)xf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
            int fnId = int.TryParse((string?)xf.Attribute("fontId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fi) ? fi : 0;
            int flId = int.TryParse((string?)xf.Attribute("fillId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fli) ? fli : 0;
            XElement? alignEl = xf.Element(S + "alignment");
            string? hAlign = (string?)alignEl?.Attribute("horizontal");
            string? vAlign = (string?)alignEl?.Attribute("vertical");
            bool wrapText = string.Equals((string?)alignEl?.Attribute("wrapText"), "1", StringComparison.Ordinal);
            xfs.Add((nfId, fnId, flId, hAlign, vAlign, wrapText));
        }

        foreach (XElement dxf in doc.Root.Element(S + "dxfs")?.Elements(S + "dxf") ?? Enumerable.Empty<XElement>())
        {
            XElement? pf = dxf.Element(S + "fill")?.Element(S + "patternFill");
            string? fillHex = (string?)pf?.Element(S + "fgColor")?.Attribute("rgb")
                ?? (string?)pf?.Element(S + "bgColor")?.Attribute("rgb");
            XElement? dFont = dxf.Element(S + "font");
            dxfs.Add((fillHex, (string?)dFont?.Element(S + "color")?.Attribute("rgb"), IsXmlToggleTrue(dFont?.Element(S + "b"))));
        }

        return new StyleMap(fonts, fills, numFmts, xfs, dxfs);
    }
}
