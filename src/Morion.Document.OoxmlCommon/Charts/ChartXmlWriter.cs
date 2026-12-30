using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Serializes a <see cref="ChartBuilder"/> or <see cref="OoxmlChartModel"/> into an ECMA-376
/// DrawingML <c>c:chartSpace</c> XML document.
/// </summary>
public static partial class ChartXmlWriter
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private const string PrimaryCategoryAxisId = "1001";
    private const string PrimaryValueAxisId = "1002";
    private const string SecondaryCategoryAxisId = "1003";
    private const string SecondaryValueAxisId = "1004";
    private const string DefaultLatinFont = "Segoe UI";
    private const string DefaultEastAsiaFont = "Microsoft JhengHei";

    /// <summary>
    /// Builds the complete <c>c:chartSpace</c> XML document for the configured <see cref="ChartBuilder"/>.
    /// </summary>
    public static XDocument BuildChartSpaceXml(ChartBuilder chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return BuildChartSpaceXml(chart.ToModel());
    }

    /// <summary>
    /// Builds the complete <c>c:chartSpace</c> XML document for the specified <see cref="OoxmlChartModel"/>.
    /// </summary>
    public static XDocument BuildChartSpaceXml(OoxmlChartModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateChartModel(model);

        var root = new XElement(C + "chartSpace",
            new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(C + "date1904", new XAttribute("val", "0")),
            new XElement(C + "lang", new XAttribute("val", "en-US")),
            new XElement(C + "roundedCorners", new XAttribute("val", "0")));

        if (!string.IsNullOrWhiteSpace(model.PivotSourceName))
        {
            root.Add(BuildPivotSourceElement(model.PivotSourceName, model.PivotSourceFormatId));
        }

        root.Add(BuildChartElement(model));

        if (!string.IsNullOrWhiteSpace(model.EmbeddedWorkbookRelId))
        {
            root.Add(new XElement(C + "externalData",
                new XAttribute(R + "id", OoxmlXmlSecurity.StripInvalidXmlChars(model.EmbeddedWorkbookRelId).Trim()),
                new XElement(C + "autoUpdate", new XAttribute("val", model.EmbeddedWorkbookAutoUpdate ? "1" : "0"))));
        }

        if (!string.IsNullOrWhiteSpace(model.UserShapesRelId))
        {
            root.Add(new XElement(C + "userShapes",
                new XAttribute(R + "id", OoxmlXmlSecurity.StripInvalidXmlChars(model.UserShapesRelId).Trim())));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static void ValidateChartModel(OoxmlChartModel model)
    {
        if (!Enum.IsDefined(model.ChartType))
        {
            throw new ArgumentOutOfRangeException(nameof(model), model.ChartType, "Unsupported chart type.");
        }

        if (model.SecondarySeries.Count > 0)
        {
            if (IsRadialOrOfPieChart(model.ChartType))
            {
                throw new InvalidOperationException("Pie, doughnut, and of-pie charts cannot contain secondary-axis series.");
            }

            if (model.SecondaryChartType is not (ChartType.Line or ChartType.Column or ChartType.StackedColumn or ChartType.StackedColumn100 or ChartType.Area))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(model),
                    model.SecondaryChartType,
                    "Secondary combo chart type must be Line, Column, StackedColumn, StackedColumn100, or Area.");
            }
        }

        if (model.OfPieSplitPosition.HasValue && (!double.IsFinite(model.OfPieSplitPosition.Value) || model.OfPieSplitPosition.Value <= 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(model),
                model.OfPieSplitPosition,
                "Of-pie split position must be a finite number greater than 0.");
        }

        if (model.ChartType == ChartType.Stock && model.Series.Count is < 3 or > 4)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Stock charts require 3 series (High, Low, Close) or 4 series (Open, High, Low, Close), but {model.Series.Count} were provided."));
        }

        ValidateAxisBounds(model.CategoryAxis, nameof(model.CategoryAxis));
        ValidateAxisBounds(model.ValueAxis, nameof(model.ValueAxis));
        ValidateAxisBounds(model.SecondaryValueAxis, nameof(model.SecondaryValueAxis));
        ValidateSeriesCollection(model.Series);
        ValidateSeriesCollection(model.SecondarySeries);
    }

    private static void ValidateSeriesCollection(IReadOnlyList<ChartSeriesModel> seriesList)
    {
        for (int i = 0; i < seriesList.Count; i++)
        {
            ChartSeriesModel s = seriesList[i];
            ValidateFiniteValues(s.Values, nameof(ChartSeriesModel.Values));
            if (s.XValues is not null) ValidateFiniteValues(s.XValues, nameof(ChartSeriesModel.XValues));
            if (s.BubbleSizes is not null) ValidateFiniteValues(s.BubbleSizes, nameof(ChartSeriesModel.BubbleSizes));
            if (s.ErrorBars?.CustomPlusValues is not null) ValidateFiniteValues(s.ErrorBars.CustomPlusValues, nameof(ChartErrorBarsOptions.CustomPlusValues));
            if (s.ErrorBars?.CustomMinusValues is not null) ValidateFiniteValues(s.ErrorBars.CustomMinusValues, nameof(ChartErrorBarsOptions.CustomMinusValues));
        }
    }

    private static void ValidateFiniteValues(IReadOnlyList<double> values, string paramName)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (!double.IsFinite(values[i]))
            {
                throw new ArgumentOutOfRangeException(paramName, values[i], "Chart numeric values must be finite.");
            }
        }
    }

    private static void ValidateAxisBounds(ChartAxisOptions axis, string axisName)
    {
        if (axis.AxisMin.HasValue && !double.IsFinite(axis.AxisMin.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis.AxisMin, $"{axisName} minimum must be finite.");
        }

        if (axis.AxisMax.HasValue && !double.IsFinite(axis.AxisMax.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis.AxisMax, $"{axisName} maximum must be finite.");
        }

        if (axis.AxisMin.HasValue && axis.AxisMax.HasValue && axis.AxisMin.Value >= axis.AxisMax.Value)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{axisName} minimum ({axis.AxisMin}) must be strictly less than maximum ({axis.AxisMax})."),
                nameof(axis));
        }

        if (axis.MajorUnit.HasValue && (!double.IsFinite(axis.MajorUnit.Value) || axis.MajorUnit.Value <= 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis.MajorUnit, $"{axisName} major unit must be greater than 0.");
        }

        if (axis.LogBase.HasValue && (!double.IsFinite(axis.LogBase.Value) || axis.LogBase.Value < 2.0 || axis.LogBase.Value > 1000.0))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis.LogBase, $"{axisName} log base must be between 2 and 1000.");
        }
    }

    private static XElement BuildChartElement(OoxmlChartModel model)
    {
        var chartEl = new XElement(C + "chart");

        if (!string.IsNullOrWhiteSpace(model.Title))
        {
            chartEl.Add(BuildTitleElement(model.Title, fontSizeHundredthPt: 1400, bold: true));
            chartEl.Add(new XElement(C + "autoTitleDeleted", new XAttribute("val", "0")));
        }
        else
        {
            chartEl.Add(new XElement(C + "autoTitleDeleted", new XAttribute("val", "1")));
        }

        ChartType primaryKind = model.ChartType == ChartType.Combo ? ChartType.Column : model.ChartType;
        if (model.View3D is not null || IsThreeDChart(primaryKind))
        {
            Chart3DViewOptions view3D = model.View3D ?? new Chart3DViewOptions();
            chartEl.Add(BuildView3DElement(view3D));
        }

        if (IsThreeDWithWallsChart(primaryKind))
        {
            chartEl.Add(BuildSurfaceWallElement("floor"));
            chartEl.Add(BuildSurfaceWallElement("sideWall"));
            chartEl.Add(BuildSurfaceWallElement("backWall"));
        }

        chartEl.Add(BuildPlotAreaElement(model));

        if (model.LegendPosition != ChartLegendPosition.None)
        {
            string posCode = model.LegendPosition switch
            {
                ChartLegendPosition.Top => "t",
                ChartLegendPosition.Left => "l",
                ChartLegendPosition.Right => "r",
                _ => "b"
            };

            chartEl.Add(new XElement(C + "legend",
                new XElement(C + "legendPos", new XAttribute("val", posCode)),
                new XElement(C + "overlay", new XAttribute("val", model.LegendOverlay ? "1" : "0"))));
        }

        chartEl.Add(new XElement(C + "plotVisOnly", new XAttribute("val", "1")));
        chartEl.Add(new XElement(C + "dispBlanksAs", new XAttribute("val", "gap")));

        return chartEl;
    }

    private static XElement BuildPlotAreaElement(OoxmlChartModel model)
    {
        ChartType primaryKind = model.ChartType == ChartType.Combo ? ChartType.Column : model.ChartType;
        bool hasSecondary = model.SecondarySeries.Count > 0;

        var plotArea = new XElement(C + "plotArea",
            new XElement(C + "layout"),
            BuildPlotTypeElement(model, primaryKind, model.Series, seriesIndexOffset: 0, PrimaryCategoryAxisId, PrimaryValueAxisId));

        if (hasSecondary)
        {
            plotArea.Add(BuildPlotTypeElement(
                model,
                model.SecondaryChartType,
                model.SecondarySeries,
                seriesIndexOffset: model.Series.Count,
                SecondaryCategoryAxisId,
                SecondaryValueAxisId));
        }

        if (IsRadialOrOfPieChart(primaryKind))
        {
            return plotArea;
        }

        if (primaryKind is ChartType.Scatter or ChartType.Bubble)
        {
            plotArea.Add(BuildValueAxis(
                PrimaryCategoryAxisId,
                PrimaryValueAxisId,
                axPos: "b",
                model.CategoryAxis,
                includeGridlines: false,
                defaultFormatCode: "General",
                crosses: null));
            plotArea.Add(BuildValueAxis(
                PrimaryValueAxisId,
                PrimaryCategoryAxisId,
                axPos: "l",
                model.ValueAxis,
                includeGridlines: true,
                defaultFormatCode: "General",
                crosses: null));
            if (hasSecondary)
            {
                bool secondaryPercent = model.SecondaryChartType == ChartType.StackedColumn100;
                plotArea.Add(BuildCategoryOrDateAxis(
                    SecondaryCategoryAxisId,
                    SecondaryValueAxisId,
                    axPos: "t",
                    model.CategoryAxis,
                    deleted: true));
                plotArea.Add(BuildValueAxis(
                    SecondaryValueAxisId,
                    SecondaryCategoryAxisId,
                    axPos: "r",
                    model.SecondaryValueAxis,
                    includeGridlines: false,
                    defaultFormatCode: secondaryPercent ? "0%" : "General",
                    crosses: "max"));
            }
            return plotArea;
        }

        bool horizontalBar = primaryKind is ChartType.Bar or ChartType.StackedBar100 or ChartType.Bar3D;
        bool percentStacked = primaryKind is ChartType.StackedColumn100 or ChartType.StackedBar100;
        string primaryCatPos = horizontalBar ? "l" : "b";
        string primaryValPos = horizontalBar ? "b" : "l";

        plotArea.Add(BuildCategoryOrDateAxis(
            PrimaryCategoryAxisId,
            PrimaryValueAxisId,
            primaryCatPos,
            model.CategoryAxis,
            deleted: false));

        plotArea.Add(BuildValueAxis(
            PrimaryValueAxisId,
            PrimaryCategoryAxisId,
            primaryValPos,
            model.ValueAxis,
            includeGridlines: true,
            defaultFormatCode: percentStacked ? "0%" : "General",
            crosses: null));

        if (IsThreeDWithWallsChart(primaryKind))
        {
            plotArea.Add(BuildSeriesAxis(
                PrimarySeriesAxisId,
                PrimaryValueAxisId,
                axPos: "b"));
        }

        if (hasSecondary)
        {
            string secondaryCatPos = horizontalBar ? "r" : "t";
            string secondaryValPos = horizontalBar ? "t" : "r";
            bool secondaryPercent = model.SecondaryChartType == ChartType.StackedColumn100;

            plotArea.Add(BuildCategoryOrDateAxis(
                SecondaryCategoryAxisId,
                SecondaryValueAxisId,
                secondaryCatPos,
                model.CategoryAxis,
                deleted: true));

            plotArea.Add(BuildValueAxis(
                SecondaryValueAxisId,
                SecondaryCategoryAxisId,
                secondaryValPos,
                model.SecondaryValueAxis,
                includeGridlines: false,
                defaultFormatCode: secondaryPercent ? "0%" : "General",
                crosses: "max"));
        }

        return plotArea;
    }

    private static XElement BuildPlotTypeElement(
        OoxmlChartModel model,
        ChartType kind,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId) => kind switch
        {
            ChartType.Column => BuildBarChart(model, series, seriesIndexOffset, barDir: "col", grouping: "clustered", overlap100: false, catAxisId, valAxisId),
            ChartType.StackedColumn => BuildBarChart(model, series, seriesIndexOffset, barDir: "col", grouping: "stacked", overlap100: true, catAxisId, valAxisId),
            ChartType.StackedColumn100 => BuildBarChart(model, series, seriesIndexOffset, barDir: "col", grouping: "percentStacked", overlap100: true, catAxisId, valAxisId),
            ChartType.Bar => BuildBarChart(model, series, seriesIndexOffset, barDir: "bar", grouping: "clustered", overlap100: false, catAxisId, valAxisId),
            ChartType.StackedBar100 => BuildBarChart(model, series, seriesIndexOffset, barDir: "bar", grouping: "percentStacked", overlap100: true, catAxisId, valAxisId),
            ChartType.Line => BuildLineChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Area => BuildAreaChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Pie => BuildRadialChart(model, series, seriesIndexOffset, isDoughnut: false),
            ChartType.Doughnut => BuildRadialChart(model, series, seriesIndexOffset, isDoughnut: true),
            ChartType.Scatter => BuildScatterChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Bubble => BuildBubbleChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Radar => BuildRadarChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Stock => BuildStockChart(model, series, seriesIndexOffset, catAxisId, valAxisId),
            ChartType.Column3D => BuildBar3DChart(model, series, seriesIndexOffset, barDir: "col", catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.Bar3D => BuildBar3DChart(model, series, seriesIndexOffset, barDir: "bar", catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.Line3D => BuildLine3DChart(model, series, seriesIndexOffset, catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.Pie3D => BuildPie3DChart(model, series, seriesIndexOffset),
            ChartType.Area3D => BuildArea3DChart(model, series, seriesIndexOffset, catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.Surface => BuildSurfaceChart(model, series, seriesIndexOffset, is3D: false, catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.Surface3D => BuildSurfaceChart(model, series, seriesIndexOffset, is3D: true, catAxisId, valAxisId, PrimarySeriesAxisId),
            ChartType.PieOfPie => BuildOfPieChart(model, series, seriesIndexOffset, ofPieType: "pie"),
            ChartType.BarOfPie => BuildOfPieChart(model, series, seriesIndexOffset, ofPieType: "bar"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported chart type.")
        };

    private static XElement BuildBarChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string barDir,
        string grouping,
        bool overlap100,
        string catAxisId,
        string valAxisId)
    {
        var barChart = new XElement(C + "barChart",
            new XElement(C + "barDir", new XAttribute("val", barDir)),
            new XElement(C + "grouping", new XAttribute("val", grouping)),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            barChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Column));
        }

        barChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        barChart.Add(new XElement(C + "gapWidth", new XAttribute("val", "150")));

        if (overlap100)
        {
            barChart.Add(new XElement(C + "overlap", new XAttribute("val", "100")));
        }

        AddAxisIds(barChart, catAxisId, valAxisId);
        return barChart;
    }

    private static XElement BuildLineChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId)
    {
        var lineChart = new XElement(C + "lineChart",
            new XElement(C + "grouping", new XAttribute("val", "standard")),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            lineChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Line));
        }

        lineChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        lineChart.Add(new XElement(C + "marker", new XAttribute("val", "1")));
        AddAxisIds(lineChart, catAxisId, valAxisId);
        return lineChart;
    }

    private static XElement BuildAreaChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId)
    {
        var areaChart = new XElement(C + "areaChart",
            new XElement(C + "grouping", new XAttribute("val", "standard")),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            areaChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Area));
        }

        areaChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        AddAxisIds(areaChart, catAxisId, valAxisId);
        return areaChart;
    }

    private static XElement BuildRadialChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        bool isDoughnut)
    {
        string elementName = isDoughnut ? "doughnutChart" : "pieChart";
        var radialChart = new XElement(C + elementName,
            new XElement(C + "varyColors", new XAttribute("val", "1")));

        for (int i = 0; i < series.Count; i++)
        {
            radialChart.Add(BuildRadialSeries(model, series[i], seriesIndexOffset + i));
        }

        radialChart.Add(BuildDataLabels(model, includeLeaderLines: true, showBubbleSize: false));
        radialChart.Add(new XElement(C + "firstSliceAng", new XAttribute("val", "0")));

        if (isDoughnut)
        {
            int clampedHole = Math.Clamp(model.HoleSizePercent, 10, 90);
            radialChart.Add(new XElement(C + "holeSize",
                new XAttribute("val", clampedHole.ToString(CultureInfo.InvariantCulture))));
        }

        return radialChart;
    }

    private static XElement BuildCartesianSeries(
        OoxmlChartModel model,
        ChartSeriesModel series,
        int index,
        ChartType kind)
    {
        string idxText = index.ToString(CultureInfo.InvariantCulture);
        string color = ResolvePaletteColor(series.ColorHex, model.PaletteColors, index);

        var ser = new XElement(C + "ser",
            new XElement(C + "idx", new XAttribute("val", idxText)),
            new XElement(C + "order", new XAttribute("val", idxText)),
            BuildSeriesTx(series),
            BuildCartesianSeriesShapeProps(kind, color));

        if (kind == ChartType.Line)
        {
            ser.Add(BuildLineMarker(color));
        }

        AddTrendlineAndErrorBars(ser, series, color, isScatterOrBubble: false);

        XElement? cat = BuildCategoriesElement(model);
        if (cat is not null)
        {
            ser.Add(cat);
        }

        ser.Add(BuildValuesElement(series));

        if (kind == ChartType.Line && series.Smooth.HasValue)
        {
            ser.Add(new XElement(C + "smooth", new XAttribute("val", series.Smooth.Value ? "1" : "0")));
        }

        return ser;
    }

    private static XElement BuildRadialSeries(OoxmlChartModel model, ChartSeriesModel series, int index)
    {
        string idxText = index.ToString(CultureInfo.InvariantCulture);
        var ser = new XElement(C + "ser",
            new XElement(C + "idx", new XAttribute("val", idxText)),
            new XElement(C + "order", new XAttribute("val", idxText)),
            BuildSeriesTx(series));

        if (series.Explosion.HasValue)
        {
            ser.Add(new XElement(C + "explosion",
                new XAttribute("val", series.Explosion.Value.ToString(CultureInfo.InvariantCulture))));
        }

        for (int p = 0; p < series.Values.Count; p++)
        {
            string sliceColor = ResolvePaletteColor(null, model.PaletteColors, p);
            ser.Add(new XElement(C + "dPt",
                new XElement(C + "idx", new XAttribute("val", p.ToString(CultureInfo.InvariantCulture))),
                new XElement(C + "spPr",
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", sliceColor))),
                    new XElement(A + "ln",
                        new XAttribute("w", "12700"),
                        new XElement(A + "solidFill",
                            new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.SurfaceCard)))))));
        }

        XElement? cat = BuildCategoriesElement(model);
        if (cat is not null)
        {
            ser.Add(cat);
        }

        ser.Add(BuildValuesElement(series));
        return ser;
    }

    private static XElement BuildDataLabels(OoxmlChartModel model, bool includeLeaderLines, bool showBubbleSize)
    {
        string showVal = model.ShowDataLabels ? "1" : "0";
        string showCat = model.ShowDataLabels && model.DataLabelsShowCategory ? "1" : "0";
        string showPct = model.ShowDataLabels && model.DataLabelsShowPercent ? "1" : "0";
        string showBubble = model.ShowDataLabels && showBubbleSize ? "1" : "0";

        var dLbls = new XElement(C + "dLbls",
            new XElement(C + "showLegendKey", new XAttribute("val", "0")),
            new XElement(C + "showVal", new XAttribute("val", showVal)),
            new XElement(C + "showCatName", new XAttribute("val", showCat)),
            new XElement(C + "showSerName", new XAttribute("val", "0")),
            new XElement(C + "showPercent", new XAttribute("val", showPct)),
            new XElement(C + "showBubbleSize", new XAttribute("val", showBubble)));

        if (includeLeaderLines)
        {
            dLbls.Add(new XElement(C + "showLeaderLines", new XAttribute("val", model.ShowDataLabels ? "1" : "0")));
        }

        return dLbls;
    }

    private static void AddAxisIds(XElement chartElement, string catAxisId, string valAxisId)
    {
        chartElement.Add(new XElement(C + "axId", new XAttribute("val", catAxisId)));
        chartElement.Add(new XElement(C + "axId", new XAttribute("val", valAxisId)));
    }

    private static string ResolvePaletteColor(string? overrideHex, IReadOnlyList<string> palette, int index)
    {
        if (!string.IsNullOrWhiteSpace(overrideHex))
        {
            return DocumentColor.NormalizeHex(overrideHex);
        }

        IReadOnlyList<string> colors = palette.Count > 0 ? palette : ChartBuilder.DefaultPaletteColors;
        return DocumentColor.NormalizeHex(colors[index % colors.Count]);
    }
}
