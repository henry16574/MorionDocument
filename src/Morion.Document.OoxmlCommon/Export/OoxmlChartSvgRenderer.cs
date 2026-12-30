using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Export;

/// <summary>
/// Renders DrawingML <c>c:chartSpace</c> XML documents into crisp inline SVG (<c>640x360</c>) graphics.
/// </summary>
public static class OoxmlChartSvgRenderer
{
    private static readonly string[] DefaultPalette =
    {
        DocumentFluentPalette.BrandPrimary,
        DocumentFluentPalette.BrandAccent,
        DocumentFluentPalette.SemanticSuccess,
        DocumentFluentPalette.SemanticWarning,
        DocumentFluentPalette.SemanticDanger,
        DocumentFluentPalette.BrandPrimaryDark,
        DocumentFluentPalette.TextSecondary
    };

    private sealed record ChartSeriesData(
        string Name,
        string ColorHex,
        List<double> Values,
        Dictionary<int, string> PointColors);

    /// <summary>Performs the render chart svg operation.</summary>
    public static string RenderChartSvg(XDocument chartSpaceDoc)
    {
        ArgumentNullException.ThrowIfNull(chartSpaceDoc);
        XElement? plotArea = chartSpaceDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "plotArea");
        if (plotArea is null)
        {
            return BuildEmptySvg("Chart");
        }

