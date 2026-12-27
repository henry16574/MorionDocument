using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Charts;

public static partial class ChartXmlWriter
{
    private const string PrimarySeriesAxisId = "1005";

    private static bool IsThreeDWithWallsChart(ChartType kind) => kind is
        ChartType.Column3D or
        ChartType.Bar3D or
        ChartType.Line3D or
        ChartType.Area3D or
        ChartType.Surface or
        ChartType.Surface3D;

    private static bool IsThreeDChart(ChartType kind) =>
        IsThreeDWithWallsChart(kind) || kind == ChartType.Pie3D;

    private static bool IsRadialOrOfPieChart(ChartType kind) => kind is
        ChartType.Pie or
        ChartType.Doughnut or
        ChartType.Pie3D or
        ChartType.PieOfPie or
        ChartType.BarOfPie;

    private static XElement BuildPivotSourceElement(string pivotSourceName, uint formatId) =>
        new(C + "pivotSource",
            new XElement(C + "name", OoxmlXmlSecurity.StripInvalidXmlChars(pivotSourceName).Trim()),
            new XElement(C + "fmtId", new XAttribute("val", formatId.ToString(CultureInfo.InvariantCulture))));

    private static XElement BuildView3DElement(Chart3DViewOptions options)
    {
        // ECMA-376 CT_View3D strict sequence: rotX?, hPercent?, rotY?, depthPercent?, rAngAx?, perspective?, extLst?
        int rotX = Math.Clamp(options.RotX, -90, 90);
        int rotY = Math.Clamp(options.RotY, 0, 360);
        int perspective = Math.Clamp(options.Perspective, 0, 240);

        return new XElement(C + "view3D",
            new XElement(C + "rotX", new XAttribute("val", rotX.ToString(CultureInfo.InvariantCulture))),
            new XElement(C + "rotY", new XAttribute("val", rotY.ToString(CultureInfo.InvariantCulture))),
            new XElement(C + "rAngAx", new XAttribute("val", options.RightAngleAxes ? "1" : "0")),
            new XElement(C + "perspective", new XAttribute("val", perspective.ToString(CultureInfo.InvariantCulture))));
    }

    private static XElement BuildSurfaceWallElement(string localName) =>
        new(C + localName,
            new XElement(C + "thickness", new XAttribute("val", "0")));

