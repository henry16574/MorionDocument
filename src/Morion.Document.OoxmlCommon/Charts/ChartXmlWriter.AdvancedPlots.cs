using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Charts;

public static partial class ChartXmlWriter
{
    private static XElement BuildScatterChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string xAxisId,
        string yAxisId)
    {
        string styleVal = model.ScatterStyle switch
        {
            ChartScatterStyle.Marker => "marker",
            ChartScatterStyle.Line => "line",
            ChartScatterStyle.Smooth => "smooth",
            ChartScatterStyle.SmoothMarker => "smoothMarker",
            ChartScatterStyle.None => "none",
            _ => "lineMarker"
        };

        var scatterChart = new XElement(C + "scatterChart",
            new XElement(C + "scatterStyle", new XAttribute("val", styleVal)),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        bool showLine = model.ScatterStyle is ChartScatterStyle.LineMarker or ChartScatterStyle.Line or ChartScatterStyle.Smooth or ChartScatterStyle.SmoothMarker;
        bool showMarker = model.ScatterStyle is ChartScatterStyle.LineMarker or ChartScatterStyle.Marker or ChartScatterStyle.SmoothMarker;
        bool smooth = model.ScatterStyle is ChartScatterStyle.Smooth or ChartScatterStyle.SmoothMarker;

        for (int i = 0; i < series.Count; i++)
        {
            ChartSeriesModel s = series[i];
            int idx = seriesIndexOffset + i;
            string idxText = idx.ToString(CultureInfo.InvariantCulture);
            string color = ResolvePaletteColor(s.ColorHex, model.PaletteColors, idx);

            XElement spPr = showLine
                ? BuildLineStrokeShapeProps(color)
                : new XElement(C + "spPr", new XElement(A + "ln", new XElement(A + "noFill")));

            var ser = new XElement(C + "ser",
                new XElement(C + "idx", new XAttribute("val", idxText)),
                new XElement(C + "order", new XAttribute("val", idxText)),
                BuildSeriesTx(s),
                spPr,
                showMarker ? BuildLineMarker(color) : BuildNoMarker());

            AddTrendlineAndErrorBars(ser, s, color, isScatterOrBubble: true);
            ser.Add(BuildXValuesElement(model, s));
            ser.Add(BuildNumericDataSourceElement("yVal", s.Values, s.ValuesFormulaRef));
            bool seriesSmooth = s.Smooth ?? smooth;
            ser.Add(new XElement(C + "smooth", new XAttribute("val", seriesSmooth ? "1" : "0")));
            scatterChart.Add(ser);
        }

        scatterChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        AddAxisIds(scatterChart, xAxisId, yAxisId);
        return scatterChart;
    }

    private static XElement BuildBubbleChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string xAxisId,
        string yAxisId)
    {
        var bubbleChart = new XElement(C + "bubbleChart",
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            ChartSeriesModel s = series[i];
            int idx = seriesIndexOffset + i;
            string idxText = idx.ToString(CultureInfo.InvariantCulture);
            string color = ResolvePaletteColor(s.ColorHex, model.PaletteColors, idx);

            var ser = new XElement(C + "ser",
                new XElement(C + "idx", new XAttribute("val", idxText)),
                new XElement(C + "order", new XAttribute("val", idxText)),
                BuildSeriesTx(s),
                BuildBubbleSeriesShapeProps(color),
                new XElement(C + "invertIfNegative", new XAttribute("val", "0")));

            AddTrendlineAndErrorBars(ser, s, color, isScatterOrBubble: true);
            ser.Add(BuildXValuesElement(model, s));
            ser.Add(BuildNumericDataSourceElement("yVal", s.Values, s.ValuesFormulaRef));
            ser.Add(BuildBubbleSizeElement(s));
            ser.Add(new XElement(C + "bubble3D", new XAttribute("val", "0")));
            bubbleChart.Add(ser);
        }

        int scale = Math.Clamp(model.BubbleScalePercent, 0, 300);
        bubbleChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: true));
        bubbleChart.Add(new XElement(C + "bubble3D", new XAttribute("val", "0")));
        bubbleChart.Add(new XElement(C + "bubbleScale", new XAttribute("val", scale.ToString(CultureInfo.InvariantCulture))));
        bubbleChart.Add(new XElement(C + "showNegBubbles", new XAttribute("val", "0")));
        bubbleChart.Add(new XElement(C + "sizeRepresents", new XAttribute("val", "area")));
        AddAxisIds(bubbleChart, xAxisId, yAxisId);
        return bubbleChart;
    }

    private static XElement BuildRadarChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId)
    {
        string styleVal = model.RadarStyle switch
        {
            ChartRadarStyle.Standard => "standard",
            ChartRadarStyle.Filled => "filled",
            _ => "marker"
        };

        var radarChart = new XElement(C + "radarChart",
            new XElement(C + "radarStyle", new XAttribute("val", styleVal)),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            ChartSeriesModel s = series[i];
            int idx = seriesIndexOffset + i;
            string idxText = idx.ToString(CultureInfo.InvariantCulture);
            string color = ResolvePaletteColor(s.ColorHex, model.PaletteColors, idx);

            XElement spPr = model.RadarStyle == ChartRadarStyle.Filled
                ? BuildCartesianSeriesShapeProps(ChartType.Area, color)
                : BuildLineStrokeShapeProps(color);

            var ser = new XElement(C + "ser",
                new XElement(C + "idx", new XAttribute("val", idxText)),
                new XElement(C + "order", new XAttribute("val", idxText)),
                BuildSeriesTx(s),
                spPr);

            if (model.RadarStyle == ChartRadarStyle.Marker)
            {
                ser.Add(BuildLineMarker(color));
            }
            else if (model.RadarStyle == ChartRadarStyle.Standard)
            {
                ser.Add(BuildNoMarker());
            }

            XElement? cat = BuildCategoriesElement(model);
            if (cat is not null)
            {
                ser.Add(cat);
            }

            ser.Add(BuildValuesElement(s));
            radarChart.Add(ser);
        }

        radarChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        AddAxisIds(radarChart, catAxisId, valAxisId);
        return radarChart;
    }

    private static XElement BuildStockChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId)
    {
        var stockChart = new XElement(C + "stockChart");

        for (int i = 0; i < series.Count; i++)
        {
            ChartSeriesModel s = series[i];
            int idx = seriesIndexOffset + i;
            string idxText = idx.ToString(CultureInfo.InvariantCulture);
            string color = ResolvePaletteColor(s.ColorHex, model.PaletteColors, idx);
            bool isCloseSeries = i == series.Count - 1;

            var ser = new XElement(C + "ser",
                new XElement(C + "idx", new XAttribute("val", idxText)),
                new XElement(C + "order", new XAttribute("val", idxText)),
                BuildSeriesTx(s),
                new XElement(C + "spPr", new XElement(A + "ln", new XElement(A + "noFill"))),
                isCloseSeries ? BuildStockCloseMarker(color) : BuildNoMarker());

            AddTrendlineAndErrorBars(ser, s, color, isScatterOrBubble: false);

            XElement? cat = BuildCategoriesElement(model);
            if (cat is not null)
            {
                ser.Add(cat);
            }

            ser.Add(BuildValuesElement(s));
            stockChart.Add(ser);
        }

        stockChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        stockChart.Add(new XElement(C + "hiLowLines",
            new XElement(C + "spPr",
                new XElement(A + "ln",
                    new XAttribute("w", "12700"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.TextSecondary)))))));

        if (series.Count == 4)
        {
            stockChart.Add(new XElement(C + "upDownBars",
                new XElement(C + "gapWidth", new XAttribute("val", "150")),
                new XElement(C + "upBars",
                    new XElement(C + "spPr",
                        new XElement(A + "solidFill",
                            new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.SemanticSuccess))))),
                new XElement(C + "downBars",
                    new XElement(C + "spPr",
                        new XElement(A + "solidFill",
                            new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.SemanticDanger)))))));
        }

        AddAxisIds(stockChart, catAxisId, valAxisId);
        return stockChart;
    }

    private static void AddTrendlineAndErrorBars(
        XElement ser,
        ChartSeriesModel series,
        string seriesColor,
        bool isScatterOrBubble)
    {
        if (series.Trendline is { } trendline)
        {
            ser.Add(BuildTrendlineElement(trendline, seriesColor));
        }

        if (series.ErrorBars is { } errorBars)
        {
            ser.Add(BuildErrorBarsElement(errorBars, isScatterOrBubble));
        }
    }

    private static XElement BuildTrendlineElement(ChartTrendlineOptions trendline, string fallbackColor)
    {
        ChartSeriesOptionsBuilder.ValidateTrendline(trendline);

        string typeVal = trendline.Type switch
        {
            ChartTrendlineType.Exponential => "exp",
            ChartTrendlineType.Logarithmic => "log",
            ChartTrendlineType.Polynomial => "poly",
            ChartTrendlineType.Power => "power",
            ChartTrendlineType.MovingAverage => "movingAvg",
            _ => "linear"
        };

        var el = new XElement(C + "trendline");

        if (!string.IsNullOrWhiteSpace(trendline.Name))
        {
            el.Add(new XElement(C + "name", OoxmlXmlSecurity.StripInvalidXmlChars(trendline.Name)));
        }

        string lineColor = string.IsNullOrWhiteSpace(trendline.ColorHex)
            ? fallbackColor
            : DocumentColor.NormalizeHex(trendline.ColorHex);
        el.Add(new XElement(C + "spPr",
            new XElement(A + "ln",
                new XAttribute("w", "19050"),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", lineColor))),
                new XElement(A + "prstDash", new XAttribute("val", "dash")))));

        el.Add(new XElement(C + "trendlineType", new XAttribute("val", typeVal)));

        if (trendline.Type == ChartTrendlineType.Polynomial)
        {
            el.Add(new XElement(C + "order", new XAttribute("val", trendline.Order.ToString(CultureInfo.InvariantCulture))));
        }

        if (trendline.Type == ChartTrendlineType.MovingAverage)
        {
            el.Add(new XElement(C + "period", new XAttribute("val", trendline.Period.ToString(CultureInfo.InvariantCulture))));
        }

        if (trendline.Forward.HasValue)
        {
            el.Add(new XElement(C + "forward", new XAttribute("val", trendline.Forward.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        if (trendline.Backward.HasValue)
        {
            el.Add(new XElement(C + "backward", new XAttribute("val", trendline.Backward.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        if (trendline.Intercept.HasValue)
        {
            el.Add(new XElement(C + "intercept", new XAttribute("val", trendline.Intercept.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        if (trendline.Type != ChartTrendlineType.MovingAverage || trendline.DisplayRSquared)
        {
            el.Add(new XElement(C + "dispRSqr", new XAttribute("val", trendline.DisplayRSquared ? "1" : "0")));
        }

        if (trendline.Type != ChartTrendlineType.MovingAverage || trendline.DisplayEquation)
        {
            el.Add(new XElement(C + "dispEq", new XAttribute("val", trendline.DisplayEquation ? "1" : "0")));
        }

        return el;
    }

    private static XElement BuildErrorBarsElement(ChartErrorBarsOptions errorBars, bool isScatterOrBubble)
    {
        ChartSeriesOptionsBuilder.ValidateErrorBars(errorBars);

        var el = new XElement(C + "errBars");

        if (isScatterOrBubble || errorBars.Direction.HasValue)
        {
            string dirVal = (errorBars.Direction ?? ChartErrorBarDirection.Y) == ChartErrorBarDirection.X ? "x" : "y";
            el.Add(new XElement(C + "errDir", new XAttribute("val", dirVal)));
        }

        string barTypeVal = errorBars.BarType switch
        {
            ChartErrorBarType.Plus => "plus",
            ChartErrorBarType.Minus => "minus",
            _ => "both"
        };

        string valTypeVal = errorBars.ValueType switch
        {
            ChartErrorBarValueType.Percentage => "percentage",
            ChartErrorBarValueType.StandardDeviation => "stdDev",
            ChartErrorBarValueType.StandardError => "stdErr",
            ChartErrorBarValueType.Custom => "cust",
            _ => "fixedVal"
        };

        el.Add(new XElement(C + "errBarType", new XAttribute("val", barTypeVal)));
        el.Add(new XElement(C + "errValType", new XAttribute("val", valTypeVal)));
        el.Add(new XElement(C + "noEndCap", new XAttribute("val", errorBars.NoEndCap ? "1" : "0")));

        if (errorBars.ValueType == ChartErrorBarValueType.Custom)
        {
            if (errorBars.CustomPlusValues is { Count: > 0 } plus)
            {
                el.Add(new XElement(C + "plus", BuildNumberPointsContainer("numLit", plus)));
            }

            if (errorBars.CustomMinusValues is { Count: > 0 } minus)
            {
                el.Add(new XElement(C + "minus", BuildNumberPointsContainer("numLit", minus)));
            }
        }
        else if (errorBars.ValueType != ChartErrorBarValueType.StandardError)
        {
            el.Add(new XElement(C + "val", new XAttribute("val", errorBars.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        return el;
    }
}