        string title = ExtractTitle(chartSpaceDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "chart")) ?? string.Empty;
        XElement? plotElem = plotArea.Elements().FirstOrDefault(e =>
            e.Name.LocalName is "barChart" or "lineChart" or "areaChart" or "pieChart" or "doughnutChart");

        if (plotElem is null)
        {
            return BuildEmptySvg(string.IsNullOrWhiteSpace(title) ? "Chart" : title);
        }

        string kind = plotElem.Name.LocalName;
        var categories = ExtractCategories(plotElem);
        var seriesList = ExtractSeries(plotElem);

        if (seriesList.Count == 0)
        {
            return BuildEmptySvg(string.IsNullOrWhiteSpace(title) ? "Chart" : title);
        }

        int maxPoints = seriesList.Max(s => s.Values.Count);
        if (maxPoints == 0)
        {
            return BuildEmptySvg(string.IsNullOrWhiteSpace(title) ? "Chart" : title);
        }

        while (categories.Count < maxPoints)
        {
            categories.Add((categories.Count + 1).ToString(CultureInfo.InvariantCulture));
        }

        var sb = new StringBuilder(4096);
        string aria = HtmlExportShared.Encode(string.IsNullOrWhiteSpace(title) ? "Chart" : title);
        sb.Append(CultureInfo.InvariantCulture, $"<svg viewBox=\"0 0 640 360\" xmlns=\"http://www.w3.org/2000/svg\" role=\"img\" aria-label=\"{aria}\">");
        sb.Append("<rect x=\"1\" y=\"1\" width=\"638\" height=\"358\" rx=\"8\" fill=\"#FFFFFF\" stroke=\"#E0E0E0\" stroke-width=\"1\"/>");

        if (!string.IsNullOrWhiteSpace(title))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"320\" y=\"28\" text-anchor=\"middle\" font-size=\"15\" font-weight=\"600\" fill=\"#242424\">{HtmlExportShared.Encode(title)}</text>");
        }

        if (kind is "pieChart" or "doughnutChart")
        {
            int holePct = 0;
            if (kind == "doughnutChart" &&
                int.TryParse((string?)plotElem.Elements().FirstOrDefault(e => e.Name.LocalName == "holeSize")?.Attribute("val"),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedHole))
            {
                holePct = Math.Clamp(parsedHole, 15, 85);
            }

            RenderRadial(sb, seriesList[0], categories, holePct, hasTitle: !string.IsNullOrWhiteSpace(title));
        }
        else
        {
            string barDir = (string?)plotElem.Elements().FirstOrDefault(e => e.Name.LocalName == "barDir")?.Attribute("val") ?? "col";
            string grouping = (string?)plotElem.Elements().FirstOrDefault(e => e.Name.LocalName == "grouping")?.Attribute("val") ?? "clustered";
            bool horizontal = kind == "barChart" && string.Equals(barDir, "bar", StringComparison.OrdinalIgnoreCase);
            bool percentStacked = kind == "barChart" && string.Equals(grouping, "percentStacked", StringComparison.OrdinalIgnoreCase);
            bool stacked = percentStacked || (kind == "barChart" && string.Equals(grouping, "stacked", StringComparison.OrdinalIgnoreCase));

            RenderCartesian(sb, kind, horizontal, stacked, percentStacked, categories, seriesList, !string.IsNullOrWhiteSpace(title));
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static void RenderCartesian(
        StringBuilder sb,
        string kind,
        bool horizontal,
        bool stacked,
        bool percentStacked,
        List<string> categories,
        List<ChartSeriesData> seriesList,
        bool hasTitle)
    {
        double plotX = horizontal ? 110 : 62;
        double plotY = hasTitle ? 48 : 28;
        double plotW = 616 - plotX;
        double plotH = (seriesList.Count > 1 ? 286 : 308) - plotY;

        int nCats = Math.Max(1, categories.Count);
        double[]? catAbsSums = null;
        double[]? catAbsScales = null;
        if (percentStacked)
        {
            catAbsSums = new double[nCats];
            catAbsScales = new double[nCats];
            for (int c = 0; c < nCats; c++)
            {
                double maxCatAbs = 0;
                foreach (ChartSeriesData s in seriesList)
                {
                    double raw = c < s.Values.Count ? s.Values[c] : 0;
                    if (double.IsFinite(raw))
                    {
                        double abs = Math.Abs(raw);
                        if (abs > maxCatAbs) maxCatAbs = abs;
                    }
                }

                double scale = maxCatAbs > 1e150 ? 1.0 / maxCatAbs : 1.0;
                double absSum = 0;
                foreach (ChartSeriesData s in seriesList)
                {
                    double raw = c < s.Values.Count ? s.Values[c] : 0;
                    if (double.IsFinite(raw))
                    {
                        absSum += Math.Abs(raw) * scale;
                    }
                }

                catAbsScales[c] = scale;
                catAbsSums[c] = absSum;
            }
        }

        double GetSeriesVal(ChartSeriesData s, int catIdx)
        {
            double raw = catIdx < s.Values.Count ? s.Values[catIdx] : 0;
            if (!double.IsFinite(raw)) return 0.0;
            if (!percentStacked) return raw;
            double denom = catAbsSums![catIdx];
            return denom > 1e-12 ? ((raw * catAbsScales![catIdx]) / denom) * 100.0 : 0.0;
        }

        static string GetBarFillColor(ChartSeriesData s, int catIdx) =>
            s.PointColors.TryGetValue(catIdx, out string? ptColor) && !string.IsNullOrEmpty(ptColor) ? ptColor : s.ColorHex;

        double maxAbs = 0;
        for (int c = 0; c < nCats; c++)
        {
            foreach (ChartSeriesData s in seriesList)
            {
                double abs = Math.Abs(GetSeriesVal(s, c));
                if (double.IsFinite(abs) && abs > maxAbs) maxAbs = abs;
            }
        }

        double coordScale = maxAbs > 1e150 ? 1.0 / maxAbs : 1.0;
        double maxVal = 0;
        double minVal = 0;
        if (stacked)
        {
            for (int c = 0; c < nCats; c++)
            {
                double sumPos = 0;
                double sumNeg = 0;
                foreach (ChartSeriesData s in seriesList)
                {
                    double v = GetSeriesVal(s, c) * coordScale;
                    if (v >= 0) sumPos += v; else sumNeg += v;
                }
                maxVal = Math.Max(maxVal, sumPos);
                minVal = Math.Min(minVal, sumNeg);
            }

            if (percentStacked && maxVal > 0 && maxVal < 100.0)
            {
                maxVal = 100.0;
            }
        }
        else
        {
            foreach (ChartSeriesData s in seriesList)
            {
                foreach (double raw in s.Values)
                {
                    if (!double.IsFinite(raw)) continue;
                    double v = raw * coordScale;
                    if (v > maxVal) maxVal = v;
                    if (v < minVal) minVal = v;
                }
            }
        }

        if (!double.IsFinite(maxVal - minVal) || Math.Abs(maxVal - minVal) < 1e-9)
        {
            maxVal = minVal + (coordScale == 1.0 ? 10.0 : 1.0);
        }

        double range = maxVal - minVal;
        int ticks = 4;

        if (horizontal)
        {
            for (int t = 0; t <= ticks; t++)
            {
                double sVal = minVal + range * t / ticks;
                double x = plotX + plotW * t / ticks;
                sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{x:0.#}\" y1=\"{plotY:0.#}\" x2=\"{x:0.#}\" y2=\"{plotY + plotH:0.#}\" stroke=\"#EDEDED\" stroke-width=\"1\"/>");
                string tickLabel = percentStacked ? string.Create(CultureInfo.InvariantCulture, $"{sVal:0.#}%") : FormatScaledAxisVal(sVal, coordScale, maxAbs);
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{x:0.#}\" y=\"{plotY + plotH + 16:0.#}\" text-anchor=\"middle\" font-size=\"10\" fill=\"#616161\">{tickLabel}</text>");
            }

            double rowH = plotH / nCats;
            double zeroX = plotX + ((0 - minVal) / range) * plotW;
            sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{zeroX:0.#}\" y1=\"{plotY:0.#}\" x2=\"{zeroX:0.#}\" y2=\"{plotY + plotH:0.#}\" stroke=\"#BDBDBD\" stroke-width=\"1\"/>");

            for (int c = 0; c < nCats; c++)
            {
                double cy = plotY + c * rowH;
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{plotX - 8:0.#}\" y=\"{cy + rowH / 2 + 4:0.#}\" text-anchor=\"end\" font-size=\"11\" fill=\"#424242\">{HtmlExportShared.Encode(Truncate(categories[c], 14))}</text>");

                if (stacked)
                {
                    double posAcc = 0;
                    double negAcc = 0;
                    double bh = Math.Min(36.0, rowH * 0.58);
                    double by = cy + (rowH - bh) / 2.0;
                    foreach (ChartSeriesData s in seriesList)
                    {
                        double v = GetSeriesVal(s, c) * coordScale;
                        double baseVal = v >= 0 ? posAcc : negAcc;
                        double topVal = baseVal + v;
                        if (v >= 0) posAcc = topVal; else negAcc = topVal;
                        double x0 = plotX + ((baseVal - minVal) / range) * plotW;
                        double x1 = plotX + ((topVal - minVal) / range) * plotW;
                        sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Math.Min(x0, x1):0.##}\" y=\"{by:0.##}\" width=\"{Math.Max(1.0, Math.Abs(x1 - x0)):0.##}\" height=\"{Math.Max(2.0, bh):0.##}\" fill=\"#{GetBarFillColor(s, c)}\"/>");
                    }
                }
                else
                {
                    double barSlot = rowH * 0.72 / Math.Max(1, seriesList.Count);
                    double topPad = rowH * 0.14;
                    for (int si = 0; si < seriesList.Count; si++)
                    {
                        double v = GetSeriesVal(seriesList[si], c) * coordScale;
                        double vx = plotX + ((v - minVal) / range) * plotW;
                        double rx = Math.Min(zeroX, vx);
                        double rw = Math.Max(1.0, Math.Abs(vx - zeroX));
                        double ry = cy + topPad + si * barSlot;
                        sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{rx:0.##}\" y=\"{ry:0.##}\" width=\"{rw:0.##}\" height=\"{Math.Max(2.0, barSlot - 2):0.##}\" rx=\"2\" fill=\"#{GetBarFillColor(seriesList[si], c)}\"/>");
                    }
                }
            }
        }
        else
        {
            for (int t = 0; t <= ticks; t++)
            {
                double sVal = minVal + range * t / ticks;
                double y = plotY + plotH - (plotH * t / ticks);
                string tickLabel = percentStacked ? string.Create(CultureInfo.InvariantCulture, $"{sVal:0.#}%") : FormatScaledAxisVal(sVal, coordScale, maxAbs);
                sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{plotX:0.#}\" y1=\"{y:0.#}\" x2=\"{plotX + plotW:0.#}\" y2=\"{y:0.#}\" stroke=\"#EDEDED\" stroke-width=\"1\"/>");
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{plotX - 8:0.#}\" y=\"{y + 4:0.#}\" text-anchor=\"end\" font-size=\"10\" fill=\"#616161\">{tickLabel}</text>");
            }

            double zeroY = plotY + plotH - ((0 - minVal) / range) * plotH;
            sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{plotX:0.#}\" y1=\"{zeroY:0.#}\" x2=\"{plotX + plotW:0.#}\" y2=\"{zeroY:0.#}\" stroke=\"#BDBDBD\" stroke-width=\"1\"/>");

            double colW = plotW / nCats;
            for (int c = 0; c < nCats; c++)
            {
                double lx = plotX + (c + 0.5) * colW;
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{lx:0.#}\" y=\"{plotY + plotH + 16:0.#}\" text-anchor=\"middle\" font-size=\"11\" fill=\"#424242\">{HtmlExportShared.Encode(Truncate(categories[c], 12))}</text>");
            }

            if (kind == "barChart")
            {
                for (int c = 0; c < nCats; c++)
                {
                    if (stacked)
                    {
                        double posAcc = 0;
                        double negAcc = 0;
                        double bw = Math.Min(48.0, colW * 0.58);
                        double bx = plotX + c * colW + (colW - bw) / 2.0;
                        foreach (ChartSeriesData s in seriesList)
                        {
                            double v = GetSeriesVal(s, c) * coordScale;
                            double baseVal = v >= 0 ? posAcc : negAcc;
                            double topVal = baseVal + v;
                            if (v >= 0) posAcc = topVal; else negAcc = topVal;
                            double y1 = plotY + plotH - ((topVal - minVal) / range) * plotH;
                            double y0 = plotY + plotH - ((baseVal - minVal) / range) * plotH;
                            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{bx:0.##}\" y=\"{Math.Min(y1, y0):0.##}\" width=\"{bw:0.##}\" height=\"{Math.Max(1.0, Math.Abs(y0 - y1)):0.##}\" fill=\"#{GetBarFillColor(s, c)}\"/>");
                        }
                    }
                    else
                    {
                        double groupW = colW * 0.72;
                        double bw = Math.Max(3.0, groupW / seriesList.Count - 2.0);
                        double startX = plotX + c * colW + (colW - groupW) / 2.0;
                        for (int si = 0; si < seriesList.Count; si++)
                        {
                            double v = GetSeriesVal(seriesList[si], c) * coordScale;
                            double vy = plotY + plotH - ((v - minVal) / range) * plotH;
                            double ry = Math.Min(zeroY, vy);
                            double rh = Math.Max(1.0, Math.Abs(zeroY - vy));
                            double rx = startX + si * (bw + 2.0);
                            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{rx:0.##}\" y=\"{ry:0.##}\" width=\"{bw:0.##}\" height=\"{rh:0.##}\" rx=\"2\" fill=\"#{GetBarFillColor(seriesList[si], c)}\"/>");
                        }
                    }
                }
            }
            else
            {
                foreach (ChartSeriesData s in seriesList)
                {
                    var pts = new List<(double X, double Y)>(s.Values.Count);
                    for (int c = 0; c < s.Values.Count; c++)
                    {
                        double raw = s.Values[c];
                        double v = double.IsFinite(raw) ? raw * coordScale : 0.0;
                        double px = plotX + (c + 0.5) * colW;
                        double py = plotY + plotH - ((v - minVal) / range) * plotH;
                        pts.Add((px, py));
                    }

                    if (pts.Count > 0 && kind == "areaChart")
                    {
                        var poly = new StringBuilder();
                        poly.Append(CultureInfo.InvariantCulture, $"{pts[0].X:0.##},{zeroY:0.##} ");
                        foreach ((double px, double py) in pts)
                        {
                            poly.Append(CultureInfo.InvariantCulture, $"{px:0.##},{py:0.##} ");
                        }
                        poly.Append(CultureInfo.InvariantCulture, $"{pts[^1].X:0.##},{zeroY:0.##}");
                        sb.Append(CultureInfo.InvariantCulture, $"<polygon points=\"{poly}\" fill=\"#{s.ColorHex}\" fill-opacity=\"0.3\"/>");
                    }

                    if (pts.Count > 1)
                    {
                        string ptStr = string.Join(" ", pts.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.X:0.##},{p.Y:0.##}")));
                        sb.Append(CultureInfo.InvariantCulture, $"<polyline fill=\"none\" stroke=\"#{s.ColorHex}\" stroke-width=\"2.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\" points=\"{ptStr}\"/>");
                    }

                    if (kind == "lineChart")
                    {
                        foreach ((double px, double py) in pts)
                        {
                            sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{px:0.##}\" cy=\"{py:0.##}\" r=\"4\" fill=\"#{s.ColorHex}\" stroke=\"#FFFFFF\" stroke-width=\"1.5\"/>");
                        }
                    }
                }
            }
        }

        if (seriesList.Count > 1)
        {
            RenderLegendHorizontal(sb, seriesList.Select(s => (s.Name, s.ColorHex)).ToList(), 342);
        }
    }

    private static void RenderRadial(StringBuilder sb, ChartSeriesData series, List<string> categories, int holePct, bool hasTitle)
    {
        double cx = 195;
        double cy = hasTitle ? 195 : 182;
        double outerR = 112;
        double innerR = holePct > 0 ? outerR * holePct / 100.0 : 0;

        double maxPos = 0;
        for (int i = 0; i < series.Values.Count; i++)
        {
            double v = series.Values[i];
            if (double.IsFinite(v) && v > maxPos) maxPos = v;
        }

        double radialScale = maxPos > 1e150 ? 1.0 / maxPos : 1.0;
        double total = 0;
        for (int i = 0; i < series.Values.Count; i++)
        {
            double v = series.Values[i];
            if (double.IsFinite(v) && v > 0) total += v * radialScale;
        }

        var legendItems = new List<(string Label, string ColorHex)>();
        if (!double.IsFinite(total) || total <= 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{cx:0.#}\" cy=\"{cy:0.#}\" r=\"{outerR:0.#}\" fill=\"#E0E0E0\"/>");
            return;
        }

        double angle = -Math.PI / 2.0;
        for (int i = 0; i < series.Values.Count; i++)
        {
            double rawVal = series.Values[i];
            double val = double.IsFinite(rawVal) && rawVal > 0 ? rawVal * radialScale : 0;
            string color = series.PointColors.TryGetValue(i, out string? pc) ? pc : DefaultPalette[i % DefaultPalette.Length];
            string cat = i < categories.Count ? categories[i] : string.Create(CultureInfo.InvariantCulture, $"Slice {i + 1}");
            double pct = val / total * 100.0;
            legendItems.Add((string.Create(CultureInfo.InvariantCulture, $"{cat} ({pct:0.#}%)"), color));

            if (val <= 0) continue;

            double sweep = (val / total) * (Math.PI * 2.0);
            if (sweep >= Math.PI * 2.0 - 1e-5)
            {
                if (innerR > 0)
                {
                    double rMid = (outerR + innerR) / 2.0;
                    double strokeW = outerR - innerR;
                    sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{cx:0.#}\" cy=\"{cy:0.#}\" r=\"{rMid:0.##}\" fill=\"none\" stroke=\"#{color}\" stroke-width=\"{strokeW:0.##}\"/>");
                }
                else
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{cx:0.#}\" cy=\"{cy:0.#}\" r=\"{outerR:0.#}\" fill=\"#{color}\"/>");
                }
                break;
            }

            double endAngle = angle + sweep;
            int largeArc = sweep > Math.PI ? 1 : 0;
            double x1 = cx + outerR * Math.Cos(angle);
            double y1 = cy + outerR * Math.Sin(angle);
            double x2 = cx + outerR * Math.Cos(endAngle);
            double y2 = cy + outerR * Math.Sin(endAngle);

            string d;
            if (innerR > 0)
            {
                double ix1 = cx + innerR * Math.Cos(endAngle);
                double iy1 = cy + innerR * Math.Sin(endAngle);
                double ix2 = cx + innerR * Math.Cos(angle);
                double iy2 = cy + innerR * Math.Sin(angle);
                d = string.Create(CultureInfo.InvariantCulture,
                    $"M {x1:0.##} {y1:0.##} A {outerR:0.##} {outerR:0.##} 0 {largeArc} 1 {x2:0.##} {y2:0.##} L {ix1:0.##} {iy1:0.##} A {innerR:0.##} {innerR:0.##} 0 {largeArc} 0 {ix2:0.##} {iy2:0.##} Z");
            }
            else
            {
                d = string.Create(CultureInfo.InvariantCulture,
                    $"M {cx:0.##} {cy:0.##} L {x1:0.##} {y1:0.##} A {outerR:0.##} {outerR:0.##} 0 {largeArc} 1 {x2:0.##} {y2:0.##} Z");
            }

            sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{d}\" fill=\"#{color}\" stroke=\"#FFFFFF\" stroke-width=\"1.5\"/>");
            angle = endAngle;
        }

        double ly = hasTitle ? 80 : 65;
        for (int i = 0; i < Math.Min(legendItems.Count, 10); i++)
        {
            (string lbl, string col) = legendItems[i];
            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"355\" y=\"{ly - 9:0.#}\" width=\"12\" height=\"12\" rx=\"2\" fill=\"#{col}\"/>");
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"374\" y=\"{ly + 1:0.#}\" font-size=\"12\" fill=\"#242424\">{HtmlExportShared.Encode(Truncate(lbl, 28))}</text>");
            ly += 24;
        }
    }

    private static void RenderLegendHorizontal(StringBuilder sb, List<(string Name, string ColorHex)> items, double y)
    {
        double x = 50;
        for (int i = 0; i < items.Count && x < 580; i++)
        {
            string label = Truncate(items[i].Name, 18);
            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x:0.#}\" y=\"{y - 9:0.#}\" width=\"10\" height=\"10\" rx=\"2\" fill=\"#{items[i].ColorHex}\"/>");
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{x + 14:0.#}\" y=\"{y:0.#}\" font-size=\"11\" fill=\"#424242\">{HtmlExportShared.Encode(label)}</text>");
            x += Math.Max(70, label.Length * 7.2 + 26);
        }
    }

    private static string? ExtractTitle(XElement? container)
    {
        XElement? titleEl = container?.Elements().FirstOrDefault(e => e.Name.LocalName == "title");
        if (titleEl is null) return null;

        string rich = string.Concat(titleEl.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
        if (!string.IsNullOrWhiteSpace(rich)) return rich;

        string v = titleEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? string.Empty;
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    private static List<string> ExtractCategories(XElement plotElem)
    {
        var result = new List<string>();
        XElement? catEl = plotElem.Descendants().FirstOrDefault(e => e.Name.LocalName == "cat");
        if (catEl is null) return result;

        foreach (XElement pt in catEl.Descendants().Where(e => e.Name.LocalName == "pt")
            .OrderBy(pt => ParseIdx(pt)))
        {
            string? val = pt.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
            result.Add(val ?? string.Empty);
        }

        return result;
    }

    private static List<ChartSeriesData> ExtractSeries(XElement plotElem)
    {
        var list = new List<ChartSeriesData>();
        int idx = 0;
        foreach (XElement ser in plotElem.Elements().Where(e => e.Name.LocalName == "ser"))
        {
            string name = ser.Elements().FirstOrDefault(e => e.Name.LocalName == "tx")
                ?.Descendants().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? $"Series {idx + 1}";

            string? rawColor = ser.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr")
                ?.Descendants().FirstOrDefault(e => e.Name.LocalName == "srgbClr")?.Attribute("val")?.Value;
            string color = DocumentColor.TryNormalizeHex(rawColor, out string normColor)
                ? normColor
                : DefaultPalette[idx % DefaultPalette.Length];

            var pointColors = new Dictionary<int, string>();
            foreach (XElement dpt in ser.Elements().Where(e => e.Name.LocalName == "dPt"))
            {
                if (int.TryParse((string?)dpt.Elements().FirstOrDefault(e => e.Name.LocalName == "idx")?.Attribute("val"),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int ptIdx))
                {
                    string? pCol = dpt.Descendants().FirstOrDefault(e => e.Name.LocalName == "srgbClr")?.Attribute("val")?.Value;
                    if (DocumentColor.TryNormalizeHex(pCol, out string normPointColor))
                    {
                        pointColors[ptIdx] = normPointColor;
                    }
                }
            }

            var values = new List<double>();
            XElement? valEl = ser.Elements().FirstOrDefault(e => e.Name.LocalName == "val");
            if (valEl is not null)
            {
                foreach (XElement pt in valEl.Descendants().Where(e => e.Name.LocalName == "pt").OrderBy(ParseIdx))
                {
                    string? vStr = pt.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
                    values.Add(double.TryParse(vStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : 0.0);
                }
            }

            list.Add(new ChartSeriesData(name, color, values, pointColors));
            idx++;
        }

        return list;
    }

    private static int ParseIdx(XElement pt) =>
        int.TryParse((string?)pt.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ? idx : 0;

    private static string FormatScaledAxisVal(double scaledVal, double coordScale, double maxAbs)
    {
        if (coordScale == 1.0)
        {
            return FormatAxisVal(scaledVal);
        }

        double actual = scaledVal * maxAbs;
        if (double.IsFinite(actual))
        {
            return FormatAxisVal(actual);
        }

        if (scaledVal == 0)
        {
            return "0";
        }

        double log10 = Math.Log10(Math.Abs(scaledVal)) + Math.Log10(maxAbs);
        double exp = Math.Floor(log10);
        double mantissa = Math.Pow(10.0, log10 - exp);
        return string.Create(CultureInfo.InvariantCulture, $"{(scaledVal < 0 ? "-" : string.Empty)}{mantissa:0.##}E+{exp:0}");
    }

    private static string FormatAxisVal(double val)
    {
        if (!double.IsFinite(val)) return "0";
        double abs = Math.Abs(val);
        if (abs >= 1e15) return val.ToString("0.##E+0", CultureInfo.InvariantCulture);
        return abs >= 1000 ? val.ToString("#,##0.##", CultureInfo.InvariantCulture) : val.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string Truncate(string s, int maxLen)
    {
        if (s.Length <= maxLen) return s;
        if (maxLen <= 1) return "\u2026";
        int cut = maxLen - 1;
        if (cut > 0 && char.IsHighSurrogate(s[cut - 1]))
        {
            cut--;
        }

        return s[..cut] + "\u2026";
    }

    private static string BuildEmptySvg(string title) =>
        $"<svg viewBox=\"0 0 640 360\" xmlns=\"http://www.w3.org/2000/svg\" role=\"img\" aria-label=\"{HtmlExportShared.Encode(title)}\"><rect x=\"1\" y=\"1\" width=\"638\" height=\"358\" rx=\"8\" fill=\"#FFFFFF\" stroke=\"#E0E0E0\"/><text x=\"320\" y=\"180\" text-anchor=\"middle\" font-size=\"14\" fill=\"#616161\">{HtmlExportShared.Encode(title)}</text></svg>";
}