    private static XElement BuildBar3DChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string barDir,
        string catAxisId,
        string valAxisId,
        string serAxisId)
    {
        var bar3DChart = new XElement(C + "bar3DChart",
            new XElement(C + "barDir", new XAttribute("val", barDir)),
            new XElement(C + "grouping", new XAttribute("val", "clustered")),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            bar3DChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Column));
        }

        bar3DChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        bar3DChart.Add(new XElement(C + "gapWidth", new XAttribute("val", "150")));
        bar3DChart.Add(new XElement(C + "gapDepth", new XAttribute("val", "150")));
        bar3DChart.Add(new XElement(C + "shape", new XAttribute("val", "box")));
        AddThreeAxisIds(bar3DChart, catAxisId, valAxisId, serAxisId);
        return bar3DChart;
    }

    private static XElement BuildLine3DChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId,
        string serAxisId)
    {
        var line3DChart = new XElement(C + "line3DChart",
            new XElement(C + "grouping", new XAttribute("val", "standard")),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            line3DChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Line));
        }

        line3DChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        line3DChart.Add(new XElement(C + "gapDepth", new XAttribute("val", "150")));
        AddThreeAxisIds(line3DChart, catAxisId, valAxisId, serAxisId);
        return line3DChart;
    }

    private static XElement BuildPie3DChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset)
    {
        var pie3DChart = new XElement(C + "pie3DChart",
            new XElement(C + "varyColors", new XAttribute("val", "1")));

        for (int i = 0; i < series.Count; i++)
        {
            pie3DChart.Add(BuildRadialSeries(model, series[i], seriesIndexOffset + i));
        }

        pie3DChart.Add(BuildDataLabels(model, includeLeaderLines: true, showBubbleSize: false));
        return pie3DChart;
    }

    private static XElement BuildArea3DChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string catAxisId,
        string valAxisId,
        string serAxisId)
    {
        var area3DChart = new XElement(C + "area3DChart",
            new XElement(C + "grouping", new XAttribute("val", "standard")),
            new XElement(C + "varyColors", new XAttribute("val", "0")));

        for (int i = 0; i < series.Count; i++)
        {
            area3DChart.Add(BuildCartesianSeries(model, series[i], seriesIndexOffset + i, ChartType.Area));
        }

        area3DChart.Add(BuildDataLabels(model, includeLeaderLines: false, showBubbleSize: false));
        area3DChart.Add(new XElement(C + "gapDepth", new XAttribute("val", "150")));
        AddThreeAxisIds(area3DChart, catAxisId, valAxisId, serAxisId);
        return area3DChart;
    }

    private static XElement BuildSurfaceChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        bool is3D,
        string catAxisId,
        string valAxisId,
        string serAxisId)
    {
        var surfaceChart = new XElement(C + (is3D ? "surface3DChart" : "surfaceChart"),
            new XElement(C + "wireframe", new XAttribute("val", "0")));

        if (is3D)
        {
            surfaceChart.Add(new XElement(C + "varyColors", new XAttribute("val", "0")));
        }

        for (int i = 0; i < series.Count; i++)
        {
            surfaceChart.Add(BuildSurfaceSeries(model, series[i], seriesIndexOffset + i));
        }

        AddThreeAxisIds(surfaceChart, catAxisId, valAxisId, serAxisId);
        return surfaceChart;
    }

    private static XElement BuildSurfaceSeries(OoxmlChartModel model, ChartSeriesModel series, int index)
    {
        // ECMA-376 CT_SurfaceSer strict sequence: idx, order, tx?, spPr?, pictureOptions?, cat?, val?, bubble3D?, extLst?
        string idxText = index.ToString(CultureInfo.InvariantCulture);
        string color = ResolvePaletteColor(series.ColorHex, model.PaletteColors, index);

        var ser = new XElement(C + "ser",
            new XElement(C + "idx", new XAttribute("val", idxText)),
            new XElement(C + "order", new XAttribute("val", idxText)),
            BuildSeriesTx(series),
            new XElement(C + "spPr",
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color)))));

        XElement? cat = BuildCategoriesElement(model);
        if (cat is not null)
        {
            ser.Add(cat);
        }

        ser.Add(BuildValuesElement(series));
        return ser;
    }

    private static XElement BuildOfPieChart(
        OoxmlChartModel model,
        IReadOnlyList<ChartSeriesModel> series,
        int seriesIndexOffset,
        string ofPieType)
    {
        // ECMA-376 CT_OfPieChart strict sequence:
        // ofPieType, varyColors?, ser*, dLbls?, gapWidth?, splitType?, splitPos?, custSplit?, secondPieSize?, serLines*, extLst?
        var ofPieChart = new XElement(C + "ofPieChart",
            new XElement(C + "ofPieType", new XAttribute("val", ofPieType)),
            new XElement(C + "varyColors", new XAttribute("val", "1")));

        for (int i = 0; i < series.Count; i++)
        {
            ofPieChart.Add(BuildRadialSeries(model, series[i], seriesIndexOffset + i));
        }

        ofPieChart.Add(BuildDataLabels(model, includeLeaderLines: true, showBubbleSize: false));
        ofPieChart.Add(new XElement(C + "gapWidth", new XAttribute("val", "150")));

        if (model.OfPieSplitPosition.HasValue)
        {
            ofPieChart.Add(new XElement(C + "splitType", new XAttribute("val", "pos")));
            ofPieChart.Add(new XElement(C + "splitPos",
                new XAttribute("val", model.OfPieSplitPosition.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        ofPieChart.Add(new XElement(C + "secondPieSize", new XAttribute("val", "75")));
        ofPieChart.Add(new XElement(C + "serLines"));
        return ofPieChart;
    }

    private static XElement BuildSeriesAxis(string axisId, string crossAxisId, string axPos) =>
        // ECMA-376 CT_SerAx strict sequence:
        // axId, scaling, delete?, axPos, majorGridlines?, minorGridlines?, title?, numFmt?,
        // majorTickMark?, minorTickMark?, tickLblPos?, spPr?, txPr?, crossAx, (crosses|crossesAt)?, ...
        new(C + "serAx",
            new XElement(C + "axId", new XAttribute("val", axisId)),
            new XElement(C + "scaling",
                new XElement(C + "orientation", new XAttribute("val", "minMax"))),
            new XElement(C + "delete", new XAttribute("val", "0")),
            new XElement(C + "axPos", new XAttribute("val", axPos)),
            new XElement(C + "majorTickMark", new XAttribute("val", "none")),
            new XElement(C + "minorTickMark", new XAttribute("val", "none")),
            new XElement(C + "tickLblPos", new XAttribute("val", "nextTo")),
            new XElement(C + "crossAx", new XAttribute("val", crossAxisId)),
            new XElement(C + "crosses", new XAttribute("val", "autoZero")));

    private static void AddThreeAxisIds(XElement chartElement, string catAxisId, string valAxisId, string serAxisId)
    {
        chartElement.Add(new XElement(C + "axId", new XAttribute("val", catAxisId)));
        chartElement.Add(new XElement(C + "axId", new XAttribute("val", valAxisId)));
        chartElement.Add(new XElement(C + "axId", new XAttribute("val", serAxisId)));
    }
}
