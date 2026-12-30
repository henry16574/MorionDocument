using System;
using System.Globalization;
using Morion.Document.Charts;

namespace Morion.Document.Pdf;

internal static partial class PdfCanvasRenderer
{
    internal static void RenderChart(PdfPageCanvas c, ChartBuilder chart, double x, double y, double w, double h)
    {
        PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, x, y, w, h, DocumentFluentPalette.SurfaceCard, DocumentFluentPalette.StrokeSubtle, 0.75, 4.0);
        double curTop = y + 10.0;
        if (!string.IsNullOrWhiteSpace(chart.ChartTitle))
        {
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, chart.ChartTitle, x + 8.0, w - 16.0, curTop + 10.0, 11.0, PdfFontFamily.Bold, DocumentFluentPalette.TextPrimary, TextAlignment.Center);
            curTop += 20.0;
        }

        double legendH = chart.LegendPosition != ChartLegendPosition.None && chart.SeriesItems.Count > 0 ? 18.0 : 0.0;
        double plotY = curTop + 6.0, plotH = Math.Max(40.0, (y + h - 22.0 - legendH) - plotY);
        if (chart.ChartKind is ChartType.Pie or ChartType.Doughnut) PdfWriterEngine.RenderRadialChart(c.Stream, c.HeightPt, chart, x + 10.0, plotY, w - 20.0, plotH);
        else if (chart.ChartKind == ChartType.Bar) RenderHorizontalBarChart(c, chart, x, plotY, w, plotH);
        else RenderCartesianChart(c, chart, x + 42.0, plotY, Math.Max(40.0, w - 58.0), plotH);

        if (legendH > 0.0 && chart.SeriesItems.Count > 0)
        {
            double lx = x + 16.0, ly = y + h - 14.0;
            for (int i = 0; i < chart.SeriesItems.Count && lx <= x + w - 40.0; i++)
            {
                string col = chart.SeriesItems[i].ColorHex ?? chart.PaletteColors[i % chart.PaletteColors.Count];
                PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, lx, ly - 6.0, 8.0, 8.0, col, null, 0, 0);
                PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, chart.SeriesItems[i].Name, lx + 11.0, 120.0, ly + 1.0, 8.0, PdfFontFamily.Sans, DocumentFluentPalette.TextSecondary, TextAlignment.Left);
                lx += Math.Min(130.0, PdfWriterEngine.MeasureTextWidthPt(chart.SeriesItems[i].Name, 8.0, PdfFontFamily.Sans) + 22.0);
            }
        }
    }

    private static void RenderHorizontalBarChart(PdfPageCanvas c, ChartBuilder chart, double cardX, double py, double cardW, double ph)
    {
        int cats = Math.Max(chart.CategoryItems.Count, 1);
        foreach (ChartSeriesModel s in chart.SeriesItems) cats = Math.Max(cats, s.Values.Count);

        double maxVal = 1.0;
        foreach (ChartSeriesModel s in chart.SeriesItems)
            foreach (double v in s.Values)
                if (double.IsFinite(v) && v > maxVal) maxVal = v;
        maxVal *= 1.15;

        double maxLabelW = 40.0;
        for (int ci = 0; ci < cats; ci++)
        {
            string cat = ci < chart.CategoryItems.Count ? chart.CategoryItems[ci] : (ci + 1).ToString(CultureInfo.InvariantCulture);
            maxLabelW = Math.Max(maxLabelW, PdfWriterEngine.MeasureTextWidthPt(cat, 8.0, PdfFontFamily.Sans));
        }

        double maxGutter = Math.Max(16.0, cardW * 0.38);
        double leftGutter = Math.Clamp(maxLabelW + 18.0, Math.Min(56.0, maxGutter), maxGutter);
        double rightPad = chart.DataLabelsVisible ? 38.0 : 18.0;
        double px = cardX + leftGutter;
        double pw = Math.Max(48.0, cardW - leftGutter - rightPad);

        for (int g = 0; g <= 4; g++)
        {
            double frac = g / 4.0, gx = px + frac * pw;
            PdfWriterEngine.DrawLineTopDown(c.Stream, c.HeightPt, gx, py, gx, py + ph, DocumentFluentPalette.StrokeSubtle, g == 0 ? 0.75 : 0.4);
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, (maxVal * frac).ToString("0.#", CultureInfo.InvariantCulture), gx - 20.0, 40.0, py + ph + 11.0, 7.5, PdfFontFamily.Sans, DocumentFluentPalette.TextMuted, TextAlignment.Center);
        }

        double slotH = ph / cats, labelBoxW = Math.Max(30.0, leftGutter - 14.0);
        for (int ci = 0; ci < cats; ci++)
        {
            string cat = ci < chart.CategoryItems.Count ? chart.CategoryItems[ci] : (ci + 1).ToString(CultureInfo.InvariantCulture);
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, cat, cardX + 6.0, labelBoxW, py + ci * slotH + slotH * 0.5 + 2.8, 8.0, PdfFontFamily.Sans, DocumentFluentPalette.TextSecondary, TextAlignment.Right);
        }

        int serCount = Math.Max(1, chart.SeriesItems.Count);
        double bh = Math.Clamp((slotH * 0.68) / serCount, 4.0, 24.0), groupH = bh * serCount;
        for (int si = 0; si < chart.SeriesItems.Count; si++)
        {
            ChartSeriesModel s = chart.SeriesItems[si];
            string col = s.ColorHex ?? chart.PaletteColors[si % chart.PaletteColors.Count];
            for (int ci = 0; ci < cats && ci < s.Values.Count; ci++)
            {
                double rawVal = s.Values[ci];
                double val = double.IsFinite(rawVal) ? Math.Max(0.0, rawVal) : 0.0;
                double barW = (val / maxVal) * pw;
                double barY = py + ci * slotH + (slotH - groupH) * 0.5 + si * bh;
                if (barW > 0.2)
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, px, barY, barW, bh * 0.88, col, null, 0, Math.Min(2.5, bh * 0.25));
                if (chart.DataLabelsVisible && double.IsFinite(rawVal))
                    PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, rawVal.ToString("0.#", CultureInfo.InvariantCulture), px + barW + 4.0, 32.0, barY + bh * 0.44 + 2.8, 8.0, PdfFontFamily.Bold, DocumentFluentPalette.TextPrimary, TextAlignment.Left);
            }
        }
    }

    private static void RenderCartesianChart(PdfPageCanvas c, ChartBuilder chart, double px, double py, double pw, double ph)
    {
        int cats = Math.Max(chart.CategoryItems.Count, 1);
        foreach (ChartSeriesModel s in chart.SeriesItems) cats = Math.Max(cats, s.Values.Count);
        double maxVal = 1.0;
        if (chart.ChartKind == ChartType.StackedColumn)
        {
            for (int ci = 0; ci < cats; ci++)
            {
                double sum = 0.0;
                foreach (ChartSeriesModel s in chart.SeriesItems)
                    if (ci < s.Values.Count && double.IsFinite(s.Values[ci]))
                        sum += Math.Max(0.0, s.Values[ci]);
                if (double.IsFinite(sum) && sum > maxVal) maxVal = sum;
            }
        }
        else
        {
            foreach (ChartSeriesModel s in chart.SeriesItems)
                foreach (double v in s.Values)
                    if (double.IsFinite(v) && v > maxVal) maxVal = v;
        }

        static double SafeNonNegative(double v) => double.IsFinite(v) && v > 0.0 ? v : 0.0;

        maxVal *= 1.1;
        for (int g = 0; g <= 4; g++)
        {
            double frac = g / 4.0, gy = py + ph - (frac * ph);
            PdfWriterEngine.DrawLineTopDown(c.Stream, c.HeightPt, px, gy, px + pw, gy, DocumentFluentPalette.StrokeSubtle, 0.4);
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, (maxVal * frac).ToString("0.#", CultureInfo.InvariantCulture), px - 36.0, 32.0, gy + 2.5, 7.5, PdfFontFamily.Sans, DocumentFluentPalette.TextMuted, TextAlignment.Right);
        }

        double slotW = pw / cats;
        for (int ci = 0; ci < cats; ci++)
        {
            string cat = ci < chart.CategoryItems.Count ? chart.CategoryItems[ci] : (ci + 1).ToString(CultureInfo.InvariantCulture);
            PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, cat, px + ci * slotW, slotW, py + ph + 11.0, 7.5, PdfFontFamily.Sans, DocumentFluentPalette.TextSecondary, TextAlignment.Center);
        }

        int serCount = Math.Max(1, chart.SeriesItems.Count);
        for (int si = 0; si < chart.SeriesItems.Count; si++)
        {
            ChartSeriesModel s = chart.SeriesItems[si];
            string col = s.ColorHex ?? chart.PaletteColors[si % chart.PaletteColors.Count];
            if (chart.ChartKind is ChartType.Line or ChartType.Area && s.Values.Count > 0)
            {
                if (chart.ChartKind == ChartType.Area && s.Values.Count >= 2)
                {
                    c.Stream.Append(CultureInfo.InvariantCulture, $"q {c.RegisterOpacity(0.25)} gs {PdfWriterEngine.FormatColorOp(col, false)}\n{PdfWriterEngine.FormatNum(px + 0.5 * slotW)} {PdfWriterEngine.FormatNum(c.HeightPt - (py + ph))} m\n");
                    for (int ci = 0; ci < s.Values.Count; ci++)
                        c.Stream.Append(CultureInfo.InvariantCulture, $"{PdfWriterEngine.FormatNum(px + (ci + 0.5) * slotW)} {PdfWriterEngine.FormatNum(c.HeightPt - (py + ph - (SafeNonNegative(s.Values[ci]) / maxVal) * ph))} l\n");
                    c.Stream.Append(CultureInfo.InvariantCulture, $"{PdfWriterEngine.FormatNum(px + (s.Values.Count - 0.5) * slotW)} {PdfWriterEngine.FormatNum(c.HeightPt - (py + ph))} l h f /GS0 gs Q\n");
                }
                c.Stream.Append(CultureInfo.InvariantCulture, $"q 1.6 w {PdfWriterEngine.FormatColorOp(col, true)}\n");
                for (int ci = 0; ci < s.Values.Count; ci++)
                    c.Stream.Append(CultureInfo.InvariantCulture, $"{PdfWriterEngine.FormatNum(px + (ci + 0.5) * slotW)} {PdfWriterEngine.FormatNum(c.HeightPt - (py + ph - (SafeNonNegative(s.Values[ci]) / maxVal) * ph))}{(ci == 0 ? " m\n" : " l\n")}");
                c.Stream.Append("S Q\n");
                for (int ci = 0; ci < s.Values.Count; ci++)
                {
                    double rawVal = s.Values[ci];
                    double dotX = px + (ci + 0.5) * slotW, dotY = py + ph - (SafeNonNegative(rawVal) / maxVal) * ph;
                    PdfWriterEngine.DrawCircleTopDown(c.Stream, c.HeightPt, dotX, dotY, 2.5, col, DocumentFluentPalette.SurfaceCard);
                    if (chart.DataLabelsVisible && double.IsFinite(rawVal))
                        PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, rawVal.ToString("0.#", CultureInfo.InvariantCulture), dotX - 18.0, 36.0, dotY - 5.0, 7.5, PdfFontFamily.Bold, DocumentFluentPalette.TextPrimary, TextAlignment.Center);
                }
            }
            else if (chart.ChartKind != ChartType.StackedColumn)
            {
                double bw = Math.Max(3.0, (slotW * 0.72) / serCount);
                for (int ci = 0; ci < cats && ci < s.Values.Count; ci++)
                {
                    double rawVal = s.Values[ci];
                    double bh = (SafeNonNegative(rawVal) / maxVal) * ph, bx = px + ci * slotW + slotW * 0.14 + si * bw, barDrawW = bw * 0.9;
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, bx, py + ph - bh, barDrawW, bh, col, null, 0, 0);
                    if (chart.DataLabelsVisible && double.IsFinite(rawVal))
                        PdfWriterEngine.DrawAlignedLineTopDown(c.Stream, c.HeightPt, rawVal.ToString("0.#", CultureInfo.InvariantCulture), bx - 6.0, barDrawW + 12.0, py + ph - bh - 3.5, 7.5, PdfFontFamily.Bold, DocumentFluentPalette.TextPrimary, TextAlignment.Center);
                }
            }
        }

        if (chart.ChartKind == ChartType.StackedColumn)
        {
            double bw = Math.Max(4.0, slotW * 0.58);
            for (int ci = 0; ci < cats; ci++)
            {
                double acc = 0.0;
                for (int si = 0; si < chart.SeriesItems.Count; si++)
                {
                    if (ci >= chart.SeriesItems[si].Values.Count) continue;
                    double v = SafeNonNegative(chart.SeriesItems[si].Values[ci]);
                    string col = chart.SeriesItems[si].ColorHex ?? chart.PaletteColors[si % chart.PaletteColors.Count];
                    PdfWriterEngine.DrawRectTopDown(c.Stream, c.HeightPt, px + ci * slotW + (slotW - bw) * 0.5, py + ph - ((acc + v) / maxVal) * ph, bw, (v / maxVal) * ph, col, null, 0, 0);
                    acc += v;
                }
            }
        }
    }
}
